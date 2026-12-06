using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner brief 6 Dec 2026 (package placement, Faisal): on the ads landing page (go.*) Assessment Packages lists Writing Ultimate and Speaking
/// Ultimate in the slots of Writing Pro and Speaking Pro, and Listening &amp; Reading Pro (<c>pkg_lr_pro</c>) moves back out of Individual Skills
/// into Assessment Packages. The built-in default (<c>AdsLandingService.Defaults</c>) changed in code; a stored <c>AdsLandingSettings</c> row
/// overrides it, so this applies the same change to a saved config. Data only, hand-authored, idempotent, Npgsql only.
/// In every saved Assessment Packages list: the Pro item becomes the matching Ultimate in the same position (label and visibility kept; just
/// dropped when the Ultimate is already listed), and <c>pkg_lr_pro</c> is appended last to every Computer-Based or all-format list that lacks it
/// and has room (seven visible items at most). It is never added to a Paper-Based list. It is removed from every Individual Skills list.
/// No product is deactivated or deleted, and no billing row, price, entitlement or learner access is touched.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270326090000_PlaceUltimatesAndLrProInAssessmentsAds")]
public partial class PlaceUltimatesAndLrProInAssessmentsAds : Migration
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
    v_lists jsonb := '[]'::jsonb;
    v_l jsonb;
    v_items jsonb;
    v_out jsonb;
    v_item jsonb;
    v_code text;
    v_section text;
    v_visible int;
BEGIN
    SELECT "ConfigJson"::jsonb INTO v_json FROM "AdsLandingSettings" WHERE "Id" = 'default';
    IF v_json IS NULL OR COALESCE(jsonb_typeof(v_json -> 'lists'), '') <> 'array' THEN
        RETURN;
    END IF;

    FOR v_l IN SELECT t.value FROM jsonb_array_elements(v_json -> 'lists') WITH ORDINALITY AS t(value, ord) ORDER BY t.ord LOOP
        v_section := v_l ->> 'sectionId';
        v_items := COALESCE(v_l -> 'items', '[]'::jsonb);
        v_out := '[]'::jsonb;

        IF v_section = 'skills' THEN
            FOR v_item IN SELECT t.value FROM jsonb_array_elements(v_items) WITH ORDINALITY AS t(value, ord) ORDER BY t.ord LOOP
                IF v_item ->> 'code' <> 'pkg_lr_pro' THEN
                    v_out := v_out || jsonb_build_array(v_item);
                END IF;
            END LOOP;
            v_l := jsonb_set(v_l, '{items}', v_out);
        ELSIF v_section = 'assessments' THEN
            FOR v_item IN SELECT t.value FROM jsonb_array_elements(v_items) WITH ORDINALITY AS t(value, ord) ORDER BY t.ord LOOP
                v_code := v_item ->> 'code';
                IF v_code IN ('pkg_writing_pro', 'pkg_speaking_pro') THEN
                    v_code := CASE v_code WHEN 'pkg_writing_pro' THEN 'pkg_writing_ultimate' ELSE 'pkg_speaking_ultimate' END;
                    IF EXISTS (SELECT 1 FROM jsonb_array_elements(v_items) AS i WHERE i ->> 'code' = v_code) THEN
                        CONTINUE;
                    END IF;
                    v_item := jsonb_set(v_item, '{code}', to_jsonb(v_code));
                END IF;
                v_out := v_out || jsonb_build_array(v_item);
            END LOOP;

            IF COALESCE(v_l ->> 'format', 'all') <> 'paper'
               AND NOT EXISTS (SELECT 1 FROM jsonb_array_elements(v_out) AS i WHERE i ->> 'code' = 'pkg_lr_pro') THEN
                SELECT count(*) INTO v_visible FROM jsonb_array_elements(v_out) AS i WHERE COALESCE((i ->> 'visible')::boolean, true);
                v_out := v_out || jsonb_build_array(jsonb_build_object('code', 'pkg_lr_pro', 'kind', 'addon', 'label', 'bundle', 'visible', v_visible < 7));
            END IF;
            v_l := jsonb_set(v_l, '{items}', v_out);
        END IF;

        v_lists := v_lists || jsonb_build_array(v_l);
    END LOOP;

    IF v_lists = (v_json -> 'lists') THEN
        RETURN;
    END IF;

    UPDATE "AdsLandingSettings"
    SET "ConfigJson" = jsonb_set(v_json, '{lists}', v_lists)::text, "UpdatedAt" = v_now, "UpdatedBy" = 'system'
    WHERE "Id" = 'default';

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || 'ads-ultimates-lr-pro'),
        v_now, 'system', NULL, 'System', 'ads_landing.settings_migrated', 'AdsLandingSettings', 'default',
        json_build_object('rule', 'owner-2026-12-06-package-placement', 'assessments', 'Writing Ultimate + Speaking Ultimate replace the Pro listings; pkg_lr_pro added (Computer-Based)', 'skills', 'pkg_lr_pro removed')::text);
EXCEPTION WHEN OTHERS THEN
    -- A saved config that cannot be read as JSON is left exactly as it is; this move must never fail a deploy.
    RAISE NOTICE 'ads landing page placement skipped: %', SQLERRM;
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Forward-only: a saved page config may have been edited since; re-order it in Admin > Marketing > Ads landing page.
    }
}
