using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner, 2 Dec 2026: the five Full + TutorBook plans still carried "...: a £25 upgrade." in the plan row's own
/// description (shown on checkout lines), so a non-UK ads buyer saw GBP. CardSimplification fixed only the card overlay.
/// Data only, hand-authored, idempotent: a row changes only while it still holds the exact old text, so an admin's own
/// wording is never overwritten.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270320150000_TutorBookPlanDescription")]
public partial class TutorBookPlanDescription : Migration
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
    v_codes jsonb;
BEGIN
    WITH changed AS (
        UPDATE "BillingPlans"
        SET "Description" = 'Everything in the Full OET Course, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates.',
            "UpdatedAt" = now()
        WHERE "Description" = 'Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade.'
        RETURNING "Code"
    )
    SELECT jsonb_agg("Code") INTO v_codes FROM changed;

    IF v_codes IS NULL THEN
        RETURN;
    END IF;

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || 'tutorbook-plan-description'),
        now(), 'system', NULL, 'System', 'TutorBookPlanDescription', 'BillingPlan', 'full-tutorbook-*',
        json_build_object('codes', v_codes, 'rule', 'owner-2026-12-02-no-gbp-in-plan-copy')::text);
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy is not reversed by a rollback; an admin edits it in Admin > Billing > Pricing > Packages.
    }
}
