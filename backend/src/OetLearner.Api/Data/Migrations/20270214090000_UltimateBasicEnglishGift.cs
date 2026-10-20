using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course: the Full Basic English Course is a FREE GIFT of all five Ultimate plans (owner order
/// 2026-10-21).
///
/// <list type="bullet">
/// <item>Every <c>ultimate-*</c> <c>BillingPlans</c> row gets <c>BundledBasicEnglish = true</c> and the
/// <c>BasicEnglish</c> dashboard module (appended only to an explicit, non-empty module list, so a legacy empty list
/// keeps meaning "every module").</item>
/// <item>One new immutable <c>BillingPlanVersions</c> snapshot is minted per plan and made the active and latest
/// version, so every NEW purchase bundles the gift (<c>Subscription.BasicEnglishUnlocked</c>) at activation.</item>
/// <item>Every EXISTING owned, unexpired Ultimate subscription (Trial, Active, PastDue, Suspended, Paused,
/// FreezeRequested, Frozen) is backfilled to <c>BasicEnglishUnlocked = true</c>, with one audit event per subscription
/// that doubles as the "already applied" marker. Pending, Cancelled and Expired rows are left alone; the resolver and
/// <c>SubscriptionBundleInitializer</c> also grant the gift by plan code, so a pending purchase still gets it when it
/// activates.</item>
/// </list>
///
/// <para>
/// Idempotent: a plan that already carries the plan-level audit marker is skipped, and a subscription that already
/// carries its own marker or already has the flag is never touched twice. Prices, names, copy, credits, assessments,
/// TutorBook and codes are not touched. No schema change. Postgres-only SQL, same method as
/// <c>20270131090000_NursingFinalEntitlements</c>.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270214090000_UltimateBasicEnglishGift")]
public partial class UltimateBasicEnglishGift : Migration
{
    private const string PlanAction = "UltimateBasicEnglishGift";
    private const string SubscriptionAction = "UltimateBasicEnglishBackfill";

    private const string VersionColumns =
        "\"Id\", \"PlanId\", \"VersionNumber\", \"Code\", \"Name\", \"Description\", \"Price\", \"Currency\", \"Interval\", " +
        "\"DurationMonths\", \"IsVisible\", \"IsRenewable\", \"TrialDays\", \"DisplayOrder\", \"IncludedCredits\", " +
        "\"IncludedSubtestsJson\", \"EntitlementsJson\", \"Status\", \"ArchivedAt\", \"CreatedByAdminId\", " +
        "\"CreatedByAdminName\", \"CreatedAt\", \"OriginalPriceGbp\", \"AccessDurationDays\", \"WritingAddonsEnabled\", " +
        "\"SpeakingAddonsEnabled\", \"SpeakingPracticeAccessEnabled\", \"TutorBookDiscountEnabled\", \"Profession\", " +
        "\"ProductCategory\", \"DashboardModulesJson\", \"BundledWritingAssessments\", \"BundledSpeakingSessions\", " +
        "\"BundledAiCredits\", \"BundledTutorBook\", \"BundledBasicEnglish\", \"IsDraft\", \"ExtensionAllowed\", " +
        "\"RecallUpdatesEnabled\", \"DeliveryMethod\", \"TelegramInviteUrl\", \"DeliveryInstructions\", \"ContentOverridesJson\"";

    /// <summary>INSERT ... SELECT that snapshots the CURRENT plan row into a new version and returns its id.</summary>
    private static string MintVersion(string versionNumberExpr, string createdAtExpr) => $$"""
        INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
        SELECT 'plan-version-' || md5(random()::text || clock_timestamp()::text || bp."Id"),
               bp."Id", {{versionNumberExpr}}, bp."Code", bp."Name", bp."Description", bp."Price", bp."Currency",
               bp."Interval", bp."DurationMonths", bp."IsVisible", bp."IsRenewable", bp."TrialDays", bp."DisplayOrder",
               bp."IncludedCredits", bp."IncludedSubtestsJson", bp."EntitlementsJson", bp."Status", bp."ArchivedAt",
               NULL, 'System: owner Ultimate Basic English gift', {{createdAtExpr}}, bp."OriginalPriceGbp",
               bp."AccessDurationDays", bp."WritingAddonsEnabled", bp."SpeakingAddonsEnabled",
               bp."SpeakingPracticeAccessEnabled", bp."TutorBookDiscountEnabled", bp."Profession", bp."ProductCategory",
               bp."DashboardModulesJson", bp."BundledWritingAssessments", bp."BundledSpeakingSessions",
               bp."BundledAiCredits", bp."BundledTutorBook", bp."BundledBasicEnglish", bp."IsDraft",
               bp."ExtensionAllowed", bp."RecallUpdatesEnabled", bp."DeliveryMethod", bp."TelegramInviteUrl",
               bp."DeliveryInstructions", bp."ContentOverridesJson"
        FROM "BillingPlans" bp
        WHERE bp."Id" = v_plan."Id"
        RETURNING "Id" INTO v_version_id;
        """;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var baseline = MintVersion("1", "COALESCE(bp.\"CreatedAt\", v_now)");
        var next = MintVersion("v_latest + 1", "v_now");

        migrationBuilder.Sql($$"""
DO $$
DECLARE
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_modules text;
    v_now timestamptz := now();
    v_granted integer;
BEGIN
    FOR v_plan IN
        SELECT * FROM "BillingPlans" WHERE lower("Code") LIKE 'ultimate-%' ORDER BY "Code"
    LOOP
        IF EXISTS (
            SELECT 1 FROM "AuditEvents"
            WHERE "Action" = '{{PlanAction}}' AND "ResourceType" = 'BillingPlan' AND "ResourceId" = v_plan."Id") THEN
            CONTINUE;
        END IF;

        SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest
        FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";

        IF v_latest = 0 THEN
            {{baseline}}
            v_latest := 1;
        END IF;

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

        {{next}}

        UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id
        WHERE "Id" = v_plan."Id";

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', '{{PlanAction}}', 'BillingPlan', v_plan."Id",
            json_build_object(
                'code', v_plan."Code",
                'basicEnglishBefore', v_plan."BundledBasicEnglish",
                'basicEnglishAfter', true,
                'newVersionId', v_version_id,
                'rule', 'owner-2026-10-21-ultimate-basic-english-gift')::text);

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
            UPDATE "Subscriptions" s SET "BasicEnglishUnlocked" = true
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
                   'rule', 'owner-2026-10-21-ultimate-basic-english-gift')::text
        FROM upd u;

        GET DIAGNOSTICS v_granted = ROW_COUNT;
        RAISE NOTICE 'UltimateBasicEnglishGift: plan % updated, % existing subscription(s) backfilled', v_plan."Code", v_granted;
    END LOOP;
END
$$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Entitlement grants are deliberately not reversed: a gift a candidate may already be using is not revoked by a
        // rollback. Adjust a single plan or subscription in Admin if ever needed.
    }
}
