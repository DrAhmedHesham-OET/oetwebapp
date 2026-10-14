using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Learner Google Calendar connections for study planning (owner decision G05, 14 Oct 2026):
    /// one row per learner holding an encrypted refresh token and connection status. Additive: a
    /// new table, nothing existing is altered.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270201110000_AddCompanionCalendarConnections")]
    public partial class AddCompanionCalendarConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionCalendarConnections",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CalendarId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ConnectedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Scopes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    RefreshTokenEncrypted = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    ConnectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DisconnectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionCalendarConnections", x => x.UserId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanionCalendarConnections");
        }
    }
}
