using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner spec "Advertising sales funnel &amp; payment conversion upgrade" v1.2 (1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md).
/// Three new tables (admin payment alert log, guest checkout email codes, Ads Landing Page Manager settings) and nullable /
/// defaulted columns: order source, attribution and display currency on quotes; payable amount and exchange rate on
/// payments and manual receipts; the account-setup flag on registration profiles. No existing value changes.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270320090000_AdsFunnel")]
public partial class AdsFunnel : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AdminPaymentAlerts",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DedupeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                EventKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                QuoteId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ManualPaymentRequestId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PaymentTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                Recipient = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Body = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                RequestedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table => table.PrimaryKey("PK_AdminPaymentAlerts", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_AdminPaymentAlerts_CreatedAt", table: "AdminPaymentAlerts", column: "CreatedAt");
        migrationBuilder.CreateIndex(name: "IX_AdminPaymentAlerts_DedupeKey", table: "AdminPaymentAlerts", column: "DedupeKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AdminPaymentAlerts_QuoteId", table: "AdminPaymentAlerts", column: "QuoteId");
        migrationBuilder.CreateIndex(name: "IX_AdminPaymentAlerts_Status_NextAttemptAt", table: "AdminPaymentAlerts", columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateTable(
            name: "GuestCheckoutChallenges",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                EmailNormalized = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CodeHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                SendCount = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ContextJson = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_GuestCheckoutChallenges", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_GuestCheckoutChallenges_EmailNormalized_CreatedAt",
            table: "GuestCheckoutChallenges",
            columns: new[] { "EmailNormalized", "CreatedAt" });

        migrationBuilder.CreateTable(
            name: "AdsLandingSettings",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                CurrencyMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ConfigJson = table.Column<string>(type: "text", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
            },
            constraints: table => table.PrimaryKey("PK_AdsLandingSettings", x => x.Id));

        migrationBuilder.AddColumn<string>(name: "Source", table: "BillingQuotes", type: "character varying(32)", maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<string>(name: "AttributionJson", table: "BillingQuotes", type: "character varying(4096)", maxLength: 4096, nullable: true);
        migrationBuilder.AddColumn<string>(name: "DisplayCurrency", table: "BillingQuotes", type: "character varying(8)", maxLength: 8, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "DisplayTotalAmount", table: "BillingQuotes", type: "numeric", nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "DisplayFxRate", table: "BillingQuotes", type: "numeric", nullable: true);
        migrationBuilder.AddColumn<bool>(name: "ActivationHeldForSetup", table: "BillingQuotes", type: "boolean", nullable: false, defaultValue: false);

        migrationBuilder.AddColumn<decimal>(name: "PayableAmount", table: "PaymentTransactions", type: "numeric", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayableCurrency", table: "PaymentTransactions", type: "character varying(8)", maxLength: 8, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "FxRate", table: "PaymentTransactions", type: "numeric", nullable: true);

        migrationBuilder.AddColumn<decimal>(name: "PayableAmount", table: "ManualPaymentRequests", type: "numeric", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayableCurrency", table: "ManualPaymentRequests", type: "character varying(8)", maxLength: 8, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "FxRate", table: "ManualPaymentRequests", type: "numeric", nullable: true);

        migrationBuilder.AddColumn<bool>(name: "AccountSetupPending", table: "LearnerRegistrationProfiles", type: "boolean", nullable: false, defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "AccountSetupPending", table: "LearnerRegistrationProfiles");
        migrationBuilder.DropColumn(name: "FxRate", table: "ManualPaymentRequests");
        migrationBuilder.DropColumn(name: "PayableCurrency", table: "ManualPaymentRequests");
        migrationBuilder.DropColumn(name: "PayableAmount", table: "ManualPaymentRequests");
        migrationBuilder.DropColumn(name: "FxRate", table: "PaymentTransactions");
        migrationBuilder.DropColumn(name: "PayableCurrency", table: "PaymentTransactions");
        migrationBuilder.DropColumn(name: "PayableAmount", table: "PaymentTransactions");
        migrationBuilder.DropColumn(name: "ActivationHeldForSetup", table: "BillingQuotes");
        migrationBuilder.DropColumn(name: "DisplayFxRate", table: "BillingQuotes");
        migrationBuilder.DropColumn(name: "DisplayTotalAmount", table: "BillingQuotes");
        migrationBuilder.DropColumn(name: "DisplayCurrency", table: "BillingQuotes");
        migrationBuilder.DropColumn(name: "AttributionJson", table: "BillingQuotes");
        migrationBuilder.DropColumn(name: "Source", table: "BillingQuotes");
        migrationBuilder.DropTable(name: "AdsLandingSettings");
        migrationBuilder.DropTable(name: "GuestCheckoutChallenges");
        migrationBuilder.DropTable(name: "AdminPaymentAlerts");
    }
}
