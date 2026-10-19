using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Native placement engine persistence (hand-authored, purely additive; owner directive 2026-10-20).
    ///
    /// <para>
    /// Two brand-new tables: <c>PlacementEngineSessions</c> (one row per engine session; the session state is a
    /// single <c>jsonb</c> document guarded by a <c>Version</c> compare-and-swap counter, with the denormalised
    /// <c>HasResult</c> and <c>Status</c> columns) and <c>PlacementEngineReviewFlags</c> (the human-review queue).
    /// No existing object is changed and nothing is backfilled; the existing <c>PlacementResults</c> table is untouched.
    /// </para>
    ///
    /// <para>
    /// Id <c>20270212090000</c> sorts after <c>20270211090000_AddCompanionBrandProfile</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270212090000_AddPlacementEngine")]
    public partial class AddPlacementEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlacementEngineSessions",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CandidateUid = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DataJson = table.Column<string>(type: "jsonb", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    HasResult = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementEngineSessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlacementEngineReviewFlags",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SessionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TaskId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FlagType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Module = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Details = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementEngineReviewFlags", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlacementEngineSessions_CandidateUid_CreatedAt",
                table: "PlacementEngineSessions",
                columns: new[] { "CandidateUid", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlacementEngineReviewFlags_SessionId",
                table: "PlacementEngineReviewFlags",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlacementEngineReviewFlags_SessionId_FlagType",
                table: "PlacementEngineReviewFlags",
                columns: new[] { "SessionId", "FlagType" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "PlacementEngineReviewFlags");
            migrationBuilder.DropTable(name: "PlacementEngineSessions");
        }
    }
}
