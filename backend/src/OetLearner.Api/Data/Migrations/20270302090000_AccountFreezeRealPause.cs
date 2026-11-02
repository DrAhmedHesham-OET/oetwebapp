using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Self-service subscription freeze that really pauses every time-limited entitlement (owner handover 2 Nov 2026,
    /// hand-authored). Three additive columns on <c>AccountFreezeRecords</c>: the scheduled automatic resume time, the
    /// actual resume time and the JSON snapshot of what the freeze paused (the exact remaining validity of each
    /// entitlement). Idempotent; the NOT NULL column carries a default because the blue/green slots overlap and the old
    /// slot keeps inserting freeze rows without it. Nothing is backfilled: a freeze that was already open keeps its
    /// schedule in <c>EndedAt</c> and is reconciled by the freeze sweep.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270302090000_AccountFreezeRealPause")]
    public partial class AccountFreezeRealPause : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "AccountFreezeRecords" ADD COLUMN IF NOT EXISTS "AutoResumeAt" timestamp with time zone;
                ALTER TABLE "AccountFreezeRecords" ADD COLUMN IF NOT EXISTS "ActualResumeAt" timestamp with time zone;
                ALTER TABLE "AccountFreezeRecords" ADD COLUMN IF NOT EXISTS "PausedEntitlementsJson" text NOT NULL DEFAULT '[]';
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "AccountFreezeRecords" DROP COLUMN IF EXISTS "AutoResumeAt";
                ALTER TABLE "AccountFreezeRecords" DROP COLUMN IF EXISTS "ActualResumeAt";
                ALTER TABLE "AccountFreezeRecords" DROP COLUMN IF EXISTS "PausedEntitlementsJson";
                """);
        }
    }
}
