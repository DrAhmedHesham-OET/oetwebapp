using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.TypeSafe;

namespace OetLearner.Api.Services.Writing;

/// <param name="Reason">unreviewed (released without a review) | valid_wording (a stored correction scores valid wording).</param>
/// <param name="Blocked">Why this letter cannot be re-reviewed, or null when it can.</param>
/// <param name="JobState">idle | queued | processing | completed | failed, from its background job.</param>
public sealed record WritingReReviewCandidate(
    Guid SubmissionId,
    string Profession,
    string Reason,
    string? Detail,
    int? Score,
    int RawTotal,
    DateTimeOffset SubmittedAt,
    string InputSource,
    string? Blocked,
    string JobState,
    string? JobMessage);

/// <summary>One finished re-review, read back from its audit row.</summary>
public sealed record WritingReReviewRecent(
    Guid SubmissionId,
    string Action,
    DateTimeOffset At,
    int? RawBefore,
    int? RawAfter,
    int? ScaledBefore,
    int? ScaledAfter,
    string? Refusal);

public sealed record WritingReReviewListing(
    IReadOnlyList<WritingReReviewCandidate> Candidates,
    IReadOnlyList<WritingReReviewRecent> Recent);

public interface IWritingReReviewService
{
    Task<WritingReReviewListing> ListAsync(CancellationToken ct);

    /// <summary>Queues one background job per letter. Only a letter the list offers can be queued. Returns how many were.</summary>
    Task<int> EnqueueAsync(IReadOnlyCollection<Guid> submissionIds, string reason, string adminId, CancellationToken ct);
}

/// <summary>
/// The Writing hub's Re-review panel (owner brief 5 Nov 2026): finds the letters that were released without a review after a
/// reviewer outage and the letters whose stored result still scores valid wording, and queues the admin re-review of them.
/// It runs only on an admin click, never on a schedule and never in CI. The review itself is
/// <see cref="IWritingSubmissionEvaluationPipeline.ReReviewAsync"/>.
/// </summary>
public sealed class WritingReReviewService(LearnerDbContext db, TimeProvider clock) : IWritingReReviewService
{
    private static string JobId(Guid submissionId) => $"jb-wr-rereview-{submissionId:N}";

    public async Task<WritingReReviewListing> ListAsync(CancellationToken ct)
    {
        var wanted = new Dictionary<Guid, (string Reason, string? Detail)>();

        var flagged = await db.WritingTutorReviewAssignments.AsNoTracking()
            .Where(a => a.ReviewReason != null && a.ReviewReason.Contains(WritingJevReviewReasons.ReviewerUnresolved))
            .Select(a => a.SubmissionId)
            .ToListAsync(ct);
        var flaggedReports = await db.WritingAssessmentReportsV11.AsNoTracking()
            .Where(r => flagged.Contains(r.SubmissionId))
            .Select(r => new { r.SubmissionId, r.FeatureRecordJson })
            .ToListAsync(ct);
        // rv_unresolved also marks a reviewed 400+ letter that failed its enhanced check: that letter HAS its review.
        foreach (var report in flaggedReports.Where(r => !WasReviewed(r.FeatureRecordJson)))
        {
            wanted[report.SubmissionId] = ("unreviewed", null);
        }

        var scored = await db.WritingAssessmentErrors.AsNoTracking()
            .Where(e => e.Severity != "info" && !e.IsGroupedDuplicate && e.RuleSource != null && e.RuleSource.StartsWith("AI"))
            .Select(e => new { e.ReportId, e.CandidateWording, e.WhyItMatters })
            .ToListAsync(ct);
        var hits = scored.Where(e => WritingValidWordingGuard.Check(e.CandidateWording, e.WhyItMatters) is not null).ToList();
        if (hits.Count > 0)
        {
            var reportIds = hits.Select(h => h.ReportId).Distinct().ToList();
            var letters = await db.WritingAssessmentReportsV11.AsNoTracking()
                .Where(r => reportIds.Contains(r.Id))
                .Select(r => new { r.Id, r.SubmissionId, r.OriginalLetterSnapshot })
                .ToListAsync(ct);
            var keptIds = await db.AuditEvents.AsNoTracking()
                .Where(a => a.Action == WritingReReviewActions.KeptExisting)
                .Select(a => a.ResourceId)
                .ToListAsync(ct);
            foreach (var letter in letters.Where(l => !keptIds.Contains(l.SubmissionId.ToString())))
            {
                var hit = hits.FirstOrDefault(h => h.ReportId == letter.Id
                    && WritingValidWordingGuard.Check(h.CandidateWording, h.WhyItMatters, letter.OriginalLetterSnapshot) is not null);
                if (hit is not null && !wanted.ContainsKey(letter.SubmissionId))
                {
                    wanted[letter.SubmissionId] = ("valid_wording", hit.CandidateWording);
                }
            }
        }

        var ids = wanted.Keys.ToList();
        var rows = await (
                from s in db.WritingSubmissions.AsNoTracking()
                join r in db.WritingAssessmentReportsV11.AsNoTracking() on s.Id equals r.SubmissionId
                join g in db.WritingGrades.AsNoTracking() on s.Id equals g.SubmissionId
                where ids.Contains(s.Id)
                select new
                {
                    s.Id,
                    s.SubmittedAt,
                    s.InputSource,
                    s.Status,
                    HasPrimary = s.ProviderResultJson != null,
                    r.Profession,
                    r.EstimatedPracticeScore,
                    g.RawTotal,
                })
            .ToListAsync(ct);
        var humanReviewed = await db.WritingTutorReviews.AsNoTracking()
            .Where(t => ids.Contains(t.SubmissionId) && t.SubmittedAt != null)
            .Select(t => t.SubmissionId)
            .ToListAsync(ct);
        var jobIds = ids.Select(JobId).ToList();
        var jobs = await db.BackgroundJobs.AsNoTracking()
            .Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.State, j.StatusMessage })
            .ToDictionaryAsync(j => j.Id, ct);

        var candidates = rows
            .OrderBy(r => r.SubmittedAt)
            .Select(r =>
            {
                jobs.TryGetValue(JobId(r.Id), out var job);
                string? blocked = r.Status != WritingSubmissionStatuses.Graded ? "The letter is being graded again."
                    : !r.HasPrimary ? "No stored first-stage grade to review."
                    : humanReviewed.Contains(r.Id) ? "A tutor has reviewed this letter."
                    : null;
                return new WritingReReviewCandidate(
                    r.Id, r.Profession, wanted[r.Id].Reason, wanted[r.Id].Detail, r.EstimatedPracticeScore, r.RawTotal,
                    r.SubmittedAt, r.InputSource, blocked, (job?.State ?? AsyncState.Idle).ToString().ToLowerInvariant(), job?.StatusMessage);
            })
            .ToList();

        var audits = await db.AuditEvents.AsNoTracking()
            .Where(a => a.Action == WritingReReviewActions.Applied
                || a.Action == WritingReReviewActions.KeptExisting
                || a.Action == WritingReReviewActions.Refused)
            .OrderByDescending(a => a.OccurredAt)
            .Take(60)
            .Select(a => new { a.ResourceId, a.Action, a.OccurredAt, a.Details })
            .ToListAsync(ct);

        return new WritingReReviewListing(candidates, audits.Select(a => ReadRecent(a.ResourceId, a.Action, a.OccurredAt, a.Details)).ToList());
    }

    public async Task<int> EnqueueAsync(IReadOnlyCollection<Guid> submissionIds, string reason, string adminId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.Validation("writing_rereview_reason_required", "A reason is required to re-review a letter.");
        }

        var listing = await ListAsync(ct);
        var queued = 0;
        foreach (var candidate in listing.Candidates.Where(c => c.Blocked is null && submissionIds.Contains(c.SubmissionId)))
        {
            if (candidate.JobState is "queued" or "processing") continue;

            var now = clock.GetUtcNow();
            var jobId = JobId(candidate.SubmissionId);
            var job = await db.BackgroundJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job is null)
            {
                job = new BackgroundJobItem { Id = jobId, CreatedAt = now };
                db.BackgroundJobs.Add(job);
            }

            job.Type = JobType.WritingReReview;
            job.State = AsyncState.Queued;
            job.ResourceId = candidate.SubmissionId.ToString("N");
            job.PayloadJson = JsonSerializer.Serialize(new { requestedBy = adminId, requestedAt = now, reason = reason.Trim() });
            job.StatusReasonCode = "queued";
            job.StatusMessage = "Re-review queued.";
            job.AvailableAt = now;
            job.LastTransitionAt = now;
            job.Retryable = true;
            job.RetryCount = 0;
            job.RetryAfterMs = null;
            job.AttemptId = null;
            queued++;
        }

        await db.SaveChangesAsync(ct);
        return queued;
    }

    private static bool WasReviewed(string? featureRecordJson)
    {
        if (string.IsNullOrWhiteSpace(featureRecordJson)) return false;
        try
        {
            using var document = JsonDocument.Parse(featureRecordJson);
            return document.RootElement.TryGetProperty("review", out var review)
                && review.ValueKind == JsonValueKind.Object
                && review.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.GetString() == "reviewed";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static WritingReReviewRecent ReadRecent(string? resourceId, string action, DateTimeOffset at, string? details)
    {
        _ = Guid.TryParse(resourceId, out var submissionId);
        int? rawBefore = null, rawAfter = null, scaledBefore = null, scaledAfter = null;
        string? refusal = null;
        try
        {
            using var document = JsonDocument.Parse(details ?? "{}");
            var root = document.RootElement;
            if (root.TryGetProperty("why", out var why)) refusal = why.GetString();
            if (root.TryGetProperty("summary", out var summary))
            {
                rawBefore = summary.GetProperty("rawBefore").GetInt32();
                rawAfter = summary.GetProperty("rawAfter").GetInt32();
                scaledBefore = summary.GetProperty("scaledBefore").GetInt32();
                scaledAfter = summary.GetProperty("scaledAfter").GetInt32();
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // An unreadable row still shows its action and time.
        }

        return new WritingReReviewRecent(submissionId, action, at, rawBefore, rawAfter, scaledBefore, scaledAfter, refusal);
    }
}
