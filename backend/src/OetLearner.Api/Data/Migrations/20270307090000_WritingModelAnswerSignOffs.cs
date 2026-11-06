using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner P0 handover (6 Nov 2026): the source-grounded editorial sign-off of a Writing Model Answer, recorded separately from the
/// Ready flag and the validator result. Append-only; the newest row for a task is its decision.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270307090000_WritingModelAnswerSignOffs")]
public partial class WritingModelAnswerSignOffs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WritingModelAnswerSignOffs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ScenarioId = table.Column<Guid>(type: "uuid", nullable: false),
                AnswerSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AnswerText = table.Column<string>(type: "text", nullable: false),
                SourceContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SourcePdfSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ValidatorVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                HouseStyleVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                RecipientRelationship = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                RecipientEvidence = table.Column<string>(type: "text", nullable: false),
                RecipientHumanDecision = table.Column<string>(type: "text", nullable: true),
                FunctionalType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                FunctionEvidence = table.Column<string>(type: "text", nullable: false),
                SourceEvidence = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SourceComparison = table.Column<string>(type: "text", nullable: false),
                DefectsJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                FixSummary = table.Column<string>(type: "text", nullable: true),
                FlagsJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                ReviewerA = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ReviewerB = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                SemanticReview = table.Column<string>(type: "text", nullable: true),
                ExceptionRef = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Note = table.Column<string>(type: "text", nullable: true),
                RecordedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                OwnerSignedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                OwnerSignedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                OwnerNote = table.Column<string>(type: "text", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WritingModelAnswerSignOffs", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WritingModelAnswerSignOffs_ScenarioId_RecordedAt",
            table: "WritingModelAnswerSignOffs",
            columns: new[] { "ScenarioId", "RecordedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WritingModelAnswerSignOffs");
    }
}
