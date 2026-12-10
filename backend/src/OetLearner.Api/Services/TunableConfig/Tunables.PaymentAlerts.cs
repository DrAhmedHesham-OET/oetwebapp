namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Admin payment alerts and manual-payment payable amounts (ads funnel spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md).
/// The admin e-mail recipient is NOT here: it is the hard owner rule <c>AdminPaymentAlertRecipients.Email</c>.
/// </summary>
public static partial class Tunables
{
    private const string AreaPaymentAlerts = "Payment alerts";

    public static readonly Tunable<int> PaymentAlertsWorkerIntervalSeconds = Int(
        "payalerts.worker_interval_seconds", AreaPaymentAlerts, "Payment alert worker interval",
        "How often the worker looks for new payment receipts, confirmed online payments, admin decisions and overdue receipts, and sends queued alerts. Default 15 seconds; 5-300.",
        15, 5, 300, "seconds");

    public static readonly Tunable<int> PaymentAlertsMaxAttempts = Int(
        "payalerts.max_attempts", AreaPaymentAlerts, "Alert send attempts",
        "An alert that could not be sent is tried again with growing waits up to this many times, then shown as failed in Admin > Billing > Orders with a Resend button. Default 8; 1-30.",
        8, 1, 30, "attempts");

    public static readonly Tunable<int> PaymentAlertsSlaMinutes = Int(
        "payalerts.sla_minutes", AreaPaymentAlerts, "First reminder after (pending receipt)",
        "A payment receipt still waiting for verification this long after it was submitted triggers a reminder to the support inbox (and WhatsApp when set up). Default 30 minutes; 5-1440.",
        30, 5, 1440, "minutes");

    public static readonly Tunable<int> PaymentAlertsRepeatMinutes = Int(
        "payalerts.repeat_minutes", AreaPaymentAlerts, "Time between reminders",
        "After the first reminder, another one is sent this often while the receipt is still waiting. 0 = remind once only. Default 60 minutes; 0-1440.",
        60, 0, 1440, "minutes");

    public static readonly Tunable<int> PaymentAlertsMaxReminders = Int(
        "payalerts.max_reminders", AreaPaymentAlerts, "Reminders per receipt",
        "The most reminders sent for one waiting receipt. Default 3; 1-20.",
        3, 1, 20, "reminders");

    public static readonly Tunable<int> PaymentAlertsUnregisteredAfterHours = Int(
        "payalerts.unregistered_after_hours", AreaPaymentAlerts, "Paid order still unregistered after",
        "A verified online payment whose customer has not finished registration this long after paying raises a reminder to the support inbox (and WhatsApp when set up), so a paid customer is never forgotten. The payment itself is always visible in Admin > Billing > Orders > All orders. 0 turns the reminder off. Default 24 hours; 0-720.",
        24, 0, 720, "hours");

    public static readonly Tunable<int> PaymentAlertsUnregisteredMaxReminders = Int(
        "payalerts.unregistered_max_reminders", AreaPaymentAlerts, "Unregistered-order reminders",
        "The most reminders sent for one paid order that is still waiting for the customer to register; they repeat at the interval above. Default 3; 1-20.",
        3, 1, 20, "reminders");

    public static readonly Tunable<int> PaymentAlertsSetupEmailRetries = Int(
        "payalerts.setup_email_retries", AreaPaymentAlerts, "Registration e-mail automatic retries",
        "A paid landing-page customer whose 'complete your registration' e-mail was not delivered (it failed, or was never sent) is e-mailed again automatically up to this many times, so a mail problem never strands a paid order. 0 = no automatic retry (the Resend registration e-mail button in Admin still works). Default 3; 0-10.",
        3, 0, 10, "retries");

    public static readonly Tunable<int> PaymentAlertsSetupEmailRetryMinutes = Int(
        "payalerts.setup_email_retry_minutes", AreaPaymentAlerts, "Registration e-mail retry spacing",
        "How long after the payment, and then between retries, the registration e-mail is sent again when it was not delivered. Default 15 minutes; 5-1440.",
        15, 5, 1440, "minutes");

    public static readonly Tunable<bool> PaymentAlertsEmailEnabled = Bool(
        "payalerts.email_enabled", AreaPaymentAlerts, "E-mail alerts",
        "On (default): every payment event is e-mailed to support@oetwithdrhesham.co.uk (the only admin recipient; fixed by the owner). Off: no admin payment e-mails.",
        true);

    public static readonly Tunable<bool> PaymentAlertsWhatsAppEnabled = Bool(
        "payalerts.whatsapp_enabled", AreaPaymentAlerts, "WhatsApp alerts",
        "On: every payment event is also sent by WhatsApp to the numbers below with the approved template, using the WhatsApp Cloud credentials in Admin > Settings > Messaging. Default off.",
        false);

    public static readonly Tunable<IReadOnlyList<string>> PaymentAlertsWhatsAppNumbers = Csv(
        "payalerts.whatsapp_numbers", AreaPaymentAlerts, "WhatsApp admin numbers",
        "Comma-separated admin WhatsApp numbers in international format, digits only (for example 447961725989). Blank (default) = no WhatsApp alerts.",
        "");

    public static readonly Tunable<string> PaymentAlertsWhatsAppTemplate = Text(
        "payalerts.whatsapp_template", AreaPaymentAlerts, "WhatsApp template name",
        "The approved WhatsApp message template used for admin payment alerts. Its body takes six values in order: order id, customer name (never an e-mail address), product(s), amount and currency, payment method, status (the status value also carries the order source, for example Ads Landing Page, and the sign-in-protected Open in Admin link). Suggested body: New payment alert - {{6}} / Customer: {{2}} / Package: {{3}} / Amount: {{4}} / Method: {{5}} / Order: {{1}}. Blank (default) = WhatsApp alerts are skipped.",
        "");

    public static readonly Tunable<string> PaymentAlertsWhatsAppLanguage = Text(
        "payalerts.whatsapp_language", AreaPaymentAlerts, "WhatsApp template language",
        "The language code the template was approved in (for example en or en_GB). Default en.",
        "en");

    public static readonly Tunable<int> PaymentAlertsLookBackHours = Int(
        "payalerts.lookback_hours", AreaPaymentAlerts, "Look-back window",
        "The worker only alerts on events from the last this-many hours (and never on events from before the alerts were first switched on). Default 48 hours; 1-720.",
        48, 1, 720, "hours");

    public static readonly Tunable<string> PaymentAlertsAdminBaseUrl = Text(
        "payalerts.admin_base_url", AreaPaymentAlerts, "Admin link address",
        "The web address the 'Open in Admin' link in every alert starts with. Default https://app.oetwithdrhesham.co.uk.",
        "https://app.oetwithdrhesham.co.uk");

    public static readonly Tunable<string> PaymentFxRoundingSteps = Text(
        "payalerts.fx_rounding_steps", AreaPaymentAlerts, "Converted price rounding",
        "How converted prices are rounded, per currency: CODE:step pairs separated by commas. A converted amount is rounded UP to a multiple of the step (EGP:5 turns 1,233.40 into 1,235). A currency not listed is rounded up to the cent. Default EGP:5,SAR:1,AED:1,USD:1,GBP:1,EUR:1.",
        "EGP:5,SAR:1,AED:1,USD:1,GBP:1,EUR:1");
}
