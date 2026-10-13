using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Writing review wording alignment (owner decision, 13 Oct 2026). The owner confirmed that a Writing letter gets a
/// second quality review while human mentor review happens only when required or requested, and that 15 minutes is a
/// MINIMUM review window, not a guaranteed maximum. The public package copy therefore no longer claims that every
/// letter is "reviewed and assessed by our mentors" or delivered "within 15 minutes".
///
/// <para>
/// Same method as the earlier copy passes: exact fixed phrases only, applied to the admin overlay document
/// (<c>RuntimeSettings.CatalogPresentationJson</c>) and mirrored onto the live plan / add-on / version / package rows.
/// Anything else an admin wrote is left untouched; a row that does not contain a phrase is not written. Idempotent.
/// No price, name, count, validity, entitlement or code is touched. Postgres-only SQL.
/// </para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270201090000_WritingReviewWordingAlignment")]
public partial class WritingReviewWordingAlignment : Migration
{
    private static readonly (string Old, string New)[] Replacements =
    {
        ("Every submitted Writing letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and Rulebook, with detailed Writing assessment delivered within 15 minutes of submission.",
         "Every submitted Writing letter is assessed using Dr Ahmed Hesham's lectures and Rulebook, with a second quality review; detailed Writing assessment is typically released after a minimum 15-minute review window. Human mentor review is available when required or requested."),
        ("Every Writing letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook, with detailed feedback aligned with the latest published OET Writing criteria. Receive your detailed Writing assessment within 15 minutes of submission.",
         "Every Writing letter is assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook, with a second quality review and detailed feedback aligned with the latest published OET Writing criteria. Detailed Writing assessment is typically released after a minimum 15-minute review window. Human mentor review is available when required or requested."),
        ("unlimited Writing letters reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook,",
         "unlimited Writing letters assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook with a second quality review,"),
        ("Writing assessments are returned within 15 minutes of submission.",
         "Detailed Writing assessment is typically released after a minimum 15-minute review window. Human mentor review is available when required or requested."),
        ("Every letter is reviewed and assessed by our mentors using Dr Ahmed Hesham's lectures and exclusive Rulebook, in line with the latest published OET Writing criteria.",
         "Every letter is assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook, in line with the latest published OET Writing criteria, with a second quality review. Human mentor review is available when required or requested."),
        ("Receive your detailed, criterion-by-criterion assessment within 15 minutes of submission, with clear explanations of your mistakes and practical steps to improve your next letter.",
         "Detailed assessment is typically released after a minimum 15-minute review window, with clear explanations of your mistakes and practical steps to improve your next letter."),
        ("Flexible mentor-reviewed Writing assessments or immersive live virtual-patient Speaking role-plays, plus Listening and Reading practice exams",
         "Flexible Writing assessments with a second quality review or immersive live virtual-patient Speaking role-plays, plus Listening and Reading practice exams"),
        ("Unlimited mentor-reviewed Writing assessments, immersive live virtual-patient Speaking role-plays, unlimited Listening and Reading practice, and priority access",
         "Unlimited Writing assessments with a second quality review, immersive live virtual-patient Speaking role-plays, unlimited Listening and Reading practice, and priority access"),
        ("Mentor-reviewed OET Writing letters with detailed, criterion-based assessment",
         "OET Writing letters with a second quality review and detailed, criterion-based assessment"),
        ("Unlimited Writing letter assessments reviewed by our mentors",
         "Unlimited Writing letter assessments with a second quality review"),
        ("Writing letters reviewed and assessed by our mentors",
         "Writing letters assessed with a second quality review"),
        ("Every letter reviewed and assessed by our mentors",
         "Every letter assessed with a second quality review"),
        ("Detailed assessment within 15 minutes of submission",
         "Detailed assessment typically released after a minimum 15-minute review window"),
        ("Prepare across all four OET skills with mentor-reviewed Writing assessments, immersive live virtual-patient Speaking role-plays, and Listening and Reading practice exams.",
         "Prepare across all four OET skills with Writing assessments that include a second quality review, immersive live virtual-patient Speaking role-plays, and Listening and Reading practice exams."),
        ("More than a score: every letter is reviewed and assessed by our mentors, guided by Dr Ahmed Hesham's lectures and exclusive Rulebook. Detailed feedback within 15 minutes.",
         "More than a score: every letter is assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook, with a second quality review. Detailed feedback is typically released after a minimum 15-minute review window; human mentor review is available when required or requested."),
    };

    private static readonly (string Table, string Column)[] Targets =
    {
        ("RuntimeSettings", "CatalogPresentationJson"),
        ("BillingPlans", "Description"),
        ("BillingPlanVersions", "Description"),
        ("BillingAddOns", "Description"),
        ("BillingAddOns", "AiFeaturesJson"),
        ("BillingAddOnVersions", "Description"),
        ("BillingAddOnVersions", "AiFeaturesJson"),
        ("ContentPackages", "Description"),
        ("ContentPackages", "ComparisonFeaturesJson"),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var (table, column) in Targets)
        {
            var expression = $"\"{column}\"";
            foreach (var (oldText, newText) in Replacements)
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
        // Copy migrations are deliberately not reversed: the previous wording is no longer canonical.
    }

    private static string Sql(string value) => value.Replace("'", "''");
}
