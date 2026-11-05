using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Pricing and package display brief (owner, 5 Nov 2026): the confusing "No Assessment Credits Required" line is removed from every
/// stored feature list (admin overlay, add-on rows and their versions, content packages), and the Listening Recalls and both TutorBook
/// cards get the approved headline, summary, benefit lines and access labels. Public copy only: no price, name, grant, credit,
/// validity, eligibility or code changes. The overlay is merged field by field and only for products it already holds, so a package
/// not in it keeps reading the new static default. Idempotent; an admin can edit every field afterwards. Must stay equal to
/// lib/catalog-website-packages.ts.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270305090000_PricingAccessLabelsAndRecallsCopy")]
public partial class PricingAccessLabelsAndRecallsCopy : Migration
{
    private const string HeadlineRecalls = "Master 2,500+ Essential OET Listening Words";
    private const string HeadlineTutorBook = "10 Complete 2026 Recall-Based OET Exams Across All Four Sub-tests";
    private const string RecallsSummary = "Improve your OET Listening accuracy and spelling with 2,500+ recall-based words, British-accent audio and interactive practice. Check each word's historical recall frequency, take mini-tests, save favourites and automatically revisit the words you miss in spelling practice. New words are added regularly.";
    private const string TutorBookSummary = "Prepare with the complete TutorBook 2026: 10 full recall-based exams covering Listening, Reading, Writing and Speaking. Learn from model answers, detailed answer rationales and Listening scripts, build confidence with the 2026 Reading vocabulary dictionary and practise with the additional recent recall-based exams already included. Includes a personalised PDF and private update-channel access.";
    private const string TutorBookAddOnSummary = "The full TutorBook 2026 at a special price for eligible enrolled students. Candidates with an eligible active enrolment receive the same complete book content and private updates as standalone purchasers, with no reduced-edition restrictions.";

    private static readonly string[] RecallsFeatures = [
        "2,500+ Essential Listening Words - recall-based vocabulary and spelling",
        "Historical Frequency Indicator - show recall frequency beside each word",
        "British-Accent Audio - tap any word to listen and repeat",
        "Interactive Mini-Tests - check retention and practise actively",
        "Spelling Practice - repeat difficult words and improve accuracy",
        "Automatic Mistake List - save incorrectly spelt words for targeted revision",
        "Personal Favourites - save and revisit selected vocabulary",
        "Regular Vocabulary Updates - new recalled words added regularly",
        "180 Days Access",
    ];

    private static readonly string[] TutorBookFeatures = [
        "10 Full 2026 Recall-Based OET Exams - Listening, Reading, Writing and Speaking",
        "Complete Model Answers - including relevant Writing practice tasks",
        "Detailed Answer Rationales - understand why the answers are correct",
        "Listening Scripts - for recall-based Listening practice",
        "2026 Reading Vocabulary Dictionary - vocabulary from recalled Reading materials",
        "Listening Recall Vocabulary - frequently repeated recalled words",
        "Additional Recent Recall-Based Exams - already included in the TutorBook package",
        "Personalised Watermarked PDF - the delivered book format",
        "Private Update Channel - access to book updates and recall additions",
        "Permanent Access with Updates",
    ];

    private static readonly string[] TutorBookAddOnFeatures = [
        "10 Full 2026 Recall-Based OET Exams - Listening, Reading, Writing and Speaking",
        "Complete Model Answers - including relevant Writing practice tasks",
        "Detailed Answer Rationales - understand why the answers are correct",
        "Listening Scripts - for recall-based Listening practice",
        "2026 Reading Vocabulary Dictionary - vocabulary from recalled Reading materials",
        "Listening Recall Vocabulary - frequently repeated recalled words",
        "Additional Recent Recall-Based Exams - already included in the TutorBook package",
        "Personalised Watermarked PDF - the delivered book format",
        "Private Update Channel - access to book updates and recall additions",
        "Permanent Access",
    ];

    private static string RecallsDescription => HeadlineRecalls + "\n" + RecallsSummary;
    private static string TutorBookDescription => HeadlineTutorBook + "\n" + TutorBookSummary;
    private static string TutorBookAddOnDescription => HeadlineTutorBook + "\n" + TutorBookAddOnSummary;

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static string Json(object value) => JsonSerializer.Serialize(value);

    // Copy fields the brief owns, per product code. Merged into the overlay only where the overlay already holds the product.
    private static string OverlayPatch() => Json(new Dictionary<string, object>
    {
        ["listening-recalls"] = new Dictionary<string, object>
        {
            ["metaChips"] = new[] { "All disciplines", "Recall-based Listening vocabulary", "180 Days Access" },
            ["formatLine"] = "Interactive British-accent vocabulary drills, mini-tests and spelling practice",
            ["description"] = RecallsDescription,
            ["features"] = RecallsFeatures,
            ["bestFor"] = "Candidates who want targeted Listening vocabulary, spelling improvement and repeatable recall-based practice before their OET exam.",
        },
        ["tutor-book"] = new Dictionary<string, object>
        {
            ["metaChips"] = new[] { "All disciplines", "2026 recall-based OET book", "Permanent Access with Updates" },
            ["description"] = TutorBookDescription,
            ["features"] = TutorBookFeatures,
        },
        ["tutor-book-addon"] = new Dictionary<string, object>
        {
            ["metaChips"] = new[] { "All disciplines", "Eligible enrolled students", "Permanent Access" },
            ["description"] = TutorBookAddOnDescription,
            ["features"] = TutorBookAddOnFeatures,
            ["bestFor"] = "Candidates with an eligible active enrolment who want the full 2026 TutorBook at the enrolled-student price.",
        },
    });

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 1. Admin overlay: drop the phrase from every features list, then merge the three approved cards.
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    patch jsonb := $oetpatch${{OverlayPatch()}}$oetpatch$::jsonb;
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    k text;
    v jsonb;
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

    -- Remove the retired line from any overlay features list that still carries it.
    FOR k, v IN SELECT key, value FROM jsonb_each(bc) LOOP
        IF jsonb_typeof(v) = 'object' AND jsonb_typeof(v -> 'features') = 'array' THEN
            bc := jsonb_set(bc, ARRAY[k, 'features'], COALESCE((
                SELECT jsonb_agg(f.e ORDER BY f.ord)
                FROM jsonb_array_elements(v -> 'features') WITH ORDINALITY AS f(e, ord)
                WHERE lower(btrim(f.e #>> '{}')) NOT IN ('no assessment credits required', 'marking included - no assessment credits required')
            ), '[]'::jsonb), false);
        END IF;
    END LOOP;

    -- Only products the admin overlay already holds: a package not in it keeps reading the new static default.
    FOR k, v IN SELECT key, value FROM jsonb_each(patch) LOOP
        IF jsonb_typeof(bc -> k) = 'object' THEN
            bc := jsonb_set(bc, ARRAY[k], (bc -> k) || v, false);
        END IF;
    END LOOP;

    wp := wp || jsonb_build_object('byCode', bc);
    doc := doc || jsonb_build_object('websitePackages', wp);

    UPDATE "RuntimeSettings"
    SET "CatalogPresentationJson" = doc::text,
        "UpdatedAt" = now()
    WHERE "Id" = 'default';
END
$migration$;
""");

        // 2. Stored feature lists of every product: remove the retired line wherever it still sits.
        migrationBuilder.Sql("""
UPDATE "BillingAddOns"
SET "AiFeaturesJson" = (
        SELECT COALESCE(jsonb_agg(f.e ORDER BY f.ord), '[]'::jsonb)::text
        FROM jsonb_array_elements("AiFeaturesJson"::jsonb) WITH ORDINALITY AS f(e, ord)
        WHERE lower(btrim(f.e #>> '{}')) NOT IN ('no assessment credits required', 'marking included - no assessment credits required')
    ),
    "UpdatedAt" = now()
WHERE left(btrim("AiFeaturesJson"), 1) = '['
  AND "AiFeaturesJson" ILIKE '%assessment credits required%';

UPDATE "BillingAddOnVersions"
SET "AiFeaturesJson" = (
        SELECT COALESCE(jsonb_agg(f.e ORDER BY f.ord), '[]'::jsonb)::text
        FROM jsonb_array_elements("AiFeaturesJson"::jsonb) WITH ORDINALITY AS f(e, ord)
        WHERE lower(btrim(f.e #>> '{}')) NOT IN ('no assessment credits required', 'marking included - no assessment credits required')
    )
WHERE left(btrim("AiFeaturesJson"), 1) = '['
  AND "AiFeaturesJson" ILIKE '%assessment credits required%';

UPDATE "ContentPackages"
SET "ComparisonFeaturesJson" = (
        SELECT COALESCE(jsonb_agg(f.e ORDER BY f.ord), '[]'::jsonb)::text
        FROM jsonb_array_elements("ComparisonFeaturesJson"::jsonb) WITH ORDINALITY AS f(e, ord)
        WHERE lower(btrim(f.e #>> '{}')) NOT IN ('no assessment credits required', 'marking included - no assessment credits required')
    ),
    "UpdatedAt" = now()
WHERE left(btrim("ComparisonFeaturesJson"), 1) = '['
  AND "ComparisonFeaturesJson" ILIKE '%assessment credits required%';
""");

        // 3. Listening Recalls and TutorBook (a plan each) and the enrolled-student add-on (an add-on row).
        UpdatePlan(migrationBuilder, "listening-recalls", RecallsDescription, RecallsFeatures);
        UpdatePlan(migrationBuilder, "tutor-book", TutorBookDescription, TutorBookFeatures);
        migrationBuilder.Sql($"""
UPDATE "BillingAddOns"
SET "Description" = '{Sql(TutorBookAddOnDescription)}',
    "UpdatedAt" = now()
WHERE "Code" = 'tutor-book-addon';

UPDATE "BillingAddOnVersions" AS v
SET "Description" = '{Sql(TutorBookAddOnDescription)}'
FROM "BillingAddOns" AS a
WHERE v."AddOnId" = a."Id"
  AND a."Code" = 'tutor-book-addon'
  AND (v."Status" = 1 OR v."Id" = a."ActiveVersionId" OR v."Id" = a."LatestVersionId");

UPDATE "ContentPackages" AS cp
SET "Description" = '{Sql(TutorBookAddOnDescription)}',
    "UpdatedAt" = now()
FROM "BillingAddOns" AS a
WHERE cp."BillingAddOnId" = a."Id"
  AND a."Code" = 'tutor-book-addon';
""");
    }

    private static void UpdatePlan(MigrationBuilder migrationBuilder, string code, string description, string[] features)
    {
        var featuresJson = Json(features);
        migrationBuilder.Sql($"""
UPDATE "BillingPlans"
SET "Description" = '{Sql(description)}',
    "UpdatedAt" = now()
WHERE "Code" = '{code}';

UPDATE "BillingPlanVersions" AS v
SET "Description" = '{Sql(description)}'
FROM "BillingPlans" AS p
WHERE v."PlanId" = p."Id"
  AND p."Code" = '{code}'
  AND (v."Status" = 1 OR v."Id" = p."ActiveVersionId" OR v."Id" = p."LatestVersionId");

UPDATE "ContentPackages" AS cp
SET "Description" = '{Sql(description)}',
    "ComparisonFeaturesJson" = '{Sql(featuresJson)}',
    "UpdatedAt" = now()
FROM "BillingPlans" AS p
WHERE cp."BillingPlanId" = p."Id"
  AND p."Code" = '{code}';
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy migrations are deliberately not reversed: the previous wording is no longer canonical.
    }
}
