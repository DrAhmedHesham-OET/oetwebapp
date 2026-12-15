using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Keeps a Paper-Based attempt's status true to the letter it created (15 Dec 2026 incident: the linked submission failed with
/// <c>credits_insufficient</c> while the attempt stayed "Assessing" for ever, so the learner saw a spinner and support saw nothing).
/// Two-way and idempotent: a Failed submission moves the attempt to <see cref="WritingPaperStatuses.AssessmentFailed"/>; a submission
/// that is running again (the learner's Retry, an admin recovery) moves it back to <see cref="WritingPaperStatuses.Assessing"/>.
/// A graded letter is never touched, and the submission is only read.
/// </summary>
public static class WritingPaperAssessmentSync
{
    /// <summary>Syncs one attempt. Returns true when it changed (and saved).</summary>
    public static async Task<bool> SyncAsync(LearnerDbContext db, WritingPaperAttempt attempt, DateTimeOffset now, CancellationToken ct)
    {
        if (attempt.SubmissionId is not { } submissionId) return false;
        if (attempt.Status is not (WritingPaperStatuses.Assessing or WritingPaperStatuses.AssessmentFailed)) return false;

        var submission = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.Id == submissionId)
            .Select(s => new { s.Status, s.FailureCode })
            .FirstOrDefaultAsync(ct);
        if (submission is null) return false;

        if (attempt.Status == WritingPaperStatuses.Assessing && submission.Status == WritingSubmissionStatuses.Failed)
        {
            attempt.Status = WritingPaperStatuses.AssessmentFailed;
            attempt.LastErrorCode = Truncate(submission.FailureCode ?? "assessment_failed", 64);
            attempt.StatusReason = Truncate($"The letter's assessment stopped ({attempt.LastErrorCode}). Pages and transcript are kept.", 500);
            attempt.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return true;
        }

        if (attempt.Status == WritingPaperStatuses.AssessmentFailed && submission.Status != WritingSubmissionStatuses.Failed)
        {
            attempt.Status = WritingPaperStatuses.Assessing;
            attempt.LastErrorCode = null;
            attempt.StatusReason = null;
            attempt.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return true;
        }

        return false;
    }

    /// <summary>Sweep: every attempt whose status disagrees with its failed (or running again) submission. Bounded; returns how many changed.</summary>
    public static async Task<int> SyncBatchAsync(LearnerDbContext db, DateTimeOffset now, int batch, CancellationToken ct)
    {
        var take = Math.Clamp(batch, 1, 500);
        var since = now.AddDays(-30);
        var changed = 0;

        var failed = await (
            from a in db.WritingPaperAttempts
            join s in db.WritingSubmissions on a.SubmissionId equals s.Id
            where a.Status == WritingPaperStatuses.Assessing
                && s.Status == WritingSubmissionStatuses.Failed
                && a.UpdatedAt > since
            orderby a.UpdatedAt
            select a).Take(take).ToListAsync(ct);
        foreach (var attempt in failed)
        {
            if (await SyncAsync(db, attempt, now, ct)) changed++;
        }

        var recovered = await (
            from a in db.WritingPaperAttempts
            join s in db.WritingSubmissions on a.SubmissionId equals s.Id
            where a.Status == WritingPaperStatuses.AssessmentFailed
                && s.Status != WritingSubmissionStatuses.Failed
                && a.UpdatedAt > since
            orderby a.UpdatedAt
            select a).Take(take).ToListAsync(ct);
        foreach (var attempt in recovered)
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
