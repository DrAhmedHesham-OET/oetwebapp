using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// F-028 (completion plan P02, 12 Oct 2026): per-source approval and retirement
    /// reasons. Two nullable <c>CompanionSources.ApprovalReason/RetirementReason</c>
    /// columns. Additive only — existing rows stay null ("no reason recorded for the
    /// act that predates this column"), and governance clears the opposite reason on
    /// each act so a reason always describes the state the row is currently in.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270123110000_AddCompanionSourceReasons")]
    public partial class AddCompanionSourceReasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovalReason",
                table: "CompanionSources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RetirementReason",
                table: "CompanionSources",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovalReason",
                table: "CompanionSources");

            migrationBuilder.DropColumn(
                name: "RetirementReason",
                table: "CompanionSources");
        }
    }
}
