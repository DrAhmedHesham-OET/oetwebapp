using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Free Practice Campaign, owner requirements of 5 Dec 2026 (per-account exclusion, day / week / month windows, separate cohorts).
/// Additive only. Every new policy column has a default, so every policy version already saved (including the two behind the live
/// Black Friday campaign) reads as <c>hours</c> / <c>BOTH</c> and behaves exactly as it did: no window, ledger row, enrolment or wave is
/// touched, and an older API instance running during the rollout keeps working. The exclusion table starts empty.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270322090000_FreePracticeCohortsPeriodsExclusions")]
public partial class FreePracticeCohortsPeriodsExclusions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Period", table: "FreePracticePolicyVersions", type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "hours");
        migrationBuilder.AddColumn<string>(
            name: "Cohort", table: "FreePracticePolicyVersions", type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "BOTH");
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "RetiredAt", table: "FreePracticePolicyVersions", type: "timestamp with time zone", nullable: true);

        migrationBuilder.CreateTable(
            name: "FreePracticeExclusions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Note = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                AddedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AddedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeExclusions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeExclusions_CampaignId_UserId",
            table: "FreePracticeExclusions",
            columns: new[] { "CampaignId", "UserId" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreePracticeExclusions");
        migrationBuilder.DropColumn(name: "RetiredAt", table: "FreePracticePolicyVersions");
        migrationBuilder.DropColumn(name: "Cohort", table: "FreePracticePolicyVersions");
        migrationBuilder.DropColumn(name: "Period", table: "FreePracticePolicyVersions");
    }
}
