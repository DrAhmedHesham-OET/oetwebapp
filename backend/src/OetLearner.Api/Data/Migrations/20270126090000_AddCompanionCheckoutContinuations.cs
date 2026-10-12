using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P08 (13 Oct 2026), F-112: server-owned checkout-return
    /// continuations. The upgrade tool stores user/thread/blocked-need here and
    /// hands the learner only the opaque id; the return endpoint resolves it with
    /// the caller's ownership in the filter and polls the authoritative entitlement
    /// resolver — a cancelled, duplicate, foreign or invented reference executes
    /// nothing. No backfill: continuations did not exist before this table.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270126090000_AddCompanionCheckoutContinuations")]
    public partial class AddCompanionCheckoutContinuations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionCheckoutContinuations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BlockedNeed = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReturnedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionCheckoutContinuations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionCheckoutContinuations_UserId_State",
                table: "CompanionCheckoutContinuations",
                columns: new[] { "UserId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanionCheckoutContinuations");
        }
    }
}
