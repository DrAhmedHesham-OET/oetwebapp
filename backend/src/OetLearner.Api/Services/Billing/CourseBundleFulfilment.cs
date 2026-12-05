using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// The ONE entry point every fulfilment path calls for the Full Course / Crash bundles (owner brief 28 Oct 2026,
/// docs/FULL-CRASH-BUNDLES-2026-10-29.md sections 2 and 4): checkout completion, proof approval, admin Mark as
/// Fulfilled and the admin package grant. One function means the same package always produces the same grant, whichever
/// path delivered it, and every part of it is idempotent so a replay or a second path adds nothing.
///
/// <para>
/// It (1) mints the website practice lot (<see cref="IAiPackageCreditService.GrantPlanWebsitePracticeAsync"/>), reading the
/// counts from the immutable <see cref="BillingPlanVersion"/> the buyer is pinned to (live plan as fallback), and (2) when
/// the order upgrades a lower tier of the same family and category, carries the replaced subscription's remaining personal
/// letters / private sessions across (new remaining = old remaining + max(0, new bundle - old bundle)) and rolls its website
/// lots forward. Call it AFTER <see cref="SubscriptionBundleInitializer.ApplyPlanEntitlements(Subscription, BillingPlanVersion, DateTimeOffset)"/>,
/// which assigns the personal counters.
/// </para>
/// </summary>
internal static class CourseBundleFulfilment
{
    private const string CarryOverScope = "bundle_upgrade_carry";

    /// <summary>The numbers a plan version (or live plan) carries for the bundle. Website counts are assessments / exams, not credits.</summary>
    internal sealed record BundleCounts(
        string Code,
        string Name,
        int PersonalLetters,
        int PrivateSessions,
        int Writing,
        int Speaking,
        int Listening,
        int Reading);

    /// <summary>The immutable version first (an admin edit after purchase must not change what was bought), then the live plan.</summary>
    internal static async Task<BundleCounts?> LoadCountsAsync(
        LearnerDbContext db, string? planVersionId, string? planCodeOrId, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(planVersionId))
        {
            var version = await db.BillingPlanVersions.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Id == planVersionId, ct);
            if (version is not null)
            {
                return new BundleCounts(
                    version.Code,
                    version.Name,
                    version.BundledWritingAssessments,
                    version.BundledSpeakingSessions,
                    version.WebsiteWritingAssessments,
                    version.WebsiteSpeakingCards,
                    version.WebsiteListeningExams,
                    version.WebsiteReadingExams);
            }
        }

        if (string.IsNullOrWhiteSpace(planCodeOrId))
        {
            return null;
        }

        var plan = await db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Code == planCodeOrId || row.Id == planCodeOrId, ct);
        return plan is null
            ? null
            : new BundleCounts(
                plan.Code,
                plan.Name,
                plan.BundledWritingAssessments,
                plan.BundledSpeakingSessions,
                plan.WebsiteWritingAssessments,
                plan.WebsiteSpeakingCards,
                plan.WebsiteListeningExams,
                plan.WebsiteReadingExams);
    }

    /// <summary>
    /// Grants the bundle for <paramref name="subscription"/> (tracked, plan and version already stamped).
    /// <paramref name="computerBasedOverride"/> is set only by an admin grant that named the exam mode.
    /// <paramref name="orderReference"/> is the order's own reference (checkout <c>plan:{quote}:{code}</c>, approval
    /// <c>manual:{request}:{code}</c>, Mark as Fulfilled <c>plan:{subscription}:{code}</c>, admin grant its package key);
    /// the lot reference is that plus <c>:site</c>. <paramref name="adminGrant"/> files the lot under the admin-package
    /// source (so the admin date-window sync reaches it) and never carries a replaced subscription across: an admin grant
    /// adds a package, it does not replace one.
    /// </summary>
    internal static async Task ApplyAsync(
        LearnerDbContext db,
        IAiPackageCreditService? credits,
        Subscription subscription,
        string orderReference,
        bool adminGrant,
        CancellationToken ct,
        bool? computerBasedOverride = null,
        string? sameOrderQuoteId = null)
    {
        var counts = await LoadCountsAsync(db, subscription.PlanVersionId, subscription.PlanId, ct);
        // Every legacy plan (no website counts, not in a bundle chain) leaves here at the cost of one read.
        if (counts is null
            || (counts.Writing + counts.Speaking + counts.Listening + counts.Reading == 0
                && CourseBundlePolicy.Family(subscription.PlanId) is null))
        {
            return;
        }

        var replaced = adminGrant ? null : await FindReplacedBundleAsync(db, subscription, sameOrderQuoteId, ct);
        var replacedCounts = replaced is null
            ? null
            : await LoadCountsAsync(db, replaced.PlanVersionId, replaced.PlanId, ct);
        if (replacedCounts is null)
        {
            replaced = null;
        }

        if (credits is not null && !UltimateCoursePolicy.IsUltimatePlanCode(counts.Code))
        {
            // An admin grant states the exam mode explicitly; every other path reads the learner's saved goal.
            var computerBased = computerBasedOverride ?? await IsComputerBasedAsync(db, subscription.UserId, adminGrant, ct);
            // The same key the orphan sweep, refund and park paths derive from the subscription (PlanId, as stored).
            var source = adminGrant
                ? AiPackageCreditSources.AdminPackage(subscription.Id, subscription.PlanId)
                : AiPackageCreditSources.Plan(subscription.Id, subscription.PlanId);
            await credits.GrantPlanWebsitePracticeAsync(
                subscription.UserId,
                counts.Code,
                counts.Name,
                counts.Writing,
                counts.Speaking,
                counts.Listening,
                counts.Reading,
                orderReference,
                subscription.ExpiresAt ?? subscription.StartedAt.AddDays(SubscriptionBundleInitializer.MaxAccessDurationDays),
                source,
                subscription.StartedAt,
                computerBased,
                ct,
                replaced is null ? null : AiPackageCreditSources.PlanKeys(replaced.Id, replaced.PlanId));
        }

        if (replaced is not null && replacedCounts is not null)
        {
            await CarryOverPersonalBalancesAsync(db, replaced, replacedCounts, subscription, counts, ct);
        }
    }

    /// <summary>Computer-Based at grant time: only an EXPLICIT computer / home mode grants the website Listening/Reading exams now; Paper, unsure and a missing mode withhold them until the learner saves a computer mode (never a silent default to Computer-Based, Final Master brief 30 Oct 2026).</summary>
    /// <remarks>
    /// Product rule 5 Dec 2026 (<see cref="ExamFormatPolicy"/>): a NEW purchase by a profession other than Medicine or Nursing is always
    /// Computer-Based, whatever the stored goal says (a stale Paper selection, "not sure" or nothing), so its website Listening and Reading
    /// exams are granted. This reads and writes nothing else: the stored goal and every earlier subscription, lot and entitlement stay
    /// exactly as they were (no migration), and the later top-up (<c>EnsureBundleListeningReadingAsync</c>) still follows the stored goal only.
    /// An admin grant is not a candidate purchase and keeps its own rule (an explicit mode, else the stored goal).
    /// </remarks>
    private static async Task<bool> IsComputerBasedAsync(LearnerDbContext db, string userId, bool adminGrant, CancellationToken ct)
    {
        if (!adminGrant)
        {
            var professionId = await db.Users.AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => user.ActiveProfessionId)
                .FirstOrDefaultAsync(ct);
            if (!ExamFormatPolicy.IsPaperEligible(professionId))
            {
                return true;
            }
        }

        var mode = await db.Goals.AsNoTracking()
            .Where(goal => goal.UserId == userId)
            .Select(goal => goal.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        return CourseBundlePolicy.IsComputerExamMode(mode);
    }

    /// <summary>
    /// The lower tier (same family and category) this order upgrades. Found whether the replaced-subscription cancellation
    /// has already run (it was cancelled after this order's scaffold was created) or not, so every path resolves the same
    /// predecessor. A lapsed subscription is never one: it carries nothing forward.
    /// </summary>
    private static async Task<Subscription?> FindReplacedBundleAsync(
        LearnerDbContext db, Subscription subscription, string? sameOrderQuoteId, CancellationToken ct)
    {
        if (CourseBundlePolicy.Family(subscription.PlanId) is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        // Two packages of one cart are independent: neither is "the lower tier" the other upgrades.
        var orderPrimaryId = string.IsNullOrWhiteSpace(sameOrderQuoteId)
            ? null
            : await db.BillingQuotes.AsNoTracking().Where(q => q.Id == sameOrderQuoteId).Select(q => q.SubscriptionId).FirstOrDefaultAsync(ct);
        var others = await db.Subscriptions.AsNoTracking()
            .Where(row => row.UserId == subscription.UserId
                && row.Id != subscription.Id
                && row.PlanId != Subscription.StandaloneAddonPlanId
                && (row.ExpiresAt == null || row.ExpiresAt > now))
            .ToListAsync(ct);
        return others
            .Where(row => sameOrderQuoteId is null
                || (!CartPlanOrder.IsExtraOf(row.Id, sameOrderQuoteId) && !string.Equals(row.Id, orderPrimaryId, StringComparison.Ordinal)))
            .Where(row => CourseBundlePolicy.IsUpgrade(row.PlanId, subscription.PlanId)
                && (SubscriptionStateMachine.CurrentOwnershipStatuses.Contains(row.Status)
                    || (row.Status == SubscriptionStatus.Cancelled && row.ChangedAt >= subscription.StartedAt)))
            .OrderByDescending(row => CourseBundlePolicy.Tier(row.PlanId))
            .ThenByDescending(row => row.ChangedAt)
            .FirstOrDefault();
    }

    /// <summary>
    /// Personal letters and private sessions: new remaining = old remaining + max(0, new bundle - old bundle). Applied once
    /// per new subscription (an idempotency record), because the plan-entitlement helper assigns the plain bundle value and
    /// a replay must not hand back what the learner has since used.
    /// </summary>
    private static async Task CarryOverPersonalBalancesAsync(
        LearnerDbContext db,
        Subscription replaced,
        BundleCounts replacedCounts,
        Subscription subscription,
        BundleCounts counts,
        CancellationToken ct)
    {
        var key = AddonGrantProcessor.FitDatabaseKey(subscription.Id);
        if (db.IdempotencyRecords.Local.Any(row => row.Scope == CarryOverScope && row.Key == key)
            || await db.IdempotencyRecords.AsNoTracking().AnyAsync(row => row.Scope == CarryOverScope && row.Key == key, ct))
        {
            return;
        }

        subscription.WritingAssessmentsRemaining = checked(
            replaced.WritingAssessmentsRemaining + Math.Max(0, counts.PersonalLetters - replacedCounts.PersonalLetters));
        subscription.SpeakingSessionsRemaining = checked(
            replaced.SpeakingSessionsRemaining + Math.Max(0, counts.PrivateSessions - replacedCounts.PrivateSessions));

        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Id = $"idem_{Guid.NewGuid():N}",
            Scope = CarryOverScope,
            Key = key,
            ResponseJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                replacedSubscriptionId = replaced.Id,
                writingAssessmentsRemaining = subscription.WritingAssessmentsRemaining,
                speakingSessionsRemaining = subscription.SpeakingSessionsRemaining,
            }),
            CreatedAt = DateTimeOffset.UtcNow,
        });
    }
}
