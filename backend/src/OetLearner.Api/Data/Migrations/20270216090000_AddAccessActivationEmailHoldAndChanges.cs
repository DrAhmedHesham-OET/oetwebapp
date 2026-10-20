using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Candidate access confirmation, owner decisions of 20 Oct 2026 (hand-authored): two nullable columns on
    /// <c>LearnerAccessActivations</c>. <c>EmailState</c> records whether the confirmation e-mail was sent, or held until
    /// the learner's address is verified; <c>DetailsJson</c> carries the item-level description of an admin access change.
    /// Purely additive: no backfill and no change to any existing row.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270216090000_AddAccessActivationEmailHoldAndChanges")]
    public partial class AddAccessActivationEmailHoldAndChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmailState",
                table: "LearnerAccessActivations",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetailsJson",
                table: "LearnerAccessActivations",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LearnerAccessActivations_EmailState",
                table: "LearnerAccessActivations",
                column: "EmailState");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_LearnerAccessActivations_EmailState", table: "LearnerAccessActivations");
            migrationBuilder.DropColumn(name: "DetailsJson", table: "LearnerAccessActivations");
            migrationBuilder.DropColumn(name: "EmailState", table: "LearnerAccessActivations");
        }
    }
}
