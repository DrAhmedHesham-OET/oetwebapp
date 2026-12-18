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
    /// <summary>Reads the uploaded pages, runs the confidence gate and the photo check and, when the transcript is verified, hands it to the existing Writing grading pipeline. Idempotent and claim-guarded.</summary>
    Task ProcessAsync(Guid attemptId, CancellationToken ct);

    /// <summary>Attempts that are due for (re)processing: stuck, delayed or never started.</summary>
    Task<IReadOnlyList<Guid>> DueAttemptIdsAsync(int take, CancellationToken ct);

    /// <summary>
    /// Hands a verified transcript to the existing Writing pipeline and links the submission to the attempt.
    /// Used by the gate (pass), the photo check, the candidate's check and an admin (approve as read, or corrected). Idempotent per attempt.
    /// </summary>
    Task StartAssessmentAsync(WritingPaperAttempt attempt, string transcript, string verification, CancellationToken ct);

    /// <summary>The photo check of a gated machine transcript (used again by the admin read-again path). Records its evidence on the attempt.</summary>
    Task<PaperVerificationOutcome> VerifyTranscriptAsync(WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, PaperGateResult gate, CancellationToken ct);

    /// <summary>
    /// Continues a letter whose word-review task has been decided: applies the owner's decisions to their own spans only, freezes the
    /// transcript and hands it to the shared grader and independent reviewers on the same charge. Idempotent; claim-guarded; no click needed.
    /// </summary>
    Task ResumeAfterWordReviewAsync(Guid attemptId, CancellationToken ct);

    /// <summary>Attempt ids whose word-review task is fully decided but not yet continued (a crash or a retry), and letters due a reminder.</summary>
    Task<IReadOnlyList<Guid>> DecidedWordReviewIdsAsync(int take, CancellationToken ct);

    /// <summary>
    /// Letters still in the retired candidate-check state (status needs_confirmation, or held after the candidate's rounds ran out) go back
    /// to the pipeline with a clean review state: nobody is left waiting at a screen that no longer exists. Returns how many were released.
    /// </summary>
    Task<int> ReleaseLegacyCandidateGatesAsync(int take, CancellationToken ct);
}

/// <param name="Unavailable">The photo check could not run: nothing is decided (fail closed).</param>
/// <param name="Verification">The verification state to grade under when <paramref name="Verified"/>.</param>
/// <param name="Concerns">What the check could not confirm, in candidate-safe words.</param>
public sealed record PaperVerificationOutcome(string Transcript, bool Verified, bool Unavailable, string Verification, IReadOnlyList<string> Concerns);

/// <summary>
/// The paper pipeline before grading (docs/WRITING-PAPER-BASED.md section 3; incident 10 Nov 2026,
/// docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md):
/// read 1 (Mistral OCR) -> read 2 (structured vision read: each line's origin and position) -> page checks (legibility,
/// case notes, duplicates, printed page order) -> confidence gate with printed booklet text removed by provenance ->
/// independent photo check of the transcript against the photographs -> every unclear word is re-read blind from its own region and settled
/// only where independent image readings agree (or the verified handwriting memory says so) -> graded; any word still unresolved becomes ONE
/// small word-level task for the owner on the Admin Home and the same attempt continues by itself after the decision (owner directive
/// 13 Nov 2026: a candidate never checks or edits a transcript, nothing is graded unconfirmed, no credit until graded).
/// </summary>
public sealed class WritingPaperProcessingService(
    LearnerDbContext db,
    IWritingPaperSettingsService settingsService,
    IFileStorage storage,
    IOcrService ocr,
    IWritingPaperVisionReader vision,
    IWritingSubmissionService submissions,
    NotificationService notifications,
    WritingPaperVerifiedWordStore memory,
    WritingPaperWordReviewNotifier ownerNotifier,
    TimeProvider clock,
    ILogger<WritingPaperProcessingService> logger,
    OetLearner.Api.Services.Ai.IAiCreditReservationService? creditReservations = null) : IWritingPaperProcessingService
{
    /// <summary>A claim older than this is presumed orphaned (the worker died mid-run) and the attempt is picked up again.</summary>
    private static TimeSpan ClaimLease => TimeSpan.FromMinutes(Tunables.WritingPaperClaimLeaseMinutes.Value);

    private static int MaxProcessAttempts => Tunables.WritingPaperMaxProcessAttempts.Value;

    // Held is due too: a letter held before the auto-approval (2026-10-22) is released by the next sweep, with no admin step.
    private static readonly string[] DueStatuses =
        [WritingPaperStatuses.Checking, WritingPaperStatuses.ReadingHandwriting, WritingPaperStatuses.Delayed, WritingPaperStatuses.Held];

    private const string RetakeMessage = "We could not read part of your page clearly. Please retake this photo before submitting.";

    /// <summary>The one candidate-safe wording while a letter is reviewed internally. No action, no guessed words, no human claimed.</summary>
    public const string ReviewMessage = "We are reviewing your handwriting to ensure an accurate assessment.";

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
            // A letter that still carries the retired candidate-check state starts clean: no leftover flags, rounds or draft.
            var carried = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            if (carried.PendingConfirmation is not null || carried.ConfirmationItems.Count > 0 || carried.ConfirmRound > 0 || carried.CandidateDraft is not null)
            {
                WritingPaperService.ResetReviewState(carried, clock.GetUtcNow());
                attempt.OcrFlagsJson = JsonSerializer.Serialize(carried);
                await db.SaveChangesAsync(ct);
            }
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

            var bytes = await ReadBytesAsync(page.StorageKey, ct);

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
                        RecordSecondRead(evidence, page, read, clock.GetUtcNow());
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

        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);

        // A photo the second read says cannot be read reliably is retaken before anything is graded (P1-02).
        if (Tunables.WritingPaperRetakeOnUnreadable.Value)
        {
            var unreadable = pages
                .Select(p => (Page: p, Info: flags.Provenance.FirstOrDefault(v => v.PageId == p.Id)))
                .Where(x => x.Info is { Readable: false } && (x.Info.Kind ?? "answer") == "answer")
                .ToList();
            if (unreadable.Count > 0)
            {
                foreach (var (page, info) in unreadable)
                {
                    page.QualityState = "retake";
                    page.QualityMessage = RetakeMessageFor(info!.Issues);
                }
                await db.SaveChangesAsync(ct);
                await SetNeedsReuploadAsync(attempt, unreadable[0].Page.QualityMessage ?? RetakeMessage, ct);
                return;
            }
        }

        // Evidence validation + confidence gate over every live page, printed booklet text removed by provenance.
        var reads = BuildReads(pages, flags, out var orderNote);
        var gate = WritingPaperConfidenceGate.Evaluate(reads, GateOptions(secondReadAvailable, settings.DriftThresholdPercent, reads));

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

        StoreGate(flags, gate, secondReadAvailable, orderNote);
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.OcrVersion = WritingPaperConfidenceGate.OcrVersion;
        attempt.TranscriptText = gate.Transcript;
        await db.SaveChangesAsync(ct);

        if (string.IsNullOrWhiteSpace(gate.Transcript))
        {
            await SetNeedsReuploadAsync(attempt, RetakeMessage, ct);
            return;
        }

        // Independent photo check of the transcript against the photographs (RC-02): the one stage that sees the source.
        var checksBefore = flags.SourceChecks.Count;
        var decision = await PhotoCheckMachineAsync(attempt, pages, flags, gate, ct);
        if (decision is null)
        {
            // The check could not run (provider down, no usable reply). Never grade without it and never ask the candidate: retry, and once
            // the quick retries are spent keep retrying slowly, with one alert to the owner (owner directive 13 Nov 2026).
            await ScheduleCheckOutageAsync(attempt, flags, ct);
            return;
        }

        if (decision.Removed > 0)
        {
            attempt.TranscriptText = decision.Transcript;
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
        }

        var photoChecked = flags.SourceChecks.Count > checksBefore;
        foreach (var note in decision.Missing)
        {
            if (!flags.UnconfirmedNotes.Contains(note)) flags.UnconfirmedNotes.Add(note);
        }

        if (decision.Verified)
        {
            // Passed: the two reads agreed (and the photo check, when on, found nothing). PhotoChecked: the photo check settled the rest.
            // Approved: the photo check could not run (it is off, or the letter is a PDF) and no word was concretely in doubt.
            var verification = gate.Pass && decision.Removed == 0
                ? WritingPaperVerification.Passed
                : photoChecked ? WritingPaperVerification.PhotoChecked : WritingPaperVerification.Approved;
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await StartAssessmentAsync(attempt, decision.Transcript, verification, ct);
            return;
        }

        await ResolveUnclearWordsAsync(attempt, pages, flags, decision, photoChecked, ct);
    }

    /// <summary>
    /// Runs the photo check on the machine transcript and applies what it can settle on its own: a line it saw as printed is
    /// removed only when a second, independent signal agrees (the booklet wording, or the second read also saw it printed)
    /// and the second read did not see it as handwriting. Everything else it cannot confirm becomes a <see cref="WordIssue"/> for the
    /// internal resolution (never a question to the candidate). Null when the check could not run. With the photo check switched off,
    /// a letter whose reads agreed is verified and the gate's flags become the issues.
    /// </summary>
    private async Task<MachineCheckOutcome?> PhotoCheckMachineAsync(
        WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, WritingPaperService.FlagsDocument flags, PaperGateResult gate, CancellationToken ct)
    {
        MachineCheckOutcome Unchecked()
        {
            var flagItems = ItemsFromFlags(gate.Flags);
            var flagIssues = gate.Pass ? new List<WordIssue>() : IssuesFromFlags(gate.Flags);
            return new MachineCheckOutcome(gate.Transcript, gate.Pass || flagIssues.Count == 0, gate.Pass ? new List<WritingPaperService.ConfirmationItem>() : flagItems, new List<(int Page, string Text)>(), flagIssues, new List<string>());
        }

        if (!Tunables.WritingPaperSourceCheckEnabled.Value || !await vision.IsConfiguredAsync(ct))
        {
            return Unchecked();
        }

        var images = await LoadImagesAsync(pages, ct);
        if (images.Count == 0)
        {
            // A PDF-only letter cannot be photo-checked: it is verified only when both reads agreed.
            return Unchecked();
        }

        var asked = CheckItemsFromFlags(gate.Flags);
        var request = new PaperSourceCheckRequest(
            "machine",
            gate.Transcript,
            asked,
            gate.Excluded.Where(e => e.Text.Length > 0).Select(e => e.Text).Distinct(StringComparer.Ordinal).ToList(),
            gate.Excluded.Where(e => e.Kind == WritingPaperConfidenceGate.KindExcludedPage).Select(e => e.Page).Distinct().ToList());

        attempt.ProcessingClaimedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        var check = await vision.CheckTranscriptAsync(attempt.UserId, attempt.Id, images, request, ct);
        if (check is null)
        {
            // One "unavailable" record, refreshed on every slow retry, rather than one per retry for up to three days.
            var unavailable = Record("machine", null, "unavailable", asked, request.RemovedAsPrinted);
            if (flags.SourceChecks.Count > 0 && flags.SourceChecks[^1] is { Mode: "machine", Outcome: "unavailable" }) flags.SourceChecks[^1] = unavailable;
            else flags.SourceChecks.Add(unavailable);
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            return null;
        }

        var outcome = ApplyMachineCheck(gate.Transcript, check, asked, flags.Provenance);
        foreach (var line in outcome.RemovedLines)
        {
            flags.Excluded.Add(new PaperSpan(line.Page, WritingPaperConfidenceGate.KindPrintedText, line.Text,
                "The photo check saw this line as printed, and a second signal agrees (booklet wording or the second read); it was removed before grading."));
        }
        flags.SourceChecks.Add(Record("machine", check, outcome.Verified ? "verified" : "needs_resolution", asked, request.RemovedAsPrinted));
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        await db.SaveChangesAsync(ct);
        return outcome;

        WritingPaperService.SourceCheckRecord Record(string mode, PaperSourceCheck? c, string result, List<PaperCheckItem> items, IReadOnlyList<string> removedAsPrinted)
            => new(mode, c?.Verdict ?? "none", result, items,
                c?.NotHandwritten.ToList() ?? [], c?.Missing.ToList() ?? [], c?.Items.ToList() ?? [],
                removedAsPrinted.ToList(), c?.Notes, c?.Model, clock.GetUtcNow());
    }

    /// <param name="Issues">Every word or line that is still in doubt, for the internal resolution. Empty means nothing concrete is left.</param>
    /// <param name="Missing">Handwriting the photo check says is not in the transcript: named to the grader, never a candidate task.</param>
    internal sealed record MachineCheckOutcome(
        string Transcript, bool Verified, List<WritingPaperService.ConfirmationItem> Items, List<(int Page, string Text)> RemovedLines,
        List<WordIssue> Issues, List<string> Missing)
    {
        public int Removed => RemovedLines.Count;
    }

    /// <summary>Pure: what a photo check settles on its own, and the words that are left in doubt for the internal resolution.</summary>
    internal static MachineCheckOutcome ApplyMachineCheck(
        string transcript, PaperSourceCheck check, IReadOnlyList<PaperCheckItem> asked, IReadOnlyList<WritingPaperService.PageProvenance> provenance)
    {
        var lines = transcript.Replace("\r\n", "\n").Split('\n').ToList();
        var removed = new List<(int Page, string Text)>();
        var items = new List<WritingPaperService.ConfirmationItem>();
        var issues = new List<WordIssue>();
        var missingNotes = new List<string>();

        var printedEvidence = provenance.SelectMany(p => p.Lines.Where(l => l.Origin == "printed").Select(l => WritingPaperBookletFilter.Norm(l.Text)))
            .Where(n => n.Length > 0).ToList();
        var handwrittenEvidence = provenance.SelectMany(p => p.Lines.Where(l => l.Origin == "handwritten").Select(l => WritingPaperBookletFilter.Norm(l.Text)))
            .Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);

        foreach (var finding in check.NotHandwritten)
        {
            var target = WritingPaperBookletFilter.Norm(finding.Text);
            if (target.Length == 0) continue;
            var index = lines.FindIndex(l =>
            {
                var n = WritingPaperBookletFilter.Norm(l);
                return n.Length > 0 && (n == target || (target.Length >= 12 && n.Contains(target, StringComparison.Ordinal)));
            });
            if (index < 0) continue; // Not in the transcript: nothing to remove or to ask about.

            var line = lines[index];
            var norm = WritingPaperBookletFilter.Norm(line);
            var secondReadSawHandwriting = handwrittenEvidence.Contains(norm);
            var secondSignal = WritingPaperBookletFilter.FamilyOf(line) is not null || NearAny(norm, printedEvidence);
            if (finding.Reason == "printed" && secondSignal && !secondReadSawHandwriting)
            {
                removed.Add((finding.Page ?? 0, line.Trim()));
                lines.RemoveAt(index);
                continue;
            }
            items.Add(new WritingPaperService.ConfirmationItem(
                finding.Page ?? 0, line.Trim(),
                finding.Reason == "printed"
                    ? "This line may be printed on the booklet rather than written by the candidate."
                    : "This line was not found on the pages."));
            issues.Add(new WordIssue
            {
                Page = finding.Page ?? 0,
                Kind = "line_origin",
                Text = line.Trim(),
                CheckStatus = finding.Reason == "printed" ? "printed" : "not_on_page",
                Note = finding.Reason == "printed"
                    ? "The photo check saw this line as printed on the booklet, but the second read saw it as handwriting."
                    : "The photo check could not find this line on the pages.",
            });
        }

        foreach (var missing in check.Missing)
        {
            // Left-out handwriting cannot be placed in the transcript from the check's quote alone: it is named to the grader and shown to
            // the admin, never asked of the candidate and never inserted at a guessed position.
            missingNotes.Add($"page {(missing.Page is > 0 ? missing.Page.ToString() : "?")}: handwriting that may be missing from the transcript: \"{missing.Text}\"");
        }

        foreach (var result in check.Items.Where(i => i.Status != "confirmed"))
        {
            var question = asked.FirstOrDefault(a => string.Equals(a.Id, result.Id, StringComparison.OrdinalIgnoreCase));
            if (question is null) continue;
            // "No Q-wave" seen as "No Qwave" is the same reading: spacing, hyphens and case are not a misreading (11 Nov 2026).
            if (result.Status == "different" && SameReading(result.Seen, question.Text)) continue;
            items.Add(new WritingPaperService.ConfirmationItem(
                question.Page, question.Text,
                result.Status == "different" && !string.IsNullOrWhiteSpace(result.Seen)
                    ? $"The photo check read this as \"{result.Seen}\"."
                    : "The photo check could not read this with confidence."));
            issues.Add(new WordIssue
            {
                Page = question.Page,
                Kind = question.Kind,
                Text = question.Text,
                // For struck-out text "seen" is a description ("struck out"), never a reading: kept as a suggestion it was offered as "Confirm struck out",
                // and confirming it would have written those words into the letter (13 Nov 2026).
                CheckSeen = question.Kind == "crossed_out" ? null : result.Seen,
                CheckStatus = result.Status == "different" ? "different" : "unclear",
                Note = question.Note,
            });
        }

        var text = string.Join('\n', lines);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        // Nothing concrete in doubt means the transcript stands. A non-pass verdict that points at no word, line or page is recorded in the
        // source-check history and named to the grader (13 Nov 2026): it is never a reason to hold a letter with no one able to act on it.
        var verified = issues.Count == 0;
        return new MachineCheckOutcome(text, verified, items, removed, issues, missingNotes);
    }

    /// <summary>
    /// The same reading apart from case, spaces, hyphens, dashes and apostrophes. Decimal points, slashes and digits still count,
    /// so "1.5 mg" and "15 mg" stay different.
    /// </summary>
    internal static bool SameReading(string? a, string? b)
    {
        static string Loose(string? s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ch in (s ?? string.Empty).Trim().TrimEnd('.', ',', ';', ':'))
            {
                if (char.IsWhiteSpace(ch) || ch is '-' or '‐' or '‑' or '–' or '—' or '\'' or '’') continue;
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }
        var x = Loose(a);
        return x.Length > 0 && x == Loose(b);
    }

    private static bool NearAny(string norm, IReadOnlyList<string> candidates)
    {
        if (norm.Length == 0) return false;
        foreach (var c in candidates)
        {
            if (c == norm) return true;
            var longer = Math.Max(c.Length, norm.Length);
            if (longer < 8 || Math.Abs(c.Length - norm.Length) > longer / 4) continue;
            if (WritingPaperBookletFilter.Levenshtein(c, norm, longer / 4) <= longer / 4) return true;
        }
        return false;
    }

    public async Task<PaperVerificationOutcome> VerifyTranscriptAsync(
        WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, PaperGateResult gate, CancellationToken ct)
    {
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        var decision = await PhotoCheckMachineAsync(attempt, pages, flags, gate, ct);
        if (decision is null)
        {
            return new PaperVerificationOutcome(gate.Transcript, false, true, WritingPaperVerification.Held, ["The photo check could not run."]);
        }
        return new PaperVerificationOutcome(
            decision.Transcript,
            decision.Verified,
            false,
            gate.Pass && decision.Removed == 0 ? WritingPaperVerification.Passed : WritingPaperVerification.PhotoChecked,
            decision.Items.Select(i => i.Text.Length > 0 ? $"{i.Note} ({i.Text})" : i.Note).ToList());
    }

    // internal word resolution and the owner's word review (owner directive 13 Nov 2026)

    /// <summary>One uncertain word on its way through the internal resolution: where it is, and what memory said about it.</summary>
    private sealed class IssueWork
    {
        public required WordIssue Issue { get; init; }
        /// <summary>The reading that is in the transcript at this place.</summary>
        public string Reading { get; set; } = string.Empty;
        public int Occurrence { get; set; }
        public string Before { get; set; } = string.Empty;
        public string After { get; set; } = string.Empty;
        public int[]? Box { get; set; }
        public int[]? WordBox { get; set; }
        public int Line { get; set; }
        public int PageNo { get; set; }
        public string PageSha { get; set; } = string.Empty;
        public string AltKey { get; set; } = string.Empty;
        public string BoxKey { get; set; } = "none";
        public string? WriterText { get; set; }
        public WritingPaperVerifiedWord? Global { get; set; }
        public string? Source { get; set; }
        public Guid? MemoryId { get; set; }
        public bool NotInTranscript { get; set; }
    }

    private static WordIssue CloneIssue(WordIssue i) => new()
    {
        Page = i.Page, Kind = i.Kind, Text = i.Text, CheckSeen = i.CheckSeen, CheckStatus = i.CheckStatus, Note = i.Note,
    };

    /// <summary>
    /// Where a reading sits on the page photograph: the page, the line among the handwritten lines, the line's box and, when the word can be placed
    /// inside that line, an estimated box for the word itself. The nth match is used.
    /// </summary>
    private static (int Page, int Line, int[]? Box, int[]? WordBox) LocatePlacement(
        IReadOnlyList<WritingPaperService.PageProvenance> provenance, int pageNo, IReadOnlyList<string> readings, int nth)
    {
        var wanted = readings.Select(WritingPaperWordRules.Loose).Where(r => r.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return (pageNo, 0, null, null);
        var seen = 0;
        (int Page, int Line, int[]? Box, int[]? WordBox)? last = null;
        foreach (var page in provenance.Where(p => pageNo <= 0 || p.PageNo == pageNo).OrderBy(p => p.PageNo))
        {
            var handwritten = page.Lines.Where(l => l.Origin != "printed").ToList();
            for (var i = 0; i < handwritten.Count; i++)
            {
                var line = WritingPaperWordRules.Loose(handwritten[i].Text);
                if (line.Length == 0 || !wanted.Any(w => line.Contains(w, StringComparison.Ordinal))) continue;
                var lineBox = handwritten[i].Box;
                var wordBox = readings.Select(r => WritingPaperWordRules.WordBoxIn(lineBox, handwritten[i].Text, r)).FirstOrDefault(b => b is not null);
                last = (page.PageNo, i + 1, lineBox, wordBox);
                if (seen++ == nth) return last.Value;
            }
        }
        return last ?? (pageNo, 0, null, null);
    }

    private static int[]? Widen(int[]? box, int steps)
        => WritingPaperWordRules.Widen(box, steps, Tunables.WritingPaperWordReviewWiderPercent.Value);

    private WordReviewItem ToItem(IssueWork w, string status)
    {
        var issue = w.Issue;
        var alternatives = new List<string>();
        void Add(string? reading)
        {
            if (!string.IsNullOrWhiteSpace(reading) && !WritingPaperWordRules.Same(reading, w.Reading)
                && !alternatives.Any(a => WritingPaperWordRules.Same(a, reading)))
            {
                alternatives.Add(reading.Trim());
            }
        }
        Add(w.Issue.BlindLegible ? w.Issue.BlindText : null);
        Add(issue.CheckSeen);
        Add(issue.Text);
        return new WordReviewItem
        {
            Page = w.PageNo,
            Line = w.Line,
            Kind = issue.Kind,
            HighRisk = WritingPaperWordRules.IsHighRisk(issue.Kind),
            Origin = issue.Kind is "line_origin" or "source_unconfirmed" ? "line" : "word",
            Text = w.Reading,
            Suggestion = alternatives.FirstOrDefault(),
            Alternatives = alternatives,
            Before = w.Before,
            After = w.After,
            Occurrence = w.Occurrence,
            Box = w.Box,
            WordBox = w.WordBox,
            Status = status,
            ResolvedText = issue.Remove ? null : issue.ResolvedText,
            Source = w.Source ?? (issue.Resolved ? "crop_reread" : null),
            Note = issue.Basis ?? issue.Note,
            MemoryId = w.MemoryId,
            BlindText = issue.BlindLegible ? issue.BlindText : null,
            AltKey = w.AltKey,
            BoxKey = w.BoxKey,
            PageSha256 = w.PageSha,
            ShadowMemoryId = w.Global?.Id,
            ResolvedAt = status == "open" ? null : clock.GetUtcNow(),
            ResolvedBy = status == "open" ? null : "system",
        };
    }

    /// <summary>
    /// The heart of the 13 Nov 2026 repair. Every word the reads and the photo check could not settle is (1) matched against the verified
    /// handwriting memory (the same photograph and crop is never put to the owner twice), (2) re-read BLIND from its own region of the
    /// photograph, and settled only where independent image readings agree, and only then (3) put to the owner as one small word-level task.
    /// Nothing is guessed from the sentence's meaning, nothing is graded unconfirmed, and the candidate is never asked.
    /// </summary>
    private async Task ResolveUnclearWordsAsync(
        WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, WritingPaperService.FlagsDocument flags,
        MachineCheckOutcome outcome, bool photoChecked, CancellationToken ct)
    {
        var transcript = outcome.Transcript;
        var memoryOn = Tunables.WritingPaperMemoryEnabled.Value;
        var globalAuto = Tunables.WritingPaperMemoryGlobalAuto.Value;
        var globalMin = Tunables.WritingPaperMemoryGlobalMinAgreements.Value;

        // 1. Place every doubt in the transcript and on its photograph. One work item per occurrence (at most three) of a repeated reading.
        var work = new List<IssueWork>();
        foreach (var issue in outcome.Issues)
        {
            var readings = new[] { issue.Text, issue.CheckSeen }
                .Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.Ordinal).ToList();
            var found = readings
                .Select(r => (Reading: r, At: WritingPaperWordRules.Occurrences(transcript, r)))
                .FirstOrDefault(x => x.At.Count > 0);
            if (found.Reading is null)
            {
                // Neither reading is in the transcript, so the transcript holds no doubt about this word.
                issue.ResolvedText = issue.Text;
                issue.Basis = "not in the transcript";
                work.Add(new IssueWork { Issue = issue, NotInTranscript = true, Reading = issue.Text, PageNo = issue.Page });
                continue;
            }

            var count = Math.Min(3, found.At.Count);
            for (var k = 0; k < count; k++)
            {
                var item = k == 0 ? issue : CloneIssue(issue);
                var at = found.At[k];
                var place = LocatePlacement(flags.Provenance, issue.Page, readings, k);
                var w = new IssueWork
                {
                    Issue = item,
                    Reading = found.Reading,
                    Occurrence = k,
                    Before = WritingPaperWordRules.ContextBefore(transcript, at),
                    After = WritingPaperWordRules.ContextAfter(transcript, at + found.Reading.Length),
                    PageNo = place.Page,
                    Line = place.Line,
                    Box = place.Box,
                    WordBox = place.WordBox,
                };
                w.PageSha = pages.FirstOrDefault(p => p.PageNo == w.PageNo)?.Sha256 ?? string.Empty;
                w.AltKey = WritingPaperWordRules.AltKey(item.Kind, [item.Text, item.CheckSeen]);
                w.BoxKey = WritingPaperWordRules.BoxKey(w.Box);
                work.Add(w);
            }
        }

        // 2. The verified handwriting memory. The same photograph and crop settles itself; the same candidate's earlier words and other
        //    candidates' shadow-tested words are only ever supporting evidence for the blind re-read below.
        if (memoryOn)
        {
            foreach (var w in work.Where(x => !x.Issue.Resolved))
            {
                var context = WritingPaperWordRules.ContextOf(w.Before, w.After);
                var exact = w.PageSha.Length > 0 ? await memory.FindExactAsync(w.PageSha, w.BoxKey, w.AltKey, context, ct) : null;
                // An owner "illegible" on a date, dose, frequency, ratio, number or negation held that letter: it is never settled from memory.
                if (exact is not null && !(exact.Decision == "illegible" && WritingPaperWordRules.IsHighRisk(w.Issue.Kind)))
                {
                    switch (exact.Decision)
                    {
                        case "remove":
                        case "crossed_out":
                            w.Issue.Remove = true;
                            break;
                        case "illegible":
                            w.Issue.ResolvedText = w.Reading;
                            break;
                        default:
                            w.Issue.ResolvedText = exact.ConfirmedText;
                            break;
                    }
                    w.Issue.Basis = "the same photograph and place were verified by the owner before";
                    w.Source = "memory_exact";
                    w.MemoryId = exact.Id;
                    await memory.RecordHitAsync(exact, "exact", attempt.Id, ct);
                    continue;
                }
                if (WritingPaperWordRules.IsHighRisk(w.Issue.Kind)) continue;
                w.WriterText = (await memory.FindWriterAsync(attempt.UserId, w.AltKey, ct))?.ConfirmedText;
                w.Global = await memory.FindGlobalAsync(w.AltKey, attempt.UserId, ct);
            }
        }

        // 3. The blind re-read, bounded. Round 1 reads the located region; round 2 reads a wider one. The reads are paid calls, so the
        //    number of rounds is an admin setting and the rounds already spent on this letter are remembered.
        var roundsRun = 0;
        var maxRounds = Tunables.WritingPaperResolveMaxRounds.Value;
        var pending = work.Where(x => !x.Issue.Resolved).ToList();
        if (pending.Count > 0 && flags.ResolveRounds < maxRounds && await vision.IsConfiguredAsync(ct))
        {
            var images = await LoadImagesAsync(pages, ct);
            for (var round = flags.ResolveRounds; round < maxRounds && pending.Count > 0 && images.Count > 0; round++)
            {
                attempt.ProcessingClaimedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                var requests = pending
                    .Select((w, i) => new PaperRegionRequest($"r{i + 1}", w.PageNo, w.Issue.Kind, Widen(w.Box, round),
                        TrimWords(w.Before, 2, fromEnd: true), TrimWords(w.After, 2, fromEnd: false)))
                    .ToList();
                var results = await vision.ReadRegionsAsync(attempt.UserId, attempt.Id, images, requests, ct);
                flags.ResolveRounds = round + 1;
                roundsRun++;
                if (results is null) break;

                for (var i = 0; i < pending.Count; i++)
                {
                    var w = pending[i];
                    var r = results.FirstOrDefault(x => string.Equals(x.Id, $"r{i + 1}", StringComparison.OrdinalIgnoreCase));
                    if (r is null) continue;
                    w.Issue.BlindText = r.Text;
                    w.Issue.BlindLegible = r.Legible;
                    w.Issue.BlindStruck = r.Struck;
                    w.Issue.BlindOrigin = r.Origin;
                    var globalText = globalAuto && w.Global is { } g && g.ShadowDisagreements == 0 && g.ShadowAgreements >= globalMin && !g.HighRisk
                        ? g.ConfirmedText
                        : null;
                    var decided = WritingPaperWordRules.Decide(w.Issue, w.WriterText, globalText);
                    if (!decided) continue;
                    if (w.Issue.Basis?.StartsWith("a verified example", StringComparison.Ordinal) == true && w.Global is not null)
                    {
                        w.Source = "global_memory";
                        w.MemoryId = w.Global.Id;
                        await memory.RecordHitAsync(w.Global, "global", attempt.Id, ct);
                    }
                    else if (w.Issue.Basis?.Contains("verified for this candidate", StringComparison.Ordinal) == true)
                    {
                        w.Source = "writer_memory";
                        await memory.RecordWriterHitAsync(attempt.UserId, w.AltKey, attempt.Id, ct);
                    }
                    else
                    {
                        w.Source = "crop_reread";
                    }
                }
                pending = work.Where(x => !x.Issue.Resolved).ToList();
            }
        }
        var imageChecked = photoChecked || roundsRun > 0;

        // 4. Apply what was settled to its own spans only; every other word stays exactly as read.
        var settled = work.Where(x => x.Issue.Resolved && !x.NotInTranscript).ToList();
        var applyItems = settled
            .Select(w => ToItem(w, w.Issue.Remove ? (w.Issue.Kind == "crossed_out" ? "struck" : "removed") : w.Source is "memory_exact" or "writer_memory" or "global_memory" ? "memory" : "auto"))
            .ToList();
        var notApplied = new List<string>();
        transcript = WritingPaperWordRules.Apply(transcript, applyItems, notApplied);
        foreach (var item in applyItems.Take(40)) flags.AutoResolved.Add(item);
        foreach (var text in notApplied) flags.UnconfirmedNotes.Add($"{text} (settled, but no longer found in the transcript)");

        // 5. What is left is a word-level task for the owner (or, with the switch off, a named reading for the grader).
        var remaining = work.Where(x => !x.Issue.Resolved).ToList();
        if (settled.Count > 0)
        {
            AuditCandidate(attempt, "writing.paper.words_settled_internally", new
            {
                words = settled.Count,
                viaMemory = settled.Count(w => w.Source is "memory_exact" or "writer_memory" or "global_memory"),
                viaBlindRead = settled.Count(w => w.Source == "crop_reread"),
                kinds = settled.Select(w => w.Issue.Kind).Distinct().ToArray(),
            });
        }
        attempt.TranscriptText = transcript;
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        await db.SaveChangesAsync(ct);

        if (remaining.Count == 0)
        {
            await StartAssessmentAsync(attempt, transcript, imageChecked ? WritingPaperVerification.PhotoChecked : WritingPaperVerification.Approved, ct);
            return;
        }

        var cap = Tunables.WritingPaperWordReviewMaxWords.Value;
        var ordered = remaining
            .OrderByDescending(w => WritingPaperWordRules.IsHighRisk(w.Issue.Kind))
            .ThenBy(w => w.PageNo).ThenBy(w => w.Line)
            .ToList();
        foreach (var beyond in ordered.Skip(cap))
        {
            flags.UnconfirmedNotes.Add($"page {beyond.PageNo}: \"{beyond.Reading}\" ({beyond.Issue.Kind}) could not be confirmed");
        }
        var items = ordered.Take(cap).Select((w, i) => { var item = ToItem(w, "open"); item.Id = $"w{i + 1}"; return item; }).ToList();

        if (!Tunables.WritingPaperWordReviewEnabled.Value)
        {
            foreach (var item in items) flags.UnconfirmedNotes.Add($"page {item.Page}: \"{item.Text}\" ({item.Kind}) could not be confirmed");
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            await StartAssessmentAsync(attempt, transcript, WritingPaperVerification.Approved, ct);
            return;
        }

        await CreateWordReviewTaskAsync(attempt, flags, items, transcript, ct);
    }

    private static string TrimWords(string text, int words, bool fromEnd)
    {
        var parts = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', fromEnd ? parts.Skip(Math.Max(0, parts.Length - words)) : parts.Take(words));
    }

    /// <summary>Opens the owner's word-level task for this attempt, holds the letter with the neutral status and tells the owner once.</summary>
    private async Task CreateWordReviewTaskAsync(
        WritingPaperAttempt attempt, WritingPaperService.FlagsDocument flags, List<WordReviewItem> items, string transcript, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var state = new WordReviewState
        {
            Status = "open",
            Round = (flags.WordReview?.Round ?? 0) + 1,
            CreatedAt = now,
            Items = items,
        };
        flags.WordReview = state;
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.TranscriptText = transcript;
        attempt.Status = WritingPaperStatuses.AwaitingWordReview;
        attempt.StatusReason = ReviewMessage;
        attempt.VerificationState = WritingPaperVerification.Held;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = now;
        AuditCandidate(attempt, "writing.paper.word_review_requested", new
        {
            words = items.Count,
            highRisk = items.Count(i => i.HighRisk),
            kinds = items.Select(i => i.Kind).Distinct().ToArray(),
            pages = items.Select(i => i.Page).Distinct().OrderBy(p => p).ToArray(),
            round = state.Round,
        });
        await db.SaveChangesAsync(ct);

        if (await ownerNotifier.NotifyAsync(attempt.Id, items.Count, state.Round, reminder: false, ct))
        {
            state.NotifiedAt = now;
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task ResumeAfterWordReviewAsync(Guid attemptId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var leaseCutoff = now - ClaimLease;
        var claimed = await db.WritingPaperAttempts
            .Where(a => a.Id == attemptId
                && a.Status == WritingPaperStatuses.AwaitingWordReview
                && !a.AdminHold
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.ProcessingClaimedAt, now), ct);
        if (claimed == 0) return;

        var attempt = await db.WritingPaperAttempts.FirstAsync(a => a.Id == attemptId, ct);
        await db.Entry(attempt).ReloadAsync(ct);
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        var state = flags.WordReview;
        if (state is null || state.Status == "cancelled" || state.Items.Any(i => i.Status == "open"))
        {
            attempt.ProcessingClaimedAt = null;
            await db.SaveChangesAsync(ct);
            return;
        }

        try
        {
            if (state.Status == "open")
            {
                // First continuation: the owner's decisions are applied once, each to its own span, and the transcript is frozen. Nothing
                // else in the letter changes. The decisions verify the TRANSCRIPTION only; the grader still judges the candidate's writing.
                var notApplied = new List<string>();
                state.BaseTranscript = attempt.TranscriptText;
                attempt.TranscriptText = WritingPaperWordRules.Apply(attempt.TranscriptText ?? string.Empty, state.Items, notApplied);
                foreach (var text in notApplied)
                {
                    var missing = $"{text} (decided, but no longer found in the transcript)";
                    if (!flags.UnconfirmedNotes.Contains(missing)) flags.UnconfirmedNotes.Add(missing);
                }
                state.Status = "resolved";
                state.ResolvedAt = now;
                attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
                AuditCandidate(attempt, "writing.paper.word_review_resolved", new
                {
                    words = state.Items.Count,
                    confirmed = state.Items.Count(i => i.Status is "confirmed" or "entered"),
                    illegible = state.Items.Count(i => i.Status == "illegible"),
                    removed = state.Items.Count(i => i.Status == "removed"),
                    struck = state.Items.Count(i => i.Status == "struck"),
                    // Before and after, span by span: what was read, what the decision made of it. Never the rest of the letter.
                    edits = state.Items.Where(i => i.Status != "open").Take(40).Select(i => new
                    {
                        i.Id, i.Page, i.Line, i.Kind, i.Status, i.Source,
                        readAs = Truncate(i.Text, 120),
                        decidedAs = i.Status is "removed" or "struck" ? "(excluded)" : i.Status == "illegible" ? "[?]" : Truncate(i.ResolvedText ?? i.Text, 120),
                    }).ToArray(),
                    waitedMinutes = (int)(now - state.CreatedAt).TotalMinutes,
                });
                await db.SaveChangesAsync(ct);
            }

            // The owner marked a material reading (a date, dose, frequency, ratio, number or negation) illegible: nothing is fabricated and
            // nothing is graded on it. The letter is held for an explicit decision (Admin > Writing > Paper-Based: correct, request a re-upload).
            if (state.Items.Any(i => i.Status == "illegible" && i.HighRisk))
            {
                attempt.Status = WritingPaperStatuses.Held;
                attempt.AdminHold = true;
                attempt.StatusReason = ReviewMessage;
                attempt.ProcessingClaimedAt = null;
                attempt.NextProcessAt = null;
                attempt.UpdatedAt = now;
                AuditCandidate(attempt, "writing.paper.owner_held_illegible", new { words = state.Items.Count(i => i.Status == "illegible" && i.HighRisk) });
                await db.SaveChangesAsync(ct);
                await AlertAdminsAsync(attempt, "A handwritten letter has a date, dose or other clinical reading that the owner marked illegible, so it was not graded. Open Admin > Writing > Paper-Based to correct it or ask for a re-upload.", ct);
                return;
            }

            foreach (var item in state.Items.Where(i => i.Status == "illegible"))
            {
                var note = $"page {item.Page}: a word the owner could not read in the handwriting stays as [?] and is not the candidate's error";
                if (!flags.UnconfirmedNotes.Contains(note)) flags.UnconfirmedNotes.Add(note);
            }
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            await StartAssessmentAsync(attempt, attempt.TranscriptText ?? string.Empty, WritingPaperVerification.OwnerConfirmed, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            attempt.ProcessingClaimedAt = null;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            // Never lost: the decisions are stored, so the sweep continues this letter again after a short wait. No credit has been used.
            logger.LogWarning(ex, "Continuing paper attempt {AttemptId} after the word review failed; it will be retried.", attemptId);
            attempt.ProcessingClaimedAt = null;
            attempt.LastErrorCode = Truncate(ex is ApiException api ? api.ErrorCode : "resume_failed", 64);
            attempt.NextProcessAt = clock.GetUtcNow().AddMinutes(Tunables.WritingPaperHoldRetryMinutes.Value);
            attempt.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    public async Task<IReadOnlyList<Guid>> DecidedWordReviewIdsAsync(int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var leaseCutoff = now - ClaimLease;
        var candidates = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.Status == WritingPaperStatuses.AwaitingWordReview
                && !a.AdminHold
                // Set only once every word is decided (or a retry is due), so letters still waiting on the owner never crowd these rows out.
                && a.NextProcessAt != null && a.NextProcessAt <= now
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .OrderBy(a => a.NextProcessAt)
            .Select(a => new { a.Id, a.OcrFlagsJson })
            .Take(Math.Max(1, take) * 4)
            .ToListAsync(ct);
        return candidates
            .Where(a => WritingPaperService.ReadFlags(a.OcrFlagsJson).WordReview is { Status: not "cancelled" } state && state.Items.Count > 0 && state.Items.All(i => i.Status != "open"))
            .Select(a => a.Id)
            .Take(Math.Max(1, take))
            .ToList();
    }

    public async Task<int> ReleaseLegacyCandidateGatesAsync(int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.WritingPaperAttempts
            .Where(a => a.Status == WritingPaperStatuses.NeedsConfirmation || (a.Status == WritingPaperStatuses.Held && a.AdminHold))
            .OrderBy(a => a.UpdatedAt)
            .Take(Math.Max(take * 10, 50))
            .ToListAsync(ct);
        var released = 0;
        foreach (var attempt in rows)
        {
            if (released >= Math.Max(1, take)) break;
            var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            var legacy = attempt.Status == WritingPaperStatuses.NeedsConfirmation
                || flags.ConfirmRound > 0 || flags.CandidateDraft is not null || flags.ConfirmationItems.Count > 0;
            // A letter an admin (or the owner's illegible decision) held on purpose carries none of the candidate-check leftovers.
            if (!legacy) continue;

            var from = attempt.Status;
            WritingPaperService.ResetReviewState(flags, now);
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            attempt.Status = WritingPaperStatuses.Checking;
            attempt.StatusReason = null;
            attempt.AdminHold = false;
            attempt.VerificationState = WritingPaperVerification.None;
            attempt.ProcessAttempts = 0;
            attempt.ProcessingClaimedAt = null;
            attempt.NextProcessAt = now;
            attempt.UpdatedAt = now;
            AuditCandidate(attempt, "writing.paper.legacy_gate_released", new { from, reason = "the candidate transcript check was retired on 13 Nov 2026" });
            released++;
        }
        if (released > 0) await db.SaveChangesAsync(ct);
        return released;
    }

    /// <summary>
    /// The photo check could not run: never grade without it and never ask the candidate. Quick retries first; once they are spent the
    /// letter keeps waiting safely and is retried every few minutes (one alert to the owner), until the hold limit.
    /// </summary>
    private async Task ScheduleCheckOutageAsync(WritingPaperAttempt attempt, WritingPaperService.FlagsDocument flags, CancellationToken ct)
    {
        if (attempt.ProcessAttempts < MaxProcessAttempts && flags.CheckOutageAlertedAt is null)
        {
            await ScheduleRetryAsync(attempt, "photo_check_unavailable", ct);
            return;
        }

        var now = clock.GetUtcNow();
        var waitingSince = attempt.ProcessingStartedAt ?? attempt.CreatedAt;
        if (now - waitingSince > TimeSpan.FromHours(Tunables.WritingPaperHoldMaxHours.Value))
        {
            await SetUnableAsync(attempt, "photo_check_unavailable",
                "We could not read this submission reliably. No credit has been used and your pages are saved.", ct);
            return;
        }

        if (flags.CheckOutageAlertedAt is null)
        {
            flags.CheckOutageAlertedAt = now;
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            await AlertAdminsAsync(attempt, "The independent photo check could not run for a handwritten letter after several tries. The letter is safe, is not graded without the check and is retried automatically. Check the AI provider status.", ct);
        }
        attempt.LastErrorCode = "photo_check_unavailable";
        attempt.Status = WritingPaperStatuses.Delayed;
        attempt.ProcessingClaimedAt = null;
        // The slow retries do not count against the cap that ends an attempt after unrelated failures.
        attempt.ProcessAttempts = 1;
        attempt.NextProcessAt = now.AddMinutes(Tunables.WritingPaperHoldRetryMinutes.Value);
        attempt.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The gate's flags as word-level doubts (clinical readings, struck-out text, lines of unclear origin). Page-level concerns are not words.</summary>
    internal static List<WordIssue> IssuesFromFlags(IReadOnlyList<PaperSpan> flags)
    {
        var issues = new List<WordIssue>();
        foreach (var f in flags)
        {
            switch (f.Kind)
            {
                case "dose":
                case "frequency":
                case "date":
                case "number":
                case "ratio":
                case "negation":
                case "illegible":
                case "crossed_out":
                case WritingPaperConfidenceGate.KindSourceUnconfirmed:
                    if (f.Text.Length > 0) issues.Add(new WordIssue { Page = f.Page, Kind = f.Kind, Text = f.Text, Note = CandidateNote(f) });
                    break;
                case "unverified_high_risk":
                    foreach (var token in f.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        issues.Add(new WordIssue { Page = f.Page, Kind = "dose", Text = token, Note = f.Reason });
                    }
                    break;
            }
        }
        return issues
            .GroupBy(i => (i.Page, i.Kind, i.Text))
            .Select(g => g.First())
            .Take(40)
            .ToList();
    }

    // shared by the admin read-again path

    /// <summary>
    /// The gate's input for every live page: both reads, the second read's provenance (printed / handwritten / uncertain lines),
    /// pages that are not part of the letter (case notes, a duplicate photo) and the booklet's own page order when it differs
    /// from the upload order.
    /// </summary>
    internal static List<PaperPageRead> BuildReads(IReadOnlyList<WritingPaperPage> pages, WritingPaperService.FlagsDocument flags, out string? orderNote)
    {
        orderNote = null;
        var stoppedEarly = flags.SecondReads.Where(r => !r.Complete).Select(r => r.PageId).ToHashSet();
        var info = pages.ToDictionary(p => p.Id, p => flags.Provenance.FirstOrDefault(v => v.PageId == p.Id));

        // Case notes, a blank booklet page or another non-answer page is left out, but never when it would leave no answer page.
        var answerIds = pages.Where(p => info[p.Id]?.Kind is null or "answer").Select(p => p.Id).ToHashSet();
        var excluded = new Dictionary<Guid, string>();
        if (answerIds.Count > 0)
        {
            foreach (var p in pages.Where(p => !answerIds.Contains(p.Id)))
            {
                excluded[p.Id] = info[p.Id]!.Kind switch
                {
                    "case_notes" => $"Page {p.PageNo} looks like printed case notes, not the handwritten letter.",
                    "blank" => $"Page {p.PageNo} has no handwriting on it.",
                    _ => $"Page {p.PageNo} does not look like a page of the handwritten letter.",
                };
            }
        }

        // The same page photographed twice is counted once.
        var answerPages = pages.Where(p => !excluded.ContainsKey(p.Id)).OrderBy(p => p.PageNo).ToList();
        for (var j = 1; j < answerPages.Count; j++)
        {
            var later = WritingPaperBookletFilter.Norm(answerPages[j].OcrSecondaryText ?? answerPages[j].OcrPrimaryText);
            if (later.Length < 40) continue;
            for (var i = 0; i < j; i++)
            {
                if (excluded.ContainsKey(answerPages[i].Id)) continue;
                var earlier = WritingPaperBookletFilter.Norm(answerPages[i].OcrSecondaryText ?? answerPages[i].OcrPrimaryText);
                var longer = Math.Max(earlier.Length, later.Length);
                if (earlier.Length < 40 || Math.Abs(earlier.Length - later.Length) > longer / 10) continue;
                if (WritingPaperBookletFilter.Levenshtein(earlier, later, longer / 10) <= longer / 10)
                {
                    excluded[answerPages[j].Id] = $"Page {answerPages[j].PageNo} looks like a second photo of page {answerPages[i].PageNo}.";
                    break;
                }
            }
        }

        // The booklet's printed page numbers decide the order when every answer page has a distinct one and the upload differs.
        var order = new Dictionary<Guid, int>();
        var kept = pages.Where(p => !excluded.ContainsKey(p.Id)).OrderBy(p => p.PageNo).ToList();
        var printed = kept.Select(p => WritingPaperSourceCheck.PrintedPageIndex(info[p.Id]?.PrintedPageNumber)).ToList();
        if (kept.Count > 1 && printed.All(n => n is not null) && printed.Distinct().Count() == printed.Count)
        {
            var byPrinted = kept.Zip(printed, (p, n) => (Page: p, Printed: n!.Value)).OrderBy(x => x.Printed).ToList();
            if (!byPrinted.Select(x => x.Page.Id).SequenceEqual(kept.Select(p => p.Id)))
            {
                for (var i = 0; i < byPrinted.Count; i++) order[byPrinted[i].Page.Id] = i + 1;
                orderNote = "The pages were put in the order printed on the booklet: " +
                    string.Join(", ", byPrinted.Select(x => $"upload page {x.Page.PageNo} is booklet page {x.Printed}")) + ".";
            }
        }

        return pages.Select(p =>
        {
            var v = info[p.Id];
            var lines = v?.Lines ?? [];
            var structured = lines.Count > 0;
            return new PaperPageRead(
                p.PageNo,
                p.OcrPrimaryText,
                p.OcrSecondaryText,
                stoppedEarly.Contains(p.Id),
                PrintedLines: structured ? lines.Where(l => l.Origin == "printed").Select(l => l.Text).ToList() : null,
                HandwrittenLines: structured ? lines.Where(l => l.Origin != "printed").Select(l => l.Text).ToList() : null,
                UncertainLines: structured ? lines.Where(l => l.Origin == "uncertain").Select(l => l.Text).ToList() : null,
                ExcludedReason: excluded.GetValueOrDefault(p.Id),
                Order: order.GetValueOrDefault(p.Id));
        }).ToList();
    }

    internal static PaperGateOptions GateOptions(bool secondReadAvailable, int driftThresholdPercent, IReadOnlyList<PaperPageRead> reads)
        => new(
            secondReadAvailable,
            driftThresholdPercent,
            PrimaryFailedEverywhere: reads.All(r => string.IsNullOrWhiteSpace(r.Primary)),
            ShortReadPercent: Tunables.WritingPaperReadShortPercent.Value,
            MarkOnSecondRead: Tunables.WritingPaperMarkOnSecondRead.Value,
            RepeatLimit: Tunables.WritingPaperReadRepeatLimit.Value,
            FilterBooklet: Tunables.WritingPaperBookletFilterEnabled.Value);

    internal static void StoreGate(WritingPaperService.FlagsDocument flags, PaperGateResult gate, bool secondReadAvailable, string? orderNote)
    {
        flags.Flags = gate.Flags.ToList();
        flags.CrossedOut = gate.CrossedOut.ToList();
        flags.Excluded = gate.Excluded.ToList();
        flags.DriftPercent = gate.DriftPercent;
        flags.SecondReadAvailable = secondReadAvailable;
        flags.SecondReadPages = gate.SecondReadPages.ToList();
        flags.PageOrderNote = orderNote;
    }

    internal static void RecordSecondRead(WritingPaperService.FlagsDocument evidence, WritingPaperPage page, PaperSecondRead read, DateTimeOffset at)
    {
        evidence.SecondReads.RemoveAll(r => r.PageId == page.Id);
        evidence.SecondReads.Add(new WritingPaperService.SecondReadEvidence(
            page.Id, page.PageNo, read.FinishReason, read.Complete, read.BudgetTokens, read.ReasoningTokens, read.Calls, at));
        evidence.Provenance.RemoveAll(p => p.PageId == page.Id);
        if (read.Lines is { Count: > 0 } || read.Page is not null)
        {
            evidence.Provenance.Add(new WritingPaperService.PageProvenance(
                page.Id, page.PageNo, read.Page?.Kind, read.Page?.Readable, read.Page?.Issues.ToList() ?? [],
                read.Page?.PrintedPageNumber, read.Lines?.ToList() ?? []));
        }
    }

    /// <summary>The gate's flags as points the candidate checks (clinical readings, struck-out text, lines of unclear origin, pages).</summary>
    internal static List<WritingPaperService.ConfirmationItem> ItemsFromFlags(IReadOnlyList<PaperSpan> flags)
        => flags
            .Select(f => new WritingPaperService.ConfirmationItem(f.Page, f.Text, CandidateNote(f)))
            .GroupBy(i => (i.Page, i.Text))
            .Select(g => g.First())
            .Take(40)
            .ToList();

    private static string CandidateNote(PaperSpan flag) => flag.Kind switch
    {
        "dose" or "frequency" or "date" or "number" or "ratio" or "negation"
            => "Our two readings of this clinical detail did not agree. Check it against your photo.",
        "illegible" => "Part of this page could not be read. Write in the words you wrote there.",
        "crossed_out" => "Check whether you crossed this out. Remove it from the transcript if you did.",
        WritingPaperConfidenceGate.KindSourceUnconfirmed => "This line may be printed on the booklet rather than written by you. Keep it only if you wrote it.",
        WritingPaperConfidenceGate.KindExcludedPage => flag.Reason,
        WritingPaperConfidenceGate.KindSecondReadIncomplete => "Part of this page was read only once. Check the end of this page carefully.",
        "fallback_read" => "This page was read only once. Check it carefully against your photo.",
        "drift" => "Our two readings of your letter differed in places. Read it through against your photos.",
        WritingPaperConfidenceGate.KindReadLoop => "A line was repeated by mistake and removed. Check nothing of yours is missing.",
        _ => "Check this against your photo.",
    };

    /// <summary>The flags the photo check is asked to settle one by one (clinical readings, illegible and struck-out spans, lines of unclear origin).</summary>
    internal static List<PaperCheckItem> CheckItemsFromFlags(IReadOnlyList<PaperSpan> flags)
        => flags
            .Where(f => f.Text.Length > 0 && f.Kind is "dose" or "frequency" or "date" or "number" or "ratio" or "negation"
                or "illegible" or "crossed_out" or WritingPaperConfidenceGate.KindSourceUnconfirmed)
            .Select(f => (f.Page, f.Kind, f.Text, f.Reason))
            .Distinct()
            .Take(40)
            .Select((f, i) => new PaperCheckItem($"i{i + 1}", f.Page, f.Kind, f.Text, f.Reason))
            .ToList();

    private static string RetakeMessageFor(IReadOnlyList<string> issues)
    {
        var problem = issues.FirstOrDefault() switch
        {
            "blurred" => "it is blurred",
            "dark" => "it is too dark",
            "glare" => "light is reflecting on it",
            "cut_off" => "part of the page is cut off",
            "rotated" => "it is turned on its side",
            "partial" => "only part of the page is in the photo",
            _ => "part of it cannot be read clearly",
        };
        return $"We could not read this page reliably because {problem}. Please retake the photo with the whole page flat, in good light. You will not be charged again.";
    }

    private async Task<byte[]> ReadBytesAsync(string storageKey, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(storageKey, ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private async Task<List<PaperCheckImage>> LoadImagesAsync(IReadOnlyList<WritingPaperPage> pages, CancellationToken ct)
    {
        var images = new List<PaperCheckImage>();
        foreach (var page in pages.Where(p => !p.FileDeleted && p.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.PageNo))
        {
            if (!await storage.ExistsAsync(page.StorageKey, ct)) continue;
            images.Add(new PaperCheckImage(page.PageNo, await ReadBytesAsync(page.StorageKey, ct), page.ContentType));
        }
        return images;
    }

    private async Task AlertAdminsAsync(WritingPaperAttempt attempt, string message, CancellationToken ct)
    {
        try
        {
            await notifications.CreateForAdminsAsync(
                NotificationEventKey.AdminWritingPaperHeldAlert,
                "writing_paper_attempt",
                attempt.Id.ToString("N"),
                clock.GetUtcNow().ToString("yyyyMMddHH"),
                new Dictionary<string, object?> { ["message"] = message, ["attemptId"] = attempt.Id.ToString() },
                ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not alert admins about paper attempt {AttemptId}.", attempt.Id);
        }
    }

    private void AuditCandidate(WritingPaperAttempt attempt, string action, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = "system",
            ActorName = "paper-pipeline",
            Action = action,
            ResourceType = "WritingPaperAttempt",
            ResourceId = attempt.Id.ToString("N"),
            Details = JsonSerializer.Serialize(details),
        });

    public async Task StartAssessmentAsync(WritingPaperAttempt attempt, string transcript, string verification, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(transcript))
        {
            // Never create a submission with no text: the grading cron would grade it as a blank letter.
            throw ApiException.Validation("writing_paper_empty_transcript", "The transcript is empty.");
        }

        // The assessor boundary (P0-02): printed booklet wording never enters a grade on the machine's word alone. Only a person (the
        // owner, or an admin correction) may keep instruction-like wording in the letter; the candidate is never asked (13 Nov 2026). Always
        // on: it is a safety control, not a tunable path.
        if (verification is WritingPaperVerification.Passed or WritingPaperVerification.Approved
            && Tunables.WritingPaperBookletFilterEnabled.Value
            && WritingPaperBookletFilter.ContainsBookletText(transcript)
            && !WritingPaperService.ReadFlags(attempt.OcrFlagsJson).AdminConfirmed)
        {
            var guardFlags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            var suspicious = transcript.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && WritingPaperBookletFilter.FamilyOf(l) is not null)
                .Distinct(StringComparer.Ordinal)
                .Take(10)
                .ToList();
            // Booklet wording that spans line breaks matches as a whole but not line by line: its lines are found by the filter itself,
            // and if even that finds none the owner is still asked about the letter as a whole (never graded with it unseen).
            if (suspicious.Count == 0)
            {
                suspicious = WritingPaperBookletFilter.Strip(transcript).Removed
                    .Select(r => r.Line.Trim())
                    .Where(l => l.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .Take(10)
                    .ToList();
            }
            {
                var guardItems = new List<WordReviewItem>();
                if (suspicious.Count == 0) suspicious.Add(string.Empty);
                foreach (var line in suspicious)
                {
                    var at = WritingPaperWordRules.Occurrences(transcript, line);
                    var start = at.Count > 0 ? at[0] : 0;
                    var place = LocatePlacement(guardFlags.Provenance, 0, [line], 0);
                    guardItems.Add(new WordReviewItem
                    {
                        Id = $"w{guardItems.Count + 1}",
                        Page = place.Page,
                        Line = place.Line,
                        Kind = "source_unconfirmed",
                        Origin = "line",
                        Text = line,
                        Before = WritingPaperWordRules.ContextBefore(transcript, start),
                        After = WritingPaperWordRules.ContextAfter(transcript, start + line.Length),
                        Box = place.Box,
                        Status = "open",
                        Note = "This line reads like printed booklet text.",
                        AltKey = WritingPaperWordRules.AltKey("source_unconfirmed", [line]),
                        BoxKey = WritingPaperWordRules.BoxKey(place.Box),
                    });
                }
                attempt.TranscriptText = transcript;
                AuditCandidate(attempt, "writing.paper.assessor_boundary_blocked", new { lines = guardItems.Count });
                await CreateWordReviewTaskAsync(attempt, guardFlags, guardItems, transcript, ct);
                return;
            }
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
        // Owner decision DEC-022 (18 Dec 2026): the candidate's result window counts from the uploaded
        // submission, not from when OCR finished. Anchor on UploadCompletedAt whichever OCR/transcription
        // work happened afterwards. 0 keeps the old "when handwriting was read" anchor.
        var head = Tunables.WritingPaperReleaseHeadStartMinutes.Value;
        if (head > 0 && attempt.UploadCompletedAt is { } uploaded)
        {
            var anchor = uploaded < now ? uploaded : now;
            await db.WritingSubmissions.Where(s => s.Id == response.Id && s.SubmittedAt > anchor)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.SubmittedAt, anchor), ct);
        }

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
        // No letter will be assessed, so the credit reserved at start goes back to the learner it was taken from.
        await WritingPaperFunding.ReleaseUnusedAsync(db, creditReservations, attempt, logger, ct);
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
