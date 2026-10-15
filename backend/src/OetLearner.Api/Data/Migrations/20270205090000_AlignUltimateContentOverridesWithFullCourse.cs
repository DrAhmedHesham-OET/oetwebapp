using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course (owner order 2026-10-16): each Ultimate grants complete access to its corresponding existing
/// Full Course. Per-plan video and Materials folder overrides (<c>BillingPlans.ContentOverridesJson</c>) are what make a
/// Full Course show or hide specific videos and folders, and the Ultimate rows were seeded with none. Copies the
/// matching Full Course's overrides onto the Ultimate plan (and its v1 snapshot) when the Ultimate has none yet.
/// Nursing uses the premium tier, Medicine the base Full Course. A Full Course with no overrides copies nothing.
/// Idempotent (only fills a NULL/empty value); the content-package rules and Materials audiences are handled in code
/// (<c>UltimateCoursePolicy.IncludedFullCourseCodes</c>). No schema change.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270205090000_AlignUltimateContentOverridesWithFullCourse")]
public partial class AlignUltimateContentOverridesWithFullCourse : Migration
{
    private static readonly (string Ultimate, string FullCourse)[] Pairs =
    {
        ("ultimate-medicine", "full-condensed-medicine"),
        ("ultimate-nursing", "full-nursing-premium"),
        ("ultimate-pharmacy", "full-pharmacy"),
        ("ultimate-physiotherapy", "full-physiotherapy"),
        ("ultimate-allied-health", "full-allied-health"),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var (ultimate, fullCourse) in Pairs)
        {
            migrationBuilder.Sql($$"""
UPDATE "BillingPlans" AS u
SET "ContentOverridesJson" = f."ContentOverridesJson", "UpdatedAt" = now()
FROM "BillingPlans" AS f
WHERE u."Code" = '{{ultimate}}' AND f."Code" = '{{fullCourse}}'
  AND (u."ContentOverridesJson" IS NULL OR btrim(u."ContentOverridesJson") IN ('', '{}'))
  AND f."ContentOverridesJson" IS NOT NULL AND btrim(f."ContentOverridesJson") NOT IN ('', '{}');
""");
            migrationBuilder.Sql($$"""
UPDATE "BillingPlanVersions" AS v
SET "ContentOverridesJson" = p."ContentOverridesJson"
FROM "BillingPlans" AS p
WHERE v."PlanId" = p."Id" AND p."Code" = '{{ultimate}}'
  AND (v."ContentOverridesJson" IS NULL OR btrim(v."ContentOverridesJson") IN ('', '{}'))
  AND p."ContentOverridesJson" IS NOT NULL AND btrim(p."ContentOverridesJson") NOT IN ('', '{}');
""");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
