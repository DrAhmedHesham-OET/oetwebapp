namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// "Streak at risk" reminder (owner mobile plan, 14 Dec 2026, Phase 2). On by default by the owner's choice; every value and
/// the wording are editable on Admin > Settings > All backend tunables.
/// </summary>
public static partial class Tunables
{
    private const string AreaStreakReminder = "Streak reminder";

    public static readonly Tunable<bool> StreakReminderEnabled = Bool(
        "notify.streak_reminder_enabled", AreaStreakReminder, "Streak-at-risk reminder on",
        "Sends one evening reminder to a learner with a running Daily Learning Streak who has not studied yet today. Learners can still turn it off under Settings > Notifications (Motivation).",
        true);

    public static readonly Tunable<int> StreakReminderLocalHour = Int(
        "notify.streak_reminder_hour", AreaStreakReminder, "Streak reminder hour",
        "Learner-local hour (0 to 23) the reminder is sent in, in the learner's saved time zone. Default 19.", 19, 0, 23, "hour");

    public static readonly Tunable<int> StreakReminderMinStreak = Int(
        "notify.streak_reminder_min_streak", AreaStreakReminder, "Minimum streak",
        "Only learners whose current streak is at least this many days get the reminder. Default 2.", 2, 1, 365, "days");

    public static readonly Tunable<int> StreakReminderActiveWithinDays = Int(
        "notify.streak_reminder_active_within_days", AreaStreakReminder, "Recently active window",
        "Only learners active in the app within this many days are checked (keeps the check light). Default 3.", 3, 1, 30, "days");

    public static readonly Tunable<int> StreakReminderMaxPerTick = Int(
        "notify.streak_reminder_max_per_tick", AreaStreakReminder, "Learners checked per pass",
        "How many recently active learners one pass checks. Default 2000.", 2000, 50, 50000, "learners");

    public static readonly Tunable<string> StreakReminderTitle = Text(
        "notify.streak_reminder_title", AreaStreakReminder, "Reminder title",
        "Title of the reminder. {streak} is replaced by the learner's current streak in days.",
        "Keep your {streak}-day streak going");

    public static readonly Tunable<string> StreakReminderMessage = Text(
        "notify.streak_reminder_message", AreaStreakReminder, "Reminder text",
        "Text of the reminder. {streak} is replaced by the learner's current streak in days.",
        "You have not studied yet today. One short practice keeps your {streak}-day streak alive.");
}
