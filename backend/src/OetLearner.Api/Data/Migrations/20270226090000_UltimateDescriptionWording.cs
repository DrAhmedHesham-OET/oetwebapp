using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ultimate OET Course description wording (owner decision 29 Oct 2026): the Full Course + TutorBook tier now includes the Basic
/// English Course gift too, so the Ultimate description no longer lists "the Basic English Course gift" as an extra over that
/// tier. The gift itself is unchanged (the Ultimate feature list still has it); only the sentence changes:
/// "... plus unlimited eligible website practice, the Basic English Course gift and SAMI 24/7 for 12 months." becomes
/// "... plus unlimited eligible website practice and SAMI 24/7 for 12 months."
///
/// <para>Exact-phrase REPLACE on the live plan rows, their content packages and the admin copy overlay, so an admin's own edits to
/// other copy are never overwritten. Immutable plan-version snapshots are history and stay as minted (a description is not a
/// commercial term). No price, entitlement or schema change. Idempotent (a second run matches nothing).</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270226090000_UltimateDescriptionWording")]
public partial class UltimateDescriptionWording : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
UPDATE "BillingPlans"
SET "Description" = replace("Description", 'unlimited eligible website practice, the Basic English Course gift and SAMI 24/7', 'unlimited eligible website practice and SAMI 24/7'),
    "UpdatedAt" = now()
WHERE lower("Code") LIKE 'ultimate-%'
  AND "Description" LIKE '%unlimited eligible website practice, the Basic English Course gift and SAMI 24/7%';

UPDATE "ContentPackages" AS cp
SET "Description" = replace(cp."Description", 'unlimited eligible website practice, the Basic English Course gift and SAMI 24/7', 'unlimited eligible website practice and SAMI 24/7'),
    "UpdatedAt" = now()
FROM "BillingPlans" AS bp
WHERE cp."BillingPlanId" = bp."Id" AND lower(bp."Code") LIKE 'ultimate-%'
  AND cp."Description" LIKE '%unlimited eligible website practice, the Basic English Course gift and SAMI 24/7%';

UPDATE "RuntimeSettings"
SET "CatalogPresentationJson" = replace("CatalogPresentationJson", 'unlimited eligible website practice, the Basic English Course gift and SAMI 24/7', 'unlimited eligible website practice and SAMI 24/7'),
    "UpdatedAt" = now()
WHERE "Id" = 'default'
  AND "CatalogPresentationJson" LIKE '%unlimited eligible website practice, the Basic English Course gift and SAMI 24/7%';
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy wording is not reversed by a rollback; edit it in Admin > Billing > Pricing > Packages if ever needed.
    }
}
