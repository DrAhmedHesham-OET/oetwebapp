using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Makes the placement-test retention period an admin runtime setting (hand-authored). Purely
    /// additive: one nullable column on <c>RuntimeSettings</c>; null keeps the built-in default of 90
    /// days, so nothing changes until an admin sets a value.
    ///
    /// <para>
    /// Id <c>20270213090000</c> sorts after <c>20270212090000_AddPlacementEngine</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270213090000_AddPlacementRetentionDays")]
    public partial class AddPlacementRetentionDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PlacementRetentionDays",
                table: "RuntimeSettings",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlacementRetentionDays",
                table: "RuntimeSettings");
        }
    }
}
