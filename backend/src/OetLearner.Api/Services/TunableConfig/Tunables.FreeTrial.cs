namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// One-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026, docs/FREE-TRIAL-600-CREDITS-2026-12-08.md).
/// Every knob of the trial is here and is edited on Admin > Marketing > Free practice campaign > One-time trial
/// (or Admin > Settings > All backend tunables), audited, within about 20 seconds in every process.
/// </summary>
public static partial class Tunables
{
    private const string AreaFreeTrial = "Free practice trial (one-time 600 credits)";

    public static readonly Tunable<bool> FreeTrialMaster = Bool(
        "free_trial.master_enabled", AreaFreeTrial, "Free practice master switch",
        "OFF (default): no free practice of any kind is granted or started anywhere (web, apps, API): no trial grants, no new free attempts and no weekly renewal. Balances, history and paid access are untouched, and attempts already started finish on the credits they hold. ON: only the selected mode below runs, for the eligible audience. Change it with the switch on the One-time trial tab, which checks launch readiness first and records an audit entry.",
        false);

    public static readonly Tunable<string> FreeTrialMode = Choice(
        "free_trial.mode", AreaFreeTrial, "Free practice mode",
        "'one_time' (default): every eligible learner gets ONE free trial wallet (default 600 credits) that never refills. 'weekly': the legacy recurring Free Practice Campaign (allowance per day, week or month); its configuration and history are kept and it runs only when you select it here and the master switch is ON. The two modes are mutually exclusive: while one runs, the other grants nothing (attempts it already paid for still resume). Change it with the mode switch on the One-time trial tab, which records an audit entry.",
        "one_time", ["off", "weekly", "one_time"]);

    public static readonly Tunable<string> FreeTrialStartsAt = Text(
        "free_trial.one_time_starts_at", AreaFreeTrial, "One-time trial start (UTC, optional)",
        "Optional ISO date-time in UTC (for example 2027-01-01T00:00:00Z). While the mode is 'one_time' and this time is still in the future, nothing is offered. Blank: the trial starts as soon as the master switch is ON.",
        "");

    public static readonly Tunable<string> FreeTrialEndsAt = Text(
        "free_trial.one_time_ends_at", AreaFreeTrial, "One-time trial stop (UTC, optional)",
        "Optional ISO date-time in UTC. From this time no new trial is granted and no new free attempt starts (wallets, balances and attempts already started are kept). Blank: no stop date.",
        "");

    public static readonly Tunable<string> FreeTrialActivatedAt = Text(
        "free_trial.one_time_activated_at", AreaFreeTrial, "One-time trial activated at (set automatically)",
        "The moment the one-time trial was FIRST switched on. Set once by the master switch (later switches never move it); it is the default boundary between 'existing' and 'new' accounts in the eligibility policy. Leave blank unless you need to correct it.",
        "");

    public static readonly Tunable<int> FreeTrialAllocation = Int(
        "free_trial.allocation", AreaFreeTrial, "Welcome allocation (free trial credits)",
        "Credits granted ONCE to an eligible learner: any positive multiple of 100 (default 600; for example 300, 400, 800, 1000). 0 behaves like the master switch OFF. A change applies to trials granted after it; a wallet already granted is never topped up or reduced by it (use the explicit wallet adjustment for that).",
        600, 0, 10000, "credits", step: 100);

    public static readonly Tunable<int> FreeTrialBulkMax = Int(
        "free_trial.bulk_max_accounts", AreaFreeTrial, "Most accounts one bulk action may change",
        "A bulk grant, deny or wallet adjustment refuses an audience larger than this (narrow the filter or run it in parts). Default 2000.",
        2000, 1, 100000, "accounts");

    public static readonly Tunable<int> FreeTrialReevaluateMinutes = Int(
        "free_trial.reevaluate_minutes", AreaFreeTrial, "Re-check excluded accounts every",
        "An account the policy excluded (for example a learner with a paid package) is judged again at most this often when they next open a free practice start, and always straight after the policy or an override changes, so a package that has ended makes the learner eligible without any manual step. Default 10 minutes.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> FreeTrialDeviceLinkRetentionDays = Int(
        "free_trial.device_link_retention_days", AreaFreeTrial, "Keep device links for",
        "Days a hashed device association (used to deny a second account on the same device) is kept after it was last seen (default 730). The wallet itself is not affected.",
        730, 30, 3650, "days");

    public static readonly Tunable<int> FreeTrialCostListening = Int(
        "free_trial.cost_listening", AreaFreeTrial, "Cost of a full Listening test",
        "Free trial credits one full Listening test costs (default 100).", 100, 1, 5000, "credits");

    public static readonly Tunable<int> FreeTrialCostReading = Int(
        "free_trial.cost_reading", AreaFreeTrial, "Cost of a full Reading test",
        "Free trial credits one full Reading test costs (default 100).", 100, 1, 5000, "credits");

    public static readonly Tunable<int> FreeTrialCostWriting = Int(
        "free_trial.cost_writing", AreaFreeTrial, "Cost of a Writing assessment",
        "Free trial credits one Writing letter (computer or paper) costs (default 200).", 200, 1, 5000, "credits");

    public static readonly Tunable<int> FreeTrialCostSpeaking = Int(
        "free_trial.cost_speaking", AreaFreeTrial, "Cost of a Live Virtual Patient card",
        "Free trial credits one Live Virtual Patient Speaking card costs (default 200).", 200, 1, 5000, "credits");

    public static readonly Tunable<int> FreeTrialLowBalanceThreshold = Int(
        "free_trial.low_balance_threshold", AreaFreeTrial, "Low balance message threshold",
        "When the free credits left are above 0 and at or below this number, the learner sees the low balance message with the Subscriptions & Packages link (default 200).",
        200, 0, 5000, "credits");

    public static readonly Tunable<bool> FreeTrialRequireVerifiedEmail = Bool(
        "free_trial.require_verified_email", AreaFreeTrial, "Require a verified email",
        "On (default): the trial is granted only after the learner has verified their email address; until then they see the 'verify your email' message with a resend button.",
        true);

    public static readonly Tunable<bool> FreeTrialBlockDisposableEmail = Bool(
        "free_trial.block_disposable_email", AreaFreeTrial, "Reject disposable email addresses",
        "On (default): an account whose email is on a temporary/disposable email domain is not granted the trial (it can still sign in and buy).",
        true);

    public static readonly Tunable<IReadOnlyList<string>> FreeTrialDisposableDomainsExtra = Csv(
        "free_trial.disposable_domains_extra", AreaFreeTrial, "Extra disposable email domains",
        "Comma-separated domains to treat as disposable in addition to the built-in list (for example tempmail.example).",
        "");

    public static readonly Tunable<int> FreeTrialIpWindowDays = Int(
        "free_trial.ip_window_days", AreaFreeTrial, "Shared-network evidence window",
        "How far back the evidence panel counts other trials from the same network address (default 30 days). A shared network address is shown as evidence only: it never denies or holds a trial on its own.",
        30, 1, 365, "days");

    public static readonly Tunable<bool> FreeTrialDeviceReview = Bool(
        "free_trial.device_review", AreaFreeTrial, "Automatically deny a second account on the same device",
        "On (default): when a confirmed device (the server-issued device cookie or the app's persistent device ID) was already used to claim a free trial by another account, the second account gets no free trial and no free attempts, with no manual review; the original account keeps its wallet. Off: device matches are recorded as evidence only. A shared network address or a weak browser fingerprint is never treated as a match.",
        true);

    public static readonly Tunable<bool> FreeTrialVpnRestriction = Bool(
        "free_trial.vpn_restriction", AreaFreeTrial, "Restrict trial use over VPN, proxy or Tor",
        "On (default): when the network lookup says with high confidence that the learner is behind a VPN, proxy, relay or Tor, the trial cannot be claimed or spent until they reconnect without it ('VPN or Proxy Detected'). Sign-in, paid access and everything else are unaffected. Needs the IP intelligence key. If the check cannot run (no key, time-out, quota used up, invalid answer) a new claim or start is held back for a short while, never refused for good, and the learner's credits are untouched (see 'Hold the trial when the network check cannot run').",
        true);

    public static readonly Tunable<bool> FreeTrialVpnFailClosed = Bool(
        "free_trial.vpn_fail_closed", AreaFreeTrial, "Hold the trial when the network check cannot run",
        "On (default, owner brief 10 Dec 2026): when the VPN/proxy/Tor check cannot give an answer (no key, time-out, free quota used up, invalid answer) a free claim or start is deferred with a 'try again shortly' message; credits are untouched and paid access is never affected. Off: such a start is allowed (the old fail-open behaviour).",
        true);

    public static readonly Tunable<int> FreeTrialVpnMinConfidence = Int(
        "free_trial.vpn_min_confidence", AreaFreeTrial, "Network check confidence needed to block",
        "ProxyCheck reports how confident it is (0-100) that an address is a VPN, proxy or Tor exit. A detection below this value is only a review signal and does not block the learner (default 50). Hosting or a shared address alone never blocks.",
        50, 0, 100, "percent");

    public static readonly Tunable<int> FreeTrialActiveMinutesListening = Int(
        "free_trial.active_minutes_listening", AreaFreeTrial, "Listening attempt time limit",
        "How long a free Listening test counts as the one active free attempt before another free activity may start (default 60 minutes). Submitting earlier frees it at once.",
        60, 10, 600, "minutes");

    public static readonly Tunable<int> FreeTrialActiveMinutesReading = Int(
        "free_trial.active_minutes_reading", AreaFreeTrial, "Reading attempt time limit",
        "How long a free Reading test counts as the one active free attempt (default 80 minutes). Submitting earlier frees it at once.",
        80, 10, 600, "minutes");

    public static readonly Tunable<int> FreeTrialActiveMinutesWriting = Int(
        "free_trial.active_minutes_writing", AreaFreeTrial, "Writing attempt time limit",
        "How long a free Writing letter counts as the one active free attempt (default 75 minutes). Its result being delivered frees it at once.",
        75, 10, 1440, "minutes");

    public static readonly Tunable<int> FreeTrialActiveMinutesSpeaking = Int(
        "free_trial.active_minutes_speaking", AreaFreeTrial, "Speaking attempt time limit",
        "How long a free Live Virtual Patient card counts as the one active free attempt (default 40 minutes). Its result being delivered frees it at once.",
        40, 10, 1440, "minutes");

    public static readonly Tunable<int> FreeTrialWritingGradingGraceHours = Int(
        "free_trial.writing_grading_grace_hours", AreaFreeTrial, "Wait for a late free Writing assessment",
        "A free letter submitted less than this long ago and still without a result keeps its credits held: it is not refunded as a platform failure yet (default 6).",
        6, 0, 72, "hours");

    public static readonly Tunable<int> FreeTrialSettleAbandonedHours = Int(
        "free_trial.settle_abandoned_hours", AreaFreeTrial, "Settle an unfinished Writing or Speaking attempt after",
        "A Writing or Speaking attempt whose result was never delivered and that was never refunded for a platform or provider failure is settled (the credits stay used: abandonment is not refunded) this many hours after it started (default 48).",
        48, 2, 720, "hours");

    public static readonly Tunable<int> FreeTrialRetryLimit = Int(
        "free_trial.retry_limit", AreaFreeTrial, "Refunds per learner",
        "How many platform or provider failure refunds one learner can receive automatically (default 3). After that a failed attempt is still never charged twice, but further refunds are left to an admin correction.",
        3, 0, 50, "refunds");

    public static readonly Tunable<int> FreeTrialMaxListening = Int(
        "free_trial.catalog_max_listening", AreaFreeTrial, "Listening items per profession",
        "Most Listening tests the Free Practice Centre lists per profession (default 3, owner brief 10 Dec 2026: the first three approved tests).", 3, 1, 30, "items");

    public static readonly Tunable<int> FreeTrialMaxReading = Int(
        "free_trial.catalog_max_reading", AreaFreeTrial, "Reading items per profession",
        "Most Reading tests the Free Practice Centre lists per profession (default 3, owner brief 10 Dec 2026: the first three approved Atlas tests).", 3, 1, 30, "items");

    public static readonly Tunable<int> FreeTrialMaxWriting = Int(
        "free_trial.catalog_max_writing", AreaFreeTrial, "Writing items per profession",
        "Most Writing tasks the Free Practice Centre lists per profession (default 3, owner brief 10 Dec 2026).", 3, 1, 30, "items");

    public static readonly Tunable<int> FreeTrialMaxSpeaking = Int(
        "free_trial.catalog_max_speaking", AreaFreeTrial, "Speaking items per profession",
        "Most Live Virtual Patient cards the Free Practice Centre lists per profession (default 3, owner brief 10 Dec 2026).", 3, 1, 30, "items");

    public static readonly Tunable<string> FreeTrialUpgradeUrl = Text(
        "free_trial.upgrade_url", AreaFreeTrial, "Upgrade destination",
        "Where every 'Subscriptions & Packages' button of the trial goes (default https://app.oetwithdrhesham.co.uk/subscriptions).",
        "https://app.oetwithdrhesham.co.uk/subscriptions");

    public static readonly Tunable<string> FreeTrialSupportUrl = Text(
        "free_trial.support_url", AreaFreeTrial, "Contact Support destination",
        "Where the 'Contact Support' button of the 'Your Free Trial Is Under Review' message goes (default the in-app support page).",
        "/support");

    public static readonly Tunable<string> FreeTrialPromoTitle = Text(
        "free_trial.promo_title", AreaFreeTrial, "Offer title",
        "Title of the time-limited offer shown on the 'Ready to Take Your OET Preparation Further?' message, for example 'New Year offer'. Shown only between the offer start and end below.",
        "New Year offer");

    public static readonly Tunable<string> FreeTrialPromoText = Text(
        "free_trial.promo_text", AreaFreeTrial, "Offer text",
        "One or two sentences describing the offer (blank hides the offer even inside its dates).",
        "");

    public static readonly Tunable<string> FreeTrialPromoStartsAt = Text(
        "free_trial.promo_starts_at", AreaFreeTrial, "Offer start (UTC)",
        "ISO date-time in UTC when the offer starts showing (blank: not shown).", "");

    public static readonly Tunable<string> FreeTrialPromoEndsAt = Text(
        "free_trial.promo_ends_at", AreaFreeTrial, "Offer end (UTC)",
        "ISO date-time in UTC when the offer stops showing (blank: not shown).", "");

    public static readonly Tunable<bool> FreeTrialPublicBanner = Bool(
        "free_trial.public_banner", AreaFreeTrial, "Show the free trial on the website and ads page",
        "On (default): while the one-time trial is live, the public website and the ads landing page show the '600 free practice credits' banner. Off hides it there; the app itself is unchanged.",
        true);

    public static readonly Tunable<int> FreeTrialEventRetentionDays = Int(
        "free_trial.event_retention_days", AreaFreeTrial, "Keep protection events for",
        "Days the trial's protection and analytics events (hashed network and device identifiers, reason codes) are kept before they are deleted automatically (default 365). The wallet and its ledger are kept with the account and erased with it.",
        365, 30, 3650, "days");
}
