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

    /// <summary>The photo check of a candidate's changes to a transcript (their check before grading, or a correction after the result). Records its evidence on the attempt.</summary>
    Task<PaperChangeCheck> CheckCandidateChangesAsync(WritingPaperAttempt attempt, string baseline, string text, string mode, CancellationToken ct);
}

/// <param name="Unavailable">The photo check could not run: nothing is decided (fail closed).</param>
/// <param name="Verification">The verification state to grade under when <paramref name="Verified"/>.</param>
/// <param name="Concerns">What the check could not confirm, in candidate-safe words.</param>
public sealed record PaperVerificationOutcome(string Transcript, bool Verified, bool Unavailable, string Verification, IReadOnlyList<string> Concerns);

/// <param name="Unavailable">The photo check could not run.</param>
/// <param name="Confirmed">No change, or every change confirmed against the photographs (also true when the photo check is off or the letter has no photo).</param>
/// <param name="Concerns">Each unconfirmed change, in candidate-safe words.</param>
public sealed record PaperChangeCheck(bool Unavailable, bool Confirmed, int ChangedWords, int ChangedPercent, IReadOnlyList<string> Concerns, string? Notes);

/// <summary>
/// The paper pipeline before grading (docs/WRITING-PAPER-BASED.md section 3; incident 10 Nov 2026,
/// docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md):
/// read 1 (Mistral OCR) -> read 2 (structured vision read: each line's origin and position) -> page checks (legibility,
/// case notes, duplicates, printed page order) -> confidence gate with printed booklet text removed by provenance ->
/// independent photo check of the transcript against the photographs -> graded, or held at "Check your transcript" for the
/// candidate (owner decision 10 Nov 2026: no admin step, no grading of unconfirmed text, no credit until graded).
/// </summary>
public sealed class WritingPaperProcessingService(
    LearnerDbContext db,
    IWritingPaperSettingsService settingsService,
    IFileStorage storage,
    IOcrService ocr,
    IWritingPaperVisionReader vision,
    IWritingSubmissionService submissions,
    NotificationService notifications,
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

    public const string ConfirmMessage =
        "Please check your transcript. We could not confirm every part of your handwriting from the photos, so nothing has been assessed yet and no credit has been used.";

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
            if (WritingPaperService.ReadFlags(attempt.OcrFlagsJson).PendingConfirmation is not null)
            {
                await RunCandidateConfirmationAsync(attempt, ct);
            }
            else
            {
                await RunAsync(attempt, ct);
            }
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
        var decision = await PhotoCheckMachineAsync(attempt, pages, flags, gate, ct);
        if (decision is null)
        {
            // The check could not run (provider down, no usable reply). Fail closed: never grade without it. Retry; once the
            // retries are spent, the candidate checks the transcript instead (never an admin queue, never an unchecked grade).
            if (attempt.ProcessAttempts < MaxProcessAttempts)
            {
                await ScheduleRetryAsync(attempt, "photo_check_unavailable", ct);
                return;
            }
            await SetNeedsConfirmationAsync(attempt, flags, ItemsFromFlags(gate.Flags), ct);
            return;
        }

        var (transcript, verified, items, removed) = decision.Value;
        if (removed > 0)
        {
            attempt.TranscriptText = transcript;
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
        }

        if (!verified)
        {
            await SetNeedsConfirmationAsync(attempt, flags, items, ct);
            return;
        }

        // Passed: the two reads agreed (and the photo check, when on, found nothing). PhotoChecked: the photo check settled the rest.
        var verification = gate.Pass && removed == 0 ? WritingPaperVerification.Passed : WritingPaperVerification.PhotoChecked;
        await StartAssessmentAsync(attempt, transcript, verification, ct);
    }

    /// <summary>
    /// Runs the photo check on the machine transcript and applies what it can settle on its own: a line it saw as printed is
    /// removed only when a second, independent signal agrees (the booklet wording, or the second read also saw it printed)
    /// and the second read did not see it as handwriting. Everything else it cannot confirm goes to the candidate.
    /// Null when the check could not run. With the photo check switched off, a letter whose reads agreed is verified and
    /// any other goes to the candidate.
    /// </summary>
    private async Task<(string Transcript, bool Verified, List<WritingPaperService.ConfirmationItem> Items, int Removed)?> PhotoCheckMachineAsync(
        WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, WritingPaperService.FlagsDocument flags, PaperGateResult gate, CancellationToken ct)
    {
        var flagItems = ItemsFromFlags(gate.Flags);
        var none = new List<WritingPaperService.ConfirmationItem>();
        if (!Tunables.WritingPaperSourceCheckEnabled.Value || !await vision.IsConfiguredAsync(ct))
        {
            return (gate.Transcript, gate.Pass, gate.Pass ? none : flagItems, 0);
        }

        var images = await LoadImagesAsync(pages, ct);
        if (images.Count == 0)
        {
            // A PDF-only letter cannot be photo-checked: it is verified only when both reads agreed.
            return (gate.Transcript, gate.Pass, gate.Pass ? none : flagItems, 0);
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
            flags.SourceChecks.Add(Record("machine", null, "unavailable", asked, request.RemovedAsPrinted));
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
        flags.SourceChecks.Add(Record("machine", check, outcome.Verified ? "verified" : "needs_candidate", asked, request.RemovedAsPrinted));
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        await db.SaveChangesAsync(ct);
        return (outcome.Transcript, outcome.Verified, outcome.Items, outcome.RemovedLines.Count);

        WritingPaperService.SourceCheckRecord Record(string mode, PaperSourceCheck? c, string result, List<PaperCheckItem> items, IReadOnlyList<string> removedAsPrinted)
            => new(mode, c?.Verdict ?? "none", result, items,
                c?.NotHandwritten.ToList() ?? [], c?.Missing.ToList() ?? [], c?.Items.ToList() ?? [],
                removedAsPrinted.ToList(), c?.Notes, c?.Model, clock.GetUtcNow());
    }

    internal sealed record MachineCheckOutcome(
        string Transcript, bool Verified, List<WritingPaperService.ConfirmationItem> Items, List<(int Page, string Text)> RemovedLines);

    /// <summary>Pure: what a photo check settles on its own, and what is left for the candidate.</summary>
    internal static MachineCheckOutcome ApplyMachineCheck(
        string transcript, PaperSourceCheck check, IReadOnlyList<PaperCheckItem> asked, IReadOnlyList<WritingPaperService.PageProvenance> provenance)
    {
        var lines = transcript.Replace("\r\n", "\n").Split('\n').ToList();
        var removed = new List<(int Page, string Text)>();
        var items = new List<WritingPaperService.ConfirmationItem>();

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
                    ? "This line may be printed on the booklet rather than written by you. Remove it unless you wrote it."
                    : "We could not find this line on your pages. Check it against your photo."));
        }

        foreach (var missing in check.Missing)
        {
            items.Add(new WritingPaperService.ConfirmationItem(
                missing.Page ?? 0, missing.Text,
                "This handwriting may be missing from the transcript. Add it where it belongs if you wrote it."));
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
                    ? $"Check this against your photo: it may read \"{result.Seen}\"."
                    : "We could not read this with confidence. Check it against your photo."));
        }

        var text = string.Join('\n', lines);
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        var verified = items.Count == 0 && (check.Verdict == "pass" || (check.Verdict == "fail" && removed.Count > 0));
        if (!verified && items.Count == 0)
        {
            items.Add(new WritingPaperService.ConfirmationItem(0, string.Empty,
                "We could not confirm the transcript against your photos. Read it through and correct any word we misread."));
        }
        return new MachineCheckOutcome(text, verified, items, removed);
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
        var (transcript, verified, items, removed) = decision.Value;
        return new PaperVerificationOutcome(
            transcript,
            verified,
            false,
            gate.Pass && removed == 0 ? WritingPaperVerification.Passed : WritingPaperVerification.PhotoChecked,
            items.Select(i => i.Text.Length > 0 ? $"{i.Note} ({i.Text})" : i.Note).ToList());
    }

    public async Task<PaperChangeCheck> CheckCandidateChangesAsync(
        WritingPaperAttempt attempt, string baseline, string text, string mode, CancellationToken ct)
    {
        var diff = WritingPaperTextDiff.Compare(baseline, text);
        if (diff.Changes.Count == 0) return new PaperChangeCheck(false, true, 0, 0, [], null);
        if (!Tunables.WritingPaperSourceCheckEnabled.Value || !await vision.IsConfiguredAsync(ct))
        {
            return new PaperChangeCheck(false, true, diff.ChangedWords, diff.ChangedPercent, [], "The photo check is off.");
        }

        var pages = await db.WritingPaperPages.Where(p => p.AttemptId == attempt.Id && !p.IsRemoved).OrderBy(p => p.PageNo).ToListAsync(ct);
        var images = await LoadImagesAsync(pages, ct);
        if (images.Count == 0)
        {
            return new PaperChangeCheck(false, true, diff.ChangedWords, diff.ChangedPercent, [], "No photo could be checked (PDF upload).");
        }

        var asked = diff.Changes
            .Take(40)
            .Select((c, i) => new PaperCheckItem(
                $"c{i + 1}", 0, "candidate_change",
                c.After.Length > 0 ? c.After : "(the candidate removed this text)",
                c.Before.Length > 0 ? $"the machine read \"{c.Before}\" here" : "the candidate added this text"))
            .ToList();
        var request = new PaperSourceCheckRequest(mode, text, asked, [], []);
        attempt.ProcessingClaimedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        var check = await vision.CheckTranscriptAsync(attempt.UserId, attempt.Id, images, request, ct);

        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        if (check is null)
        {
            flags.SourceChecks.Add(new WritingPaperService.SourceCheckRecord(
                mode, "none", "unavailable", asked, [], [], [], [], null, null, clock.GetUtcNow()));
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            return new PaperChangeCheck(true, false, diff.ChangedWords, diff.ChangedPercent, [], null);
        }

        var unconfirmed = check.Items
            .Where(i => i.Status != "confirmed"
                && !(i.Status == "different"
                     && SameReading(i.Seen, asked.FirstOrDefault(a => string.Equals(a.Id, i.Id, StringComparison.OrdinalIgnoreCase))?.Text)))
            .ToList();
        flags.SourceChecks.Add(new WritingPaperService.SourceCheckRecord(
            mode, check.Verdict, unconfirmed.Count == 0 ? "confirmed" : "not_confirmed", asked,
            check.NotHandwritten.ToList(), check.Missing.ToList(), check.Items.ToList(), [], check.Notes, check.Model, clock.GetUtcNow()));
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        await db.SaveChangesAsync(ct);

        var concerns = unconfirmed
            .Select(u => (Result: u, Question: asked.FirstOrDefault(a => string.Equals(a.Id, u.Id, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Question is not null)
            .Select(x => !string.IsNullOrWhiteSpace(x.Result.Seen)
                ? $"\"{x.Question!.Text}\": your photo does not seem to show this; it may read \"{x.Result.Seen}\"."
                : $"\"{x.Question!.Text}\": your photo does not seem to show this change.")
            .ToList();
        return new PaperChangeCheck(false, unconfirmed.Count == 0, diff.ChangedWords, diff.ChangedPercent, concerns, check.Notes);
    }

    /// <summary>The candidate submitted their checked transcript: grade it at once when they changed nothing, otherwise confirm their changes against the photographs first.</summary>
    private async Task RunCandidateConfirmationAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        var pending = flags.PendingConfirmation!;
        var baseline = attempt.TranscriptText ?? string.Empty;

        var check = await CheckCandidateChangesAsync(attempt, baseline, pending.Text, "candidate", ct);
        flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);

        if (check.Unavailable && attempt.ProcessAttempts < MaxProcessAttempts)
        {
            await ScheduleRetryAsync(attempt, "photo_check_unavailable", ct);
            return;
        }

        if (check.Confirmed || check.Unavailable)
        {
            // The candidate is the author and the change cap held; when the photo check stays unavailable their check stands.
            flags.PendingConfirmation = null;
            flags.CandidateDraft = null;
            flags.ConfirmationItems = [];
            flags.CandidateRounds.Add(new WritingPaperService.CandidateRound(
                "confirmation", clock.GetUtcNow(), check.ChangedWords, check.ChangedPercent, "accepted",
                check.Unavailable ? "The photo check was unavailable; the candidate's check stands." : check.Notes));
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            AuditCandidate(attempt, "writing.paper.candidate_confirmed",
                new { changedWords = check.ChangedWords, changedPercent = check.ChangedPercent, before = baseline, after = pending.Text });
            await db.SaveChangesAsync(ct);
            await StartAssessmentAsync(attempt, pending.Text, WritingPaperVerification.CandidateConfirmed, ct);
            return;
        }

        flags.ConfirmRound++;
        flags.CandidateDraft = pending.Text;
        flags.PendingConfirmation = null;
        flags.ConfirmationItems = check.Concerns
            .Select(c => new WritingPaperService.ConfirmationItem(0, string.Empty, c + " Correct only words we misread."))
            .ToList();
        flags.CandidateRounds.Add(new WritingPaperService.CandidateRound(
            "confirmation", clock.GetUtcNow(), check.ChangedWords, check.ChangedPercent, "not_confirmed", check.Notes));
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);

        if (flags.ConfirmRound >= Tunables.WritingPaperConfirmMaxRounds.Value)
        {
            // Rounds spent: the letter is held for a person rather than graded on text the photos do not show. Rare.
            attempt.Status = WritingPaperStatuses.Held;
            attempt.AdminHold = true;
            attempt.StatusReason = "Your transcript is being checked by our team. Nothing has been assessed yet and no credit has been used.";
            attempt.ProcessingClaimedAt = null;
            attempt.NextProcessAt = null;
            attempt.UpdatedAt = clock.GetUtcNow();
            AuditCandidate(attempt, "writing.paper.confirmation_held", new { rounds = flags.ConfirmRound });
            await db.SaveChangesAsync(ct);
            await AlertAdminsAsync(attempt, "A candidate's corrections to a handwritten transcript could not be confirmed against the photos after the allowed rounds. Open the attempt and correct or approve it.", ct);
            return;
        }

        await SetNeedsConfirmationAsync(attempt, flags, flags.ConfirmationItems, ct, notify: false);
    }

    // ── shared by the admin read-again path ───────────────────────────────────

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

    private async Task SetNeedsConfirmationAsync(
        WritingPaperAttempt attempt, WritingPaperService.FlagsDocument flags, List<WritingPaperService.ConfirmationItem> items, CancellationToken ct, bool notify = true)
    {
        var now = clock.GetUtcNow();
        flags.ConfirmationItems = items;
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.Status = WritingPaperStatuses.NeedsConfirmation;
        attempt.StatusReason = ConfirmMessage;
        attempt.VerificationState = WritingPaperVerification.Held;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = now;
        AuditCandidate(attempt, "writing.paper.confirmation_requested", new { items = items.Count, round = flags.ConfirmRound });
        await db.SaveChangesAsync(ct);

        if (!notify) return;
        try
        {
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerWritingPaperCheckTranscript,
                attempt.UserId,
                "writing_paper_attempt",
                attempt.Id.ToString("N"),
                $"confirm-{flags.ConfirmRound}",
                new Dictionary<string, object?> { ["attemptId"] = attempt.Id.ToString() },
                ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not tell the candidate to check the transcript of paper attempt {AttemptId}.", attempt.Id);
        }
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

        // The assessor boundary (P0-02): printed booklet wording never enters a grade on the machine's word alone. Only a
        // person (admin correction) or the candidate (who is the author) may keep instruction-like wording in the letter.
        if (verification is WritingPaperVerification.Passed or WritingPaperVerification.Approved
            && Tunables.WritingPaperBookletFilterEnabled.Value
            && WritingPaperBookletFilter.ContainsBookletText(transcript)
            && !WritingPaperService.ReadFlags(attempt.OcrFlagsJson).AdminConfirmed)
        {
            var guardFlags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            var suspicious = transcript.Replace("\r\n", "\n").Split('\n')
                .Where(l => WritingPaperBookletFilter.FamilyOf(l) is not null)
                .Select(l => new WritingPaperService.ConfirmationItem(0, l.Trim(),
                    "This line reads like printed booklet text. Keep it only if you wrote it yourself."))
                .ToList();
            if (suspicious.Count == 0)
            {
                suspicious.Add(new WritingPaperService.ConfirmationItem(0, string.Empty,
                    "Part of the transcript reads like printed booklet text. Remove anything you did not write yourself."));
            }
            attempt.TranscriptText = transcript;
            AuditCandidate(attempt, "writing.paper.assessor_boundary_blocked", new { lines = suspicious.Select(s => s.Text).ToArray() });
            await SetNeedsConfirmationAsync(attempt, guardFlags, suspicious, ct);
            return;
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
