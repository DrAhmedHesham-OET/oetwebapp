using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.Billing;

/// <summary>One promo campaign: <c>Name</c> is for the admin only, <c>Code</c> is copied verbatim, <c>Label</c> is the text candidates read.</summary>
public sealed record CheckoutPromoCampaign(string Id, string Name, string Code, string Label);

/// <summary>The whole promo-box configuration: the on/off switch, which campaign is featured, and every campaign.</summary>
public sealed record CheckoutPromoSettings(bool Enabled, string? FeaturedId, List<CheckoutPromoCampaign> Campaigns);

/// <summary>What candidates see right now (null = no box).</summary>
public sealed record CheckoutPromoLive(string Code, string Label);

/// <summary>
/// The one-tap promo box on <c>/checkout/review</c> (owner brief 21 Nov 2026). Everything is admin-managed from
/// Admin &gt; Billing &gt; Pricing &gt; Checkout promo: several campaigns, one featured, an on/off switch and the displayed text.
/// Stored as one JSON row in <c>BillingContentStrings</c> (no migration). The public billing content map carries only the LIVE
/// code and label (<see cref="LegacyKey"/> and <see cref="LabelKey"/>), never the stored config, so inactive codes stay private.
/// </summary>
public static class CheckoutPromoBox
{
    /// <summary>Stored config row. Mirrors nothing in the web app: only the admin editor reads it, through the admin endpoint.</summary>
    public const string Key = "billing.checkout.promoBox";

    /// <summary>Before multi-campaign support this key held the single code. It is now the public wire key for the live code
    /// (mirrors <c>CHECKOUT_PROMO_CODE_KEY</c> in the web app); a stored value under it is only read once, as the first campaign.</summary>
    public const string LegacyKey = "billing.checkout.promoCode";

    /// <summary>Public wire key for the live label (mirrors <c>CHECKOUT_PROMO_LABEL_KEY</c> in the web app).</summary>
    public const string LabelKey = "billing.checkout.promoLabel";

    public const int MaxCampaigns = 20;
    public const int MaxStoredLength = 4000; // BillingContentStrings.Value column

    // Relaxed escaping keeps Arabic/Unicode labels one char per char, so the 4000-char column fits the full 20 campaigns.
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The stored config, or the single legacy code as one featured campaign, or "off, no campaigns". Never throws: unreadable JSON
    /// falls back to the legacy code so a bad row can never switch the box off silently.</summary>
    public static CheckoutPromoSettings Parse(string? json, string? legacyCode)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<CheckoutPromoSettings>(json, Json);
                if (stored is not null) return stored with { Campaigns = stored.Campaigns ?? [] };
            }
            catch (JsonException)
            {
                // fall through to the legacy single code
            }
        }

        var legacy = (legacyCode ?? string.Empty).Trim();
        return legacy.Length == 0
            ? new CheckoutPromoSettings(false, null, [])
            : new CheckoutPromoSettings(true, "legacy", [new CheckoutPromoCampaign("legacy", legacy, legacy, string.Empty)]);
    }

    public static async Task<(CheckoutPromoSettings Settings, DateTimeOffset? UpdatedAt, string? UpdatedBy)> LoadAsync(LearnerDbContext db, CancellationToken ct)
    {
        var rows = await db.BillingContentStrings.AsNoTracking()
            .Where(x => x.Key == Key || x.Key == LegacyKey)
            .ToListAsync(ct);
        var config = rows.FirstOrDefault(x => x.Key == Key);
        var legacy = rows.FirstOrDefault(x => x.Key == LegacyKey)?.Value;
        return (Parse(config?.Value, legacy), config?.UpdatedAt, config?.UpdatedByAdminName);
    }

    /// <summary>Wire status of each code (lower-cased code to <see cref="CouponStatusNames"/> value, or <c>not_found</c>).</summary>
    public static async Task<Dictionary<string, string>> StatusesAsync(LearnerDbContext db, IEnumerable<string> codes, CancellationToken ct)
    {
        var wanted = codes.Select(BillingCouponLedger.Normalise).Where(c => c.Length > 0).Distinct().ToList();
        var result = wanted.ToDictionary(c => c, _ => "not_found");
        if (wanted.Count == 0) return result;
        var coupons = await db.BillingCoupons.AsNoTracking().Where(c => wanted.Contains(c.Code.ToLower())).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var coupon in coupons)
        {
            result[BillingCouponLedger.Normalise(coupon.Code)] = CouponRules.EffectiveStatus(CouponTerms.From(coupon), coupon.RedemptionCount, now);
        }
        return result;
    }

    /// <summary>The box candidates see: only when it is switched on, a featured campaign exists and its discount code is Active right now
    /// (so the box never offers a code checkout would refuse, and hides itself when the campaign ends, pauses or runs out).</summary>
    public static async Task<(CheckoutPromoLive? Live, string? HiddenReason)> ResolveAsync(LearnerDbContext db, CheckoutPromoSettings settings, CancellationToken ct)
    {
        if (!settings.Enabled) return (null, "The promo box is switched off.");
        var featured = settings.Campaigns.FirstOrDefault(c => c.Id == settings.FeaturedId);
        if (featured is null) return (null, "No featured campaign is chosen.");
        var status = (await StatusesAsync(db, [featured.Code], ct)).GetValueOrDefault(BillingCouponLedger.Normalise(featured.Code), "not_found");
        if (status == CouponStatusNames.Active) return (new CheckoutPromoLive(featured.Code, featured.Label), null);
        if (status == "not_found") return (null, $"No discount code '{featured.Code}' exists, so the box stays hidden.");
        return (null, $"The discount code '{featured.Code}' is {status}, so the box stays hidden until it is active.");
    }

    /// <summary>Validates and trims an admin save. Throws <see cref="ApiException"/> with a plain message; ids are kept (the editor
    /// generates them, so a new campaign can already be the featured one).</summary>
    public static CheckoutPromoSettings Normalize(AdminCheckoutPromoRequest request)
    {
        var inputs = request.Campaigns ?? [];
        if (inputs.Count > MaxCampaigns)
        {
            throw ApiException.Validation("billing_promo_too_many", $"You can keep at most {MaxCampaigns} promo campaigns. Delete one you no longer need.");
        }

        var campaigns = new List<CheckoutPromoCampaign>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var code = (input.Code ?? string.Empty).Trim();
            if (code.Length == 0 || code.Length > 64 || code.Any(char.IsWhiteSpace))
            {
                throw ApiException.Validation("billing_promo_code_invalid", "Every promo code is required, at most 64 characters, with no spaces.");
            }
            if (!codes.Add(BillingCouponLedger.Normalise(code)))
            {
                throw ApiException.Validation("billing_promo_code_duplicate", $"The promo code '{code}' is listed twice. Each campaign needs its own code.");
            }

            var id = (input.Id ?? string.Empty).Trim();
            if (id.Length is 0 or > 40 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || !ids.Add(id))
            {
                throw ApiException.Validation("billing_promo_id_invalid", "A campaign id is missing or repeated. Reload the page and try again.");
            }

            var name = (input.Name ?? string.Empty).Trim();
            var label = (input.Label ?? string.Empty).Trim();
            if (name.Length > 80 || label.Length > 120)
            {
                throw ApiException.Validation("billing_promo_text_too_long", "A campaign name can be 80 characters and the displayed text 120 characters at most.");
            }
            campaigns.Add(new CheckoutPromoCampaign(id, name.Length == 0 ? code : name, code, label));
        }

        var featuredId = string.IsNullOrWhiteSpace(request.FeaturedId) ? null : request.FeaturedId.Trim();
        if (featuredId is not null && !ids.Contains(featuredId))
        {
            throw ApiException.Validation("billing_promo_featured_unknown", "The featured campaign is not in the list. Choose one of the campaigns above.");
        }
        if (request.Enabled && featuredId is null)
        {
            throw ApiException.Validation("billing_promo_featured_required", "Choose which campaign is featured before switching the promo box on.");
        }

        return new CheckoutPromoSettings(request.Enabled, featuredId, campaigns);
    }
}
