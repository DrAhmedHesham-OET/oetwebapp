using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Ads funnel P0 (owner spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md section 1). Data-only (no schema change): seeds the
    /// default English e-mail sent ONCE per order when a manual payment method is shown (<c>manual_payment_initiated</c>,
    /// dispatched by <c>POST /v1/billing/manual-payments/initiate</c>). Admins can re-author it in the billing notification
    /// templates screen; ON CONFLICT (id or code/channel/locale) keeps an existing row untouched. The values are HTML-encoded by the server, and the
    /// receiving details come only from the admin's payment method configuration ({{paymentDetails}}).
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270320100000_ManualPaymentInitiatedTemplate")]
    public partial class ManualPaymentInitiatedTemplate : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                INSERT INTO ""BillingNotificationTemplates"" (""Id"", ""Code"", ""Channel"", ""LocaleTag"", ""Subject"", ""BodyTemplate"", ""VariablesJson"", ""Version"", ""IsActive"", ""CreatedAt"", ""UpdatedAt"")
                VALUES (
                  'tpl_manual_initiated_email',
                  'manual_payment_initiated',
                  'email',
                  'en',
                  'Your order {{orderId}}: how to pay and upload your receipt',
                  '<p>Hello {{fullName}},</p>'
                  || '<p>Thank you for your order <strong>{{orderId}}</strong>.</p>'
                  || '<p><strong>Items:</strong> {{itemsInline}}<br><strong>Order total:</strong> {{total}}{{payableLine}}</p>'
                  || '<p><strong>Payment method:</strong> {{methodLabel}}</p>'
                  || '<p>{{paymentDetails}}</p>'
                  || '<p style=""color:#b91c1c;font-weight:bold;font-size:16px"">IMPORTANT - ACTION REQUIRED: After paying, you MUST return and upload your payment receipt.</p>'
                  || '<p>1. Pay &gt; 2. Return &gt; 3. Upload. Do not skip this step. Your enrolment is not complete until your payment is verified.</p>'
                  || '<p><a href=""{{resumeUrl}}"" style=""background:#5b21b6;color:#ffffff;padding:10px 16px;border-radius:6px;text-decoration:none"">Return and upload my payment receipt</a></p>'
                  || '<p>If the button does not work, copy this link into your browser: {{resumeUrl}}</p>',
                  '[""fullName"",""orderId"",""itemsInline"",""total"",""payableLine"",""methodLabel"",""paymentDetails"",""resumeUrl""]',
                  1,
                  TRUE,
                  NOW(),
                  NOW())
                ON CONFLICT DO NOTHING;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DELETE FROM ""BillingNotificationTemplates"" WHERE ""Id"" = 'tpl_manual_initiated_email';");
        }
    }
}
