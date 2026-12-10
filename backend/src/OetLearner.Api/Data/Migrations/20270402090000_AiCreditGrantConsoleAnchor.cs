using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Console-confirmed anchor on a credit grant (hand-authored, purely additive; Anthropic credit audit, 10 Dec 2026).
    /// An operator records which Claude Console organization / project / grant a grant belongs to and the balance read in the
    /// Console at a stated instant. All columns are nullable: no backfill, no data change, an existing grant keeps reading as
    /// a ledger estimate until someone records a Console reading.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270402090000_AiCreditGrantConsoleAnchor")]
    public partial class AiCreditGrantConsoleAnchor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "ConsoleOrganization", table: "AiCreditGrants",
                type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ConsoleProject", table: "AiCreditGrants",
                type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ConsoleGrantRef", table: "AiCreditGrants",
                type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "ConsoleBalanceUsd", table: "AiCreditGrants",
                type: "numeric(12,2)", precision: 12, scale: 2, nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ConsoleBalanceAt", table: "AiCreditGrants",
                type: "timestamp with time zone", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ConsoleBalanceAt", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "ConsoleBalanceUsd", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "ConsoleGrantRef", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "ConsoleProject", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "ConsoleOrganization", table: "AiCreditGrants");
        }
    }
}
