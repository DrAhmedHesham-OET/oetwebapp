using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Admin control of the one-time Free Practice Trial (owner handover of 8 Dec 2026, "600 Free Credits - Full Admin Control"). Additive only: three
/// new tables (policy versions, email overrides, durable device links) and three new columns on <c>FreeTrialAccounts</c> that default to
/// "not set". Nothing in billing, credits, entitlements, the weekly Free Practice Campaign or an existing trial wallet is changed, and the trial
/// stays off (<c>free_trial.master_enabled</c> defaults to OFF), so an older API instance running during the rollout is unaffected.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270330090000_FreeTrialAdminControl")]
public partial class FreeTrialAdminControl : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "GrantSource",
            table: "FreeTrialAccounts",
            type: "character varying(24)",
            maxLength: 24,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PolicyVersion",
            table: "FreeTrialAccounts",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "DeviceCleared",
            table: "FreeTrialAccounts",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "FreeTrialPolicyVersions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                PolicyJson = table.Column<string>(type: "text", nullable: false),
                Preset = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                CountsJson = table.Column<string>(type: "text", nullable: true),
                Reason = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialPolicyVersions", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialOverrides",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                EmailKey = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Action = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Note = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialOverrides", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FreeTrialDeviceLinks",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Claim = table.Column<bool>(type: "boolean", nullable: false),
                FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SeenCount = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_FreeTrialDeviceLinks", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_FreeTrialPolicyVersions_Version", table: "FreeTrialPolicyVersions", column: "Version", unique: true);

        migrationBuilder.CreateIndex(name: "IX_FreeTrialOverrides_EmailKey", table: "FreeTrialOverrides", column: "EmailKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialOverrides_UserId", table: "FreeTrialOverrides", column: "UserId");

        migrationBuilder.CreateIndex(name: "IX_FreeTrialDeviceLinks_UserId_Kind_Hash", table: "FreeTrialDeviceLinks", columns: new[] { "UserId", "Kind", "Hash" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_FreeTrialDeviceLinks_Kind_Hash", table: "FreeTrialDeviceLinks", columns: new[] { "Kind", "Hash" });
        migrationBuilder.CreateIndex(name: "IX_FreeTrialDeviceLinks_LastSeenAt", table: "FreeTrialDeviceLinks", column: "LastSeenAt");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreeTrialDeviceLinks");
        migrationBuilder.DropTable(name: "FreeTrialOverrides");
        migrationBuilder.DropTable(name: "FreeTrialPolicyVersions");
        migrationBuilder.DropColumn(name: "DeviceCleared", table: "FreeTrialAccounts");
        migrationBuilder.DropColumn(name: "PolicyVersion", table: "FreeTrialAccounts");
        migrationBuilder.DropColumn(name: "GrantSource", table: "FreeTrialAccounts");
    }
}
