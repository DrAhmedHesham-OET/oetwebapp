using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Paper-Based Writing, owner directive of 13 Nov 2026 ("repeated transcript-check loop"): the verified handwriting memory. One new table, additive
/// only (no column of an existing table changes, so an older API instance running during the rollout keeps working). Each row is an owner-verified
/// word example: the photo fingerprint, the crop, what the reads said, what the owner decided. No letter text and no image is stored.
/// The word-review tasks themselves live in the attempt's own flags, so they need no table.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270313090000_WritingPaperVerifiedWords")]
public partial class WritingPaperVerifiedWords : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WritingPaperVerifiedWords",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AttemptId = table.Column<Guid>(type: "uuid", nullable: false),
                PageNo = table.Column<int>(type: "integer", nullable: false),
                PageSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                BoxKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                HighRisk = table.Column<bool>(type: "boolean", nullable: false),
                AltKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                AlternativesJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                Context = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ConfirmedText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ReviewerId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PipelineVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ModelVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                DisabledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DisabledBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DisabledReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                HistoryJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                ExactHits = table.Column<int>(type: "integer", nullable: false),
                WriterHits = table.Column<int>(type: "integer", nullable: false),
                GlobalAutoHits = table.Column<int>(type: "integer", nullable: false),
                ShadowAgreements = table.Column<int>(type: "integer", nullable: false),
                ShadowDisagreements = table.Column<int>(type: "integer", nullable: false),
                HitAttemptsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                RetentionStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WritingPaperVerifiedWords", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WritingPaperVerifiedWords_AttemptId",
            table: "WritingPaperVerifiedWords",
            column: "AttemptId");

        migrationBuilder.CreateIndex(
            name: "IX_WritingPaperVerifiedWords_PageSha256_BoxKey",
            table: "WritingPaperVerifiedWords",
            columns: new[] { "PageSha256", "BoxKey" });

        migrationBuilder.CreateIndex(
            name: "IX_WritingPaperVerifiedWords_UserId_AltKey",
            table: "WritingPaperVerifiedWords",
            columns: new[] { "UserId", "AltKey" });

        migrationBuilder.CreateIndex(
            name: "IX_WritingPaperVerifiedWords_AltKey_Status",
            table: "WritingPaperVerifiedWords",
            columns: new[] { "AltKey", "Status" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WritingPaperVerifiedWords");
    }
}
