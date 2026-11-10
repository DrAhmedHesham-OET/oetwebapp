using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Free Practice Campaign (10 Nov 2026): the switch, its activation waves, the per-account enrolment, the allowance window and
/// the promotional ledger. Additive only: no existing table is touched, and the campaign row is created OFF by the service on
/// first use, so deploying this changes nothing for any learner.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270310090000_FreePracticeCampaign")]
public partial class FreePracticeCampaignTables : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FreePracticeCampaigns",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                FirstActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CurrentActivationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeCampaigns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FreePracticeActivationWaves",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SequenceNumber = table.Column<int>(type: "integer", nullable: false),
                ActivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DeactivatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AudienceMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ActivatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DeactivatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CohortEnrolled = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeActivationWaves", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FreePracticeEnrolments",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FirstWaveId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                EnrolledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeEnrolments", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FreePracticeWindows",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WindowStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UsedCount = table.Column<int>(type: "integer", nullable: false),
                EighthUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CooldownUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeWindows", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "FreePracticeUsages",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WaveId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AttemptKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                FundingSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                OutcomeReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Reversals = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticeUsages", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeActivationWaves_CampaignId_SequenceNumber",
            table: "FreePracticeActivationWaves",
            columns: new[] { "CampaignId", "SequenceNumber" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeEnrolments_CampaignId_UserId",
            table: "FreePracticeEnrolments",
            columns: new[] { "CampaignId", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeWindows_CampaignId_UserId",
            table: "FreePracticeWindows",
            columns: new[] { "CampaignId", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeUsages_CampaignId_AttemptKey",
            table: "FreePracticeUsages",
            columns: new[] { "CampaignId", "AttemptKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticeUsages_UserId_CreatedAt",
            table: "FreePracticeUsages",
            columns: new[] { "UserId", "CreatedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreePracticeUsages");
        migrationBuilder.DropTable(name: "FreePracticeWindows");
        migrationBuilder.DropTable(name: "FreePracticeEnrolments");
        migrationBuilder.DropTable(name: "FreePracticeActivationWaves");
        migrationBuilder.DropTable(name: "FreePracticeCampaigns");
    }
}
