using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// A durable Primary package (hand-authored): one nullable column on <c>Users</c>. The existing <c>CurrentPlanId</c> is
    /// also overwritten with the study-plan id whenever the learner opens the dashboard, so an admin's Primary choice
    /// never lasted. <c>PrimaryPlanCode</c> is written only by Primary-aware code. Purely additive: no backfill (null keeps
    /// today's behaviour: the most recently changed package is Primary until an explicit choice is made).
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270217090000_AddLearnerPrimaryPlanCode")]
    public partial class AddLearnerPrimaryPlanCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrimaryPlanCode",
                table: "Users",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PrimaryPlanCode", table: "Users");
        }
    }
}
