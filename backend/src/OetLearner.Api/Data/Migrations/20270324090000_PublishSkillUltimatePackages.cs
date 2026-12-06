using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Publishes Writing Ultimate (GBP 60) and Speaking Ultimate (GBP 65): Draft (0) -> Active (1), on the owner's written order
/// in chat (6 Dec 2026: "i have reviewed everything -- please make them active"). Data only, hand-authored, idempotent, Npgsql only.
/// Only a row that is still Draft is changed, so an admin edit or a later unpublish is never overwritten.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270324090000_PublishSkillUltimatePackages")]
public partial class PublishSkillUltimatePackages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        migrationBuilder.Sql("""
DO $migration$
DECLARE
    v_now timestamptz := now();
    v_code text;
BEGIN
    FOREACH v_code IN ARRAY ARRAY['pkg_writing_ultimate', 'pkg_speaking_ultimate'] LOOP
        UPDATE "BillingAddOns" SET "Status" = 1, "UpdatedAt" = v_now
        WHERE "Code" = v_code AND "Status" = 0;

        IF FOUND THEN
            UPDATE "BillingAddOnVersions" SET "Status" = 1
            WHERE "Code" = v_code AND "Status" = 0;

            INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
            VALUES (
                'AUD-' || md5(random()::text || clock_timestamp()::text || v_code),
                v_now, 'system', NULL, 'System', 'SkillUltimatePackages', 'BillingAddOn', 'addon_' || v_code,
                json_build_object('code', v_code, 'status', 'Active', 'rule', 'owner-2026-12-06-publish-skill-ultimate')::text);
        END IF;
    END LOOP;
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Forward-only: a published tier may already have buyers; unpublish from Admin > Billing.
    }
}
