using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner handover 2 Nov 2026, Part C (Admin discount codes). The campaign engine needs room for what a campaign now stores, and
/// nothing else: two pairs of widened text columns and the quote snapshot.
///
/// <list type="bullet">
/// <item><c>BillingCoupons</c> and <c>BillingCouponVersions</c>: the selected plan and add-on code lists grow from 2048 to 8192
/// characters, so a campaign can select every profession variant of every course.</item>
/// <item><c>BillingQuotes.SnapshotJson</c> grows from 4096 to 16384 characters: it now also records the original line prices, the
/// per-line discount, the discount mode and value, the eligible product codes and (after payment) the amount actually collected.</item>
/// </list>
///
/// <para>Widening a varchar never rewrites or loses data, so this is safe to run on the live tables and idempotent (a repeat run is a
/// no-op). New statuses (Scheduled, Paused) and the final-price discount mode are new values of existing integer columns, and the
/// campaign purpose and owner live in the existing <c>VariantMetadataJson</c> column, so no other schema change is needed.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270302100000_DiscountCodeEngine")]
public partial class DiscountCodeEngine : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
ALTER TABLE "BillingCoupons" ALTER COLUMN "ApplicablePlanCodesJson" TYPE character varying(8192);
ALTER TABLE "BillingCoupons" ALTER COLUMN "ApplicableAddOnCodesJson" TYPE character varying(8192);
ALTER TABLE "BillingCouponVersions" ALTER COLUMN "ApplicablePlanCodesJson" TYPE character varying(8192);
ALTER TABLE "BillingCouponVersions" ALTER COLUMN "ApplicableAddOnCodesJson" TYPE character varying(8192);
ALTER TABLE "BillingQuotes" ALTER COLUMN "SnapshotJson" TYPE character varying(16384);
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Widened columns are left as they are: narrowing would fail (or cut data) as soon as one campaign lists many products.
    }
}
