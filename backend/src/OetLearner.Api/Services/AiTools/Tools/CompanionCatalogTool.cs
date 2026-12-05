using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using AddonEligibility = OetLearner.Api.Services.Billing.IAddonEligibilityService;
using CatalogCodes = OetLearner.Api.Services.Billing.CatalogPackageCodes;
using CatalogDoc = OetLearner.Api.Services.Billing.CatalogPresentationDocument;
using SamiPackagePolicy = OetLearner.Api.Services.Entitlements.CompanionPackagePolicy;
using UltimatePolicy = OetLearner.Api.Services.Entitlements.UltimateCoursePolicy;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// The exact CURRENT package catalogue, read live (owner directive 2026-10-13): course and package
/// names, section headings, prices, validity, what each package includes and credit or assessment
/// information. Sami answers these questions from this result and never from model memory, seed JSON,
/// docs or the static TypeScript defaults, which are only factory defaults.
///
/// <para>
/// STRICTLY READ-ONLY: it saves nothing (unlike <c>companion_upgrade</c>, which stores a checkout
/// continuation). Copy comes from the admin overlay (<c>RuntimeSettings.CatalogPresentationJson</c> to
/// <c>websitePackages.byCode</c> and <c>.sections</c>) and entries are only ever looked up for live,
/// visible rows, so unreleased copy never leaks.
/// </para>
///
/// <para>
/// WHERE IT DIFFERS FROM THE PUBLIC PAGE (the backend cannot read <c>lib/catalog-website-packages.ts</c>):
/// (1) with no overlay entry the page shows the static factory copy; this tool falls back to the live
/// billing row (name, description) and the linked ContentPackage bullets instead, so wording differs from
/// the page only for a package nobody has edited in Admin. (2) Section headings come from the stored
/// overlay only; a section no admin has saved has no heading here (its key is still returned). The
/// parent group heading is not stored anywhere and is never returned. (3) Plans: the page shows a plan
/// that has a static website definition or an overlay section; this tool approximates that with
/// "active, visible, not draft, has a product category, not a legacy monthly or yearly plan, or has an
/// overlay section". (4) Assessment, skill and mock packages are the same 18 canonical codes as the
/// /ai-packages page. (5) <c>add_ons</c> follow the public pricing rule (eligibility-bound Writing,
/// Speaking and TutorBook add-ons); the discounted TutorBook add-on is listed only when the learner
/// currently owns an eligible parent course, exactly as the public pricing response withholds it.
/// </para>
///
/// <para>
/// SIZE. The orchestrator shortens every tool result at 12,000 characters, so this result is kept under
/// <see cref="MaxResultChars"/> in every mode: without <c>topic</c> or <c>code</c> a compact overview
/// (names, prices, validity, section); with one, ranked matches with descriptions and inclusions under a
/// running budget. The most important fields are serialised first so a shortened result still carries
/// them. An item that had to be clipped says <c>truncated</c>; items left out are counted in
/// <c>more_matches_not_shown</c>.
/// </para>
/// </summary>
public sealed class CompanionCatalogTool(LearnerDbContext db, AddonEligibility addonEligibility) : IAiToolExecutor
{
    /// <summary>Hard cap on the serialised result (the orchestrator shortens tool results at 12,000).</summary>
    private const int MaxResultChars = 10_800;

    // Running budget for the serialised items of a detail result (the envelope is subtracted from the cap).
    private const int DetailItemBudget = 9_000;

    private const int MaxDescription = 1024;
    private const int MaxFeatures = 30;
    private const int MaxFeatureText = 300;
    private const int MaxSectionText = 600;
    private const int MinDescription = 160;
    private const int MinItemChars = 500;
    private const int MaxTopicTokens = 8;

    private const int KindPackage = 0;
    private const int KindCourse = 1;
    private const int KindAddOn = 2;

    // Section KEYS only (no copy): the order the website groups packages in. Headings are never
    // defined here; they come from the stored overlay.
    private static readonly string[] SectionOrder =
    [
        "full-recorded", "separate", "ai", "listening", "reading",
        "writing-ai", "speaking-ai", "listening-recalls", "tutorbook", "mock",
    ];

    // The assessment, skill and mock packages the website sells: LearnerService.GetAiPackagesAsync.
    private static readonly string[] CanonicalAiPackageCodes =
    [
        "pkg_quick_check", "pkg_exam_prep_pro", "pkg_oet_mastery",
        "pkg_mock_1", "pkg_mock_3", "pkg_mock_5",
        "pkg_listening_starter", "pkg_listening_standard", "pkg_listening_pro",
        "pkg_reading_starter", "pkg_reading_standard", "pkg_reading_pro",
        "pkg_writing_starter", "pkg_writing_standard", "pkg_writing_pro", "pkg_writing_ultimate",
        "pkg_speaking_starter", "pkg_speaking_standard", "pkg_speaking_pro", "pkg_speaking_ultimate",
        "pkg_lr_pro",
    ];

    // Legacy subscription plans that exist in billing but are not sold on the website.
    private static readonly HashSet<string> LegacyPlanCodes = new(StringComparer.Ordinal)
    {
        "basic-monthly", "premium-monthly", "premium-yearly", "intensive-monthly",
    };

    // Words that say nothing about WHICH package (so "what packages do you have" stays an overview).
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "of", "for", "to", "in", "on", "with", "what", "which", "how", "much",
        "is", "are", "do", "does", "me", "my", "your", "you", "package", "packages", "course", "courses",
        "oet", "price", "prices", "cost", "costs", "all", "list", "include", "includes", "included",
        "available", "offer", "offers",
    };

    // The result is data for a language model, not HTML: relaxed escaping keeps apostrophes, plus signs
    // and non-ASCII text at one character each, so the size guard measures what the model receives.
    private static readonly JsonSerializerOptions Wire = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string Instruction =
        "Quote names, section headings, prices, validity and descriptions VERBATIM from this result, never from "
        + "memory or seed data; never invent a package, price, discount, credit count or validity. Prices use the "
        + "entry's `currency`, else the top-level `currency`. access_days and validity_days are days of access "
        + "from purchase (0 or missing: not stated). Section headings come only from `sections`. Items in "
        + "`add_ons` need an eligible parent course. `mode` overview lists names, prices and validity only: call "
        + "again with `code`, or an English `topic` keyword, before describing what a package includes. If "
        + "`more_matches_not_shown` is above 0 or `truncated` is true, say the list is partial and narrow it with "
        + "`code`. If `no_match` is true, retry once with a code or English keyword from `known_packages`, else "
        + "say you cannot confirm it from the live catalogue and point to the pricing page through the "
        + "destination tools. Never call a package a Free, Plus, Pro or Ultimate tier or plan; an exact name "
        + "returned here (for example Writing Pro) is still quoted verbatim. `sami_included` is the package-policy "
        + "default; the learner's own package and access come from the canonical-intent and allowance blocks, "
        + "not this tool.";

    public string Code => "companion_catalog";

    public string Description =>
        "Read the exact CURRENT package catalogue from live billing data: course and package names, section headings, "
        + "prices, validity, what each package includes and credit or assessment information. Call it for any question "
        + "about packages, prices, validity or what is included; never answer those from memory. With no arguments it "
        + "returns a compact overview; pass `code` or an English `topic` keyword for descriptions and inclusions.";

    public AiToolCategory Category => AiToolCategory.Read;

    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "topic":{"type":"string","maxLength":80,"description":"English keyword(s) for the package: a name, a skill such as writing, or a code. Names and codes are English, so translate the learner's wording first."},
        "code":{"type":"string","maxLength":64,"description":"Exact package code such as pkg_quick_check, for that package's full details."}
      },
      "additionalProperties":false
    }
    """;

    private sealed record Candidate(
        int Kind,
        int Order,
        int Score,
        bool CodeExact,
        Func<Dictionary<string, object?>> Build);

    private sealed record LinkedPackage(string Code, string? PlanId, string? AddOnId, string FeaturesJson);

    private sealed record SectionCopy(string Key, string? Title, string? Description);

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();

        var code = Normalise(ReadArg(args, "code"));
        var tokens = TopicTokens(ReadArg(args, "topic"));
        var detailed = code.Length > 0 || tokens.Length > 0;

        // Same visibility rule as the public pricing endpoint (Oet2026CatalogEndpoints.PublicCatalogPricing).
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
            .OrderBy(p => p.DisplayOrder).ThenBy(p => p.Price)
            .Select(p => new
            {
                p.Id,
                p.Code,
                p.Name,
                p.Description,
                p.Price,
                p.OriginalPriceGbp,
                p.Currency,
                p.Interval,
                p.DurationMonths,
                p.AccessDurationDays,
                p.ProductCategory,
                p.Profession,
                p.BundledWritingAssessments,
                p.BundledSpeakingSessions,
                p.BundledAiCredits,
                p.BundledTutorBook,
                p.BundledBasicEnglish,
            })
            .ToListAsync(ct);

        // Assessment, skill and mock packages: the canonical codes LearnerService.GetAiPackagesAsync sells.
        var packageCodes = CanonicalAiPackageCodes;
        var packageRows = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active
                        && a.AddonKind == "ai_package"
                        && packageCodes.Contains(a.Code))
            .OrderBy(a => a.DisplayOrder).ThenBy(a => a.Price)
            .Select(a => new
            {
                a.Id,
                a.Code,
                a.Name,
                a.Description,
                a.Price,
                a.OriginalPriceGbp,
                a.Currency,
                a.DurationDays,
                a.AiPackageGroup,
                a.AiFeaturesJson,
            })
            .ToListAsync(ct);

        // Eligibility-bound add-ons (extra Writing letters, Speaking sessions, discounted TutorBook): the
        // public pricing rule, so "can I buy extra letters" has a live answer.
        var addOnRows = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active
                        && a.RequiresEligibleParent
                        && (a.EligibilityFlag == "writing_addons"
                            || a.EligibilityFlag == "speaking_addons"
                            || a.EligibilityFlag == "tutor_book_discount"))
            .OrderBy(a => a.DisplayOrder).ThenBy(a => a.Code)
            .Select(a => new
            {
                a.Id,
                a.Code,
                a.Name,
                a.Description,
                a.Price,
                a.OriginalPriceGbp,
                a.Currency,
                a.AddonKind,
                a.EligibilityFlag,
                a.LettersGranted,
                a.SessionsGranted,
            })
            .ToListAsync(ct);

        // The discounted TutorBook is not a public offer: like the public pricing response, list it only
        // for a learner who currently owns an approved eligible parent course.
        var withheldAddOnCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in addOnRows.Where(a => a.EligibilityFlag == "tutor_book_discount"))
        {
            try
            {
                var eligibility = await addonEligibility.ResolveAsync(ctx.UserId!, row.Code, ct);
                if (!eligibility.Eligible) withheldAddOnCodes.Add(row.Code);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                withheldAddOnCodes.Add(row.Code);
            }
        }

        var shownAddOnRows = addOnRows.Where(a => !withheldAddOnCodes.Contains(a.Code)).ToList();

        var presentationJson = await db.RuntimeSettings.AsNoTracking()
            .Where(r => r.Id == "default")
            .Select(r => r.CatalogPresentationJson)
            .FirstOrDefaultAsync(ct);
        var root = CatalogDoc.Parse(presentationJson);
        var overlayByCode = CatalogDoc.WebsitePackagesByCode(root);
        var overlaySections = (root[CatalogDoc.WebsitePackagesKey] as JsonObject)?[CatalogDoc.SectionsKey] as JsonObject;

        // Plans the website sells: a static website definition or an overlay section, approximated by
        // "has a product category and is not a legacy monthly or yearly plan", or "has an overlay section".
        var websitePlans = plans
            .Select(p => new { Row = p, Entry = FindEntry(overlayByCode, p.Code, isAddOn: false) })
            .Where(x => IsWebsitePlan(x.Row.Code, x.Row.ProductCategory, x.Entry))
            .ToList();

        // "What a package includes" bullets also live on the linked ContentPackage. Read only when the
        // result will carry detail; matched in memory so a duplicate link can never throw.
        var linked = new List<LinkedPackage>();
        if (detailed)
        {
            var planIds = websitePlans.Select(x => x.Row.Id).ToList();
            var addOnIds = packageRows.Select(a => a.Id).Concat(shownAddOnRows.Select(a => a.Id)).ToList();
            var linkCodes = websitePlans.SelectMany(x => CatalogCodes.Candidates(x.Row.Code))
                .Concat(packageRows.Select(a => a.Code))
                .Concat(shownAddOnRows.Select(a => a.Code))
                .Distinct()
                .ToList();
            var linkRows = await db.ContentPackages.AsNoTracking()
                .Where(c => (c.BillingPlanId != null && planIds.Contains(c.BillingPlanId))
                            || (c.BillingAddOnId != null && addOnIds.Contains(c.BillingAddOnId))
                            || linkCodes.Contains(c.Code))
                .Select(c => new { c.Code, c.BillingPlanId, c.BillingAddOnId, c.ComparisonFeaturesJson })
                .ToListAsync(ct);
            foreach (var link in linkRows)
            {
                linked.Add(new LinkedPackage(link.Code, link.BillingPlanId, link.BillingAddOnId, link.ComparisonFeaturesJson));
            }
        }

        // Section headings, exactly as the admin stored them (no static fallback).
        var headings = new Dictionary<string, string>(StringComparer.Ordinal);
        var sectionCopy = new List<SectionCopy>();
        if (overlaySections is not null)
        {
            var keys = overlaySections
                .Select(pair => pair.Key)
                .OrderBy(sectionName =>
                {
                    var index = Array.IndexOf(SectionOrder, sectionName);
                    return index < 0 ? int.MaxValue : index;
                })
                .ToList();
            foreach (var key in keys)
            {
                var section = overlaySections[key] as JsonObject;
                var title = CatalogDoc.ReadEntryText(section, "title");
                var description = CatalogDoc.ReadEntryText(section, "description");
                if (title is null && description is null) continue;
                if (title is not null) headings[key] = title;
                sectionCopy.Add(new SectionCopy(key, title, description is null ? null : CutAt(description, MaxSectionText)));
            }
        }

        // One currency means entries need not repeat it (overview mode).
        var currencies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in websitePlans) currencies.Add(CurrencyOf(x.Row.Currency));
        foreach (var a in packageRows) currencies.Add(CurrencyOf(a.Currency));
        foreach (var a in shownAddOnRows) currencies.Add(CurrencyOf(a.Currency));
        var mixedCurrency = currencies.Count > 1;
        var topCurrency = currencies.Count == 1 ? currencies.First() : (currencies.Count == 0 ? null : "mixed");

        var candidates = new List<Candidate>();
        var known = new List<Dictionary<string, object?>>();
        var order = 0;

        foreach (var x in websitePlans)
        {
            var plan = x.Row;
            var entry = x.Entry;
            var name = CatalogDoc.ReadEntryText(entry, "name") ?? plan.Name;
            var category = string.IsNullOrEmpty(plan.ProductCategory) ? "standalone" : plan.ProductCategory;
            var profession = string.IsNullOrEmpty(plan.Profession) ? "all" : plan.Profession;
            var sectionKey = SectionKeyOf(entry) ?? CatalogCodes.DefaultSectionForCategory(plan.ProductCategory);
            headings.TryGetValue(sectionKey, out var heading);

            known.Add(new Dictionary<string, object?> { ["code"] = plan.Code, ["name"] = name });
            var match = MatchEntry(code, tokens, plan.Code, name, category, profession, sectionKey, heading,
                CatalogDoc.ReadEntryText(entry, "category"));
            if (match.Score == 0) continue;

            var currency = CurrencyOf(plan.Currency);
            var linkedFeatures = detailed ? PlanFeatureJson(linked, plan.Id, plan.Code) : null;
            candidates.Add(new Candidate(KindCourse, order++, match.Score, match.CodeExact, () =>
            {
                var item = new Dictionary<string, object?>
                {
                    ["code"] = plan.Code,
                    ["name"] = name,
                    ["price"] = (double)plan.Price,
                };
                if (plan.OriginalPriceGbp is { } original && original > plan.Price) item["original_price"] = (double)original;
                if (mixedCurrency || detailed) item["currency"] = currency;
                item["access_days"] = plan.AccessDurationDays;
                item["section"] = sectionKey;
                item["sami_included"] = SamiPackagePolicy.IsEligible(plan.ProductCategory, plan.Code);
                if (!detailed) return item;

                item["interval"] = plan.Interval;
                item["duration_months"] = plan.DurationMonths;
                item["product_category"] = category;
                item["profession"] = profession;
                item["section_heading"] = heading;
                item["bundled_writing_assessments"] = plan.BundledWritingAssessments;
                item["bundled_speaking_sessions"] = plan.BundledSpeakingSessions;
                item["bundled_ai_credits"] = plan.BundledAiCredits;
                item["bundled_tutor_book"] = plan.BundledTutorBook;
                item["bundled_basic_english"] = plan.BundledBasicEnglish || UltimatePolicy.GrantsBasicEnglish(plan.Code);
                ApplyCopy(item, entry, plan.Description, WithUltimateGift(plan.Code, ResolveFeatures(entry, linkedFeatures, null)));
                if (UltimatePolicy.GrantsBasicEnglish(plan.Code))
                {
                    // Owner order 2026-10-21: every Ultimate plan includes the Full Basic English Course as a free
                    // gift, automatically and for every candidate, whatever their English level.
                    item["free_gift"] = UltimatePolicy.BasicEnglishGiftTitle;
                    item["free_gift_detail"] = UltimatePolicy.BasicEnglishGiftDescription;
                }
                return item;
            }));
        }

        foreach (var row in packageRows)
        {
            var entry = FindEntry(overlayByCode, row.Code, isAddOn: true);
            var name = CatalogDoc.ReadEntryText(entry, "name") ?? row.Name;
            var group = string.IsNullOrWhiteSpace(row.AiPackageGroup)
                ? GroupFromCode(row.Code)
                : row.AiPackageGroup.Trim().ToLowerInvariant();
            var sectionKey = SectionKeyOf(entry) ?? SectionForGroup(group);
            headings.TryGetValue(sectionKey, out var heading);

            known.Add(new Dictionary<string, object?> { ["code"] = row.Code, ["name"] = name });
            var match = MatchEntry(code, tokens, row.Code, name, group, sectionKey, heading,
                CatalogDoc.ReadEntryText(entry, "category"));
            if (match.Score == 0) continue;

            var currency = CurrencyOf(row.Currency);
            var linkedFeatures = detailed ? AddOnFeatureJson(linked, row.Id, row.Code) : null;
            candidates.Add(new Candidate(KindPackage, order++, match.Score, match.CodeExact, () =>
            {
                var item = new Dictionary<string, object?>
                {
                    ["code"] = row.Code,
                    ["name"] = name,
                    ["price"] = (double)row.Price,
                };
                if (row.OriginalPriceGbp is { } original && original > row.Price) item["original_price"] = (double)original;
                if (mixedCurrency || detailed) item["currency"] = currency;
                item["validity_days"] = row.DurationDays;
                item["section"] = sectionKey;
                if (!detailed) return item;

                item["group"] = group;
                item["section_heading"] = heading;
                ApplyCopy(item, entry, row.Description, ResolveFeatures(entry, linkedFeatures, row.AiFeaturesJson));
                return item;
            }));
        }

        foreach (var row in shownAddOnRows)
        {
            var entry = FindEntry(overlayByCode, row.Code, isAddOn: true);
            var name = CatalogDoc.ReadEntryText(entry, "name") ?? row.Name;
            var kind = string.IsNullOrEmpty(row.AddonKind) ? "add_on" : row.AddonKind;
            var sectionKey = SectionKeyOf(entry) ?? "separate";
            headings.TryGetValue(sectionKey, out var heading);

            known.Add(new Dictionary<string, object?> { ["code"] = row.Code, ["name"] = name });
            var match = MatchEntry(code, tokens, row.Code, name, kind, sectionKey, heading,
                CatalogDoc.ReadEntryText(entry, "category"), "addon", "add-on");
            if (match.Score == 0) continue;

            var currency = CurrencyOf(row.Currency);
            var linkedFeatures = detailed ? AddOnFeatureJson(linked, row.Id, row.Code) : null;
            candidates.Add(new Candidate(KindAddOn, order++, match.Score, match.CodeExact, () =>
            {
                var item = new Dictionary<string, object?>
                {
                    ["code"] = row.Code,
                    ["name"] = name,
                    ["price"] = (double)row.Price,
                };
                if (row.OriginalPriceGbp is { } original && original > row.Price) item["original_price"] = (double)original;
                if (mixedCurrency || detailed) item["currency"] = currency;
                item["requires_eligible_parent"] = true;
                if (!detailed) return item;

                item["kind"] = kind;
                item["purchase_note"] = "Can be bought only with an eligible parent course.";
                if (row.LettersGranted > 0) item["letters_granted"] = row.LettersGranted;
                if (row.SessionsGranted > 0) item["sessions_granted"] = row.SessionsGranted;
                ApplyCopy(item, entry, row.Description, ResolveFeatures(entry, linkedFeatures, null));
                return item;
            }));
        }

        // An exact code match answers the question: do not pad it with loose matches.
        if (code.Length > 0 && candidates.Any(c => c.CodeExact))
        {
            candidates = candidates.Where(c => c.CodeExact).ToList();
        }

        var totalMatched = candidates.Count;
        var noMatch = totalMatched == 0;

        var shownCourses = new List<Dictionary<string, object?>>();
        var shownPackages = new List<Dictionary<string, object?>>();
        var shownAddOns = new List<Dictionary<string, object?>>();
        var knownPackages = noMatch ? known : new List<Dictionary<string, object?>>();
        var includeSectionDescriptions = detailed;

        List<Dictionary<string, object?>> SectionsView()
        {
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in shownCourses.Concat(shownPackages).Concat(shownAddOns))
            {
                if (item.TryGetValue("section", out var value) && value is string sectionName) referenced.Add(sectionName);
            }

            var view = new List<Dictionary<string, object?>>();
            foreach (var section in sectionCopy)
            {
                var entry = new Dictionary<string, object?> { ["key"] = section.Key, ["title"] = section.Title };
                if (includeSectionDescriptions && section.Description is not null && referenced.Contains(section.Key))
                {
                    entry["description"] = section.Description;
                }

                view.Add(entry);
            }

            return view;
        }

        object BuildPayload()
        {
            var shownCount = shownCourses.Count + shownPackages.Count + shownAddOns.Count;
            var anyTruncated = totalMatched > shownCount
                || shownCourses.Concat(shownPackages).Concat(shownAddOns).Any(i => i.ContainsKey("truncated"));

            // Property order is serialisation order: what the model must read first goes first.
            return new
            {
                instruction = Instruction,
                mode = detailed ? "detail" : "overview",
                no_match = noMatch,
                more_matches_not_shown = totalMatched - shownCount,
                truncated = anyTruncated,
                source = "live billing catalogue",
                currency = topCurrency,
                sections = SectionsView(),
                courses = shownCourses,
                assessment_and_skill_packages = shownPackages,
                add_ons = shownAddOns,
                known_packages = knownPackages,
            };
        }

        var budget = int.MaxValue;
        if (detailed)
        {
            // The envelope (instruction, sections, known list) is already spoken for.
            var envelope = JsonSerializer.Serialize(BuildPayload(), Wire).Length;
            budget = Math.Min(DetailItemBudget, MaxResultChars - envelope);
        }

        IEnumerable<Candidate> ordered = detailed
            ? candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Kind).ThenBy(c => c.Order)
            : candidates.OrderBy(c => c.Kind).ThenBy(c => c.Order);

        var used = 0;
        var placed = 0;
        foreach (var candidate in ordered)
        {
            var item = candidate.Build();
            var size = Measure(item) + 1;
            if (used + size > budget)
            {
                // Always answer with at least one entry; otherwise stop and count the rest.
                if (placed > 0) break;
                ShrinkToFit(item, Math.Max(budget, MinItemChars));
                size = Measure(item) + 1;
            }

            used += size;
            placed++;
            var target = candidate.Kind == KindCourse ? shownCourses
                : candidate.Kind == KindPackage ? shownPackages
                : shownAddOns;
            target.Add(item);
        }

        // Final guard: whatever the data looks like, the result stays under the cap. Longest copy goes first.
        bool Reduce()
        {
            // Section blurbs are the least valuable bytes: drop them before any inclusion text.
            if (includeSectionDescriptions) { includeSectionDescriptions = false; return true; }

            var all = shownCourses.Concat(shownPackages).Concat(shownAddOns).ToList();

            Dictionary<string, object?>? heaviest = null;
            var heaviestWeight = 0;
            foreach (var item in all)
            {
                var weight = CopyWeight(item);
                if (weight > heaviestWeight)
                {
                    heaviest = item;
                    heaviestWeight = weight;
                }
            }

            if (heaviest is not null) return ShrinkOnce(heaviest);

            for (var i = all.Count - 1; i >= 0; i--)
            {
                if (DropFirstPresent(all[i], "best_for", "format_line", "meta_chips", "badges", "category",
                        "purchase_note", "section_heading", "interval", "duration_months"))
                {
                    all[i]["truncated"] = true;
                    return true;
                }
            }

            if (includeSectionDescriptions)
            {
                includeSectionDescriptions = false;
                return true;
            }

            var largest = new[] { shownCourses, shownPackages, shownAddOns }.OrderByDescending(list => list.Count).First();
            if (largest.Count > 0)
            {
                largest.RemoveAt(largest.Count - 1);
                return true;
            }

            if (knownPackages.Count > 0)
            {
                knownPackages = new List<Dictionary<string, object?>>();
                return true;
            }

            if (sectionCopy.Count > 0)
            {
                sectionCopy.Clear();
                return true;
            }

            return false;
        }

        var text = JsonSerializer.Serialize(BuildPayload(), Wire);
        while (text.Length > MaxResultChars && Reduce())
        {
            text = JsonSerializer.Serialize(BuildPayload(), Wire);
        }

        using var document = JsonDocument.Parse(text);
        return new AiToolExecutionResult(AiToolOutcome.Success, document.RootElement.Clone());
    }

    private static string ReadArg(JsonElement args, string name)
    {
        // A null (or any non-string) value counts as absent.
        if (args.ValueKind != JsonValueKind.Object
            || !args.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return (element.GetString() ?? string.Empty).Trim();
    }

    /// <summary>English keywords of a topic: letters and digits, minus words that name no package.</summary>
    private static string[] TopicTokens(string topic)
    {
        if (topic.Length == 0) return [];

        var cleaned = new string(topic.Select(ch => char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ').ToArray());
        return cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => (token.Length >= 2 || char.IsDigit(token[0])) && !StopWords.Contains(token))
            .Distinct()
            .Take(MaxTopicTokens)
            .ToArray();
    }

    /// <summary>
    /// Score of one entry against the request, 0 when it does not match. A supplied code must hit (an
    /// exact code scores highest); topic keywords rank by how many of them hit, ANY one is enough.
    /// </summary>
    private static (int Score, bool CodeExact) MatchEntry(string code, string[] tokens, string entryCode, params string?[] fields)
    {
        if (code.Length == 0 && tokens.Length == 0) return (1, false);

        var normalisedCode = Normalise(entryCode);
        var haystacks = fields.Select(Normalise).Where(field => field.Length > 0).Append(normalisedCode).ToArray();
        var score = 0;
        var exact = false;

        if (code.Length > 0)
        {
            if (normalisedCode == code)
            {
                score += 4;
                exact = true;
            }
            else if (normalisedCode.Contains(code, StringComparison.Ordinal))
            {
                score += 3;
            }
            else if (haystacks.Any(h => h.Contains(code, StringComparison.Ordinal)))
            {
                score += 1;
            }
            else
            {
                return (0, false);
            }
        }

        if (tokens.Length > 0)
        {
            var hits = tokens.Count(token => haystacks.Any(h => h.Contains(token, StringComparison.Ordinal)));
            // A topic is only a filter when no exact code was given; an exact code must never be discarded.
            if (hits == 0 && code.Length == 0) return (0, false);
            score += hits;
        }

        return (score, exact);
    }

    /// <summary>
    /// A plan the website sells: an admin-placed overlay section, or (the static website definitions
    /// approximated) a product category that is not a legacy monthly or yearly subscription.
    /// </summary>
    private static bool IsWebsitePlan(string code, string? productCategory, JsonObject? entry)
    {
        if (SectionKeyOf(entry) is not null) return true;
        return !string.IsNullOrWhiteSpace(productCategory) && !LegacyPlanCodes.Contains(CatalogCodes.Normalize(code));
    }

    /// <summary>
    /// The overlay entry for a billing code (alias-aware). A legacy add-on row that shares an aliased
    /// plan code is plan-only and never takes the plan package's copy (same rule as the admin editor).
    /// </summary>
    private static JsonObject? FindEntry(JsonObject? byCode, string code, bool isAddOn)
    {
        if (byCode is null) return null;
        var candidates = CatalogCodes.Candidates(code);
        if (isAddOn && candidates.Count > 1) return null;

        foreach (var candidate in candidates)
        {
            if (byCode[candidate] is JsonObject entry) return entry;
        }

        return null;
    }

    private static string? SectionKeyOf(JsonObject? entry)
    {
        var key = CatalogDoc.ReadEntryText(entry, "section")?.ToLowerInvariant();
        return key is not null && CatalogCodes.SectionKeys.Contains(key) ? key : null;
    }

    // Mirrors the admin editor's PackageFor(plan): the link by BillingPlanId first, then by code.
    private static string? PlanFeatureJson(List<LinkedPackage> linked, string planId, string planCode)
    {
        var candidates = CatalogCodes.Candidates(planCode);
        var match = linked.FirstOrDefault(p => p.PlanId == planId)
            ?? linked.FirstOrDefault(p => p.AddOnId is null && candidates.Contains(CatalogCodes.Normalize(p.Code)));
        return match?.FeaturesJson;
    }

    // Mirrors the admin editor's PackageFor(add-on): the link by BillingAddOnId first, then by code.
    private static string? AddOnFeatureJson(List<LinkedPackage> linked, string addOnId, string addOnCode)
    {
        var normalised = CatalogCodes.Normalize(addOnCode);
        var match = linked.FirstOrDefault(p => p.AddOnId == addOnId)
            ?? linked.FirstOrDefault(p => p.PlanId is null && CatalogCodes.Normalize(p.Code) == normalised);
        return match?.FeaturesJson;
    }

    /// <summary>
    /// What a package includes. The overlay wins (an explicit empty list means "show none", as on the
    /// page), then the linked ContentPackage bullets the admin save mirrors to, and the add-on's own
    /// AiFeaturesJson last because it goes stale after an overlay edit.
    /// </summary>
    private static List<string>? ResolveFeatures(JsonObject? entry, string? linkedFeaturesJson, string? aiFeaturesJson)
        => CatalogDoc.ReadEntryStrings(entry, "features") ?? ParseStrings(linkedFeaturesJson) ?? ParseStrings(aiFeaturesJson);

    /// <summary>
    /// An Ultimate plan's inclusions always carry the Basic English gift line, right after the first line (the
    /// complete A-Z course), even when an older admin overlay saved a list without it. A plan with no copy at
    /// all stays without a list (the <c>free_gift</c> field still states the gift).
    /// </summary>
    private static List<string>? WithUltimateGift(string planCode, List<string>? features)
    {
        if (features is null || !UltimatePolicy.GrantsBasicEnglish(planCode)) return features;
        if (features.Any(f => f.Contains("Basic English", StringComparison.OrdinalIgnoreCase))) return features;
        var withGift = new List<string>(features);
        withGift.Insert(Math.Min(1, withGift.Count), $"{UltimatePolicy.BasicEnglishGiftTitle}\n{UltimatePolicy.BasicEnglishGiftDescription}");
        return withGift;
    }

    // Mirrors LearnerService.ResolveAiPackageGroup: admin-configured group wins, else the code prefix.
    private static string GroupFromCode(string code)
    {
        if (code.StartsWith("pkg_listening", StringComparison.OrdinalIgnoreCase)) return "listening";
        if (code.StartsWith("pkg_reading", StringComparison.OrdinalIgnoreCase)) return "reading";
        if (code.StartsWith("pkg_writing", StringComparison.OrdinalIgnoreCase)) return "writing";
        if (code.StartsWith("pkg_speaking", StringComparison.OrdinalIgnoreCase)) return "speaking";
        if (code.StartsWith("pkg_mock", StringComparison.OrdinalIgnoreCase)) return "mock";
        return "full";
    }

    // Website section KEY for an ai_package group (Packages 30-32 sit in "ai"; the rest follow their skill).
    private static string SectionForGroup(string group) => group switch
    {
        "listening" => "listening",
        "reading" => "reading",
        "writing" => "writing-ai",
        "speaking" => "speaking-ai",
        "mock" => "mock",
        _ => "ai",
    };

    private static string CurrencyOf(string? currency) => string.IsNullOrEmpty(currency) ? "GBP" : currency;

    /// <summary>Description, inclusions and the other overlay copy. Anything clipped says <c>truncated</c>.</summary>
    private static void ApplyCopy(Dictionary<string, object?> item, JsonObject? entry, string? rowDescription, List<string>? features)
    {
        var truncated = false;

        var description = CatalogDoc.ReadEntryText(entry, "description") ?? rowDescription?.Trim();
        if (!string.IsNullOrEmpty(description) && description.Length > MaxDescription)
        {
            description = CutAt(description, MaxDescription);
            truncated = true;
        }

        item["description"] = string.IsNullOrEmpty(description) ? null : description;

        var list = new List<string>();
        var source = features ?? new List<string>();
        if (source.Count > MaxFeatures) truncated = true;
        foreach (var feature in source.Take(MaxFeatures))
        {
            var text = feature.Trim();
            if (text.Length == 0) continue;
            if (text.Length > MaxFeatureText)
            {
                text = CutAt(text, MaxFeatureText);
                truncated = true;
            }

            list.Add(text);
        }

        item["features"] = list;

        if (entry?["packageNo"] is JsonValue number && number.TryGetValue<int>(out var packageNo))
        {
            item["package_no"] = packageNo;
        }

        item["category"] = CatalogDoc.ReadEntryText(entry, "category");
        item["format_line"] = CatalogDoc.ReadEntryText(entry, "formatLine");
        item["best_for"] = CatalogDoc.ReadEntryText(entry, "bestFor");
        item["badges"] = CatalogDoc.ReadEntryStrings(entry, "badges") ?? new List<string>();
        item["meta_chips"] = CatalogDoc.ReadEntryStrings(entry, "metaChips") ?? new List<string>();

        if (truncated) item["truncated"] = true;
    }

    private static List<string>? ParseStrings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                var text = item.GetString();
                if (!string.IsNullOrWhiteSpace(text)) list.Add(text.Trim());
            }

            return list.Count > 0 ? list : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int Measure(Dictionary<string, object?> item) => JsonSerializer.Serialize(item, Wire).Length;

    /// <summary>Characters of shrinkable copy (inclusions, and a description above its floor).</summary>
    private static int CopyWeight(Dictionary<string, object?> item)
    {
        var weight = 0;
        if (item.TryGetValue("features", out var features) && features is List<string> list)
        {
            weight += list.Sum(f => f.Length);
        }

        if (item.TryGetValue("description", out var description)
            && description is string text
            && text.Length > MinDescription + 3)
        {
            weight += text.Length;
        }

        return weight;
    }

    /// <summary>One step: drop the last inclusion, else clip the description. Marks the item truncated.</summary>
    private static bool ShrinkOnce(Dictionary<string, object?> item)
    {
        if (item.TryGetValue("features", out var features) && features is List<string> list && list.Count > 0)
        {
            list.RemoveAt(list.Count - 1);
            item["truncated"] = true;
            return true;
        }

        if (item.TryGetValue("description", out var description)
            && description is string text
            && text.Length > MinDescription + 3)
        {
            item["description"] = CutAt(text, Math.Max(MinDescription, text.Length * 2 / 3));
            item["truncated"] = true;
            return true;
        }

        return false;
    }

    private static void ShrinkToFit(Dictionary<string, object?> item, int limit)
    {
        while (Measure(item) > limit)
        {
            if (ShrinkOnce(item)) continue;
            if (DropFirstPresent(item, "best_for", "format_line", "meta_chips", "badges", "category",
                    "purchase_note", "section_heading", "interval", "duration_months"))
            {
                item["truncated"] = true;
                continue;
            }

            break;
        }
    }

    private static bool DropFirstPresent(Dictionary<string, object?> item, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (item.Remove(key)) return true;
        }

        return false;
    }

    private static string CutAt(string text, int max)
    {
        if (text.Length <= max) return text;

        // Never cut between the two halves of a surrogate pair.
        var cut = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..cut].TrimEnd() + "...";
    }

    /// <summary>Letters and digits only, lower-case: "quick check", "quick-check" and "pkg_quick_check" align.</summary>
    private static string Normalise(string? value) =>
        string.IsNullOrEmpty(value)
            ? string.Empty
            : new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
