using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Mocks;

/// <summary>
/// Mocks Wave 5 — pure planner half of <see cref="MockBookingReminderWorker"/>.
///
/// Splitting the time-window decision out of the worker keeps the latter
/// concerned only with database I/O and notification dispatch (which need
/// integration tests), while the offset/firing logic gets fast unit-test
/// coverage. The planner is deterministic: same inputs ⇒ same outputs.
/// </summary>
public static class MockBookingReminderPlanner
{
    /// <summary>
    /// Every reminder time the platform knows, with the notification key that carries it. The key name always matches the
    /// offset (owner handover 2 Nov 2026: a "15m" key used to fire at 30 minutes and a "1h" key at 2 hours).
    /// </summary>
    private static readonly ReminderOffset[] KnownOffsets =
    [
        new(TimeSpan.FromHours(24), NotificationEventKey.LearnerMockReminder24h, NotificationEventKey.ExpertMockReminder24h, "reminder-24h"),
        new(TimeSpan.FromHours(2), NotificationEventKey.LearnerMockReminder2h, NotificationEventKey.ExpertMockReminder2h, "reminder-2h"),
        new(TimeSpan.FromHours(1), NotificationEventKey.LearnerMockReminder1h, NotificationEventKey.ExpertMockReminder1h, "reminder-1h"),
        new(TimeSpan.FromMinutes(30), NotificationEventKey.LearnerMockReminder30m, NotificationEventKey.ExpertMockReminder30m, "reminder-30m"),
        new(TimeSpan.FromMinutes(15), NotificationEventKey.LearnerMockReminder15m, NotificationEventKey.ExpertMockReminder15m, "reminder-15m"),
    ];

    /// <summary>
    /// The reminder offsets in **descending** order, from the admin tunable <c>notify.mock_reminder_offsets_minutes</c>
    /// (default 1440,60 = 24 hours and 1 hour). Anything that is not a known offset is ignored, and a list that leaves
    /// nothing falls back to the default so a bad value can never switch the reminders off. Each one is dispatched through
    /// the dedupe-aware notification service, so re-evaluation of the same offset is a cheap no-op.
    /// </summary>
    public static IReadOnlyList<ReminderOffset> Offsets => ResolveOffsets(Tunables.NotifyMockReminderOffsetsMinutes.Value);

    internal static IReadOnlyList<ReminderOffset> ResolveOffsets(IEnumerable<string> configuredMinutes)
    {
        var wanted = new HashSet<int>();
        foreach (var raw in configuredMinutes)
        {
            if (int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var minutes))
            {
                wanted.Add(minutes);
            }
        }

        var resolved = KnownOffsets.Where(offset => wanted.Contains((int)offset.Offset.TotalMinutes)).ToArray();
        return resolved.Length > 0
            ? resolved
            : KnownOffsets.Where(offset => (int)offset.Offset.TotalMinutes is 1440 or 60).ToArray();
    }

    /// <summary>
    /// Status values a booking must hold for reminders to fire. Once a
    /// booking transitions out of these (in_progress, completed, cancelled,
    /// any no-show variant) reminders stop.
    /// </summary>
    public static readonly IReadOnlySet<string> EligibleStatuses =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            MockBookingStatuses.Scheduled,
            MockBookingStatuses.Confirmed,
        };

    /// <summary>
    /// Returns true when <paramref name="booking"/> is inside the planning
    /// horizon (status eligible AND ScheduledStartAt is in the future AND
    /// within the largest offset + 1h buffer). Used by the worker to bound
    /// its DB query as well as by tests.
    /// </summary>
    public static bool IsInHorizon(MockBooking booking, DateTimeOffset now)
    {
        if (!EligibleStatuses.Contains(booking.Status)) return false;
        if (MockBookingPresentation.LearnerZoomJoinUrl(booking) is null) return false;
        if (booking.ScheduledStartAt <= now) return false;
        var horizon = now + Offsets[0].Offset + TimeSpan.FromHours(1);
        return booking.ScheduledStartAt <= horizon;
    }

    /// <summary>
    /// Plan dispatches for a single booking at instant <paramref name="now"/>. Deduplication policy: a booking gets AT MOST ONE
    /// reminder per recipient per call, the nearest configured offset it has crossed (<c>(start - now) &lt;= offset</c>). A
    /// booking made late, or a worker that was down, therefore never produces a burst of 24h + 2h + 1h + 30m + 15m reminders;
    /// it sends the one that is still meaningful. The worker delegates repeat protection to <c>NotificationService</c>, so the
    /// same plan emitted on the next tick simply hits the dedupe-key short-circuit.
    /// </summary>
    public static IEnumerable<PlannedReminder> Plan(MockBooking booking, DateTimeOffset now)
    {
        if (!IsInHorizon(booking, now)) yield break;

        var until = booking.ScheduledStartAt - now;
        ReminderOffset? nearest = null;
        foreach (var offset in Offsets)
        {
            if (until > offset.Offset) continue;
            nearest = offset; // descending order: the last crossed offset is the nearest one
        }

        if (nearest is not { } chosen) yield break;

        yield return new PlannedReminder(booking.Id, booking.UserId, ApplicationUserRoles.Learner, chosen.LearnerEventKey, chosen.Bucket, until);
        foreach (var expertId in AssignedExpertIds(booking))
        {
            yield return new PlannedReminder(booking.Id, expertId, ApplicationUserRoles.Expert, chosen.ExpertEventKey, $"expert-{chosen.Bucket}", until);
        }
    }

    private static IEnumerable<string> AssignedExpertIds(MockBooking booking)
    {
        if (!string.IsNullOrWhiteSpace(booking.AssignedTutorId)) yield return booking.AssignedTutorId;
        if (!string.IsNullOrWhiteSpace(booking.AssignedInterlocutorId)
            && !string.Equals(booking.AssignedInterlocutorId, booking.AssignedTutorId, StringComparison.Ordinal))
        {
            yield return booking.AssignedInterlocutorId;
        }
    }

    public readonly record struct ReminderOffset(
        TimeSpan Offset,
        NotificationEventKey LearnerEventKey,
        NotificationEventKey ExpertEventKey,
        string Bucket);

    public readonly record struct PlannedReminder(
        string BookingId,
        string RecipientId,
        string AudienceRole,
        NotificationEventKey EventKey,
        string Bucket,
        TimeSpan TimeUntilStart);
}
