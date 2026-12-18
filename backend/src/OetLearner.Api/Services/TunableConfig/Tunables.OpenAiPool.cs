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
        "The ONLY recipient of OpenAI pool quota alerts. No CC, BCC, admin broadcast or fallback recipient exists. Default is the monitored role mailbox (owner decision DEC-013, 18 Dec 2026); the live saved value is changed only after a receipt check, with a deliberate Super Admin edit; every change is audited.",
        "support@oetwithdrhesham.co.uk");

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

    public static readonly Tunable<IReadOnlyList<string>> OpenAiPoolAccountOrder = Csv(
        "openai.pool.account_order", AreaOpenAiPool, "Approved gift account order",
        "Comma-separated account labels or ids (Admin > AI Providers > Accounts, provider openai-funding). The listed accounts are tried first, in this order; every other account follows by the built-in rule (earliest-expiring active grant first, then saved priority). The configured paid key is never a pool account: it always serves last and needs no entry. Blank (default) keeps the built-in rule only. A listed account that has expired grants (see the next setting), is parked or is switched off is not tried, and the OpenAI pool page then shows a mismatch.",
        "");

    public static readonly Tunable<bool> OpenAiPoolSkipExpiredGrantAccounts = Bool(
        "openai.pool.skip_expired_grant_accounts", AreaOpenAiPool, "Skip accounts whose grants have all expired",
        "On (default): an account that has recorded credit grants but none active now (all expired, switched off or not yet started) is not tried, so live voice goes to the next gift account and then to the paid key. An account with no recorded grant at all stays eligible. Off: such an account is tried again by saved priority. The paid key is never skipped by this setting.",
        true);

    public static readonly Tunable<int> OpenAiPoolGrantExpiryAlertDays = Int(
        "openai.pool.grant_expiry_alert_days", AreaOpenAiPool, "Warn before a grant expires (days)",
        "Send one alert e-mail to the quota-alert recipient when an active credit grant expires within this many days. 0 turns this alert off. Default 5; 0-60. Alert only: nothing is blocked or switched.",
        5, 0, 60, "days");

    public static readonly Tunable<bool> OpenAiPoolNoGiftRouteAlertEnabled = Bool(
        "openai.pool.no_gift_route_alert_enabled", AreaOpenAiPool, "Alert when no gift account is left",
        "On (default): when every gift account is expired, parked, switched off or has no usable key, so that only the paid key can serve live voice, send one alert e-mail to the quota-alert recipient. Alert only: the paid key is never blocked.",
        true);

    public static readonly Tunable<int> OpenAiPoolGiftAlertCooldownHours = Int(
        "openai.pool.gift_alert_cooldown_hours", AreaOpenAiPool, "Gift alert cooldown (hours)",
        "Do not repeat the same grant-expiry alert within this many hours. The no-gift-account alert repeats at most once in this time while the condition lasts. Default 24; 1-168.",
        24, 1, 168, "hours");

    private const string AreaAiSpendAlerts = "AI spend alerts";

    public static readonly Tunable<double> AiGeminiMonthlyCapUsd = Decimal(
        "ai.gemini.monthly_cap_usd", AreaAiSpendAlerts, "Gemini monthly cap (owner-entered, US dollars)",
        "A copy of the monthly spend cap set in Google AI Studio, typed here by the owner; the platform cannot read the real cap. It is used only to raise alerts and never blocks, demotes or removes Gemini from any plan. Gemini text and Gemini Live use one key, so they share this one cap. 0 turns the alerts off. Default 25; 0-100000.",
        25, 0, 100000, "USD");

    public static readonly Tunable<IReadOnlyList<string>> AiGeminiAlertPcts = Csv(
        "ai.gemini.alert_pcts", AreaAiSpendAlerts, "Gemini alert thresholds (percent of the cap)",
        "Comma-separated whole percentages of the monthly cap above. One alert e-mail per threshold per month goes to the quota-alert recipient when the month-to-date estimate reaches it. The estimate is the platform's own figure (recorded Gemini text usage plus Gemini Live minutes at the live voice rate); the figure shown in AI Studio always prevails. Default 70,80,95 (owner decision DEC-010, 18 Dec 2026: review at 80%). Only the first ten distinct values are used.",
        "70,80,95");

    public static readonly Tunable<int> AiPoolMaxWindowAlertPct = Int(
        "ai.pool.max_window_alert_pct", AreaAiSpendAlerts, "Claude Max window alert (percent used)",
        "Send one alert e-mail to the quota-alert recipient when the single Claude Max account's usage in its 5-hour or weekly window reaches this percentage (an estimate). 0 turns this alert off. Alert only: Max is never switched off, demoted or removed. Default 90; 0-100.",
        90, 0, 100, "%");

    public static readonly Tunable<int> AiPoolMaxWindowAlertCooldownHours = Int(
        "ai.pool.max_window_alert_cooldown_hours", AreaAiSpendAlerts, "Claude Max window alert cooldown (hours)",
        "Do not repeat the Claude Max window alert within this many hours. Default 12; 1-168.",
        12, 1, 168, "hours");
}
