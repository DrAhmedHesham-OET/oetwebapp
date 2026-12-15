namespace OetLearner.Api.Services.TunableConfig;

/// <summary>OpenAI funding pool alerts and scan cadence. The live-voice funding switch itself stays at
/// <c>speaking.openai_funding_pool_enabled</c> so existing behaviour has one control, not two.</summary>
public static partial class Tunables
{
    private const string AreaOpenAiPool = "OpenAI funding pool";

    public static readonly Tunable<bool> OpenAiPoolResetAlertEnabled = Bool(
        "openai.pool.reset_alert_enabled", AreaOpenAiPool, "Alert when every Codex seat is exhausted",
        "On: when every active Codex seat is in a real quota cooldown (or drained), send one alert e-mail to the single address below. Manual resets are never consumed automatically. Off: no quota alert e-mail is sent.",
        true);

    public static readonly Tunable<string> OpenAiPoolResetAlertEmail = Text(
        "openai.pool.reset_alert_email", AreaOpenAiPool, "Quota-reset alert recipient",
        "The ONLY recipient of OpenAI pool quota alerts. No CC, BCC, admin broadcast or fallback recipient exists. Change it only with a deliberate Super Admin edit; every change is audited.",
        "mindreader420123@gmail.com");

    public static readonly Tunable<int> OpenAiPoolResetAlertRepeatHours = Int(
        "openai.pool.reset_alert_repeat_hours", AreaOpenAiPool, "Repeat a quota alert after (hours)",
        "While every Codex seat stays exhausted, the alert repeats at most this often. It always fires again after capacity recovers and later runs dry.",
        6, 1, 168, "hours");

    public static readonly Tunable<bool> OpenAiPoolPaidAlertEnabled = Bool(
        "openai.pool.paid_alert_enabled", AreaOpenAiPool, "Alert when paid API serves after free capacity",
        "On: when live voice falls through the free API credit accounts and is served by the configured paid fallback key, send one alert e-mail to the quota-alert recipient. The alert never blocks or limits paid usage.",
        true);

    public static readonly Tunable<int> OpenAiPoolPaidAlertCooldownHours = Int(
        "openai.pool.paid_alert_cooldown_hours", AreaOpenAiPool, "Paid-fallback alert cooldown (hours)",
        "Do not send another paid-fallback alert for the same feature within this many hours. Paid usage is never blocked by this or any dollar ceiling.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> OpenAiPoolAlertScanMinutes = Int(
        "openai.pool.alert_scan_minutes", AreaOpenAiPool, "Quota alert scan interval (minutes)",
        "How often the background check refreshes the Codex account states and looks for the all-seats-exhausted condition.",
        5, 1, 60, "minutes");
}
