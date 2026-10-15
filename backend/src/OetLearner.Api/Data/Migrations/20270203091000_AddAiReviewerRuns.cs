using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Durable reviewer performance rows (hand-authored, purely additive; owner directive 2026-10-15).
    ///
    /// <para>
    /// One row per reviewer pass over one submission/assessment, so the dashboard and the daily report can show
    /// what the in-process counters cannot: unique submissions, average and P95 processing time, score before and
    /// after the reviewer, the average adjustment and the frequency of significant score changes. It is monitoring
    /// data only — no candidate path reads it, and the fixed 15-minute release is untouched. One new table, no
    /// backfill, no change to any existing object.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270203091000_AddAiReviewerRuns")]
    public partial class AddAiReviewerRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiReviewerRuns",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AssessmentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SubmissionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AssessmentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReviewerProvider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UsedApiFallback = table.Column<bool>(type: "boolean", nullable: false),
                    FallbackReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    ScoreBefore = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    ScoreAfter = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ErrorClass = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiReviewerRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiReviewerRuns_AssessmentType_CompletedAt",
                table: "AiReviewerRuns",
                columns: new[] { "AssessmentType", "CompletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiReviewerRuns_SubmissionId",
                table: "AiReviewerRuns",
                columns: new[] { "SubmissionId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AiReviewerRuns");
        }
    }
}
