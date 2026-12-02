using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// AI Command Centre cost ledger (owner cost brief, 2 Dec 2026): one nullable text column that holds the per-call detail as JSON
    /// (operation, reviewer role, cache tokens, billing account label, funding source, outcome, failure reason, fallback flag,
    /// correlation id). Additive and nullable: existing rows keep null and every reader treats null as "not recorded".
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270321090000_AiccLedgerDetailJson")]
    public partial class AiccLedgerDetailJson : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DetailJson",
                table: "AiccLedgerEntries",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DetailJson",
                table: "AiccLedgerEntries");
        }
    }
}
