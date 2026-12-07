using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.AdsFunnel;

public sealed record AdsSubTabConfig(string Id, bool Visible = true);

public sealed record AdsSectionConfig(string Id, bool Visible = true, bool ComingSoon = false, List<AdsSubTabConfig>? SubTabs = null);

public sealed record AdsListItemConfig(string Code, string Kind, string? Label = null, bool Visible = true);

public sealed record AdsListConfig(string SectionId, string? SubTabId, string ProfessionId, string Format, List<AdsListItemConfig> Items);

public sealed record AdsLandingConfig(List<AdsSectionConfig> Sections, List<AdsListConfig> Lists, bool MocksEnabled = false);

public sealed record AdsLandingSettingsRequest(string? CurrencyMode, AdsLandingConfig? Config);

/// <summary>
/// The public ads landing page data (docs/ADS-FUNNEL-2026-12-01.md sections 3, 4, 7.1 and 7.12): the featured, eligible products
/// of the ONE catalogue with live prices converted to the visitor's display currency, and the Ads Landing Page Manager settings.
/// Prices, names and status always come from the live <c>BillingPlans</c> / <c>BillingAddOns</c> rows; a missing, inactive or
/// hidden code is silently left out, never shown with a stale price.
/// </summary>
public sealed class AdsLandingService(LearnerDbContext db, IPayableAmountService payableAmounts, IMemoryCache cache, TimeProvider clock, IPaymentGatewayCatalog gatewayCatalog)
{
    // Seven since 5 Dec 2026: Individual Skills carries six products plus the Listening & Reading Pro bundle (owner brief 5 Dec 2026).
    public const int MaxItemsPerList = 7;
    public static readonly string[] Labels = ["recommended", "ultimate", "best_value", "recall_based", "bundle"];
    private static readonly string[] CurrencyModes = ["local", "usd"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly (string Id, string Label)[] Professions =
    [
        (CourseCategoryResolver.Medicine, "Medicine"),
        (CourseCategoryResolver.Nursing, "Nursing"),
        (CourseCategoryResolver.Pharmacy, "Pharmacy"),
        (CourseCategoryResolver.Physiotherapy, "Physiotherapy"),
        (CourseCategoryResolver.OtherAlliedHealth, "Modified Allied Health Professions"),
    ];

    private static readonly IReadOnlyDictionary<string, string> SectionLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["courses"] = "Courses", ["skills"] = "Individual Skills", ["assessments"] = "Assessment Packages", ["mocks"] = "Mock Exams",
    };

    private static readonly IReadOnlyDictionary<string, string> SubTabLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["full"] = "Full Courses", ["crash"] = "Crash Courses",
    };

    // ── Defaults (spec pages 7-10) ───────────────────────────────────────

    public static AdsLandingConfig Defaults()
    {
        static AdsListItemConfig Item(string code, string? label = null)
            => new(code, code.StartsWith("pkg_", StringComparison.Ordinal) ? "addon" : "plan", label);

        static List<AdsListItemConfig> FullLadder(string condensed, string suffix) =>
        [
            Item(condensed), Item($"full-practice-{suffix}"), Item($"full-tutorbook-{suffix}", "recommended"), Item($"ultimate-{suffix}", "ultimate"),
        ];

        var lists = new List<AdsListConfig>
        {
            new("courses", "full", CourseCategoryResolver.Medicine, "all", FullLadder("full-condensed-medicine", "medicine")),
            new("courses", "full", CourseCategoryResolver.Pharmacy, "all", FullLadder("full-pharmacy", "pharmacy")),
            new("courses", "full", CourseCategoryResolver.Physiotherapy, "all", FullLadder("full-physiotherapy", "physiotherapy")),
            new("courses", "full", CourseCategoryResolver.OtherAlliedHealth, "all", FullLadder("full-allied-health", "allied-health")),
            new("courses", "full", CourseCategoryResolver.Nursing, "all", [Item("full-nursing"), Item("full-nursing-premium", "recommended")]),
            new("courses", "crash", "all", "all", [Item("crash-essential"), Item("crash-letters"), Item("crash-complete", "recommended")]),
            new("skills", null, "all", "all",
            [
                Item("writing-crash"), Item("writing-crash-5", "recommended"), Item("speaking-crash"),
                Item("double-special"), Item("mega-special", "best_value"), Item("tutor-book", "recall_based"),
            ]),
            new("assessments", null, "all", "all",
            [
                Item("pkg_quick_check"), Item("pkg_exam_prep_pro"), Item("pkg_oet_mastery", "recommended"),
                // Writing / Speaking Ultimate replaced the Pro listings in these slots (owner brief 6 Dec 2026); the Pro products stay on sale elsewhere.
                Item("pkg_writing_ultimate"), Item("pkg_speaking_ultimate"),
                // One product, one SKU: Listening & Reading Pro is an Assessment Packages product (owner brief 6 Dec 2026), last in the list.
                // Computer-based only (FormatsFor), so it shows in the Computer-based list of every profession and never in a Paper-based one.
                Item("pkg_lr_pro", "bundle"),
            ]),
        };

        var sections = new List<AdsSectionConfig>
        {
            new("courses", true, false, [new("full"), new("crash")]),
            new("skills", true, false, []),
            new("assessments", true, false, []),
            new("mocks", true, true, []),
        };

        return new AdsLandingConfig(sections, lists, MocksEnabled: false);
    }

    /// <summary>Formats a product can be used for: website Listening / Reading packages are computer-based only.</summary>
    public static IReadOnlyList<string> FormatsFor(string code)
        => code == "pkg_lr_pro" || code.StartsWith("pkg_listening_", StringComparison.Ordinal) || code.StartsWith("pkg_reading_", StringComparison.Ordinal)
            ? ["computer"]
            : ["computer", "paper"];

    // ── Public landing payload ───────────────────────────────────────────

    public async Task<object> GetLandingAsync(string? country, string? timeZone, string? language, HttpContext http, CancellationToken ct)
    {
        var row = await db.AdsLandingSettingsRows.AsNoTracking().FirstOrDefaultAsync(r => r.Id == "default", ct);
        var mode = row is not null && CurrencyModes.Contains(row.CurrencyMode, StringComparer.Ordinal) ? row.CurrencyMode : "local";
        var config = ReadConfig(row?.ConfigJson) ?? Defaults();
        // Only currencies a live gateway charges as-is: the visitor pays exactly what the page shows (owner, 2 Dec 2026).
        var supported = await AdsCurrency.ChargeableCountryCurrenciesAsync(gatewayCatalog, db, ct);

        // Currency: the visitor's choice, the edge geo header, the browser time zone, the browser language; nothing -> USD.
        string? detected = null;
        var source = "none";
        var choice = Upper2(country);
        if (choice is not null) { detected = choice; source = "choice"; }
        else if ((Upper2(http.Request.Headers["CF-IPCountry"].ToString()) ?? Upper2(http.Request.Headers["X-Vercel-IP-Country"].ToString())) is { } geo)
        {
            detected = geo; source = "geo";
        }
        else if (AdsCurrency.CountryFromTimeZone(timeZone) is { } tzCountry) { detected = tzCountry; source = "timezone"; }
        else if (AdsCurrency.CountryFromLanguage(language) is { } langCountry) { detected = langCountry; source = "language"; }

        string currency;
        string? fallback = null;
        if (mode == "usd")
        {
            currency = AdsCurrency.Usd;
            fallback = "usd_mode";
        }
        else if (detected is null)
        {
            currency = AdsCurrency.Usd;
            fallback = "no_country";
        }
        else if (supported.TryGetValue(detected, out var local))
        {
            currency = local;
        }
        else
        {
            currency = AdsCurrency.Usd;
            fallback = "unsupported";
        }

        var body = await BuildBodyAsync(row?.UpdatedAt, config, currency, ct);
        if (body is null && currency != AdsCurrency.Usd)
        {
            currency = AdsCurrency.Usd;
            fallback = "rate_unavailable";
            body = await BuildBodyAsync(row?.UpdatedAt, config, currency, ct);
        }
        if (body is null)
        {
            // No rate at all (rare; logged by the FX service). Never show the GBP catalogue prices instead (owner, 2 Dec 2026):
            // the page asks the visitor to try again.
            throw ApiException.ServiceUnavailable("prices_unavailable", "Prices are being updated. Please try again in a moment.");
        }

        return new
        {
            currency = new
            {
                mode,
                country = detected,
                countrySource = source,
                code = currency,
                fxRate = body?.FxRate ?? 1m,
                fallbackReason = fallback,
                supportedCountries = supported
                    .Select(pair => new { code = pair.Key, name = AdsCurrency.CountryName(pair.Key), currency = pair.Value })
                    .ToList(),
            },
            // Each profession carries the formats it is offered (the shared allowlist: Medicine and Nursing both, every other profession
            // Computer-based only), so the page never has to guess and a profession added later is Computer-based until it is allowlisted.
            professions = Professions.Select(p => new { id = p.Id, label = p.Label, formats = ExamFormatPolicy.FormatsFor(p.Id) }).ToList(),
            formats = new[] { new { id = "computer", label = "Computer-based" }, new { id = "paper", label = "Paper-based" } },
            sections = body?.Sections ?? [],
            lists = body?.Lists ?? [],
            products = body?.Products ?? new Dictionary<string, object>(),
            // The Mock Exam Centre opens here only once its server release mode is public (brief section 02); until then the
            // section stays Coming Soon whatever the page setting says. Purchase happens in the Centre's own catalogue.
            mocks = new
            {
                enabled = config.MocksEnabled && MockExams.MockExamRelease.IsPublic,
                planned = new[] { "1 Full OET Mock", "3 Full OET Mocks", "5 Full OET Mocks" },
                url = MockExams.MockExamService.AppLink("/mock-exams"),
            },
        };
    }

    private static string? Upper2(string? value)
    {
        var v = (value ?? string.Empty).Trim().ToUpperInvariant();
        return v.Length == 2 && v.All(c => c is >= 'A' and <= 'Z') && v != "XX" ? v : null;
    }

    private sealed record LandingBody(List<object> Sections, List<object> Lists, Dictionary<string, object> Products, decimal FxRate, string BaseCurrency);

    /// <summary>Sections, eligible lists and priced products for one display currency (null = no conversion). Null when a rate is missing.</summary>
    private async Task<LandingBody?> BuildBodyAsync(DateTimeOffset? configVersion, AdsLandingConfig config, string? currency, CancellationToken ct)
    {
        var key = $"ads-landing:{configVersion?.UtcTicks ?? 0}:{currency ?? "-"}:{MockExams.MockExamRelease.Mode}";
        if (cache.TryGetValue(key, out LandingBody? cached)) return cached;

        var plans = (await db.BillingPlans.AsNoTracking()
                .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
                .ToListAsync(ct))
            .GroupBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var addOns = (await db.BillingAddOns.AsNoTracking()
                .Where(a => a.Status == BillingAddOnStatus.Active)
                .ToListAsync(ct))
            .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var sections = new List<object>();
        var lists = new List<object>();
        var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in config.Sections.Where(s => s.Visible && SectionLabels.ContainsKey(s.Id)))
        {
            var subTabs = (section.SubTabs ?? []).Where(t => t.Visible && SubTabLabels.ContainsKey(t.Id)).ToList();
            sections.Add(new
            {
                id = section.Id,
                label = SectionLabels[section.Id],
                visible = true,
                comingSoon = section.Id == "mocks"
                    ? !config.MocksEnabled || !MockExams.MockExamRelease.IsPublic || section.ComingSoon
                    : section.ComingSoon,
                subTabs = subTabs.Select(t => new { id = t.Id, label = SubTabLabels[t.Id] }).ToList(),
            });
            if (section.Id == "mocks" || section.ComingSoon) continue;

            var tabIds = section.Id == "courses" ? subTabs.Select(t => (string?)t.Id).ToList() : new List<string?> { null };
            foreach (var tabId in tabIds)
            {
                foreach (var (professionId, _) in Professions)
                {
                    // Product rule 5 Dec 2026: only Medicine and Nursing are offered Paper-Based. No Paper list is built for any other
                    // profession, so the landing payload carries no Paper course, package, price or purchase option for it.
                    foreach (var format in ExamFormatPolicy.FormatsFor(professionId))
                    {
                        var source = PickList(config.Lists, section.Id, tabId, professionId, format);
                        var items = new List<object>();
                        foreach (var item in source?.Items ?? [])
                        {
                            if (items.Count >= MaxItemsPerList) break;
                            if (!item.Visible || !FormatsFor(item.Code).Contains(format)) continue;
                            if (plans.TryGetValue(item.Code, out var plan))
                            {
                                if (!PlanFits(plan, professionId)) continue;
                                items.Add(new { code = plan.Code, kind = "plan", label = item.Label });
                                usedCodes.Add(plan.Code);
                            }
                            else if (addOns.TryGetValue(item.Code, out var addOn))
                            {
                                items.Add(new { code = addOn.Code, kind = "addon", label = item.Label });
                                usedCodes.Add(addOn.Code);
                            }
                        }
                        lists.Add(new { sectionId = section.Id, subTabId = tabId, professionId, format, items });
                    }
                }
            }
        }

        // Prices: the live catalogue price, converted once per product to the display currency.
        var products = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        decimal fxRate = 1m;
        var baseCurrency = "GBP";
        try
        {
            foreach (var code in usedCodes)
            {
                var (kind, name, price, priceCurrency, accessDays, professions) = plans.TryGetValue(code, out var plan)
                    ? ("plan", plan.Name, plan.Price, plan.Currency, plan.AccessDurationDays,
                        string.Equals(plan.Profession, "all", StringComparison.OrdinalIgnoreCase)
                            ? new[] { "all" }
                            : new[] { CourseCategoryResolver.Resolve(plan.Profession) })
                    : ("addon", addOns[code].Name, addOns[code].Price, addOns[code].Currency, addOns[code].DurationDays, new[] { "all" });
                baseCurrency = priceCurrency.ToUpperInvariant();

                var displayPrice = price;
                var displayCurrency = baseCurrency;
                if (currency is not null && !string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase))
                {
                    var converted = await payableAmounts.ConvertForDisplayAsync(price, baseCurrency, currency, ct);
                    displayPrice = converted.Amount;
                    displayCurrency = converted.Currency;
                    fxRate = converted.FxRate;
                }

                products[code] = new
                {
                    code,
                    kind,
                    name,
                    basePrice = price,
                    baseCurrency,
                    displayPrice,
                    displayCurrency,
                    accessDays,
                    professions,
                    formats = FormatsFor(code),
                };
            }
        }
        catch (FxUnavailableException)
        {
            return null;
        }

        var body = new LandingBody(sections, lists, products, fxRate, baseCurrency);
        cache.Set(key, body, TimeSpan.FromSeconds(60));
        return body;
    }

    private static AdsListConfig? PickList(List<AdsListConfig> lists, string sectionId, string? subTabId, string professionId, string format)
    {
        bool Matches(AdsListConfig l, bool exactProfession, bool exactFormat)
            => l.SectionId == sectionId
               && string.Equals(l.SubTabId, subTabId, StringComparison.Ordinal)
               && (exactProfession ? l.ProfessionId == professionId : l.ProfessionId == "all")
               && (exactFormat ? l.Format == format : l.Format == "all");

        return lists.FirstOrDefault(l => Matches(l, true, true))
            ?? lists.FirstOrDefault(l => Matches(l, true, false))
            ?? lists.FirstOrDefault(l => Matches(l, false, true))
            ?? lists.FirstOrDefault(l => Matches(l, false, false));
    }

    private static bool PlanFits(BillingPlan plan, string professionId)
    {
        var profession = (plan.Profession ?? "all").Trim();
        var matches = string.Equals(profession, "all", StringComparison.OrdinalIgnoreCase)
            || string.Equals(CourseCategoryResolver.Resolve(profession), professionId, StringComparison.Ordinal);
        return matches && !CourseBundlePolicy.IsBlockedForCategory(plan.Code, professionId);
    }

    private static AdsLandingConfig? ReadConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}") return null;
        try
        {
            var config = JsonSerializer.Deserialize<AdsLandingConfig>(json, Json);
            return config is { Sections.Count: > 0 } ? config with { Lists = config.Lists ?? [] } : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── Admin: Ads Landing Page Manager ──────────────────────────────────

    public async Task<object> GetSettingsAsync(CancellationToken ct)
    {
        var row = await db.AdsLandingSettingsRows.AsNoTracking().FirstOrDefaultAsync(r => r.Id == "default", ct);
        return SettingsView(row);
    }

    public async Task<object> SaveSettingsAsync(AdsLandingSettingsRequest request, string adminId, string adminName, CancellationToken ct)
    {
        var mode = (request.CurrencyMode ?? string.Empty).Trim().ToLowerInvariant();
        if (!CurrencyModes.Contains(mode, StringComparer.Ordinal))
        {
            throw ApiException.Validation("currency_mode_invalid", "Choose Automatic local currency or USD only.",
                [new ApiFieldError("currencyMode", "invalid", "Choose local or usd.")]);
        }
        var config = request.Config ?? throw ApiException.Validation("config_required", "The page settings are missing.");
        await ValidateAsync(config, ct);

        var now = clock.GetUtcNow();
        var row = await db.AdsLandingSettingsRows.FirstOrDefaultAsync(r => r.Id == "default", ct);
        var before = row is null ? null : new { row.CurrencyMode, row.ConfigJson };
        if (row is null)
        {
            row = new AdsLandingSettings { Id = "default" };
            db.AdsLandingSettingsRows.Add(row);
        }
        row.CurrencyMode = mode;
        row.ConfigJson = JsonSerializer.Serialize(config, Json);
        // A new timestamp is also a new cache key, so the page shows the change on its next load.
        row.UpdatedAt = now;
        row.UpdatedBy = adminId;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorName = adminName,
            Action = "ads_landing.settings_saved",
            ResourceType = "AdsLandingSettings",
            ResourceId = row.Id,
            Details = JsonSerializer.Serialize(new { before, after = new { row.CurrencyMode, row.ConfigJson } }),
        });
        await db.SaveChangesAsync(ct);
        return SettingsView(row);
    }

    private object SettingsView(AdsLandingSettings? row) => new
    {
        currencyMode = row is not null && CurrencyModes.Contains(row.CurrencyMode, StringComparer.Ordinal) ? row.CurrencyMode : "local",
        config = ReadConfig(row?.ConfigJson) ?? Defaults(),
        defaults = Defaults(),
        updatedAt = row?.UpdatedAt,
        updatedBy = row?.UpdatedBy,
    };

    private async Task ValidateAsync(AdsLandingConfig config, CancellationToken ct)
    {
        static ApiException Invalid(string message) => ApiException.Validation("ads_landing_config_invalid", message);

        if (config.Sections is null || config.Lists is null) throw Invalid("Sections and lists are required.");
        foreach (var section in config.Sections)
        {
            if (!SectionLabels.ContainsKey(section.Id ?? string.Empty)) throw Invalid($"Unknown section '{section.Id}'.");
            foreach (var tab in section.SubTabs ?? [])
            {
                if (section.Id != "courses" || !SubTabLabels.ContainsKey(tab.Id ?? string.Empty)) throw Invalid($"Unknown sub-tab '{tab.Id}' in '{section.Id}'.");
            }
        }

        var codes = config.Lists.SelectMany(l => l.Items ?? []).Select(i => (i.Code ?? string.Empty).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var planCodes = await db.BillingPlans.AsNoTracking().Where(p => codes.Contains(p.Code)).Select(p => p.Code).ToListAsync(ct);
        var addOnCodes = await db.BillingAddOns.AsNoTracking().Where(a => codes.Contains(a.Code)).Select(a => a.Code).ToListAsync(ct);
        var professionIds = Professions.Select(p => p.Id).Append("all").ToHashSet(StringComparer.Ordinal);

        foreach (var list in config.Lists)
        {
            var where = $"{list.SectionId}/{list.SubTabId ?? "-"}/{list.ProfessionId}/{list.Format}";
            if (!SectionLabels.ContainsKey(list.SectionId ?? string.Empty) || list.SectionId == "mocks") throw Invalid($"List {where}: unknown section.");
            if (list.SectionId == "courses" ? !SubTabLabels.ContainsKey(list.SubTabId ?? string.Empty) : list.SubTabId is not null)
            {
                throw Invalid($"List {where}: unknown sub-tab.");
            }
            if (!professionIds.Contains(list.ProfessionId ?? string.Empty)) throw Invalid($"List {where}: unknown profession.");
            if (list.Format is not ("computer" or "paper" or "all")) throw Invalid($"List {where}: format must be computer, paper or all.");
            if (list.Format == "paper" && list.ProfessionId != "all" && !ExamFormatPolicy.IsPaperEligible(list.ProfessionId))
            {
                throw Invalid($"List {where}: Paper-based is only available for Medicine and Nursing.");
            }
            var items = list.Items ?? [];
            if (items.Count(i => i.Visible) > MaxItemsPerList) throw Invalid($"List {where}: at most {MaxItemsPerList} visible products.");
            foreach (var item in items)
            {
                var exists = item.Kind switch
                {
                    "plan" => planCodes.Contains(item.Code, StringComparer.OrdinalIgnoreCase),
                    "addon" => addOnCodes.Contains(item.Code, StringComparer.OrdinalIgnoreCase),
                    _ => false,
                };
                if (!exists) throw Invalid($"List {where}: '{item.Code}' is not a known {item.Kind}.");
                if (item.Label is not null && !Labels.Contains(item.Label, StringComparer.Ordinal)) throw Invalid($"List {where}: unknown label '{item.Label}'.");
            }
        }
    }
}
