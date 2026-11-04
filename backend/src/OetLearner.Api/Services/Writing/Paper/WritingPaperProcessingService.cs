using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

public interface IWritingPaperProcessingService
{
    /// <summary>Reads the uploaded pages, runs the confidence gate and, when the transcript is verified, hands it to the existing Writing grading pipeline. Idempotent and claim-guarded.</summary>
    Task ProcessAsync(Guid attemptId, CancellationToken ct);

    /// <summary>Attempts that are due for (re)processing: stuck, delayed or never started.</summary>
    Task<IReadOnlyList<Guid>> DueAttemptIdsAsync(int take, CancellationToken ct);

    /// <summary>
    /// Hands a verified transcript to the existing Writing pipeline and links the submission to the attempt.
    /// Used by the gate (pass) and by an admin (approve as read, or corrected). Idempotent per attempt.
    /// </summary>
    Task StartAssessmentAsync(WritingPaperAttempt attempt, string transcript, string verification, CancellationToken ct);
}

public sealed class WritingPaperProcessingService(
    LearnerDbContext db,
    IWritingPaperSettingsService settingsService,
    IFileStorage storage,
    IOcrService ocr,
    IWritingPaperVisionReader vision,
    IWritingSubmissionService submissions,
    TimeProvider clock,
    ILogger<WritingPaperProcessingService> logger) : IWritingPaperProcessingService
{
    /// <summary>A claim older than this is presumed orphaned (the worker died mid-run) and the attempt is picked up again.</summary>
    private static TimeSpan ClaimLease => TimeSpan.FromMinutes(Tunables.WritingPaperClaimLeaseMinutes.Value);

    private static int MaxProcessAttempts => Tunables.WritingPaperMaxProcessAttempts.Value;

    // Held is due too: a letter held before the auto-approval (2026-10-22) is released by the next sweep, with no admin step.
    private static readonly string[] DueStatuses =
        [WritingPaperStatuses.Checking, WritingPaperStatuses.ReadingHandwriting, WritingPaperStatuses.Delayed, WritingPaperStatuses.Held];

    private const string RetakeMessage = "We could not read part of your page clearly. Please retake this photo before submitting.";

    public async Task<IReadOnlyList<Guid>> DueAttemptIdsAsync(int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var leaseCutoff = now - ClaimLease;
        var due = DueStatuses;
        return await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => due.Contains(a.Status)
                && !a.AdminHold
                && (a.NextProcessAt == null || a.NextProcessAt <= now)
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .OrderBy(a => a.NextProcessAt ?? a.UpdatedAt)
            .Select(a => a.Id)
            .Take(Math.Max(1, take))
            .ToListAsync(ct);
    }

    public async Task ProcessAsync(Guid attemptId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var leaseCutoff = now - ClaimLease;
        var due = DueStatuses;

        // Atomic claim: exactly one worker processes an attempt at a time, and a re-run never double-processes.
        var claimed = await db.WritingPaperAttempts
            .Where(a => a.Id == attemptId
                && due.Contains(a.Status)
                && !a.AdminHold
                && (a.NextProcessAt == null || a.NextProcessAt <= now)
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .ExecuteUpdateAsync(set => set
                .SetProperty(a => a.ProcessingClaimedAt, now)
                .SetProperty(a => a.ProcessAttempts, a => a.ProcessAttempts + 1), ct);
        if (claimed == 0) return;

        var attempt = await db.WritingPaperAttempts.FirstAsync(a => a.Id == attemptId, ct);
        await db.Entry(attempt).ReloadAsync(ct);

        try
        {
            await RunAsync(attempt, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Worker shutdown: release the claim so the next sweep resumes at once.
            attempt.ProcessingClaimedAt = null;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (ApiException ex) when (ex.StatusCode is >= 400 and < 500)
        {
            logger.LogWarning(ex, "Paper attempt {AttemptId} cannot be assessed ({Code}).", attemptId, ex.ErrorCode);
            await SetUnableAsync(attempt, ex.ErrorCode,
                "We could not assess this submission. No credit has been used and your pages are saved.", CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Paper processing failed for attempt {AttemptId}; scheduling a retry.", attemptId);
            await ScheduleRetryAsync(attempt, ex is ApiException api ? api.ErrorCode : "processing_failed", CancellationToken.None);
        }
    }

    private async Task RunAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();

        var pages = await db.WritingPaperPages
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);
        if (pages.Count == 0)
        {
            await SetNeedsReuploadAsync(attempt, "No pages were found for this letter. Please add your pages and submit again.", ct);
            return;
        }
        if (pages.Any(p => p.QualityState == "retake"))
        {
            await SetNeedsReuploadAsync(attempt, RetakeMessage, ct);
            return;
        }

        attempt.Status = WritingPaperStatuses.ReadingHandwriting;
        attempt.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var secondReadAvailable = settings.SecondReadEnabled && await vision.IsConfiguredAsync(ct);
        var transientFailure = false;

        foreach (var page in pages.Where(p => p.OcrState is "pending" or "failed"))
        {
            ct.ThrowIfCancellationRequested();
            if (page.FileDeleted || !await storage.ExistsAsync(page.StorageKey, ct))
            {
                page.OcrState = "failed";
                page.OcrError = "file_missing";
                await db.SaveChangesAsync(ct);
                await SetNeedsReuploadAsync(attempt, "One of your pages is no longer stored. Please add that page again and submit.", ct);
                return;
            }

            byte[] bytes;
            await using (var stream = await storage.OpenReadAsync(page.StorageKey, ct))
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
            }

            // Read 1: the handwriting OCR, bounded by the admin timeout and retried a few times.
            string? primary = null;
            var primaryError = "ocr_failed";
            for (var tryNo = 0; tryNo <= settings.OcrMaxRetries && primary is null; tryNo++)
            {
                if (tryNo > 0) await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, 2 * tryNo)), ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(settings.OcrTimeoutSeconds));
                try
                {
                    var result = await ocr.OcrToPagesAsync(
                        bytes, page.ContentType, AiFeatureCodes.OcrWritingHandwriting, attempt.UserId, uniqueOperation: true, timeout.Token);
                    var nonEmpty = (result.Pages ?? Array.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                    primary = nonEmpty.Count > 0 ? string.Join("\n\n", nonEmpty) : (result.Markdown ?? string.Empty);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    primaryError = "ocr_timeout";
                }
                catch (OcrNoTextException)
                {
                    // The provider answered and read nothing: an unreadable or blank page, not an outage.
                    // Empty (not null) ends the retries and routes the page to the retake message via the gate.
                    primary = string.Empty;
                }
                catch (Exception ex)
                {
                    primaryError = "ocr_failed";
                    logger.LogInformation(ex, "Paper read 1 failed for attempt {AttemptId} page {Page} (try {Try}).", attempt.Id, page.PageNo, tryNo + 1);
                }
            }

            // Read 2: an independent vision read of the same image (images only). A page being re-processed after a
            // read-1 failure keeps the read 2 it already paid for: the image is immutable, so the text is still valid.
            // A read 2 that stopped early is read again; if that fails, the partial text stays as evidence.
            var evidence = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            var storedSecondary = string.IsNullOrWhiteSpace(page.OcrSecondaryText) ? null : page.OcrSecondaryText;
            string? secondary = evidence.SecondReads.Any(r => r.PageId == page.Id && !r.Complete) ? null : storedSecondary;
            if (secondary is null && secondReadAvailable && page.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                // Heartbeat: read 1's retries and a long second read can together outlast the claim lease.
                attempt.ProcessingClaimedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                try
                {
                    var read = await vision.ReadPageAsync(attempt.UserId, attempt.Id, page.PageNo, bytes, page.ContentType, ct);
                    if (read is not null)
                    {
                        secondary = read.Text;
                        evidence.SecondReads.RemoveAll(r => r.PageId == page.Id);
                        evidence.SecondReads.Add(new WritingPaperService.SecondReadEvidence(
                            page.Id, page.PageNo, read.FinishReason, read.Complete, read.BudgetTokens, read.ReasoningTokens, read.Calls, clock.GetUtcNow()));
                        attempt.OcrFlagsJson = JsonSerializer.Serialize(evidence);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogInformation(ex, "Paper read 2 failed for attempt {AttemptId} page {Page}.", attempt.Id, page.PageNo);
                }
            }
            secondary ??= storedSecondary;

            // With the fallback switched off, a missing handwriting read is a retry, never a silent substitution: read 2 is
            // kept on the page (it was paid for, and the retry reuses it above) but does not make the page readable.
            // A read 2 that stopped early never stands in either: the letter would be graded on part of a page.
            var secondaryIncomplete = evidence.SecondReads.Any(r => r.PageId == page.Id && !r.Complete);
            var usableSecondary = primary is null && (!settings.FallbackEnabled || secondaryIncomplete) ? null : secondary;

            page.OcrPrimaryText = primary;
            page.OcrSecondaryText = secondary;
            if (!string.IsNullOrWhiteSpace(primary) || !string.IsNullOrWhiteSpace(usableSecondary))
            {
                page.OcrState = "done";
                page.OcrError = null;
            }
            else if (primary is null)
            {
                page.OcrState = "failed";
                page.OcrError = primaryError;
                transientFailure = true;
            }
            else
            {
                page.OcrState = "no_text";
                page.OcrError = null;
            }
            // Heartbeat: keeps the claim lease alive across pages so a slow attempt is never picked up twice.
            attempt.ProcessingClaimedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        if (transientFailure)
        {
            await ScheduleRetryAsync(attempt, "ocr_unavailable", ct);
            return;
        }

        // Evidence validation + confidence gate over every live page.
        var stoppedEarly = WritingPaperService.ReadFlags(attempt.OcrFlagsJson).SecondReads
            .Where(r => !r.Complete).Select(r => r.PageId).ToHashSet();
        var reads = pages.Select(p => new PaperPageRead(p.PageNo, p.OcrPrimaryText, p.OcrSecondaryText, stoppedEarly.Contains(p.Id))).ToList();
        var gate = WritingPaperConfidenceGate.Evaluate(
            reads,
            new PaperGateOptions(
                secondReadAvailable,
                settings.DriftThresholdPercent,
                PrimaryFailedEverywhere: reads.All(r => string.IsNullOrWhiteSpace(r.Primary)),
                ShortReadPercent: Tunables.WritingPaperReadShortPercent.Value,
                MarkOnSecondRead: Tunables.WritingPaperMarkOnSecondRead.Value,
                RepeatLimit: Tunables.WritingPaperReadRepeatLimit.Value));

        if (gate.BlankPages.Count > 0)
        {
            foreach (var blankNo in gate.BlankPages)
            {
                var blank = pages.First(p => p.PageNo == blankNo);
                blank.QualityState = "retake";
                blank.QualityMessage = RetakeMessage;
            }
            await db.SaveChangesAsync(ct);
            await SetNeedsReuploadAsync(attempt, RetakeMessage, ct);
            return;
        }

        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        flags.Flags = gate.Flags.ToList();
        flags.CrossedOut = gate.CrossedOut.ToList();
        flags.DriftPercent = gate.DriftPercent;
        flags.SecondReadAvailable = secondReadAvailable;
        flags.SecondReadPages = gate.SecondReadPages.ToList();
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.OcrVersion = WritingPaperConfidenceGate.OcrVersion;
        attempt.TranscriptText = gate.Transcript;

        if (!gate.Pass)
        {
            // Owner directive 2026-10-22: no admin step in Paper-Based assessment. An uncertain letter is assessed on its
            // own, on the transcript the gate kept; the flags stay on the attempt and in this audit row as evidence, the
            // grader is told it was not checked, and an admin may correct and regrade after the fact
            // (IWritingPaperAdminService.CorrectAndRegradeAsync). Nothing waits in a queue.
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"aud-{Guid.NewGuid():N}",
                OccurredAt = clock.GetUtcNow(),
                ActorId = "system",
                ActorName = "paper-gate",
                Action = "writing.paper.auto_approved",
                ResourceType = "WritingPaperAttempt",
                ResourceId = attempt.Id.ToString("N"),
                Details = JsonSerializer.Serialize(new { flagCount = gate.Flags.Count, kinds = gate.Flags.Select(f => f.Kind).Distinct().ToArray() }),
            });
            logger.LogInformation("Paper attempt {AttemptId} auto-approved with {Flags} gate flag(s).", attempt.Id, gate.Flags.Count);
            await StartAssessmentAsync(attempt, gate.Transcript, WritingPaperVerification.Approved, ct);
            return;
        }

        await StartAssessmentAsync(attempt, gate.Transcript, WritingPaperVerification.Passed, ct);
    }

    public async Task StartAssessmentAsync(WritingPaperAttempt attempt, string transcript, string verification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            // Never create a submission with no text: the grading cron would grade it as a blank letter.
            throw ApiException.Validation("writing_paper_empty_transcript", "The transcript is empty.");
        }

        var writingStart = attempt.ReadingStartedAt.AddSeconds(attempt.ReadingSeconds);
        var writingEnd = attempt.WritingEndedAt ?? writingStart.AddSeconds(attempt.WritingSeconds);
        var timeSpent = (int)Math.Clamp((writingEnd - writingStart).TotalSeconds, 0, 7200);
        var words = Math.Clamp(WritingPaperConfidenceGate.CountWords(transcript), 0, 5000);

        // Saved first: grading starts the moment the submission exists, and the grader's note reads these from the attempt.
        var previousVerification = attempt.VerificationState;
        attempt.TranscriptText = transcript;
        attempt.VerificationState = verification;
        await db.SaveChangesAsync(ct);

        // One submission per attempt: the key is the attempt id, so a retry, a recovery sweep and an admin approval can
        // never create a second letter or a second charge. The credit is reserved by the existing grading pipeline, under
        // the same idempotent Writing reference as a Computer-Based letter.
        WritingSubmissionResponse response;
        try
        {
            response = await submissions.CreatePaperSubmissionAsync(
                attempt.UserId,
                new WritingSubmissionCreateRequest(
                    ScenarioId: attempt.ScenarioId,
                    Mode: "timed",
                    LetterContent: transcript,
                    WordCount: words,
                    TimeSpentSeconds: timeSpent,
                    InputSource: "paper-ocr",
                    SimulationMode: "paper",
                    CaseNoteHighlightsJson: null,
                    IdempotencyKey: $"paper-attempt:{attempt.Id:N}"),
                ct);
        }
        catch
        {
            attempt.VerificationState = previousVerification;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }

        var now = clock.GetUtcNow();
        attempt.SubmissionId = response.Id;
        attempt.TranscriptText = transcript;
        attempt.VerificationState = verification;
        attempt.Status = WritingPaperStatuses.Assessing;
        attempt.StatusReason = null;
        attempt.LastErrorCode = null;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.ProcessingCompletedAt = now;
        attempt.OcrVersion ??= WritingPaperConfidenceGate.OcrVersion;
        attempt.UpdatedAt = now;
        db.AnalyticsEvents.Add(new AnalyticsEventRecord
        {
            Id = $"evt-{Guid.NewGuid():N}",
            UserId = attempt.UserId,
            EventName = "writing_paper_assessment_started",
            PayloadJson = JsonSerializer.Serialize(new { attemptId = attempt.Id, submissionId = response.Id, verification }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task SetNeedsReuploadAsync(WritingPaperAttempt attempt, string reason, CancellationToken ct)
    {
        attempt.Status = WritingPaperStatuses.NeedsReupload;
        attempt.StatusReason = reason;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    private async Task SetUnableAsync(WritingPaperAttempt attempt, string code, string reason, CancellationToken ct)
    {
        attempt.Status = WritingPaperStatuses.Unable;
        attempt.StatusReason = reason;
        attempt.LastErrorCode = Truncate(code, 64);
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A transient provider problem is never the candidate's fault: back off and retry; give up (still no charge) after the cap.</summary>
    private async Task ScheduleRetryAsync(WritingPaperAttempt attempt, string code, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        attempt.LastErrorCode = Truncate(code, 64);
        attempt.ProcessingClaimedAt = null;
        attempt.UpdatedAt = now;
        if (attempt.ProcessAttempts >= MaxProcessAttempts)
        {
            await SetUnableAsync(attempt, code,
                "We could not read this submission reliably. No credit has been used and your pages are saved.", ct);
            return;
        }
        // Computed in double so a high admin attempt cap can never overflow into a negative (immediate) retry.
        var delaySeconds = (int)Math.Min(
            Tunables.WritingPaperRetryCapSeconds.Value,
            Tunables.WritingPaperRetryBaseSeconds.Value * Math.Pow(2, Math.Max(0, attempt.ProcessAttempts - 1)));
        attempt.Status = WritingPaperStatuses.Delayed;
        attempt.NextProcessAt = now.AddSeconds(delaySeconds);
        await db.SaveChangesAsync(ct);
    }

    private static string? Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}
