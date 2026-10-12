using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Package Copy Overhaul (owner guide "OET Package Implementation Guide - Illustrated V2", 12 Oct 2026).
/// Public wording only: the two parent sections (Assessment &amp; Exam Prep Packages, Individual Skill
/// Packages), the four skill section headings, and the category / format / tags / description /
/// benefit bullets / Best-for copy of Packages 30-44.
///
/// <para>
/// 1. The admin overlay (<c>RuntimeSettings.CatalogPresentationJson</c> → <c>websitePackages</c>) is
/// merged, field by field, for exactly the copy fields this overhaul owns (category, formatLine,
/// description, metaChips, badges, features, bestFor; section title and description). Name, featured,
/// package number, section and every other overlay entry are left untouched. This is the same
/// document the Admin > Billing > Subscriptions &amp; Packages editor writes, so an admin can still
/// edit any field afterwards.
/// </para>
///
/// <para>
/// 2. The live billing rows are mirrored the way the editor's write-through mirror does it:
/// <c>BillingAddOns</c> / active and latest <c>BillingAddOnVersions</c> (Description, AiFeaturesJson) and the
/// linked <c>ContentPackages</c> (Description, ComparisonFeaturesJson). No price, name, currency, status,
/// grant, entitlement, credit, validity or code is touched, so no quote unbinds and no balance moves.
/// </para>
///
/// <para>
/// Idempotent: re-running writes the same values. A missing settings row or missing add-on row is a no-op
/// (the static defaults in <c>lib/catalog-website-packages.ts</c> then carry the new copy).
/// ⚠ Postgres-only SQL; the data below must stay equal to that module and to
/// <c>oet-2026-catalog.json</c>.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270126090000_PackageCopyOverhaul")]
public partial class PackageCopyOverhaul : Migration
{
    private sealed record PackageCopy(
        string Code,
        string Category,
        string AccessChip,
        string FormatLine,
        string Description,
        string[] Badges,
        string[] Features,
        string BestFor);

    private const string AssessmentCategory = "Assessment & Exam Preparation Package";
    private const string AssessmentFormat =
        "Flexible mentor-reviewed Writing assessments or immersive live virtual-patient Speaking role-plays, plus Listening and Reading practice exams";
    private const string WritingFormat = "Mentor-reviewed OET Writing letters with detailed, criterion-based assessment";
    private const string SpeakingFormat =
        "Live virtual-patient role-plays with natural, native-like English, transcripts and detailed OET-aligned assessment";

    private static readonly string[] WritingBullets =
    {
        "Every letter reviewed and assessed by our mentors",
        "Detailed assessment within 15 minutes of submission",
        "Based on Dr Hesham's lectures and exclusive Rulebook",
        "Criterion-by-criterion feedback aligned with OET Writing criteria",
    };

    private static readonly string[] SpeakingBullets =
    {
        "Talk with a live virtual patient in natural, native-like English",
        "Two-way dialogue that responds to your questions in real time",
        "Immersive clinical scenarios designed to recreate OET-style role-plays",
        "Practise empathy, signposting, reassurance and clear explanations",
        "Detailed transcript and feedback based on OET Speaking criteria",
    };

    private const string WritingDescriptionTail =
        " Every letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook, in line with the latest published OET Writing criteria. Receive your detailed, criterion-by-criterion assessment within 15 minutes of submission, with clear explanations of your mistakes and practical steps to improve your next letter.";

    private static readonly PackageCopy[] Packages =
    {
        new("pkg_quick_check", AssessmentCategory, "30 days from purchase", AssessmentFormat,
            "Get a focused picture of your OET preparation with 5 flexible assessment attempts for Writing letters, Speaking cards or any combination of both, plus 3 Listening and 3 Reading practice exams. Every submitted Writing letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and Rulebook, with detailed Writing assessment delivered within 15 minutes of submission. Practise Speaking through live, two-way role-plays with a virtual patient speaking natural, native-like English and receive detailed feedback.",
            new[] { "Multi-Skill Practice" },
            new[]
            {
                "5 flexible Writing or Speaking assessment attempts",
                "Writing letters reviewed and assessed by our mentors",
                "Live virtual-patient Speaking role-plays with native-like English",
                "3 OET Listening practice exams",
                "3 OET Reading practice exams",
                "30-day access",
            },
            "Candidates who want a quick, balanced readiness check before moving to a larger package."),

        new("pkg_exam_prep_pro", AssessmentCategory, "90 days from purchase", AssessmentFormat,
            "Build a complete OET practice routine with 15 flexible Writing or Speaking assessment attempts, usable across letters and immersive live virtual-patient role-play cards with natural, native-like dialogue. Every Writing letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook, with detailed feedback aligned with the latest published OET Writing criteria. Receive your detailed Writing assessment within 15 minutes of submission. Includes 6 Listening and 6 Reading practice exams.",
            new[] { "Multi-Skill Practice" },
            new[]
            {
                "15 flexible Writing or Speaking assessment attempts",
                "Writing letters reviewed and assessed by our mentors",
                "Immersive, live virtual-patient Speaking role-plays",
                "6 OET Listening practice exams",
                "6 OET Reading practice exams",
                "90-day access",
            },
            "Candidates seeking a balanced preparation package across Writing, Speaking, Listening and Reading."),

        new("pkg_oet_mastery", AssessmentCategory, "6 months from purchase",
            "Unlimited mentor-reviewed Writing assessments, immersive live virtual-patient Speaking role-plays, unlimited Listening and Reading practice, and priority access",
            "Access comprehensive OET preparation throughout your 6-month membership: unlimited Writing letters reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook, unlimited immersive Speaking role-plays with a responsive live virtual patient speaking natural, native-like English, and unlimited Listening and Reading practice. Writing assessments are returned within 15 minutes of submission. Receive detailed, criteria-aligned feedback with priority assessment access.",
            new[] { "Recommended", "Complete OET Preparation" },
            new[]
            {
                "Unlimited Writing letter assessments reviewed by our mentors",
                "Unlimited live virtual-patient Speaking role-plays",
                "Unlimited Listening practice",
                "Unlimited Reading practice",
                "Detailed criteria-aligned performance reports",
                "Priority assessment queue",
                "6-month access",
            },
            "Candidates who want comprehensive, ongoing practice and assessment across all four OET skills."),

        new("pkg_listening_starter", "Listening Practice Package", "30 days from purchase",
            "OET Listening practice exams with automatic answer-key marking",
            "A short, focused introduction to OET Listening practice. Complete 3 practice exams and check your answers automatically against the answer key. Review your results without using assessment credits.",
            new[] { "Listening", "Practice Exams" },
            new[]
            {
                "3 OET Listening practice exams",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "30-day access",
            },
            "Candidates who want a short Listening practice set before choosing a larger package."),

        new("pkg_listening_standard", "Listening Practice Package", "90 days from purchase",
            "OET Listening practice exams with automatic answer-key marking",
            "Build consistency with 6 OET Listening practice exams. Each exam is checked automatically against the answer key, giving you a straightforward way to practise and review performance across a longer access period.",
            new[] { "Listening", "Practice Exams" },
            new[]
            {
                "6 OET Listening practice exams",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "90-day access",
            },
            "Candidates who want more focused Listening practice with a longer access window."),

        new("pkg_listening_pro", "Listening Practice Package", "6 months from purchase",
            "Unlimited OET Listening practice with automatic answer-key marking",
            "Keep practising OET Listening throughout your 6-month access period without a fixed exam limit. Answer checking is included automatically, so you can work through more practice and review your performance at your own pace.",
            new[] { "Listening", "Practice Exams" },
            new[]
            {
                "Unlimited OET Listening practice during the access period",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "6-month access",
            },
            "Candidates who want ongoing Listening practice throughout their preparation period."),

        new("pkg_reading_starter", "Reading Practice Package", "30 days from purchase",
            "OET Reading practice exams with automatic answer-key marking",
            "A short, focused introduction to OET Reading practice. Complete 3 practice exams and check your answers automatically against the answer key. Review your results without using assessment credits.",
            new[] { "Reading", "Practice Exams" },
            new[]
            {
                "3 OET Reading practice exams",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "30-day access",
            },
            "Candidates who want a short Reading practice set before choosing a larger package."),

        new("pkg_reading_standard", "Reading Practice Package", "90 days from purchase",
            "OET Reading practice exams with automatic answer-key marking",
            "Build consistency with 6 OET Reading practice exams. Each exam is checked automatically against the answer key, giving you a straightforward way to practise and review performance across a longer access period.",
            new[] { "Reading", "Practice Exams" },
            new[]
            {
                "6 OET Reading practice exams",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "90-day access",
            },
            "Candidates who want more focused Reading practice with a longer access window."),

        new("pkg_reading_pro", "Reading Practice Package", "6 months from purchase",
            "Unlimited OET Reading practice with automatic answer-key marking",
            "Keep practising OET Reading throughout your 6-month access period without a fixed exam limit. Answer checking is included automatically, so you can work through more practice and review your performance at your own pace.",
            new[] { "Reading", "Practice Exams" },
            new[]
            {
                "Unlimited OET Reading practice during the access period",
                "Automatic answer-key marking",
                "Marking included - no assessment credits required",
                "6-month access",
            },
            "Candidates who want ongoing Reading practice throughout their preparation period."),

        new("pkg_writing_starter", "Writing Assessment Package", "30 days from purchase", WritingFormat,
            "Get started with focused practice through 3 complete OET Writing letter assessments." + WritingDescriptionTail,
            new[] { "Writing", "Detailed Feedback" },
            Concat("3 OET Writing letter assessments", WritingBullets, "30-day access"),
            "Candidates seeking a small, focused set of Writing assessments with practical feedback."),

        new("pkg_writing_standard", "Writing Assessment Package", "90 days from purchase", WritingFormat,
            "Build stronger Writing consistency through 8 complete OET Writing letter assessments." + WritingDescriptionTail,
            new[] { "Writing", "Detailed Feedback" },
            Concat("8 OET Writing letter assessments", WritingBullets, "90-day access"),
            "Candidates who want repeated Writing practice and detailed feedback across multiple letters."),

        new("pkg_writing_pro", "Writing Assessment Package", "6 months from purchase", WritingFormat,
            "Take your Writing preparation further through 15 complete OET Writing letter assessments." + WritingDescriptionTail,
            new[] { "Writing", "Detailed Feedback" },
            Concat("15 OET Writing letter assessments", WritingBullets, "6-month access"),
            "Candidates who want intensive Writing assessment and structured guidance over six months."),

        new("pkg_speaking_starter", "Speaking Assessment Package", "30 days from purchase", SpeakingFormat,
            "Step into the OET Speaking room before exam day with 3 live, interactive role-play cards. Speak with a responsive virtual patient in natural, native-like English. Ask questions, build rapport, explore patient concerns and guide the consultation while the patient responds in real time - not through a one-way recording. After every role-play, review your transcript and detailed assessment aligned with published OET Speaking criteria, so you know exactly what to practise next.",
            new[] { "Speaking", "Live Virtual Patient" },
            Concat("3 live, interactive OET Speaking role-play cards", SpeakingBullets, "30-day access"),
            "Candidates ready to move beyond one-way drills and experience their first live, exam-style virtual-patient conversations."),

        new("pkg_speaking_standard", "Speaking Assessment Package", "90 days from purchase", SpeakingFormat,
            "Bring the OET Speaking room into your preparation with 8 live, interactive role-play cards. Hold dynamic, two-way conversations with a lifelike virtual patient speaking natural, native-like English. Practise taking the lead, demonstrating empathy, signposting, explaining clinical plans and responding confidently when a patient asks something unexpected. Each session ends with a detailed transcript and criterion-based assessment to help you strengthen your next conversation.",
            new[] { "Speaking", "Live Virtual Patient" },
            Concat("8 live, interactive OET Speaking role-play cards", SpeakingBullets, "90-day access"),
            "Candidates who want repeated, immersive role-plays and focused feedback to improve fluency, confidence and clinical communication."),

        new("pkg_speaking_pro", "Speaking Assessment Package", "6 months from purchase", SpeakingFormat,
            "Immerse yourself in high-intensity OET Speaking preparation with 15 live, interactive role-plays. Step into realistic clinical scenarios with a responsive virtual patient who listens, reacts and speaks natural, native-like English. Practise thinking on your feet, building patient trust and steering the consultation in an exam-style setting. After each card, study your full transcript and detailed OET-criteria assessment to identify strengths, close performance gaps and focus your next practice session.",
            new[] { "Speaking", "Live Virtual Patient" },
            Concat("15 live, interactive OET Speaking role-play cards", SpeakingBullets, "6-month access"),
            "Candidates seeking intensive, exam-style Speaking immersion with 15 live virtual-patient role-plays and detailed feedback."),
    };

    private static readonly (string Key, string Title, string Description)[] Sections =
    {
        ("ai", "Assessment & Exam Prep Packages",
            "Prepare across all four OET skills with mentor-reviewed Writing assessments, immersive live virtual-patient Speaking role-plays, and Listening and Reading practice exams."),
        ("listening", "Listening Practice Packages",
            "Strengthen your OET Listening skills with focused practice exams, automatic answer-key checking and flexible access options."),
        ("reading", "Reading Practice Packages",
            "Develop accuracy and confidence with OET Reading practice exams, automatic answer-key checking and flexible access options."),
        ("writing-ai", "Writing Assessment Packages",
            "More than a score: every letter is reviewed and assessed by our mentors, guided by Dr Ahmed Hesham's lectures and exclusive Rulebook. Detailed feedback within 15 minutes."),
        ("speaking-ai", "Speaking Assessment Packages",
            "Leave one-way drills behind. Speak live with a responsive virtual patient in natural, native-like English, and build exam-day confidence through realistic clinical conversations and detailed feedback."),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        MergeOverlay(migrationBuilder);
        foreach (var package in Packages) MirrorLiveRows(migrationBuilder, package);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy migrations are deliberately not reversed: the previous wording is no longer canonical.
        // Admins can edit any field again in Admin > Billing > Subscriptions & Packages.
    }

    private static string[] Concat(string first, string[] middle, string last)
    {
        var result = new string[middle.Length + 2];
        result[0] = first;
        Array.Copy(middle, 0, result, 1, middle.Length);
        result[^1] = last;
        return result;
    }

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static void MergeOverlay(MigrationBuilder migrationBuilder)
    {
        var byCode = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var package in Packages)
        {
            byCode[package.Code] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["category"] = package.Category,
                ["formatLine"] = package.FormatLine,
                ["description"] = package.Description,
                ["metaChips"] = new[] { "All disciplines", package.Category, package.AccessChip },
                ["badges"] = package.Badges,
                ["features"] = package.Features,
                ["bestFor"] = package.BestFor,
            };
        }

        var sections = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (key, title, description) in Sections)
        {
            sections[key] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["title"] = title,
                ["description"] = description,
            };
        }

        var patch = JsonSerializer.Serialize(
            new Dictionary<string, object> { ["byCode"] = byCode, ["sections"] = sections },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        // The patch is dollar-quoted, so no character in it needs SQL escaping.
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    patch jsonb := $oetpatch${{patch}}$oetpatch$::jsonb;
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    sc jsonb;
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
    sc := COALESCE(wp -> 'sections', '{}'::jsonb);
    IF jsonb_typeof(sc) <> 'object' THEN sc := '{}'::jsonb; END IF;

    FOR k, v IN SELECT key, value FROM jsonb_each(patch -> 'byCode') LOOP
        bc := jsonb_set(
            bc,
            ARRAY[k],
            (CASE WHEN jsonb_typeof(bc -> k) = 'object' THEN bc -> k ELSE '{}'::jsonb END) || v,
            true);
    END LOOP;

    FOR k, v IN SELECT key, value FROM jsonb_each(patch -> 'sections') LOOP
        sc := jsonb_set(
            sc,
            ARRAY[k],
            (CASE WHEN jsonb_typeof(sc -> k) = 'object' THEN sc -> k ELSE '{}'::jsonb END) || v,
            true);
    END LOOP;

    wp := wp || jsonb_build_object('byCode', bc, 'sections', sc);
    doc := doc || jsonb_build_object('websitePackages', wp);

    UPDATE "RuntimeSettings"
    SET "CatalogPresentationJson" = doc::text,
        "UpdatedAt" = now()
    WHERE "Id" = 'default';
END
$migration$;
""");
    }

    private static void MirrorLiveRows(MigrationBuilder migrationBuilder, PackageCopy package)
    {
        var code = Sql(package.Code);
        var description = Sql(package.Description);
        var features = Sql(JsonSerializer.Serialize(
            package.Features,
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        migrationBuilder.Sql($"""
UPDATE "BillingAddOns"
SET "Description" = '{description}',
    "AiFeaturesJson" = '{features}',
    "UpdatedAt" = now()
WHERE "Code" = '{code}';

UPDATE "BillingAddOnVersions" AS v
SET "Description" = '{description}',
    "AiFeaturesJson" = '{features}'
FROM "BillingAddOns" AS a
WHERE v."AddOnId" = a."Id"
  AND a."Code" = '{code}'
  AND (
      v."Status" = 1
      OR v."Id" = a."ActiveVersionId"
      OR v."Id" = a."LatestVersionId"
  );

UPDATE "ContentPackages" AS cp
SET "Description" = '{description}',
    "ComparisonFeaturesJson" = '{features}',
    "UpdatedAt" = now()
FROM "BillingAddOns" AS a
WHERE cp."BillingAddOnId" = a."Id"
  AND a."Code" = '{code}';
""");
    }
}
