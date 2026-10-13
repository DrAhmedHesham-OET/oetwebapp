using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner final rule for the two Nursing packages (owner chat, 13 Oct 2026).
///
/// <list type="bullet">
/// <item>Package 06 <c>full-nursing-assessment</c>: 1 private Speaking assessment session; TutorBook is NOT bundled.</item>
/// <item>Package 07 <c>full-nursing-premium</c>: everything in 06 (so 1 private Speaking session), plus the
/// TutorBook of OET Recalls and the Basic English course (already bundled).</item>
/// </list>
///
/// <para>
/// The admin-edited public copy already promises this; the billing rows said 0 sessions / no TutorBook. This
/// migration makes the entitlement data match, in the same way the Pricing editor does it:
/// 1. the live <c>BillingPlans</c> row is updated (sessions, TutorBook, the matching dashboard modules, and no
///    TutorBook discount on the bundle that now includes it, like Package 04);
/// 2. one new immutable <c>BillingPlanVersions</c> snapshot is minted and made the active and latest version
///    (a baseline version 1 is written first when the plan never had one), so new purchases bundle the right grants;
/// 3. every EXISTING owner is backfilled exactly once: +1 <c>SpeakingSessionsRemaining</c> and, for 07,
///    <c>TutorBookUnlocked = true</c>, with one audit event per subscription that doubles as the "already applied" marker.
///    Only owned, unexpired subscriptions are touched (Trial, Active, PastDue, Suspended, Paused, FreezeRequested,
///    Frozen). Pending, Draft, Cancelled and Expired rows are left alone: a pending row is bound to the version the
///    buyer paid for and must not be silently rebound.
/// </para>
///
/// <para>
/// Idempotent: a plan that already carries the plan-level audit marker is skipped, and a subscription that already
/// carries its own marker is never granted twice. Prices, names, copy, AI credits, writing assessments and codes are
/// not touched. ⚠ Postgres-only SQL.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270131090000_NursingFinalEntitlements")]
public partial class NursingFinalEntitlements : Migration
{
    private const string PlanAction = "NursingFinalEntitlements";
    private const string SubscriptionAction = "NursingEntitlementBackfill";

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
               NULL, 'System: owner Nursing entitlement rule', {{createdAtExpr}}, bp."OriginalPriceGbp",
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
    tgt RECORD;
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_modules text;
    v_now timestamptz := now();
    v_granted integer;
BEGIN
    FOR tgt IN
        SELECT * FROM (VALUES
            ('full-nursing-assessment', 1, false, ARRAY['SpeakingSession']::text[]),
            ('full-nursing-premium',    1, true,  ARRAY['SpeakingSession', 'TutorBook', 'AudioScripts', 'Updates']::text[])
        ) AS t(code, sessions, tutorbook, modules)
    LOOP
        SELECT * INTO v_plan FROM "BillingPlans" WHERE lower("Code") = tgt.code LIMIT 1;
        IF NOT FOUND THEN
            CONTINUE;
        END IF;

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

        -- Dashboard modules: append only the modules the plan does not already list.
        v_modules := NULL;
        BEGIN
            SELECT COALESCE(jsonb_agg(m ORDER BY ord), '[]'::jsonb)::text INTO v_modules
            FROM (
                SELECT e AS m, o AS ord
                FROM jsonb_array_elements_text(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb) WITH ORDINALITY AS a(e, o)
                UNION ALL
                SELECT n, 1000 + o
                FROM unnest(tgt.modules) WITH ORDINALITY AS b(n, o)
                WHERE n NOT IN (
                    SELECT jsonb_array_elements_text(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb))
            ) x;
        EXCEPTION WHEN others THEN
            v_modules := NULL;
        END;

        UPDATE "BillingPlans" SET
            "BundledSpeakingSessions" = GREATEST("BundledSpeakingSessions", tgt.sessions),
            "BundledTutorBook" = ("BundledTutorBook" OR tgt.tutorbook),
            "TutorBookDiscountEnabled" = CASE WHEN tgt.tutorbook THEN false ELSE "TutorBookDiscountEnabled" END,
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
                'speakingSessionsBefore', v_plan."BundledSpeakingSessions",
                'speakingSessionsAfter', GREATEST(v_plan."BundledSpeakingSessions", tgt.sessions),
                'tutorBookBefore', v_plan."BundledTutorBook",
                'tutorBookAfter', (v_plan."BundledTutorBook" OR tgt.tutorbook),
                'newVersionId', v_version_id,
                'rule', 'owner-final-2026-10-13')::text);

        -- Existing owners: grant once, record one audit event per subscription.
        WITH target AS (
            SELECT s."Id", s."SpeakingSessionsRemaining" AS sessions_before, s."TutorBookUnlocked" AS tutorbook_before
            FROM "Subscriptions" s
            WHERE (s."PlanId" = v_plan."Code" OR s."PlanId" = v_plan."Id")
              AND s."Status" IN (0, 2, 3, 4, 7, 8, 9)
              AND (s."ExpiresAt" IS NULL OR s."ExpiresAt" > v_now)
              AND NOT EXISTS (
                  SELECT 1 FROM "AuditEvents" a
                  WHERE a."Action" = '{{SubscriptionAction}}' AND a."ResourceType" = 'Subscription' AND a."ResourceId" = s."Id")
        ), upd AS (
            UPDATE "Subscriptions" s SET
                "SpeakingSessionsRemaining" = s."SpeakingSessionsRemaining" + tgt.sessions,
                "TutorBookUnlocked" = (s."TutorBookUnlocked" OR tgt.tutorbook)
            FROM target t
            WHERE s."Id" = t."Id"
            RETURNING s."Id" AS sub_id, t.sessions_before, t.tutorbook_before,
                      s."SpeakingSessionsRemaining" AS sessions_after, s."TutorBookUnlocked" AS tutorbook_after
        )
        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        SELECT 'AUD-' || md5(random()::text || clock_timestamp()::text || u.sub_id),
               v_now, 'system', NULL, 'System', '{{SubscriptionAction}}', 'Subscription', u.sub_id,
               json_build_object(
                   'planCode', v_plan."Code",
                   'speakingSessionsBefore', u.sessions_before,
                   'speakingSessionsAfter', u.sessions_after,
                   'tutorBookBefore', u.tutorbook_before,
                   'tutorBookAfter', u.tutorbook_after,
                   'rule', 'owner-final-2026-10-13')::text
        FROM upd u;

        GET DIAGNOSTICS v_granted = ROW_COUNT;
        RAISE NOTICE 'NursingFinalEntitlements: plan % updated, % existing subscription(s) backfilled', v_plan."Code", v_granted;
    END LOOP;
END
$$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Entitlement grants are deliberately not reversed: removing a session a candidate may already have used
        // would be a destructive, unaudited change. Adjust a single subscription in Admin if ever needed.
    }
}
