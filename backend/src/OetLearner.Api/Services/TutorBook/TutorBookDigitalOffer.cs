using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.TutorBook;

/// <summary>
/// The Tutor Book "Digital edition coming soon" offer (owner brief v1.2, 8 Dec 2026, sections 04-05; docs/TUTOR-BOOK-DIGITAL-OFFER-2026-12-08.md).
/// The page sells the EXISTING £45 Tutor Book package (plan <c>tutor-book</c>, never the subscriber add-on <c>tutor-book-addon</c>);
/// a paid order placed from it records ONE locked future digital-access entitlement per learner. Nothing digital opens, no AI is
/// called and no credit is consumed until the owner releases the digital edition (<see cref="Tunables.TutorBookDigitalReleased"/>).
/// </summary>
public static class TutorBookDigitalOffer
{
    public const string OfferCode = "tutorbook-digital";
    public const string PlanCode = ListeningRecallsPolicy.TutorBookPlanCode;
    /// <summary>The package row id (older subscriptions may store it instead of the code).</summary>
    private const string PlanRowId = "plan_" + ListeningRecallsPolicy.TutorBookPlanCode;
    public const string PackageSlug = "tutorbook-first-edition-2026";
    public const string DefaultHeadline = "Discover our 2026 Tutor Book";

    public static bool IsOffer(string? code) => string.Equals(code?.Trim(), OfferCode, StringComparison.OrdinalIgnoreCase);

    public static string Headline()
    {
        var value = Tunables.TutorBookPromoHeadline.Value;
        return string.IsNullOrWhiteSpace(value) ? DefaultHeadline : value.Trim();
    }

    /// <summary>
    /// What the learner Tutor Book page needs: the LIVE £45 package price (from the package row, so an admin price change shows at
    /// once), whether this learner already holds a reservation or a Tutor Book package, and the release lock.
    /// </summary>
    public static async Task<object> GetStatusAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var plan = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Code == PlanCode)
            .Select(p => new { p.Name, p.Price, p.Currency, p.Status, p.IsVisible, p.IsDraft })
            .FirstOrDefaultAsync(ct);
        var purchasable = plan is not null && plan.Status == BillingPlanStatus.Active && plan.IsVisible && !plan.IsDraft;
        var reservation = await db.TutorBookDigitalReservations.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => new { r.CreatedAt, r.Status })
            .FirstOrDefaultAsync(ct);
        var ownsTutorBook = await OwnsTutorBookAsync(db, userId, ct);
        var offerOpen = Tunables.TutorBookDigitalOfferEnabled.Value && purchasable;
        return new
        {
            offerCode = OfferCode,
            planCode = PlanCode,
            packageSlug = PackageSlug,
            headline = Headline(),
            planName = plan?.Name,
            price = plan?.Price,
            currency = plan?.Currency,
            offerOpen,
            released = Tunables.TutorBookDigitalReleased.Value,
            digitalReserved = reservation is not null,
            reservedAt = reservation?.CreatedAt,
            ownsTutorBook,
            // One purchase only: nothing more to buy once digital access is reserved, and an existing Tutor Book owner is not sold
            // a second copy from this page (earlier buyers are a separate owner decision).
            canBuy = offerOpen && reservation is null && !ownsTutorBook,
        };
    }

    /// <summary>An active (or paid-and-awaiting-approval) £45 Tutor Book package of this learner.</summary>
    public static Task<bool> OwnsTutorBookAsync(LearnerDbContext db, string userId, CancellationToken ct)
        => db.Subscriptions.AsNoTracking().AnyAsync(s => s.UserId == userId && (s.PlanId == PlanCode || s.PlanId == PlanRowId)
            && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Pending
                || s.Status == SubscriptionStatus.FreezeRequested), ct);

    /// <summary>
    /// The quote side (called while the order is prepared): an order may carry the offer only while the offer is open, only when
    /// it contains the £45 Tutor Book package, and never for a learner who already holds a reservation or a current Tutor Book
    /// package (no second purchase; earlier buyers are a separate owner decision).
    /// Returns false when the order does not contain the package (the tag is then simply not applied).
    /// </summary>
    public static async Task<bool> ValidateForQuoteAsync(LearnerDbContext db, string userId, BillingQuote quote, CancellationToken ct)
    {
        if (!Tunables.TutorBookDigitalOfferEnabled.Value)
        {
            throw ApiException.Validation("tutor_book_offer_closed", "The Tutor Book digital access offer is not available at the moment.");
        }
        if (!string.Equals(quote.PlanCode, PlanCode, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (await db.TutorBookDigitalReservations.AsNoTracking().AnyAsync(r => r.UserId == userId, ct))
        {
            throw ApiException.Validation("tutor_book_digital_already_reserved",
                "Your digital access to the Tutor Book is already reserved. You do not need to buy it again.");
        }
        if (await OwnsTutorBookAsync(db, userId, ct))
        {
            throw ApiException.Validation("tutor_book_already_owned",
                "You already have the Tutor Book. Digital access for earlier Tutor Book buyers will be announced separately.");
        }
        return true;
    }

    /// <summary>
    /// The payment side: records the reservation for a PAID order that carries the offer and includes the £45 package. Idempotent
    /// and duplicate-proof (one row per learner, enforced by the unique index with ON CONFLICT DO NOTHING), so a webhook replay,
    /// a second server or a second paid order can never create a second entitlement or fail the payment that was already taken.
    /// </summary>
    public static async Task RecordForPaidOrderAsync(
        LearnerDbContext db, string userId, BillingQuote quote, string? subscriptionId, DateTimeOffset now, CancellationToken ct)
    {
        if (!IsOffer(quote.OfferCode) || !string.Equals(quote.PlanCode, PlanCode, StringComparison.OrdinalIgnoreCase)) return;
        var id = $"tbd_{Guid.NewGuid():N}";
        var currency = string.IsNullOrWhiteSpace(quote.Currency) ? "GBP" : quote.Currency;
        const string status = "reserved";
        await db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO ""TutorBookDigitalReservations""
    (""Id"", ""UserId"", ""QuoteId"", ""SubscriptionId"", ""PlanCode"", ""OfferCode"", ""AmountPaid"", ""Currency"", ""Status"", ""CreatedAt"")
VALUES ({id}, {userId}, {quote.Id}, {subscriptionId}, {PlanCode}, {OfferCode}, {quote.TotalAmount}, {currency}, {status}, {now})
ON CONFLICT (""UserId"") DO NOTHING", ct);
    }
}
