using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Reading review "Source Evidence &amp; Reasoning" store (hand-authored, owner brief 21 Oct 2026): one versioned,
    /// validated row per Reading question holding the exact supporting wording from the exam paper, its meaning and why
    /// the approved answer follows. Purely additive: one brand-new table, no backfill in SQL (the ai-worker generates the
    /// rows) and no change to any existing object.
    ///
    /// <para>
    /// Id <c>20270218090000</c> sorts after <c>20270217090000_AddLearnerPrimaryPlanCode</c>. The release script is
    /// generated idempotently, so ordering against sibling 20270218* migrations is harmless.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270218090000_AddReadingQuestionReasoning")]
    public partial class AddReadingQuestionReasoning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReadingQuestionReasonings",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReadingQuestionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PaperId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PartCode = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    QuestionNumber = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StatusReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StatusDetail = table.Column<string>(type: "text", nullable: true),
                    QuestionFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AnswerKeyVersion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SourceAssetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceVersion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ContentVersion = table.Column<int>(type: "integer", nullable: false),
                    SourceReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SourceEvidence = table.Column<string>(type: "text", nullable: false),
                    Meaning = table.Column<string>(type: "text", nullable: false),
                    WhyCorrect = table.Column<string>(type: "text", nullable: false),
                    WhyNotOthers = table.Column<string>(type: "text", nullable: true),
                    QuoteMatch = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    PromptVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ValidatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReadingQuestionReasonings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReadingQuestionReasoning_Paper_Status",
                table: "ReadingQuestionReasonings",
                columns: new[] { "PaperId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ReadingQuestionReasoning_Question_Fingerprint_Version",
                table: "ReadingQuestionReasonings",
                columns: new[] { "ReadingQuestionId", "QuestionFingerprint", "ContentVersion" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ReadingQuestionReasonings");
        }
    }
}
