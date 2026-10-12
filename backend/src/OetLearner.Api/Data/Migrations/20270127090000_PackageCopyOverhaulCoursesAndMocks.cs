using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Package Copy Overhaul, second pass (12 Oct 2026): the remaining technology-first wording on the
/// full recorded courses (Packages 1-12) and the three mock packages (48-50).
///
/// <para>
/// Only fixed phrases are replaced, so every other word an admin may have edited stays. The same
/// phrase list is applied to the admin overlay document (<c>RuntimeSettings.CatalogPresentationJson</c>),
/// the live plan / add-on rows, their active and latest version snapshots and the linked
/// <c>ContentPackages</c>. No price, name, grant, entitlement, credit, validity or code is touched.
/// Idempotent: a second run finds nothing to replace.
/// </para>
///
/// <para>
/// ⚠ The phrases must stay equal to <c>lib/catalog-website-packages.ts</c>, <c>oet-2026-catalog.json</c>
/// and the two catalogue docs. Postgres-only SQL.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270127090000_PackageCopyOverhaulCoursesAndMocks")]
public partial class PackageCopyOverhaulCoursesAndMocks : Migration
{
    // Longest / most specific phrases first; none is a substring of an earlier new value.
    private static readonly (string Old, string New)[] Replacements =
    {
        ("Writing and Speaking are AI-graded, while Listening and Reading are auto-marked using answer-key marking. Mock exam allowances are separate from AI grading credits.",
         "Writing and Speaking are assessed with detailed feedback, while Listening and Reading are auto-marked using answer-key marking. Mock exam allowances are separate from assessment credits."),
        ("personalised Writing assessment support and AI practice credits.",
         "personalised Writing assessment support and practice credits."),
        ("Writing assessment support, AI practice credits and the Basic English",
         "Writing assessment support, practice credits and the Basic English"),
        ("5 AI credits for instant practice feedback", "5 practice credits for instant feedback"),
        ("5 AI practice credits", "5 practice credits"),
        ("Writing and Speaking AI-graded", "Writing and Speaking assessed with detailed feedback"),
        ("Writing + Speaking AI-graded", "Writing + Speaking assessed with detailed feedback"),
        ("Mock allowance separate from AI credits", "Mock allowance separate from assessment credits"),
        ("Separate from AI credits", "Separate from assessment credits"),
    };

    private static readonly (string Table, string Column)[] Targets =
    {
        ("RuntimeSettings", "CatalogPresentationJson"),
        ("BillingPlans", "Description"),
        ("BillingPlanVersions", "Description"),
        ("BillingAddOns", "Description"),
        ("BillingAddOns", "AiFeaturesJson"),
        ("BillingAddOnVersions", "Description"),
        ("BillingAddOnVersions", "AiFeaturesJson"),
        ("ContentPackages", "Description"),
        ("ContentPackages", "ComparisonFeaturesJson"),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var (table, column) in Targets)
        {
            var expression = $"\"{column}\"";
            foreach (var (oldText, newText) in Replacements)
            {
                expression = $"replace({expression}, '{Sql(oldText)}', '{Sql(newText)}')";
            }

            migrationBuilder.Sql($"""
UPDATE "{table}"
SET "{column}" = {expression}
WHERE "{column}" IS NOT NULL
  AND "{column}" <> {expression};
""");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy migrations are deliberately not reversed: the previous wording is no longer canonical.
    }

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
