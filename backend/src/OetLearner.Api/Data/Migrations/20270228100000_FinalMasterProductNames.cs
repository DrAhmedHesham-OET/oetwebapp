using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final Master brief (owner, 30 Oct 2026): the product names of <c>FULL_PRODUCT_AND_PRICE_REFERENCE.csv</c> and the tier table of the
/// PDF. Classic Full Course + SAMI (per profession), Classic Nursing OET Course, Full OET Course + Website Practice, Complete OET Bundle +
/// TutorBook, and the two upper Crash tiers "Full Crash + 5 Personal Writing Assessments" and "Full Crash + 5 Personal Assessments +
/// TutorBook". Only names (and the one Crash description / bullet that quotes a renamed tier) change; no price, entitlement or visibility.
///
/// <para>Every text change is an exact "still the previous name" match on the plan row, its content package and the admin copy overlay, so
/// an admin's own edit is never overwritten. A new immutable plan version carries the name (checkout reads the public name from the
/// active version). Idempotent: a plan with the audit marker is skipped. Postgres-only SQL, same method as
/// <c>20270227090000_FinalV4CatalogAlignment</c>.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270228100000_FinalMasterProductNames")]
public partial class FinalMasterProductNames : Migration
{
    private const string AuditAction = "FinalMasterProductNames30Oct";

    private static readonly string[] Suffixes = { "medicine", "nursing", "pharmacy", "physiotherapy", "allied-health" };

    // The snapshot column list (same as 20270225100000_FullTutorBookBasicEnglishGift; a new plan column must be added here too).
    private const string VersionColumns =
        "\"Id\", \"PlanId\", \"VersionNumber\", \"Code\", \"Name\", \"Description\", \"Price\", \"Currency\", \"Interval\", " +
        "\"DurationMonths\", \"IsVisible\", \"IsRenewable\", \"TrialDays\", \"DisplayOrder\", \"IncludedCredits\", " +
        "\"IncludedSubtestsJson\", \"EntitlementsJson\", \"Status\", \"ArchivedAt\", \"CreatedByAdminId\", " +
        "\"CreatedByAdminName\", \"CreatedAt\", \"OriginalPriceGbp\", \"AccessDurationDays\", \"WritingAddonsEnabled\", " +
        "\"SpeakingAddonsEnabled\", \"SpeakingPracticeAccessEnabled\", \"TutorBookDiscountEnabled\", \"Profession\", " +
        "\"ProductCategory\", \"DashboardModulesJson\", \"BundledWritingAssessments\", \"BundledSpeakingSessions\", " +
        "\"BundledAiCredits\", \"BundledTutorBook\", \"BundledBasicEnglish\", \"IsDraft\", \"ExtensionAllowed\", " +
        "\"RecallUpdatesEnabled\", \"DeliveryMethod\", \"TelegramInviteUrl\", \"DeliveryInstructions\", \"ContentOverridesJson\", " +
        "\"WebsiteWritingAssessments\", \"WebsiteSpeakingCards\", \"WebsiteListeningExams\", \"WebsiteReadingExams\"";

    private const string VersionSelect =
        "'plan-version-' || md5(random()::text || clock_timestamp()::text || bp.\"Id\"), bp.\"Id\", v_latest + 1, bp.\"Code\", " +
        "bp.\"Name\", bp.\"Description\", bp.\"Price\", bp.\"Currency\", bp.\"Interval\", bp.\"DurationMonths\", bp.\"IsVisible\", " +
        "bp.\"IsRenewable\", bp.\"TrialDays\", bp.\"DisplayOrder\", bp.\"IncludedCredits\", bp.\"IncludedSubtestsJson\", " +
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: owner final master 30 Oct 2026', " +
        "v_now, bp.\"OriginalPriceGbp\", bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", bp.\"BundledAiCredits\", " +
        "bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", " +
        "bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", " +
        "bp.\"WebsiteWritingAssessments\", bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    private const string OldCrashCompleteDescription =
        "Everything in Full Crash + Personal Feedback, PLUS the 2026 TutorBook of Recalls with 10 full recall-based exams.";
    private const string NewCrashCompleteDescription =
        "Everything in Full Crash + 5 Personal Writing Assessments, PLUS the 2026 TutorBook of Recalls with 10 full recall-based exams.";

    // The "What's included" bullets of the linked content packages that quote a renamed tier.
    private static readonly (string Old, string New)[] FeatureReplacements =
    {
        ("\"Everything in Full Crash + Personal Feedback\"", "\"Everything in Full Crash + 5 Personal Writing Assessments\""),
    };

    // code, old name, new name, old description, new description (an empty pair leaves the description alone).
    private static List<(string Code, string OldName, string NewName, string OldDescription, string NewDescription, bool Mint)> Rows()
    {
        var rows = new List<(string, string, string, string, string, bool)>();
        foreach (var suffix in Suffixes)
        {
            rows.Add(($"full-practice-{suffix}", "Full OET Course", "Full OET Course + Website Practice", string.Empty, string.Empty, true));
            rows.Add(($"full-tutorbook-{suffix}", "Complete OET Bundle", "Complete OET Bundle + TutorBook", string.Empty, string.Empty, true));
        }

        rows.Add(("crash-letters", "Full Crash + Personal Feedback", "Full Crash + 5 Personal Writing Assessments", string.Empty, string.Empty, true));
        rows.Add(("crash-complete", "Full Crash + TutorBook", "Full Crash + 5 Personal Assessments + TutorBook", OldCrashCompleteDescription, NewCrashCompleteDescription, true));

        rows.Add(("full-condensed-medicine", "Full Condensed Recorded OET Course - Medicine", "Classic Full Course + SAMI - Medicine", string.Empty, string.Empty, true));
        rows.Add(("full-pharmacy", "Full Pharmacy OET Course", "Classic Full Course + SAMI - Pharmacy", string.Empty, string.Empty, true));
        rows.Add(("full-physiotherapy", "Full Physiotherapy OET Course", "Classic Full Course + SAMI - Physiotherapy", string.Empty, string.Empty, true));
        rows.Add(("full-allied-health", "Full Allied Health Profession OET Course", "Classic Full Course + SAMI - Modified Allied Health", string.Empty, string.Empty, true));
        rows.Add(("full-nursing", "Full Nursing OET Course", "Classic Nursing OET Course", string.Empty, string.Empty, true));

        return rows;
    }

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var values = string.Join(
            ",\n        ",
            Rows().Select(r =>
                $"('{Sql(r.Code)}', '{Sql(r.OldName)}', '{Sql(r.NewName)}', '{Sql(r.OldDescription)}', '{Sql(r.NewDescription)}', {(r.Mint ? "true" : "false")})"));

        var featureChain = "cp.\"ComparisonFeaturesJson\"";
        foreach (var (oldText, newText) in FeatureReplacements)
        {
            featureChain = $"replace({featureChain}, '{Sql(oldText)}', '{Sql(newText)}')";
        }

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    c RECORD;
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    entry jsonb;
    changed boolean := false;
BEGIN
    FOR c IN
        SELECT * FROM (VALUES
        {{values}}
        ) AS t(code, old_name, new_name, old_desc, new_desc, mint)
    LOOP
        SELECT * INTO v_plan FROM "BillingPlans" WHERE "Code" = c.code;
        IF NOT FOUND THEN
            CONTINUE;
        END IF;

        IF EXISTS (
            SELECT 1 FROM "AuditEvents"
            WHERE "Action" = '{{AuditAction}}' AND "ResourceType" = 'BillingPlan' AND "ResourceId" = v_plan."Id") THEN
            CONTINUE;
        END IF;

        UPDATE "BillingPlans" SET
            "Name" = CASE WHEN c.old_name <> '' AND "Name" = c.old_name THEN c.new_name ELSE "Name" END,
            "Description" = CASE WHEN c.old_desc <> '' AND "Description" = c.old_desc THEN c.new_desc ELSE "Description" END,
            "UpdatedAt" = v_now
        WHERE "Id" = v_plan."Id";

        -- The public name and the gift flag are read back from the active version at checkout, so mint a fresh snapshot.
        v_version_id := NULL;
        IF c.mint THEN
            SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest
            FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";

            -- A plan with no snapshot at all is left to the next admin edit; the seeded plans always have v1.
            IF v_latest > 0 THEN
                INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
                SELECT {{VersionSelect}}
                FROM "BillingPlans" bp
                WHERE bp."Id" = v_plan."Id"
                RETURNING "Id" INTO v_version_id;

                UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id
                WHERE "Id" = v_plan."Id";
            END IF;
        END IF;

        -- The linked content package (marketing card + "What's included" bullets).
        UPDATE "ContentPackages" AS cp SET
            "Title" = CASE WHEN c.old_name <> '' AND cp."Title" = c.old_name THEN c.new_name ELSE cp."Title" END,
            "Description" = CASE WHEN c.old_desc <> '' AND cp."Description" = c.old_desc THEN c.new_desc ELSE cp."Description" END,
            "ComparisonFeaturesJson" = {{featureChain}},
            "UpdatedAt" = v_now
        WHERE cp."BillingPlanId" = v_plan."Id";

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingPlan', v_plan."Id",
            json_build_object(
                'code', v_plan."Code",
                'nameBefore', v_plan."Name",
                'newVersionId', v_version_id,
                'rule', 'owner-2026-10-30-final-master-product-names')::text);
    END LOOP;

    -- Admin copy overlay: /v1/catalog/bundles lets an overlay name or description win over the plan row, so a stale entry
    -- (still the previous factory copy) is moved to the final v4 copy. An entry an admin edited is left alone.
    SELECT "CatalogPresentationJson" INTO raw FROM "RuntimeSettings" WHERE "Id" = 'default';
    IF NOT FOUND THEN
        RETURN;
    END IF;

    BEGIN
        doc := COALESCE(NULLIF(btrim(raw), '')::jsonb, '{}'::jsonb);
    EXCEPTION WHEN others THEN
        RETURN;
    END;
    IF jsonb_typeof(doc) <> 'object' THEN
        RETURN;
    END IF;

    wp := COALESCE(doc -> 'websitePackages', '{}'::jsonb);
    bc := COALESCE(wp -> 'byCode', '{}'::jsonb);
    IF jsonb_typeof(wp) <> 'object' OR jsonb_typeof(bc) <> 'object' THEN
        RETURN;
    END IF;

    FOR c IN
        SELECT * FROM (VALUES
        {{values}}
        ) AS t(code, old_name, new_name, old_desc, new_desc, mint)
    LOOP
        entry := bc -> c.code;
        IF entry IS NULL OR jsonb_typeof(entry) <> 'object' THEN
            CONTINUE;
        END IF;

        IF c.old_name <> '' AND (entry ->> 'name') = c.old_name THEN
            entry := jsonb_set(entry, '{name}', to_jsonb(c.new_name::text), true);
            changed := true;
        END IF;
        IF c.old_desc <> '' AND (entry ->> 'description') = c.old_desc THEN
            entry := jsonb_set(entry, '{description}', to_jsonb(c.new_desc::text), true);
            changed := true;
        END IF;

        bc := jsonb_set(bc, ARRAY[c.code], entry, true);
    END LOOP;

    -- Nothing matched (an admin edited every entry, or none exist): leave the stored overlay byte-identical.
    IF NOT changed THEN
        RETURN;
    END IF;

    wp := wp || jsonb_build_object('byCode', bc);
    doc := doc || jsonb_build_object('websitePackages', wp);

    UPDATE "RuntimeSettings"
    SET "CatalogPresentationJson" = doc::text,
        "UpdatedAt" = v_now
    WHERE "Id" = 'default';
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Names are deliberately not reversed by a rollback; copy is edited in Admin > Billing > Pricing > Packages if ever needed.
    }
}
