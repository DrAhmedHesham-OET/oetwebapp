using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Paper-Based Writing Assessment (hand-authored, purely additive; owner brief 16 Oct 2026).
    ///
    /// <para>
    /// Four new tables: <c>WritingPaperAttempts</c> (the server-authoritative reading / writing /
    /// upload clock, the verified transcript and the link to the existing WritingSubmission),
    /// <c>WritingPaperPages</c> (one row per uploaded original, never overwritten),
    /// <c>WritingPaperSettings</c> (singleton admin settings) and <c>WritingPaperAccessRules</c>
    /// (per profession / package / candidate switches). No existing object is changed and nothing is
    /// backfilled; the Computer-Based Writing journey does not read these tables.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270208090000_AddWritingPaperAttempts")]
    public partial class AddWritingPaperAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WritingPaperAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ScenarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    Profession = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExamMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    StatusReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    ReadingStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReadingSeconds = table.Column<int>(type: "integer", nullable: false),
                    WritingSeconds = table.Column<int>(type: "integer", nullable: false),
                    UploadSeconds = table.Column<int>(type: "integer", nullable: false),
                    WritingEndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UploadDeadlineAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UploadCompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    SubmittedLate = table.Column<bool>(type: "boolean", nullable: false),
                    TranscriptText = table.Column<string>(type: "text", nullable: true),
                    VerificationState = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    OcrFlagsJson = table.Column<string>(type: "text", nullable: true),
                    OcrVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    GradingVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReviewerVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SubmissionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreditReference = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ProcessAttempts = table.Column<int>(type: "integer", nullable: false),
                    ProcessingClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextProcessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProcessingStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProcessingCompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AdminHold = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WritingPaperAttempts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WritingPaperPages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PageNo = table.Column<int>(type: "integer", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Bytes = table.Column<long>(type: "bigint", nullable: false),
                    Width = table.Column<int>(type: "integer", nullable: true),
                    Height = table.Column<int>(type: "integer", nullable: true),
                    PdfPageCount = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    QualityState = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    QualityMessage = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    IsRemoved = table.Column<bool>(type: "boolean", nullable: false),
                    RemovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OcrState = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OcrPrimaryText = table.Column<string>(type: "text", nullable: true),
                    OcrSecondaryText = table.Column<string>(type: "text", nullable: true),
                    OcrError = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FileDeleted = table.Column<bool>(type: "boolean", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WritingPaperPages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WritingPaperSettings",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    GlobalEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    UploadSeconds = table.Column<int>(type: "integer", nullable: false),
                    LateGraceMinutes = table.Column<int>(type: "integer", nullable: false),
                    MaxPages = table.Column<int>(type: "integer", nullable: false),
                    MaxTotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    OcrTimeoutSeconds = table.Column<int>(type: "integer", nullable: false),
                    OcrMaxRetries = table.Column<int>(type: "integer", nullable: false),
                    FallbackEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SecondReadEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    DriftThresholdPercent = table.Column<int>(type: "integer", nullable: false),
                    RetentionDays = table.Column<int>(type: "integer", nullable: false),
                    HandoffTokenMinutes = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WritingPaperSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WritingPaperAccessRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WritingPaperAccessRules", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperAttempts_UserId_CreatedAt",
                table: "WritingPaperAttempts",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperAttempts_UserId_ScenarioId",
                table: "WritingPaperAttempts",
                columns: new[] { "UserId", "ScenarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperAttempts_Status",
                table: "WritingPaperAttempts",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperAttempts_SubmissionId",
                table: "WritingPaperAttempts",
                column: "SubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperPages_AttemptId_PageNo",
                table: "WritingPaperPages",
                columns: new[] { "AttemptId", "PageNo" });

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperPages_UserId",
                table: "WritingPaperPages",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_WritingPaperAccessRules_Scope_Key",
                table: "WritingPaperAccessRules",
                columns: new[] { "Scope", "Key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "WritingPaperAccessRules");
            migrationBuilder.DropTable(name: "WritingPaperSettings");
            migrationBuilder.DropTable(name: "WritingPaperPages");
            migrationBuilder.DropTable(name: "WritingPaperAttempts");
        }
    }
}
