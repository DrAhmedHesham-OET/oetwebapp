namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Duplicate-payment protection and payment-email repeats (owner brief "Payment emails and duplicate payment prevention",
/// 1 Dec 2026; docs/MANUAL-PAYMENT-PROOF-2026-11-13.md section "Duplicate payments"). One file per area; see <see cref="Tunables"/>.
/// </summary>
public static partial class Tunables
{
    public static readonly Tunable<bool> BillingDuplicatePaymentGuardEnabled = Bool(
        "billing.duplicate_payment_guard_enabled", AreaBilling, "Duplicate-payment protection",
        "While a receipt for a package is waiting for verification, or the package has just been paid, a second order for the same package by the same candidate cannot be paid again and cannot receive a second receipt: the page says the payment was already received. A genuine new purchase made after the first one was verified is never blocked. Switch off only to troubleshoot.",
        true);

    public static readonly Tunable<bool> BillingQuoteReuseEnabled = Bool(
        "billing.quote_reuse_enabled", AreaBilling, "Reuse the open order on refresh",
        "Opening or refreshing checkout for the same package, add-ons, code and recipient answers with the order that is still open (not expired, not paid) instead of creating another one. A genuine new purchase after payment always gets a new order. Switch off only to troubleshoot.",
        true);

    public static readonly Tunable<int> BillingQuoteReuseMinSeconds = Int(
        "billing.quote_reuse_min_remaining_seconds", AreaBilling, "Open order: minimum time left to reuse",
        "An open order with less time than this left is not reused, so the customer never lands on an order that is about to expire.",
        60, 0, 3600, "seconds");

    public static readonly Tunable<int> BillingDuplicatePaymentLookbackDays = Int(
        "billing.duplicate_payment_lookback_days", AreaBilling, "Duplicate-payment lookback",
        "How far back an earlier receipt or payment for the same package, by the same candidate, still counts when another order for it is opened.",
        30, 1, 365, "days");

    public static readonly Tunable<int> BillingPaymentInstructionsEmailDays = Int(
        "billing.payment_instructions_email_days", AreaBilling, "Payment instructions email: no repeat",
        "After the payment-instructions email has been sent for a package, reopening or refreshing checkout for the same package does not send it again for this many days (the link in the first email keeps working). A later purchase attempt gets a fresh email.",
        7, 1, 60, "days");
}
