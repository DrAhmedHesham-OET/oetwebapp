using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course: every existing owned, unexpired Ultimate subscription that was bought under the old 3-letter bundle
/// gets the 2 extra personal Writing Letter Assessments, once (owner decision 29 Oct 2026, after the 28 Oct brief raised the
/// Ultimate bundle from 3 to 5 personal letters; <c>20270224090000_FullCrashBundles2026</c> only changed NEW purchases).
///
/// <list type="bullet">
/// <item>Target: <c>Subscriptions</c> of an <c>ultimate-*</c> plan in an owned status (Trial, Active, PastDue, Suspended,
/// Paused, FreezeRequested, Frozen) that has not expired. Pending, Cancelled and Expired rows are left alone; a Pending
/// purchase gets all five when it activates (<c>SubscriptionBundleInitializer</c> floors an Ultimate at 5 by plan code).</item>
/// <item>"Bought under the old bundle": the plan version the subscription is pinned to carries fewer than 5 letters; with no
/// pinned version (an admin grant), it started before the first 5-letter version of that plan was minted. A subscription
/// already holding 5 is never touched.</item>
/// <item><c>WritingAssessmentsRemaining</c> goes up by 2 (letters already used stay used). One audit event per subscription
/// is the "already applied" marker, so a re-run adds nothing.</item>
/// </list>
///
/// <para>No schema change, no price, name or copy change. Postgres-only SQL, same method as
/// <c>20270214090000_UltimateBasicEnglishGift</c>.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270225090000_UltimateLettersBackfill")]
public partial class UltimateLettersBackfill : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
DO $migration$
DECLARE
    v_plan RECORD;
    v_cutoff timestamptz;
    v_now timestamptz := now();
    v_granted integer;
BEGIN
    FOR v_plan IN
        SELECT "Id", "Code" FROM "BillingPlans" WHERE lower("Code") LIKE 'ultimate-%' ORDER BY "Code"
    LOOP
        -- The moment this plan's first 5-letter version went live; no such version means the bundle change never ran.
        SELECT MIN(v."CreatedAt") INTO v_cutoff
        FROM "BillingPlanVersions" v
        WHERE v."PlanId" = v_plan."Id" AND v."BundledWritingAssessments" >= 5;

        IF v_cutoff IS NULL THEN
            CONTINUE;
        END IF;

        WITH target AS (
            SELECT s."Id", s."WritingAssessmentsRemaining" AS letters_before
            FROM "Subscriptions" s
            LEFT JOIN "BillingPlanVersions" pv ON pv."Id" = s."PlanVersionId"
            WHERE (s."PlanId" = v_plan."Code" OR s."PlanId" = v_plan."Id")
              AND s."Status" IN (0, 2, 3, 4, 7, 8, 9)
              AND (s."ExpiresAt" IS NULL OR s."ExpiresAt" > v_now)
              AND COALESCE(pv."BundledWritingAssessments", CASE WHEN s."StartedAt" < v_cutoff THEN 3 ELSE 5 END) < 5
              AND NOT EXISTS (
                  SELECT 1 FROM "AuditEvents" a
                  WHERE a."Action" = 'UltimateLettersBackfill' AND a."ResourceType" = 'Subscription' AND a."ResourceId" = s."Id")
        ), upd AS (
            UPDATE "Subscriptions" s
            SET "WritingAssessmentsRemaining" = s."WritingAssessmentsRemaining" + 2, "ChangedAt" = v_now
            FROM target t
            WHERE s."Id" = t."Id"
            RETURNING s."Id" AS sub_id, t.letters_before AS letters_before
        )
        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        SELECT 'AUD-' || md5(random()::text || clock_timestamp()::text || u.sub_id),
               v_now, 'system', NULL, 'System', 'UltimateLettersBackfill', 'Subscription', u.sub_id,
               json_build_object(
                   'planCode', v_plan."Code",
                   'lettersBefore', u.letters_before,
                   'lettersAfter', u.letters_before + 2,
                   'rule', 'owner-2026-10-29-ultimate-five-letters-backfill')::text
        FROM upd u;

        GET DIAGNOSTICS v_granted = ROW_COUNT;
        RAISE NOTICE 'UltimateLettersBackfill: plan % - % existing subscription(s) topped up by 2 letters', v_plan."Code", v_granted;
    END LOOP;
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Entitlement grants are deliberately not reversed: letters a candidate may already have used are not revoked by a
        // rollback. Adjust a single subscription in Admin if ever needed.
    }
}
