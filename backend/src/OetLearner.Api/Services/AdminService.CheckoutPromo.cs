using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services;

public partial class AdminService
{
    /// <summary>The promo-box settings, each campaign's discount-code status, and exactly what candidates see right now (or why they see nothing).</summary>
    public async Task<object> GetCheckoutPromoAsync(CancellationToken ct)
    {
        var (settings, updatedAt, updatedBy) = await CheckoutPromoBox.LoadAsync(db, ct);
        var statuses = await CheckoutPromoBox.StatusesAsync(db, settings.Campaigns.Select(c => c.Code), ct);
        var (live, hiddenReason) = await CheckoutPromoBox.ResolveAsync(db, settings, ct);
        return new
        {
            enabled = settings.Enabled,
            featuredId = settings.FeaturedId,
            campaigns = settings.Campaigns.Select(c => new
            {
                id = c.Id,
                name = c.Name,
                code = c.Code,
                label = c.Label,
                couponStatus = statuses.GetValueOrDefault(BillingCouponLedger.Normalise(c.Code), "not_found"),
            }).ToList(),
            live = live is null ? null : new { code = live.Code, label = live.Label },
            hiddenReason,
            updatedAt,
            updatedByAdminName = updatedBy,
        };
    }

    public async Task<object> SaveCheckoutPromoAsync(string adminId, string adminName, AdminCheckoutPromoRequest request, CancellationToken ct)
    {
        var settings = CheckoutPromoBox.Normalize(request);
        var featured = settings.Campaigns.FirstOrDefault(c => c.Id == settings.FeaturedId);
        if (settings.Enabled && featured is not null)
        {
            // Catches a typo in the code now; whether the discount is live today is shown after the save (the public box hides itself until it is).
            var statuses = await CheckoutPromoBox.StatusesAsync(db, [featured.Code], ct);
            if (statuses.GetValueOrDefault(BillingCouponLedger.Normalise(featured.Code), "not_found") == "not_found")
            {
                throw ApiException.Validation("billing_promo_code_unknown",
                    $"No discount code '{featured.Code}' exists. Create it in Billing > Discount codes first, then enter it here exactly as written.");
            }
        }

        var json = JsonSerializer.Serialize(settings, CheckoutPromoBox.Json);
        if (json.Length > CheckoutPromoBox.MaxStoredLength)
        {
            throw ApiException.Validation("billing_promo_too_large", "That is too much text for the promo box. Shorten the campaign names or displayed text, or delete a campaign.");
        }

        var now = DateTimeOffset.UtcNow;
        var row = await db.BillingContentStrings.FirstOrDefaultAsync(x => x.Key == CheckoutPromoBox.Key, ct);
        if (row is null)
        {
            row = new BillingContentString { Key = CheckoutPromoBox.Key, Section = "Checkout promo", Description = "Checkout promo box: campaigns, featured campaign, on/off." };
            db.BillingContentStrings.Add(row);
        }
        row.Value = json;
        row.UpdatedAt = now;
        row.UpdatedByAdminId = adminId;
        row.UpdatedByAdminName = adminName;

        // The old single-code row is now only the public wire key for the live code; drop the stale copy so it can never be mistaken for config.
        var legacy = await db.BillingContentStrings.Where(x => x.Key == CheckoutPromoBox.LegacyKey || x.Key == CheckoutPromoBox.LabelKey).ToListAsync(ct);
        db.BillingContentStrings.RemoveRange(legacy);

        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Updated", "BillingCheckoutPromo", CheckoutPromoBox.Key,
            $"Checkout promo box: {(settings.Enabled ? "on" : "off")}, featured '{featured?.Code ?? "none"}', {settings.Campaigns.Count} campaign(s): {string.Join(", ", settings.Campaigns.Select(c => c.Code))}", ct);
        return await GetCheckoutPromoAsync(ct);
    }
}
