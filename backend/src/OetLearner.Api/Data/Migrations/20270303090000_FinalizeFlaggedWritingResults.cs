using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner order (4 Nov 2026): finalize and publish every Writing result held for tutor review and do not wait for tutors. Nobody
/// had ever opened that queue, so 230 results were missing from Dashboard, Progress and Readiness.
///
/// <para>A flagged grade becomes an ordinary final grade: its assignment is closed and keeps its reasons, the stored readiness
/// snapshot of each affected learner is expired, and one audit event records the counts. No score, band, criterion or report
/// changes. A learner's own open tutor request (a row whose grade is not flagged) is left alone. Running it again does nothing.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270303090000_FinalizeFlaggedWritingResults")]
public partial class FinalizeFlaggedWritingResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
DO $$
DECLARE
    v_now timestamptz := now();
    v_assignments int;
    v_grades int;
BEGIN
    UPDATE "ReadinessSnapshots"
    SET "ExpiresAt" = v_now
    WHERE "ExpiresAt" > v_now
      AND "UserId" IN (
          SELECT s."UserId"
          FROM "WritingGrades" g
          JOIN "WritingSubmissions" s ON s."Id" = g."SubmissionId"
          WHERE g."ConfidenceFlag" = 'jev_review');

    UPDATE "WritingTutorReviewAssignments"
    SET "Status" = 'released',
        "ReleasedAt" = v_now
    WHERE "Status" = 'pending'
      AND "TutorId" = ''
      AND "SubmissionId" IN (SELECT "SubmissionId" FROM "WritingGrades" WHERE "ConfidenceFlag" = 'jev_review');
    GET DIAGNOSTICS v_assignments = ROW_COUNT;

    UPDATE "WritingGrades"
    SET "ConfidenceFlag" = 'medium'
    WHERE "ConfidenceFlag" = 'jev_review';
    GET DIAGNOSTICS v_grades = ROW_COUNT;

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text),
        v_now, 'system', NULL, 'System', 'writing.flagged_results_finalized', 'WritingGrade', 'owner-2026-11-04',
        json_build_object(
            'gradesFinalized', v_grades,
            'assignmentsClosed', v_assignments,
            'rule', 'owner-2026-11-04')::text);
END $$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Deliberately empty: which grades were flagged stays on the closed assignments, and a result is never held again.
    }
}
