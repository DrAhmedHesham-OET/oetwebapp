using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Listening Recalls "Resume Learning" (owner brief 28 Nov 2026): the saved place per learner and recall set, and the
/// unique studied words. Two new tables, additive only (no column of an existing table changes, so an older API
/// instance running during the rollout keeps working).
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270316090000_RecallResumeLearning")]
public partial class RecallResumeLearning : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RecallStudiedTerms",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SetCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TermId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FirstStudiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecallStudiedTerms", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RecallStudyProgress",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SetCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LastTermId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LastTermSortKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                LastStudiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PointerAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PointerDeviceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PointerDeviceSeq = table.Column<long>(type: "bigint", nullable: false),
                BookmarkTermId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                BookmarkPreviousTermId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                BookmarkPreviousSortKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                BookmarkPreviousStudiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                BookmarkAddedStudy = table.Column<bool>(type: "boolean", nullable: false),
                ResetAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Version = table.Column<long>(type: "bigint", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecallStudyProgress", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RecallStudiedTerms_UserId_SetCode_TermId",
            table: "RecallStudiedTerms",
            columns: new[] { "UserId", "SetCode", "TermId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecallStudyProgress_UserId_SetCode",
            table: "RecallStudyProgress",
            columns: new[] { "UserId", "SetCode" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "RecallStudiedTerms");
        migrationBuilder.DropTable(name: "RecallStudyProgress");
    }
}
