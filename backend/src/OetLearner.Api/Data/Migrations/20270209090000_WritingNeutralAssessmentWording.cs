using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Writing assessment wording, neutral (owner Final Fix Pack, 17 Oct 2026). The 13 Oct pass wrote "with a second quality
/// review" into the public package copy; the owner found that line confusing and ruled it out everywhere. This pass removes
/// exactly that phrase (and nothing else) from the admin overlay document (<c>RuntimeSettings.CatalogPresentationJson</c>) and
/// the live plan / add-on / version / package rows, so what a learner reads on the website, in the apps and in checkout
/// matches the repository defaults (<c>lib/catalog-website-packages.ts</c>, the 2026 catalogue seed, the canonical markdown).
///
/// <para>
/// Same method as <c>20270201090000_WritingReviewWordingAlignment</c>: fixed phrases only, applied in order, so anything else
/// an admin wrote is left untouched and a row that does not contain a phrase is not written. Idempotent. No price, name,
/// count, validity, entitlement or code is touched. Postgres-only SQL. The ordered list is mirrored verbatim in the
/// repository copy-fix tooling; keep the two identical.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270209090000_WritingNeutralAssessmentWording")]
public partial class WritingNeutralAssessmentWording : Migration
{
    private static readonly (string Old, string New)[] Replacements =
    {
        ("Writing letters assessed with a second quality review", "Writing letter assessments"),
        ("Every letter assessed with a second quality review", "Every letter assessed against OET Writing criteria"),
        (" that include a second quality review,", ","),
        (" with a second quality review and detailed", " with detailed"),
        (" with a second quality review or ", " or "),
        (", with a second quality review;", ";"),
        (", with a second quality review.", "."),
        (" with a second quality review,", ","),
        (" with a second quality review", ""),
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
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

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

    private static string Sql(string value) => value.Replace("'", "''");
}
