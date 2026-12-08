namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Discount-code campaign tunables (owner handover 2 Nov 2026, Part C). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<int> BillingCouponAbandonedCheckoutMinutes = Int(
        "billing.coupon_abandoned_checkout_minutes", AreaBilling, "Discount code: give back unpaid uses after",
        "A discount-code use reserved for a card or hosted checkout is given back once its price quote has been expired this long with no completed payment, so abandoned checkouts cannot use up a code's limit. A payment that still arrives later is always honoured.",
        120, 1, 10080, "minutes");

    public static readonly Tunable<bool> BillingTutorBookAddonOnBundles = Bool(
        "billing.tutor_book_addon_on_bundles", AreaBilling, "Tutor Book add-on for courses that already include it",
        "On: a learner whose course already includes the Tutor Book (Ultimate, the Full Course with Tutor Book, Crash Complete) can still buy the subscriber Tutor Book add-on, as the 2 Nov 2026 add-on matrix lists. Off: that purchase is refused as 'already owned'. Buying the add-on twice, or on top of a separately bought Tutor Book, is always refused.",
        true);

    public static readonly Tunable<int> BillingCouponReportMaxRows = Int(
        "billing.coupon_report_max_rows", AreaBilling, "Discount code report: most rows in an export",
        "The most redemption rows one discount-code report export (CSV or Excel) holds. Older rows beyond this are left out and the export says so.",
        20000, 100, 200000, "rows");

    public static readonly Tunable<bool> BillingCouponFailedAttemptLogging = Bool(
        "billing.coupon_failed_attempt_logging", AreaBilling, "Discount code: record refused attempts",
        "On: when a learner enters a discount code that is refused (unknown, paused, not started, expired, usage limit reached, per-candidate limit reached, product not eligible, minimum order not met) a record is kept so the campaign report can count refused attempts by reason. Off: nothing is recorded and the report shows no new refused attempts. Recording never slows or blocks a quote and never changes whether a code is accepted.",
        true);

    public static readonly Tunable<int> BillingCouponFailedAttemptWindowMinutes = Int(
        "billing.coupon_failed_attempt_window_minutes", AreaBilling, "Discount code: one refused-attempt record per learner, code and reason every",
        "At most one refused-attempt record is kept for the same learner, the same code and the same reason inside this window, so a loop or repeated taps cannot flood the log. The default is 10 minutes.",
        10, 1, 1440, "minutes");
}
