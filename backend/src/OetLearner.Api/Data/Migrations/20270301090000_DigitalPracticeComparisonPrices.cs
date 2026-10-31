using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner QA brief (31 Oct 2026): the three Digital Practice packages show a comparison price on their package cards and full
/// details (Quick Check 15 vs 30, Exam Prep Pro 32 vs 64, OET Mastery 75 vs 150). Checkout is unchanged: the live price stays
/// 15 / 32 / 75 and the comparison is display-only (<c>OriginalPriceGbp</c>, editable in Admin &gt; Billing &gt; Add-ons).
///
/// <para>Idempotent and respectful of admin edits: a row is touched only while its live price is still the expected one AND it has
/// no comparison price of its own. No price, entitlement or visibility changes; existing purchasers are unaffected.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270301090000_DigitalPracticeComparisonPrices")]
public partial class DigitalPracticeComparisonPrices : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
UPDATE "BillingAddOns" AS a
SET "OriginalPriceGbp" = p.was,
    "UpdatedAt" = now()
FROM (VALUES ('pkg_quick_check', 15, 30), ('pkg_exam_prep_pro', 32, 64), ('pkg_oet_mastery', 75, 150)) AS p(code, price, was)
WHERE a."Code" = p.code
  AND a."Price" = p.price
  AND a."OriginalPriceGbp" IS NULL;

UPDATE "BillingAddOnVersions" AS v
SET "OriginalPriceGbp" = a."OriginalPriceGbp"
FROM "BillingAddOns" AS a
WHERE v."AddOnId" = a."Id"
  AND v."Id" = a."ActiveVersionId"
  AND a."Code" IN ('pkg_quick_check', 'pkg_exam_prep_pro', 'pkg_oet_mastery')
  AND v."OriginalPriceGbp" IS NULL
  AND a."OriginalPriceGbp" IS NOT NULL;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Data-only and admin-editable: nothing to undo, a comparison price someone later set must not be erased.
    }
}
