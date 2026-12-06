using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner brief 5 Dec 2026 (Listening &amp; Reading Pro storefront fix): on the ads landing page the bundle <c>pkg_lr_pro</c> is listed under
/// Individual Skills, not Assessment Packages. The built-in default (<c>AdsLandingService.Defaults</c>) changed in code; a stored
/// <c>AdsLandingSettings</c> row overrides it, so this moves the bundle in a saved config too. Data only, hand-authored, idempotent, Npgsql only.
/// It acts only on a saved config whose Assessment Packages list still carries the bundle (an admin who already moved or removed it is left
/// alone): the bundle is taken out of every assessments list and appended last to every Individual Skills list that lacks it. Nothing else in
/// the saved config, and no billing row, price or access grant, is touched.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270325090000_MoveLrProToIndividualSkillsAds")]
public partial class MoveLrProToIndividualSkillsAds : Migration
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
    v_json jsonb;
    v_new jsonb;
BEGIN
    SELECT "ConfigJson"::jsonb INTO v_json FROM "AdsLandingSettings" WHERE "Id" = 'default';
    IF v_json IS NULL OR jsonb_typeof(v_json -> 'lists') <> 'array' THEN
        RETURN;
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM jsonb_array_elements(v_json -> 'lists') AS l,
             jsonb_array_elements(COALESCE(l -> 'items', '[]'::jsonb)) AS i
        WHERE l ->> 'sectionId' = 'assessments' AND i ->> 'code' = 'pkg_lr_pro') THEN
        RETURN;
    END IF;

    SELECT jsonb_set(v_json, '{lists}', COALESCE(jsonb_agg(
        CASE
            WHEN t.l ->> 'sectionId' = 'assessments' THEN jsonb_set(t.l, '{items}', COALESCE(
                (SELECT jsonb_agg(i) FROM jsonb_array_elements(COALESCE(t.l -> 'items', '[]'::jsonb)) AS i WHERE i ->> 'code' <> 'pkg_lr_pro'),
                '[]'::jsonb))
            WHEN t.l ->> 'sectionId' = 'skills'
                 AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(COALESCE(t.l -> 'items', '[]'::jsonb)) AS i WHERE i ->> 'code' = 'pkg_lr_pro')
                THEN jsonb_set(t.l, '{items}', COALESCE(t.l -> 'items', '[]'::jsonb)
                    || jsonb_build_array(jsonb_build_object('code', 'pkg_lr_pro', 'kind', 'addon', 'label', 'bundle', 'visible', true)))
            ELSE t.l
        END ORDER BY t.ord), '[]'::jsonb))
    INTO v_new
    FROM jsonb_array_elements(v_json -> 'lists') WITH ORDINALITY AS t(l, ord);

    UPDATE "AdsLandingSettings"
    SET "ConfigJson" = v_new::text, "UpdatedAt" = v_now, "UpdatedBy" = 'system'
    WHERE "Id" = 'default';

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || 'ads-lr-pro'),
        v_now, 'system', NULL, 'System', 'ads_landing.settings_migrated', 'AdsLandingSettings', 'default',
        json_build_object('code', 'pkg_lr_pro', 'from', 'assessments', 'to', 'skills', 'rule', 'owner-2026-12-05-lr-pro-individual-skills')::text);
EXCEPTION WHEN OTHERS THEN
    -- A saved config that cannot be read as JSON is left exactly as it is; this move must never fail a deploy.
    RAISE NOTICE 'ads landing page move skipped: %', SQLERRM;
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Forward-only: a saved page config may have been edited since; re-order it in Admin > Marketing > Ads landing page.
    }
}
