using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final Visual Hierarchy brief (owner, 1 Nov 2026): the approved benefit lines, Format lines and the "Within 15 Minutes" Writing
/// promise, replacing the contradictory "minimum 15-minute review window" wording. Public copy only: merges into the admin overlay
/// field by field and mirrors the add-on rows exactly as <see cref="PackageCopyOverhaul"/> does. No price, name, grant, credit,
/// validity or code changes. Idempotent; an admin can edit every field afterwards. Must stay equal to lib/catalog-website-packages.ts.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270303100000_FinalVisualHierarchyCopy")]
public partial class FinalVisualHierarchyCopy : Migration
{
    private const string OverlayPatch = """
{"byCode":{"pkg_quick_check":{"description":"A quick, balanced check across all four OET skills. The 5 attempts are shared: divide them between Writing and Speaking in any combination (5 in total, not 5 per skill). Listening and Reading exams are separate.","features":["5 Flexible Writing OR Speaking Assessments","3 OET Listening Practice Exams","3 OET Reading Practice Exams","Rulebook-Based Writing Feedback","Detailed Writing Assessment Within 15 Minutes","30 Days Access"],"badges":["Multi-Skill Practice"]},"pkg_exam_prep_pro":{"description":"A complete practice routine across all four OET skills. The 15 attempts are shared: divide them between Writing and Speaking in any combination (15 in total, not 15 per skill). Listening and Reading exams are separate.","features":["15 Flexible Writing OR Speaking Assessments","6 OET Listening Practice Exams","6 OET Reading Practice Exams","Rulebook-Based Writing Feedback","Detailed Writing Assessment Within 15 Minutes","90 Days Access"],"badges":["Multi-Skill Practice"]},"pkg_oet_mastery":{"description":"Unlimited practice across all four OET skills for 6 months, with priority assessment and detailed performance reports.","features":["Unlimited Writing Letter Assessments","Unlimited Live Virtual-Patient Speaking","Unlimited Listening and Reading Practice","Based on Dr Ahmed Hesham's Exclusive Rulebook","Priority Assessment + Detailed Performance Reports","Detailed Writing Assessment Within 15 Minutes","6 Months Access"],"badges":["Unlimited Practice"]},"pkg_listening_starter":{"description":"3 OET Listening practice exams, checked instantly against the answer key.","features":["3 OET Listening Practice Exams","Instant Answer Checking","No Assessment Credits Required","30 Days Access"],"badges":["Listening","Practice Exams"],"formatLine":"OET Listening Practice Exams with Instant Answer Checking"},"pkg_listening_standard":{"description":"6 OET Listening practice exams, checked instantly against the answer key.","features":["6 OET Listening Practice Exams","Instant Answer Checking","No Assessment Credits Required","90 Days Access"],"badges":["Recommended","Listening"],"formatLine":"OET Listening Practice Exams with Instant Answer Checking"},"pkg_listening_pro":{"description":"Unlimited OET Listening practice for 6 months, checked instantly against the answer key.","features":["Unlimited Practice","Instant Answer Checking","No Assessment Credits Required","6 Months Access"],"badges":["Listening","Practice Exams"],"formatLine":"OET Listening Practice Exams with Instant Answer Checking"},"pkg_reading_starter":{"description":"3 OET Reading practice exams, checked instantly against the answer key.","features":["3 OET Reading Practice Exams","Instant Answer Checking","No Assessment Credits Required","30 Days Access"],"badges":["Reading","Practice Exams"],"formatLine":"OET Reading Practice Exams with Instant Answer Checking"},"pkg_reading_standard":{"description":"6 OET Reading practice exams, checked instantly against the answer key.","features":["6 OET Reading Practice Exams","Instant Answer Checking","No Assessment Credits Required","90 Days Access"],"badges":["Recommended","Reading"],"formatLine":"OET Reading Practice Exams with Instant Answer Checking"},"pkg_reading_pro":{"description":"Unlimited OET Reading practice for 6 months, checked instantly against the answer key.","features":["Unlimited Practice","Instant Answer Checking","No Assessment Credits Required","6 Months Access"],"badges":["Reading","Practice Exams"],"formatLine":"OET Reading Practice Exams with Instant Answer Checking"},"pkg_writing_starter":{"description":"3 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.","features":["3 Writing Letter Assessments","Based on Dr Ahmed Hesham's Exclusive OET Rulebook","Detailed Writing Assessment Within 15 Minutes","OET Criteria-Based Feedback","30 Days Access"],"badges":["Writing","Detailed Feedback"],"formatLine":"OET Writing Letter Assessments with Detailed, Rulebook-Based Feedback"},"pkg_speaking_starter":{"description":"3 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.","features":["3 Live Speaking Cards","Live Virtual Patient","Two-Way Role-Plays","Detailed OET Speaking Feedback","Immersive clinical scenarios: practise empathy, signposting and clear explanations","30 Days Access"],"badges":["Speaking","Live Virtual Patient"],"formatLine":"Live Virtual-Patient Role-Plays with Detailed OET Speaking Feedback"},"pkg_writing_standard":{"description":"8 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.","features":["8 Writing Letter Assessments","Based on Dr Ahmed Hesham's Exclusive OET Rulebook","Detailed Writing Assessment Within 15 Minutes","OET Criteria-Based Feedback","90 Days Access"],"badges":["Recommended","Writing"],"formatLine":"OET Writing Letter Assessments with Detailed, Rulebook-Based Feedback"},"pkg_speaking_standard":{"description":"8 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.","features":["8 Live Speaking Cards","Live Virtual Patient","Two-Way Role-Plays","Detailed OET Speaking Feedback","Immersive clinical scenarios: practise empathy, signposting and clear explanations","90 Days Access"],"badges":["Recommended","Speaking"],"formatLine":"Live Virtual-Patient Role-Plays with Detailed OET Speaking Feedback"},"pkg_writing_pro":{"description":"15 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.","features":["15 Writing Letter Assessments","Based on Dr Ahmed Hesham's Exclusive OET Rulebook","Detailed Writing Assessment Within 15 Minutes","OET Criteria-Based Feedback","6 Months Access"],"badges":["Writing","Detailed Feedback"],"formatLine":"OET Writing Letter Assessments with Detailed, Rulebook-Based Feedback"},"pkg_speaking_pro":{"description":"15 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.","features":["15 Live Speaking Cards","Live Virtual Patient","Two-Way Role-Plays","Detailed OET Speaking Feedback","Immersive clinical scenarios: practise empathy, signposting and clear explanations","6 Months Access"],"badges":["Speaking","Live Virtual Patient"],"formatLine":"Live Virtual-Patient Role-Plays with Detailed OET Speaking Feedback"},"full-nursing-premium":{"features":["Everything in Classic Nursing","5 Personal Writing Assessments","1 Private Speaking Session","2026 TutorBook","Full Basic English Course","Detailed correction and voice-note feedback via WhatsApp","5 practice credits for instant feedback","11+ hours of English foundation training","Grammar, vocabulary and sentence-formation support","Extensive Listening, Reading, Writing and Speaking recall practice","6 months of course access"]},"full-tutorbook-medicine":{"description":"Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade."},"full-tutorbook-nursing":{"description":"Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade."},"full-tutorbook-pharmacy":{"description":"Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade."},"full-tutorbook-physiotherapy":{"description":"Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade."},"full-tutorbook-allied-health":{"description":"Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade."}},"sections":{"writing-ai":{"description":"Every letter is assessed using Dr Ahmed Hesham's Exclusive OET Rulebook. Detailed Writing Assessment Within 15 Minutes: criteria-aligned feedback, from the time a completed letter is submitted."}}}
""";

    private static readonly (string Code, string Description, string FeaturesJson)[] LiveRows =
    [
        ("pkg_quick_check", "A quick, balanced check across all four OET skills. The 5 attempts are shared: divide them between Writing and Speaking in any combination (5 in total, not 5 per skill). Listening and Reading exams are separate.", "[\"5 Flexible Writing OR Speaking Assessments\",\"3 OET Listening Practice Exams\",\"3 OET Reading Practice Exams\",\"Rulebook-Based Writing Feedback\",\"Detailed Writing Assessment Within 15 Minutes\",\"30 Days Access\"]"),
        ("pkg_exam_prep_pro", "A complete practice routine across all four OET skills. The 15 attempts are shared: divide them between Writing and Speaking in any combination (15 in total, not 15 per skill). Listening and Reading exams are separate.", "[\"15 Flexible Writing OR Speaking Assessments\",\"6 OET Listening Practice Exams\",\"6 OET Reading Practice Exams\",\"Rulebook-Based Writing Feedback\",\"Detailed Writing Assessment Within 15 Minutes\",\"90 Days Access\"]"),
        ("pkg_oet_mastery", "Unlimited practice across all four OET skills for 6 months, with priority assessment and detailed performance reports.", "[\"Unlimited Writing Letter Assessments\",\"Unlimited Live Virtual-Patient Speaking\",\"Unlimited Listening and Reading Practice\",\"Based on Dr Ahmed Hesham's Exclusive Rulebook\",\"Priority Assessment + Detailed Performance Reports\",\"Detailed Writing Assessment Within 15 Minutes\",\"6 Months Access\"]"),
        ("pkg_listening_starter", "3 OET Listening practice exams, checked instantly against the answer key.", "[\"3 OET Listening Practice Exams\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"30 Days Access\"]"),
        ("pkg_listening_standard", "6 OET Listening practice exams, checked instantly against the answer key.", "[\"6 OET Listening Practice Exams\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"90 Days Access\"]"),
        ("pkg_listening_pro", "Unlimited OET Listening practice for 6 months, checked instantly against the answer key.", "[\"Unlimited Practice\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"6 Months Access\"]"),
        ("pkg_reading_starter", "3 OET Reading practice exams, checked instantly against the answer key.", "[\"3 OET Reading Practice Exams\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"30 Days Access\"]"),
        ("pkg_reading_standard", "6 OET Reading practice exams, checked instantly against the answer key.", "[\"6 OET Reading Practice Exams\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"90 Days Access\"]"),
        ("pkg_reading_pro", "Unlimited OET Reading practice for 6 months, checked instantly against the answer key.", "[\"Unlimited Practice\",\"Instant Answer Checking\",\"No Assessment Credits Required\",\"6 Months Access\"]"),
        ("pkg_writing_starter", "3 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.", "[\"3 Writing Letter Assessments\",\"Based on Dr Ahmed Hesham's Exclusive OET Rulebook\",\"Detailed Writing Assessment Within 15 Minutes\",\"OET Criteria-Based Feedback\",\"30 Days Access\"]"),
        ("pkg_speaking_starter", "3 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.", "[\"3 Live Speaking Cards\",\"Live Virtual Patient\",\"Two-Way Role-Plays\",\"Detailed OET Speaking Feedback\",\"Immersive clinical scenarios: practise empathy, signposting and clear explanations\",\"30 Days Access\"]"),
        ("pkg_writing_standard", "8 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.", "[\"8 Writing Letter Assessments\",\"Based on Dr Ahmed Hesham's Exclusive OET Rulebook\",\"Detailed Writing Assessment Within 15 Minutes\",\"OET Criteria-Based Feedback\",\"90 Days Access\"]"),
        ("pkg_speaking_standard", "8 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.", "[\"8 Live Speaking Cards\",\"Live Virtual Patient\",\"Two-Way Role-Plays\",\"Detailed OET Speaking Feedback\",\"Immersive clinical scenarios: practise empathy, signposting and clear explanations\",\"90 Days Access\"]"),
        ("pkg_writing_pro", "15 complete OET Writing letters, each assessed using Dr Ahmed Hesham's Exclusive OET Rulebook with detailed, criteria-aligned feedback from the time a completed letter is submitted.", "[\"15 Writing Letter Assessments\",\"Based on Dr Ahmed Hesham's Exclusive OET Rulebook\",\"Detailed Writing Assessment Within 15 Minutes\",\"OET Criteria-Based Feedback\",\"6 Months Access\"]"),
        ("pkg_speaking_pro", "15 live, two-way role-plays with a responsive virtual patient, followed by a transcript and detailed OET Speaking feedback.", "[\"15 Live Speaking Cards\",\"Live Virtual Patient\",\"Two-Way Role-Plays\",\"Detailed OET Speaking Feedback\",\"Immersive clinical scenarios: practise empathy, signposting and clear explanations\",\"6 Months Access\"]"),
    ];

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    patch jsonb := $oetpatch${{OverlayPatch}}$oetpatch$::jsonb;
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

    -- Only products the admin overlay already holds: a package not in it keeps reading the new static default.
    FOR k, v IN SELECT key, value FROM jsonb_each(patch -> 'byCode') LOOP
        IF jsonb_typeof(bc -> k) = 'object' THEN
            bc := jsonb_set(bc, ARRAY[k], (bc -> k) || v, false);
        END IF;
    END LOOP;

    FOR k, v IN SELECT key, value FROM jsonb_each(patch -> 'sections') LOOP
        IF jsonb_typeof(sc -> k) = 'object' THEN
            sc := jsonb_set(sc, ARRAY[k], (sc -> k) || v, false);
        END IF;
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

        foreach (var (code, description, featuresJson) in LiveRows)
        {
            migrationBuilder.Sql($"""
UPDATE "BillingAddOns"
SET "Description" = '{Sql(description)}',
    "AiFeaturesJson" = '{Sql(featuresJson)}',
    "UpdatedAt" = now()
WHERE "Code" = '{code}';

UPDATE "BillingAddOnVersions" AS v
SET "Description" = '{Sql(description)}',
    "AiFeaturesJson" = '{Sql(featuresJson)}'
FROM "BillingAddOns" AS a
WHERE v."AddOnId" = a."Id"
  AND a."Code" = '{code}'
  AND (v."Status" = 1 OR v."Id" = a."ActiveVersionId" OR v."Id" = a."LatestVersionId");

UPDATE "ContentPackages" AS cp
SET "Description" = '{Sql(description)}',
    "ComparisonFeaturesJson" = '{Sql(featuresJson)}',
    "UpdatedAt" = now()
FROM "BillingAddOns" AS a
WHERE cp."BillingAddOnId" = a."Id"
  AND a."Code" = '{code}';
""");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy migrations are deliberately not reversed: the previous wording is no longer canonical.
    }
}
