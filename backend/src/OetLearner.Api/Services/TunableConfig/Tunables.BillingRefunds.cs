namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Provider refund recording tunables (owner brief 2026-11-01). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<bool> BillingRefundSweepEnabled = Bool(
        "billing.refund_sweep_enabled", AreaBilling, "Record Whop dashboard refunds",
        "Asks Whop how much of each recent payment has been refunded and records the difference as a refund, so net revenue is right when a refund is made in the Whop dashboard. It only records a refund row; it never removes access or changes the payment. Turning it off stops the check.",
        true);

    public static readonly Tunable<int> BillingRefundSweepHours = Int(
        "billing.refund_sweep_hours", AreaBilling, "Whop refund check interval",
        "How often recent Whop payments are checked for refunds.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> BillingRefundSweepLookbackDays = Int(
        "billing.refund_sweep_lookback_days", AreaBilling, "Whop refund check lookback",
        "Payments older than this are no longer checked for refunds.",
        60, 1, 365, "days");
}
