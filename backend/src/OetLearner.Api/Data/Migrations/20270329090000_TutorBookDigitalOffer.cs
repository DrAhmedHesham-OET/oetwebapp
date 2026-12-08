using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Tutor Book "Digital edition coming soon" offer (owner brief v1.2, 8 Dec 2026, section 05). Additive only: one nullable column on
/// BillingQuotes (the offer an order came from) and one new, empty table of locked future digital-access entitlements, one per
/// learner. No existing order, subscription, price or access changes, so an older API instance running during the rollout is unaffected.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270329090000_TutorBookDigitalOffer")]
public partial class TutorBookDigitalOffer : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OfferCode",
            table: "BillingQuotes",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "TutorBookDigitalReservations",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                QuoteId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SubscriptionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PlanCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                OfferCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AmountPaid = table.Column<decimal>(type: "numeric", nullable: false),
                Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TutorBookDigitalReservations", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TutorBookDigitalReservations_UserId",
            table: "TutorBookDigitalReservations",
            column: "UserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TutorBookDigitalReservations_QuoteId",
            table: "TutorBookDigitalReservations",
            column: "QuoteId");

        migrationBuilder.CreateIndex(
            name: "IX_TutorBookDigitalReservations_CreatedAt",
            table: "TutorBookDigitalReservations",
            column: "CreatedAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "TutorBookDigitalReservations");
        migrationBuilder.DropColumn(name: "OfferCode", table: "BillingQuotes");
    }
}
