using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner brief 13 Nov 2026 (PAY-02): the manual-payment emails must name every purchased item, not a single
    /// package. Data-only (no schema change): the three seeded default bodies gain the order id, the item list
    /// (<c>{{itemsInline}}</c>) and the total. A template an admin has already edited (its body no longer equals the
    /// seeded default) is left exactly as the admin wrote it.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270314090000_ManualPaymentEmailTemplatesListItems")]
    public partial class ManualPaymentEmailTemplatesListItems : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'We received your payment proof for order {{orderId}}. Purchased items: {{itemsInline}}. Total: {{total}}. Status: Pending Verification - nothing is activated until our team has verified that the funds arrived. We will review within 24 hours.',
                    ""VariablesJson"" = '[""orderId"",""itemsInline"",""total""]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_received_email'
                  AND ""BodyTemplate"" = 'We received your payment proof. We will review within 24 hours.';

                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'Your payment for order {{orderId}} was verified and approved. Activated items: {{itemsInline}}. Total: {{total}}. Your access is now active.',
                    ""VariablesJson"" = '[""orderId"",""itemsInline"",""total""]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_approved_email'
                  AND ""BodyTemplate"" = 'Your manual payment was approved and your access is now active.';

                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'Your payment proof for order {{orderId}} ({{itemsInline}}; total {{total}}) could not be verified. Reason: {{reason}}. Please upload a new proof from your billing page.',
                    ""VariablesJson"" = '[""orderId"",""itemsInline"",""total"",""reason""]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_rejected_email'
                  AND ""BodyTemplate"" IN (
                      'Your manual payment was rejected. Reason: {{reason}}.',
                      'Your manual payment was rejected. Reason: {reason}.');
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'We received your payment proof. We will review within 24 hours.',
                    ""VariablesJson"" = '[]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_received_email'
                  AND ""BodyTemplate"" LIKE 'We received your payment proof for order %';

                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'Your manual payment was approved and your access is now active.',
                    ""VariablesJson"" = '[]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_approved_email'
                  AND ""BodyTemplate"" LIKE 'Your payment for order %';

                UPDATE ""BillingNotificationTemplates""
                SET ""BodyTemplate"" = 'Your manual payment was rejected. Reason: {{reason}}.',
                    ""VariablesJson"" = '[""reason""]',
                    ""UpdatedAt"" = NOW()
                WHERE ""Id"" = 'tpl_manual_rejected_email'
                  AND ""BodyTemplate"" LIKE 'Your payment proof for order %';
            ");
        }
    }
}
