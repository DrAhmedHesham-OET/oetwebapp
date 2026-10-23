namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Billing tunables, wave 2 (retention coupon codes and billing leftovers). One file per area; see <see cref="Tunables"/>.
/// The AI credit prices are NOT here: the admin AI credit-cost table (Admin &gt; AI &gt; Credit costs) is their single source (BL-06).</summary>
public static partial class Tunables
{
    private const string AreaBillingLeft = "Billing";

    // ── Retention coupon codes (the code the retention email offers for each recommended action) ──
    public static readonly Tunable<string> BillingLeftRetentionCouponWinback = Text(
        "billing.retention_coupon_winback", AreaBillingLeft, "Win-back coupon code",
        "Coupon code offered by the retention email 'send win-back coupon' (high churn risk). It must exist as a live coupon in Billing, or the learner cannot redeem it.",
        "WINBACK25");

    public static readonly Tunable<string> BillingLeftRetentionCouponTrialExtension = Text(
        "billing.retention_coupon_trial_extension", AreaBillingLeft, "Trial-extension coupon code",
        "Coupon code offered by the retention email 'trial extension offer' (trial ending, low engagement). It must exist as a live coupon in Billing.",
        "TRIALPLUS7");

    public static readonly Tunable<string> BillingLeftRetentionCouponDunningWinback = Text(
        "billing.retention_coupon_dunning_winback", AreaBillingLeft, "Failed-payment win-back coupon code",
        "Coupon code offered by the retention email for a high-risk learner whose payment is failing. It must exist as a live coupon in Billing.",
        "COMEBACK25");

    // ── Manual payments and reconciliation ──────────────────────────────────────
    public static readonly Tunable<int> BillingLeftManualProofMaxMb = Int(
        "billing.manual_proof_max_mb", AreaBillingLeft, "Manual-payment proof size",
        "Largest proof-of-payment file (image or PDF) a learner may upload for a manual payment.",
        10, 1, 50, "MB");

    public static readonly Tunable<int> BillingLeftInvoiceEvidenceBatch = Int(
        "billing.invoice_evidence_batch", AreaBillingLeft, "Invoice evidence batch",
        "Most un-reconciled invoices checked against payment evidence in one reconciliation run.",
        500, 10, 5000, "invoices");

    // ── Churn and usage forecasts ───────────────────────────────────────────────
    public static readonly Tunable<int> BillingLeftChurnAiDeclineRecentDays = Int(
        "billing.churn_ai_decline_recent_days", AreaBillingLeft, "Churn: AI-use trend window",
        "Length of the 'recent' period for the churn signal that compares a learner's recent AI practice calls with the period just before it (the earlier period is the same length).",
        7, 1, 60, "days");

    public static readonly Tunable<double> BillingLeftUsageForecastEmaAlpha = Decimal(
        "billing.usage_forecast_ema_alpha", AreaBillingLeft, "Usage forecast smoothing",
        "Weight given to the most recent day in the learner usage forecast (0.05 to 0.95). Higher reacts faster to a change in practice habits; lower gives a steadier forecast.",
        0.30, 0.05, 0.95);

    public static readonly Tunable<int> BillingLeftUsageForecastLookbackDays = Int(
        "billing.usage_forecast_lookback_days", AreaBillingLeft, "Usage forecast history",
        "How many days of a learner's past AI practice calls the usage forecast learns from.",
        30, 7, 180, "days");
}
