using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner handover V4.0 (8 Nov 2026): the reusable Admin &gt; Email Campaigns tool. Three new tables and nothing else: the campaign,
/// one row per approved send round, and the per-person delivery ledger. No existing table is touched.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270309090000_EmailCampaigns")]
public partial class EmailCampaigns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EmailCampaigns",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Preheader = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Headline = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                BodyMarkup = table.Column<string>(type: "text", nullable: false),
                ImageStorageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ImageAltText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                CtaLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                DestinationKind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                DestinationValue = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                CouponId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CouponCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                TermsText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AudienceMode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                SegmentJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                ContentVersion = table.Column<int>(type: "integer", nullable: false),
                IsTemplate = table.Column<bool>(type: "boolean", nullable: false),
                DuplicatedFromId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                LastTestVersion = table.Column<int>(type: "integer", nullable: false),
                LastTestAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastTestTo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                CreatedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByAdminName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailCampaigns", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailCampaignRounds",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ResendScope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                ResendOfRoundId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                RequestedBatchSize = table.Column<int>(type: "integer", nullable: true),
                IntendedCount = table.Column<int>(type: "integer", nullable: false),
                EligibleAtSelection = table.Column<int>(type: "integer", nullable: false),
                PreviouslyTargeted = table.Column<int>(type: "integer", nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ContentVersion = table.Column<int>(type: "integer", nullable: false),
                ContentSnapshotJson = table.Column<string>(type: "text", nullable: false),
                AudienceMode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                SegmentJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                RequestKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ApprovedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ApprovedByAdminName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ScheduledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PausedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailCampaignRounds", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "EmailCampaignRecipients",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CampaignId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RoundId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AccountId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                ClickToken = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ProviderMessageId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ErrorMessage = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DeliveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                BouncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClickedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                UnsubscribedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailCampaignRecipients", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaigns_IsTemplate_UpdatedAt",
            table: "EmailCampaigns",
            columns: new[] { "IsTemplate", "UpdatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRounds_CampaignId_Number",
            table: "EmailCampaignRounds",
            columns: new[] { "CampaignId", "Number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRounds_CampaignId_RequestKey",
            table: "EmailCampaignRounds",
            columns: new[] { "CampaignId", "RequestKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRounds_State_ScheduledAt",
            table: "EmailCampaignRounds",
            columns: new[] { "State", "ScheduledAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_RoundId_NormalizedEmail",
            table: "EmailCampaignRecipients",
            columns: new[] { "RoundId", "NormalizedEmail" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_IdempotencyKey",
            table: "EmailCampaignRecipients",
            column: "IdempotencyKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_ClickToken",
            table: "EmailCampaignRecipients",
            column: "ClickToken",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_CampaignId_NormalizedEmail",
            table: "EmailCampaignRecipients",
            columns: new[] { "CampaignId", "NormalizedEmail" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_RoundId_Status",
            table: "EmailCampaignRecipients",
            columns: new[] { "RoundId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_EmailCampaignRecipients_ProviderMessageId",
            table: "EmailCampaignRecipients",
            column: "ProviderMessageId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "EmailCampaignRecipients");
        migrationBuilder.DropTable(name: "EmailCampaignRounds");
        migrationBuilder.DropTable(name: "EmailCampaigns");
    }
}
