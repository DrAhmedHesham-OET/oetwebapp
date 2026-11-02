using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// The database side of discount-code redemptions (owner handover 2 Nov 2026, sections 09 and 10). One place decides how a use of a
/// code is reserved, finished, given back and refunded, so the card, hosted-checkout, Egypt and UK bank-transfer routes all end with
/// the same redemption record:
///
/// <list type="bullet">
/// <item>A price quote reserves ONE use for the buyer. A buyer who asks again (Apply tapped twice, a page refresh, a second tab)
/// replaces their own earlier open reservation instead of adding another, so a per-buyer limit never fails against the buyer's own tap.</item>
/// <item>A reservation that can no longer become a sale (the quote expired and nobody started paying, or a hosted checkout was abandoned) is given back.</item>
/// <item>A settled payment is ALWAYS honoured: finishing an order turns the quote's redemption into an Applied one, creating or reviving
/// it if the reservation had been given back meanwhile. The code is never what stops money that has already arrived.</item>
/// <item>A full refund marks the redemption Voided, so a refunded order is not a confirmed sale.</item>
/// </list>
/// </summary>
public static class BillingCouponLedger
{
    public static string Normalise(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Every redemption of one campaign (by id, or by normalised code for old rows that carry no id).</summary>
    public static IQueryable<BillingCouponRedemption> RedemptionsOf(LearnerDbContext db, BillingCoupon coupon)
    {
        var normalized = Normalise(coupon.Code);
        var couponId = coupon.Id;
        return db.BillingCouponRedemptions.Where(redemption =>
            redemption.CouponId == couponId
            || (redemption.CouponId == null && redemption.CouponCode.ToLower() == normalized));
    }

    /// <summary>The campaign with this code (trimmed, case-insensitive), tracked for update; null when there is none.</summary>
    public static async Task<BillingCoupon?> FindByCodeAsync(LearnerDbContext db, string? code, CancellationToken ct)
    {
        var normalized = Normalise(code);
        if (normalized.Length == 0) return null;
        return await db.BillingCoupons.FirstOrDefaultAsync(coupon => coupon.Code.ToLower() == normalized, ct);
    }

    /// <summary>Counts redemptions that currently hold a use: reserved or applied, never voided.</summary>
    public static Task<int> CountHeldAsync(LearnerDbContext db, BillingCoupon coupon, string? userId, CancellationToken ct)
    {
        var query = RedemptionsOf(db, coupon).Where(redemption => redemption.Status != BillingRedemptionStatus.Voided);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            query = query.Where(redemption => redemption.UserId == userId);
        }

        return query.CountAsync(ct);
    }

    /// <summary>Applied uses by one buyer (used for the per-buyer limit once their own open reservations are given back).</summary>
    public static Task<int> CountAppliedAsync(LearnerDbContext db, BillingCoupon coupon, string userId, CancellationToken ct)
        => RedemptionsOf(db, coupon)
            .Where(redemption => redemption.UserId == userId && redemption.Status == BillingRedemptionStatus.Applied)
            .CountAsync(ct);

    /// <summary>
    /// Gives back every reservation that cannot become a sale any more. Must run inside the reservation lock (see
    /// <c>LockBillingCouponForReservationAsync</c>); the caller recounts afterwards. Returns how many were given back.
    /// </summary>
    public static async Task<int> ReleaseStaleReservationsAsync(LearnerDbContext db, BillingCoupon coupon, DateTimeOffset now, CancellationToken ct)
    {
        var grace = TimeSpan.FromMinutes(Math.Max(1, Tunables.BillingCouponAbandonedCheckoutMinutes.Value));
        var sessionCutoff = now - grace;

        var stale = await RedemptionsOf(db, coupon)
            .Where(redemption => redemption.Status == BillingRedemptionStatus.Reserved)
            .Join(db.BillingQuotes,
                redemption => redemption.QuoteId,
                quote => quote.Id,
                (redemption, quote) => new { Redemption = redemption, Quote = quote })
            .Where(row => row.Quote.Status != BillingQuoteStatus.Completed
                && ((row.Redemption.CheckoutSessionId == null && row.Quote.CheckoutSessionId == null && row.Quote.ExpiresAt < now)
                    || ((row.Redemption.CheckoutSessionId != null || row.Quote.CheckoutSessionId != null) && row.Quote.ExpiresAt < sessionCutoff))
                && !db.PaymentTransactions.Any(payment => payment.QuoteId == row.Quote.Id && payment.Status == "completed"))
            .ToListAsync(ct);

        foreach (var row in stale)
        {
            row.Redemption.Status = BillingRedemptionStatus.Voided;
            if (row.Redemption.CheckoutSessionId == null
                && row.Quote.CheckoutSessionId == null
                && row.Quote.Status == BillingQuoteStatus.Created)
            {
                row.Quote.Status = BillingQuoteStatus.Expired;
            }
        }

        return stale.Count;
    }

    /// <summary>
    /// Gives back this buyer's own open reservations of the campaign, so the quote about to be made replaces them rather than adding a
    /// second use. A payment that still settles on one of them is honoured by <see cref="FinaliseAppliedAsync"/>.
    /// </summary>
    public static async Task<int> VoidOwnOpenReservationsAsync(LearnerDbContext db, BillingCoupon coupon, string userId, CancellationToken ct)
    {
        var rows = await RedemptionsOf(db, coupon)
            .Where(redemption => redemption.UserId == userId && redemption.Status == BillingRedemptionStatus.Reserved)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            row.Status = BillingRedemptionStatus.Voided;
        }

        return rows.Count;
    }

    /// <summary>Sets the campaign's stored use count to the number of held (reserved or applied) redemptions. Call it inside the reservation lock.</summary>
    public static async Task RecountAsync(LearnerDbContext db, BillingCoupon coupon, DateTimeOffset now, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var held = await CountHeldAsync(db, coupon, userId: null, ct);
        if (db.Database.IsNpgsql())
        {
            await db.BillingCoupons
                .Where(item => item.Id == coupon.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.RedemptionCount, held)
                    .SetProperty(item => item.UpdatedAt, now), ct);
            return;
        }

        var tracked = await db.BillingCoupons.FirstOrDefaultAsync(item => item.Id == coupon.Id, ct);
        if (tracked is not null)
        {
            tracked.RedemptionCount = held;
            tracked.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Moves the stored use count by <paramref name="delta"/> in one atomic statement (never below zero).</summary>
    public static async Task AdjustCountAsync(LearnerDbContext db, string couponId, int delta, DateTimeOffset now, CancellationToken ct)
    {
        if (delta == 0 || string.IsNullOrWhiteSpace(couponId)) return;
        if (db.Database.IsNpgsql())
        {
            await db.BillingCoupons
                .Where(item => item.Id == couponId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.RedemptionCount, item => item.RedemptionCount + delta < 0 ? 0 : item.RedemptionCount + delta)
                    .SetProperty(item => item.UpdatedAt, now), ct);
            return;
        }

        var tracked = await db.BillingCoupons.FirstOrDefaultAsync(item => item.Id == couponId, ct);
        if (tracked is not null)
        {
            tracked.RedemptionCount = Math.Max(0, tracked.RedemptionCount + delta);
            tracked.UpdatedAt = now;
        }
    }

    /// <summary>
    /// A payment for this quote has settled (card, hosted checkout, Egypt method or an approved UK bank transfer / proof): the
    /// quote's redemption becomes Applied. A reservation that was given back in the meantime is revived, and a quote with no row at
    /// all gets one, so approval ALWAYS leaves an Applied redemption. The caller saves.
    /// </summary>
    public static async Task<bool> FinaliseAppliedAsync(
        LearnerDbContext db,
        BillingQuote quote,
        string? subscriptionId,
        string? checkoutSessionId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(quote.CouponCode)) return false;

        var rows = await db.BillingCouponRedemptions.Where(redemption => redemption.QuoteId == quote.Id).ToListAsync(ct);
        var normalizedQuoteCode = Normalise(quote.CouponCode);
        var coupon = await db.BillingCoupons.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Code.ToLower() == normalizedQuoteCode, ct);

        var applied = rows.FirstOrDefault(redemption => redemption.Status == BillingRedemptionStatus.Applied);
        if (applied is null)
        {
            var candidate = rows
                .Where(redemption => redemption.Status == BillingRedemptionStatus.Reserved)
                .OrderByDescending(redemption => redemption.RedeemedAt)
                .FirstOrDefault();
            var revived = false;
            if (candidate is null)
            {
                candidate = rows
                    .Where(redemption => redemption.Status == BillingRedemptionStatus.Voided)
                    .OrderByDescending(redemption => redemption.RedeemedAt)
                    .FirstOrDefault();
                revived = candidate is not null;
            }

            if (candidate is null)
            {
                var idValue = $"redemption-{Guid.NewGuid():N}";
                candidate = new BillingCouponRedemption
                {
                    Id = idValue[..Math.Min(64, idValue.Length)],
                    CouponCode = coupon?.Code ?? quote.CouponCode!,
                    CouponId = coupon?.Id,
                    CouponVersionId = quote.CouponVersionId,
                    UserId = quote.UserId,
                    QuoteId = quote.Id,
                    DiscountAmount = quote.DiscountAmount,
                    Currency = quote.Currency,
                    RedeemedAt = now,
                };
                db.BillingCouponRedemptions.Add(candidate);
                revived = true; // a brand-new Applied row takes a use exactly like a revived one
            }

            candidate.Status = BillingRedemptionStatus.Applied;
            applied = candidate;
            if (revived && coupon is not null)
            {
                await AdjustCountAsync(db, coupon.Id, +1, now, ct);
            }
        }

        if (!string.IsNullOrWhiteSpace(checkoutSessionId)) applied.CheckoutSessionId = checkoutSessionId;
        if (!string.IsNullOrWhiteSpace(subscriptionId)) applied.SubscriptionId = subscriptionId;
        applied.CouponVersionId ??= quote.CouponVersionId;
        if (string.IsNullOrWhiteSpace(applied.CouponId)) applied.CouponId = coupon?.Id;
        applied.DiscountAmount = quote.DiscountAmount; // the discount the buyer actually received
        return true;
    }

    /// <summary>
    /// A payment was refunded in full: the redemption no longer counts as a sale or a use. Returns how many redemptions were voided.
    /// The caller saves.
    /// </summary>
    public static async Task<int> VoidForRefundAsync(LearnerDbContext db, string? quoteId, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(quoteId)) return 0;
        var rows = await db.BillingCouponRedemptions
            .Where(redemption => redemption.QuoteId == quoteId
                && (redemption.Status == BillingRedemptionStatus.Applied || redemption.Status == BillingRedemptionStatus.Reserved))
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            row.Status = BillingRedemptionStatus.Voided;
            var couponId = row.CouponId;
            if (string.IsNullOrWhiteSpace(couponId))
            {
                var normalized = Normalise(row.CouponCode);
                couponId = await db.BillingCoupons.AsNoTracking()
                    .Where(item => item.Code.ToLower() == normalized)
                    .Select(item => item.Id)
                    .FirstOrDefaultAsync(ct);
            }

            if (!string.IsNullOrWhiteSpace(couponId))
            {
                await AdjustCountAsync(db, couponId, -1, now, ct);
            }
        }

        return rows.Count;
    }

    /// <summary>
    /// Writes what was actually collected onto the quote snapshot (owner handover 2 Nov 2026, section 09: "actual amount collected"),
    /// next to the original line prices, the discount and the payable total that were stored when the quote was made. The caller saves.
    /// </summary>
    public static void RecordCollected(
        BillingQuote quote,
        decimal amount,
        string currency,
        string method,
        string? reference,
        DateTimeOffset at,
        bool matchesQuote)
    {
        try
        {
            var root = JsonNode.Parse(string.IsNullOrWhiteSpace(quote.SnapshotJson) ? "{}" : quote.SnapshotJson) as JsonObject
                ?? new JsonObject();
            root["collected"] = new JsonObject
            {
                ["amount"] = amount,
                ["currency"] = currency,
                ["method"] = method,
                ["reference"] = reference,
                ["collectedAt"] = at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                ["matchesQuote"] = matchesQuote,
            };
            quote.SnapshotJson = root.ToJsonString();
        }
        catch (JsonException)
        {
            // A snapshot that cannot be read keeps its old text; the payment and the redemption are already recorded.
        }
    }
}
