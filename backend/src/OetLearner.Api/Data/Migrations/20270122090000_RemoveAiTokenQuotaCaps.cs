using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner directive (12 Oct 2026): delete every monthly, weekly and daily AI token quota. Sets the
    /// monthly and daily caps of every quota plan to 0 (no cap) and clears every per-user cap override.
    /// Data only - no schema change. Idempotent. The quota code no longer reads these values, so this
    /// exists so no admin screen shows a limit that nothing enforces.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270122090000_RemoveAiTokenQuotaCaps")]
    public partial class RemoveAiTokenQuotaCaps : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE \"AiQuotaPlans\" SET \"MonthlyTokenCap\" = 0, \"DailyTokenCap\" = 0 " +
                "WHERE \"MonthlyTokenCap\" <> 0 OR \"DailyTokenCap\" <> 0;");
            migrationBuilder.Sql(
                "UPDATE \"AiUserQuotaOverrides\" SET \"MonthlyTokenCapOverride\" = NULL, \"DailyTokenCapOverride\" = NULL " +
                "WHERE \"MonthlyTokenCapOverride\" IS NOT NULL OR \"DailyTokenCapOverride\" IS NOT NULL;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The removed caps are intentionally not restorable.
        }
    }
}
