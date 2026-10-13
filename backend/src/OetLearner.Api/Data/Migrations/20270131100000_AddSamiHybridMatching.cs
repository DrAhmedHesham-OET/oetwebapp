using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// SAMI hybrid matching (13 Oct 2026): stored wording vectors, the resolved-wording
    /// cache / promotion queue, and the match method + cached flag on the navigation
    /// telemetry row. Additive: two new tables and two new columns (one nullable, one
    /// defaulted); the API tolerates their absence during a rolling deploy.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270131100000_AddSamiHybridMatching")]
    public partial class AddSamiHybridMatching : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MatchCached",
                table: "SamiNavigationEvents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "MatchMethod",
                table: "SamiNavigationEvents",
                type: "character varying(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SamiIntentEmbeddings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IntentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TextHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Text = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Source = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    ModelId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Dimension = table.Column<int>(type: "integer", nullable: false),
                    Vector = table.Column<byte[]>(type: "bytea", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SamiIntentEmbeddings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SamiResolvedWordings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TextHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    IntentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Method = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Score = table.Column<double>(type: "double precision", nullable: false),
                    Hits = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SamiResolvedWordings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SamiIntentEmbeddings_IntentId_TextHash_ModelId",
                table: "SamiIntentEmbeddings",
                columns: new[] { "IntentId", "TextHash", "ModelId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SamiIntentEmbeddings_ModelId",
                table: "SamiIntentEmbeddings",
                column: "ModelId");

            migrationBuilder.CreateIndex(
                name: "IX_SamiResolvedWordings_TextHash",
                table: "SamiResolvedWordings",
                column: "TextHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SamiResolvedWordings_Status_Hits",
                table: "SamiResolvedWordings",
                columns: new[] { "Status", "Hits" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SamiIntentEmbeddings");

            migrationBuilder.DropTable(
                name: "SamiResolvedWordings");

            migrationBuilder.DropColumn(
                name: "MatchCached",
                table: "SamiNavigationEvents");

            migrationBuilder.DropColumn(
                name: "MatchMethod",
                table: "SamiNavigationEvents");
        }
    }
}
