using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course: <c>ultimate-allied-health</c> was seeded with profession <c>allied_health</c>, but registered
/// Modified Allied Health learners carry <c>other-allied-health</c> (the taxonomy unified by
/// 20260729091000_UnifyProfessionTaxonomy, and what <c>full-allied-health</c> uses). Checkout compares the two
/// strings exactly, so those learners were refused (<c>profession_mismatch</c>) and the TutorBook audience and
/// package scope keyed on the wrong value. Corrects the plan and its version rows. Idempotent; no schema change.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270204090000_FixUltimateAlliedProfession")]
public partial class FixUltimateAlliedProfession : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
UPDATE "BillingPlans" SET "Profession" = 'other-allied-health', "UpdatedAt" = now()
WHERE "Code" = 'ultimate-allied-health' AND "Profession" <> 'other-allied-health';
""");
        migrationBuilder.Sql("""
UPDATE "BillingPlanVersions" SET "Profession" = 'other-allied-health'
WHERE "Code" = 'ultimate-allied-health' AND "Profession" <> 'other-allied-health';
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
