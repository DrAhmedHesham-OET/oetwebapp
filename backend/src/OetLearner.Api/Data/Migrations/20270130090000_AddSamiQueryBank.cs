using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// SAMI Candidate Query Bank (13 Oct 2026): the navigation telemetry table and
    /// the admin mapping-override table behind the canonical intent / resource
    /// registry. Additive and nullable-safe: both tables are new, nothing existing
    /// is altered, and the API tolerates their absence during a rolling deploy.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270130090000_AddSamiQueryBank")]
    public partial class AddSamiQueryBank : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SamiMappingOverrides",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Value = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    VerifiedBuild = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SamiMappingOverrides", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SamiNavigationEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ThreadId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    MessageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IntentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IntentNumber = table.Column<int>(type: "integer", nullable: true),
                    Score = table.Column<double>(type: "double precision", nullable: false),
                    Margin = table.Column<double>(type: "double precision", nullable: false),
                    ResourceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Route = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Reason = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    QueryText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    QueryHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SamiNavigationEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SamiMappingOverrides_Kind_Key",
                table: "SamiMappingOverrides",
                columns: new[] { "Kind", "Key" });

            migrationBuilder.CreateIndex(
                name: "IX_SamiNavigationEvents_CreatedAt",
                table: "SamiNavigationEvents",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_SamiNavigationEvents_QueryHash",
                table: "SamiNavigationEvents",
                column: "QueryHash");

            migrationBuilder.CreateIndex(
                name: "IX_SamiNavigationEvents_IntentId_CreatedAt",
                table: "SamiNavigationEvents",
                columns: new[] { "IntentId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SamiNavigationEvents_Outcome_CreatedAt",
                table: "SamiNavigationEvents",
                columns: new[] { "Outcome", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SamiNavigationEvents_ThreadId_CreatedAt",
                table: "SamiNavigationEvents",
                columns: new[] { "ThreadId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SamiMappingOverrides");

            migrationBuilder.DropTable(
                name: "SamiNavigationEvents");
        }
    }
}
