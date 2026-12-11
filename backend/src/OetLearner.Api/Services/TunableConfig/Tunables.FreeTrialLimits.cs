namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Optional switches, limits and spend caps of the one-time Free Practice Trial (owner directive of 9 Dec 2026, "Final implementation and
/// immediate launch": Super Admin control centre, sections 03 and 06). Every value is edited on Admin > Marketing > Free practice campaign >
/// One-time trial (Trial settings), is audited and applies within about 20 seconds in every process. Launch defaults: every skill ON, no extra
/// attempt cap, no usage limit, no spend cap, no expiry. A limit or cap only ever DEFERS a free start (the learner's credits are untouched);
/// it never denies an eligible learner for good, never deducts credits and never touches paid access.
/// </summary>
public static partial class Tunables
{
    // ── Switches ─────────────────────────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<bool> FreeTrialGrantsEnabled = Bool(
        "free_trial.grants_enabled", AreaFreeTrial, "New grants (claims) switch",
        "On (default): an eligible learner's own claim creates their one wallet. Off: no NEW wallet is created by a learner's own claim (a pause for new grants); wallets that exist keep working, and an administrator can still grant one explicitly. Independent of the redemption switch below.",
        true);

    public static readonly Tunable<bool> FreeTrialRedemptionEnabled = Bool(
        "free_trial.redemption_enabled", AreaFreeTrial, "Redemption (new free attempts) switch",
        "On (default): a learner with a wallet can start free activities. Off: no NEW free attempt starts anywhere; balances are kept and attempts already started finish on the credits they hold. Independent of the grants switch above.",
        true);

    public static readonly Tunable<bool> FreeTrialSkillListeningEnabled = Bool(
        "free_trial.skill_enabled_listening", AreaFreeTrial, "Free Listening switch",
        "On (default): a full Listening test can be started with free credits. Off: it cannot (the learner sees that this activity is paused; their balance is untouched).", true);

    public static readonly Tunable<bool> FreeTrialSkillReadingEnabled = Bool(
        "free_trial.skill_enabled_reading", AreaFreeTrial, "Free Reading switch",
        "On (default): a full Reading test can be started with free credits. Off: it cannot.", true);

    public static readonly Tunable<bool> FreeTrialSkillWritingEnabled = Bool(
        "free_trial.skill_enabled_writing", AreaFreeTrial, "Free Writing switch",
        "On (default): a Writing letter (computer or paper) can be started with free credits. Off: it cannot.", true);

    public static readonly Tunable<bool> FreeTrialSkillSpeakingEnabled = Bool(
        "free_trial.skill_enabled_speaking", AreaFreeTrial, "Free Speaking switch",
        "On (default): a Live Virtual Patient card can be started with free credits. Off: it cannot.", true);

    // ── Attempt maxima (0 = no extra limit beyond the wallet balance) ────────────────────────────────────────

    public static readonly Tunable<int> FreeTrialMaxAttemptsPerUser = Int(
        "free_trial.max_attempts_per_user", AreaFreeTrial, "Most free attempts per learner (all skills)",
        "Optional cap on the free attempts one learner can start in total (a refunded attempt does not count). 0 (default) = no limit beyond the wallet balance.",
        0, 0, 1000, "attempts");

    public static readonly Tunable<int> FreeTrialMaxAttemptsListening = Int(
        "free_trial.max_attempts_listening", AreaFreeTrial, "Most free Listening attempts per learner",
        "Optional cap per learner on free Listening tests. 0 (default) = no limit beyond the wallet balance.", 0, 0, 100, "attempts");

    public static readonly Tunable<int> FreeTrialMaxAttemptsReading = Int(
        "free_trial.max_attempts_reading", AreaFreeTrial, "Most free Reading attempts per learner",
        "Optional cap per learner on free Reading tests. 0 (default) = no limit beyond the wallet balance.", 0, 0, 100, "attempts");

    public static readonly Tunable<int> FreeTrialMaxAttemptsWriting = Int(
        "free_trial.max_attempts_writing", AreaFreeTrial, "Most free Writing attempts per learner",
        "Optional cap per learner on free Writing letters. 0 (default) = no limit beyond the wallet balance (three letters fit a 600-credit wallet).", 0, 0, 100, "attempts");

    public static readonly Tunable<int> FreeTrialMaxAttemptsSpeaking = Int(
        "free_trial.max_attempts_speaking", AreaFreeTrial, "Most free Speaking attempts per learner",
        "Optional cap per learner on free Live Virtual Patient cards. 0 (default) = no limit beyond the wallet balance (three cards fit a 600-credit wallet).", 0, 0, 100, "attempts");

    // ── Validity ─────────────────────────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> FreeTrialValidityDays = Int(
        "free_trial.validity_days", AreaFreeTrial, "Wallet validity (days)",
        "How long a NEW wallet stays usable after it is granted. 0 (default) = no expiry. A change applies to wallets granted after it: an existing wallet is never shortened by it (an administrator can set or clear one wallet's expiry from its account page). The learner sees the date on the Free Practice Centre.",
        0, 0, 3650, "days");

    // ── Usage limits (default OFF): a limit defers new claims or starts until the period resets ──────────────

    public static readonly Tunable<bool> FreeTrialUsageDailyEnabled = Bool(
        "free_trial.usage_limits_daily_enabled", AreaFreeTrial, "Daily usage limits ON/OFF",
        "Off (default): the daily limits below are not enforced. On: a limit whose value is above 0 defers further claims or free starts until the next reset (the reset is midnight in the spend-cap time zone). Credits are never deducted by a limit.",
        false);

    public static readonly Tunable<bool> FreeTrialUsageMonthlyEnabled = Bool(
        "free_trial.usage_limits_monthly_enabled", AreaFreeTrial, "Monthly usage limits ON/OFF",
        "Off (default): the monthly limits below are not enforced. On: a limit whose value is above 0 defers further claims or free starts until the first of next month (spend-cap time zone).",
        false);

    public static readonly Tunable<int> FreeTrialLimitClaimsDaily = Int(
        "free_trial.limit_claims_daily", AreaFreeTrial, "Most new wallets per day",
        "Used only while the daily usage limits are ON. The most wallets learners' own claims may create in one day; further claims wait for the reset (nobody is refused for good). 0 = no limit.",
        0, 0, 1000000, "wallets");

    public static readonly Tunable<int> FreeTrialLimitClaimsMonthly = Int(
        "free_trial.limit_claims_monthly", AreaFreeTrial, "Most new wallets per month",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "wallets");

    public static readonly Tunable<int> FreeTrialLimitStartsDaily = Int(
        "free_trial.limit_starts_daily", AreaFreeTrial, "Most free starts per day (all skills)",
        "Used only while the daily usage limits are ON. The most free attempts that may start in one day across every learner (a refunded start does not count). 0 = no limit.",
        0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitStartsMonthly = Int(
        "free_trial.limit_starts_monthly", AreaFreeTrial, "Most free starts per month (all skills)",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitListeningDaily = Int(
        "free_trial.limit_listening_daily", AreaFreeTrial, "Most free Listening starts per day",
        "Used only while the daily usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitReadingDaily = Int(
        "free_trial.limit_reading_daily", AreaFreeTrial, "Most free Reading starts per day",
        "Used only while the daily usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitWritingDaily = Int(
        "free_trial.limit_writing_daily", AreaFreeTrial, "Most free Writing starts per day",
        "Used only while the daily usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitSpeakingDaily = Int(
        "free_trial.limit_speaking_daily", AreaFreeTrial, "Most free Speaking starts per day",
        "Used only while the daily usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitListeningMonthly = Int(
        "free_trial.limit_listening_monthly", AreaFreeTrial, "Most free Listening starts per month",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitReadingMonthly = Int(
        "free_trial.limit_reading_monthly", AreaFreeTrial, "Most free Reading starts per month",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitWritingMonthly = Int(
        "free_trial.limit_writing_monthly", AreaFreeTrial, "Most free Writing starts per month",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    public static readonly Tunable<int> FreeTrialLimitSpeakingMonthly = Int(
        "free_trial.limit_speaking_monthly", AreaFreeTrial, "Most free Speaking starts per month",
        "Used only while the monthly usage limits are ON. 0 = no limit.", 0, 0, 1000000, "attempts");

    // ── Spend caps (default OFF): a cap defers new free starts; it never touches a paid user or an ordinary paid operation ──

    public static readonly Tunable<bool> FreeTrialCapDailyEnabled = Bool(
        "free_trial.cap_daily_enabled", AreaFreeTrial, "Daily spend cap ON/OFF",
        "Off (default): free practice has no daily budget. On: free starts are deferred when the day's counted trial spend plus the new attempt's estimated cost would pass the daily amount below. The cap limits free-trial spending only; paid users and ordinary paid operations are never affected, and a deferral never deducts or removes credits.",
        false);

    public static readonly Tunable<double> FreeTrialCapDailyUsd = Decimal(
        "free_trial.cap_daily_usd", AreaFreeTrial, "Daily spend cap (USD)",
        "The most counted free-trial spend (estimated until reconciled, then the larger of estimate and actual) one day may reach. Used only while the daily cap is ON; 0 = not set (nothing is enforced). The day runs in the spend-cap time zone.",
        0, 0, 1000000, "USD");

    public static readonly Tunable<bool> FreeTrialCapMonthlyEnabled = Bool(
        "free_trial.cap_monthly_enabled", AreaFreeTrial, "Monthly spend cap ON/OFF",
        "Off (default): free practice has no monthly budget. On: free starts are deferred when the month's counted trial spend plus the new attempt's estimated cost would pass the monthly amount below. Independent of the daily cap.",
        false);

    public static readonly Tunable<double> FreeTrialCapMonthlyUsd = Decimal(
        "free_trial.cap_monthly_usd", AreaFreeTrial, "Monthly spend cap (USD)",
        "The most counted free-trial spend one calendar month may reach. Used only while the monthly cap is ON; 0 = not set (nothing is enforced).",
        0, 0, 10000000, "USD");

    public static readonly Tunable<double> FreeTrialCapListeningDailyUsd = Decimal(
        "free_trial.cap_listening_daily_usd", AreaFreeTrial, "Daily spend cap: Listening (USD, optional)",
        "Optional extra daily cap for free Listening only. Used only while the daily cap is ON; 0 = none.", 0, 0, 1000000, "USD");

    public static readonly Tunable<double> FreeTrialCapReadingDailyUsd = Decimal(
        "free_trial.cap_reading_daily_usd", AreaFreeTrial, "Daily spend cap: Reading (USD, optional)",
        "Optional extra daily cap for free Reading only. Used only while the daily cap is ON; 0 = none.", 0, 0, 1000000, "USD");

    public static readonly Tunable<double> FreeTrialCapWritingDailyUsd = Decimal(
        "free_trial.cap_writing_daily_usd", AreaFreeTrial, "Daily spend cap: Writing (USD, optional)",
        "Optional extra daily cap for free Writing only. Used only while the daily cap is ON; 0 = none.", 0, 0, 1000000, "USD");

    public static readonly Tunable<double> FreeTrialCapSpeakingDailyUsd = Decimal(
        "free_trial.cap_speaking_daily_usd", AreaFreeTrial, "Daily spend cap: Speaking (USD, optional)",
        "Optional extra daily cap for free Speaking only. Used only while the daily cap is ON; 0 = none.", 0, 0, 1000000, "USD");

    public static readonly Tunable<double> FreeTrialCapListeningMonthlyUsd = Decimal(
        "free_trial.cap_listening_monthly_usd", AreaFreeTrial, "Monthly spend cap: Listening (USD, optional)",
        "Optional extra monthly cap for free Listening only. Used only while the monthly cap is ON; 0 = none.", 0, 0, 10000000, "USD");

    public static readonly Tunable<double> FreeTrialCapReadingMonthlyUsd = Decimal(
        "free_trial.cap_reading_monthly_usd", AreaFreeTrial, "Monthly spend cap: Reading (USD, optional)",
        "Optional extra monthly cap for free Reading only. Used only while the monthly cap is ON; 0 = none.", 0, 0, 10000000, "USD");

    public static readonly Tunable<double> FreeTrialCapWritingMonthlyUsd = Decimal(
        "free_trial.cap_writing_monthly_usd", AreaFreeTrial, "Monthly spend cap: Writing (USD, optional)",
        "Optional extra monthly cap for free Writing only. Used only while the monthly cap is ON; 0 = none.", 0, 0, 10000000, "USD");

    public static readonly Tunable<double> FreeTrialCapSpeakingMonthlyUsd = Decimal(
        "free_trial.cap_speaking_monthly_usd", AreaFreeTrial, "Monthly spend cap: Speaking (USD, optional)",
        "Optional extra monthly cap for free Speaking only. Used only while the monthly cap is ON; 0 = none.", 0, 0, 10000000, "USD");

    // ── Unusual-activity alerts (closeout 11 Dec 2026): alert-only, they never stop a claim or touch a balance ──

    public static readonly Tunable<int> FreeTrialAlertGrantsPerHour = Int(
        "free_trial.alert_grants_per_hour", AreaFreeTrial, "Alert: free-trial grants in one hour",
        "Records an alert on the Cost and spend panel when this many new learner claims are granted within one hour (abnormal grant velocity, for example a script or a leaked link). The alert never stops a claim. 0 = no alert. Default 60.",
        60, 0, 100000, "grants");

    public static readonly Tunable<int> FreeTrialAlertDenialsPerHour = Int(
        "free_trial.alert_denials_per_hour", AreaFreeTrial, "Alert: refused free-trial claims in one hour",
        "Records an alert when this many claims are refused within one hour (same mailbox, same device, linked accounts, VPN: repeated duplicate attempts). The alert never changes a decision. 0 = no alert. Default 15.",
        15, 0, 100000, "claims");

    public static readonly Tunable<string> FreeTrialCapTimeZone = Text(
        "free_trial.cap_timezone", AreaFreeTrial, "Spend cap and usage limit time zone",
        "IANA time zone whose midnight starts a new day (and whose first of the month starts a new month) for the daily and monthly limits and caps (default Africa/Cairo). An unknown value falls back to UTC.",
        "Africa/Cairo");

    public static readonly Tunable<IReadOnlyList<string>> FreeTrialCapAlertPercents = Csv(
        "free_trial.cap_alert_percents", AreaFreeTrial, "Cap alert levels (percent)",
        "Comma-separated percentages of a cap at which an alert is recorded on the Cost and spend caps panel (once per level per period), for example 50,75,90,100. Alerts never impose a cap by themselves.",
        "50,75,90,100");

    // ── Estimated cost of one free attempt (planning figures; replaced by reconciled provider usage) ─────────

    public static readonly Tunable<double> FreeTrialEstListeningUsd = Decimal(
        "free_trial.est_cost_listening_usd", AreaFreeTrial, "Estimated cost: one Listening test (USD)",
        "Planning estimate of the provider cost of one free Listening test (default 0.01 from the 9 Dec 2026 audit). Used for the cost dashboard and, while a spend cap is ON, to reserve budget when an attempt starts; after the attempt it is reconciled with the real provider usage.",
        0.01, 0, 100, "USD");

    public static readonly Tunable<double> FreeTrialEstReadingUsd = Decimal(
        "free_trial.est_cost_reading_usd", AreaFreeTrial, "Estimated cost: one Reading test (USD)",
        "Planning estimate of the provider cost of one free Reading test (default 0.01).", 0.01, 0, 100, "USD");

    public static readonly Tunable<double> FreeTrialEstWritingUsd = Decimal(
        "free_trial.est_cost_writing_usd", AreaFreeTrial, "Estimated cost: one Writing assessment (USD)",
        "Planning estimate of the provider cost of one free Writing letter with its full assessment, including OCR for paper letters, review and retries (default 0.69 from the 9 Dec 2026 audit).",
        0.69, 0, 100, "USD");

    public static readonly Tunable<double> FreeTrialEstSpeakingUsd = Decimal(
        "free_trial.est_cost_speaking_usd", AreaFreeTrial, "Estimated cost: one Live Virtual Patient card (USD)",
        "Planning estimate of the provider cost of one free Live Virtual Patient card with its full assessment, including live audio (default 0.42 from the 9 Dec 2026 audit).",
        0.42, 0, 100, "USD");

    public static readonly Tunable<int> FreeTrialCostReconcileMinutes = Int(
        "free_trial.cost_reconcile_minutes", AreaFreeTrial, "Reconcile an attempt's real cost after",
        "How long after a Writing or Speaking attempt finished its real provider usage is added up and compared with the estimate (default 30), so late retries and review calls are included.",
        30, 5, 1440, "minutes");
}
