using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final launch brief of the one-time Free Practice Trial (owner directive of 9 Dec 2026): an optional wallet expiry, and per-attempt cost
/// columns for the optional spend caps and the cost dashboard. Additive only: one nullable column on <c>FreeTrialAccounts</c> and four on
/// <c>FreeTrialReservations</c> that default to 0 / not set. No existing wallet, balance, ledger row, policy or paid record is changed, and the
/// trial stays off (<c>free_trial.master_enabled</c> defaults to OFF), so an older API instance running during the rollout is unaffected.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270401090000_FreeTrialLimitsAndCosts")]
public partial class FreeTrialLimitsAndCosts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ExpiresAt",
            table: "FreeTrialAccounts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "EstimatedCostUsd",
            table: "FreeTrialReservations",
            type: "numeric",
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "CountedCostUsd",
            table: "FreeTrialReservations",
            type: "numeric",
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "ActualCostUsd",
            table: "FreeTrialReservations",
            type: "numeric",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CostReconciledAt",
            table: "FreeTrialReservations",
            type: "timestamp with time zone",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "CostReconciledAt", table: "FreeTrialReservations");
        migrationBuilder.DropColumn(name: "ActualCostUsd", table: "FreeTrialReservations");
        migrationBuilder.DropColumn(name: "CountedCostUsd", table: "FreeTrialReservations");
        migrationBuilder.DropColumn(name: "EstimatedCostUsd", table: "FreeTrialReservations");
        migrationBuilder.DropColumn(name: "ExpiresAt", table: "FreeTrialAccounts");
    }
}
