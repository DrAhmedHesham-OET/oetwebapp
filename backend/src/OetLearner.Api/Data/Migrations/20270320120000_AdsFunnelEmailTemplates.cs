using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Ads sales funnel (owner spec v1.2, 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md). Data-only: the three customer emails of an
    /// order placed from the ads page by a customer who has not finished registration yet. Admins can re-author them in
    /// Admin &gt; Billing &gt; Notification templates; an existing row is never overwritten.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270320120000_AdsFunnelEmailTemplates")]
    public partial class AdsFunnelEmailTemplates : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var ts = "TIMESTAMP '2026-12-01 00:00:00+00'";
            migrationBuilder.Sql($@"
                INSERT INTO ""BillingNotificationTemplates"" (""Id"", ""Code"", ""Channel"", ""LocaleTag"", ""Subject"", ""BodyTemplate"", ""VariablesJson"", ""Version"", ""IsActive"", ""CreatedAt"", ""UpdatedAt"")
                VALUES
                  ('tpl_ads_payment_confirmed_setup_email', 'ads_payment_confirmed_setup', 'email', 'en',
                   'Payment confirmed - complete your registration',
                   'Hello {{{{firstName}}}}, your payment for order {{{{orderId}}}} is confirmed. Items: {{{{itemsInline}}}}. Total: {{{{total}}}}. To activate your access, complete your registration (it takes about two minutes): {{{{setupUrl}}}} . Your access starts as soon as your registration is complete.',
                   '[""firstName"",""orderId"",""itemsInline"",""total"",""setupUrl""]', 1, TRUE, {ts}, {ts}),
                  ('tpl_ads_receipt_received_setup_email', 'ads_receipt_received_setup', 'email', 'en',
                   'Payment receipt received - pending verification',
                   'Hello {{{{firstName}}}}, we received your payment receipt for order {{{{orderId}}}}. Items: {{{{itemsInline}}}}. Amount: {{{{total}}}}. Status: Pending Verification - our team checks that the funds arrived, usually within 24 hours. Meanwhile, complete your registration so your access can start as soon as the payment is verified: {{{{setupUrl}}}}',
                   '[""firstName"",""orderId"",""itemsInline"",""total"",""setupUrl""]', 1, TRUE, {ts}, {ts}),
                  ('tpl_ads_access_activated_email', 'ads_access_activated', 'email', 'en',
                   'Your access is now active',
                   'Hello {{{{firstName}}}}, your registration is complete and your access for order {{{{orderId}}}} is now active. Items: {{{{itemsInline}}}}. Start here: {{{{accessUrl}}}}',
                   '[""firstName"",""orderId"",""itemsInline"",""accessUrl""]', 1, TRUE, {ts}, {ts})
                ON CONFLICT (""Id"") DO NOTHING;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DELETE FROM ""BillingNotificationTemplates"" WHERE ""Id"" IN ('tpl_ads_payment_confirmed_setup_email', 'tpl_ads_receipt_received_setup_email', 'tpl_ads_access_activated_email');");
        }
    }
}
