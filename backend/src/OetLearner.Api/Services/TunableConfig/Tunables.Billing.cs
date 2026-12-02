namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Billing and entitlement tunables (backlog BL-01..BL-05, BL-07..BL-09). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaBilling = "Billing";

    // ── BL-01 Payment reconciliation sweep ──────────────────────────────────────
    public static readonly Tunable<bool> BillingReconciliationEnabled = Bool(
        "billing.reconciliation_enabled", AreaBilling, "Payment reconciliation sweep",
        "Runs the scheduled check that finds payments settled at the provider but not granted locally (and the reverse), and repairs them. Turning it off stops the sweep; on-demand admin recovery still works.",
        true, configKey: "Billing:Reconciliation:Enabled");

    public static readonly Tunable<int> BillingReconciliationSweepHours = Int(
        "billing.reconciliation_sweep_hours", AreaBilling, "Reconciliation sweep interval",
        "How often the reconciliation sweep runs.",
        24, 1, 168, "hours", configKey: "Billing:Reconciliation:SweepIntervalHours");

    public static readonly Tunable<int> BillingReconciliationPendingAgeMinutes = Int(
        "billing.reconciliation_pending_age_minutes", AreaBilling, "Reconciliation pending age",
        "A payment still pending after this long is checked against the provider.",
        60, 1, 10080, "minutes", configKey: "Billing:Reconciliation:PendingAgeMinutes");

    public static readonly Tunable<int> BillingReconciliationLookbackDays = Int(
        "billing.reconciliation_lookback_days", AreaBilling, "Reconciliation lookback",
        "How far back completed payments are re-checked for provider evidence.",
        30, 1, 365, "days", configKey: "Billing:Reconciliation:LookbackDays");

    public static readonly Tunable<int> BillingReconciliationBatchSize = Int(
        "billing.reconciliation_batch_size", AreaBilling, "Reconciliation batch size",
        "Most rows each reconciliation direction examines in one sweep.",
        200, 1, 5000, "rows", configKey: "Billing:Reconciliation:BatchSize");

    // ── BL-02 Dunning ───────────────────────────────────────────────────────────
    public static readonly Tunable<IReadOnlyList<string>> BillingDunningScheduleDays = Csv(
        "billing.dunning_schedule_days", AreaBilling, "Dunning campaign day schedule",
        "Eight comma-separated day numbers, in order, for the fixed campaign steps: first email, first retry, retry plus email, SMS banner, retry plus WhatsApp, pause, win-back coupon, cancel. Must be eight whole numbers that never go down; anything else falls back to 0,1,3,5,7,10,14,21.",
        "0,1,3,5,7,10,14,21");

    public static readonly Tunable<IReadOnlyList<string>> BillingDunningRetryDelayHours = Csv(
        "billing.dunning_retry_delay_hours", AreaBilling, "Smart-retry delays",
        "Hours after the first failure at which each invoice payment retry runs (one number per attempt, ascending, whole hours). The number of entries is the number of retries; after the last failed one the subscription is cancelled. A malformed value falls back to 24,72,168.",
        "24,72,168");

    public static readonly Tunable<int> BillingDunningGraceDays = Int(
        "billing.dunning_grace_days", AreaBilling, "Dunning grace period",
        "Days of grace access given when the day-5 banner step fires.",
        7, 0, 60, "days");

    public static readonly Tunable<int> BillingDunningPollMinutes = Int(
        "billing.dunning_poll_minutes", AreaBilling, "Dunning worker poll",
        "How often the dunning worker looks for campaigns that are due.",
        15, 1, 1440, "minutes");

    // ── BL-03 Churn model ───────────────────────────────────────────────────────
    public static readonly Tunable<double> BillingChurnWeightInactivity = Decimal(
        "billing.churn_weight_inactivity", AreaBilling, "Churn weight: inactivity",
        "Risk added per day since last login beyond the inactivity grace days (capped by the inactivity cap).",
        0.020, 0, 1);

    public static readonly Tunable<double> BillingChurnCapInactivity = Decimal(
        "billing.churn_cap_inactivity", AreaBilling, "Churn cap: inactivity",
        "Most risk the inactivity factor can add.",
        0.30, 0, 2);

    public static readonly Tunable<int> BillingChurnInactivityGraceDays = Int(
        "billing.churn_inactivity_grace_days", AreaBilling, "Churn inactivity grace",
        "Days since last login before inactivity starts to add risk.",
        7, 0, 365, "days");

    public static readonly Tunable<double> BillingChurnWeightFailedPayment = Decimal(
        "billing.churn_weight_failed_payment", AreaBilling, "Churn weight: failed payment",
        "Risk added per failed payment in the failed-payment window (capped by its cap).",
        0.150, 0, 2);

    public static readonly Tunable<double> BillingChurnCapFailedPayments = Decimal(
        "billing.churn_cap_failed_payments", AreaBilling, "Churn cap: failed payments",
        "Most risk the failed-payment factor can add.",
        0.45, 0, 2);

    public static readonly Tunable<int> BillingChurnFailedPaymentWindowDays = Int(
        "billing.churn_failed_payment_window_days", AreaBilling, "Churn failed-payment window",
        "How far back failed payments are counted.",
        30, 1, 365, "days");

    public static readonly Tunable<double> BillingChurnWeightDunning = Decimal(
        "billing.churn_weight_dunning", AreaBilling, "Churn weight: active dunning",
        "Risk added when the learner has an active dunning campaign.",
        0.350, 0, 2);

    public static readonly Tunable<double> BillingChurnWeightCancelIntent = Decimal(
        "billing.churn_weight_cancel_intent", AreaBilling, "Churn weight: cancellation intent",
        "Risk added per recorded cancellation intent (capped by its cap).",
        0.300, 0, 2);

    public static readonly Tunable<double> BillingChurnCapCancelIntent = Decimal(
        "billing.churn_cap_cancel_intent", AreaBilling, "Churn cap: cancellation intent",
        "Most risk the cancellation-intent factor can add.",
        0.45, 0, 2);

    public static readonly Tunable<double> BillingChurnWeightTrialEnding = Decimal(
        "billing.churn_weight_trial_ending", AreaBilling, "Churn weight: trial ending soon",
        "Risk added when a trial is close to ending.",
        0.250, 0, 2);

    public static readonly Tunable<int> BillingChurnTrialEndingDays = Int(
        "billing.churn_trial_ending_days", AreaBilling, "Churn trial-ending window",
        "A trial counts as ending soon when it ends within this many days.",
        3, 0, 60, "days");

    public static readonly Tunable<double> BillingChurnWeightShortTenure = Decimal(
        "billing.churn_weight_short_tenure", AreaBilling, "Churn weight: short tenure",
        "Risk added for an account younger than the short-tenure days.",
        0.080, 0, 2);

    public static readonly Tunable<int> BillingChurnShortTenureDays = Int(
        "billing.churn_short_tenure_days", AreaBilling, "Churn short-tenure days",
        "An account younger than this counts as short tenure.",
        14, 0, 365, "days");

    public static readonly Tunable<double> BillingChurnWeightAiDecline = Decimal(
        "billing.churn_weight_ai_decline", AreaBilling, "Churn weight: declining AI use",
        "Risk added when last week's AI use fell well below the week before.",
        0.180, 0, 2);

    public static readonly Tunable<int> BillingChurnAiDeclineMinPriorCalls = Int(
        "billing.churn_ai_decline_min_prior_calls", AreaBilling, "Churn AI-decline minimum calls",
        "Declining AI use only counts when the prior week had at least this many calls.",
        5, 0, 1000, "calls");

    public static readonly Tunable<double> BillingChurnAiDeclineRatio = Decimal(
        "billing.churn_ai_decline_ratio", AreaBilling, "Churn AI-decline ratio",
        "Last week's calls below this fraction of the prior week's count as declining.",
        0.5, 0, 1);

    public static readonly Tunable<double> BillingChurnWeightRefund = Decimal(
        "billing.churn_weight_refund", AreaBilling, "Churn weight: recent refund",
        "Risk added when the learner was refunded within the refund window.",
        0.220, 0, 2);

    public static readonly Tunable<int> BillingChurnRefundWindowDays = Int(
        "billing.churn_refund_window_days", AreaBilling, "Churn refund window",
        "How far back refunds are counted.",
        60, 1, 365, "days");

    public static readonly Tunable<double> BillingChurnBandMedium = Decimal(
        "billing.churn_band_medium", AreaBilling, "Churn medium-risk threshold",
        "Normalised risk score (0 to 1) at which a learner becomes medium risk.",
        0.25, 0, 1);

    public static readonly Tunable<double> BillingChurnBandHigh = Decimal(
        "billing.churn_band_high", AreaBilling, "Churn high-risk threshold",
        "Normalised risk score (0 to 1) at which a learner becomes high risk.",
        0.60, 0, 1);

    public static readonly Tunable<int> BillingChurnRollupLookbackDays = Int(
        "billing.churn_rollup_lookback_days", AreaBilling, "Churn rollup lookback",
        "Learners whose subscription expired longer ago than this are no longer scored.",
        90, 1, 730, "days");

    // ── BL-04 Billing worker cadence ────────────────────────────────────────────
    public static readonly Tunable<int> BillingChurnWorkerHours = Int(
        "billing.churn_worker_hours", AreaBilling, "Churn rollup interval",
        "How often the churn-risk rollup runs.",
        12, 1, 168, "hours");

    public static readonly Tunable<int> BillingExpirySweepHours = Int(
        "billing.expiry_sweep_hours", AreaBilling, "Subscription expiry sweep interval",
        "How often subscriptions past their end date are moved to expired.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> BillingFxRefreshHours = Int(
        "billing.fx_refresh_hours", AreaBilling, "FX rate refresh interval",
        "How often live exchange rates are fetched from the provider (Admin > Settings > FX / Currency). Hourly matches the provider's own update rate; a failed fetch is retried after 10 minutes.",
        1, 1, 168, "hours");

    public static readonly Tunable<int> BillingMetricsRollupHours = Int(
        "billing.metrics_rollup_hours", AreaBilling, "Billing metrics rollup interval",
        "How often the daily billing metrics are recomputed.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> BillingUsageForecastHours = Int(
        "billing.usage_forecast_hours", AreaBilling, "Usage forecast interval",
        "How often the per-learner usage forecast is recomputed.",
        12, 1, 168, "hours");

    public static readonly Tunable<int> BillingRetentionDispatchHours = Int(
        "billing.retention_dispatch_hours", AreaBilling, "Retention action dispatch interval",
        "How often win-back and check-in actions for at-risk learners are sent.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> BillingExperimentConversionMinutes = Int(
        "billing.experiment_conversion_minutes", AreaBilling, "Pricing experiment conversion interval",
        "How often completed payments are matched to pricing experiment assignments.",
        10, 1, 1440, "minutes");

    // ── BL-05 Supported currencies ──────────────────────────────────────────────
    public static readonly Tunable<IReadOnlyList<string>> BillingFxSupportedCurrencies = Csv(
        "billing.fx_supported_currencies", AreaBilling, "FX supported currencies",
        "Three-letter currency codes whose exchange rates are kept when rates are refreshed from the upstream provider (upper case).",
        "USD,GBP,EUR,AED,SAR,OMR,QAR,KWD,BHD,EGP,PKR,AUD,INR,CAD,JPY,CHF,SGD");

    // ── BL-07 Billing leftovers ─────────────────────────────────────────────────
    public static readonly Tunable<int> BillingFxRateMaxAgeHours = Int(
        "billing.fx_rate_max_age_hours", AreaBilling, "FX rate freshness",
        "A stored exchange rate older than this is never used for a price or a payment amount: it is refreshed first, and when that fails no converted amount is shown (the checkout says so instead of using an old rate).",
        6, 1, 720, "hours");

    // Owner directive 2 Dec 2026 (P0 currency conversion): a second, keyless provider keeps converted amounts available when the main one is down.
    public static readonly Tunable<bool> BillingFxSecondaryEnabled = Bool(
        "billing.fx_secondary_enabled", AreaBilling, "Backup FX provider",
        "Keeps a second source of live exchange rates (keyless, refreshed in the background). It is used only when the main provider (Admin > Settings > FX / Currency) has no fresh rate, so checkout keeps showing the exact amount for InstaPay, Vodafone Cash and bank transfers.",
        true);

    public static readonly Tunable<string> BillingFxSecondaryUrl = Text(
        "billing.fx_secondary_url", AreaBilling, "Backup FX provider address",
        "Address of the backup provider (must start with https:// and answer in the open.er-api.com format). The base currency is added to the end of the address. Default: https://open.er-api.com/v6/latest",
        "https://open.er-api.com/v6/latest");

    public static readonly Tunable<int> BillingFxSecondaryMaxAgeHours = Int(
        "billing.fx_secondary_max_age_hours", AreaBilling, "Backup FX rate freshness",
        "A backup-provider rate older than this is never used for a price or a payment amount. The backup provider publishes once a day, so keep this above 24.",
        30, 1, 720, "hours");

    public static readonly Tunable<int> BillingFxSecondaryRefreshHours = Int(
        "billing.fx_secondary_refresh_hours", AreaBilling, "Backup FX refresh interval",
        "How often the backup provider is read to keep its rates warm. While it has no fresh rate it is retried every 5 minutes.",
        6, 1, 24, "hours");

    public static readonly Tunable<int> BillingAbandonedCartAgeHours = Int(
        "billing.abandoned_cart_age_hours", AreaBilling, "Abandoned cart age",
        "A cart idle for longer than this, without checkout, gets one recovery email.",
        24, 1, 720, "hours");

    public static readonly Tunable<int> BillingAbandonedCartBatchSize = Int(
        "billing.abandoned_cart_batch_size", AreaBilling, "Abandoned cart batch size",
        "Most carts handled per recovery sweep.",
        200, 1, 5000, "carts");

    public static readonly Tunable<int> BillingRetentionDispatchBatchSize = Int(
        "billing.retention_dispatch_batch_size", AreaBilling, "Retention dispatch batch size",
        "Most at-risk learners actioned per retention dispatch run.",
        500, 1, 10000, "learners");

    public static readonly Tunable<int> BillingExperimentConversionBatchSize = Int(
        "billing.experiment_conversion_batch_size", AreaBilling, "Experiment conversion batch size",
        "Most payments matched to experiments per run.",
        500, 1, 10000, "payments");

    public static readonly Tunable<int> BillingExperimentConversionLookbackHours = Int(
        "billing.experiment_conversion_lookback_hours", AreaBilling, "Experiment conversion lookback",
        "Only payments completed within this window are matched to an experiment.",
        24, 1, 720, "hours");

    public static readonly Tunable<int> BillingPlanContentCacheMinutes = Int(
        "billing.plan_content_cache_minutes", AreaBilling, "Plan content availability cache",
        "How long a plan's content-availability result is cached.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> BillingSubscriptionMaxPauseDays = Int(
        "billing.subscription_max_pause_days", AreaBilling, "Maximum subscription pause",
        "A requested pause longer than this is shortened to this many days.",
        90, 1, 365, "days");

    // ── BL-08 Cart, quote and checkout timing ───────────────────────────────────
    public static readonly Tunable<int> BillingCartTtlDays = Int(
        "billing.cart_ttl_days", AreaBilling, "Cart lifetime",
        "How long a new cart stays valid.",
        7, 1, 90, "days");

    public static readonly Tunable<int> BillingCartMaxItemQuantity = Int(
        "billing.cart_max_item_quantity", AreaBilling, "Cart maximum quantity per item",
        "Largest quantity of one item allowed in a cart.",
        100, 1, 1000, "units");

    public static readonly Tunable<int> BillingQuoteLifetimeMinutes = Int(
        "billing.quote_lifetime_minutes", AreaBilling, "Quote validity",
        "How long a price quote can be used to start a payment.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> BillingCheckoutSessionHours = Int(
        "billing.checkout_session_hours", AreaBilling, "Card checkout session lifetime",
        "How long a card checkout session is kept open.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> BillingPayPalSessionHours = Int(
        "billing.paypal_session_hours", AreaBilling, "PayPal checkout session lifetime",
        "How long a PayPal checkout session is kept open.",
        3, 1, 168, "hours");

    // ── BL-09 Free-tier caps ────────────────────────────────────────────────────
    public static readonly Tunable<int> BillingFreeWritingResults = Int(
        "billing.free_writing_results", AreaBilling, "Free Writing results per learner",
        "Successful free Writing results every learner gets on their designated free item.",
        2, 0, 20, "results");

    public static readonly Tunable<int> BillingFreeSpeakingResults = Int(
        "billing.free_speaking_results", AreaBilling, "Free Speaking results per learner",
        "Successful free Speaking results every learner gets on their designated free item.",
        1, 0, 20, "results");

    public static readonly Tunable<int> BillingFreeGrammarLessonsPerWindow = Int(
        "billing.free_grammar_lessons_per_window", AreaBilling, "Free Grammar lessons per window",
        "Grammar lessons a free-tier learner may complete in each window.",
        3, 0, 100, "lessons");

    public static readonly Tunable<int> BillingFreeGrammarWindowDays = Int(
        "billing.free_grammar_window_days", AreaBilling, "Free Grammar window",
        "Rolling window the free Grammar lesson limit applies over.",
        7, 1, 90, "days");

    // ── Nursing course version (owner brief "New Nursing Course - G9") ──────────
    public static readonly Tunable<string> NursingDefaultCourseVersion = Choice(
        "billing.nursing_default_course_version", AreaBilling, "Nursing course version for new purchases",
        "Which Writing and Speaking video course a NEW Nursing purchase or grant receives (Premium Nursing Bundle, Classic Nursing and any package that opens the Nursing videos). 'g8' is the current course (default). Switch to 'g9' only when the owner approves G9: it applies to packages bought from then on, existing candidates keep their version, and G8 content is not deleted. The 'New Nursing Course - G9' package is always G9.",
        "g8", ["g8", "g9"]);
}
