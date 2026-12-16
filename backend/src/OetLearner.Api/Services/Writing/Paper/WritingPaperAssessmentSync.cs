using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Keeps a Paper-Based attempt's status true to the letter it created. Two incidents: a submission that failed with
/// <c>credits_insufficient</c> (15 Dec 2026) and graded letters (16 Dec 2026) both left the attempt "Assessing" for ever.
/// Two-way and idempotent: graded moves the attempt to <see cref="WritingPaperStatuses.Completed"/>, failed to
/// <see cref="WritingPaperStatuses.AssessmentFailed"/>, and anything running (a Retry, a regrade) back to
/// <see cref="WritingPaperStatuses.Assessing"/>. The submission is only read: no grade, result or credit is touched.
/// </summary>
public static class WritingPaperAssessmentSync
{
    /// <summary>Syncs one attempt. Returns true when it changed (and saved).</summary>
    public static async Task<bool> SyncAsync(LearnerDbContext db, WritingPaperAttempt attempt, DateTimeOffset now, CancellationToken ct)
    {
        if (attempt.SubmissionId is not { } submissionId) return false;
        if (attempt.Status is not (WritingPaperStatuses.Assessing or WritingPaperStatuses.AssessmentFailed or WritingPaperStatuses.Completed)) return false;

        var submission = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.Id == submissionId)
            .Select(s => new { s.Status, s.FailureCode })
            .FirstOrDefaultAsync(ct);
        if (submission is null) return false;

        var target = submission.Status switch
        {
            WritingSubmissionStatuses.Graded => WritingPaperStatuses.Completed,
            WritingSubmissionStatuses.Failed => WritingPaperStatuses.AssessmentFailed,
            _ => WritingPaperStatuses.Assessing,
        };
        if (attempt.Status == target) return false;

        if (target == WritingPaperStatuses.AssessmentFailed)
        {
            attempt.LastErrorCode = Truncate(submission.FailureCode ?? "assessment_failed", 64);
            attempt.StatusReason = Truncate($"The letter's assessment stopped ({attempt.LastErrorCode}). Pages and transcript are kept.", 500);
        }
        else if (attempt.Status == WritingPaperStatuses.AssessmentFailed)
        {
            attempt.LastErrorCode = null;
            attempt.StatusReason = null;
        }

        attempt.Status = target;
        attempt.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Sweep: every attempt whose status disagrees with its submission. Bounded; returns how many changed.</summary>
    public static async Task<int> SyncBatchAsync(LearnerDbContext db, DateTimeOffset now, int batch, CancellationToken ct)
    {
        var take = Math.Clamp(batch, 1, 500);

        // No age limit: a mismatch is wrong however old it is, and each row leaves this set as soon as it is fixed.
        var mismatched = await (
            from a in db.WritingPaperAttempts
            join s in db.WritingSubmissions on a.SubmissionId equals s.Id
            where (a.Status == WritingPaperStatuses.Assessing
                    && (s.Status == WritingSubmissionStatuses.Graded || s.Status == WritingSubmissionStatuses.Failed))
                || (a.Status == WritingPaperStatuses.AssessmentFailed && s.Status != WritingSubmissionStatuses.Failed)
                || (a.Status == WritingPaperStatuses.Completed && s.Status != WritingSubmissionStatuses.Graded)
            orderby a.UpdatedAt
            select a).Take(take).ToListAsync(ct);

        var changed = 0;
        foreach (var attempt in mismatched)
        {
            if (await SyncAsync(db, attempt, now, ct)) changed++;
        }

        return changed;
    }

    /// <summary>The learner-safe words for a failed assessment, by the recorded failure code. Never a provider name, never "AI".</summary>
    public static (string Message, string NextAction) Describe(string? failureCode) => failureCode switch
    {
        WritingGradeFailureCodes.CreditsInsufficient => (
            "Your letter and its pages are saved, but we could not reserve the assessment credit for it, so it has not been assessed yet.",
            "Add credits, then open My Writing Submissions and choose Retry. No page needs to be uploaded again. If you believe you have enough credit, please contact support."),
        WritingGradeFailureCodes.TaskNotReady or WritingGradeFailureCodes.ManualReview or WritingGradeFailureCodes.LetterInvalid => (
            "Your letter and its pages are saved, but it could not be assessed automatically.",
            "Please contact support and we will complete the assessment for you. You do not need to upload anything again."),
        _ => (
            "Your letter and its pages are saved, but the assessment did not finish.",
            "Open My Writing Submissions and choose Retry. If it does not complete, please contact support. No page needs to be uploaded again."),
    };

    private static string? Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}
