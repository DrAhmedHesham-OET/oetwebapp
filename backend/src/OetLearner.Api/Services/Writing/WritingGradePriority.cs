using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026). The single place that decides which Writing
/// submissions are processed ahead of standard assessment-package submissions.
/// <list type="bullet">
///   <item>The BACKEND decides, from verified ownership only: an active <c>pkg_oet_mastery</c> subscription item. No
///   request field, header or client input is ever read.</item>
///   <item>Priority applies AFTER the mandatory 15-minute minimum release hold: that hold is derived at read time
///   (<see cref="WritingResultRelease"/>) and nothing here touches it, so a Mastery letter is never released early.</item>
///   <item>It only ORDERS work that is already due (the recovery sweep) and picks the lane a run asks of the subscription
///   sidecar and the shared reviewer gate. It changes no grading, review, rulebook, scoring or validator decision, and
///   it never makes a row due earlier.</item>
///   <item>Nothing is stored on the submission: the lane is recomputed at every run, so retries, fallbacks, re-queues and
///   a manual Retry all pick it up again, and an expired Mastery package stops getting it immediately.</item>
///   <item>Kill switch: FeatureFlags row <see cref="FlagKey"/> with Enabled = false turns the whole lane off (everything
///   is normal, no header, plain SubmittedAt order). An absent row means ON. Unreadable means OFF (legacy behaviour).</item>
///   <item>No quotas: there is no per-learner cap anywhere. Standard letters cannot starve: bounded aging (see
///   <see cref="Order"/>) serves a long-waiting standard letter in the priority class.</item>
/// </list>
/// </summary>
public static class WritingGradePriority
{
    /// <summary>The lane name of a Mastery run.</summary>
    public const string PriorityLane = "priority";

    /// <summary>The lane name of every other run.</summary>
    public const string NormalLane = "normal";

    /// <summary>FeatureFlags key. Enabled = false switches the priority lane off; an absent row means on.</summary>
    public const string FlagKey = "writing_priority_queue";

    /// <summary>Why a run is in the priority lane (audit details). Also used for an Ultimate OET Course owner: the lane
    /// decision is one verified-ownership fact, not a per-package label.</summary>
    public const string MasteryReason = "oet_mastery";

    /// <summary>AuditEvent identity of a lane decision. The action is deliberately NOT prefixed <c>writing.</c>, so the
    /// /admin/writing/audit page (which lists <c>writing.</c> actions) is not flooded with one row per run.</summary>
    public const string AuditActorId = "system:writing-queue";

    public const string AuditActorName = "Writing queue";
    public const string AuditActionPriority = "queue.writing.lane.priority";
    public const string AuditActionNormal = "queue.writing.lane.normal";

    /// <summary>The ONE ItemCode the ownership check matches (the OET Mastery package, Package 32).</summary>
    private const string MasteryItemCode = "pkg_oet_mastery";

    /// <summary>The recovery sweep orders at most this many of the oldest due rows (a backlog beyond it is far outside
    /// the platform's real volume; those rows are still served oldest first once the older ones drain).</summary>
    public static int SweepWindow => Tunables.WritingLeftPrioritySweepWindow.Value;

    private static readonly IReadOnlySet<string> NoOwners = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>One due submission as the ordering sees it. <see cref="DueAt"/> is
    /// <c>NextAutoRetryAt ?? SubmittedAt</c>.</summary>
    public sealed record QueueRow(Guid Id, string UserId, DateTimeOffset SubmittedAt, DateTimeOffset DueAt);

    /// <summary>Operational counts of the rows the sweep would pick right now.</summary>
    public sealed record QueueSnapshot(bool Enabled, int DueNow, int PriorityDue, int NormalDue, double OldestDueAgeSeconds);

    /// <summary>The lane of a run: <see cref="PriorityLane"/> only when the switch is on AND the learner owns Mastery.</summary>
    public static string LaneOf(bool enabled, bool isMasteryOwner)
        => enabled && isMasteryOwner ? PriorityLane : NormalLane;

    /// <summary>
    /// The order the sweep serves due rows in: the priority class first, then <c>SubmittedAt</c> ascending, then
    /// <c>Id</c>. A row is in the priority class when its learner is a Mastery owner, OR (bounded aging) when it has been due
    /// for at least <paramref name="aging"/> (<paramref name="aging"/> &lt;= 0 = strict priority, no aging). Aging only
    /// matters while a Mastery row is waiting: with no Mastery owner among the rows the result is exactly the legacy order
    /// (<c>SubmittedAt</c>, then <c>Id</c>), so a platform without Mastery traffic behaves as before. The result is a
    /// permutation of <paramref name="rows"/>: nothing is added or dropped.
    /// </summary>
    public static IReadOnlyList<QueueRow> Order(
        IEnumerable<QueueRow> rows,
        IReadOnlySet<string> masteryUserIds,
        DateTimeOffset now,
        TimeSpan aging)
    {
        var list = rows.ToList();
        if (masteryUserIds.Count == 0 || !list.Any(r => masteryUserIds.Contains(r.UserId)))
        {
            return list.OrderBy(r => r.SubmittedAt).ThenBy(r => r.Id).ToList();
        }

        bool InPriorityClass(QueueRow r)
            => masteryUserIds.Contains(r.UserId) || (aging > TimeSpan.Zero && now - r.DueAt >= aging);

        return list
            .OrderBy(r => InPriorityClass(r) ? 0 : 1)
            .ThenBy(r => r.SubmittedAt)
            .ThenBy(r => r.Id)
            .ToList();
    }

    /// <summary>
    /// The kill switch, read uncached (newest row of the key wins, like the reviewer flags). An absent row = enabled.
    /// Fail-safe: an unreadable table = disabled, i.e. the legacy order and no priority header.
    /// </summary>
    public static async Task<bool> IsEnabledAsync(LearnerDbContext db, CancellationToken ct)
    {
        try
        {
            var flag = await db.FeatureFlags.AsNoTracking()
                .Where(f => f.Key == FlagKey)
                .OrderByDescending(f => f.UpdatedAt)
                .Select(f => new { f.Enabled })
                .FirstOrDefaultAsync(ct);
            return flag is null || flag.Enabled;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when <paramref name="userId"/> currently owns an active OET Mastery (Package 32) item. This DUPLICATES the
    /// predicate of <c>AiPackageCreditService.HasActiveUnlimitedGradingAsync</c> (Services/Billing/AiPackageCreditService.Ledger.cs)
    /// on purpose, so the ledger and its interfaces stay untouched: keep the two in step. Fail-safe: any error = not an owner.
    /// </summary>
    public static async Task<bool> IsMasteryOwnerAsync(
        LearnerDbContext db, string userId, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;
        var owners = await MasteryOwnersAsync(db, [userId], now, ct);
        return owners.Contains(userId);
    }

    /// <summary>
    /// The subset of <paramref name="userIds"/> that currently own an active OET Mastery item, from ONE query. Same predicate
    /// as <c>AiPackageCreditService.HasActiveUnlimitedGradingAsync</c> (see <see cref="IsMasteryOwnerAsync"/>): an active
    /// subscription (Active, Trial or FreezeRequested; started; not expired) with an active, started
    /// <c>pkg_oet_mastery</c> item whose end is null or in the future (that last check runs in memory, because EF InMemory
    /// does not reliably translate <c>EndsAt == null || EndsAt &gt; now</c>). Fail-safe: any error = nobody is an owner.
    /// <para>
    /// Also in the lane: a live Ultimate OET Course subscription (owner brief 15 Oct 2026, "priority support"). Same
    /// status/expiry window, read from the subscription row itself, so it is verified ownership like Mastery and is
    /// still never a request field. The kill switch and the 15-minute release hold apply to it exactly the same way.
    /// </para>
    /// </summary>
    public static async Task<IReadOnlySet<string>> MasteryOwnersAsync(
        LearnerDbContext db, IEnumerable<string> userIds, DateTimeOffset now, CancellationToken ct)
    {
        var ids = userIds
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (ids.Count == 0) return NoOwners;

        try
        {
            var rows = await (
                from item in db.SubscriptionItems.AsNoTracking()
                join subscription in db.Subscriptions.AsNoTracking()
                    on item.SubscriptionId equals subscription.Id
                where ids.Contains(subscription.UserId)
                      && (subscription.Status == SubscriptionStatus.Active
                          || subscription.Status == SubscriptionStatus.Trial
                          || subscription.Status == SubscriptionStatus.FreezeRequested)
                      && subscription.StartedAt <= now
                      && (subscription.ExpiresAt == null || subscription.ExpiresAt > now)
                      && item.ItemCode == MasteryItemCode
                      && item.Status == SubscriptionItemStatus.Active
                      && item.StartsAt <= now
                select new { subscription.UserId, item.EndsAt }).ToListAsync(ct);

            var owners = rows
                .Where(r => r.EndsAt is null || r.EndsAt > now)
                .Select(r => r.UserId)
                .ToHashSet(StringComparer.Ordinal);

            var codePrefix = UltimateCoursePolicy.CodePrefix;
            var idPrefix = "plan_" + codePrefix;
            var ultimateRows = await db.Subscriptions.AsNoTracking()
                .Where(subscription => ids.Contains(subscription.UserId)
                      && (subscription.Status == SubscriptionStatus.Active
                          || subscription.Status == SubscriptionStatus.Trial
                          || subscription.Status == SubscriptionStatus.FreezeRequested)
                      && subscription.StartedAt <= now
                      && (subscription.PlanId.StartsWith(codePrefix) || subscription.PlanId.StartsWith(idPrefix)))
                .Select(subscription => new { subscription.UserId, subscription.ExpiresAt })
                .ToListAsync(ct);
            foreach (var ultimate in ultimateRows)
            {
                if (ultimate.ExpiresAt is null || ultimate.ExpiresAt > now) owners.Add(ultimate.UserId);
            }

            return owners;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return NoOwners;
        }
    }

    /// <summary>
    /// What the recovery sweep would pick up right now, split by lane (admin telemetry). Same due predicate and the same
    /// 500-row window as <see cref="WritingGradeRecovery.DueQueuedIdsAsync"/>; the lane is the verified ownership of the
    /// row's learner. Read-only.
    /// </summary>
    public static async Task<QueueSnapshot> SnapshotAsync(LearnerDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var enabled = await IsEnabledAsync(db, ct);
        var rows = await WritingGradeRecovery.DueQuery(db, now)
            .OrderBy(s => s.SubmittedAt)
            .Select(s => new { s.UserId, s.SubmittedAt, s.NextAutoRetryAt })
            .Take(SweepWindow)
            .ToListAsync(ct);
        if (rows.Count == 0) return new QueueSnapshot(enabled, 0, 0, 0, 0);

        var owners = enabled
            ? await MasteryOwnersAsync(db, rows.Select(r => r.UserId), now, ct)
            : NoOwners;
        var priority = rows.Count(r => owners.Contains(r.UserId));
        var oldest = rows.Min(r => r.NextAutoRetryAt ?? r.SubmittedAt);
        return new QueueSnapshot(
            enabled,
            rows.Count,
            priority,
            rows.Count - priority,
            Math.Max(0d, (now - oldest).TotalSeconds));
    }
}
