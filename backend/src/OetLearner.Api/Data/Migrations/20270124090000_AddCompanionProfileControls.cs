using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P03 (12 Oct 2026), learner profile and memory controls:
    ///
    /// <para>
    /// 1. <c>CompanionPendingProposals</c> — pending consequential proposals
    /// (score previews) persist in the database instead of process memory, so a
    /// reload, reconnect or restart does not silently lose the confirmation task
    /// (F-008/F-090). Unique on (user, thread, kind): a newer preview replaces
    /// the older one.
    /// </para>
    /// <para>
    /// 2. <c>CompanionPreferences.LanguageMode</c> — the explicit
    /// English/Arabic/mixed reply preference (F-010), kept in sync with the
    /// legacy EnglishOnly flag. Backfill: every row with EnglishOnly set reads
    /// as the English mode; everything else is Mixed (the historic default).
    /// </para>
    /// <para>
    /// 3. <c>AiAssistantThreads.LanguageOverride</c> — a per-conversation override
    /// that never overwrites the saved preference.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270124090000_AddCompanionProfileControls")]
    public partial class AddCompanionProfileControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionPendingProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "score"),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    PreviewTurnId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionPendingProposals", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionPendingProposals_UserId_ThreadId_Kind",
                table: "CompanionPendingProposals",
                columns: new[] { "UserId", "ThreadId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompanionPendingProposals_CreatedAt",
                table: "CompanionPendingProposals",
                column: "CreatedAt");

            migrationBuilder.AddColumn<int>(
                name: "LanguageMode",
                table: "CompanionPreferences",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Legacy rows keep their meaning: EnglishOnly=true becomes the English mode.
            migrationBuilder.Sql(
                "UPDATE \"CompanionPreferences\" SET \"LanguageMode\" = 1 WHERE \"EnglishOnly\";");

            migrationBuilder.AddColumn<string>(
                name: "LanguageOverride",
                table: "AiAssistantThreads",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LanguageOverride",
                table: "AiAssistantThreads");

            migrationBuilder.DropColumn(
                name: "LanguageMode",
                table: "CompanionPreferences");

            migrationBuilder.DropTable(
                name: "CompanionPendingProposals");
        }
    }
}
