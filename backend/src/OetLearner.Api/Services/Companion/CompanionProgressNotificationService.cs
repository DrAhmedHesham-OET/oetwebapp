using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

public interface ICompanionProgressNotificationService
{
    /// <summary>
    /// The scheduled pass: for every CONSENTED learner, the weekly progress
    /// summary (deduped per week by the platform's own dedup key) and a
    /// relevance-matched practice alert (deduped per week per sub-test). Bounded
    /// per pass; the next pass walks the rest.
    /// </summary>
    Task<int> DispatchAsync(CancellationToken ct);

    /// <summary>
    /// F-122 — a positive-moment prompt, fired ONLY from an authoritative
    /// qualifying transition (mastered an Error-DNA pattern; an official result
    /// meeting every stated target), consent-gated, and deduped to one prompt per
    /// learner per 30-day bucket. Never fired after failure or frustration.
    /// </summary>
    Task<bool> NotifyPositiveMomentAsync(string userId, string achievement, string invite, CancellationToken ct);
}

/// <summary>
/// P09 (F-116/F-118/F-122): consented companion progress delivery over the
/// platform's own notification pipeline. Every send is gated on the learner's
/// <c>ProgressNotificationsEnabled</c> consent; dedup and cooldown come from the
/// pipeline's own per-(event, account, entity, bucket) dedup key; quiet hours and
/// channel toggles are enforced at DELIVERY by the existing pipeline; email is
/// off for these events in the catalog. Nothing is sent without consent, and a
/// prompt is never the response to failure or frustration.
/// </summary>
public sealed class CompanionProgressNotificationService(
    LearnerDbContext db,
    NotificationService notifications,
    TimeProvider clock) : ICompanionProgressNotificationService
{
    private static int MaxLearnersPerPass => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftProgressNotifyMaxLearners.Value;

    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        // Consent is the gate: only learners who opted in are even enumerated.
        var consented = await db.CompanionPreferences.AsNoTracking()
            .Where(p => p.ProgressNotificationsEnabled)
            .OrderBy(p => p.UserId)
            .Take(MaxLearnersPerPass)
            .Select(p => p.UserId)
            .ToListAsync(ct);

        var today = clock.GetUtcNow().Date;
        var daysSinceMonday = ((int)today.DayOfWeek + 6) % 7; // Monday=0
        var weekStart = today.AddDays(-daysSinceMonday);
        var weekBucket = weekStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var sent = 0;

        // No weekly summaries or practice alerts while the candidate's subscriptions are frozen (owner handover 2 Nov 2026).
        var frozenUserIds = await AccountFreezePauser.ActiveFreezeUserIdsAsync(db, consented, ct);

        foreach (var userId in consented)
        {
            ct.ThrowIfCancellationRequested();
            if (frozenUserIds.Contains(userId))
            {
                continue;
            }

            // F-118 — the weekly progress summary, from the ACTIVE plan's real
            // items. A learner with no plan gets no summary (nothing to report is
            // not a zero to dress up), and the weekly bucket dedups to one per week.
            var plan = await db.StudyPlans.AsNoTracking()
                .Where(p => p.UserId == userId && p.IsActive)
                .OrderByDescending(p => p.GeneratedAt)
                .Select(p => p.Id)
                .FirstOrDefaultAsync(ct);
            if (plan is not null)
            {
                var items = await db.StudyPlanItems.AsNoTracking()
                    .Where(i => i.StudyPlanId == plan
                                && i.DueDate >= DateOnly.FromDateTime(weekStart)
                                && i.DueDate <= DateOnly.FromDateTime(today))
                    .Select(i => new { i.Status })
                    .ToListAsync(ct);
                if (items.Count > 0)
                {
                    var completed = items.Count(i => i.Status == StudyPlanItemStatus.Completed);
                    var summary = $"This week: {completed} of {items.Count} planned items completed" +
                                  (completed == items.Count ? " — a full week." : ".");
                    await notifications.CreateForLearnerAsync(
                        NotificationEventKey.LearnerCompanionWeeklyProgress,
                        userId,
                        "StudyPlan",
                        plan,
                        weekBucket,
                        new Dictionary<string, object?>
                        {
                            ["summary"] = summary,
                            ["itemTitle"] = "Weekly progress",
                            ["dueLabel"] = "week of " + weekBucket,
                        },
                        ct);
                    sent++;
                }
            }

            // F-116 — relevance-matched practice alert: the learner's most-evidenced
            // weakness sub-test maps to its real practice surface. One per sub-test
            // per week (the entity id carries both).
            var topWeakness = await db.ErrorDnaEntries.AsNoTracking()
                .Where(e => e.UserId == userId && e.MasteryScore < 80
                            && e.Subtest != "general" && e.Subtest != "writing" && e.Subtest != "speaking")
                .OrderByDescending(e => e.EvidenceCount)
                .Select(e => new { e.Subtest, e.Pattern })
                .FirstOrDefaultAsync(ct);
            if (topWeakness is not null)
            {
                var destinationId = topWeakness.Subtest == "listening" ? "listening.practice" : "reading.practice";
                await notifications.CreateForLearnerAsync(
                    NotificationEventKey.LearnerCompanionWeeklyProgress,
                    userId,
                    "PracticeAlert",
                    $"{destinationId}:{weekBucket}",
                    weekBucket,
                    new Dictionary<string, object?>
                    {
                        ["summary"] = $"Your {topWeakness.Subtest} work keeps surfacing \"{topWeakness.Pattern}\" — a short focused set would help.",
                        ["itemTitle"] = char.ToUpperInvariant(topWeakness.Subtest[0]) + topWeakness.Subtest[1..] + " practice",
                        ["dueLabel"] = "this week",
                    },
                    ct);
                sent++;
            }
        }

        return sent;
    }

    public async Task<bool> NotifyPositiveMomentAsync(string userId, string achievement, string invite, CancellationToken ct)
    {
        // Consent first: an unconsenting learner is never prompted.
        var consented = await db.CompanionPreferences.AsNoTracking()
            .AnyAsync(p => p.UserId == userId && p.ProgressNotificationsEnabled, ct);
        if (!consented) return false;
        if (await AccountFreezePauser.IsAccountFrozenAsync(db, userId, ct)) return false;

        // Cooldown: the 30-day bucket in the dedup key means at most one positive
        // prompt per learner per 30 days, and a repeated identical achievement in
        // the same bucket collapses entirely.
        var bucket = $"30d:{clock.GetUtcNow().UtcDateTime:yyyy-MM}";
        var id = await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerCompanionPositiveMoment,
            userId,
            "Achievement",
            $"{userId}:{bucket}",
            bucket,
            new Dictionary<string, object?>
            {
                ["achievement"] = achievement,
                ["invite"] = invite,
            },
            ct);
        return !string.IsNullOrWhiteSpace(id);
    }

}
