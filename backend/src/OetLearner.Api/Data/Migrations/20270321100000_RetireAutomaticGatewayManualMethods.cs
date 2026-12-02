using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner QA 2 Dec 2026: Whop and Fawaterak confirm their own payments, so they are not manual receipt methods. Data-only (no
    /// schema change): the two seeded manual rows are switched off. The rows stay (old receipts still resolve their label) and the
    /// server refuses an automatic gateway as a manual method whatever this table says (<c>ManualPaymentMethods</c>).
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270321100000_RetireAutomaticGatewayManualMethods")]
    public partial class RetireAutomaticGatewayManualMethods : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE ""PaymentMethodConfigs""
                SET ""IsActive"" = FALSE, ""UpdatedAt"" = NOW()
                WHERE ""Key"" IN ('whop_manual', 'fawaterak_manual') AND ""IsActive"" = TRUE;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Not restored: they must never be offered as manual methods.
        }
    }
}
