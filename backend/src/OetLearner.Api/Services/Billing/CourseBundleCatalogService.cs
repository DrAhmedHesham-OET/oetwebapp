using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

// ── Wire contract of GET /v1/catalog/bundles (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 6) ─────────────────
// One response drives the public website, the web app and the native shells. Property order is the JSON order.

public sealed record CatalogBundleResponse(
    string CatalogVersion,
    string Currency,
    IReadOnlyList<CatalogBundleProfession> Professions,
    IReadOnlyList<CatalogBundleFormat> Formats,
    IReadOnlyList<CatalogBundleFamily> Families,
    CatalogBundleAddOns AddOns,
    IReadOnlyList<CatalogClassicUpgrade> ClassicUpgrades);

/// <summary>Pay-the-difference move from a Classic course to its upgrade (Classic to Full OET Course, Classic Nursing to Nursing Premium); <c>Difference</c> is the live price gap.</summary>
public sealed record CatalogClassicUpgrade(string FromCode, string ToCode, string ToName, decimal Difference);

public sealed record CatalogBundleProfession(string Id, string Label, IReadOnlyList<string> Formats);

public sealed record CatalogBundleFormat(string Id, string Label);

public sealed record CatalogBundleFamily(string Id, string Title, IReadOnlyList<CatalogBundleCard> Bundles);

public sealed record CatalogBundleCard(
    string Code,
    string Family,
    int Tier,
    string Profession,
    string Name,
    decimal Price,
    string Currency,
    int AccessMonths,
    bool Recommended,
    string? Badge,
    string Description,
    bool TutorBookPermanent,
    IReadOnlyList<CatalogBundleItem> Included,
    IReadOnlyList<CatalogBundleUpgrade> Upgrades,
    CatalogBundleAddOnLinks AddOnLinks,
    string? BestFor = null);

/// <summary><c>Value</c> is an integer, the string <c>"unlimited"</c>, or null for a line that is not a count.</summary>
public sealed record CatalogBundleItem(
    string Key,
    string Label,
    string? Detail,
    object? Value,
    IReadOnlyList<string> Formats);

public sealed record CatalogBundleUpgrade(string ToCode, string ToName, decimal Difference);

public sealed record CatalogBundleAddOnLinks(string Writing, string Speaking);

public sealed record CatalogBundleAddOns(
    IReadOnlyList<CatalogBundleAddOn> Writing,
    IReadOnlyList<CatalogBundleAddOn> Speaking);

public sealed record CatalogBundleAddOn(string Code, string Name, int Quantity, decimal Price);

/// <summary>
/// Builds the public Full Course / Crash Course bundle catalog from the live <c>BillingPlans</c> rows (price,
/// currency, access, counts, name, description) and the website-package overlay (names, descriptions, badges).
/// The code table below only says which plan code is which tier of which family and profession; a plan that is
/// missing, hidden, inactive or still a draft is simply left out (a profession without a visible Ultimate shows
/// two tiers). Pure read: nothing is written, no AI provider is called, no provider or model name is exposed.
/// </summary>
public static class CourseBundleCatalogService
{
    private const string Gbp = "GBP";
    private const string RecommendedBadge = "Recommended";

    private sealed record BundleDef(string Code, string Family, int Tier, string Profession);

    // Course category id, label and plan-code suffix (docs/FULL-CRASH-BUNDLES-2026-10-29.md sections 1 and 3).
    private static readonly (string Id, string Label, string Suffix)[] ProfessionTable =
    [
        ("medicine", "Medicine", "medicine"),
        ("nursing", "Nursing", "nursing"),
        ("pharmacy", "Pharmacy", "pharmacy"),
        ("physiotherapy", "Physiotherapy", "physiotherapy"),
        ("other-allied-health", "Modified Allied Health", "allied-health"),
    ];

    // Full family: tier 1 Practice, tier 2 TutorBook, tier 3 Ultimate (code prefix, then the profession suffix).
    private static readonly string[] FullPrefixes = ["full-practice-", "full-tutorbook-", "ultimate-"];

    // Crash family: tier 1 Essential, tier 2 + 5 Letters, tier 3 + TutorBook (one plan for every profession).
    private static readonly string[] CrashCodes = ["crash-essential", "crash-letters", "crash-complete"];

    // Built-in descriptions (the brief's wording), used only while neither the overlay nor the plan row has one.
    // Final v4 brief (29 Oct 2026): the wording of the three hero posters. Plain text; <see cref="Emphasize"/> adds the bold markers.
    private static readonly string[] FullCopy =
    [
        "A complete recorded OET course with personal feedback and website practice.",
        "Everything in the Full OET Course, plus the 2026 TutorBook of Recalls.",
        "Everything in the Complete OET Bundle, plus unlimited eligible website practice and the Basic English Course as a free gift.",
    ];

    // Built-in "Best for" lines (card simplification, owner spec 1 Dec 2026, page 17), used only while the overlay has none.
    private static readonly string[] FullBestFor =
    [
        "Guided learning with exam-style practice.",
        "Complete preparation with recent recalls.",
        "Unlimited practice and long-term preparation.",
    ];

    private const string CrashBestFor = "Candidates with limited preparation time.";

    private static readonly string[] CrashCopy =
    [
        "The full recorded Crash Course with website practice.",
        "Everything in Full Crash Essential, plus personal Writing correction by Dr Ahmed Hesham.",
        "Everything in Full Crash + 5 Personal Writing Assessments, plus the 2026 TutorBook of Recalls.",
    ];

    // The benefit phrases shown in bold on every surface. They are marked here, once, as `**phrase**` (the website and the
    // web app render the markers); the longest phrase wins so a shorter one never splits it. Stored copy stays plain text.
    private static readonly string[] EmphasisPhrases =
    [
        "5 personal Writing letters assessed by Dr Ahmed Hesham",
        "5 personal Writing letters by Dr Ahmed Hesham",
        "1 private Speaking session with an Expert Tutor",
        "unlimited eligible website practice",
        "Basic English Course as a free gift",
        "10 full recall-based exams",
        "2026 TutorBook of Recalls",
        "permanent updates",
        "website practice",
        "SAMI 24/7",
        "12 months",
    ];

    private static readonly System.Text.RegularExpressions.Regex EmphasisPattern = new(
        string.Join("|", EmphasisPhrases.OrderByDescending(p => p.Length).Select(System.Text.RegularExpressions.Regex.Escape)),
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Wraps the benefit phrases of a description in <c>**</c> markers (idempotent: already-marked text is left alone).</summary>
    internal static string Emphasize(string description)
        => description.Contains("**", StringComparison.Ordinal)
            ? description
            : EmphasisPattern.Replace(description, "**$0**");

    // The separate Writing / Speaking packages offered under each bundle, smallest first.
    private static readonly (string Key, string Label)[] AddOnTiers =
    [
        ("starter", "Starter"),
        ("standard", "Standard"),
        ("pro", "Pro"),
    ];

    private static readonly string[] Both = ["computer", "paper"];
    private static readonly string[] ComputerOnly = ["computer"];
    private static readonly string[] PaperOnly = ["paper"];

    private static readonly CatalogBundleAddOnLinks Links = new(
        "/ai-packages?tab=separate&skill=writing",
        "/ai-packages?tab=separate&skill=speaking");

    private static readonly IReadOnlyList<CatalogBundleProfession> Professions =
        ProfessionTable.Select(p => new CatalogBundleProfession(p.Id, p.Label, ExamFormatPolicy.FormatsFor(p.Id))).ToList();

    private static readonly IReadOnlyList<CatalogBundleFormat> Formats =
    [
        new CatalogBundleFormat("computer", "Computer-Based"),
        new CatalogBundleFormat("paper", "Paper-Based"),
    ];

    // Tier-major so that, for any one profession, the array order is the tier order.
    private static readonly IReadOnlyList<BundleDef> Definitions = BuildDefinitions();

    private static List<BundleDef> BuildDefinitions()
    {
        var list = new List<BundleDef>();
        for (var tier = 0; tier < FullPrefixes.Length; tier++)
        {
            foreach (var profession in ProfessionTable)
            {
                list.Add(new BundleDef(FullPrefixes[tier] + profession.Suffix, "full", tier + 1, profession.Id));
            }
        }

        for (var tier = 0; tier < CrashCodes.Length; tier++)
        {
            list.Add(new BundleDef(CrashCodes[tier], "crash", tier + 1, "all"));
        }

        return list;
    }

    public static async Task<CatalogBundleResponse> BuildAsync(LearnerDbContext db, CancellationToken ct)
    {
        var planCodes = Definitions.Select(d => d.Code).ToArray();
        var planRows = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft && planCodes.Contains(p.Code))
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Price)
            .ToListAsync(ct);
        var plans = new Dictionary<string, BillingPlan>(StringComparer.Ordinal);
        foreach (var row in planRows) plans.TryAdd(row.Code, row);

        var addOnCodes = AddOnTiers
            .SelectMany(t => new[] { $"pkg_writing_{t.Key}", $"pkg_speaking_{t.Key}" })
            .ToArray();
        var addOnRows = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active && addOnCodes.Contains(a.Code))
            .ToListAsync(ct);

        // Only the entries of the plans shown below are ever read, so unreleased overlay copy cannot leak.
        var presentationJson = await db.RuntimeSettings.AsNoTracking()
            .Where(r => r.Id == "default")
            .Select(r => r.CatalogPresentationJson)
            .FirstOrDefaultAsync(ct);
        var overlays = CatalogPresentationDocument.WebsitePackagesByCode(CatalogPresentationDocument.Parse(presentationJson));

        var cards = new List<CatalogBundleCard>();
        foreach (var def in Definitions)
        {
            if (!plans.TryGetValue(def.Code, out var plan)) continue;
            cards.Add(BuildCard(def, plan, overlays?[def.Code] as JsonObject));
        }

        var withUpgrades = cards.Select(c => c with { Upgrades = BuildUpgrades(c, cards) }).ToList();
        var families = new List<CatalogBundleFamily>
        {
            new("full", "Full OET Courses", withUpgrades.Where(c => c.Family == "full").ToList()),
            new("crash", "Full Crash Courses", withUpgrades.Where(c => c.Family == "crash").ToList()),
        };
        var addOns = new CatalogBundleAddOns(BuildAddOns(addOnRows, "writing"), BuildAddOns(addOnRows, "speaking"));

        // catalogVersion = first 12 hex characters of SHA-256 over the canonical JSON of everything else, so a client
        // (or the website's live refresh) can tell in one comparison whether anything changed.
        var canonical = JsonSupport.Serialize(new
        {
            Currency = Gbp,
            Professions,
            Formats,
            Families = families,
            AddOns = addOns,
        });
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)), 0, 6).ToLowerInvariant();

        return new CatalogBundleResponse(
            version, Gbp, Professions, Formats, families, addOns, await BuildClassicUpgradesAsync(db, ct));
    }

    private static async Task<IReadOnlyList<CatalogClassicUpgrade>> BuildClassicUpgradesAsync(LearnerDbContext db, CancellationToken ct)
    {
        var pairs = CourseBundlePolicy.ClassicUpgradePairs().ToList();
        var codes = pairs.SelectMany(pair => new[] { pair.FromCode, pair.ToCode }).Distinct().ToArray();
        var rows = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft && codes.Contains(p.Code))
            .Select(p => new { p.Code, p.Name, p.Price })
            .ToListAsync(ct);
        var byCode = rows.GroupBy(r => r.Code, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return pairs
            .Where(pair => byCode.ContainsKey(pair.FromCode) && byCode.ContainsKey(pair.ToCode)
                && byCode[pair.ToCode].Price > byCode[pair.FromCode].Price)
            .Select(pair => new CatalogClassicUpgrade(
                pair.FromCode, pair.ToCode, byCode[pair.ToCode].Name, byCode[pair.ToCode].Price - byCode[pair.FromCode].Price))
            .ToList();
    }

    private static CatalogBundleCard BuildCard(BundleDef def, BillingPlan plan, JsonObject? overlay)
    {
        var (recommended, badge) = ReadBadge(def, overlay);
        var name = CatalogPresentationDocument.ReadEntryText(overlay, "name") ?? plan.Name;
        var description = CatalogPresentationDocument.ReadEntryText(overlay, "description")
            ?? (string.IsNullOrWhiteSpace(plan.Description) ? null : plan.Description.Trim())
            ?? (def.Family == "full" ? FullCopy[def.Tier - 1] : CrashCopy[def.Tier - 1]);

        // TutorBook access and updates outlive the course on the new TutorBook tiers (brief: "Permanent").
        var tutorBookPermanent = plan.BundledTutorBook && (def.Family == "full" ? def.Tier >= 2 : def.Tier == 3);

        return new CatalogBundleCard(
            def.Code,
            def.Family,
            def.Tier,
            def.Profession,
            name,
            plan.Price,
            string.IsNullOrEmpty(plan.Currency) ? Gbp : plan.Currency,
            AccessMonths(plan),
            recommended,
            badge,
            Emphasize(description),
            tutorBookPermanent,
            BuildIncluded(def, plan, tutorBookPermanent),
            Array.Empty<CatalogBundleUpgrade>(),
            Links,
            CatalogPresentationDocument.ReadEntryText(overlay, "bestFor")
                ?? (def.Family == "full" ? FullBestFor[def.Tier - 1] : CrashBestFor));
    }

    /// <summary>
    /// The overlay's badges and <c>featured</c> decide the recommendation (admin: Billing > Pricing > Packages).
    /// Only while the overlay says nothing about either does the built-in default apply: the middle Full tier and
    /// Crash + TutorBook. An explicit empty badge list or <c>featured: false</c> removes it.
    /// </summary>
    private static (bool Recommended, string? Badge) ReadBadge(BundleDef def, JsonObject? overlay)
    {
        var badges = CatalogPresentationDocument.ReadEntryStrings(overlay, "badges");
        bool? featured = null;
        if (overlay?["featured"] is JsonValue flag && flag.TryGetValue<bool>(out var parsed)) featured = parsed;

        var marker = badges?.FirstOrDefault(b => string.Equals(b, RecommendedBadge, StringComparison.OrdinalIgnoreCase));
        if (marker is not null || featured == true) return (true, marker ?? RecommendedBadge);
        if (badges is { Count: > 0 }) return (false, badges[0]);

        var builtIn = badges is null && featured is null && (def.Family == "full" ? def.Tier == 2 : def.Tier == 3);
        if (builtIn) return (true, RecommendedBadge);
        return (false, null);
    }

    /// <summary>
    /// The access the plan really grants, mirroring <c>SubscriptionBundleInitializer</c>: Ultimate is twelve calendar
    /// months, every other plan is its access days clamped to the 180-day ceiling (blank or zero = the ceiling).
    /// </summary>
    private static int AccessMonths(BillingPlan plan)
    {
        if (UltimateCoursePolicy.IsUltimatePlanCode(plan.Code)) return UltimateCoursePolicy.AccessMonths;

        var ceiling = SubscriptionBundleInitializer.MaxAccessDurationDays;
        var days = plan.AccessDurationDays <= 0 ? ceiling : Math.Min(plan.AccessDurationDays, ceiling);
        return Math.Max(1, (int)Math.Round(days / 30.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// "What is included", built from the plan columns in the contract's key order with the brief's exact wording.
    /// Zero or absent items are omitted; Ultimate shows "unlimited" for the four website lines by plan code.
    /// </summary>
    private static List<CatalogBundleItem> BuildIncluded(BundleDef def, BillingPlan plan, bool tutorBookPermanent)
    {
        var unlimited = UltimateCoursePolicy.IsUltimatePlanCode(plan.Code);
        // Product rule 5 Dec 2026: only Medicine and Nursing are offered Paper-Based (the Crash family, profession "all", serves both and the
        // reader's own profession decides). A card built for any other profession carries no Paper-only line and offers Computer-Based only.
        var paperOffered = def.Profession == "all" || ExamFormatPolicy.IsPaperEligible(def.Profession);
        var cardFormats = paperOffered ? Both : ComputerOnly;
        var items = new List<CatalogBundleItem>
        {
            new CatalogBundleItem(
                "course",
                def.Family == "crash" ? "Full recorded Crash Course + materials" : "Full recorded course, videos & study materials",
                null,
                null,
                cardFormats),
        };

        // Human service (personally assessed by Dr Ahmed Hesham, an expert tutor) is labelled apart from the website
        // assessments, and a website assessment is never presented as human-marked (v4 brief, 29 Oct 2026).
        AddCount(items, "personal_letters", "Personal Writing Letters", "Personally assessed by Dr Ahmed Hesham", plan.BundledWritingAssessments, false, cardFormats);
        AddCount(items, "private_session", "Private Speaking Session with an Expert Tutor", null, plan.BundledSpeakingSessions, false, cardFormats);
        AddCount(items, "website_writing", "Website Writing Assessments", null, plan.WebsiteWritingAssessments, unlimited, cardFormats);
        AddCount(items, "website_speaking", "Website Speaking Cards", "Live Virtual Patient Speaking Practice", plan.WebsiteSpeakingCards, unlimited, cardFormats);
        AddCount(items, "website_listening", "Website Listening Exams", "Computer-Based", plan.WebsiteListeningExams, unlimited, ComputerOnly);
        AddCount(items, "website_reading", "Website Reading Exams", "Computer-Based", plan.WebsiteReadingExams, unlimited, ComputerOnly);

        // The two Paper-Based lines ride with website Writing: a Paper candidate has no website Listening or Reading
        // exams, so these replace them (the card never shows a negative "No online Listening or Reading" line).
        if (paperOffered && (unlimited || plan.WebsiteWritingAssessments > 0))
        {
            items.Add(new CatalogBundleItem(
                "paper_resources",
                "Paper-oriented Listening & Reading resources",
                "Recorded lessons, study materials and printable preparation",
                null,
                PaperOnly));
            items.Add(new CatalogBundleItem(
                "handwritten_upload",
                "Handwritten Writing letter upload",
                "Image or PDF with verified text extraction",
                null,
                PaperOnly));
        }

        if (plan.BundledTutorBook)
        {
            items.Add(new CatalogBundleItem(
                "tutorbook",
                "TutorBook of Recalls",
                tutorBookPermanent
                    ? "10 full recall-based exams, model answers, scripts & rationales, permanent updates"
                    : "10 full recall-based exams, model answers, scripts & rationales",
                null,
                cardFormats));
        }

        if (plan.BundledBasicEnglish || unlimited)
        {
            items.Add(new CatalogBundleItem("basic_english", "Basic English Course (gift)", null, null, cardFormats));
        }

        if (unlimited || CompanionPackagePolicy.IsEligible(plan.ProductCategory, plan.Code))
        {
            items.Add(new CatalogBundleItem("sami", "SAMI 24/7", null, null, cardFormats));
        }

        return items;
    }

    private static void AddCount(
        List<CatalogBundleItem> items,
        string key,
        string label,
        string? detail,
        int count,
        bool unlimited,
        string[] formats)
    {
        if (unlimited) items.Add(new CatalogBundleItem(key, label, detail, "unlimited", formats));
        else if (count > 0) items.Add(new CatalogBundleItem(key, label, detail, count, formats));
    }

    /// <summary>
    /// Higher tiers of the same family and profession, priced as the live difference (the plan_upgrade quote charges
    /// the same full difference): Full 25/55/80 and Crash 25/25/50 at the current prices.
    /// </summary>
    private static List<CatalogBundleUpgrade> BuildUpgrades(CatalogBundleCard card, IReadOnlyList<CatalogBundleCard> all)
        => all
            .Where(t => t.Family == card.Family && t.Profession == card.Profession && t.Tier > card.Tier && t.Price > card.Price)
            .OrderBy(t => t.Tier)
            .Select(t => new CatalogBundleUpgrade(t.Code, t.Name, t.Price - card.Price))
            .ToList();

    private static List<CatalogBundleAddOn> BuildAddOns(IReadOnlyCollection<BillingAddOn> rows, string skill)
    {
        var list = new List<CatalogBundleAddOn>();
        foreach (var tier in AddOnTiers)
        {
            var code = $"pkg_{skill}_{tier.Key}";
            var row = rows.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.Ordinal));
            if (row is null) continue;

            var quantity = AddOnQuantity(row, skill);
            if (quantity > 0) list.Add(new CatalogBundleAddOn(row.Code, tier.Label, quantity, row.Price));
        }

        return list;
    }

    /// <summary>
    /// Letters or cards in a package: <c>writing_items</c> / <c>speaking_items</c> when stored, otherwise the dedicated
    /// credits divided by the credits one activity costs, otherwise the add-on's own granted count.
    /// </summary>
    private static int AddOnQuantity(BillingAddOn row, string skill)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(row.GrantEntitlementsJson) ? "{}" : row.GrantEntitlementsJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty(skill + "_items", out var items)
                    && items.ValueKind == JsonValueKind.Number
                    && items.TryGetInt32(out var itemCount)
                    && itemCount > 0)
                {
                    return itemCount;
                }

                if (root.TryGetProperty(skill + "_only_credits", out var credits)
                    && credits.ValueKind == JsonValueKind.Number
                    && credits.TryGetInt32(out var creditCount)
                    && creditCount > 0)
                {
                    return creditCount / Math.Max(1, AiGradingCreditCost.CreditsPerActivity(skill));
                }
            }
        }
        catch (JsonException)
        {
            // Unreadable grant JSON: fall through to the add-on's own granted count.
        }

        return skill == "writing" ? row.LettersGranted : row.SessionsGranted;
    }
}
