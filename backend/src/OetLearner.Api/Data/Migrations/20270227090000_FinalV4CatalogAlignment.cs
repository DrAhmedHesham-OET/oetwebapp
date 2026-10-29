using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final v4 pricing brief (owner, 29 Oct 2026; supersedes the supplementary addendum of the same day).
///
/// <list type="bullet">
/// <item>The Basic English Course is a free gift of Ultimate (GBP 220) ONLY. The five <c>full-tutorbook-*</c> plans (GBP 165,
/// now "Complete OET Bundle") lose <c>BundledBasicEnglish</c> and the <c>BasicEnglish</c> dashboard module for every NEW
/// purchase (a new immutable plan version is made the active one). A subscription that already carries
/// <c>BasicEnglishUnlocked</c> (granted by the earlier addendum, live for less than a day) keeps that stored flag, which still drives
/// its materials and video visibility; the plan-level module and course-content mapping now follow the plan, which no longer lists it.</item>
/// <item>Public names: "Full Course + Practice" becomes "Full OET Course", "Full Course + TutorBook" becomes "Complete OET Bundle",
/// the Crash tiers become "Full Crash Essential" / "Full Crash + Personal Feedback" / "Full Crash + TutorBook". Plan codes,
/// prices, counts and entitlements are untouched.</item>
/// <item>Descriptions follow the three hero posters; the Ultimate description lists the Basic English gift again.</item>
/// </list>
///
/// <para>Every text change is an exact "still the previous factory copy" match on the plan row, its content package and the
/// admin copy overlay, so an admin's own edit is never overwritten. No price, access or credit change. Idempotent: a plan with
/// the audit marker is skipped. Postgres-only SQL, same method as <c>20270225100000_FullTutorBookBasicEnglishGift</c>.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270227090000_FinalV4CatalogAlignment")]
public partial class FinalV4CatalogAlignment : Migration
{
    private const string AuditAction = "FinalV4CatalogAlignment";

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
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: owner final v4 catalogue', " +
        "v_now, bp.\"OriginalPriceGbp\", bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", bp.\"BundledAiCredits\", " +
        "bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", " +
        "bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", " +
        "bp.\"WebsiteWritingAssessments\", bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    // ── Previous factory copy (exact match) and the final v4 copy ─────────────────────────────────────────────
    private const string OldFullPracticeName = "Full Course + Practice";
    private const string NewFullPracticeName = "Full OET Course";
    private const string OldFullPracticeDescription =
        "A complete recorded OET course with 5 personal Writing Letter Assessments, 1 private Speaking session, plus Writing and Speaking practice on our website.";
    private const string NewFullPracticeDescription =
        "A complete recorded OET course with 5 personal Writing letters by Dr Ahmed Hesham, 1 private Speaking session with an Expert Tutor and website practice (Writing, Speaking and, for Computer-Based candidates, Listening and Reading exams).";

    private const string OldFullTutorBookName = "Full Course + TutorBook";
    private const string NewFullTutorBookName = "Complete OET Bundle";
    private const string OldFullTutorBookDescription =
        "Everything in the Full Course + Website Practice, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates.";
    private const string NewFullTutorBookDescription =
        "Everything in the Full OET Course, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates.";

    private const string OldUltimateDescription =
        "Everything in the Full Course + TutorBook, plus unlimited eligible website practice and SAMI 24/7 for 12 months.";
    private const string NewUltimateDescription =
        "Everything in the Complete OET Bundle, plus unlimited eligible website practice, the Basic English Course as a free gift and SAMI 24/7 for 12 months.";

    private const string OldCrashEssentialDescription = "Full Recorded Crash Course + Website Practice";
    private const string NewCrashEssentialDescription =
        "Full recorded Crash Course plus website practice: 4 Writing assessments, 4 Speaking Cards and, for Computer-Based candidates, 6 Listening and 6 Reading exams.";
    private const string OldCrashLettersDescription =
        "Everything in Crash Essential, PLUS 5 Personal Writing Letter Assessments by Dr Ahmed Hesham";
    private const string NewCrashLettersDescription =
        "Everything in Full Crash Essential, PLUS 5 personal Writing letters assessed by Dr Ahmed Hesham.";
    private const string OldCrashCompleteDescription =
        "Everything in Crash + Personal Feedback, PLUS the 2026 TutorBook of Recalls with 10 full exams";
    private const string NewCrashCompleteDescription =
        "Everything in Full Crash + Personal Feedback, PLUS the 2026 TutorBook of Recalls with 10 full recall-based exams.";

    // The "What's included" bullets of the linked content packages (the seed's comparisonFeatures), old text to new text.
    private static readonly (string Old, string New)[] FeatureReplacements =
    {
        ("5 Personal Writing Letter Assessments - Corrected by Dr Ahmed Hesham", "5 Personal Writing Letters - Personally assessed by Dr Ahmed Hesham"),
        ("1 Private Speaking Session - With an expert tutor", "1 Private Speaking Session with an Expert Tutor"),
        ("8 Writing Assessments on our website", "8 Website Writing Assessments"),
        ("8 Speaking Cards on our website", "8 Website Speaking Cards - Live Virtual Patient Speaking Practice"),
        ("12 Listening Exams on our website - Computer-Based", "12 Website Listening Exams - Computer-Based"),
        ("12 Reading Exams on our website - Computer-Based", "12 Website Reading Exams - Computer-Based"),
        ("4 Writing Assessments on our website", "4 Website Writing Assessments"),
        ("4 Speaking Cards on our website", "4 Website Speaking Cards - Live Virtual Patient Speaking Practice"),
        ("6 Listening Exams on our website - Computer-Based", "6 Website Listening Exams - Computer-Based"),
        ("6 Reading Exams on our website - Computer-Based", "6 Website Reading Exams - Computer-Based"),
        ("\"Everything in Crash Essential\"", "\"Everything in Full Crash Essential\""),
        // The two "... + ..." bullets are rewritten by the catalogue seeder (it stores "+" escaped, so an exact match here would never hit).
    };

    // code, old name, new name, old description, new description, mint a new plan version (the plans whose entitlement changed or
    // whose public name is read back from the version at checkout). Ultimate only gets its description restated.
    private static List<(string Code, string OldName, string NewName, string OldDescription, string NewDescription, bool Mint)> Rows()
    {
        var rows = new List<(string, string, string, string, string, bool)>();
        foreach (var suffix in Suffixes)
        {
            rows.Add(($"full-practice-{suffix}", OldFullPracticeName, NewFullPracticeName, OldFullPracticeDescription, NewFullPracticeDescription, true));
            rows.Add(($"full-tutorbook-{suffix}", OldFullTutorBookName, NewFullTutorBookName, OldFullTutorBookDescription, NewFullTutorBookDescription, true));
        }

        rows.Add(("crash-essential", "Crash Essential", "Full Crash Essential", OldCrashEssentialDescription, NewCrashEssentialDescription, true));
        rows.Add(("crash-letters", "Crash + 5 Letters", "Full Crash + Personal Feedback", OldCrashLettersDescription, NewCrashLettersDescription, true));
        rows.Add(("crash-complete", "Crash + TutorBook", "Full Crash + TutorBook", OldCrashCompleteDescription, NewCrashCompleteDescription, true));

        foreach (var suffix in Suffixes)
        {
            rows.Add(($"ultimate-{suffix}", string.Empty, string.Empty, OldUltimateDescription, NewUltimateDescription, false));
        }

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
    v_modules text;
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

        -- Basic English is a gift of Ultimate only: the 165 tier loses the flag and the module (explicit, non-empty list only).
        v_modules := NULL;
        IF lower(c.code) LIKE 'full-tutorbook-%' THEN
            BEGIN
                IF jsonb_array_length(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb) > 0 THEN
                    SELECT COALESCE(jsonb_agg(e ORDER BY o), '[]'::jsonb)::text INTO v_modules
                    FROM jsonb_array_elements_text(COALESCE(NULLIF(v_plan."DashboardModulesJson", ''), '[]')::jsonb) WITH ORDINALITY AS a(e, o)
                    WHERE e <> 'BasicEnglish';
                END IF;
            EXCEPTION WHEN others THEN
                v_modules := NULL;
            END;
        END IF;

        UPDATE "BillingPlans" SET
            "Name" = CASE WHEN c.old_name <> '' AND "Name" = c.old_name THEN c.new_name ELSE "Name" END,
            "Description" = CASE WHEN "Description" = c.old_desc THEN c.new_desc ELSE "Description" END,
            "BundledBasicEnglish" = CASE WHEN lower(c.code) LIKE 'full-tutorbook-%' THEN false ELSE "BundledBasicEnglish" END,
            "DashboardModulesJson" = COALESCE(v_modules, "DashboardModulesJson"),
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
            "Description" = CASE WHEN cp."Description" = c.old_desc THEN c.new_desc ELSE cp."Description" END,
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
                'basicEnglishBefore', v_plan."BundledBasicEnglish",
                'newVersionId', v_version_id,
                'rule', 'owner-2026-10-29-final-v4-basic-english-ultimate-only')::text);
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
        IF (entry ->> 'description') = c.old_desc THEN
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
        // Entitlement grants and copy are deliberately not reversed: a gift a candidate may already be using is not revoked by a
        // rollback, and copy is edited in Admin > Billing > Pricing > Packages if ever needed.
    }
}
