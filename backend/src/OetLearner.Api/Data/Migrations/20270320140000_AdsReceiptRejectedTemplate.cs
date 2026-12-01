using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Ads sales funnel (owner spec v1.2, page 13 "Receipt rejected / unreadable: clear reason, secure replacement-upload link").
    /// Data-only: the rejection email for a customer who checked out from the ads page and has no password yet, so the plain
    /// "upload a new proof from your billing page" email could not be acted on. Plain verbatim string on purpose: the
    /// {{placeholders}} must reach the table unchanged. An existing row is never overwritten.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270320140000_AdsReceiptRejectedTemplate")]
    public partial class AdsReceiptRejectedTemplate : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                INSERT INTO ""BillingNotificationTemplates"" (""Id"", ""Code"", ""Channel"", ""LocaleTag"", ""Subject"", ""BodyTemplate"", ""VariablesJson"", ""Version"", ""IsActive"", ""CreatedAt"", ""UpdatedAt"")
                VALUES
                  ('tpl_ads_receipt_rejected_setup_email', 'ads_receipt_rejected_setup', 'email', 'en',
                   'Your payment receipt needs attention',
                   'Hello {{firstName}}, we could not verify the payment receipt you uploaded for order {{orderId}} ({{itemsInline}}; amount {{total}}). Reason: {{reason}}. Nothing has been activated yet and your order is kept. Please upload a clear new receipt (screenshot, JPG, PNG or PDF) using this secure link: {{uploadUrl}}',
                   '[""firstName"",""orderId"",""itemsInline"",""total"",""reason"",""uploadUrl""]', 1, TRUE,
                   TIMESTAMP '2026-12-01 00:00:00+00', TIMESTAMP '2026-12-01 00:00:00+00')
                ON CONFLICT (""Id"") DO NOTHING;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"DELETE FROM ""BillingNotificationTemplates"" WHERE ""Id"" = 'tpl_ads_receipt_rejected_setup_email';");
        }
    }
}
