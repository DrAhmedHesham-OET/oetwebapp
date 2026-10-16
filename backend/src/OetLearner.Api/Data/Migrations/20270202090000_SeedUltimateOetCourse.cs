using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course (owner developer brief, 15 Oct 2026, Appendix A adds Pharmacy): one flagship package, five profession SKUs, GBP 220
/// once, 12 months.
///
/// <list type="bullet">
/// <item>Plans <c>ultimate-medicine</c>, <c>ultimate-nursing</c>, <c>ultimate-physiotherapy</c>,
/// <c>ultimate-allied-health</c>: ProductCategory <c>full_course</c> (Full Course content, profession-isolated
/// scope, Sami by package), 365 access days, 3 personal Writing reviews + 1 private Speaking session as the normal
/// subscription counters, TutorBook bundled, no gifted credits (Listening, Reading, Writing and Speaking are
/// unlimited by plan, see <c>UltimateCoursePolicy</c>).</item>
/// <item>The brief's launch requirement forbids selling the card before the advertised Super Chatbot and priority
/// handling are functional and the full UAT pass is done. The rows are therefore inserted <b>hidden</b>
/// (<c>IsVisible = false</c>): the storefront does not list them and a quote for them is refused. Going live is one
/// switch per plan in Admin &gt; Billing &gt; Pricing (visible + Active).</item>
/// </list>
///
/// <para>
/// Same method as <c>20260824090000_SeedListeningRecallsPlan</c>: it writes exactly what
/// <c>Oet2026CatalogSeeder</c> would write (BillingPlan Id <c>plan_{code}</c>, BillingPlanVersion Id
/// <c>planv_{code}_v1</c>, version 1 active), because the seeder is disabled in production. Idempotent: each row is
/// guarded by WHERE NOT EXISTS, so a re-run, or a plan an admin already created under the same code, is never
/// touched. The public copy lives in <c>lib/catalog-website-packages.ts</c>; edit it later in the admin editor.
/// No schema change. Postgres-only SQL.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270202090000_SeedUltimateOetCourse")]
public partial class SeedUltimateOetCourse : Migration
{
    private const string Description =
        "Computer-Based Exams Only. Your complete A-Z OET course, unlimited website assessments and personalised premium support - all in one package.";

    // Full Course modules + TutorBook + study plans. Mocks are never granted by a plan (PlanModulePolicy).
    private const string Modules =
        "[\"Listening\",\"Reading\",\"Writing\",\"Speaking\",\"MaterialsLibrary\",\"VideoLibrary\",\"TutorBook\"," +
        "\"AudioScripts\",\"Updates\",\"WritingAssessments\",\"SpeakingSession\",\"AiPractice\",\"Recalls\"," +
        "\"AiCompanion\",\"StudyPlan\",\"Addons\"]";

    private static readonly (string Code, string Name, string Profession, int DisplayOrder)[] Skus =
    {
        ("ultimate-medicine", "Ultimate OET Course - Medicine", "medicine", 10),
        ("ultimate-nursing", "Ultimate OET Course - Nursing", "nursing", 20),
        ("ultimate-physiotherapy", "Ultimate OET Course - Physiotherapy", "physiotherapy", 30),
        ("ultimate-allied-health", "Ultimate OET Course - Modified Allied Health Profession", "allied_health", 40),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var (code, name, profession, displayOrder) in Skus)
        {
            var planId = Sql("plan_" + code);
            var versionId = Sql("planv_" + code + "_v1");
            var c = Sql(code);
            var n = Sql(name);
            var d = Sql(Description);
            var p = Sql(profession);
            var m = Sql(Modules);

            // Status 1 = BillingPlanStatus.Active, IsVisible = false (hidden until the UAT pass), IsDraft = false.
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
    '{{planId}}', '{{c}}', '{{n}}', '{{d}}', 220, NULL, 'GBP', 'one_time',
    12, 365, false, false, false, 0,
    {{displayOrder}}, 0, 'one_per_lifetime', '[]',
    '{}', '{{m}}', '{{versionId}}', '{{versionId}}',
    0, 1, 'full_course', '{{p}}', true,
    true, true, false,
    3, 1, 0, true,
    false, false, true, 'automatic_web', NULL,
    now(), now()
WHERE NOT EXISTS (SELECT 1 FROM "BillingPlans" WHERE "Code" = '{{c}}' OR "Id" = '{{planId}}');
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
    '{{versionId}}', '{{planId}}', 1, '{{c}}', '{{n}}', '{{d}}', 220, NULL,
    'GBP', 'one_time', 12, 365, false, false,
    false, 0, {{displayOrder}}, 0, '[]',
    '{}', '{{m}}', 1, 'full_course', '{{p}}',
    true, true, true,
    false, 3, 1,
    0, true, false, false,
    true, 'automatic_web', NULL, 'system:oet-2026-catalog', 'OET 2026 Catalog Seeder',
    now()
WHERE NOT EXISTS (SELECT 1 FROM "BillingPlanVersions" WHERE "Id" = '{{versionId}}');
""");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Deliberately not reversed: removing a plan a learner may already own would orphan their subscription.
        // Hide it in Admin > Billing > Pricing instead.
    }

    private static string Sql(string value) => value.Replace("'", "''");
}
