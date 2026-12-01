using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Ads sales funnel catalogue (owner spec v1.2 pricing addendum, 1 Dec 2026; docs/ADS-FUNNEL-2026-12-01.md section 2).
/// Data only, hand-authored, idempotent, Npgsql only. Every step acts only while the row still holds the value it replaces,
/// so an admin edit made since is never overwritten. Existing purchases are untouched (subscriptions and credit lots keep
/// their dates; access windows are read from the catalogue at purchase).
///
/// <list type="number">
/// <item><c>double-special</c>: GBP 58 to GBP 55 (new immutable plan version). Also listed in
/// <c>AdminService.SamiOwnerFinalPrices</c>, so "Apply SAMI" never raises it again.</item>
/// <item><c>pkg_quick_check</c> (30 days) and <c>pkg_exam_prep_pro</c> (90 days): 180 days, with their stored access wording
/// (feature bullets, description, linked content package, admin copy overlay) moved to 6 months.</item>
/// <item>New add-on <c>pkg_lr_pro</c> "Listening &amp; Reading Pro", GBP 25, 180 days, one lot granting unlimited Listening AND
/// unlimited Reading (<c>{"package_type":"full","listening_tests":null,"reading_tests":null}</c>), group <c>full</c>.</item>
/// <item><c>tutor-book</c>: Recalls module, 180-day access window and updated delivery note (new plan version); its
/// website Listening Recalls open on a confirmed payment (<c>ListeningRecallsPolicy.ActivatesOnConfirmedPayment</c>) and the
/// book stays a separate task in the TutorBook deliveries ledger. The "Permanent Access with Updates" line becomes
/// "Website Listening Recalls INCLUDED (6 months)" where it is still the stored text.</item>
/// </list>
/// Must stay equal to Data/Seeds/oet-2026-catalog.json and lib/catalog-website-packages.ts.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270320110000_AdsFunnelCatalogue")]
public partial class AdsFunnelCatalogue : Migration
{
    private const string AuditAction = "AdsFunnelCatalogue";
    private const string Rule = "owner-2026-12-01-ads-funnel-catalogue";

    private const string TutorBookOldDelivery =
        "Contact support on WhatsApp after purchase. The personalised Tutor Book will be delivered manually; this purchase grants no platform course or subtest access.";
    private const string TutorBookNewDelivery =
        "Contact support on WhatsApp after purchase. The personalised Tutor Book will be delivered manually. Website Listening Recalls open for 6 months as soon as the payment is confirmed; this purchase grants no other platform course or subtest access.";
    private const string TutorBookOldLine = "Permanent Access with Updates";
    private const string TutorBookNewFeature = "Website Listening Recalls INCLUDED (6 months)";
    private const string TutorBookNewChip = "Website Listening Recalls included (6 months)";

    private const string LrProDescription =
        "Unlimited OET Listening and Reading practice for 6 months in one purchase: both Pro entitlements together, marked automatically against the answer key.";
    private const string LrProGrant = """{"package_type":"full","listening_tests":null,"reading_tests":null}""";

    private static readonly string[] LrProFeatures =
    [
        "Unlimited Listening assessments",
        "Unlimited Reading assessments",
        "Computer-based exam practice",
        "One purchase; both Pro entitlements",
        "6 months access",
    ];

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
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: ads funnel catalogue (1 Dec 2026)', " +
        "v_now, bp.\"OriginalPriceGbp\", bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", bp.\"BundledAiCredits\", " +
        "bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", " +
        "bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", " +
        "bp.\"WebsiteWritingAssessments\", bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    // Access wording of Quick Check / Exam Prep Pro moved to 6 months (case-sensitive, whole phrases only).
    private static string SixMonths(string expr)
    {
        string[][] pairs =
        [
            ["30-day", "6-month"], ["90-day", "6-month"], ["30-Day", "6-Month"], ["90-Day", "6-Month"],
            ["30 days", "6 months"], ["90 days", "6 months"], ["30 Days", "6 Months"], ["90 Days", "6 Months"],
            ["1-month", "6-month"], ["3-month", "6-month"], ["1 month ", "6 months "], ["3 months", "6 months"],
        ];
        var sql = expr;
        foreach (var pair in pairs)
        {
            sql = $"replace({sql}, '{pair[0]}', '{pair[1]}')";
        }

        return sql;
    }

    // A jsonb array with every string element passed through SixMonths.
    private static string SixMonthsArray(string arrayExpr)
        => "(SELECT COALESCE(jsonb_agg(CASE WHEN jsonb_typeof(f.e) = 'string' THEN to_jsonb(" + SixMonths("(f.e #>> '{}')") +
           ") ELSE f.e END ORDER BY f.ord), '[]'::jsonb) FROM jsonb_array_elements(" + arrayExpr + ") WITH ORDINALITY AS f(e, ord))";

    // A jsonb array with every element equal to the old TutorBook line replaced by the given text.
    private static string ReplaceLineArray(string arrayExpr, string replacement)
        => "(SELECT COALESCE(jsonb_agg(CASE WHEN (f.e #>> '{}') = '" + Sql(TutorBookOldLine) + "' THEN to_jsonb('" + Sql(replacement) +
           "'::text) ELSE f.e END ORDER BY f.ord), '[]'::jsonb) FROM jsonb_array_elements(" + arrayExpr + ") WITH ORDINALITY AS f(e, ord))";

    private const string HasRecalls =
        "EXISTS (SELECT 1 FROM jsonb_array_elements_text(bp.\"DashboardModulesJson\"::jsonb) AS m(k) WHERE m.k = 'Recalls')";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        DoubleSpecial(migrationBuilder);
        QuickCheckAndExamPrepPro(migrationBuilder);
        ListeningAndReadingPro(migrationBuilder);
        TutorBook(migrationBuilder);
    }

    // ── 1) Double Special GBP 58 -> 55 ───────────────────────────────────────────────────────────────────────────────────
    private static void DoubleSpecial(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
BEGIN
    SELECT * INTO v_plan FROM "BillingPlans" WHERE "Code" = 'double-special' AND "Price" = 58;
    IF NOT FOUND THEN
        RETURN;
    END IF;

    UPDATE "BillingPlans" SET "Price" = 55, "UpdatedAt" = v_now WHERE "Id" = v_plan."Id";

    SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";
    IF v_latest > 0 THEN
        INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
        SELECT {{VersionSelect}}
        FROM "BillingPlans" bp
        WHERE bp."Id" = v_plan."Id"
        RETURNING "Id" INTO v_version_id;

        UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id WHERE "Id" = v_plan."Id";
    END IF;

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
        v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingPlan', v_plan."Id",
        json_build_object('code', v_plan."Code", 'priceBefore', v_plan."Price", 'priceAfter', 55, 'newVersionId', v_version_id,
                          'rule', '{{Rule}}')::text);
END
$migration$;
""");
    }

    // ── 2) Quick Check / Exam Prep Pro: 6 months access ──────────────────────────────────────────────────────────────────
    private static void QuickCheckAndExamPrepPro(MigrationBuilder migrationBuilder)
    {
        var addOnDescription = SixMonths("a.\"Description\"");
        var addOnFeatures = SixMonthsArray("a.\"AiFeaturesJson\"::jsonb");
        var versionDescription = SixMonths("v.\"Description\"");
        var versionFeatures = SixMonthsArray("v.\"AiFeaturesJson\"::jsonb");
        var contentDescription = SixMonths("cp.\"Description\"");
        var contentFeatures = SixMonthsArray("cp.\"ComparisonFeaturesJson\"::jsonb");
        var overlayDescription = SixMonths("(entry ->> 'description')");
        var overlayChips = SixMonthsArray("entry -> 'metaChips'");
        var overlayFeatures = SixMonthsArray("entry -> 'features'");

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_addon RECORD;
    v_now timestamptz := now();
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    entry jsonb;
    before_entry jsonb;
    c text;
    changed boolean := false;
BEGIN
    FOR v_addon IN
        SELECT * FROM "BillingAddOns"
        WHERE ("Code" = 'pkg_quick_check' AND "DurationDays" = 30)
           OR ("Code" = 'pkg_exam_prep_pro' AND "DurationDays" = 90)
    LOOP
        -- The active / latest version snapshot first, while the parent still carries the old window.
        UPDATE "BillingAddOnVersions" AS v
        SET "DurationDays" = 180,
            "Description" = {{versionDescription}},
            "AiFeaturesJson" = CASE WHEN left(btrim(v."AiFeaturesJson"), 1) = '[' THEN ({{versionFeatures}})::text ELSE v."AiFeaturesJson" END
        WHERE v."AddOnId" = v_addon."Id"
          AND (v."Id" = v_addon."ActiveVersionId" OR v."Id" = v_addon."LatestVersionId")
          AND v."DurationDays" = v_addon."DurationDays";

        UPDATE "BillingAddOns" AS a
        SET "DurationDays" = 180,
            "Description" = {{addOnDescription}},
            "AiFeaturesJson" = CASE WHEN left(btrim(a."AiFeaturesJson"), 1) = '[' THEN ({{addOnFeatures}})::text ELSE a."AiFeaturesJson" END,
            "UpdatedAt" = v_now
        WHERE a."Id" = v_addon."Id";

        UPDATE "ContentPackages" AS cp
        SET "Description" = CASE WHEN cp."Description" IS NULL THEN NULL ELSE {{contentDescription}} END,
            "ComparisonFeaturesJson" = CASE WHEN left(btrim(cp."ComparisonFeaturesJson"), 1) = '[' THEN ({{contentFeatures}})::text ELSE cp."ComparisonFeaturesJson" END,
            "UpdatedAt" = v_now
        WHERE cp."BillingAddOnId" = v_addon."Id";

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_addon."Id"),
            v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingAddOn', v_addon."Id",
            json_build_object('code', v_addon."Code", 'durationDaysBefore', v_addon."DurationDays", 'durationDaysAfter', 180,
                              'rule', '{{Rule}}')::text);
    END LOOP;

    -- Admin copy overlay: move only the access wording of these two entries; any other text an admin wrote stays as it is.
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
    IF jsonb_typeof(wp) <> 'object' THEN
        RETURN;
    END IF;
    bc := COALESCE(wp -> 'byCode', '{}'::jsonb);
    IF jsonb_typeof(bc) <> 'object' THEN
        RETURN;
    END IF;

    FOREACH c IN ARRAY ARRAY['pkg_quick_check', 'pkg_exam_prep_pro'] LOOP
        entry := bc -> c;
        IF entry IS NULL OR jsonb_typeof(entry) <> 'object' THEN
            CONTINUE;
        END IF;
        before_entry := entry;

        IF jsonb_typeof(entry -> 'description') = 'string' THEN
            entry := jsonb_set(entry, '{description}', to_jsonb({{overlayDescription}}), true);
        END IF;
        IF jsonb_typeof(entry -> 'metaChips') = 'array' THEN
            entry := jsonb_set(entry, '{metaChips}', {{overlayChips}}, true);
        END IF;
        IF jsonb_typeof(entry -> 'features') = 'array' THEN
            entry := jsonb_set(entry, '{features}', {{overlayFeatures}}, true);
        END IF;

        IF entry <> before_entry THEN
            bc := jsonb_set(bc, ARRAY[c], entry, true);
            changed := true;
        END IF;
    END LOOP;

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

    // ── 3) New add-on: Listening & Reading Pro ───────────────────────────────────────────────────────────────────────────
    private static void ListeningAndReadingPro(MigrationBuilder migrationBuilder)
    {
        var features = Sql(JsonSerializer.Serialize(LrProFeatures));
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_now timestamptz := now();
    v_order integer;
BEGIN
    IF EXISTS (SELECT 1 FROM "BillingAddOns" WHERE "Code" = 'pkg_lr_pro') THEN
        RETURN;
    END IF;

    -- Shown after Speaking Pro in add-on lists; inside the "full" (Assessment Packages) group it follows OET Mastery.
    SELECT COALESCE(MAX("DisplayOrder"), 220) + 5 INTO v_order FROM "BillingAddOns" WHERE "Code" = 'pkg_speaking_pro';

    INSERT INTO "BillingAddOns" (
        "Id", "Code", "Name", "Description", "Price", "Currency", "Interval",
        "Status", "IsRecurring", "DurationDays", "GrantCredits", "GrantEntitlementsJson",
        "CompatiblePlanCodesJson", "ActiveVersionId", "LatestVersionId", "AppliesToAllPlans",
        "IsStackable", "QuantityStep", "MaxQuantity", "DisplayOrder", "CreatedAt", "UpdatedAt",
        "OriginalPriceGbp", "AddonKind", "RequiresEligibleParent", "EligibilityFlag",
        "LettersGranted", "SessionsGranted", "ExtensionDays", "AiPackageGroup", "AiFeaturesJson"
    )
    VALUES (
        'addon_pkg_lr_pro', 'pkg_lr_pro', 'Listening & Reading Pro', '{{Sql(LrProDescription)}}', 25, 'GBP', 'one_time',
        1, false, 180, 0, '{{LrProGrant}}',
        '[]', 'addonv_pkg_lr_pro_v1', 'addonv_pkg_lr_pro_v1', true,
        true, 1, NULL, v_order, v_now, v_now,
        NULL, 'ai_package', false, '',
        0, 0, 0, 'full', '{{features}}'
    );

    INSERT INTO "BillingAddOnVersions" (
        "Id", "AddOnId", "VersionNumber", "Code", "Name", "Description", "Price",
        "Currency", "Interval", "Status", "IsRecurring", "DurationDays", "GrantCredits",
        "GrantEntitlementsJson", "CompatiblePlanCodesJson", "AppliesToAllPlans", "IsStackable",
        "QuantityStep", "MaxQuantity", "DisplayOrder", "CreatedByAdminId", "CreatedByAdminName",
        "CreatedAt", "OriginalPriceGbp", "AddonKind", "RequiresEligibleParent", "EligibilityFlag",
        "LettersGranted", "SessionsGranted", "ExtensionDays", "AiPackageGroup", "AiFeaturesJson"
    )
    SELECT
        'addonv_pkg_lr_pro_v1', 'addon_pkg_lr_pro', 1, 'pkg_lr_pro', 'Listening & Reading Pro', '{{Sql(LrProDescription)}}', 25,
        'GBP', 'one_time', 1, false, 180, 0,
        '{{LrProGrant}}', '[]', true, true,
        1, NULL, v_order, 'system:ads-funnel', 'System: ads funnel catalogue (1 Dec 2026)',
        v_now, NULL, 'ai_package', false, '',
        0, 0, 0, 'full', '{{features}}'
    WHERE NOT EXISTS (SELECT 1 FROM "BillingAddOnVersions" WHERE "Id" = 'addonv_pkg_lr_pro_v1');

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || 'addon_pkg_lr_pro'),
        v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingAddOn', 'addon_pkg_lr_pro',
        json_build_object('code', 'pkg_lr_pro', 'created', true, 'price', 25, 'currency', 'GBP', 'durationDays', 180,
                          'rule', '{{Rule}}')::text);
END
$migration$;
""");
    }

    // ── 4) TutorBook: 6 months of website Listening Recalls ──────────────────────────────────────────────────────────────
    private static void TutorBook(MigrationBuilder migrationBuilder)
    {
        var contentFeatures = ReplaceLineArray("cp.\"ComparisonFeaturesJson\"::jsonb", TutorBookNewFeature);
        var overlayChips = ReplaceLineArray("entry -> 'metaChips'", TutorBookNewChip);
        var overlayFeatures = ReplaceLineArray("entry -> 'features'", TutorBookNewFeature);

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    entry jsonb;
    before_entry jsonb;
BEGIN
    SELECT * INTO v_plan FROM "BillingPlans" bp
    WHERE bp."Code" = 'tutor-book'
      AND (NOT (CASE WHEN left(btrim(COALESCE(bp."DashboardModulesJson", '')), 1) = '[' THEN {{HasRecalls}} ELSE false END)
           OR bp."AccessDurationDays" IS DISTINCT FROM 180
           OR bp."DeliveryInstructions" = '{{Sql(TutorBookOldDelivery)}}');
    IF FOUND THEN
        UPDATE "BillingPlans" AS bp
        SET "DashboardModulesJson" = CASE
                WHEN left(btrim(COALESCE(bp."DashboardModulesJson", '')), 1) <> '[' THEN '["Recalls"]'
                WHEN {{HasRecalls}} THEN bp."DashboardModulesJson"
                ELSE (bp."DashboardModulesJson"::jsonb || '["Recalls"]'::jsonb)::text
            END,
            "AccessDurationDays" = 180,
            "DeliveryInstructions" = CASE
                WHEN bp."DeliveryInstructions" = '{{Sql(TutorBookOldDelivery)}}' THEN '{{Sql(TutorBookNewDelivery)}}'
                ELSE bp."DeliveryInstructions"
            END,
            "UpdatedAt" = v_now
        WHERE bp."Id" = v_plan."Id";

        SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";
        IF v_latest > 0 THEN
            INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
            SELECT {{VersionSelect}}
            FROM "BillingPlans" bp
            WHERE bp."Id" = v_plan."Id"
            RETURNING "Id" INTO v_version_id;

            UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id WHERE "Id" = v_plan."Id";
        END IF;

        UPDATE "ContentPackages" AS cp
        SET "ComparisonFeaturesJson" = ({{contentFeatures}})::text,
            "UpdatedAt" = v_now
        WHERE cp."BillingPlanId" = v_plan."Id"
          AND left(btrim(cp."ComparisonFeaturesJson"), 1) = '['
          AND cp."ComparisonFeaturesJson" LIKE '%{{Sql(TutorBookOldLine)}}%';

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingPlan', v_plan."Id",
            json_build_object('code', v_plan."Code", 'dashboardModulesBefore', v_plan."DashboardModulesJson",
                              'accessDurationDaysBefore', v_plan."AccessDurationDays", 'accessDurationDaysAfter', 180,
                              'listeningRecallsIncluded', true, 'newVersionId', v_version_id, 'rule', '{{Rule}}')::text);
    END IF;

    -- Admin copy overlay: the TutorBook card no longer claims permanent access where it still carries the old line.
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
    IF jsonb_typeof(wp) <> 'object' THEN
        RETURN;
    END IF;
    bc := COALESCE(wp -> 'byCode', '{}'::jsonb);
    IF jsonb_typeof(bc) <> 'object' THEN
        RETURN;
    END IF;

    entry := bc -> 'tutor-book';
    IF entry IS NULL OR jsonb_typeof(entry) <> 'object' THEN
        RETURN;
    END IF;
    before_entry := entry;

    IF jsonb_typeof(entry -> 'metaChips') = 'array' THEN
        entry := jsonb_set(entry, '{metaChips}', {{overlayChips}}, true);
    END IF;
    IF jsonb_typeof(entry -> 'features') = 'array' THEN
        entry := jsonb_set(entry, '{features}', {{overlayFeatures}}, true);
    END IF;

    IF entry = before_entry THEN
        RETURN;
    END IF;

    bc := jsonb_set(bc, ARRAY['tutor-book'], entry, true);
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
        // Prices, access windows and products are not reversed by a rollback; an admin changes them in Admin > Billing.
    }
}
