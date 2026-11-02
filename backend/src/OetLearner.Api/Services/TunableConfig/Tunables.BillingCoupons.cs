namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Discount-code campaign tunables (owner handover 2 Nov 2026, Part C). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<int> BillingCouponAbandonedCheckoutMinutes = Int(
        "billing.coupon_abandoned_checkout_minutes", AreaBilling, "Discount code: give back unpaid uses after",
        "A discount-code use reserved for a card or hosted checkout is given back once its price quote has been expired this long with no completed payment, so abandoned checkouts cannot use up a code's limit. A payment that still arrives later is always honoured.",
        120, 1, 10080, "minutes");

    public static readonly Tunable<int> BillingCouponReportMaxRows = Int(
        "billing.coupon_report_max_rows", AreaBilling, "Discount code report: most rows in an export",
        "The most redemption rows one discount-code report export (CSV or Excel) holds. Older rows beyond this are left out and the export says so.",
        20000, 100, 200000, "rows");
}
