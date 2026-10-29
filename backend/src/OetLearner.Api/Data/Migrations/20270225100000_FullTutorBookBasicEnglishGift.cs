using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Full Course + TutorBook (GBP 165, the five <c>full-tutorbook-*</c> plans): the complete Basic English Course is a FREE
/// GIFT (supplementary addendum 29 Oct 2026). The GBP 140 Full Course, the Crash tiers, Ultimate (already gifted) and the
/// Nursing Premium Bundle (already includes it) are unchanged, and no price moves.
///
/// <list type="bullet">
/// <item>Each <c>full-tutorbook-*</c> <c>BillingPlans</c> row gets <c>BundledBasicEnglish = true</c> and the
/// <c>BasicEnglish</c> dashboard module (appended only to an explicit, non-empty module list).</item>
/// <item>One new immutable <c>BillingPlanVersions</c> snapshot per plan is made the active and latest version, so every NEW
/// purchase (automatic, proof approval, Mark as Fulfilled, admin grant) bundles the gift
/// (<c>Subscription.BasicEnglishUnlocked</c>). <c>SubscriptionBundleInitializer</c> and the entitlement resolver also grant
/// it by plan code, so a purchase pinned to the earlier version still gets it.</item>
/// <item>Every EXISTING owned, unexpired subscription of those plans is backfilled to <c>BasicEnglishUnlocked = true</c>,
/// one audit event each (the "already applied" marker). Pending, Cancelled and Expired rows are left alone.</item>
/// </list>
///
/// <para>Idempotent: a plan with the plan-level audit marker is skipped. Postgres-only SQL, same method as
/// <c>20270214090000_UltimateBasicEnglishGift</c>.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270225100000_FullTutorBookBasicEnglishGift")]
public partial class FullTutorBookBasicEnglishGift : Migration
{
    private const string PlanAction = "FullTutorBookBasicEnglishGift";
    private const string SubscriptionAction = "FullTutorBookBasicEnglishBackfill";

    // The snapshot column list (same as 20270224090000_FullCrashBundles2026; a new plan column must be added here too).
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
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: owner Basic English gift in Full Course + TutorBook', " +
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
    v_modules text;
    v_now timestamptz := now();
    v_granted integer;
BEGIN
    FOR v_plan IN
        SELECT * FROM "BillingPlans" WHERE lower("Code") LIKE 'full-tutorbook-%' ORDER BY "Code"
    LOOP
        IF EXISTS (
            SELECT 1 FROM "AuditEvents"
            WHERE "Action" = '{{PlanAction}}' AND "ResourceType" = 'BillingPlan' AND "ResourceId" = v_plan."Id") THEN
            CONTINUE;
        END IF;

        SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest
        FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";

        -- Dashboard modules: append BasicEnglish only to an explicit, non-empty list that does not have it yet.
        v_modules := NULL;
        BEGIN
            IF jsonb_array_length(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb) > 0 THEN
                SELECT COALESCE(jsonb_agg(m ORDER BY ord), '[]'::jsonb)::text INTO v_modules
                FROM (
                    SELECT e AS m, o AS ord
                    FROM jsonb_array_elements_text(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb) WITH ORDINALITY AS a(e, o)
                    UNION ALL
                    SELECT 'BasicEnglish', 1000
                    WHERE 'BasicEnglish' NOT IN (
                        SELECT jsonb_array_elements_text(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb))
                ) x;
            END IF;
        EXCEPTION WHEN others THEN
            v_modules := NULL;
        END;

        UPDATE "BillingPlans" SET
            "BundledBasicEnglish" = true,
            "DashboardModulesJson" = COALESCE(v_modules, "DashboardModulesJson"),
            "UpdatedAt" = v_now
        WHERE "Id" = v_plan."Id";

        -- A plan with no snapshot at all is left to the next admin edit; the seeded plans always have v1.
        IF v_latest > 0 THEN
            INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
            SELECT {{VersionSelect}}
            FROM "BillingPlans" bp
            WHERE bp."Id" = v_plan."Id"
            RETURNING "Id" INTO v_version_id;

            UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id
            WHERE "Id" = v_plan."Id";
        END IF;

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', '{{PlanAction}}', 'BillingPlan', v_plan."Id",
            json_build_object(
                'code', v_plan."Code",
                'basicEnglishBefore', v_plan."BundledBasicEnglish",
                'basicEnglishAfter', true,
                'newVersionId', v_version_id,
                'rule', 'owner-2026-10-29-addendum-basic-english-in-165')::text);

        -- Existing owners: grant once, record one audit event per subscription.
        WITH target AS (
            SELECT s."Id"
            FROM "Subscriptions" s
            WHERE (s."PlanId" = v_plan."Code" OR s."PlanId" = v_plan."Id")
              AND s."Status" IN (0, 2, 3, 4, 7, 8, 9)
              AND (s."ExpiresAt" IS NULL OR s."ExpiresAt" > v_now)
              AND s."BasicEnglishUnlocked" = false
              AND NOT EXISTS (
                  SELECT 1 FROM "AuditEvents" a
                  WHERE a."Action" = '{{SubscriptionAction}}' AND a."ResourceType" = 'Subscription' AND a."ResourceId" = s."Id")
        ), upd AS (
            UPDATE "Subscriptions" s SET "BasicEnglishUnlocked" = true, "ChangedAt" = v_now
            FROM target t
            WHERE s."Id" = t."Id"
            RETURNING s."Id" AS sub_id
        )
        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        SELECT 'AUD-' || md5(random()::text || clock_timestamp()::text || u.sub_id),
               v_now, 'system', NULL, 'System', '{{SubscriptionAction}}', 'Subscription', u.sub_id,
               json_build_object(
                   'planCode', v_plan."Code",
                   'basicEnglishBefore', false,
                   'basicEnglishAfter', true,
                   'rule', 'owner-2026-10-29-addendum-basic-english-in-165')::text
        FROM upd u;

        GET DIAGNOSTICS v_granted = ROW_COUNT;
        RAISE NOTICE 'FullTutorBookBasicEnglishGift: plan % updated, % existing subscription(s) backfilled', v_plan."Code", v_granted;
    END LOOP;
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Entitlement grants are deliberately not reversed: a gift a candidate may already be using is not revoked by a
        // rollback. Adjust a single plan or subscription in Admin if ever needed.
    }
}
