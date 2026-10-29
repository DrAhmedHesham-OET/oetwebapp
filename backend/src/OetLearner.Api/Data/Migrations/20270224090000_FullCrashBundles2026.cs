using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Full Course and Crash Course bundles (owner brief "Final Pricing and Access Implementation Brief", 28 Oct 2026;
/// contract: <c>docs/FULL-CRASH-BUNDLES-2026-10-29.md</c>). Hand-authored, additive, Postgres-only data SQL.
///
/// <list type="number">
/// <item>Schema: four <c>integer NOT NULL DEFAULT 0</c> website-practice counters on <c>BillingPlans</c> and
/// <c>BillingPlanVersions</c> (<c>WebsiteWritingAssessments</c>, <c>WebsiteSpeakingCards</c>,
/// <c>WebsiteListeningExams</c>, <c>WebsiteReadingExams</c>). They are numbers of assessments / exams, not credits.</item>
/// <item>Ten Full plans (<c>full-practice-*</c> GBP 140, <c>full-tutorbook-*</c> GBP 165, five course categories) and
/// three Crash plans (<c>crash-essential</c> 75, <c>crash-letters</c> 100, <c>crash-complete</c> 125) with an active
/// v1 snapshot each. Dashboard modules, entitlements, delivery method, recall flag and content overrides are copied
/// from the sibling course row of that category, so the new plans behave like the Full / Crash course they extend;
/// Basic English, the AI companion (Sami) and mocks are never granted by these rows. Visible and Active at once.</item>
/// <item>The five <c>ultimate-*</c> plans: 5 personal letters (was 3), the brief's description, visible and Active, plus
/// one new active version snapshot each (the old snapshot is kept; existing subscriptions keep their own counters, so
/// no balance is backfilled). Their overlay entries and linked content packages get the same description, "5" in
/// place of "3 personal Writing" wording, and lose the "Computer-Based Exams Only" chip / badge.</item>
/// <item>Admin copy overlay (<c>RuntimeSettings.CatalogPresentationJson</c> websitePackages) for the 13 new codes,
/// and a "Previous offer" badge on the legacy <c>crash-course</c>, <c>crash-3letters</c>, <c>crash-5letters</c>
/// entries. Existing admin edits win; no price or entitlement of any old plan is touched.</item>
/// <item>TutorBook wording "8 full exams" becomes "10 full recall-based exams" on live plan / add-on rows, their
/// snapshots, the linked content packages and the overlay.</item>
/// </list>
///
/// <para>
/// Idempotent: every insert is guarded by its own existence check, the Ultimate step by an audit marker, the overlay
/// merge keeps existing values and the text rewrite finds nothing on a second run. Same method as
/// <c>20270202090000_SeedUltimateOetCourse</c>, <c>20270205090000_AlignUltimateContentOverridesWithFullCourse</c>,
/// <c>20270214090000_UltimateBasicEnglishGift</c> and <c>20270127090000_PackageCopyOverhaulCoursesAndMocks</c>.
/// No Designer file (hand-authored since 2027-01-01); the model snapshot carries the new columns.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270224090000_FullCrashBundles2026")]
public partial class FullCrashBundles2026 : Migration
{
    private const string UltimateAction = "UltimateFiveLettersAndLive";

    private static readonly string[] PlanTables = { "BillingPlans", "BillingPlanVersions" };

    private static readonly string[] WebsiteColumns =
    {
        "WebsiteWritingAssessments", "WebsiteSpeakingCards", "WebsiteListeningExams", "WebsiteReadingExams",
    };

    // ── Public copy (brief, verbatim; see the contract section 6) ─────────────────────────────────
    private const string FullPracticeName = "Full Course + Practice";
    private const string FullPracticeDescription =
        "A complete recorded OET course with 5 personal Writing Letter Assessments, 1 private Speaking session, plus Writing and Speaking practice on our website.";
    private const string FullPracticeFormat =
        "Recorded course, personal Writing letter assessments, a private Speaking session and practice on our website";
    private const string FullPracticeBestFor =
        "Candidates who want the complete recorded course with personal feedback and plenty of Writing and Speaking practice.";

    private const string FullTutorBookName = "Full Course + TutorBook";
    private const string FullTutorBookDescription =
        "Everything in the Full Course + Website Practice, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates.";
    private const string FullTutorBookFormat =
        "Recorded course, personal feedback, website practice and the 2026 TutorBook of Recalls";
    private const string FullTutorBookBestFor =
        "Candidates who want everything in the Full Course plus the recall-based TutorBook with permanent updates.";

    private const string CrashEssentialName = "Crash Essential";
    private const string CrashEssentialDescription = "Full Recorded Crash Course + Website Practice";
    private const string CrashEssentialFormat =
        "Recorded Crash Course plus Writing, Speaking, Listening and Reading practice on our website";
    private const string CrashEssentialBestFor =
        "Candidates with limited time who want focused preparation across all four sub-tests.";

    private const string CrashLettersName = "Crash + 5 Letters";
    private const string CrashLettersDescription =
        "Everything in Crash Essential, PLUS 5 Personal Writing Letter Assessments by Dr Ahmed Hesham";
    private const string CrashLettersFormat =
        "Recorded Crash Course, 5 personal Writing letter assessments and website practice";
    private const string CrashLettersBestFor =
        "Crash-course candidates who want personal Writing feedback from Dr Ahmed Hesham.";

    private const string CrashCompleteName = "Crash + TutorBook";
    private const string CrashCompleteDescription =
        "Everything in Crash + Personal Feedback, PLUS the 2026 TutorBook of Recalls with 10 full exams";
    private const string CrashCompleteFormat =
        "Recorded Crash Course, 5 personal Writing letters, website practice and the 2026 TutorBook of Recalls";
    private const string CrashCompleteBestFor =
        "Crash-course candidates who want personal feedback and the recall-based TutorBook with permanent updates.";

    // Ultimate (brief, verbatim): the top tier of the Full Course ladder. Written to the plan rows AND to the overlay,
    // because /v1/catalog/bundles lets the overlay's name and description win over the plan row.
    private const string UltimateDescription =
        "Everything in the Full Course + TutorBook, plus unlimited eligible website practice, the Basic English Course gift and SAMI 24/7 for 12 months.";

    private static readonly string[] UltimateCodes =
    {
        "ultimate-medicine", "ultimate-nursing", "ultimate-pharmacy", "ultimate-physiotherapy", "ultimate-allied-health",
    };

    // Modules a new row must carry whatever its sibling course lists. Basic English, the AI companion (Sami) and
    // mocks are removed from the copied list: the brief reserves them for Ultimate / separate purchases.
    private static readonly string[] FullModules =
    {
        "Listening", "Reading", "Writing", "Speaking", "MaterialsLibrary", "VideoLibrary", "WritingAssessments",
        "SpeakingSession", "AiPractice", "Recalls", "Addons",
    };

    private static readonly string[] CrashModules =
    {
        "Listening", "Reading", "Writing", "Speaking", "MaterialsLibrary", "VideoLibrary", "AiPractice", "Recalls", "Addons",
    };

    private static readonly string[] BookModules = { "TutorBook", "AudioScripts", "Updates" };

    /// <summary>One new plan. A null <see cref="Profession"/> / <see cref="ProductCategory"/> is copied from the sibling.</summary>
    private sealed record Sku(
        string Code,
        string Name,
        string Description,
        int Price,
        string Profession,
        string ProductCategory,
        string Sibling,
        int DisplayOrder,
        int Letters,
        int Sessions,
        bool TutorBook,
        int WebsiteWriting,
        int WebsiteSpeaking,
        int WebsiteListening,
        int WebsiteReading,
        string[] RequiredModules,
        string FormatLine,
        string BestFor,
        bool Recommended);

    // (code suffix, profession, practice sibling, tutorbook sibling, practice DisplayOrder, tutorbook DisplayOrder).
    // The display orders interleave just before the matching Ultimate row (10, 20, 25, 30, 40).
    private static readonly (string Suffix, string Profession, string PracticeSibling, string BookSibling, int PracticeOrder, int BookOrder)[] FullFamilies =
    {
        ("medicine", "medicine", "full-condensed-medicine", "full-condensed-medicine-tbook", 2, 4),
        ("nursing", "nursing", "full-nursing", "full-nursing-premium", 12, 14),
        ("pharmacy", "pharmacy", "full-pharmacy", "full-pharmacy", 22, 24),
        ("physiotherapy", "physiotherapy", "full-physiotherapy", "full-physiotherapy", 26, 28),
        ("allied-health", "other-allied-health", "full-allied-health", "full-allied-health", 36, 38),
    };

    private static List<Sku> BuildSkus()
    {
        var skus = new List<Sku>();
        foreach (var (suffix, profession, practiceSibling, bookSibling, practiceOrder, bookOrder) in FullFamilies)
        {
            skus.Add(new Sku(
                "full-practice-" + suffix, FullPracticeName, FullPracticeDescription, 140, profession, "full_course",
                practiceSibling, practiceOrder, 5, 1, false, 8, 8, 12, 12, FullModules,
                FullPracticeFormat, FullPracticeBestFor, false));
            skus.Add(new Sku(
                "full-tutorbook-" + suffix, FullTutorBookName, FullTutorBookDescription, 165, profession, "full_course",
                bookSibling, bookOrder, 5, 1, true, 8, 8, 12, 12, FullModules.Concat(BookModules).ToArray(),
                FullTutorBookFormat, FullTutorBookBestFor, true));
        }

        // Crash: all categories; ProductCategory / Profession / delivery / modules follow the existing crash-course row.
        skus.Add(new Sku(
            "crash-essential", CrashEssentialName, CrashEssentialDescription, 75, null, null,
            "crash-course", 280, 0, 0, false, 4, 4, 6, 6, CrashModules,
            CrashEssentialFormat, CrashEssentialBestFor, false));
        skus.Add(new Sku(
            "crash-letters", CrashLettersName, CrashLettersDescription, 100, null, null,
            "crash-course", 285, 5, 0, false, 4, 4, 6, 6, CrashModules.Append("WritingAssessments").ToArray(),
            CrashLettersFormat, CrashLettersBestFor, false));
        skus.Add(new Sku(
            "crash-complete", CrashCompleteName, CrashCompleteDescription, 125, null, null,
            "crash-course", 290, 5, 0, true, 4, 4, 6, 6, CrashModules.Append("WritingAssessments").Concat(BookModules).ToArray(),
            CrashCompleteFormat, CrashCompleteBestFor, true));
        return skus;
    }

    // Longest / most specific phrase first. Fixed phrases only, so every other word an admin may have edited stays.
    private static readonly (string Old, string New)[] TutorBookReplacements =
    {
        ("built around 8 full exams covering Listening, Reading, Writing and Speaking",
         "built around 10 full recall-based exams covering Listening, Reading, Writing and Speaking"),
        ("8 full 2026 recall-based OET exams covering Listening, Reading, Writing and Speaking",
         "10 full 2026 recall-based OET exams covering Listening, Reading, Writing and Speaking"),
        ("built around eight full exams", "built around 10 full recall-based exams"),
        ("eight full 2026 recall-based OET exams", "10 full 2026 recall-based OET exams"),
    };

    private static readonly (string Table, string Column)[] TutorBookTargets =
    {
        ("RuntimeSettings", "CatalogPresentationJson"),
        ("BillingPlans", "Description"),
        ("BillingPlanVersions", "Description"),
        ("BillingAddOns", "Description"),
        ("BillingAddOnVersions", "Description"),
        ("ContentPackages", "Description"),
        ("ContentPackages", "ComparisonFeaturesJson"),
    };

    // The snapshot column list shared by every version insert below (a new column must be added here too).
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

    /// <summary>The select list that fills <see cref="VersionColumns"/> from a <c>BillingPlans</c> row aliased <c>bp</c>.</summary>
    private static string VersionSelect(string idExpr, string versionNumberExpr, string createdAtExpr, string createdByAdminId, string createdByAdminName) =>
        $"{idExpr}, bp.\"Id\", {versionNumberExpr}, bp.\"Code\", bp.\"Name\", bp.\"Description\", bp.\"Price\", bp.\"Currency\", " +
        "bp.\"Interval\", bp.\"DurationMonths\", bp.\"IsVisible\", bp.\"IsRenewable\", bp.\"TrialDays\", bp.\"DisplayOrder\", " +
        "bp.\"IncludedCredits\", bp.\"IncludedSubtestsJson\", bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", " +
        $"{createdByAdminId}, {createdByAdminName}, {createdAtExpr}, bp.\"OriginalPriceGbp\", " +
        "bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", " +
        "bp.\"BundledAiCredits\", bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", " +
        "bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", " +
        "bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", bp.\"WebsiteWritingAssessments\", " +
        "bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var npgsql = ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase);

        // 1. Schema. ADD COLUMN IF NOT EXISTS keeps a re-run (or a column added by hand) harmless.
        foreach (var table in PlanTables)
        {
            foreach (var column in WebsiteColumns)
            {
                if (npgsql)
                {
                    migrationBuilder.Sql(
                        $"ALTER TABLE \"{table}\" ADD COLUMN IF NOT EXISTS \"{column}\" integer NOT NULL DEFAULT 0;");
                }
                else
                {
                    migrationBuilder.AddColumn<int>(name: column, table: table, type: "integer", nullable: false, defaultValue: 0);
                }
            }
        }

        if (!npgsql)
        {
            return;
        }

        var skus = BuildSkus();

        // 2. The 13 new plans and their v1 snapshots.
        foreach (var sku in skus)
        {
            migrationBuilder.Sql(InsertPlanSql(sku));
        }

        // 3. The five Ultimate plans: 5 personal letters, live, and a fresh active version.
        migrationBuilder.Sql(UltimateSql());

        // 4. Per-plan video / Materials folder overrides, copied onto each new plan only where it has none yet.
        foreach (var sku in skus)
        {
            var code = Sql(sku.Code);
            var sibling = Sql(sku.Sibling);
            migrationBuilder.Sql($$"""
UPDATE "BillingPlans" AS u
SET "ContentOverridesJson" = f."ContentOverridesJson", "UpdatedAt" = now()
FROM "BillingPlans" AS f
WHERE u."Code" = '{{code}}' AND f."Code" = '{{sibling}}'
  AND (u."ContentOverridesJson" IS NULL OR btrim(u."ContentOverridesJson") IN ('', '{}'))
  AND f."ContentOverridesJson" IS NOT NULL AND btrim(f."ContentOverridesJson") NOT IN ('', '{}');
""");
            migrationBuilder.Sql($$"""
UPDATE "BillingPlanVersions" AS v
SET "ContentOverridesJson" = p."ContentOverridesJson"
FROM "BillingPlans" AS p
WHERE v."PlanId" = p."Id" AND p."Code" = '{{code}}'
  AND (v."ContentOverridesJson" IS NULL OR btrim(v."ContentOverridesJson") IN ('', '{}'))
  AND p."ContentOverridesJson" IS NOT NULL AND btrim(p."ContentOverridesJson") NOT IN ('', '{}');
""");
        }

        // 5. Admin copy overlay: the 13 new entries + the "Previous offer" badge on the three legacy Crash plans.
        migrationBuilder.Sql(OverlaySql(skus));

        // The linked content packages of the Ultimate plans carry the same description and "What's included" bullets.
        var ultimateDescription = Sql(UltimateDescription);
        migrationBuilder.Sql($$"""
UPDATE "ContentPackages" AS cp
SET "Description" = '{{ultimateDescription}}', "UpdatedAt" = now()
FROM "BillingPlans" AS bp
WHERE cp."BillingPlanId" = bp."Id" AND lower(bp."Code") LIKE 'ultimate-%'
  AND cp."Description" <> '{{ultimateDescription}}';
""");
        migrationBuilder.Sql("""
UPDATE "ContentPackages" AS cp
SET "ComparisonFeaturesJson" = replace(cp."ComparisonFeaturesJson", '3 Writing Letters Personally Assessed', '5 Writing Letters Personally Assessed'),
    "UpdatedAt" = now()
FROM "BillingPlans" AS bp
WHERE cp."BillingPlanId" = bp."Id" AND lower(bp."Code") LIKE 'ultimate-%'
  AND cp."ComparisonFeaturesJson" LIKE '%3 Writing Letters Personally Assessed%';
""");

        // 6. TutorBook: 8 exams became 10 recall-based exams.
        foreach (var (table, column) in TutorBookTargets)
        {
            var expression = $"\"{column}\"";
            foreach (var (oldText, newText) in TutorBookReplacements)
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
        // Deliberately not reversed: a learner may already own one of the new plans, the counters are plain
        // additive columns, and the previous wording is no longer canonical. Hide a plan in Admin > Billing >
        // Pricing instead.
    }

    private static string InsertPlanSql(Sku s)
    {
        var code = Sql(s.Code);
        var name = Sql(s.Name);
        var description = Sql(s.Description);
        var sibling = Sql(s.Sibling);
        var requiredJson = Sql(JsonSerializer.Serialize(s.RequiredModules));
        var price = s.Price.ToString(CultureInfo.InvariantCulture);
        var category = s.ProductCategory is null
            ? "COALESCE(NULLIF(btrim(v_category), ''), 'crash_course')"
            : $"'{Sql(s.ProductCategory)}'";
        var profession = s.Profession is null
            ? "COALESCE(NULLIF(btrim(v_profession), ''), 'all')"
            : $"'{Sql(s.Profession)}'";
        var tutorBook = s.TutorBook ? "true" : "false";
        var versionSelect = VersionSelect("v_version_id", "1", "now()", "'system:full-crash-bundles-2026'", "'System: owner Full and Crash bundles'");

        // Status 1 = BillingPlanStatus.Active. The row is visible at once (the owner's brief goes live with the
        // bundles). Basic English / Sami / mocks are never part of these rows.
        return $$"""
DO $migration$
DECLARE
    v_plan_id text := 'plan_{{code}}';
    v_version_id text := 'planv_{{code}}_v1';
    v_src_modules text;
    v_entitlements text;
    v_subtests text;
    v_delivery text;
    v_telegram text;
    v_instructions text;
    v_recall boolean;
    v_category text;
    v_profession text;
    v_base jsonb;
    v_modules text;
BEGIN
    IF EXISTS (SELECT 1 FROM "BillingPlans" WHERE "Code" = '{{code}}' OR "Id" = v_plan_id) THEN
        RETURN;
    END IF;

    SELECT "DashboardModulesJson", "EntitlementsJson", "IncludedSubtestsJson", "DeliveryMethod",
           "TelegramInviteUrl", "DeliveryInstructions", "RecallUpdatesEnabled", "ProductCategory", "Profession"
    INTO v_src_modules, v_entitlements, v_subtests, v_delivery,
         v_telegram, v_instructions, v_recall, v_category, v_profession
    FROM "BillingPlans" WHERE "Code" = '{{sibling}}' LIMIT 1;

    BEGIN
        v_base := COALESCE(NULLIF(btrim(v_src_modules), ''), '[]')::jsonb;
        IF jsonb_typeof(v_base) <> 'array' OR jsonb_array_length(v_base) = 0 THEN
            v_base := '{{requiredJson}}'::jsonb;
        END IF;
    EXCEPTION WHEN others THEN
        v_base := '{{requiredJson}}'::jsonb;
    END;

    SELECT COALESCE(jsonb_agg(x.m ORDER BY x.ord), '[]'::jsonb)::text INTO v_modules
    FROM (
        SELECT u.m, MIN(u.ord) AS ord
        FROM (
            SELECT e AS m, o::integer AS ord
            FROM jsonb_array_elements_text(v_base) WITH ORDINALITY AS a(e, o)
            WHERE e NOT IN ('BasicEnglish', 'AiCompanion', 'Mocks')
            UNION ALL
            SELECT r AS m, 1000 + i::integer AS ord
            FROM jsonb_array_elements_text('{{requiredJson}}'::jsonb) WITH ORDINALITY AS q(r, i)
        ) u
        GROUP BY u.m
    ) x;

    INSERT INTO "BillingPlans" (
        "Id", "Code", "Name", "Description", "Price", "OriginalPriceGbp", "Currency", "Interval",
        "DurationMonths", "AccessDurationDays", "IsVisible", "IsRenewable", "IsDraft", "TrialDays",
        "DisplayOrder", "IncludedCredits", "DiagnosticMockEntitlement", "IncludedSubtestsJson",
        "EntitlementsJson", "DashboardModulesJson", "ActiveVersionId", "LatestVersionId",
        "ActiveSubscribers", "Status", "ProductCategory", "Profession", "WritingAddonsEnabled",
        "SpeakingAddonsEnabled", "SpeakingPracticeAccessEnabled", "TutorBookDiscountEnabled",
        "BundledWritingAssessments", "BundledSpeakingSessions", "BundledAiCredits", "BundledTutorBook",
        "BundledBasicEnglish", "ExtensionAllowed", "RecallUpdatesEnabled", "DeliveryMethod",
        "TelegramInviteUrl", "DeliveryInstructions", "ArchivedAt",
        "WebsiteWritingAssessments", "WebsiteSpeakingCards", "WebsiteListeningExams", "WebsiteReadingExams",
        "CreatedAt", "UpdatedAt"
    ) VALUES (
        v_plan_id, '{{code}}', '{{name}}', '{{description}}', {{price}}, NULL, 'GBP', 'one_time',
        6, 180, true, false, false, 0,
        {{s.DisplayOrder}}, 0, 'one_per_lifetime', COALESCE(NULLIF(btrim(v_subtests), ''), '[]'),
        COALESCE(NULLIF(btrim(v_entitlements), ''), '{}'), v_modules, v_version_id, v_version_id,
        0, 1, {{category}}, {{profession}}, true,
        true, true, false,
        {{s.Letters}}, {{s.Sessions}}, 0, {{tutorBook}},
        false, false, COALESCE(v_recall, true), COALESCE(NULLIF(btrim(v_delivery), ''), 'automatic_web'),
        v_telegram, v_instructions, NULL,
        {{s.WebsiteWriting}}, {{s.WebsiteSpeaking}}, {{s.WebsiteListening}}, {{s.WebsiteReading}},
        now(), now()
    );

    INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
    SELECT {{versionSelect}}
    FROM "BillingPlans" bp
    WHERE bp."Id" = v_plan_id
      AND NOT EXISTS (SELECT 1 FROM "BillingPlanVersions" WHERE "Id" = v_version_id);
END
$migration$;
""";
    }

    private static string UltimateSql()
    {
        var baseline = MintVersionSql("1", "COALESCE(bp.\"CreatedAt\", v_now)");
        var next = MintVersionSql("v_latest + 1", "v_now");
        var description = Sql(UltimateDescription);

        // The plan row is changed first, so the new snapshot carries 5 letters / visible / Active. An old
        // snapshot is never edited; a plan with no snapshot yet gets a baseline of its pre-change state first.
        return $$"""
DO $migration$
DECLARE
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
BEGIN
    FOR v_plan IN
        SELECT * FROM "BillingPlans" WHERE lower("Code") LIKE 'ultimate-%' ORDER BY "Code"
    LOOP
        IF EXISTS (
            SELECT 1 FROM "AuditEvents"
            WHERE "Action" = '{{UltimateAction}}' AND "ResourceType" = 'BillingPlan' AND "ResourceId" = v_plan."Id") THEN
            CONTINUE;
        END IF;

        SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest
        FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";

        IF v_latest = 0 THEN
            {{baseline}}
            v_latest := 1;
        END IF;

        UPDATE "BillingPlans" SET
            "BundledWritingAssessments" = 5,
            "Description" = '{{description}}',
            "IsVisible" = true,
            "IsDraft" = false,
            "Status" = 1,
            "ArchivedAt" = NULL,
            "UpdatedAt" = v_now
        WHERE "Id" = v_plan."Id";

        {{next}}

        UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id
        WHERE "Id" = v_plan."Id";

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', '{{UltimateAction}}', 'BillingPlan', v_plan."Id",
            json_build_object(
                'code', v_plan."Code",
                'lettersBefore', v_plan."BundledWritingAssessments",
                'lettersAfter', 5,
                'visibleBefore', v_plan."IsVisible",
                'newVersionId', v_version_id,
                'rule', 'owner-2026-10-28-full-crash-bundles')::text);
    END LOOP;
END
$migration$;
""";
    }

    /// <summary>INSERT ... SELECT that snapshots the CURRENT plan row into a new version and returns its id.</summary>
    private static string MintVersionSql(string versionNumberExpr, string createdAtExpr)
    {
        var select = VersionSelect(
            "'plan-version-' || md5(random()::text || clock_timestamp()::text || bp.\"Id\")",
            versionNumberExpr,
            createdAtExpr,
            "NULL",
            "'System: owner Full and Crash bundles'");
        return $$"""
INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
            SELECT {{select}}
            FROM "BillingPlans" bp
            WHERE bp."Id" = v_plan."Id"
            RETURNING "Id" INTO v_version_id;
""";
    }

    private static string OverlaySql(List<Sku> skus)
    {
        var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        var byCode = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var sku in skus)
        {
            var entry = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["name"] = sku.Name,
                ["description"] = sku.Description,
                ["formatLine"] = sku.FormatLine,
                ["bestFor"] = sku.BestFor,
            };
            if (sku.Recommended)
            {
                entry["badges"] = new[] { "Recommended" };
                entry["featured"] = true;
            }

            byCode[sku.Code] = entry;
        }

        var patch = JsonSerializer.Serialize(byCode, options);

        // Factory-default badges of the three legacy Crash plans: used only when the overlay has no badge list yet.
        var legacy = JsonSerializer.Serialize(
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["crash-course"] = new[] { "TutorBook eligible" },
                ["crash-3letters"] = new[] { "Writing", "TutorBook eligible" },
                ["crash-5letters"] = new[] { "Writing", "TutorBook eligible" },
            },
            options);

        var ultimateCodes = string.Join(", ", UltimateCodes.Select(code => $"'{Sql(code)}'"));
        var ultimateDescription = Sql(UltimateDescription);

        // Both documents are dollar-quoted, so no character in them needs SQL escaping.
        return $$"""
DO $migration$
DECLARE
    patch jsonb := $oetpatch${{patch}}$oetpatch$::jsonb;
    legacy jsonb := $oetlegacy${{legacy}}$oetlegacy$::jsonb;
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    k text;
    f text;
    v jsonb;
    entry jsonb;
    cur jsonb;
    txt text;
BEGIN
    SELECT "CatalogPresentationJson" INTO raw FROM "RuntimeSettings" WHERE "Id" = 'default';
    IF NOT FOUND THEN
        RETURN;
    END IF;

    BEGIN
        doc := COALESCE(NULLIF(btrim(raw), '')::jsonb, '{}'::jsonb);
    EXCEPTION WHEN others THEN
        doc := '{}'::jsonb;
    END;
    IF jsonb_typeof(doc) <> 'object' THEN doc := '{}'::jsonb; END IF;

    wp := COALESCE(doc -> 'websitePackages', '{}'::jsonb);
    IF jsonb_typeof(wp) <> 'object' THEN wp := '{}'::jsonb; END IF;
    bc := COALESCE(wp -> 'byCode', '{}'::jsonb);
    IF jsonb_typeof(bc) <> 'object' THEN bc := '{}'::jsonb; END IF;

    -- New plans: an entry an admin already edited wins over this seed copy.
    FOR k, v IN SELECT key, value FROM jsonb_each(patch) LOOP
        bc := jsonb_set(
            bc,
            ARRAY[k],
            v || (CASE WHEN jsonb_typeof(bc -> k) = 'object' THEN bc -> k ELSE '{}'::jsonb END),
            true);
    END LOOP;

    -- Legacy Crash plans: add the "Previous offer" badge once; every other overlay field stays.
    FOR k, v IN SELECT key, value FROM jsonb_each(legacy) LOOP
        entry := CASE WHEN jsonb_typeof(bc -> k) = 'object' THEN bc -> k ELSE '{}'::jsonb END;
        cur := CASE WHEN jsonb_typeof(entry -> 'badges') = 'array' THEN entry -> 'badges' ELSE v END;
        IF NOT EXISTS (SELECT 1 FROM jsonb_array_elements_text(cur) AS t(b) WHERE t.b = 'Previous offer') THEN
            cur := cur || '["Previous offer"]'::jsonb;
        END IF;
        bc := jsonb_set(bc, ARRAY[k], entry || jsonb_build_object('badges', cur), true);
    END LOOP;

    -- Ultimate: /v1/catalog/bundles lets this overlay override the plan row, so a stale entry must carry the
    -- brief's copy: the new description, 5 personal letters, no "Computer-Based Exams Only" chip or badge.
    FOREACH k IN ARRAY ARRAY[{{ultimateCodes}}] LOOP
        entry := CASE WHEN jsonb_typeof(bc -> k) = 'object' THEN bc -> k ELSE '{}'::jsonb END;
        txt := entry::text;
        txt := replace(txt, '3 Writing Letters Personally Assessed', '5 Writing Letters Personally Assessed');
        txt := replace(txt, '3 personal Writing', '5 personal Writing');
        txt := replace(txt, '3 Personal Writing', '5 Personal Writing');
        txt := replace(txt, 'three personal', 'five personal');
        txt := replace(txt, 'Three personal', 'Five personal');
        entry := txt::jsonb;

        FOREACH f IN ARRAY ARRAY['metaChips', 'badges'] LOOP
            IF jsonb_typeof(entry -> f) = 'array' THEN
                entry := jsonb_set(
                    entry,
                    ARRAY[f],
                    COALESCE((
                        SELECT jsonb_agg(t.e ORDER BY t.o)
                        FROM jsonb_array_elements(entry -> f) WITH ORDINALITY AS t(e, o)
                        WHERE NOT (
                            jsonb_typeof(t.e) = 'string'
                            AND lower(btrim(t.e #>> '{}', ' .')) = 'computer-based exams only')
                    ), '[]'::jsonb),
                    true);
            END IF;
        END LOOP;

        entry := entry || jsonb_build_object('description', '{{ultimateDescription}}');
        bc := jsonb_set(bc, ARRAY[k], entry, true);
    END LOOP;

    wp := wp || jsonb_build_object('byCode', bc);
    doc := doc || jsonb_build_object('websitePackages', wp);

    UPDATE "RuntimeSettings"
    SET "CatalogPresentationJson" = doc::text,
        "UpdatedAt" = now()
    WHERE "Id" = 'default';
END
$migration$;
""";
    }

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
