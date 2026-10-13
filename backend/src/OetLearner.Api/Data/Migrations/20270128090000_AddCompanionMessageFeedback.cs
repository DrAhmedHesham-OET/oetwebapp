using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P11 (13 Oct 2026): companion message feedback — the
    /// learner's thumbs up/down or report on one companion message. PII-minimal:
    /// no message text is stored, only ids. A report with triage status open is
    /// the triage path; aggregated outcome counts come from the existing
    /// AiToolInvocations store.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270128090000_AddCompanionMessageFeedback")]
    public partial class AddCompanionMessageFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionMessageFeedbacks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Verdict = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Comment = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    TriageStatus = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionMessageFeedbacks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionMessageFeedbacks_UserId_ThreadCreated",
                table: "CompanionMessageFeedbacks",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionMessageFeedbacks_TriageStatus_CreatedAt",
                table: "CompanionMessageFeedbacks",
                columns: new[] { "TriageStatus", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanionMessageFeedbacks");
        }
    }
}
