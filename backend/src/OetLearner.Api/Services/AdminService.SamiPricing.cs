using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services;

public partial class AdminService
{
    private const string SamiPriceUpliftAuditAction = "SamiPriceUplift";

    /// <summary>
    /// Website list prices (GBP, 11 Oct 2026) of every package the Sami increase covers. The increase
    /// is applied only to a price that still equals its list price, so a price someone has already
    /// changed is reported for the owner to decide, never increased a second time.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, decimal> SamiListPrices =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["full-condensed-medicine"] = 100m,
            ["full-condensed-medicine-tbook"] = 135m,
            ["full-nursing"] = 60m,
            ["full-nursing-assessment"] = 70m,
            ["full-nursing-premium"] = 85m,
            ["full-pharmacy"] = 100m,
            ["full-physiotherapy"] = 75m,
            ["full-allied-health"] = 75m,
            ["crash-course"] = 60m,
            ["crash-3letters"] = 70m,
            ["crash-5letters"] = 80m,
            ["double-special"] = 55m,
            ["mega-special"] = 80m,
        };

    /// <summary>
    /// Final prices the owner confirmed (12 Oct 2026) as ALREADY including the Sami increase. They are
    /// reported, never increased again, whatever the list price says.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, decimal> SamiOwnerFinalPrices =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["full-nursing-assessment"] = 75m,
            ["full-nursing-premium"] = 105m, // Final Master brief, 30 Oct 2026 (was 100)
            // Ultimate OET Course (brief 15 Oct 2026): GBP 220 is the launch price and already includes Sami.
            ["ultimate-medicine"] = 220m,
            ["ultimate-nursing"] = 220m,
            ["ultimate-physiotherapy"] = 220m,
            ["ultimate-allied-health"] = 220m,
            ["ultimate-pharmacy"] = 220m,
            // Ads funnel pricing addendum (owner spec v1.2, 1 Dec 2026): Double Special is GBP 55 and already includes Sami.
            ["double-special"] = 55m,
        };

    public async Task<AdminSamiPricingResponse> GetSamiPricingAsync(CancellationToken ct)
        => await BuildSamiPricingAsync(ct);

    /// <summary>
    /// Applies the Sami increase to every plan whose state is <c>pending</c>: mints a normal immutable
    /// catalog version (exactly like a price edit in Pricing) and records one audit event per plan that
    /// doubles as the "already applied" marker. Safe to call again: applied plans are skipped.
    /// </summary>
    public async Task<AdminSamiPricingResponse> ApplySamiPricingAsync(string adminId, string adminName, CancellationToken ct)
    {
        var table = await BuildSamiPricingAsync(ct);
        var pending = table.Rows
            .Where(r => r.State == "pending")
            .ToDictionary(r => r.Code, StringComparer.OrdinalIgnoreCase);
        if (pending.Count == 0) return table;

        var codes = pending.Keys.ToList();
        var plans = await db.BillingPlans.Where(p => codes.Contains(p.Code)).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var plan in plans)
        {
            var row = pending[plan.Code];
            // Re-check against the row itself: nothing changes unless it still holds the list price.
            if (plan.Price != row.OldPrice) continue;

            var latestVersionNumber = await EnsureBillingPlanVersionBaselineAsync(plan, adminId, adminName, now, ct);
            plan.Price = row.NewPrice;
            plan.UpdatedAt = now;

            var version = CreateBillingPlanVersion(plan, latestVersionNumber + 1, adminId, adminName, now);
            plan.ActiveVersionId = version.Id;
            plan.LatestVersionId = version.Id;
            db.BillingPlanVersions.Add(version);

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorAuthAccountId = adminId,
                ActorName = adminName,
                Action = SamiPriceUpliftAuditAction,
                ResourceType = "BillingPlan",
                ResourceId = plan.Id,
                Details = JsonSerializer.Serialize(new
                {
                    code = plan.Code,
                    currency = plan.Currency,
                    oldPrice = row.OldPrice,
                    increase = row.Increase,
                    newPrice = row.NewPrice,
                }),
            });
        }

        await db.SaveChangesAsync(ct);
        return await BuildSamiPricingAsync(ct);
    }

    private async Task<AdminSamiPricingResponse> BuildSamiPricingAsync(CancellationToken ct)
    {
        var plans = await db.BillingPlans
            .AsNoTracking()
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Code)
            .Select(p => new { p.Id, p.Code, p.Name, p.ProductCategory, p.Status, p.Currency, p.Price })
            .ToListAsync(ct);

        var markers = await db.AuditEvents
            .AsNoTracking()
            .Where(a => a.Action == SamiPriceUpliftAuditAction && a.ResourceType == "BillingPlan")
            .Select(a => new { a.ResourceId, a.Details })
            .ToListAsync(ct);
        var applied = new Dictionary<string, (decimal Old, decimal Increase)>(StringComparer.Ordinal);
        foreach (var marker in markers)
        {
            if (marker.ResourceId is null || marker.Details is null) continue;
            try
            {
                using var doc = JsonDocument.Parse(marker.Details);
                applied[marker.ResourceId] = (
                    doc.RootElement.GetProperty("oldPrice").GetDecimal(),
                    doc.RootElement.GetProperty("increase").GetDecimal());
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                // A marker we cannot read is not "applied"; the row falls through to its normal state.
            }
        }

        var rows = new List<AdminSamiPricingRow>();
        foreach (var plan in plans)
        {
            var includesSami = CompanionPackagePolicy.IsEligible(plan.ProductCategory, plan.Code);
            var uplift = CompanionPackagePolicy.PriceUpliftGbp(plan.ProductCategory, plan.Code);

            string state;
            decimal oldPrice = plan.Price, increase = 0m, newPrice = plan.Price;

            if (applied.TryGetValue(plan.Id, out var done))
            {
                state = "applied";
                oldPrice = done.Old;
                increase = done.Increase;
            }
            else if (plan.Status == BillingPlanStatus.Archived)
            {
                state = "archived";
            }
            else if (uplift == 0m)
            {
                state = "no_increase";
            }
            else if (!string.Equals(plan.Currency, "GBP", StringComparison.OrdinalIgnoreCase))
            {
                state = "not_gbp";
            }
            else if (SamiOwnerFinalPrices.TryGetValue(plan.Code, out var ownerFinal))
            {
                // The owner fixed this price; the increase is already inside it.
                state = plan.Price == ownerFinal ? "owner_final" : "differs_from_final";
            }
            else if (!SamiListPrices.TryGetValue(plan.Code, out var list))
            {
                state = "no_list_price";
            }
            else if (plan.Price == list + uplift)
            {
                state = "already_at_new_price";
            }
            else if (plan.Price == list)
            {
                state = "pending";
                increase = uplift;
                newPrice = plan.Price + uplift;
            }
            else
            {
                state = "differs_from_list";
            }

            rows.Add(new AdminSamiPricingRow(
                plan.Code, plan.Name, plan.ProductCategory, plan.Status.ToString(), plan.Currency,
                includesSami, uplift, oldPrice, increase, newPrice, state));
        }

        return new AdminSamiPricingResponse(rows, rows.Count(r => r.State == "pending"));
    }
}

/// <summary>One line of the Sami pricing audit table.</summary>
public sealed record AdminSamiPricingRow(
    string Code,
    string Name,
    string? ProductCategory,
    string Status,
    string Currency,
    bool SamiIncluded,
    decimal RuleIncrease,
    decimal OldPrice,
    decimal Increase,
    decimal NewPrice,
    string State);

public sealed record AdminSamiPricingResponse(IReadOnlyList<AdminSamiPricingRow> Rows, int PendingCount);
