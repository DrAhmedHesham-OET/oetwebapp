using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final Master brief (owner, 30 Oct 2026): the owner delivers the TutorBook by hand until it is integrated, and must be able to
/// mark each entitled buyer's book as owed or delivered. Two nullable columns on <c>Subscriptions</c>: when it was delivered and by
/// which admin. Nothing is backfilled: every existing TutorBook holder starts as "owed" until the owner marks it delivered.
/// In-app TutorBook access is unchanged and never waits on this marker.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270228110000_SubscriptionTutorBookDelivery")]
public partial class SubscriptionTutorBookDelivery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "TutorBookDeliveredAt",
            table: "Subscriptions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TutorBookDeliveredBy",
            table: "Subscriptions",
            type: "character varying(128)",
            maxLength: 128,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "TutorBookDeliveredAt",
            table: "Subscriptions");

        migrationBuilder.DropColumn(
            name: "TutorBookDeliveredBy",
            table: "Subscriptions");
    }
}
