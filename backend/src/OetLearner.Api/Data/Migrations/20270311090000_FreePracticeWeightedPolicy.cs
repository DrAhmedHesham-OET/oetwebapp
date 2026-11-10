using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Free Practice Campaign, owner brief of 11 Nov 2026 (6 weighted credits and campaign audience control). Additive only: every new
/// column has a default, so an older API instance running during the rollout keeps working, and every learner's current window keeps
/// the policy it started under (policy version 1 = the launch rule, 8 attempts of one unit). New windows start under version 2
/// (6 units; Listening 1, Reading 1, Writing 2, Speaking 2, a two-card exam 4). The live campaign row is backfilled in place and
/// is NOT switched off, restarted or re-enrolled: its wave, cohort, ledger and windows are untouched.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270311090000_FreePracticeWeightedPolicy")]
public partial class FreePracticeWeightedPolicy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var launchDay = new DateTimeOffset(2026, 11, 11, 0, 0, 0, TimeSpan.Zero);

        migrationBuilder.AddColumn<string>(
            name: "Name", table: "FreePracticeCampaigns", type: "character varying(120)", maxLength: 120, nullable: false, defaultValue: "Free practice campaign");
        migrationBuilder.AddColumn<string>(
            name: "State", table: "FreePracticeCampaigns", type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "draft");
        migrationBuilder.AddColumn<string>(
            name: "AudienceChoice", table: "FreePracticeCampaigns", type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "BOTH");
        migrationBuilder.AddColumn<int>(
            name: "CurrentPolicyVersion", table: "FreePracticeCampaigns", type: "integer", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ScheduledStartAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ScheduledEndAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ActivatedAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PausedAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "EndedAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "EndedBy", table: "FreePracticeCampaigns", type: "character varying(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CreatedAt", table: "FreePracticeCampaigns", type: "timestamp with time zone", nullable: false, defaultValue: launchDay);
        migrationBuilder.AddColumn<string>(
            name: "CreatedBy", table: "FreePracticeCampaigns", type: "character varying(64)", maxLength: 64, nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PolicyVersion", table: "FreePracticeWindows", type: "integer", nullable: false, defaultValue: 1);

        migrationBuilder.AddColumn<int>(
            name: "Units", table: "FreePracticeUsages", type: "integer", nullable: false, defaultValue: 1);
        migrationBuilder.AddColumn<int>(
            name: "PolicyVersion", table: "FreePracticeUsages", type: "integer", nullable: false, defaultValue: 1);

        // An attempt a campaign did NOT pay for (PAID, PERMANENT_FREE) spent no promotional units; the default of 1 applies to PROMO rows only.
        migrationBuilder.Sql(@"UPDATE ""FreePracticeUsages"" SET ""Units"" = 0 WHERE ""FundingSource"" <> 'PROMO';");

        migrationBuilder.CreateTable(
            name: "FreePracticePolicyVersions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                VersionNumber = table.Column<int>(type: "integer", nullable: false),
                Allowance = table.Column<int>(type: "integer", nullable: false),
                WindowHours = table.Column<int>(type: "integer", nullable: false),
                CostListening = table.Column<int>(type: "integer", nullable: false),
                CostReading = table.Column<int>(type: "integer", nullable: false),
                CostWriting = table.Column<int>(type: "integer", nullable: false),
                CostSpeakingCard = table.Column<int>(type: "integer", nullable: false),
                CostSpeakingExam = table.Column<int>(type: "integer", nullable: false),
                EffectiveFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Reason = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                PreviousVersion = table.Column<int>(type: "integer", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreePracticePolicyVersions", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FreePracticePolicyVersions_CampaignId_VersionNumber",
            table: "FreePracticePolicyVersions",
            columns: new[] { "CampaignId", "VersionNumber" },
            unique: true);

        // The live campaign row, in place. Black Friday wave 1 (FIRST_ALL = "both existing and new") keeps its wave, cohort,
        // enrolments, ledger and windows exactly as they are.
        migrationBuilder.Sql(@"
UPDATE ""FreePracticeCampaigns"" SET
    ""Name"" = 'Black Friday 2026 free practice',
    ""State"" = CASE WHEN ""Enabled"" THEN 'active' WHEN ""FirstActivatedAt"" IS NOT NULL THEN 'ended' ELSE 'draft' END,
    ""AudienceChoice"" = 'BOTH',
    ""CurrentPolicyVersion"" = 2,
    ""ActivatedAt"" = ""FirstActivatedAt"",
    ""EndedAt"" = CASE WHEN NOT ""Enabled"" AND ""FirstActivatedAt"" IS NOT NULL THEN ""UpdatedAt"" ELSE NULL END,
    ""CreatedAt"" = COALESCE(""FirstActivatedAt"", ""UpdatedAt""),
    ""CreatedBy"" = ""UpdatedBy""
WHERE ""Id"" = 'free-practice';");

        // Version 1 = the launch rule (what every window already open was started under); version 2 = the owner's 11 Nov 2026 policy.
        migrationBuilder.Sql(@"
INSERT INTO ""FreePracticePolicyVersions""
    (""Id"", ""CampaignId"", ""VersionNumber"", ""Allowance"", ""WindowHours"", ""CostListening"", ""CostReading"", ""CostWriting"",
     ""CostSpeakingCard"", ""CostSpeakingExam"", ""EffectiveFrom"", ""CreatedBy"", ""CreatedByName"", ""CreatedAt"", ""Source"", ""Reason"", ""PreviousVersion"")
SELECT 'fpv-free-practice-1', 'free-practice', 1, 8, 24, 1, 1, 1, 1, 1,
       COALESCE(c.""FirstActivatedAt"", c.""UpdatedAt""), 'migration', 'Migration', now(), 'migration',
       'Launch policy of 10 Nov 2026: 8 attempts per window, one unit per attempt for Listening, Reading, Writing and Speaking alike.', NULL
FROM ""FreePracticeCampaigns"" c WHERE c.""Id"" = 'free-practice'
ON CONFLICT DO NOTHING;");

        migrationBuilder.Sql(@"
INSERT INTO ""FreePracticePolicyVersions""
    (""Id"", ""CampaignId"", ""VersionNumber"", ""Allowance"", ""WindowHours"", ""CostListening"", ""CostReading"", ""CostWriting"",
     ""CostSpeakingCard"", ""CostSpeakingExam"", ""EffectiveFrom"", ""CreatedBy"", ""CreatedByName"", ""CreatedAt"", ""Source"", ""Reason"", ""PreviousVersion"")
SELECT 'fpv-free-practice-2', 'free-practice', 2, 6, 24, 1, 1, 2, 2, 4,
       now(), 'migration', 'Migration', now(), 'migration',
       'Owner policy of 11 Nov 2026: 6 shared promotional units per window; Listening 1, Reading 1, Writing letter 2, Speaking card 2 (a two-card exam reserves 4). Applies to new windows only; windows already open finish under version 1.', 1
FROM ""FreePracticeCampaigns"" c WHERE c.""Id"" = 'free-practice'
ON CONFLICT DO NOTHING;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreePracticePolicyVersions");
        migrationBuilder.DropColumn(name: "PolicyVersion", table: "FreePracticeUsages");
        migrationBuilder.DropColumn(name: "Units", table: "FreePracticeUsages");
        migrationBuilder.DropColumn(name: "PolicyVersion", table: "FreePracticeWindows");
        foreach (var column in new[]
        {
            "Name", "State", "AudienceChoice", "CurrentPolicyVersion", "ScheduledStartAt", "ScheduledEndAt", "ActivatedAt",
            "PausedAt", "EndedAt", "EndedBy", "CreatedAt", "CreatedBy",
        })
        {
            migrationBuilder.DropColumn(name: column, table: "FreePracticeCampaigns");
        }
    }
}
