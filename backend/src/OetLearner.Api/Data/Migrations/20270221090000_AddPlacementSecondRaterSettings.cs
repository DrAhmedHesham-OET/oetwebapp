using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Makes the placement second text rater (GLM-5.3 Flash on OpenCode) admin-configurable (hand-authored, owner rule
    /// 2026-10-23: every backend tunable is editable in the admin panel). Purely additive: three nullable columns on
    /// <c>RuntimeSettings</c>; null keeps the built-in defaults (on, glm-5.3-flash, max reasoning).
    ///
    /// <para>
    /// Id <c>20270221090000</c> sorts after <c>20270220090000_AddClaudeMaxFallbackLimitsAndExclusions</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270221090000_AddPlacementSecondRaterSettings")]
    public partial class AddPlacementSecondRaterSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(name: "PlacementSecondRaterEnabled", table: "RuntimeSettings", type: "boolean", nullable: true);
            migrationBuilder.AddColumn<string>(name: "PlacementSecondRaterModel", table: "RuntimeSettings", type: "character varying(64)", maxLength: 64, nullable: true);
            migrationBuilder.AddColumn<string>(name: "PlacementSecondRaterEffort", table: "RuntimeSettings", type: "character varying(16)", maxLength: 16, nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PlacementSecondRaterEnabled", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "PlacementSecondRaterModel", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "PlacementSecondRaterEffort", table: "RuntimeSettings");
        }
    }
}
