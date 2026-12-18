using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AdsFunnel;

/// <summary>
/// Which countries the ads page shows in their own currency (docs/ADS-FUNNEL-2026-12-01.md section 0, "Currency on the ads page").
/// This only chooses the CATALOGUE currency a visitor sees; it never limits which payment routes are offered (owner, 2 Dec 2026).
/// Both lists are admin tunables; a currency the FX table does not keep is dropped, so it can never fail at conversion time.
/// </summary>
public static class AdsCurrency
{
    public const string Usd = "USD";

    private static readonly IReadOnlyDictionary<string, string> CountryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["EG"] = "Egypt", ["SA"] = "Saudi Arabia", ["AE"] = "United Arab Emirates", ["GB"] = "United Kingdom",
        ["US"] = "United States", ["KW"] = "Kuwait", ["QA"] = "Qatar", ["OM"] = "Oman", ["BH"] = "Bahrain", ["JO"] = "Jordan",
    };

    /// <summary>Country code (upper case) -> currency code, only for currencies the FX table keeps (or USD).</summary>
    public static IReadOnlyDictionary<string, string> CountryCurrencies()
    {
        var fx = Tunables.BillingFxSupportedCurrencies.Value
            .Select(c => c.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in Tunables.AdsSupportedCountryCurrencies.Value)
        {
            var parts = pair.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length != 2 || parts[1].Length != 3) continue;
            var currency = parts[1].ToUpperInvariant();
            if (currency == Usd || fx.Contains(currency))
            {
                map[parts[0].ToUpperInvariant()] = currency;
            }
        }
        return map;
    }

    public static string CountryName(string code) => CountryNames.TryGetValue(code, out var name) ? name : code.ToUpperInvariant();

    /// <summary>
    /// The currencies the ads page may SHOW prices in: those a live online gateway or a local manual method takes as-is. A currency
    /// nobody takes falls back to USD, never GBP. USD is always kept so the fallback exists. This is display only: every payment route
    /// is offered on every ads order, and a route that needs another currency shows its own exact, locked amount (owner, 2 Dec 2026, final fixes).
    /// </summary>
    public static async Task<IReadOnlySet<string>> ChargeableAsIsAsync(IPaymentGatewayCatalog? catalog, LearnerDbContext db, CancellationToken ct)
    {
        var chargeable = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Usd };
        var gateways = new List<string>();
        if (catalog is not null)
        {
            foreach (var region in new[] { PaymentGatewayRegions.Global, PaymentGatewayRegions.Egypt })
            {
                gateways.AddRange((await catalog.ListLearnerMethodsAsync(region, ct)).Select(g => g.Name));
            }
        }
        // An active manual method takes its own local currency too (Egypt's methods EGP, the UK transfer GBP).
        var manualCategories = await db.PaymentMethodConfigs.AsNoTracking().Where(m => m.IsActive).Select(m => m.Category).ToListAsync(ct);
        foreach (var currency in CountryCurrencies().Values)
        {
            if (gateways.Any(name => GatewayPayable.ChargesAsIs(name, currency))
                || manualCategories.Any(category => ManualMethodTakes(category, currency)))
            {
                chargeable.Add(currency);
            }
        }
        return chargeable;
    }

    /// <summary>Catalogue currency only: Egypt's local methods take EGP orders, every other manual method (the UK transfer) GBP orders.</summary>
    public static bool ManualMethodTakes(string? category, string? orderCurrency)
    {
        var local = string.Equals(category, PayableAmountService.InsideEgyptCategory, StringComparison.OrdinalIgnoreCase)
            ? PayableAmountService.EgyptCurrency
            : "GBP";
        return string.Equals(orderCurrency, local, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Country -> currency for the ads page, keeping only currencies a live gateway charges as-is.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> ChargeableCountryCurrenciesAsync(IPaymentGatewayCatalog? catalog, LearnerDbContext db, CancellationToken ct)
    {
        var chargeable = await ChargeableAsIsAsync(catalog, db, ct);
        return CountryCurrencies()
            .Where(pair => chargeable.Contains(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A display currency the page may use: USD, or the currency of a supported country.</summary>
    public static string? NormalizeDisplayCurrency(string? currency)
    {
        var code = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length != 3) return null;
        return code == Usd || CountryCurrencies().Values.Contains(code, StringComparer.Ordinal) ? code : null;
    }

    /// <summary>Country hinted by the browser time zone (admin tunable map), or null.</summary>
    public static string? CountryFromTimeZone(string? timeZone)
    {
        var tz = (timeZone ?? string.Empty).Trim();
        if (tz.Length == 0) return null;
        foreach (var entry in Tunables.AdsTimeZoneCountryHints.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && string.Equals(parts[0], tz, StringComparison.OrdinalIgnoreCase) && parts[1].Length == 2)
            {
                return parts[1].ToUpperInvariant();
            }
        }
        return null;
    }

    /// <summary>Country of a browser language tag such as ar-EG or en_GB, or null.</summary>
    public static string? CountryFromLanguage(string? language)
    {
        var first = (language ?? string.Empty).Split(',')[0].Trim().Replace('_', '-');
        var parts = first.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[^1].Length == 2 && parts[^1].All(char.IsLetter) ? parts[^1].ToUpperInvariant() : null;
    }
}

/// <summary>
/// What an online gateway really charges for an order: the SAME currency rules and rounding as the gateway code
/// (<c>FawaterakGateway</c> / <c>WhopGateway</c> ResolveChargeCurrencyAsync, <c>EasyKashGateway</c> ConvertToEgp), through the same
/// <see cref="IFxRateService"/> rate, so the figure shown before payment equals the figure charged. Keep in step with those gateways.
/// </summary>
public static class GatewayPayable
{
    private static readonly HashSet<string> FawaterakCurrencies = new(StringComparer.OrdinalIgnoreCase) { "USD", "GBP", "EGP", "EUR", "AED", "SAR" };
    private static readonly HashSet<string> WhopCurrencies = new(StringComparer.OrdinalIgnoreCase) { "USD", "GBP", "EUR" };

    // Every other gateway sends amounts as currency x 100: a 3-decimal currency would be charged a tenth of the price.
    private static readonly HashSet<string> ThreeDecimalCurrencies = new(StringComparer.OrdinalIgnoreCase) { "KWD", "BHD", "OMR", "JOD", "TND", "IQD", "LYD" };

    /// <summary>True when <paramref name="gateway"/> charges <paramref name="currency"/> itself, with no second conversion.</summary>
    public static bool ChargesAsIs(string? gateway, string? currency)
    {
        var code = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length != 3 || ThreeDecimalCurrencies.Contains(code)) return false;
        return (gateway ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            PaymentGatewayNames.Fawaterak => FawaterakCurrencies.Contains(code),
            PaymentGatewayNames.Whop => WhopCurrencies.Contains(code),
            // EasyKash may convert to EGP (admin setting) and is never offered on the review page.
            PaymentGatewayNames.EasyKash => false,
            PaymentGatewayNames.Paymob => code == "EGP",
            // Stripe, PayPal, PayTabs, Checkout.com (all off today): only the currencies every one of them is known to take.
            _ => code is "USD" or "GBP" or "EUR",
        };
    }

    /// <summary>
    /// The currency a gateway converts an order to when it cannot take the order currency itself (Fawaterak: USD; Whop: GBP), or null
    /// when it charges the order currency as-is. Same rule as the gateways' <c>ResolveChargeCurrencyAsync</c>.
    /// </summary>
    public static string? ConversionTarget(string? gateway, string? orderCurrency)
    {
        var from = (string.IsNullOrWhiteSpace(orderCurrency) ? Usd : orderCurrency).Trim().ToUpperInvariant();
        return (gateway ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            PaymentGatewayNames.Fawaterak when !FawaterakCurrencies.Contains(from) => "USD",
            PaymentGatewayNames.Whop when !WhopCurrencies.Contains(from) => "GBP",
            _ => null,
        };
    }

    /// <summary>Null when the gateway charges the order currency itself.</summary>
    public static async Task<(decimal Amount, string Currency, decimal FxRate)?> ComputeAsync(
        IFxRateService fx, string gateway, decimal amount, string currency, bool easyKashConvertToEgp, CancellationToken ct)
    {
        var from = (string.IsNullOrWhiteSpace(currency) ? Usd : currency).Trim().ToUpperInvariant();
        string? target = null;
        var basis = amount;
        switch ((gateway ?? string.Empty).Trim().ToLowerInvariant())
        {
            case PaymentGatewayNames.Fawaterak when !FawaterakCurrencies.Contains(from):
                target = "USD";
                basis = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
                break;
            case PaymentGatewayNames.Whop when !WhopCurrencies.Contains(from):
                target = "GBP";
                basis = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
                break;
            case PaymentGatewayNames.EasyKash when easyKashConvertToEgp && from != "EGP":
                target = "EGP";
                break;
        }

        if (target is null) return null;
        var rate = await fx.GetRateAsync(from, target, ct);
        // IFxRateService.ConvertAsync rounds to 4 places; the gateway then rounds to 2 away from zero.
        var charged = decimal.Round(decimal.Round(basis * rate, 4), 2, MidpointRounding.AwayFromZero);
        return (charged, target, rate);
    }

    private const string Usd = "USD";
}

/// <summary>The campaign attribution the ads page may carry onto an order: allow-listed keys, values cut to 200 characters (click ids kept whole up to 500), never personal data.</summary>
public static class AdsAttribution
{
    public static readonly IReadOnlyList<string> Keys =
    [
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
        "fbclid", "gclid", "ttclid", "wbraid", "gbraid", "msclkid", "landingPath", "referrer",
        // Landing page payment and Google tracking brief (9 Dec 2026): the campaign id, the Google Analytics identifiers and the consent
        // the browser held at checkout (so the server can send the purchase to Google only with consent and tie it to its session),
        // and the ORIGINAL acquisition kept apart from the checkout attribution above. All stored on the order before the gateway.
        "utm_id", "ga_client_id", "ga_session_id", "consent_analytics", "consent_marketing",
        // When the visitor's consent choice was saved in the browser (UTC ISO-8601) and a short token saying how ("banner", "stored"). Absent = not recorded.
        "consent_ts", "consent_src",
        "first_utm_source", "first_utm_medium", "first_utm_campaign", "first_utm_id", "first_landing", "first_referrer", "first_seen",
        "first_gclid", "first_gbraid", "first_wbraid", "first_fbclid", "first_ttclid",
        // Meta and TikTok browser ids (16 Dec 2026), stamped only while marketing consent is held, so the server purchase can be matched.
        "fbp", "fbc", "ttp",
    ];

    private static readonly HashSet<string> ClickIdKeys = new(StringComparer.Ordinal)
    {
        "fbclid", "gclid", "ttclid", "wbraid", "gbraid", "msclkid", "first_gclid", "first_gbraid", "first_wbraid", "first_fbclid", "first_ttclid",
    };

    public static Dictionary<string, string> Clean(IReadOnlyDictionary<string, string?>? attribution)
    {
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        if (attribution is null) return clean;
        foreach (var key in Keys)
        {
            if (attribution.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                var trimmed = value.Trim();
                if (ClickIdKeys.Contains(key))
                {
                    // A shortened click id is useless to the ad platform, so a click id is kept whole (up to 500) or dropped.
                    if (trimmed.Length <= 500) clean[key] = trimmed;
                }
                else
                {
                    clean[key] = trimmed.Length <= 200 ? trimmed : trimmed[..200];
                }
            }
        }
        return clean;
    }

    private static readonly string[] CampaignKeys =
    [
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "utm_id",
        "fbclid", "gclid", "ttclid", "wbraid", "gbraid", "msclkid", "landingPath", "referrer",
    ];

    private static readonly string[] CampaignIdentityKeys =
    [
        "utm_source", "utm_medium", "utm_campaign", "utm_id", "fbclid", "gclid", "ttclid", "wbraid", "gbraid", "msclkid",
    ];

    /// <summary>
    /// What a later request adds to an order's stored attribution (closeout 11 Dec 2026): a request that carries a campaign or click id replaces the
    /// stored campaign set (a new visit is a new campaign, never a mix of two), while a request that carries none (the review page re-opened in a
    /// new tab, the stamp just before the gateway) keeps the stored campaign and only refreshes the Google Analytics ids, consent and first-touch keys.
    /// Nothing is ever invented: a key absent from both stays absent.
    /// </summary>
    public static string? Merge(string? existingJson, IReadOnlyDictionary<string, string?>? incoming)
    {
        var fresh = Clean(incoming);
        Dictionary<string, string> existing = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try { existing = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(existingJson) ?? existing; }
            catch (System.Text.Json.JsonException) { existing = new(StringComparer.Ordinal); }
        }
        if (fresh.Keys.Any(k => CampaignIdentityKeys.Contains(k, StringComparer.Ordinal)))
        {
            foreach (var key in CampaignKeys) existing.Remove(key);
        }
        // A new consent decision replaces the old one whole: its time and source never survive next to a newer answer, and an identifier
        // is dropped when the decision that allows it is now a refusal (an absent key stays "not recorded" and changes nothing).
        if (fresh.ContainsKey("consent_analytics") || fresh.ContainsKey("consent_marketing"))
        {
            existing.Remove("consent_ts");
            existing.Remove("consent_src");
        }
        if (fresh.TryGetValue("consent_analytics", out var analyticsConsent) && analyticsConsent != "1")
        {
            existing.Remove("ga_client_id");
            existing.Remove("ga_session_id");
            fresh.Remove("ga_client_id");
            fresh.Remove("ga_session_id");
        }
        if (fresh.TryGetValue("consent_marketing", out var marketingConsent) && marketingConsent != "1")
        {
            foreach (var key in new[] { "fbp", "fbc", "ttp" })
            {
                existing.Remove(key);
                fresh.Remove(key);
            }
        }
        foreach (var (key, value) in fresh) existing[key] = value;
        return ToJson(existing.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal));
    }

    /// <summary>JSON of the cleaned attribution, or null when nothing is left or it exceeds 4096 characters.</summary>
    public static string? ToJson(IReadOnlyDictionary<string, string?>? attribution)
    {
        var clean = Clean(attribution);
        if (clean.Count == 0) return null;
        var json = System.Text.Json.JsonSerializer.Serialize(clean);
        // Over the column size: give up the least useful values first, never the campaign or click ids.
        foreach (var expendable in new[] { "first_referrer", "first_landing", "referrer", "landingPath", "utm_term", "utm_content" })
        {
            if (json.Length <= 4096) break;
            if (clean.Remove(expendable)) json = System.Text.Json.JsonSerializer.Serialize(clean);
        }
        return json.Length <= 4096 ? json : null;
    }
}
