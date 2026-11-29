using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// New Nursing Course - G9 (owner implementation brief, 29 Nov 2026; docs/NURSING-COURSE-G9-2026-11-29.md).
/// Hand-authored, additive, idempotent.
///
/// <list type="number">
/// <item><c>Subscriptions.CourseVersion</c> (nullable; null = G8, so no existing candidate changes).</item>
/// <item>The admin-assignable plan <c>full-nursing-g9</c>: hidden (never purchasable), price 0, with the shared
/// videos, materials, Recalls and Basic English modules and no credits, assessments or Tutor Book, plus its first
/// version snapshot. No existing plan, price or entitlement is touched.</item>
/// <item>Two empty video folders (Writing / Speaking, Nursing G9) and the G9 materials folder with its Writing and
/// Speaking sub-folders, restricted to the G9 plan.</item>
/// </list>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270318090000_NursingCourseG9")]
public partial class NursingCourseG9 : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            migrationBuilder.AddColumn<string>(
                name: "CourseVersion", table: "Subscriptions", type: "character varying(8)", maxLength: 8, nullable: true);
            return;
        }

        migrationBuilder.Sql("""ALTER TABLE "Subscriptions" ADD COLUMN IF NOT EXISTS "CourseVersion" character varying(8);""");

        // The row starts as a copy of the current Nursing course, so every column an earlier migration added has a
        // value; everything that defines G9 is then set explicitly. Status 1 = BillingPlanStatus.Active.
        migrationBuilder.Sql("""
INSERT INTO "BillingPlans"
SELECT (jsonb_populate_record(bp,
    jsonb_build_object(
        'Id', 'plan_full-nursing-g9',
        'Code', 'full-nursing-g9',
        'Name', 'New Nursing Course - G9',
        'Description', 'The G9 Nursing course: Listening and Reading video lessons, Nursing course materials, the Basic English Course and Recalls, with new Writing and Speaking sessions added as they are delivered.',
        'Price', 0,
        'OriginalPriceGbp', NULL,
        'Currency', 'GBP',
        'Interval', 'one_time',
        'DurationMonths', 6,
        'AccessDurationDays', 180,
        'DisplayOrder', 900,
        'IsVisible', false,
        'IsRenewable', false,
        'IsDraft', false,
        'TrialDays', 0,
        'Status', 1,
        'ArchivedAt', NULL,
        'ActiveSubscribers', 0,
        'ActiveVersionId', 'planv_full-nursing-g9_v1',
        'LatestVersionId', 'planv_full-nursing-g9_v1',
        'CreatedAt', now(),
        'UpdatedAt', now())
    || jsonb_build_object(
        'ProductCategory', 'full_course',
        'Profession', 'nursing',
        'DashboardModulesJson', '["Listening","Reading","Writing","Speaking","MaterialsLibrary","VideoLibrary","Recalls","BasicEnglish","Addons"]',
        'IncludedSubtestsJson', '[]',
        'EntitlementsJson', '{}',
        'ContentOverridesJson', NULL,
        'IncludedCredits', 0,
        'BundledAiCredits', 0,
        'BundledWritingAssessments', 0,
        'BundledSpeakingSessions', 0,
        'BundledTutorBook', false,
        'BundledBasicEnglish', true,
        'WebsiteWritingAssessments', 0,
        'WebsiteSpeakingCards', 0,
        'WebsiteListeningExams', 0,
        'WebsiteReadingExams', 0,
        'WritingAddonsEnabled', true,
        'SpeakingAddonsEnabled', true,
        'SpeakingPracticeAccessEnabled', true,
        'TutorBookDiscountEnabled', true,
        'ExtensionAllowed', true,
        'RecallUpdatesEnabled', true,
        'DeliveryMethod', 'automatic_web',
        'TelegramInviteUrl', NULL,
        'DeliveryInstructions', NULL))).*
FROM "BillingPlans" AS bp
WHERE NOT EXISTS (SELECT 1 FROM "BillingPlans" WHERE "Code" = 'full-nursing-g9' OR "Id" = 'plan_full-nursing-g9')
ORDER BY (bp."Code" = 'full-nursing') DESC, bp."Code"
LIMIT 1;
""");

        migrationBuilder.Sql("""
INSERT INTO "BillingPlanVersions"
SELECT (jsonb_populate_record(NULL::"BillingPlanVersions",
    to_jsonb(bp) || jsonb_build_object(
        'Id', 'planv_full-nursing-g9_v1',
        'PlanId', bp."Id",
        'VersionNumber', 1,
        'CreatedByAdminId', 'system:nursing-course-g9',
        'CreatedByAdminName', 'System: New Nursing Course - G9',
        'CreatedAt', now()))).*
FROM "BillingPlans" AS bp
WHERE bp."Id" = 'plan_full-nursing-g9'
  AND NOT EXISTS (SELECT 1 FROM "BillingPlanVersions" WHERE "Id" = 'planv_full-nursing-g9_v1');
""");

        // Status 4 = ContentStatus.Published.
        migrationBuilder.Sql("""
INSERT INTO "VideoCategories" ("Id", "Title", "Slug", "Description", "DisplayOrder", "Status", "CreatedAt", "UpdatedAt")
VALUES
    ('vcat_nursing_g9_writing_sessions', 'Writing / Nursing G9 / Sessions', 'writing-nursing-g9-sessions',
     'New Writing sessions for the G9 Nursing course.', 44, 4, now(), now()),
    ('vcat_nursing_g9_speaking_sessions', 'Speaking / Nursing G9 / Sessions', 'speaking-nursing-g9-sessions',
     'New Speaking sessions for the G9 Nursing course.', 45, 4, now(), now())
ON CONFLICT DO NOTHING;
""");

        // AudienceMode 2 = Restricted; the sub-folders inherit it.
        migrationBuilder.Sql("""
INSERT INTO "MaterialFolders" (
    "Id", "ParentFolderId", "Name", "Description", "SubtestCode", "ScopeKind", "ProfessionId",
    "AudienceMode", "SortOrder", "Status", "CreatedBy", "CreatedAt", "UpdatedAt")
VALUES
    ('mfd_nursing_g9', NULL, 'New Nursing Course - G9', 'Materials added for the G9 Nursing course.', NULL,
     'profession', 'nursing', 2, 5, 4, 'system:nursing-course-g9', now(), now()),
    ('mfd_nursing_g9_writing', 'mfd_nursing_g9', 'Writing', NULL, 'writing', NULL, NULL, 0, 1, 4,
     'system:nursing-course-g9', now(), now()),
    ('mfd_nursing_g9_speaking', 'mfd_nursing_g9', 'Speaking', NULL, 'speaking', NULL, NULL, 0, 2, 4,
     'system:nursing-course-g9', now(), now())
ON CONFLICT DO NOTHING;
""");

        migrationBuilder.Sql("""
INSERT INTO "MaterialFolderAudiences" ("Id", "FolderId", "TargetType", "TargetId", "CreatedAt")
SELECT 'mau_nursing_g9', 'mfd_nursing_g9', 'plan', 'plan_full-nursing-g9', now()
WHERE EXISTS (SELECT 1 FROM "MaterialFolders" WHERE "Id" = 'mfd_nursing_g9')
ON CONFLICT DO NOTHING;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Deliberately not reversed: candidates may already hold G9 and admins may have uploaded into its folders.
    }
}
