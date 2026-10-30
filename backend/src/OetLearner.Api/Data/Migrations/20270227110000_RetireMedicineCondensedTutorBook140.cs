using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner decision 30 Oct 2026 (final v4 posters win): the Classic "Full Condensed Recorded Course + TutorBook" (<c>full-condensed-medicine-tbook</c>,
/// GBP 140) is retired from sale because it duplicated the new Full OET Course at GBP 140. It is only hidden: the plan row, its price
/// and every existing subscription stay untouched, so nothing already bought changes. Re-show it in Admin > Billing > Pricing if ever needed.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270227110000_RetireMedicineCondensedTutorBook140")]
public partial class RetireMedicineCondensedTutorBook140 : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
UPDATE "BillingPlans" SET "IsVisible" = false, "UpdatedAt" = now()
WHERE "Code" = 'full-condensed-medicine-tbook' AND "IsVisible" = true;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Visibility is not reversed by a rollback; change it in Admin > Billing > Pricing if ever needed.
    }
}
