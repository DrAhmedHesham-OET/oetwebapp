using System.Globalization;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// Single source of truth for the enforced Speaking tutor booking rules. The numbers are admin tunables
/// (Admin &gt; Settings &gt; All backend tunables, "Speaking booking"); the defaults are the PDF values
/// (7 days, 24 hours, reminders at 24 h / 1 h / 15 min), so nothing changes until an admin edits one.
/// </summary>
public static class SpeakingBookingPolicy
{
    /// <summary>The PDF reminder offsets in minutes, used when the admin list is empty or unreadable.</summary>
    private static readonly int[] DefaultReminderMinutes = [1440, 60, 15];

    /// <summary>Whole days before the exam inside which tutor booking is closed.</summary>
    public static int TutorWindowDays => Tunables.SpeakingLeftBookingTutorWindowDays.Value;

    /// <summary>Hours before the start beyond which a cancellation earns a full refund.</summary>
    public static int CancellationWindowHours => Tunables.SpeakingLeftBookingCancellationHours.Value;

    public static bool TutorWindowClosed(DateOnly? targetExamDate, DateOnly today)
        => targetExamDate is null || targetExamDate.Value.DayNumber - today.DayNumber < TutorWindowDays;

    /// <summary>Exactly the window is not eligible; only strictly more than the window is.</summary>
    public static bool FullRefundEligible(DateTimeOffset scheduledStartAt, DateTimeOffset now)
        => scheduledStartAt - now > TimeSpan.FromHours(CancellationWindowHours);

    public static bool RescheduleAllowed(DateTimeOffset scheduledStartAt, DateTimeOffset now)
        => scheduledStartAt > now;

    /// <summary>The reminder offsets in minutes before the start (admin list, positive whole minutes only).</summary>
    public static int[] ReminderOffsetsMinutes()
    {
        var items = Tunables.SpeakingLeftBookingReminderMinutes.Value
            .Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Where(n => n > 0)
            .Distinct()
            .ToArray();
        return items.Length > 0 ? items : DefaultReminderMinutes;
    }

    /// <summary>Default: <c>[1440, 60, 15]</c>.</summary>
    public static string ReminderOffsetsMinutesJson()
        => "[" + string.Join(", ", ReminderOffsetsMinutes()) + "]";

    /// <summary>Default: <c>[24, 1, 0.25]</c>.</summary>
    public static string ReminderOffsetsHoursJson()
        => "[" + string.Join(", ", ReminderOffsetsMinutes().Select(m => (m / 60.0).ToString("0.####", CultureInfo.InvariantCulture))) + "]";

    /// <summary>The candidate-facing refund wording; at 24 hours it is exactly the PDF text.</summary>
    public static string CancellationPolicyText()
    {
        var hours = CancellationWindowHours;
        var unit = hours == 1 ? "hour" : "hours";
        return $"You may cancel your Speaking session with a full refund if the cancellation is made more than {hours} {unit} before the scheduled start time. If you cancel {hours} {unit} or less before the session, a full refund is not available.";
    }
}
