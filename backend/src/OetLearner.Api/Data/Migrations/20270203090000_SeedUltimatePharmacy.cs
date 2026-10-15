using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course Appendix A (owner, 15 Oct 2026): the missing Pharmacy SKU. Same entitlements as the four
/// approved packages (GBP 220, 12 months, <c>full_course</c> category so profession scope resolves to the Full Pharmacy
/// OET Course content, 3 personal Writing reviews, 1 private Speaking session, TutorBook, no gifted credits,
/// unlimited by plan code via <c>UltimateCoursePolicy</c>). The four existing plans are not touched.
/// Inserted VISIBLE: the owner has already activated the family. Hide it in Admin > Billing > Pricing if needed.
/// Idempotent (WHERE NOT EXISTS); no schema change; Postgres-only SQL.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270203090000_SeedUltimatePharmacy")]
public partial class SeedUltimatePharmacy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        const string description = "Computer-Based Exams Only. The complete A-Z Pharmacy OET preparation experience.";
        const string modules =
            "[\"Listening\",\"Reading\",\"Writing\",\"Speaking\",\"MaterialsLibrary\",\"VideoLibrary\",\"TutorBook\"," +
            "\"AudioScripts\",\"Updates\",\"WritingAssessments\",\"SpeakingSession\",\"AiPractice\",\"Recalls\"," +
            "\"AiCompanion\",\"StudyPlan\",\"Addons\"]";

        migrationBuilder.Sql($$"""
INSERT INTO "BillingPlans" (
    "Id", "Code", "Name", "Description", "Price", "OriginalPriceGbp", "Currency", "Interval",
    "DurationMonths", "AccessDurationDays", "IsVisible", "IsRenewable", "IsDraft", "TrialDays",
    "DisplayOrder", "IncludedCredits", "DiagnosticMockEntitlement", "IncludedSubtestsJson",
    "EntitlementsJson", "DashboardModulesJson", "ActiveVersionId", "LatestVersionId",
    "ActiveSubscribers", "Status", "ProductCategory", "Profession", "WritingAddonsEnabled",
    "SpeakingAddonsEnabled", "SpeakingPracticeAccessEnabled", "TutorBookDiscountEnabled",
    "BundledWritingAssessments", "BundledSpeakingSessions", "BundledAiCredits", "BundledTutorBook",
    "BundledBasicEnglish", "ExtensionAllowed", "RecallUpdatesEnabled", "DeliveryMethod", "ArchivedAt",
    "CreatedAt", "UpdatedAt"
)
SELECT
    'plan_ultimate-pharmacy', 'ultimate-pharmacy', 'Ultimate OET Course - Pharmacy', '{{description}}', 220, NULL, 'GBP', 'one_time',
    12, 365, true, false, false, 0,
    25, 0, 'one_per_lifetime', '[]',
    '{}', '{{modules}}', 'planv_ultimate-pharmacy_v1', 'planv_ultimate-pharmacy_v1',
    0, 1, 'full_course', 'pharmacy', true,
    true, true, false,
    3, 1, 0, true,
    false, false, true, 'automatic_web', NULL,
    now(), now()
WHERE NOT EXISTS (SELECT 1 FROM "BillingPlans" WHERE "Code" = 'ultimate-pharmacy' OR "Id" = 'plan_ultimate-pharmacy');
""");

        migrationBuilder.Sql($$"""
INSERT INTO "BillingPlanVersions" (
    "Id", "PlanId", "VersionNumber", "Code", "Name", "Description", "Price", "OriginalPriceGbp",
    "Currency", "Interval", "DurationMonths", "AccessDurationDays", "IsVisible", "IsRenewable",
    "IsDraft", "TrialDays", "DisplayOrder", "IncludedCredits", "IncludedSubtestsJson",
    "EntitlementsJson", "DashboardModulesJson", "Status", "ProductCategory", "Profession",
    "WritingAddonsEnabled", "SpeakingAddonsEnabled", "SpeakingPracticeAccessEnabled",
    "TutorBookDiscountEnabled", "BundledWritingAssessments", "BundledSpeakingSessions",
    "BundledAiCredits", "BundledTutorBook", "BundledBasicEnglish", "ExtensionAllowed",
    "RecallUpdatesEnabled", "DeliveryMethod", "ArchivedAt", "CreatedByAdminId", "CreatedByAdminName",
    "CreatedAt"
)
SELECT
    'planv_ultimate-pharmacy_v1', 'plan_ultimate-pharmacy', 1, 'ultimate-pharmacy', 'Ultimate OET Course - Pharmacy', '{{description}}', 220, NULL,
    'GBP', 'one_time', 12, 365, true, false,
    false, 0, 25, 0, '[]',
    '{}', '{{modules}}', 1, 'full_course', 'pharmacy',
    true, true, true,
    false, 3, 1,
    0, true, false, false,
    true, 'automatic_web', NULL, 'system:oet-2026-catalog', 'OET 2026 Catalog Seeder',
    now()
WHERE NOT EXISTS (SELECT 1 FROM "BillingPlanVersions" WHERE "Id" = 'planv_ultimate-pharmacy_v1');
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Not reversed: a learner may already own the plan. Hide it in Admin > Billing > Pricing instead.
    }
}
