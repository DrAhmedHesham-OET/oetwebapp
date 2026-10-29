using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner decision 30 Oct 2026 (final v4 PDF, "Physiotherapy Classic Full Course 80 to 100"): the Classic Full Physiotherapy OET Course
/// (<c>full-physiotherapy</c>) is GBP 100. Only that plan's price moves (a new immutable plan version becomes the active one);
/// existing subscriptions keep what they paid. Idempotent: it only acts while the plan is still GBP 80 or 75.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270227100000_PhysiotherapyClassicPrice100")]
public partial class PhysiotherapyClassicPrice100 : Migration
{
    private const string VersionColumns =
        "\"Id\", \"PlanId\", \"VersionNumber\", \"Code\", \"Name\", \"Description\", \"Price\", \"Currency\", \"Interval\", " +
        "\"DurationMonths\", \"IsVisible\", \"IsRenewable\", \"TrialDays\", \"DisplayOrder\", \"IncludedCredits\", " +
        "\"IncludedSubtestsJson\", \"EntitlementsJson\", \"Status\", \"ArchivedAt\", \"CreatedByAdminId\", " +
        "\"CreatedByAdminName\", \"CreatedAt\", \"OriginalPriceGbp\", \"AccessDurationDays\", \"WritingAddonsEnabled\", " +
        "\"SpeakingAddonsEnabled\", \"SpeakingPracticeAccessEnabled\", \"TutorBookDiscountEnabled\", \"Profession\", " +
        "\"ProductCategory\", \"DashboardModulesJson\", \"BundledWritingAssessments\", \"BundledSpeakingSessions\", " +
        "\"BundledAiCredits\", \"BundledTutorBook\", \"BundledBasicEnglish\", \"IsDraft\", \"ExtensionAllowed\", " +
        "\"RecallUpdatesEnabled\", \"DeliveryMethod\", \"TelegramInviteUrl\", \"DeliveryInstructions\", \"ContentOverridesJson\", " +
        "\"WebsiteWritingAssessments\", \"WebsiteSpeakingCards\", \"WebsiteListeningExams\", \"WebsiteReadingExams\"";

    private const string VersionSelect =
        "'plan-version-' || md5(random()::text || clock_timestamp()::text || bp.\"Id\"), bp.\"Id\", v_latest + 1, bp.\"Code\", " +
        "bp.\"Name\", bp.\"Description\", bp.\"Price\", bp.\"Currency\", bp.\"Interval\", bp.\"DurationMonths\", bp.\"IsVisible\", " +
        "bp.\"IsRenewable\", bp.\"TrialDays\", bp.\"DisplayOrder\", bp.\"IncludedCredits\", bp.\"IncludedSubtestsJson\", " +
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: owner Physiotherapy Classic GBP 100', " +
        "v_now, bp.\"OriginalPriceGbp\", bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", bp.\"BundledAiCredits\", " +
        "bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", " +
        "bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", " +
        "bp.\"WebsiteWritingAssessments\", bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
BEGIN
    SELECT * INTO v_plan FROM "BillingPlans" WHERE "Code" = 'full-physiotherapy' AND "Price" IN (75, 80);
    IF NOT FOUND THEN
        RETURN;
    END IF;

    UPDATE "BillingPlans" SET "Price" = 100, "UpdatedAt" = v_now WHERE "Id" = v_plan."Id";

    SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";
    IF v_latest > 0 THEN
        INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
        SELECT {{VersionSelect}}
        FROM "BillingPlans" bp
        WHERE bp."Id" = v_plan."Id"
        RETURNING "Id" INTO v_version_id;

        UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id WHERE "Id" = v_plan."Id";
    END IF;

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
        v_now, 'system', NULL, 'System', 'PhysiotherapyClassicPrice100', 'BillingPlan', v_plan."Id",
        json_build_object('code', v_plan."Code", 'priceBefore', v_plan."Price", 'priceAfter', 100, 'newVersionId', v_version_id,
                          'rule', 'owner-2026-10-30-physiotherapy-classic-100')::text);
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A price is not reversed by a rollback; change it in Admin > Billing > Pricing if ever needed.
    }
}
