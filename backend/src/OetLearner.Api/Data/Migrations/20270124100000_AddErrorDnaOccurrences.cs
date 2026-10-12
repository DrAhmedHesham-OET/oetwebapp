using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P04 (12 Oct 2026), F-044: occurrence-level provenance for
    /// Error DNA. <c>ErrorDnaOccurrences</c> records every individual graded result
    /// that fed a pattern, with a unique (user, pattern, source) key so replaying
    /// the same report/attempt never double-counts while each new attempt adds one
    /// row. No backfill: existing ErrorDnaEntry rows predate occurrence tracking and
    /// their evidence counts stand as recorded.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270124100000_AddErrorDnaOccurrences")]
    public partial class AddErrorDnaOccurrences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ErrorDnaOccurrences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PatternKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SubtestCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErrorDnaOccurrences", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ErrorDnaOccurrences_UserId_PatternKey_SourceKind_SourceId",
                table: "ErrorDnaOccurrences",
                columns: new[] { "UserId", "PatternKey", "SourceKind", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ErrorDnaOccurrences_UserId_OccurredAt",
                table: "ErrorDnaOccurrences",
                columns: new[] { "UserId", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ErrorDnaOccurrences");
        }
    }
}
