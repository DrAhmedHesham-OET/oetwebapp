using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Automated Daily AI Cost &amp; Usage Report (hand-authored, purely additive; owner directive 2026-10-15).
    ///
    /// <para>
    /// Three new tables: the singleton settings row (enabled, Cairo send hour, recipients), one run row per
    /// generated report (period, status, trigger, stored PDF/CSV, summary and alerts) and one delivery row per
    /// recipient so both owner addresses are logged independently. No backfill, no change to any existing object.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270203092000_AddAiCostReportTables")]
    public partial class AddAiCostReportTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AiCostReportSettings",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    SendHourCairo = table.Column<int>(type: "integer", nullable: false),
                    RecipientsJson = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiCostReportSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiCostReportRuns",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PeriodStart = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PeriodEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PeriodLabel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DataFreshnessAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Trigger = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RequestedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Pdf = table.Column<byte[]>(type: "bytea", nullable: true),
                    Csv = table.Column<byte[]>(type: "bytea", nullable: true),
                    SummaryJson = table.Column<string>(type: "text", nullable: true),
                    AlertsJson = table.Column<string>(type: "text", nullable: true),
                    Error = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiCostReportRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiCostReportDeliveries",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReportRunId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Recipient = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    MessageId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    AttemptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiCostReportDeliveries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiCostReportRuns_PeriodStart",
                table: "AiCostReportRuns",
                column: "PeriodStart");

            migrationBuilder.CreateIndex(
                name: "IX_AiCostReportDeliveries_ReportRunId",
                table: "AiCostReportDeliveries",
                column: "ReportRunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AiCostReportDeliveries");
            migrationBuilder.DropTable(name: "AiCostReportRuns");
            migrationBuilder.DropTable(name: "AiCostReportSettings");
        }
    }
}
