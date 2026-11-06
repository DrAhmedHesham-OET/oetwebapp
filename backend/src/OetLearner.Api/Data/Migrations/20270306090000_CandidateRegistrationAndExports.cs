using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner brief 6 Nov 2026 (registration, first-time Welcome, candidate database). Adds the E.164 mobile, the two separate marketing
/// choices, the registration method and the Welcome and booking state to the signup profile, and the saved-views table. Every new
/// column is nullable or false, and no existing row is rewritten: legacy accounts keep every value and never become Welcome-eligible
/// or marketing-consented.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270306090000_CandidateRegistrationAndExports")]
public partial class CandidateRegistrationAndExports : Migration
{
    private const string Profiles = "LearnerRegistrationProfiles";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "MobileE164", table: Profiles, type: "character varying(20)", maxLength: 20, nullable: true);
        migrationBuilder.AddColumn<string>(name: "MobileCountryIso", table: Profiles, type: "character varying(2)", maxLength: 2, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "MarketingEmailOptIn", table: Profiles, type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>(name: "MarketingWhatsAppOptIn", table: Profiles, type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "MarketingConsentAt", table: Profiles, type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(name: "MarketingConsentSource", table: Profiles, type: "character varying(32)", maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<string>(name: "RegistrationMethod", table: Profiles, type: "character varying(16)", maxLength: 16, nullable: true);
        migrationBuilder.AddColumn<bool>(name: "WelcomeEligible", table: Profiles, type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "WelcomeCompletedAt", table: Profiles, type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "WelcomeDismissedAt", table: Profiles, type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<string>(name: "ExamBookingStatus", table: Profiles, type: "character varying(16)", maxLength: 16, nullable: true);

        migrationBuilder.CreateTable(
            name: "CandidateSavedViews",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                FiltersJson = table.Column<string>(type: "text", nullable: false),
                ColumnsJson = table.Column<string>(type: "text", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CandidateSavedViews", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CandidateSavedViews_Name",
            table: "CandidateSavedViews",
            column: "Name",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "CandidateSavedViews");

        migrationBuilder.DropColumn(name: "MobileE164", table: Profiles);
        migrationBuilder.DropColumn(name: "MobileCountryIso", table: Profiles);
        migrationBuilder.DropColumn(name: "MarketingEmailOptIn", table: Profiles);
        migrationBuilder.DropColumn(name: "MarketingWhatsAppOptIn", table: Profiles);
        migrationBuilder.DropColumn(name: "MarketingConsentAt", table: Profiles);
        migrationBuilder.DropColumn(name: "MarketingConsentSource", table: Profiles);
        migrationBuilder.DropColumn(name: "RegistrationMethod", table: Profiles);
        migrationBuilder.DropColumn(name: "WelcomeEligible", table: Profiles);
        migrationBuilder.DropColumn(name: "WelcomeCompletedAt", table: Profiles);
        migrationBuilder.DropColumn(name: "WelcomeDismissedAt", table: Profiles);
        migrationBuilder.DropColumn(name: "ExamBookingStatus", table: Profiles);
    }
}
