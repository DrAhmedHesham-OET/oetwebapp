namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Fawaterk API v2 to v3 migration switches (owner hand-off 11 Dec 2026, section 07). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<string> BillingFawaterakApiVersion = Choice(
        "billing.fawaterak_api_version", "Billing", "Fawaterk API version for new payments",
        "v2 (default): new Fawaterk payments are created with the old invoice API, which Fawaterk retires on 31 Dec 2026. v3: new payments use the OAuth transaction API; needs the v3 client id and secret saved on Billing > Payment gateways and a sandbox payment proof first. Payments already started on either version keep completing and reconciling whichever value this has. To stop Fawaterk after v2 ends, switch the Fawaterak route off in the gateway priority; never switch back to v2 after that date.",
        "v2", new[] { "v2", "v3" });

    public static readonly Tunable<IReadOnlyList<string>> BillingFawaterakV3PilotUserIds = Csv(
        "billing.fawaterak_v3_pilot_user_ids", "Billing", "Fawaterk v3 test accounts",
        "Learner account ids, comma separated, whose NEW Fawaterk payments use v3 while everyone else follows the version setting above. For a controlled live test; clear it afterwards. Empty (default) = nobody. To roll back to v2 for everyone, set the version to v2 AND clear this list.",
        "");

    public static readonly Tunable<bool> BillingFawaterakV2LookupEnabled = Bool(
        "billing.fawaterak_v2_lookup_enabled", "Billing", "Look up old Fawaterk v2 invoices",
        "On (default): payments that were started on the v2 invoice API are still confirmed and reconciled with Fawaterk. Turn this off only after Fawaterk has retired v2 and every v2 payment has been reconciled; those lookups then stop instead of failing every sweep.",
        true);

    // Provider-confirmed reconciliation (T10). The sweep only asks Fawaterak about a payment still pending and applies it
    // through the same checks as a webhook; an order that needs an admin to approve it still waits for that approval.
    public static readonly Tunable<bool> BillingFawaterakPendingSweepEnabled = Bool(
        "billing.fawaterak_pending_sweep_enabled", "Billing", "Fawaterak pending payment sweep",
        "On (default): a background sweep asks Fawaterak about payments that are still pending after a few minutes and completes the ones Fawaterak itself reports as paid, so a payment whose webhook never arrived and whose customer closed the page is not left unrecorded. It uses the same amount, currency and reference checks as a webhook and never releases an order that still needs admin approval. Turn it off to stop these lookups.",
        true);

    public static readonly Tunable<int> BillingFawaterakPendingSweepIntervalSeconds = Int(
        "billing.fawaterak_pending_sweep_interval_seconds", "Billing", "Fawaterak pending sweep interval",
        "How often the Fawaterak pending payment sweep runs. Default 60 seconds; 15-3600.",
        60, 15, 3600, "seconds");

    public static readonly Tunable<int> BillingFawaterakPendingSweepMinAgeSeconds = Int(
        "billing.fawaterak_pending_sweep_min_age_seconds", "Billing", "Fawaterak pending sweep minimum age",
        "A pending Fawaterak payment is only checked once it is at least this old, so a customer who is still paying is not disturbed. Default 90 seconds; 0-86400.",
        90, 0, 86400, "seconds");

    public static readonly Tunable<int> BillingFawaterakPendingSweepMaxAgeHours = Int(
        "billing.fawaterak_pending_sweep_max_age_hours", "Billing", "Fawaterak pending sweep maximum age",
        "A pending Fawaterak payment older than this is left to the daily reconciliation. Owner decision DEC-029 (18 Dec 2026): Fawaterak-only look-back 30 days. Default 720 hours; 1-720.",
        720, 1, 720, "hours");

    public static readonly Tunable<int> BillingFawaterakPendingSweepBatch = Int(
        "billing.fawaterak_pending_sweep_batch", "Billing", "Fawaterak pending sweep batch size",
        "Most pending Fawaterak payments checked in one sweep, the ones checked least recently first. Default 25; 1-200.",
        25, 1, 200, "payments");

    public static readonly Tunable<int> BillingFawaterakPendingSweepOldRecheckMinutes = Int(
        "billing.fawaterak_pending_sweep_old_recheck_minutes", "Billing", "Fawaterak pending sweep spacing for older payments",
        "A pending Fawaterak payment more than one hour old is checked by the sweep only this often, so abandoned checkouts do not cost a Fawaterak lookup every minute. Newer payments are checked every sweep. Default 15 minutes; 1-1440.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> BillingFawaterakPollRecheckSeconds = Int(
        "billing.fawaterak_poll_recheck_seconds", "Billing", "Fawaterak status re-check spacing",
        "The least time between two Fawaterak lookups for the same payment, whether the lookup comes from the customer's checkout page or from the sweep. Default 15 seconds; 5-300.",
        15, 5, 300, "seconds");

    public static readonly Tunable<int> BillingFawaterakPaidUnfulfilledAlertMinutes = Int(
        "billing.fawaterak_paid_unfulfilled_alert_minutes", "Billing", "Fawaterak paid but not recorded alert",
        "When Fawaterak has told us a payment is paid but it is still pending this long after the checkout, it is recorded as a payment mismatch on that order for an admin to look at (it shows in the order's evidence and in the server log). Alert only, nothing is granted. Default 15 minutes; 1-1440.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> BillingReconciliationPendingMaxAgeDays = Int(
        "billing.reconciliation_pending_max_age_days", "Billing", "Reconciliation pending look-back",
        "The daily reconciliation checks pending provider payments created within this many days, newest first, so old abandoned checkouts can never crowd out recent ones. Default 30 days; 1-365.",
        30, 1, 365, "days");

    // D6: reminder for a paid gateway order that is parked for admin approval. Declared here with the other T10 keys; its key uses the
    // payalerts. prefix of the older reminder settings so the admin page groups it with them.
    public static readonly Tunable<int> PaymentAlertsGatewayPendingVerificationSlaMinutes = Int(
        "payalerts.gateway_pending_verification_sla_minutes", "Payment alerts", "Paid order waiting for approval after",
        "A verified online payment whose order is still waiting for an admin to approve it this long after the customer paid raises a reminder to the support inbox (and WhatsApp when set up). Reminder only: the order is never released by it. Repeats follow the repeat interval and the most reminders settings above. 0 (default) turns the reminder off, so nothing new is sent until you choose a time, for example 120. 0-10080 minutes.",
        0, 0, 10080, "minutes");
}
