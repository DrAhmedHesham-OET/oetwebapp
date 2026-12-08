using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// One-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026). Additive only: six new tables, all empty. Nothing in the
/// weekly Free Practice Campaign, billing, credits or entitlements is touched, and the trial stays off until an admin switches
/// <c>free_trial.mode</c> to <c>one_time</c>, so an older API instance running during the rollout is unaffected.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270328090000_FreeTrialOneTime")]
public partial class FreeTrialOneTime : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FreeTrialAccounts",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                ReasonCodes = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                Allocated = table.Column<int>(type: "integer", nullable: false),
                Balance = table.Column<int>(type: "integer", nullable: false),
                Reserved = table.Column<int>(type: "integer", nullable: false),
                Spent = table.Column<int>(type: "integer", nullable: false),
                RefundCount = table.Column<int>(type: "integer", nullable: false),
                GrantedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EmailHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DeviceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                FingerprintHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CountryCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                EvidenceJson = table.Column<string>(type: "text", nullable: true),
                ReviewedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ReviewedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReviewNote = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreeTrialAccounts", x => x.Id);
                table.CheckConstraint("CK_FreeTrialAccounts_NonNegative", "\"Balance\" >= 0 AND \"Reserved\" >= 0 AND \"Spent\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "FreeTrialLedgerEntries",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Units = table.Column<int>(type: "integer", nullable: false),
                BalanceAfter = table.Column<int>(type: "integer", nullable: false),
                ReservationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                AttemptKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                ContentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                IdempotencyKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ActorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ActorName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialLedgerEntries", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialReservations",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AttemptKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ContentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Units = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ActiveUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SettledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RefundedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                OutcomeReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialReservations", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialContentItems",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ProfessionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ContentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                Active = table.Column<bool>(type: "boolean", nullable: false),
                QualityApproved = table.Column<bool>(type: "boolean", nullable: false),
                ApprovedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ApprovedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialContentItems", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialAccountLinks",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LinkedUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Note = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialAccountLinks", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialEvents",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Detail = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DeviceHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialEvents", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_UserId", table: "FreeTrialAccounts", column: "UserId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_Status_CreatedAt", table: "FreeTrialAccounts", columns: new[] { "Status", "CreatedAt" });
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_EmailHash", table: "FreeTrialAccounts", column: "EmailHash");
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_IpHash", table: "FreeTrialAccounts", column: "IpHash");
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_DeviceHash", table: "FreeTrialAccounts", column: "DeviceHash");
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccounts_FingerprintHash", table: "FreeTrialAccounts", column: "FingerprintHash");

        migrationBuilder.CreateIndex(name: "IX_FreeTrialLedgerEntries_IdempotencyKey", table: "FreeTrialLedgerEntries", column: "IdempotencyKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialLedgerEntries_UserId_CreatedAt", table: "FreeTrialLedgerEntries", columns: new[] { "UserId", "CreatedAt" });
        migrationBuilder.CreateIndex(name: "IX_FreeTrialLedgerEntries_Kind_CreatedAt", table: "FreeTrialLedgerEntries", columns: new[] { "Kind", "CreatedAt" });

        migrationBuilder.CreateIndex(name: "IX_FreeTrialReservations_AttemptKey", table: "FreeTrialReservations", column: "AttemptKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialReservations_UserId_Status", table: "FreeTrialReservations", columns: new[] { "UserId", "Status" });
        migrationBuilder.CreateIndex(name: "IX_FreeTrialReservations_Status_CreatedAt", table: "FreeTrialReservations", columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(name: "IX_FreeTrialContentItems_Skill_ProfessionId_ContentId", table: "FreeTrialContentItems", columns: new[] { "Skill", "ProfessionId", "ContentId" }, unique: true);

        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccountLinks_UserId_LinkedUserId", table: "FreeTrialAccountLinks", columns: new[] { "UserId", "LinkedUserId" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialAccountLinks_LinkedUserId", table: "FreeTrialAccountLinks", column: "LinkedUserId");

        migrationBuilder.CreateIndex(name: "IX_FreeTrialEvents_Kind_CreatedAt", table: "FreeTrialEvents", columns: new[] { "Kind", "CreatedAt" });
        migrationBuilder.CreateIndex(name: "IX_FreeTrialEvents_UserId_CreatedAt", table: "FreeTrialEvents", columns: new[] { "UserId", "CreatedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreeTrialEvents");
        migrationBuilder.DropTable(name: "FreeTrialAccountLinks");
        migrationBuilder.DropTable(name: "FreeTrialContentItems");
        migrationBuilder.DropTable(name: "FreeTrialReservations");
        migrationBuilder.DropTable(name: "FreeTrialLedgerEntries");
        migrationBuilder.DropTable(name: "FreeTrialAccounts");
    }
}
