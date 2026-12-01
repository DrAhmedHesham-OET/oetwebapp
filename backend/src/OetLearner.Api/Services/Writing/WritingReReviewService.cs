using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.TypeSafe;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

/// <param name="Reason">unreviewed (released without a review) | valid_wording (a stored correction scores valid wording) |
/// source_grounding (a stored correction calls a fact absent from the case notes that IS in them) | admin_selected (queued
/// by id for a false correction the checks cannot prove, such as one about the task sheet's writer line).</param>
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
    /// <param name="named">Letters the admin names by id; they are listed and checked like the rest.</param>
    Task<WritingReReviewListing> ListAsync(CancellationToken ct, IReadOnlyCollection<Guid>? named = null);

    /// <summary>Queues one background job per letter that is graded, has a stored grade and no tutor review. Returns how many were.</summary>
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

    public async Task<WritingReReviewListing> ListAsync(CancellationToken ct, IReadOnlyCollection<Guid>? named = null)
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
            .Select(e => new { e.ReportId, e.CandidateWording, e.WhyItMatters, e.Correction })
            .ToListAsync(ct);
        var hits = scored.Where(e => WritingValidWordingGuard.Check(e.CandidateWording, e.WhyItMatters, fix: e.Correction) is not null).ToList();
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
                    && WritingValidWordingGuard.Check(h.CandidateWording, h.WhyItMatters, letter.OriginalLetterSnapshot, h.Correction) is not null);
                if (hit is not null && !wanted.ContainsKey(letter.SubmissionId))
                {
                    wanted[letter.SubmissionId] = ("valid_wording", hit.CandidateWording);
                }
            }
        }

        // Owner QA report 30 Nov 2026 (Finding A): a stored grader finding that calls a fact absent from the case notes while
        // the deterministic source check proves it is there (an address written "St" in the notes and "Street" in the letter).
        // The candidate page already hides such a finding at read time; the re-review lets the criterion it lowered recover.
        var absenceClaims = scored.Where(e => WritingSourcePresenceEngine.AllegesAbsence(e.WhyItMatters)).ToList();
        if (absenceClaims.Count > 0)
        {
            var absenceReportIds = absenceClaims.Select(h => h.ReportId).Distinct().ToList();
            var absenceLetters = await (
                    from r in db.WritingAssessmentReportsV11.AsNoTracking()
                    join s in db.WritingSubmissions.AsNoTracking() on r.SubmissionId equals s.Id
                    where absenceReportIds.Contains(r.Id)
                    select new { r.Id, r.SubmissionId, s.ScenarioId, r.OriginalLetterSnapshot, r.CaseNotesSnapshot, r.TaskSnapshot })
                .ToListAsync(ct);
            // The report keeps the notes it was marked on, so a fact an admin added to the task afterwards (owner QA, 1 Dec
            // 2026: the missing Adam White address) is only in today's notes, which are also what the re-review reads.
            var scenarioIds = absenceLetters.Select(l => l.ScenarioId).Distinct().ToList();
            var currentNotes = (await db.WritingScenarioStructuredSentences.AsNoTracking()
                    .Where(x => scenarioIds.Contains(x.ScenarioId))
                    .OrderBy(x => x.Ordinal)
                    .ToListAsync(ct))
                .GroupBy(x => x.ScenarioId)
                .ToDictionary(g => g.Key, g => WritingAssessmentPreflightService.JoinCaseNotes(g.ToList()));
            var keptAbsenceIds = await db.AuditEvents.AsNoTracking()
                .Where(a => a.Action == WritingReReviewActions.KeptExisting)
                .Select(a => a.ResourceId)
                .ToListAsync(ct);
            foreach (var letter in absenceLetters.Where(l => !keptAbsenceIds.Contains(l.SubmissionId.ToString())))
            {
                if (wanted.ContainsKey(letter.SubmissionId)) continue;
                var notesToday = currentNotes.GetValueOrDefault(letter.ScenarioId);
                var hit = absenceClaims.FirstOrDefault(h => h.ReportId == letter.Id
                    && (WritingSourcePresence.IsFalseAbsenceClaim(
                            h.CandidateWording, h.WhyItMatters, letter.OriginalLetterSnapshot, letter.CaseNotesSnapshot, letter.TaskSnapshot, out _)
                        || WritingSourcePresence.IsFalseAbsenceClaim(
                            h.CandidateWording, h.WhyItMatters, letter.OriginalLetterSnapshot, notesToday, letter.TaskSnapshot, out _)));
                if (hit is not null)
                {
                    wanted[letter.SubmissionId] = ("source_grounding", hit.CandidateWording);
                }
            }
        }

        foreach (var id in named ?? [])
        {
            wanted.TryAdd(id, ("admin_selected", null));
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
            .Select(j => new { j.Id, j.State, j.StatusReasonCode, j.StatusMessage })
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
                    r.SubmittedAt, r.InputSource, blocked,
                    job is null ? "idle"
                        : job.StatusReasonCode == WritingReReviewWorker.QueuedReason ? "queued"
                        : job.StatusReasonCode == WritingReReviewWorker.RunningReason ? "processing"
                        : job.State.ToString().ToLowerInvariant(),
                    job?.StatusMessage);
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

        var listing = await ListAsync(ct, submissionIds);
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

            // Idle, not Queued: the shared job loop runs its jobs one after another, and a review of many minutes there would
            // hold up every job behind it. WritingReReviewWorker is the only reader of these rows.
            job.Type = JobType.WritingReReview;
            job.State = AsyncState.Idle;
            job.ResourceId = candidate.SubmissionId.ToString("N");
            job.PayloadJson = JsonSerializer.Serialize(new { requestedBy = adminId, requestedAt = now, reason = reason.Trim() });
            job.StatusReasonCode = WritingReReviewWorker.QueuedReason;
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

/// <summary>
/// Runs the queued re-reviews one at a time in the ai-worker, on its own loop: a review of many minutes in the shared job
/// loop would hold up every job claimed behind it, and a batch running side by side would crowd live letters off the Codex
/// lanes. A reviewer failure retries with growing delays and leaves the stored result as it is.
/// </summary>
public sealed class WritingReReviewWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<WritingReReviewWorker> logger) : BackgroundService
{
    public const string QueuedReason = "rereview_queued";
    public const string RunningReason = "rereview_running";

    // Longer than a whole run (the lease of a review is 25 minutes), so only a run a restart cut short goes back on the queue.
    private static readonly TimeSpan OrphanAfter = TimeSpan.FromMinutes(40);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Writing re-review sweep failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.WritingReReviewPollSeconds.Value), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunNextAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();
        var orphanCutoff = now - OrphanAfter;
        await db.BackgroundJobs
            .Where(j => j.Type == JobType.WritingReReview && j.State == AsyncState.Idle
                && j.StatusReasonCode == RunningReason && j.LastTransitionAt < orphanCutoff)
            .ExecuteUpdateAsync(set => set.SetProperty(j => j.StatusReasonCode, QueuedReason).SetProperty(j => j.AvailableAt, now), ct);

        var job = await db.BackgroundJobs
            .Where(j => j.Type == JobType.WritingReReview && j.State == AsyncState.Idle
                && j.StatusReasonCode == QueuedReason && j.AvailableAt <= now)
            .OrderBy(j => j.AvailableAt)
            .ThenBy(j => j.Id)
            .FirstOrDefaultAsync(ct);
        if (job is null || !Guid.TryParse(job.ResourceId, out var submissionId)) return;

        job.StatusReasonCode = RunningReason;
        job.StatusMessage = "Re-review running.";
        job.LastTransitionAt = now;
        await db.SaveChangesAsync(ct);

        try
        {
            using var payload = JsonDocument.Parse(job.PayloadJson ?? "{}");
            var requestedBy = payload.RootElement.TryGetProperty("requestedBy", out var by) ? by.GetString() : null;
            var reason = payload.RootElement.TryGetProperty("reason", out var why) ? why.GetString() : null;

            // Its own scope: the pipeline saves on its own context, and a failed save must not leave half a result tracked
            // on the context that saves this row.
            await using var runScope = scopeFactory.CreateAsyncScope();
            var outcome = await runScope.ServiceProvider
                .GetRequiredService<IWritingSubmissionEvaluationPipeline>()
                .ReReviewAsync(submissionId, requestedBy ?? "system:background-worker", reason ?? string.Empty, ct);

            if (outcome.ScoreChanged)
            {
                await runScope.ServiceProvider.GetRequiredService<NotificationService>().CreateForLearnerAsync(
                    NotificationEventKey.LearnerWritingResultUpdated,
                    outcome.UserId,
                    "writing_submission",
                    submissionId.ToString("N"),
                    $"re-review-{outcome.GradeEpoch}",
                    new Dictionary<string, object?> { ["submissionId"] = submissionId.ToString() },
                    ct);
            }

            job.State = AsyncState.Completed;
            job.StatusReasonCode = "completed";
            job.StatusMessage = outcome.Action;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown: back on the queue for the next start. The stored result is untouched.
            job.StatusReasonCode = QueuedReason;
            job.StatusMessage = "Re-review interrupted by a restart.";
            job.LastTransitionAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            job.RetryCount += 1;
            logger.LogWarning(ex, "Writing re-review of {SubmissionId} failed (attempt {Attempt}); its result stands.", submissionId, job.RetryCount);
            if (job.RetryCount < Tunables.WorkerJobMaxRetries.Value)
            {
                job.StatusReasonCode = QueuedReason;
                job.AvailableAt = clock.GetUtcNow().AddSeconds(Math.Pow(2, job.RetryCount) * Tunables.WorkerJobRetryBackoffSeconds.Value);
                job.StatusMessage = $"Retry {job.RetryCount} after a failure. The result stands.";
            }
            else
            {
                job.State = AsyncState.Failed;
                job.StatusReasonCode = "failed";
                job.StatusMessage = $"Failed after {job.RetryCount} attempts: {ex.GetType().Name}. The result stands.";
            }
        }

        job.LastTransitionAt = clock.GetUtcNow();
        await db.SaveChangesAsync(CancellationToken.None);
    }
}
