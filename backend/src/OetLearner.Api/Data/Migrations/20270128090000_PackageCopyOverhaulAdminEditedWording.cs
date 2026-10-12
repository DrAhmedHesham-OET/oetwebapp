using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Package Copy Overhaul, third pass (12 Oct 2026). After the second pass the live overlay still carried
/// two admin-edited Nursing packages (<c>full-nursing-assessment</c>, <c>full-nursing-premium</c>) whose
/// own wording said "5 AI credits for instant practice and feedback" and "AI-powered practice".
/// Same method as the second pass: fixed phrases only, applied to the overlay document and the live
/// plan / version / package rows; nothing else an admin wrote is touched. Idempotent.
/// ⚠ Postgres-only SQL.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270128090000_PackageCopyOverhaulAdminEditedWording")]
public partial class PackageCopyOverhaulAdminEditedWording : Migration
{
    private static readonly (string Old, string New)[] Replacements =
    {
        ("5 AI credits for instant practice and feedback", "5 practice credits for instant feedback"),
        ("and AI-powered practice. Designed", "and practice credits. Designed"),
        ("AI-powered practice, the full Basic English", "practice credits, the full Basic English"),
    };

    private static readonly (string Table, string Column)[] Targets =
    {
        ("RuntimeSettings", "CatalogPresentationJson"),
        ("BillingPlans", "Description"),
        ("BillingPlanVersions", "Description"),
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
