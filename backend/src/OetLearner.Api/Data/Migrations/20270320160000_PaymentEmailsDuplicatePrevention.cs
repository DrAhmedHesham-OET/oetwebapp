using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner brief "Payment emails and duplicate payment prevention" (1 Dec 2026). Data-only (no schema change): the
    /// payment-instructions email gains the "DO NOT PAY TWICE" notice and the "I've already paid - Upload my receipt" button, the
    /// receipt-received email says verification is pending and no further payment is required, the ads receipt email says
    /// the same, and the buyer of an order held for ANOTHER candidate gets a payment-verified confirmation of its own.
    /// A template an admin has already edited (its body no longer equals the seeded default) is left exactly as the admin wrote it.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270320160000_PaymentEmailsDuplicatePrevention")]
    public partial class PaymentEmailsDuplicatePrevention : Migration
    {
        private const string InitiatedHead =
            "<p>Hello {{fullName}},</p>"
            + "<p>Thank you for your order <strong>{{orderId}}</strong>.</p>"
            + "<p><strong>Items:</strong> {{itemsInline}}<br><strong>Order total:</strong> {{total}}{{payableLine}}</p>"
            + "<p><strong>Payment method:</strong> {{methodLabel}}</p>"
            + "<p>{{paymentDetails}}</p>";

        private const string InitiatedOld =
            InitiatedHead
            + "<p style=\"color:#b91c1c;font-weight:bold;font-size:16px\">IMPORTANT - ACTION REQUIRED: After paying, you MUST return and upload your payment receipt.</p>"
            + "<p>1. Pay &gt; 2. Return &gt; 3. Upload. Do not skip this step. Your enrolment is not complete until your payment is verified.</p>"
            + "<p><a href=\"{{resumeUrl}}\" style=\"background:#5b21b6;color:#ffffff;padding:10px 16px;border-radius:6px;text-decoration:none\">Return and upload my payment receipt</a></p>"
            + "<p>If the button does not work, copy this link into your browser: {{resumeUrl}}</p>";

        private const string InitiatedNew =
            InitiatedHead
            + "<p style=\"color:#b91c1c;font-weight:bold;font-size:16px\">! IMPORTANT - DO NOT PAY TWICE</p>"
            + "<p style=\"color:#b91c1c;font-weight:bold\">If you have already transferred the payment, DO NOT pay again. Simply upload your payment receipt using the button below.</p>"
            + "<p>After paying, you MUST return and upload your payment receipt: 1. Pay &gt; 2. Return &gt; 3. Upload. Do not skip this step. Your enrolment is not complete until your payment is verified.</p>"
            + "<p><a href=\"{{resumeUrl}}\" style=\"background:#5b21b6;color:#ffffff;padding:10px 16px;border-radius:6px;text-decoration:none\">I've already paid - Upload my receipt</a></p>"
            + "<p>If the button does not work, copy this link into your browser: {{resumeUrl}}</p>";

        private const string ReceivedSubjectOld = "Payment proof received";
        private const string ReceivedSubjectNew = "Payment receipt received - verification is pending";

        private const string ReceivedOld =
            "We received your payment proof for order {{orderId}}. Purchased items: {{itemsInline}}. Total: {{total}}. Status: Pending Verification - nothing is activated until our team has verified that the funds arrived. We will review within 24 hours.";

        private const string ReceivedNew =
            "We received your payment receipt for order {{orderId}}. Purchased items: {{itemsInline}}. Total: {{total}}. Status: Pending Verification - nothing is activated until our team has verified that the funds arrived. We will review within 24 hours and email you again as soon as your payment is verified. No further payment is required - please do not pay again.";

        private const string AdsReceivedOld =
            "Hello {{firstName}}, we received your payment receipt for order {{orderId}}. Items: {{itemsInline}}. Amount: {{total}}. Status: Pending Verification - our team checks that the funds arrived, usually within 24 hours. Meanwhile, complete your registration so your access can start as soon as the payment is verified: {{setupUrl}}";

        private const string AdsReceivedNew =
            "Hello {{firstName}}, we received your payment receipt for order {{orderId}}. Items: {{itemsInline}}. Amount: {{total}}. Status: Pending Verification - our team checks that the funds arrived, usually within 24 hours. No further payment is required - please do not pay again. Meanwhile, complete your registration so your access can start as soon as the payment is verified: {{setupUrl}}";

        private const string AssignmentSubject = "Payment confirmed - access is being assigned";

        private const string AssignmentBody =
            "Your payment for order {{orderId}} was verified. Items: {{itemsInline}}. Total: {{total}}. This order is for another candidate, so nothing was activated on your own account: our team will assign the items to the right account and let you know. No further payment is required - please do not pay again.";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Swap("tpl_manual_initiated_email", InitiatedOld, InitiatedNew));
            migrationBuilder.Sql(Swap("tpl_manual_received_email", ReceivedOld, ReceivedNew, ReceivedSubjectOld, ReceivedSubjectNew));
            migrationBuilder.Sql(Swap("tpl_ads_receipt_received_setup_email", AdsReceivedOld, AdsReceivedNew));
            migrationBuilder.Sql($@"
                INSERT INTO ""BillingNotificationTemplates"" (""Id"", ""Code"", ""Channel"", ""LocaleTag"", ""Subject"", ""BodyTemplate"", ""VariablesJson"", ""Version"", ""IsActive"", ""CreatedAt"", ""UpdatedAt"")
                VALUES (
                  'tpl_manual_confirmed_assignment_email',
                  'manual_payment_confirmed_assignment',
                  'email',
                  'en',
                  '{Q(AssignmentSubject)}',
                  '{Q(AssignmentBody)}',
                  '[""orderId"",""itemsInline"",""total""]',
                  1,
                  TRUE,
                  NOW(),
                  NOW())
                ON CONFLICT DO NOTHING;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Swap("tpl_manual_initiated_email", InitiatedNew, InitiatedOld));
            migrationBuilder.Sql(Swap("tpl_manual_received_email", ReceivedNew, ReceivedOld, ReceivedSubjectNew, ReceivedSubjectOld));
            migrationBuilder.Sql(Swap("tpl_ads_receipt_received_setup_email", AdsReceivedNew, AdsReceivedOld));
            migrationBuilder.Sql(@"DELETE FROM ""BillingNotificationTemplates"" WHERE ""Id"" = 'tpl_manual_confirmed_assignment_email';");
        }

        private static string Q(string value) => value.Replace("'", "''");

        /// <summary>Replaces a template's text only while it still equals the text this release found (never an admin's edit).</summary>
        private static string Swap(string id, string oldBody, string newBody, string oldSubject = null, string newSubject = null)
        {
            var subjectSet = newSubject is null ? string.Empty : $", \"Subject\" = '{Q(newSubject)}'";
            var subjectGuard = oldSubject is null ? string.Empty : $" AND \"Subject\" = '{Q(oldSubject)}'";
            return $"UPDATE \"BillingNotificationTemplates\" SET \"BodyTemplate\" = '{Q(newBody)}'{subjectSet}, \"UpdatedAt\" = NOW() "
                + $"WHERE \"Id\" = '{id}' AND \"BodyTemplate\" = '{Q(oldBody)}'{subjectGuard};";
        }
    }
}
