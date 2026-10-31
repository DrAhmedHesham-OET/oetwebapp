using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.Performance;

/// <summary>One live-catalogue practice product with the CURRENT admin-managed price. No price is hard-coded anywhere.</summary>
public sealed record PracticeOffer(string Code, string Name, string Tagline, decimal Price, string Currency, decimal? OriginalPrice = null);

/// <summary>
/// What the dashboard's "Improve Your OET Practice" card may show this learner right now.
/// <paramref name="Products"/> is empty (and <paramref name="HiddenReason"/> says why) when nothing relevant remains to sell.
/// </summary>
public sealed record PracticeOffers(
    bool Eligible,
    string? HiddenReason,
    IReadOnlyList<PracticeOffer> Products,
    bool ShowSkillPackages,
    string SkillPackagesHref);

public interface IPracticeOffersService
{
    Task<PracticeOffers> GetAsync(string userId, CancellationToken ct);
}

/// <summary>
/// Replaces the Writing-letter add-on wall. The three products, their prices and their availability come from the live
/// billing catalogue; ownership comes from the learner's active subscription items and unlimited entitlements. A package the
/// learner already owns, or one made redundant by an unlimited entitlement, is never shown. Nothing here grants or sells
/// anything: the call to action goes through the ordinary cart and checkout, which keeps every payment and eligibility rule.
/// </summary>
public sealed class PracticeOffersService(
    LearnerDbContext db,
    IAiPackageCreditService credits,
    TimeProvider clock) : IPracticeOffersService
{
    private const string QuickCheck = "pkg_quick_check";
    private const string ExamPrepPro = "pkg_exam_prep_pro";
    private const string OetMastery = "pkg_oet_mastery";
    private const string SkillPackagesHref = "/ai-packages?tab=separate";

    private static readonly string[] OfferCodes = [QuickCheck, ExamPrepPro, OetMastery];

    // Short descriptions of what each product is for. Wording only: price and availability are always live.
    private static readonly Dictionary<string, string> Taglines = new(StringComparer.Ordinal)
    {
        [QuickCheck] = "Focused multi-skill assessments",
        [ExamPrepPro] = "More flexible assessment practice",
        [OetMastery] = "Unlimited cross-skill practice",
    };

    public async Task<PracticeOffers> GetAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // These assessment packages are for candidates sitting the computer-based test. A paper-based candidate is not shown
        // them here (they remain available from the AI packages page); everyone else, including "not sure yet", is eligible.
        var examMode = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => g.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        if (string.Equals(examMode, "paper", StringComparison.OrdinalIgnoreCase))
        {
            return Hidden("paper_based");
        }

        var snapshot = await credits.GetSnapshotAsync(userId, 1, ct);
        var allUnlimited = snapshot.WritingUnlimited && snapshot.SpeakingUnlimited && snapshot.ListeningUnlimited && snapshot.ReadingUnlimited;

        var owned = await OwnedCodesAsync(userId, now, ct);
        // Mastery is unlimited cross-skill practice, so owning it makes every other package redundant.
        if (allUnlimited || owned.Contains(OetMastery))
        {
            return Hidden("unlimited");
        }

        var hideQuickCheck = owned.Contains(QuickCheck) || owned.Contains(ExamPrepPro);
        var hideExamPrepPro = owned.Contains(ExamPrepPro);

        var rows = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.Status == BillingAddOnStatus.Active && a.AddonKind == "ai_package" && OfferCodes.Contains(a.Code))
            .OrderBy(a => a.DisplayOrder)
            .Select(a => new { a.Code, a.Name, a.Price, a.Currency, a.OriginalPriceGbp })
            .ToListAsync(ct);

        var products = rows
            .Where(r => !(r.Code == QuickCheck && hideQuickCheck) && !(r.Code == ExamPrepPro && hideExamPrepPro))
            .OrderBy(r => Array.IndexOf(OfferCodes, r.Code))
            .Select(r => new PracticeOffer(r.Code, r.Name, Taglines.GetValueOrDefault(r.Code) ?? string.Empty, r.Price, r.Currency, r.OriginalPriceGbp))
            .ToList();

        // The skill packages are redundant only when every skill is already unlimited (handled above); otherwise they stay one link away.
        return new PracticeOffers(true, products.Count == 0 ? "nothing_to_offer" : null, products, true, SkillPackagesHref);
    }

    private static PracticeOffers Hidden(string reason) => new(false, reason, [], false, SkillPackagesHref);

    /// <summary>The offer codes the learner currently owns: an active subscription holding an active, started, unexpired item.</summary>
    private async Task<HashSet<string>> OwnedCodesAsync(string userId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await (
            from item in db.SubscriptionItems.AsNoTracking()
            join subscription in db.Subscriptions.AsNoTracking()
                on item.SubscriptionId equals subscription.Id
            where subscription.UserId == userId
                  && (subscription.Status == SubscriptionStatus.Active
                      || subscription.Status == SubscriptionStatus.Trial
                      || subscription.Status == SubscriptionStatus.FreezeRequested)
                  && subscription.StartedAt <= now
                  && (subscription.ExpiresAt == null || subscription.ExpiresAt > now)
                  && OfferCodes.Contains(item.ItemCode)
                  && item.Status == SubscriptionItemStatus.Active
                  && item.StartsAt <= now
            select new { item.ItemCode, item.EndsAt }).ToListAsync(ct);

        // The end date is checked in memory: EF InMemory does not reliably translate `EndsAt == null || EndsAt > now`.
        return rows
            .Where(r => r.EndsAt is null || r.EndsAt > now)
            .Select(r => r.ItemCode)
            .ToHashSet(StringComparer.Ordinal);
    }
}
