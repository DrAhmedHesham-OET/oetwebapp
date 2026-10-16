using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Scheduling amendment for the Daily AI Cost &amp; Usage Report (owner directive 2026-10-16):
    /// delivery moves from 09:00 to 23:59 Cairo and gains minute-level scheduling. Adds
    /// <c>AiCostReportSettings.SendMinuteCairo</c> and advances the default singleton row to
    /// 23:59 Cairo when it still carried the old 09:00 default.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270206090000_UpdateDailyAiCostReportSchedule")]
    public partial class UpdateDailyAiCostReportSchedule : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "AiCostReportSettings" ADD COLUMN IF NOT EXISTS "SendMinuteCairo" integer NOT NULL DEFAULT 59;
                UPDATE "AiCostReportSettings"
                   SET "SendHourCairo" = 23,
                       "SendMinuteCairo" = 59
                 WHERE "Id" = 'default' AND "SendHourCairo" = 9;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "AiCostReportSettings" DROP COLUMN IF EXISTS "SendMinuteCairo";
                """);
        }
    }
}