using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Admin Payments: full owner control of gateway visibility, order and MAIN per payment region
/// (owner order 2026-10-21).
///
/// <list type="bullet">
/// <item>A <c>PaymentGatewayToggles</c> row is now one gateway PLACEMENT in one region, so the same gateway can be
/// ON/OFF, ordered and MAIN independently in Global and Inside Egypt. The unique index moves from
/// <c>(Name)</c> to <c>(Name, Region)</c>. Existing rows are untouched (every name is already unique, so they all
/// satisfy the new index).</item>
/// <item>The owner's stated Global order — Fawaterak first and MAIN, Whop second — is applied ONCE, and only when
/// both rows still hold the factory values (Whop MAIN at 10, Fawaterak at 20). A row the owner already changed by
/// hand is never overwritten. Enabled flags, credentials and every other gateway are left exactly as they are.</item>
/// </list>
///
/// <para>
/// Hand-authored (no .Designer.cs) like the neighbouring billing migrations; the model snapshot carries the new
/// index. Idempotent. Postgres-only SQL.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270215100000_PaymentGatewayRegionPlacements")]
public partial class PaymentGatewayRegionPlacements : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS "IX_PaymentGatewayToggles_Name";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_PaymentGatewayToggles_Name_Region" ON "PaymentGatewayToggles" ("Name", "Region");

            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM "PaymentGatewayToggles"
                           WHERE "Name" = 'whop' AND "Region" = 'global' AND "IsPrimary" AND "DisplayOrder" = 10)
                   AND EXISTS (SELECT 1 FROM "PaymentGatewayToggles"
                               WHERE "Name" = 'fawaterak' AND "Region" = 'global' AND NOT "IsPrimary" AND "DisplayOrder" = 20) THEN
                    UPDATE "PaymentGatewayToggles"
                    SET "DisplayOrder" = 20, "IsPrimary" = false, "UpdatedAt" = now()
                    WHERE "Name" = 'whop' AND "Region" = 'global';

                    UPDATE "PaymentGatewayToggles"
                    SET "DisplayOrder" = 10, "IsPrimary" = true, "UpdatedAt" = now()
                    WHERE "Name" = 'fawaterak' AND "Region" = 'global';
                END IF;
            END
            $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The placement index is kept on rollback: restoring unique(Name) would fail as soon as a gateway has been
        // placed in a second region. The earlier code works unchanged against the (Name, Region) index.
    }
}
