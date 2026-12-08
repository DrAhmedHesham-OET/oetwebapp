using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Writing;

public interface IWritingSubmissionService
{
    Task<WritingSubmissionResponse> CreateSubmissionAsync(string userId, WritingSubmissionCreateRequest request, CancellationToken ct);

    /// <summary>
    /// The Paper-Based hand-off (docs/WRITING-PAPER-BASED.md): identical to <see cref="CreateSubmissionAsync"/> except
    /// that the task-wide terminal lock is not applied. A paper attempt has no draft row to scope that lock to its own
    /// attempt, and it carries its own one-submission guarantee (a per-attempt idempotency key plus the attempt state
    /// machine), so an earlier graded Computer-Based letter on the same task never blocks a new Paper-Based attempt.
    /// Server-side only: it is not reachable from any client request.
    /// </summary>
    Task<WritingSubmissionResponse> CreatePaperSubmissionAsync(string userId, WritingSubmissionCreateRequest request, CancellationToken ct);
    Task<WritingSubmissionResponse?> GetSubmissionAsync(string userId, Guid submissionId, CancellationToken ct);
    Task<WritingGradeResponseV2?> GetSubmissionGradeAsync(string userId, Guid submissionId, CancellationToken ct);

    /// <summary>
    /// Controlled resume for a submission stuck in <c>failed</c> after a
    /// transient provider/rate-limit failure. Re-runs grading on the SAME
    /// persisted submission (the candidate letter is never retyped): the
    /// credit reservation is idempotent on the submission's business
    /// reference and any persisted provider result is resumed, so a retry
    /// never creates a duplicate paid workflow. Grading resumes off the request
    /// path; the returned submission reads queued until the grade lands.
    /// Throws NotFound when the submission is not owned, Conflict when it is
    /// not retryable.
    /// </summary>
    Task<WritingSubmissionResponse> RetryGradeAsync(string userId, Guid submissionId, CancellationToken ct);

    /// <summary>
    /// Resolves the owning scenario's answer-sheet PDF download path for a submitted letter.
    /// Owner-gated and post-submission only — the answer sheet is never exposed on the live
    /// exam surface, only revealed on the results page once the result is released (not while
    /// the 15-minute release window is open). Returns null when not owned, not yet released,
    /// or no answer sheet is attached.
    /// </summary>
    Task<string?> GetAnswerSheetDownloadPathAsync(string userId, Guid submissionId, CancellationToken ct);

    /// <summary>
    /// Resolves the Case Notes stimulus PDF path + the learner's highlight snapshot for a
    /// submission, for the results page and tutor marking surface. Pass <paramref name="ownerUserId"/>
    /// to owner-gate (learner results); pass null when the caller is already authorized as staff
    /// (tutor marking). Returns null when the submission is absent or not owned.
    /// </summary>
    Task<WritingCaseNotesResponse?> GetCaseNotesAsync(Guid submissionId, string? ownerUserId, CancellationToken ct);
}

/// <summary>What finalised a typed letter. Nothing else may: no keystroke, no background save.</summary>
public static class WritingSubmitTriggers
{
    public const string ManualConfirmed = "manual_confirmed";
    public const string TimerExpired = "timer_expired";
    /// <summary>Slack for network delay and the 10-second clock heartbeat when judging a timer claim.</summary>
    public const int ClockToleranceSeconds = 60;
}

/// <summary>
/// Learner-facing submission orchestration. Persists a <see cref="WritingSubmission"/>
/// via the V2 evaluation pipeline, then returns immediately while grading runs
/// asynchronously. Ownership is enforced on every method: a learner can only
/// see their own submissions. Every learner read applies the result-release rule
/// (<see cref="WritingResultRelease"/>): a graded letter reads as still grading, and its
/// grade stays hidden, until its 15-minute window has elapsed (allowlisted accounts exempt).
/// </summary>
public sealed class WritingSubmissionService(
    LearnerDbContext db,
    IWritingSubmissionEvaluationPipeline pipeline,
    ILogger<WritingSubmissionService> logger,
    IWritingCaseNoteHighlightService highlightStore,
    IWritingAttemptEventService? attemptEvents = null,
    // Optional so unit tests that construct the service directly keep the
    // legacy inline (synchronous) grading; production DI always injects it.
    IServiceScopeFactory? scopeFactory = null) : IWritingSubmissionService
{
    private const string EmptyHighlights = "{}";

    /// <summary>
    /// Claim-lease age after which a row stuck in <c>grading</c> is presumed
    /// orphaned (worker died mid-grade) and becomes resumable via retry-grade.
    /// The one shared lease, so retry-grade, the recovery cron and the lists agree.
    /// </summary>
    internal static TimeSpan StuckClaimLease => WritingGradeTimings.StaleClaimLease;
    public Task<WritingSubmissionResponse> CreateSubmissionAsync(string userId, WritingSubmissionCreateRequest request, CancellationToken ct)
        => CreateCoreAsync(userId, request, checkTerminalLock: true, ct);

    public Task<WritingSubmissionResponse> CreatePaperSubmissionAsync(string userId, WritingSubmissionCreateRequest request, CancellationToken ct)
        => CreateCoreAsync(userId, request, checkTerminalLock: false, ct);

    private async Task<WritingSubmissionResponse> CreateCoreAsync(
        string userId, WritingSubmissionCreateRequest request, bool checkTerminalLock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scenarioProfession = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == request.ScenarioId)
            .Select(s => (string?)s.Profession)
            .FirstOrDefaultAsync(ct);
        if (scenarioProfession is null)
        {
            throw ApiException.NotFound("writing_scenario_not_found", "Scenario was not found.");
        }
        // CRITICAL SECURITY FIX (22 Sep 2026 handoff, item 2): grading (and its
        // credit/free-sample debit) had no profession check at all — a learner
        // could submit, and be AI-graded and charged for, any OTHER
        // profession's task by id. 404s the same as "not found" so a probe
        // never learns the task exists for a different profession.
        await LearnerProfessionGuard.RequireAsync(db, userId, scenarioProfession,
            "writing_scenario_not_found", "Scenario was not found.", ct);

        // The Mock Examination Centre's key is reserved: a learner's own submit may never claim it (it would bind a practice
        // letter to a Mock sitting and grade it on the Mock unit).
        if (request.IdempotencyKey?.Trim().StartsWith(WritingSubmissionEvaluationPipeline.MockExamCentreKeyPrefix, StringComparison.OrdinalIgnoreCase) == true)
        {
            throw ApiException.Validation("writing_idempotency_key_reserved", "This submission key is reserved.");
        }

        var mode = NormalizeMode(request.Mode);
        var startedAt = DateTimeOffset.UtcNow.AddSeconds(-Math.Max(0, request.TimeSpentSeconds));
        if (checkTerminalLock) await RequireValidSubmitStateAsync(userId, request, mode, ct);

        // SubmitGrading seam: one logical submit action resolves to exactly
        // one submission. Repeats (same key, or same content in the race
        // window) resolve to the existing row and must never see the
        // terminal-state lock for their own attempt; only genuinely NEW
        // content after a terminal attempt throws writing_submission_locked
        // (the learner starts a fresh attempt via Practice this again).
        var submit = await pipeline.SubmitAsync(new WritingSubmitAttempt(
            UserId: userId,
            ScenarioId: request.ScenarioId,
            Mode: mode,
            GradingTier: "express",
            InputSource: NormalizeInputSource(request.InputSource),
            LetterContent: request.LetterContent,
            TimeSpentSeconds: request.TimeSpentSeconds,
            StartedAt: startedAt,
            IsRevision: false,
            OriginalSubmissionId: null,
            IdempotencyKey: request.IdempotencyKey,
            CheckTerminalLock: checkTerminalLock), ct);
        var submissionId = submit.SubmissionId;
        await WritingDraftServiceV2.ConsumeAsync(db, userId, request.ScenarioId, mode, submissionId, logger, ct);
        // Grade off the request path: the HTTP response returns immediately and
        // grading runs detached on a fresh scope, so a client timeout/abort can
        // never cancel a paid grade mid-flight. Only genuinely NEW submissions
        // start grading — repeats resolve to an existing row whose grading is
        // already in flight (or done).
        if (submit.IsNew)
        {
            await RunOrDetachGradingAsync(submissionId, ct);
        }

        var entity = await db.WritingSubmissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == submissionId, ct)
            ?? throw new InvalidOperationException("Submission missing after submit.");
        var unrestricted = await WritingUnrestrictedAccounts.IsUnrestrictedAsync(db, userId, ct);

        if (!submit.IsNew)
        {
            logger.LogInformation(
                "Writing submit resolved to existing submission {SubmissionId} for user {UserId} scenario {ScenarioId}; no new grading job.",
                submissionId, userId, request.ScenarioId);
            return WritingV2ResponseMapper.ToSubmissionResponse(entity, learnerUnrestricted: unrestricted);
        }

        // Snapshot the learner's Case Notes highlights onto the submission (for the results
        // page + tutor review) and keep the per-(user,scenario) store in sync. Prefer the
        // request value (the live marks at submit time); otherwise fall back to whatever the
        // learner has already saved for the scenario.
        var requestedHighlights = request.CaseNoteHighlightsJson?.Trim();
        var highlightsJson = !string.IsNullOrEmpty(requestedHighlights) && requestedHighlights != EmptyHighlights
            ? requestedHighlights
            : await highlightStore.GetAsync(userId, request.ScenarioId, ct);
        if (!string.IsNullOrWhiteSpace(highlightsJson) && highlightsJson != EmptyHighlights)
        {
            // Single-row unconditional update by key: load + save behaves
            // identically on every provider (ExecuteUpdate is not translatable
            // by the InMemory test provider).
            var snapshotRow = await db.WritingSubmissions.FirstOrDefaultAsync(s => s.Id == submissionId, ct);
            if (snapshotRow is not null)
            {
                snapshotRow.CaseNoteHighlightsJson = highlightsJson;
                await db.SaveChangesAsync(ct);
            }

            entity.CaseNoteHighlightsJson = highlightsJson;
            await highlightStore.SaveAsync(userId, request.ScenarioId, highlightsJson, ct);
        }

        // §17.7 — the submission is now persisted in a graded/locked state. Emit the
        // lifecycle markers carrying the simulation mode (paper|computer) in payload,
        // best-effort so event logging never fails the submit.
        var simulationMode = NormalizeSimulationMode(request.SimulationMode);
        var payload = $"{{\"simulationMode\":\"{simulationMode}\",\"wordCount\":{entity.WordCount}}}";
        await SafeEmitAsync(userId, "writing_started", simulationMode, entity.ScenarioId, entity.Id, payload, ct);
        var submitEvent = string.Equals(request.SubmitTrigger, WritingSubmitTriggers.TimerExpired, StringComparison.Ordinal) ? "timer_expired" : "submit_clicked";
        await SafeEmitAsync(userId, submitEvent, simulationMode, entity.ScenarioId, entity.Id, payload, ct);
        await SafeEmitAsync(userId, "attempt_locked", simulationMode, entity.ScenarioId, entity.Id, payload, ct);

        return WritingV2ResponseMapper.ToSubmissionResponse(entity, learnerUnrestricted: unrestricted);
    }

    /// <summary>
    /// The server's half of the owner's submission rule (brief of 3 Nov 2026): the saved attempt clock decides, so a
    /// timer claim from a device whose clock jumped, or a submit during the reading window, is refused and the draft
    /// stays open. A letter already consumed (a retried submit) has no active draft and passes through to the dedupe.
    /// </summary>
    private async Task RequireValidSubmitStateAsync(string userId, WritingSubmissionCreateRequest request, string mode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.SubmitTrigger)) return;
        var draft = await db.WritingDraftsV2.AsNoTracking().FirstOrDefaultAsync(
            d => d.UserId == userId && d.ScenarioId == request.ScenarioId && d.Mode == mode && d.Status == WritingDraftStatuses.Active, ct);
        if (draft is null) return;
        var sinceSave = Math.Max(0, (DateTimeOffset.UtcNow - draft.LastSavedAt).TotalSeconds);
        if (draft.Phase == "reading" && (draft.ReadingSecondsRemaining ?? 0) - sinceSave > WritingSubmitTriggers.ClockToleranceSeconds)
        {
            throw ApiException.Conflict("writing_reading_window_active", "The reading window is still open. Your letter has not been submitted.");
        }
        if (request.SubmitTrigger == WritingSubmitTriggers.TimerExpired
            && draft.Phase == "writing"
            && (draft.WritingSecondsRemaining ?? 0) - sinceSave > WritingSubmitTriggers.ClockToleranceSeconds)
        {
            throw ApiException.Conflict("writing_timer_not_expired", "Time remains on this attempt. Your letter has not been submitted.");
        }
    }

    public async Task<WritingSubmissionResponse?> GetSubmissionAsync(string userId, Guid submissionId, CancellationToken ct)
    {
        var s = await db.WritingSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == submissionId && x.UserId == userId, ct);
        if (s is null) return null;
        return WritingV2ResponseMapper.ToSubmissionResponse(
            s, learnerUnrestricted: await WritingUnrestrictedAccounts.IsUnrestrictedAsync(db, userId, ct));
    }

    public async Task<WritingSubmissionResponse> RetryGradeAsync(string userId, Guid submissionId, CancellationToken ct)
    {
        var submission = await db.WritingSubmissions.FirstOrDefaultAsync(x => x.Id == submissionId && x.UserId == userId, ct);
        if (submission is null)
        {
            throw ApiException.NotFound("writing_submission_not_found", "Submission was not found.");
        }
        var unrestricted = await WritingUnrestrictedAccounts.IsUnrestrictedAsync(db, userId, ct);

        if (submission.Status == WritingSubmissionStatuses.Graded)
        {
            var existingGrade = await db.WritingGrades.AsNoTracking()
                .FirstOrDefaultAsync(g => g.SubmissionId == submission.Id, ct);
            if (existingGrade is not null)
            {
                // Already graded: idempotent no-op, return the submission as-is
                // (a graded letter still inside its release window reads as grading).
                return WritingV2ResponseMapper.ToSubmissionResponse(submission, learnerUnrestricted: unrestricted);
            }
        }

        // Claim-lease recovery: a grading claim past the lease (its grader died)
        // or a queued row nobody picked up within it (the worker is down) is
        // resumed as the SAME attempt instead of refusing forever. Fresh claims
        // and live queues still get the controlled in-progress response.
        var now = DateTimeOffset.UtcNow;
        var stale = WritingGradeRecovery.IsStaleGrading(submission, now) || WritingGradeRecovery.IsStaleQueued(submission, now);
        if (stale)
        {
            logger.LogWarning(
                "Writing grade retry recovered stale {Status} submission {SubmissionId}; resuming same attempt.",
                submission.Status, submission.Id);
        }
        else if (submission.Status is WritingSubmissionStatuses.Queued
            or WritingSubmissionStatuses.Preflight
            or WritingSubmissionStatuses.Grading)
        {
            throw ApiException.Conflict(
                "writing_rubric_already_in_progress",
                "This submission is already being graded. Please wait a moment and check again.");
        }
        else if (submission.Status != WritingSubmissionStatuses.Failed)
        {
            throw ApiException.Conflict(
                "writing_grade_retry_not_eligible",
                "Only a failed grading attempt can be retried. To try this task again, start a new attempt from the task page.");
        }
        else if (submission.FailureRetryable == false)
        {
            // Task not ready / manual review / invalid letter: another run cannot help.
            throw ApiException.Conflict(
                "writing_grade_retry_not_eligible",
                "This letter cannot be graded again as it is. Please try another task or contact support.");
        }

        // Reset the claim and the failure state so the pipeline can re-claim;
        // the letter, hashes, credit hold (CreditReference) and any persisted
        // provider result all survive, so this resumes the SAME logical attempt
        // at no charge. Due now, so the cron also picks it up if the detached
        // run never starts.
        submission.Status = WritingSubmissionStatuses.Queued;
        submission.ClaimedAt = null;
        submission.ClaimOwner = null;
        submission.AutoRetryCount = 0;
        submission.NextAutoRetryAt = now;
        submission.FailureCode = null;
        submission.FailureRetryable = null;
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Writing grade retry requested for submission {SubmissionId} scenario {ScenarioId} user {UserId}.",
            submission.Id, submission.ScenarioId, userId);

        await RunOrDetachGradingAsync(submission.Id, ct);
        // Re-read so the response reflects the true persisted status — the
        // tracked entity still shows queued after the pipeline's CAS updates.
        var updated = await db.WritingSubmissions.AsNoTracking()
            .FirstAsync(s => s.Id == submission.Id, ct);
        return WritingV2ResponseMapper.ToSubmissionResponse(updated, learnerUnrestricted: unrestricted);
    }

    public async Task<string?> GetAnswerSheetDownloadPathAsync(string userId, Guid submissionId, CancellationToken ct)
    {
        // Held until the result is released: the answer sheet is part of the result.
        if (!await WritingResultRelease.IsReleasedAsync(db, userId, submissionId, DateTimeOffset.UtcNow, ct)) return null;

        if (!OetLearner.Api.Services.TunableConfig.Tunables.WritingResultsShowAnswerSheet.Value) return null;

        // Owner-gated, post-submission only: resolve via the submission so the answer sheet is
        // never reachable from the live exam-surface scenario response.
        var scenarioId = await db.WritingSubmissions.AsNoTracking()
            .Where(x => x.Id == submissionId && x.UserId == userId)
            .Select(x => (Guid?)x.ScenarioId)
            .FirstOrDefaultAsync(ct);
        if (scenarioId is null) return null;

        var assetId = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == scenarioId.Value)
            .Select(s => s.AnswerSheetPdfMediaAssetId)
            .FirstOrDefaultAsync(ct);
        return string.IsNullOrWhiteSpace(assetId) ? null : $"/v1/media/{assetId}/content";
    }

    public async Task<WritingCaseNotesResponse?> GetCaseNotesAsync(Guid submissionId, string? ownerUserId, CancellationToken ct)
    {
        var submission = await db.WritingSubmissions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == submissionId, ct);
        if (submission is null) return null;
        // Owner gate for the learner results page; tutors pass null (already staff-authorized).
        if (ownerUserId is not null && !string.Equals(submission.UserId, ownerUserId, StringComparison.Ordinal))
        {
            return null;
        }

        var assetId = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == submission.ScenarioId)
            .Select(s => s.StimulusPdfMediaAssetId)
            .FirstOrDefaultAsync(ct);
        var path = string.IsNullOrWhiteSpace(assetId) ? null : $"/v1/media/{assetId}/content";
        // Prefer the submission's own snapshot; fall back to the learner's per-scenario
        // store (highlights persist forever per user+scenario, so submit paths that don't
        // snapshot — e.g. mock/paper — still surface the learner's marks here).
        var highlights = submission.CaseNoteHighlightsJson;
        if (string.IsNullOrWhiteSpace(highlights) || highlights == EmptyHighlights)
        {
            highlights = await highlightStore.GetAsync(submission.UserId, submission.ScenarioId, ct);
        }
        return new WritingCaseNotesResponse(path, string.IsNullOrWhiteSpace(highlights) ? EmptyHighlights : highlights);
    }

    public async Task<WritingGradeResponseV2?> GetSubmissionGradeAsync(string userId, Guid submissionId, CancellationToken ct)
    {
        // Not owned, still processing, or held (graded but inside the 15-minute window) all 404
        // exactly like an unready result: the grade is never served before its release.
        if (!await WritingResultRelease.IsReleasedAsync(db, userId, submissionId, DateTimeOffset.UtcNow, ct)) return null;
        var candidateRelease = await db.WritingAssessmentReportsV11.AsNoTracking()
            .AnyAsync(x => x.SubmissionId == submissionId
                && x.Status == WritingAssessmentV11Status.CandidateReady
                && x.CandidateNumericScoreEnabled
                && x.CandidateReportVisible, ct);
        if (!candidateRelease)
        {
            // The legacy grade shape contains raw totals and band labels. It is
            // never a fallback for the governed v1.1 candidate result route.
            return null;
        }
        var grade = await db.WritingGrades.AsNoTracking()
            .Where(g => g.SubmissionId == submissionId)
            .OrderByDescending(g => g.AppealedByGradeId != null || g.TutorReviewId != null)
            .ThenByDescending(g => g.GradedAt)
            .FirstOrDefaultAsync(ct);
        if (grade is null) return null;
        var violations = await db.WritingCanonViolations.AsNoTracking()
            .Where(v => v.SubmissionId == submissionId)
            .ToListAsync(ct);
        var ruleIds = violations.Select(v => v.RuleId).Distinct().ToList();
        var ruleText = await db.WritingCanonRules.AsNoTracking()
            .Where(r => ruleIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.RuleText, ct);

        return WritingV2ResponseMapper.ToGradeResponse(grade, violations, ruleText);
    }

    /// <summary>
    /// Runs grading off the request path in production (the class contract:
    /// persist, return immediately, grade asynchronously). The detached task
    /// runs on a fresh DI scope with <see cref="CancellationToken.None"/> so a
    /// client disconnect/abort can never cancel a paid grade mid-flight — the
    /// same idiom <c>WritingBatchGradingCron</c> uses. The pipeline self-marks
    /// the submission failed on grading errors, so the catch is log-only.
    /// Unit tests construct this service without a scope factory and keep the
    /// legacy inline (synchronous) grading so their assertions stay
    /// deterministic.
    /// </summary>
    private async Task RunOrDetachGradingAsync(Guid submissionId, CancellationToken ct)
    {
        if (scopeFactory is null)
        {
            var inlineOutcome = await pipeline.EvaluateAsync(submissionId, ct);
            await EnsureGradeForSubmissionAsync(db, submissionId, inlineOutcome, ct);
            return;
        }
        _ = Task.Run(() => GradeDetachedAsync(submissionId));
    }

    private async Task GradeDetachedAsync(Guid submissionId)
    {
        try
        {
            await using var scope = scopeFactory!.CreateAsyncScope();
            var scopedPipeline = scope.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>();
            var scopedDb = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var outcome = await scopedPipeline.EvaluateAsync(submissionId, CancellationToken.None);
            await EnsureGradeForSubmissionAsync(scopedDb, submissionId, outcome, CancellationToken.None);

            // A persisted WritingGrade on a graded submission is the
            // authoritative transition the grade criteria read; evaluate after
            // it is durably saved. The gamification service resolves its own
            // scoped context, so it sees the saved rows.
            var owner = await scopedDb.WritingSubmissions.AsNoTracking()
                .Where(s => s.Id == submissionId)
                .Select(s => s.UserId)
                .FirstOrDefaultAsync(CancellationToken.None);
            if (!string.IsNullOrEmpty(owner))
            {
                await scope.ServiceProvider.GetRequiredService<GamificationService>()
                    .TryAwardSafeAsync(owner, "writing_graded", CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Detached writing grading crashed for submission {SubmissionId}.", submissionId);
        }
    }

    private static async Task EnsureGradeForSubmissionAsync(LearnerDbContext db, Guid submissionId, WritingSubmissionGradeOutcome outcome, CancellationToken ct)
    {
        if (await db.WritingGrades.AsNoTracking().AnyAsync(g => g.SubmissionId == submissionId, ct)) return;
        var reused = await db.WritingGrades.AsNoTracking().FirstOrDefaultAsync(g => g.Id == outcome.GradeId, ct);
        if (reused is null) return;
        db.WritingGrades.Add(new WritingGrade
        {
            Id = Guid.NewGuid(),
            SubmissionId = submissionId,
            C1Purpose = reused.C1Purpose,
            C2Content = reused.C2Content,
            C3Conciseness = reused.C3Conciseness,
            C4Genre = reused.C4Genre,
            C5Organisation = reused.C5Organisation,
            C6Language = reused.C6Language,
            RawTotal = reused.RawTotal,
            EstimatedBand = reused.EstimatedBand,
            BandLabel = reused.BandLabel,
            PerCriterionFeedbackJson = reused.PerCriterionFeedbackJson,
            TopThreePrioritiesJson = reused.TopThreePrioritiesJson,
            ConfidenceFlag = reused.ConfidenceFlag,
            ModelUsed = reused.ModelUsed,
            CanonVersion = reused.CanonVersion,
            GradedAt = reused.GradedAt,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var reusedViolations = await db.WritingCanonViolations.AsNoTracking()
            .Where(v => v.SubmissionId == reused.SubmissionId)
            .ToListAsync(ct);
        foreach (var violation in reusedViolations)
        {
            db.WritingCanonViolations.Add(new WritingCanonViolation
            {
                Id = Guid.NewGuid(),
                SubmissionId = submissionId,
                RuleId = violation.RuleId,
                Severity = violation.Severity,
                Snippet = violation.Snippet,
                LineNumber = violation.LineNumber,
                CharStart = violation.CharStart,
                CharEnd = violation.CharEnd,
                SuggestedFix = violation.SuggestedFix,
                Disputed = violation.Disputed,
                DisputeResolution = violation.DisputeResolution,
                DetectedAt = violation.DetectedAt,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Simulation mode is paper | computer; anything else defaults to computer.</summary>
    private static string NormalizeSimulationMode(string? simulationMode)
        => string.Equals(simulationMode, "paper", StringComparison.OrdinalIgnoreCase) ? "paper" : "computer";

    /// <summary>
    /// Emit a Writing attempt event without ever throwing into the caller
    /// (spec §17.7 — server-side lifecycle events are fire-and-forget-safe).
    /// </summary>
    private async Task SafeEmitAsync(
        string userId,
        string eventType,
        string simulationMode,
        Guid scenarioId,
        Guid submissionId,
        string payloadJson,
        CancellationToken ct)
    {
        if (attemptEvents is null) return;
        try
        {
            await attemptEvents.RecordAsync(
                userId,
                new[]
                {
                    new WritingAttemptEventInput(
                        eventType,
                        DateTimeOffset.UtcNow,
                        simulationMode,
                        SessionId: null,
                        scenarioId,
                        submissionId,
                        payloadJson),
                },
                ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to emit Writing attempt event {EventType} for submission {SubmissionId}.", eventType, submissionId);
        }
    }

    private static string NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return "practice";
        return mode.Trim().ToLowerInvariant() switch
        {
            "practice" => "practice",
            "coached" => "coached",
            "timed" => "timed",
            "diagnostic" => "diagnostic",
            "mock" => "mock",
            _ => throw ApiException.Validation("writing_submission_invalid_mode", "Unsupported writing submission mode."),
        };
    }

    private static string NormalizeInputSource(string? inputSource)
    {
        if (string.IsNullOrWhiteSpace(inputSource)) return "editor";
        return inputSource.Trim().ToLowerInvariant() switch
        {
            "editor" or "typed" => "editor",
            "paper-ocr" => "paper-ocr",
            "voice-draft" => "voice-draft",
            _ => throw ApiException.Validation("writing_submission_invalid_input_source", "Unsupported writing input source."),
        };
    }
}
