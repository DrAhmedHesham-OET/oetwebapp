using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Global product card simplification (owner ads funnel spec v1.2, 1 Dec 2026, pages 16-17, QA-19..QA-21;
/// docs/CARD-SIMPLIFICATION-2026-12-01.md). Data only, hand-authored, idempotent, Npgsql only.
///
/// Rewrites the "Best for", description and format lines of the admin package copy overlay
/// (<c>RuntimeSettings.CatalogPresentationJson -> websitePackages.byCode.*</c>) to the simplified card copy. A field is
/// changed ONLY while it still holds the exact previous text, so an admin's own later wording is never overwritten. Features,
/// names, badges, chips, prices, access windows and entitlements are untouched: the copy edit removes repetition only.
/// Entries the overlay does not carry already read the new factory defaults (lib/catalog-website-packages.ts).
/// Must stay equal to lib/catalog-website-packages.ts, Data/Seeds/oet-2026-catalog.json and CourseBundleCatalogService.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270320130000_CardSimplification")]
public partial class CardSimplification : Migration
{
    private const string AuditAction = "CardSimplification";
    private const string Rule = "owner-2026-12-01-card-simplification";

    // (previous text, simplified text). Every previous text is unique, so one table serves every field.
    private static readonly (string Old, string New)[] Pairs =
    [
        ("Medicine candidates who want one comprehensive recorded course covering the full exam.",
         "Structured preparation from scratch."),
        ("Physiotherapy candidates who want one comprehensive recorded course covering the full exam.",
         "Structured preparation from scratch."),
        ("Allied Health Profession candidates who want one comprehensive recorded course covering the full exam.",
         "Structured preparation from scratch."),
        ("Pharmacists who want profession-specific OET preparation rather than a general course.",
         "Structured preparation from scratch."),
        ("OET candidates who want the full course, the TutorBook and unrestricted website practice.",
         "Unlimited practice and long-term preparation."),
        ("Candidates who want everything in the Full Course plus the recall-based TutorBook with permanent updates.",
         "Complete preparation with recent recalls."),
        ("Candidates who want the complete recorded course with personal feedback and plenty of Writing and Speaking practice.",
         "Guided learning with exam-style practice."),
        ("Candidates with limited time who want focused preparation across all four sub-tests.",
         "Candidates with limited preparation time."),
        ("Crash-course candidates who want personal Writing feedback from Dr Ahmed Hesham.",
         "Candidates with limited preparation time."),
        ("Crash-course candidates who want personal feedback and the recall-based TutorBook with permanent updates.",
         "Candidates with limited preparation time."),
        ("Nurses who need a complete recorded course without bundled assessments.",
         "Core Nursing preparation."),
        ("Nursing candidates who want OET preparation plus extra English foundation support.",
         "Nursing prep with added support."),
        ("Candidates who mainly need structured Writing training.",
         "Improve Writing technique and structure."),
        ("Candidates who want Writing teaching plus limited correction.",
         "Writing improvement with expert feedback."),
        ("Candidates who want a focused Writing bundle with several corrected letters.",
         "Writing improvement with expert feedback."),
        ("Candidates who want the most balanced Writing course and feedback package.",
         "Writing improvement with expert feedback."),
        ("Candidates who need more intensive Writing correction before the exam.",
         "Writing improvement with expert feedback."),
        ("Candidates who need intensive Writing support and repeated detailed feedback.",
         "Writing improvement with expert feedback."),
        ("Candidates who want a dedicated Speaking course without a full four-subtest package.",
         "Build confidence in OET role-plays."),
        ("Candidates who mainly need Writing and Speaking preparation.",
         "Focused Writing and Speaking preparation."),
        ("Candidates who want the most complete package for the two productive sub-tests.",
         "Writing and Speaking with expert feedback."),
        ("Candidates who want a quick, balanced readiness check before moving to a larger package.",
         "Check your current exam readiness."),
        ("Candidates seeking a balanced preparation package across Writing, Speaking, Listening and Reading.",
         "Regular practice across all four skills."),
        ("Candidates who want comprehensive, ongoing practice and assessment across all four OET skills.",
         "Intensive, unlimited four-skill practice."),
        ("Candidates who want intensive Writing assessment and structured guidance over six months.",
         "Intensive Writing practice and feedback."),
        ("Candidates seeking intensive, exam-style Speaking immersion with 15 live virtual-patient role-plays and detailed feedback.",
         "Repeated live Speaking practice."),
        ("Candidates who want complete 2026 recall-based practice for Listening, Reading, Writing and Speaking in one book.",
         "Focused revision using recall-based exams."),
        ("A complete recorded OET course with 5 personal Writing letters by Dr Ahmed Hesham, 1 private Speaking session with an Expert Tutor and website practice (Writing, Speaking and, for Computer-Based candidates, Listening and Reading exams).",
         "A complete recorded OET course with personal feedback and website practice."),
        ("Everything in the Full OET Course, PLUS the 2026 TutorBook with 10 Recall-Based Exams, model answers and permanent updates: a £25 upgrade.",
         "Everything in the Full OET Course, plus the 2026 TutorBook of Recalls."),
        ("Everything in the Full OET Course, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates.",
         "Everything in the Full OET Course, plus the 2026 TutorBook of Recalls."),
        ("Everything in the Complete OET Bundle, plus unlimited eligible website practice, the Basic English Course as a free gift and SAMI 24/7 for 12 months.",
         "Everything in the Complete OET Bundle, plus unlimited eligible website practice and the Basic English Course as a free gift."),
        ("Full recorded Crash Course plus website practice: 4 Writing assessments, 4 Speaking Cards and, for Computer-Based candidates, 6 Listening and 6 Reading exams.",
         "The full recorded Crash Course with website practice."),
        ("Everything in Full Crash Essential, PLUS 5 personal Writing letters assessed by Dr Ahmed Hesham.",
         "Everything in Full Crash Essential, plus personal Writing correction by Dr Ahmed Hesham."),
        ("Everything in Full Crash + 5 Personal Writing Assessments, PLUS the 2026 TutorBook of Recalls with 10 full recall-based exams.",
         "Everything in Full Crash + 5 Personal Writing Assessments, plus the 2026 TutorBook of Recalls."),
        ("A combined productive-skills package including the full recorded Writing course and the full recorded Speaking course. It is suitable for candidates who are confident in Listening and Reading and want to focus on Writing and Speaking.",
         "A combined productive-skills package including the full recorded Writing course and the full recorded Speaking course."),
        ("Our most comprehensive Nursing OET preparation package, combining the complete Nursing OET course with personalised Writing and Speaking assessments, practice credits, the full Basic English foundation course, and the Tutor Book of OET Recalls. Designed for candidates who want complete OET preparation, expert feedback, stronger English foundations, and extensive exam-focused practice in one premium package.",
         "Our most comprehensive Nursing OET preparation package, combining the complete Nursing OET course with personalised Writing and Speaking assessments, practice credits, the full Basic English foundation course, and the Tutor Book of OET Recalls."),
        ("A complete, condensed and exam-focused recorded Medicine course covering Listening, Reading, Writing and Speaking. It is designed for candidates who want a structured route through all four OET sub-tests with the freedom to repeat lessons throughout the access period.",
         "A complete, condensed and exam-focused recorded Medicine course covering Listening, Reading, Writing and Speaking."),
        ("A complete, condensed and exam-focused recorded Physiotherapy course covering Listening, Reading, Writing and Speaking. It is designed for candidates who want a structured route through all four OET sub-tests with the freedom to repeat lessons throughout the access period.",
         "A complete, condensed and exam-focused recorded Physiotherapy course covering Listening, Reading, Writing and Speaking."),
        ("A complete, condensed and exam-focused recorded Allied Health Profession course covering Listening, Reading, Writing and Speaking. It is designed for candidates who want a structured route through all four OET sub-tests with the freedom to repeat lessons throughout the access period.",
         "A complete, condensed and exam-focused recorded Allied Health Profession course covering Listening, Reading, Writing and Speaking."),
        ("Recorded videos plus 2 Writing assessments",
         "Recorded videos plus personal Writing letter assessments"),
        ("Recorded videos plus 3 Writing assessments",
         "Recorded videos plus personal Writing letter assessments"),
        ("Recorded videos plus 5 Writing assessments",
         "Recorded videos plus personal Writing letter assessments"),
        ("Recorded videos plus 7 Writing assessments",
         "Recorded videos plus personal Writing letter assessments"),
        ("Recorded videos plus 10 Writing assessments",
         "Recorded videos plus personal Writing letter assessments"),
        ("Recorded Writing and Speaking courses, 5 personal Writing letters and 1 private Speaking session",
         "Recorded Writing and Speaking courses plus personal feedback"),
        ("The Recorded Writing Crash Course bundled with 2 Writing letter assessments. It gives candidates the full Writing explanation plus a small amount of personalised feedback.",
         ""),
        ("The Recorded Writing Crash Course bundled with 3 Writing letter assessments. It combines the full Writing explanation with personalised assessment support.",
         ""),
        ("The Recorded Writing Crash Course bundled with 5 Writing letter assessments. It is the recommended Writing bundle for candidates who want structured lessons and a strong amount of personalised correction.",
         ""),
        ("The Recorded Writing Crash Course bundled with 7 Writing letter assessments. It is designed for candidates who want deeper Writing practice and repeated feedback.",
         ""),
        ("The Recorded Writing Crash Course bundled with 10 Writing letter assessments. This is the heaviest Writing-focused option and is designed for candidates who want maximum correction practice.",
         ""),
        ("A flagship Writing and Speaking combo package that includes the full recorded Writing course, full recorded Speaking course, 1 private Speaking session and 5 personal Writing letters.",
         ""),
    ];

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var values = string.Join(",\n            ", Pairs.Select(p => $"('{Sql(p.Old)}', '{Sql(p.New)}')"));

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_now timestamptz := now();
    raw text;
    doc jsonb;
    wp jsonb;
    bc jsonb;
    entry jsonb;
    before_entry jsonb;
    k text;
    f text;
    v_new text;
    changes jsonb := '{}'::jsonb;
BEGIN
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

    FOR k IN SELECT jsonb_object_keys(bc) LOOP
        entry := bc -> k;
        IF jsonb_typeof(entry) <> 'object' THEN
            CONTINUE;
        END IF;
        before_entry := entry;

        FOREACH f IN ARRAY ARRAY['description', 'bestFor', 'formatLine'] LOOP
            IF jsonb_typeof(entry -> f) = 'string' THEN
                v_new := NULL;
                SELECT p.new_text INTO v_new
                FROM (VALUES
            {{values}}
                ) AS p(old_text, new_text)
                WHERE p.old_text = entry ->> f;
                IF v_new IS NOT NULL THEN
                    entry := jsonb_set(entry, ARRAY[f], to_jsonb(v_new), true);
                END IF;
            END IF;
        END LOOP;

        IF entry <> before_entry THEN
            bc := jsonb_set(bc, ARRAY[k], entry, true);
            changes := changes || jsonb_build_object(k, jsonb_build_object('before', before_entry, 'after', entry));
        END IF;
    END LOOP;

    IF changes = '{}'::jsonb THEN
        RETURN;
    END IF;

    wp := wp || jsonb_build_object('byCode', bc);
    doc := doc || jsonb_build_object('websitePackages', wp);

    UPDATE "RuntimeSettings"
    SET "CatalogPresentationJson" = doc::text,
        "UpdatedAt" = v_now
    WHERE "Id" = 'default';

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || 'card-simplification'),
        v_now, 'system', NULL, 'System', '{{AuditAction}}', 'RuntimeSettings', 'default',
        json_build_object('codes', (SELECT jsonb_agg(c) FROM jsonb_object_keys(changes) AS c), 'changes', changes,
                          'rule', '{{Rule}}')::text);
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Copy is not reversed by a rollback; an admin edits it in Admin > Billing > Pricing > Packages.
    }
}
