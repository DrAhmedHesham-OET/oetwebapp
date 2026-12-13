namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Desktop app (Windows/macOS) reminders (owner plan 14 Dec 2026). Ships OFF; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaDesktop = "Desktop app";

    public static readonly Tunable<bool> DesktopNudgesEnabled = Bool(
        "desktop.nudges_enabled", AreaDesktop, "Desktop reminders: on",
        "When on, the Windows and macOS apps show native notifications for new unread notifications and a streak reminder. "
        + "A learner who turned push notifications off in Settings, or is inside their quiet hours, gets none. Default off.",
        false);

    public static readonly Tunable<int> DesktopNudgePollMinutes = Int(
        "desktop.nudge_poll_minutes", AreaDesktop, "Desktop reminders: check every",
        "How often a running desktop app asks the server for new reminders. Default 15.",
        15, 5, 120, "minutes");

    public static readonly Tunable<int> DesktopStreakReminderHour = Int(
        "desktop.streak_reminder_hour", AreaDesktop, "Desktop reminders: streak reminder from",
        "Local hour (learner's own time zone, 0-23) from which a learner with a streak who has not studied today gets one reminder. Default 19.",
        19, 0, 23, "hour");

    public static readonly Tunable<string> DesktopStreakReminderTitle = Text(
        "desktop.streak_reminder_title", AreaDesktop, "Desktop reminders: streak title",
        "Title of the streak reminder. {days} is replaced by the learner's current streak.",
        "Keep your {days}-day streak going");

    public static readonly Tunable<string> DesktopStreakReminderBody = Text(
        "desktop.streak_reminder_body", AreaDesktop, "Desktop reminders: streak text",
        "Text of the streak reminder. {days} is replaced by the learner's current streak.",
        "A short practice today keeps your streak alive.");
}
