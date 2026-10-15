using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Credit-grant kind, expiry and renewal (hand-authored, purely additive; owner directive 2026-10-15).
    ///
    /// <para>
    /// <c>Kind</c> separates spendable paid-API credit (e.g. the $200 monthly Anthropic API credit) from the
    /// separate Cloud Session Credits (e.g. $250), so the dashboard never mixes the two balances. It defaults to
    /// <c>api_credit</c> so every existing row keeps its current meaning. <c>ExpiresAt</c> and <c>RenewalMonths</c>
    /// describe a recurring allocation; both are nullable, so an existing row reads as a one-off grant with no
    /// known expiry (shown as "Unknown", never invented).
    /// </para>
    ///
    /// <para>
    /// The lookup index gains <c>Kind</c> (provider+kind+start) so the guard and the dashboard can select API
    /// credits without scanning Session Credits. No backfill, no data change.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270203090000_ExtendAiCreditGrantsKindExpiry")]
    public partial class ExtendAiCreditGrantsKindExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "AiCreditGrants",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "api_credit");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "AiCreditGrants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RenewalMonths",
                table: "AiCreditGrants",
                type: "integer",
                nullable: true);

            migrationBuilder.DropIndex(
                name: "IX_AiCreditGrants_ProviderCode_StartsAt",
                table: "AiCreditGrants");

            migrationBuilder.CreateIndex(
                name: "IX_AiCreditGrants_ProviderCode_Kind_StartsAt",
                table: "AiCreditGrants",
                columns: new[] { "ProviderCode", "Kind", "StartsAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiCreditGrants_ProviderCode_Kind_StartsAt",
                table: "AiCreditGrants");

            migrationBuilder.CreateIndex(
                name: "IX_AiCreditGrants_ProviderCode_StartsAt",
                table: "AiCreditGrants",
                columns: new[] { "ProviderCode", "StartsAt" });

            migrationBuilder.DropColumn(name: "RenewalMonths", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "ExpiresAt", table: "AiCreditGrants");
            migrationBuilder.DropColumn(name: "Kind", table: "AiCreditGrants");
        }
    }
}
