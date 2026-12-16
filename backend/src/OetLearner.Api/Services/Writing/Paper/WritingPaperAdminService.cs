using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

public interface IWritingPaperAdminService
{
    Task<WritingPaperSettingsResponse> GetSettingsAsync(CancellationToken ct);
    Task<WritingPaperSettingsResponse> UpdateSettingsAsync(WritingPaperSettingsUpdateRequest request, string adminId, CancellationToken ct);
    Task<WritingPaperOverviewResponse> GetOverviewAsync(string window, CancellationToken ct);
    Task<WritingPaperAdminAttemptListResponse> ListAttemptsAsync(string? status, string? search, int page, int pageSize, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> GetDetailAsync(Guid attemptId, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> ApproveAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> CorrectAsync(Guid attemptId, string adminId, string transcriptText, string reason, CancellationToken ct);
    /// <summary>After the fact, on an attempt already assessed: replaces the letter's text and its result with a new assessment of the corrected text. One submission, no second charge, audited.</summary>
    Task<WritingPaperAdminAttemptDetail> CorrectAndRegradeAsync(Guid attemptId, string adminId, string transcriptText, string reason, CancellationToken ct);
    /// <summary>After the fact, on an attempt already assessed: the sweep reads the pages again with the current second read, then replaces the result. The current result stays until then. One submission, no second charge, audited.</summary>
    Task<WritingPaperAdminAttemptDetail> RequestRereadAsync(Guid attemptId, string adminId, string reason, CancellationToken ct);
    Task<IReadOnlyList<Guid>> DueRereadIdsAsync(int take, CancellationToken ct);
    Task RereadAndRegradeAsync(Guid attemptId, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> RequestReuploadAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> HoldAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> ReleaseAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct);
    Task<WritingPaperAdminAttemptDetail> RequeueAsync(Guid attemptId, string adminId, string? reason, bool keepPagesAlreadyRead, CancellationToken ct);
    /// <summary>A failed or stalled assessment: resumes the SAME submission (no re-upload) when the learner's own balance or hold already covers it. Audited.</summary>
    Task<WritingPaperAdminAttemptDetail> RetryGradingAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct);
    /// <summary>Closes an attempt that cannot finish (a failed or stalled assessment, an unreadable submission): terminal, audited, hands the learner's own reserved credit back, grants nothing. Refused while a run is live or once a result exists.</summary>
    Task<WritingPaperAdminAttemptDetail> CloseAsync(Guid attemptId, string adminId, string reason, CancellationToken ct);
    WritingPaperSelfCheckResponse RunSelfCheck();
    /// <summary>P0-07: every graded paper letter whose assessed text or published feedback holds printed booklet wording.</summary>
    Task<WritingPaperBookletAuditResponse> BookletAuditAsync(CancellationToken ct);
}

public sealed class WritingPaperAdminService(
    LearnerDbContext db,
    IWritingPaperSettingsService settingsService,
    IWritingPaperProcessingService processing,
    IWritingPaperVisionReader vision,
    IFileStorage storage,
    IWritingSubmissionService submissions,
    IWritingEntitlementService writingEntitlement,
    TimeProvider clock,
    ILogger<WritingPaperAdminService> logger,
    OetLearner.Api.Services.Ai.IAiCreditReservationService? creditReservations = null,
    OetLearner.Api.Services.FreePractice.IFreePracticeService? freePractice = null) : IWritingPaperAdminService
{
    private static readonly string[] OcrFeatureCodes = [AiFeatureCodes.OcrWritingHandwriting, AiFeatureCodes.OcrWritingVerifyRead, AiFeatureCodes.OcrWritingSourceCheck];
    // Every feature code one Writing grade run can record: the grade, the Codex/API reviewer, canon detection and the Jev advisory calls.
    private static readonly string[] WritingGradeFeatureCodes =
    [
        AiFeatureCodes.WritingGrade, AiFeatureCodes.WritingGradeReview, AiFeatureCodes.WritingCanonDetectV1,
        AiFeatureCodes.JevWritingGuard, AiFeatureCodes.JevWritingVerify, AiFeatureCodes.JevWritingCriteria,
        AiFeatureCodes.JevWritingOutcome, AiFeatureCodes.JevWritingFindings,
    ];

    private const string ReuploadMessage =
        "We could not read part of your letter clearly. Please retake the affected page and submit again. You will not be charged again.";

    // Settings

    public async Task<WritingPaperSettingsResponse> GetSettingsAsync(CancellationToken ct)
        => await ToSettingsResponseAsync(await settingsService.GetAsync(ct), ct);

    public async Task<WritingPaperSettingsResponse> UpdateSettingsAsync(
        WritingPaperSettingsUpdateRequest request, string adminId, CancellationToken ct)
        => await ToSettingsResponseAsync(await settingsService.UpdateAsync(request, adminId, ct), ct);

    private async Task<WritingPaperSettingsResponse> ToSettingsResponseAsync(WritingPaperSettings s, CancellationToken ct)
    {
        var ocrRow = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == "mistral-ocr", ct);
        var secondConfigured = await vision.IsConfiguredAsync(ct);
        var secondRow = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == vision.ProviderCode, ct);
        return new WritingPaperSettingsResponse(
            s.GlobalEnabled, s.UploadSeconds, s.LateGraceMinutes, s.MaxPages, s.MaxTotalBytes,
            s.OcrTimeoutSeconds, s.OcrMaxRetries, s.FallbackEnabled, s.SecondReadEnabled,
            s.DriftThresholdPercent, s.RetentionDays, s.HandoffTokenMinutes, s.UpdatedAt, s.UpdatedBy,
            OcrProvider: ocrRow is null ? "mistral-ocr (not registered)" : $"{ocrRow.Code} / {ocrRow.DefaultModel}",
            SecondReadProvider: secondRow is null ? $"{vision.ProviderCode} (not registered)" : $"{secondRow.Code} / {secondRow.DefaultModel}",
            SecondReadConfigured: secondConfigured);
    }

    // Overview

    public async Task<WritingPaperOverviewResponse> GetOverviewAsync(string window, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var normalised = (window ?? "7d").Trim().ToLowerInvariant();
        var start = normalised switch
        {
            "today" => new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero),
            "30d" => now.AddDays(-30),
            "all" => DateTimeOffset.MinValue,
            _ => now.AddDays(-7),
        };
        if (normalised is not ("today" or "30d" or "all")) normalised = "7d";

        var attempts = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.CreatedAt >= start)
            .ToListAsync(ct);
        var uploaded = attempts.Where(a => a.UploadCompletedAt != null).ToList();
        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.UploadedAt >= start)
            .Select(p => new { p.QualityState, p.OcrState })
            .ToListAsync(ct);

        // Processing time: from "upload complete" to "assessment started / held / unable".
        var durations = uploaded
            .Where(a => a.ProcessingCompletedAt != null)
            .Select(a => (a.ProcessingCompletedAt!.Value - a.UploadCompletedAt!.Value).TotalSeconds)
            .Where(d => d >= 0)
            .OrderBy(d => d)
            .ToList();
        var waiting = attempts
            .Where(a => a.UploadCompletedAt != null
                && a.Status is WritingPaperStatuses.Checking or WritingPaperStatuses.ReadingHandwriting or WritingPaperStatuses.Delayed or WritingPaperStatuses.Held)
            .Select(a => a.UploadCompletedAt!.Value)
            .ToList();

        // Spend, from the durable usage rows: reads (OCR) are kept apart from grading.
        var users = attempts.Select(a => a.UserId).Distinct().ToList();
        decimal ocrCost = 0, apiCost = 0, subscriptionCost = 0;
        List<(string FeatureCode, bool Failed)> readCalls = [];
        if (users.Count > 0)
        {
            var ocrRows = await db.AiUsageRecords.AsNoTracking()
                .Where(r => OcrFeatureCodes.Contains(r.FeatureCode) && r.CreatedAt >= start && r.UserId != null && users.Contains(r.UserId))
                .ToListAsync(ct);
            foreach (var r in ocrRows)
            {
                var priced = AiUsageGroup.OfRecord(r);
                ocrCost += priced.PricedUsd;
                apiCost += priced.IncrementalApiUsd;
                if (priced.IsSubscription) subscriptionCost += priced.PricedUsd;
                readCalls.Add((r.FeatureCode, r.Outcome != AiCallOutcome.Success));
            }
        }

        decimal gradingCost = 0;
        var letterIds = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.SubmissionId != null && a.CreatedAt >= start)
            .Select(a => a.SubmissionId.Value)
            .Take(2000)
            .ToListAsync(ct);
        if (letterIds.Count > 0)
        {
            // Every AI call the letters generated (grade, review incl. failed attempts, canon detection, Jev advisory),
            // each tied by an operation link where one exists and a labelled learner + window match where not.
            var letters = await db.WritingSubmissions.AsNoTracking()
                .Where(s => letterIds.Contains(s.Id))
                .Select(s => new LetterRef(s.Id, s.UserId, s.LetterContent, s.SubmittedAt))
                .ToListAsync(ct);
            foreach (var call in (await LoadLetterAiCallsAsync(letters, ct)).Values.SelectMany(c => c))
            {
                gradingCost += call.CostUsd;
                apiCost += call.CashUsd;
                if (call.IsSubscription) subscriptionCost += call.CostUsd;
            }
        }

        var completed = letterIds.Count;
        decimal? perLetter = completed > 0 ? Math.Round((ocrCost + gradingCost) / completed, 4) : null;

        WritingPaperStageStat Stage(string name, int total, int failed)
            => new(name, total, failed, total == 0 ? 0 : Math.Round(failed * 100d / total, 1));

        var reached = attempts.Count(a => a.WritingEndedAt != null);
        var stages = new List<WritingPaperStageStat>
        {
            Stage("upload", reached, attempts.Count(a => a.WritingEndedAt != null && a.UploadCompletedAt == null && a.Status == WritingPaperStatuses.Abandoned)),
            Stage("preflight", pages.Count, pages.Count(p => p.QualityState == "retake")),
            Stage("read 1 (handwriting)", readCalls.Count(c => c.FeatureCode == AiFeatureCodes.OcrWritingHandwriting), readCalls.Count(c => c.FeatureCode == AiFeatureCodes.OcrWritingHandwriting && c.Failed)),
            Stage("read 2 (independent)", readCalls.Count(c => c.FeatureCode == AiFeatureCodes.OcrWritingVerifyRead), readCalls.Count(c => c.FeatureCode == AiFeatureCodes.OcrWritingVerifyRead && c.Failed)),
            Stage("verification", uploaded.Count(a => a.VerificationState != WritingPaperVerification.None),
                uploaded.Count(a => a.VerificationState is WritingPaperVerification.Held or WritingPaperVerification.Approved or WritingPaperVerification.Corrected)),
        };

        var professions = attempts
            .GroupBy(a => a.Profession, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WritingPaperProfessionStat(
                g.Key,
                g.Count(a => a.UploadCompletedAt != null),
                g.Count(a => a.Status == WritingPaperStatuses.Held),
                g.Count(a => a.VerificationState is WritingPaperVerification.Passed or WritingPaperVerification.Approved or WritingPaperVerification.Corrected)))
            .OrderByDescending(p => p.Uploads)
            .ToList();

        return new WritingPaperOverviewResponse(
            Window: normalised,
            Started: attempts.Count,
            Uploads: uploaded.Count,
            OcrPassed: uploaded.Count(a => a.VerificationState is WritingPaperVerification.Passed or WritingPaperVerification.Approved or WritingPaperVerification.Corrected),
            Retakes: pages.Count(p => p.QualityState == "retake"),
            HeldForReview: attempts.Count(a => a.Status == WritingPaperStatuses.Held),
            Assessing: attempts.Count(a => a.Status == WritingPaperStatuses.Assessing),
            Unable: attempts.Count(a => a.Status == WritingPaperStatuses.Unable),
            LateUploads: attempts.Count(a => a.SubmittedLate),
            ProcessingP50Seconds: Percentile(durations, 0.50),
            ProcessingP95Seconds: Percentile(durations, 0.95),
            OldestQueueAgeSeconds: waiting.Count == 0 ? null : Math.Max(0, (now - waiting.Min()).TotalSeconds),
            OcrCostUsd: Math.Round(ocrCost, 4),
            GradingCostUsd: Math.Round(gradingCost, 4),
            TotalCostUsd: Math.Round(ocrCost + gradingCost, 4),
            CostPerCompletedLetterUsd: perLetter,
            ApiCostUsd: Math.Round(apiCost, 4),
            SubscriptionCostUsd: Math.Round(subscriptionCost, 4),
            Stages: stages,
            Professions: professions,
            Integrity: await IntegrityStatsAsync(attempts, ct),
            AssessmentFailed: attempts.Count(a => a.Status == WritingPaperStatuses.AssessmentFailed));
    }

    private async Task<WritingPaperIntegrityStats> IntegrityStatsAsync(IReadOnlyList<WritingPaperAttempt> attempts, CancellationToken ct)
    {
        var docs = attempts.Select(a => (Attempt: a, Flags: WritingPaperService.ReadFlags(a.OcrFlagsJson))).ToList();
        var printedKinds = new[] { WritingPaperConfidenceGate.KindBookletText, WritingPaperConfidenceGate.KindPrintedText };
        var checks = docs.SelectMany(d => d.Flags.SourceChecks).ToList();
        var rounds = docs.SelectMany(d => d.Flags.CandidateRounds).ToList();

        var submissionIds = attempts.Where(a => a.SubmissionId != null).Select(a => a.SubmissionId!.Value).Take(2000).ToList();
        var graded = submissionIds.Count == 0
            ? new Dictionary<Guid, DateTimeOffset>()
            : await db.WritingGrades.AsNoTracking()
                .Where(g => submissionIds.Contains(g.SubmissionId))
                .GroupBy(g => g.SubmissionId)
                .Select(g => new { g.Key, At = g.Max(x => x.GradedAt) })
                .ToDictionaryAsync(x => x.Key, x => x.At, ct);
        var endToEnd = attempts
            .Where(a => a.UploadCompletedAt != null && a.SubmissionId != null && graded.ContainsKey(a.SubmissionId.Value))
            .Select(a => (graded[a.SubmissionId!.Value] - a.UploadCompletedAt!.Value).TotalMinutes)
            .Where(m => m >= 0)
            .OrderBy(m => m)
            .ToList();

        return new WritingPaperIntegrityStats(
            ExcludedPrintedSpans: docs.Sum(d => d.Flags.Excluded.Count(e => printedKinds.Contains(e.Kind))),
            LettersWithPrintedTextRemoved: docs.Count(d => d.Flags.Excluded.Any(e => printedKinds.Contains(e.Kind))),
            PhotoChecks: checks.Count,
            PhotoChecksUnavailable: checks.Count(c => c.Outcome == "unavailable"),
            PhotoChecksVerified: checks.Count(c => c.Outcome is "verified" or "confirmed"),
            CandidateChecksRequested: docs.Count(d => d.Flags.CandidateRounds.Any(r => r.Kind == "confirmation") || d.Attempt.Status == WritingPaperStatuses.NeedsConfirmation),
            CandidateChecksWaiting: attempts.Count(a => a.Status == WritingPaperStatuses.NeedsConfirmation),
            CandidateConfirmed: attempts.Count(a => a.VerificationState == WritingPaperVerification.CandidateConfirmed),
            SelfCorrectionsSubmitted: rounds.Count(r => r.Kind == "correction" && r.Outcome == "submitted"),
            SelfCorrectionsApplied: rounds.Count(r => r.Kind == "correction" && r.Outcome == "applied"),
            SelfCorrectionsNotConfirmed: rounds.Count(r => r.Kind == "correction" && r.Outcome == "not_confirmed"),
            FeedbackGateBlocks: docs.Sum(d => d.Flags.FeedbackGateBlocks),
            HeldAlerts: docs.Count(d => d.Flags.HoldAlertedAt is not null),
            EndToEndP50Minutes: Percentile(endToEnd, 0.50) is { } p50 ? Math.Round(p50, 1) : null,
            EndToEndP95Minutes: Percentile(endToEnd, 0.95) is { } p95 ? Math.Round(p95, 1) : null);
    }

    private static double? Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var index = (int)Math.Ceiling(p * sorted.Count) - 1;
        return Math.Round(sorted[Math.Clamp(index, 0, sorted.Count - 1)], 1);
    }

    // Queue

    public async Task<WritingPaperAdminAttemptListResponse> ListAttemptsAsync(
        string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 25 : pageSize, 1, 100);
        var query = db.WritingPaperAttempts.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            var wanted = status.Trim().ToLowerInvariant();
            query = query.Where(a => a.Status == wanted);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            // An attempt id or a submission id finds one attempt directly (support starts from the id in a report).
            if (Guid.TryParse(term, out var termId))
            {
                query = query.Where(a => a.Id == termId || a.SubmissionId == termId || a.UserId == term);
            }
            else
            {
                query = query.Where(a => a.UserId == term || a.Profession.Contains(term));
            }
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await db.WritingPaperPages.AsNoTracking()
            .Where(p => ids.Contains(p.AttemptId) && !p.IsRemoved)
            .GroupBy(p => p.AttemptId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return new WritingPaperAdminAttemptListResponse(
            rows.Select(r => ToRow(r, counts.FirstOrDefault(c => c.Key == r.Id)?.Count ?? 0)).ToList(),
            total);
    }

    private static WritingPaperAdminAttemptRow ToRow(WritingPaperAttempt a, int pageCount)
        => new(a.Id, a.UserId, a.Profession, a.ScenarioId, a.Status, a.VerificationState, pageCount, a.AdminHold,
            a.SubmittedLate, a.StatusReason, a.ProcessAttempts, a.LastErrorCode, a.CreatedAt,
            a.UploadCompletedAt, a.ProcessingCompletedAt, a.SubmissionId);

    public async Task<WritingPaperAdminAttemptDetail> GetDetailAsync(Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        await SyncDownstreamAsync(attempt, ct);

        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.AttemptId == attempt.Id)
            .OrderBy(p => p.IsRemoved).ThenBy(p => p.PageNo).ThenBy(p => p.UploadedAt)
            .ToListAsync(ct);
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        var detailFlags = flags.Flags.Select(ToAdminSpan).ToList();
        detailFlags.AddRange(flags.Reports.Select(r => new WritingPaperAdminSpan(
            r.PageNo ?? 0, "candidate_report", r.Span ?? string.Empty, r.Note ?? "The candidate reported a transcription error.")));

        // Handwriting reads: no operation link on the first read, so matched by learner and the processing window.
        var from = (attempt.UploadCompletedAt ?? attempt.CreatedAt).AddMinutes(-1);
        var to = (attempt.ProcessingCompletedAt ?? clock.GetUtcNow()).AddMinutes(1);
        var ocrCallRows = (await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.UserId == attempt.UserId && OcrFeatureCodes.Contains(r.FeatureCode) && r.CreatedAt >= from && r.CreatedAt <= to)
                .OrderBy(r => r.CreatedAt)
                .ToListAsync(ct))
            .Select(r => ToCall(r, "ocr", "window"))
            .ToList();

        // Everything the linked letter's grading generated, call by call (see LoadLetterAiCallsAsync for how each is tied).
        WritingPaperAdminSubmissionSummary? submission = null;
        List<WritingPaperAdminGradingCall> gradingCalls = [];
        if (attempt.SubmissionId is { } submissionId)
        {
            submission = await db.WritingSubmissions.AsNoTracking()
                .Where(s => s.Id == submissionId)
                .Select(s => new WritingPaperAdminSubmissionSummary(s.Id, s.Status, s.GradeEpoch, s.AutoRetryCount, s.FailureCode, s.SubmittedAt))
                .FirstOrDefaultAsync(ct);
            var letter = await db.WritingSubmissions.AsNoTracking()
                .Where(s => s.Id == submissionId)
                .Select(s => new LetterRef(s.Id, s.UserId, s.LetterContent, s.SubmittedAt))
                .FirstOrDefaultAsync(ct);
            if (letter is not null) gradingCalls = (await LoadLetterAiCallsAsync([letter], ct))[submissionId];
        }

        var trace = await BuildTraceAsync(attempt, pages.Where(p => !p.IsRemoved).ToList(), flags, submission, ocrCallRows, gradingCalls, ct);
        var findingMap = await BuildFindingMapAsync(attempt, flags, ct);
        var creditHolds = await LoadCreditHoldsAsync(attempt, ct);

        return new WritingPaperAdminAttemptDetail(
            ToRow(attempt, pages.Count(p => !p.IsRemoved)),
            pages.Select(p => new WritingPaperAdminPage(
                p.Id, p.PageNo, p.ContentType, p.Bytes, p.Source, p.QualityState, p.QualityMessage,
                p.IsRemoved, p.FileDeleted, p.OcrState, p.OcrPrimaryText, p.OcrSecondaryText, p.OcrError, p.UploadedAt,
                flags.SecondReads.FirstOrDefault(r => r.PageId == p.Id)?.FinishReason,
                flags.SecondReads.FirstOrDefault(r => r.PageId == p.Id)?.Complete)).ToList(),
            attempt.TranscriptText,
            detailFlags,
            flags.CrossedOut.Select(ToAdminSpan).ToList(),
            Math.Round(ocrCallRows.Sum(c => c.CostUsd), 4),
            ocrCallRows.Count,
            attempt.OcrVersion,
            submission,
            gradingCalls,
            Math.Round(gradingCalls.Sum(c => c.CostUsd), 4),
            ocrCallRows,
            Math.Round(ocrCallRows.Sum(c => c.CostUsd) + gradingCalls.Sum(c => c.CostUsd), 4),
            Math.Round(ocrCallRows.Sum(c => c.CashUsd) + gradingCalls.Sum(c => c.CashUsd), 4),
            Math.Round(ocrCallRows.Where(c => c.IsSubscription).Sum(c => c.CostUsd) + gradingCalls.Where(c => c.IsSubscription).Sum(c => c.CostUsd), 4),
            flags.AdminConfirmed,
            Excluded: flags.Excluded.Select(ToAdminSpan).ToList(),
            Provenance: flags.Provenance
                .OrderBy(v => v.PageNo)
                .Select(v => new WritingPaperAdminProvenancePage(
                    v.PageId, v.PageNo, v.Kind, v.Readable, v.Issues, v.PrintedPageNumber,
                    v.Lines.Select(l => new WritingPaperAdminProvenanceLine(l.Text, l.Origin, l.Box, l.NewParagraph)).ToList()))
                .ToList(),
            SourceChecks: flags.SourceChecks.Select(c => new WritingPaperAdminSourceCheck(
                c.Mode, c.Verdict, c.Outcome, c.At, c.Model, c.Notes,
                c.Asked.Select(a => $"{a.Id} | page {a.Page} | {a.Kind} | {a.Text}").ToList(),
                c.NotHandwritten.Select(n => $"{n.Reason}: {n.Text}" + (n.Page is { } np ? $" (page {np})" : string.Empty)).ToList(),
                c.Missing.Select(m => (m.Page is { } mp ? $"page {mp}: " : string.Empty) + m.Text).ToList(),
                c.Items.Select(i => $"{i.Id}: {i.Status}" + (string.IsNullOrWhiteSpace(i.Seen) ? string.Empty : $" (seen \"{i.Seen}\")")).ToList(),
                c.RemovedAsPrinted)).ToList(),
            CandidateRounds: flags.CandidateRounds.Select(r => new WritingPaperAdminCandidateRound(
                r.Kind, r.At, r.ChangedWords, r.ChangedPercent, r.Outcome, r.Message)).ToList(),
            Trace: trace,
            FindingMap: findingMap,
            PageOrderNote: flags.PageOrderNote,
            CreditHolds: creditHolds);
    }

    /// <summary>Every credit hold tied to this attempt (its own reference, the letter's reference), shown by kind and never by raw reference.</summary>
    private async Task<List<WritingPaperAdminCreditHold>> LoadCreditHoldsAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        var references = await HoldReferencesAsync(attempt, ct);
        if (references.Count == 0) return [];
        var rows = await db.AiCreditReservations.AsNoTracking()
            .Where(r => r.UserId == attempt.UserId && references.Contains(r.BusinessReference))
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);
        return rows.Select(r => new WritingPaperAdminCreditHold(
            r.BusinessReference.StartsWith("writing-paper:", StringComparison.Ordinal) ? "paper"
                : r.BusinessReference.StartsWith("writing-v2:", StringComparison.Ordinal) ? "start"
                : r.BusinessReference.StartsWith("writing-grade:", StringComparison.Ordinal) ? "grade" : "other",
            r.State.ToString(), r.Units, r.BucketKind, r.CreatedAt, r.UpdatedAt)).ToList();
    }

    private async Task<List<string>> HoldReferencesAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        var references = new List<string> { WritingCreditReferences.Paper(attempt.Id) };
        if (!string.IsNullOrWhiteSpace(attempt.CreditReference)) references.Add(attempt.CreditReference);
        if (attempt.SubmissionId is { } submissionId)
        {
            var submissionReference = await db.WritingSubmissions.AsNoTracking()
                .Where(s => s.Id == submissionId).Select(s => s.CreditReference).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(submissionReference)) references.Add(submissionReference);
        }
        return references.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The reviewer-accountability trace of one letter (brief section 06, RC-05): every stage that can let text into a grade or
    /// stop a result, whether it ran, what it saw and what it decided, from the records each stage leaves (usage rows, flags,
    /// reviewer runs, audit rows). Read-only.
    /// </summary>
    private async Task<List<WritingPaperAdminTraceRow>> BuildTraceAsync(
        WritingPaperAttempt attempt, IReadOnlyList<WritingPaperPage> pages, WritingPaperService.FlagsDocument flags,
        WritingPaperAdminSubmissionSummary? submission, IReadOnlyList<WritingPaperAdminGradingCall> ocrCalls,
        IReadOnlyList<WritingPaperAdminGradingCall> gradingCalls, CancellationToken ct)
    {
        var rows = new List<WritingPaperAdminTraceRow>();
        void Add(string stage, string invoked, string? provider, string input, string decision, string detail, DateTimeOffset? at)
            => rows.Add(new WritingPaperAdminTraceRow(rows.Count + 1, stage, invoked, provider, input, decision, detail, at));

        Add("Upload", "yes", null, "page photos / PDF", $"{pages.Count} page(s)",
            attempt.SubmittedLate ? "Submitted as a late upload." : "Submitted in the upload window.", attempt.UploadCompletedAt);

        var read1 = ocrCalls.Where(c => c.FeatureCode == AiFeatureCodes.OcrWritingHandwriting).ToList();
        Add("Read 1 (handwriting OCR)", read1.Count > 0 || pages.Any(p => p.OcrPrimaryText is not null) ? "yes" : "no",
            read1.Select(c => $"{c.Provider} {c.Model}").FirstOrDefault(), "the page photo (whole page, printed text included)",
            $"{pages.Count(p => !string.IsNullOrWhiteSpace(p.OcrPrimaryText))} of {pages.Count} page(s) read",
            $"{read1.Count} call(s), {read1.Count(c => c.Outcome != "Success")} failed. Read 1 transcribes everything on the page; printed booklet text is removed after it.",
            read1.Select(c => (DateTimeOffset?)c.At).FirstOrDefault());

        var read2 = ocrCalls.Where(c => c.FeatureCode == AiFeatureCodes.OcrWritingVerifyRead).ToList();
        var printedSeen = flags.Provenance.Sum(v => v.Lines.Count(l => l.Origin == "printed"));
        Add("Read 2 (independent vision read)", read2.Count > 0 || flags.SecondReads.Count > 0 ? "yes" : "no",
            read2.Select(c => $"{c.Provider} {c.Model}").FirstOrDefault(), "the page photo",
            flags.SecondReads.Count == 0 ? "no record" : $"{flags.SecondReads.Count(r => r.Complete)} of {flags.SecondReads.Count} page(s) complete",
            flags.Provenance.Count > 0
                ? $"Labelled every line: {printedSeen} printed line(s) seen and kept out. Page kinds: {string.Join(", ", flags.Provenance.OrderBy(v => v.PageNo).Select(v => $"{v.PageNo}={v.Kind ?? "answer"}"))}."
                : "Plain-text read (from before 10 Nov 2026): no per-line origin.",
            read2.Select(c => (DateTimeOffset?)c.At).FirstOrDefault());

        var booklet = flags.Excluded.Where(e => e.Kind is WritingPaperConfidenceGate.KindBookletText or WritingPaperConfidenceGate.KindPrintedText).ToList();
        var excludedPages = flags.Excluded.Where(e => e.Kind == WritingPaperConfidenceGate.KindExcludedPage).ToList();
        Add("Printed-text filter", attempt.OcrVersion == WritingPaperConfidenceGate.OcrVersion ? "yes" : "no (older pipeline)", null,
            "both reads, with read 2's printed lines as evidence",
            booklet.Count == 0 ? "nothing removed" : $"{booklet.Count} line(s) removed",
            string.Join(" | ", booklet.Take(4).Select(b => $"p{b.Page}: {b.Text}"))
                + (excludedPages.Count > 0 ? $" Pages left out: {string.Join(", ", excludedPages.Select(e => e.Page))}." : string.Empty)
                + (flags.PageOrderNote is null ? string.Empty : " " + flags.PageOrderNote),
            null);

        Add("Confidence gate", attempt.OcrVersion is null ? "no" : "yes", null, "the two filtered reads",
            flags.Flags.Count == 0 ? "pass" : "did not pass",
            flags.Flags.Count == 0 ? "Both reads agreed on every clinical detail."
                : $"{flags.Flags.Count} flag(s): {string.Join(", ", flags.Flags.Select(f => f.Kind).Distinct())}; drift {flags.DriftPercent:0.#}%.",
            null);

        var machine = flags.SourceChecks.LastOrDefault(c => c.Mode == "machine");
        Add("Photo check (transcript vs photographs)", machine is null ? "no" : "yes", machine?.Model, "the page photos and the transcript",
            machine is null ? "not run" : $"{machine.Verdict} -> {machine.Outcome}",
            machine is null ? "Not run on this letter (before 10 Nov 2026, switched off, or a PDF-only upload)."
                : $"{machine.Asked.Count} point(s) asked, {machine.NotHandwritten.Count} not-handwriting, {machine.Missing.Count} missing. {machine.Notes}",
            machine?.At);

        var confirmations = flags.CandidateRounds.Where(r => r.Kind == "confirmation").ToList();
        Add("Candidate check", confirmations.Count == 0 ? "no" : "yes", null, "the transcript beside the candidate's photos",
            confirmations.Count == 0 ? "not needed" : confirmations[^1].Outcome,
            confirmations.Count == 0 ? string.Empty : $"{confirmations.Count} round(s); last change {confirmations[^1].ChangedPercent}% of words.",
            confirmations.LastOrDefault()?.At);

        var auditResource = attempt.Id.ToString("N");
        var audits = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ResourceType == "WritingPaperAttempt" && e.ResourceId == auditResource
                && (e.Action == "writing.paper.assessor_boundary_blocked" || e.Action == "writing.paper.feedback_gate_blocked"
                    || e.Action == "writing.paper.release_held_alert" || e.Action == "writing.paper.auto_approved"))
            .OrderBy(e => e.OccurredAt)
            .Select(e => new { e.Action, e.OccurredAt, e.Details })
            .ToListAsync(ct);
        var boundary = audits.LastOrDefault(a => a.Action == "writing.paper.assessor_boundary_blocked");
        Add("Assessor boundary (before grading)", attempt.OcrVersion == WritingPaperConfidenceGate.OcrVersion ? "yes" : "no", null, "the transcript handed to the grader",
            boundary is null ? "clean" : "blocked, sent to the candidate check",
            audits.Any(a => a.Action == "writing.paper.auto_approved") ? "This letter was assessed automatically after the gate did not pass (rule of 22 Oct 2026, replaced on 10 Nov 2026)." : string.Empty,
            boundary?.OccurredAt);

        var grade = gradingCalls.Where(c => c.Stage == "grade").ToList();
        Add("Grader", grade.Count > 0 ? "yes" : submission is null ? "no" : "no record", grade.Select(c => $"{c.Provider} {c.Model}").LastOrDefault(),
            "the transcript, the case notes and the paper note", grade.Count == 0 ? "not run" : grade[^1].Outcome,
            $"{grade.Count} call(s).", grade.Select(c => (DateTimeOffset?)c.At).LastOrDefault());

        var advisory = gradingCalls.Where(c => c.Stage == "advisory").ToList();
        string? reasons = null;
        if (attempt.SubmissionId is { } sid)
        {
            reasons = await db.WritingTutorReviewAssignments.AsNoTracking()
                .Where(a => a.SubmissionId == sid).Select(a => a.ReviewReason).FirstOrDefaultAsync(ct);
        }
        Add("Advisory checks (Jev)", advisory.Count > 0 ? "yes" : "no", advisory.Select(c => c.Provider).FirstOrDefault(), "the transcript only",
            string.IsNullOrWhiteSpace(reasons) ? "no flag" : "flagged (non-blocking)", string.IsNullOrWhiteSpace(reasons) ? string.Empty : $"Reasons: {reasons}.",
            advisory.Select(c => (DateTimeOffset?)c.At).FirstOrDefault());

        // Reviewer runs store the submission id in "N" form; older rows may carry the dashed form.
        var runKeyN = attempt.SubmissionId?.ToString("N") ?? "-";
        var runKeyD = attempt.SubmissionId?.ToString() ?? "-";
        var runs = await db.AiReviewerRuns.AsNoTracking()
            .Where(r => r.SubmissionId == runKeyN || r.SubmissionId == runKeyD)
            .OrderBy(r => r.StartedAt)
            .Select(r => new { r.ReviewerProvider, r.Status, r.Succeeded, r.ErrorClass, r.ScoreBefore, r.ScoreAfter, r.CompletedAt })
            .ToListAsync(ct);
        var lastRun = runs.LastOrDefault();
        Add("Secondary reviewer", runs.Count > 0 ? "yes" : submission is null ? "no" : "no record", lastRun?.ReviewerProvider,
            "the transcript, the case notes, the paper note and the grader's findings (no photo)",
            lastRun is null ? "not run" : lastRun.Status,
            lastRun is null ? string.Empty : $"{runs.Count} run(s); score {lastRun.ScoreBefore:0} -> {lastRun.ScoreAfter:0}{(lastRun.ErrorClass is null ? string.Empty : $"; error {lastRun.ErrorClass}")}.",
            lastRun?.CompletedAt);

        var feedbackBlocks = audits.Where(a => a.Action == "writing.paper.feedback_gate_blocked").ToList();
        Add("Feedback check (criticism of non-candidate text)", attempt.OcrVersion == WritingPaperConfidenceGate.OcrVersion ? "yes" : "no", null,
            "every published correction against the excluded spans and the booklet wording",
            feedbackBlocks.Count == 0 ? "clean" : $"blocked {feedbackBlocks.Count} time(s), graded again",
            flags.FeedbackGateBlocks > 0 ? $"{flags.FeedbackGateBlocks} fresh grade(s) asked for." : string.Empty,
            feedbackBlocks.LastOrDefault()?.OccurredAt);

        Add("Release", submission is null ? "no" : "yes", null, "the final grade and report",
            submission is null ? "not assessed yet" : submission.Status == WritingSubmissionStatuses.Graded ? "published" : $"held ({submission.Status})",
            submission is null ? string.Empty
                : $"Released from {submission.SubmittedAt + WritingGradeTimings.ResultReleaseWindow:yyyy-MM-dd HH:mm} UTC at the earliest; retries {submission.AutoRetryCount}{(submission.FailureCode is null ? string.Empty : $", last code {submission.FailureCode}")}.",
            submission?.SubmittedAt);
        return rows;
    }

    /// <summary>Each published correction's wording, located on the page it came from (RC-03); a correction quoting text that is not the candidate's is "excluded".</summary>
    private async Task<List<WritingPaperAdminFindingMap>> BuildFindingMapAsync(WritingPaperAttempt attempt, WritingPaperService.FlagsDocument flags, CancellationToken ct)
    {
        if (attempt.SubmissionId is not { } submissionId) return [];
        var errors = await (from e in db.WritingAssessmentErrors.AsNoTracking()
                            join r in db.WritingAssessmentReportsV11.AsNoTracking() on e.ReportId equals r.Id
                            where r.SubmissionId == submissionId
                            select new { e.PrimaryCriterionCode, e.Severity, e.CandidateWording })
            .ToListAsync(ct);
        var lines = flags.Provenance
            .SelectMany(v => v.Lines.Select(l => (v.PageNo, Line: l, Norm: WritingPaperBookletFilter.Norm(l.Text))))
            .Where(x => x.Norm.Length > 0)
            .ToList();
        var transcript = WritingPaperBookletFilter.Norm(attempt.TranscriptText);
        var excluded = flags.Excluded.Select(e => WritingPaperBookletFilter.Norm(e.Text)).Where(n => n.Length > 0).ToList();

        var result = new List<WritingPaperAdminFindingMap>();
        foreach (var e in errors.Where(x => !string.IsNullOrWhiteSpace(x.CandidateWording)).Take(80))
        {
            var wording = e.CandidateWording!.Trim();
            var norm = WritingPaperBookletFilter.Norm(wording);
            if (norm.Length == 0) continue;
            var probe = norm.Length > 40 ? norm[..40] : norm;
            var hit = lines.FirstOrDefault(x => x.Norm.Contains(probe, StringComparison.Ordinal) || (x.Norm.Length >= 12 && norm.Contains(x.Norm, StringComparison.Ordinal)));
            // A letter graded before 10 Nov 2026 may still carry booklet text in its transcript: booklet wording the second read
            // did not see as handwriting is never the candidate's, even when it is in the transcript.
            var cites = WritingPaperFeedbackGate.CitesNonCandidateText(wording, excluded, attempt.TranscriptText)
                || (WritingPaperBookletFilter.ContainsBookletText(wording) && hit.Line?.Origin != "handwritten");
            string origin;
            if (cites) origin = "excluded";
            else if (hit.Line is not null) origin = hit.Line.Origin;
            else if (transcript.Contains(probe, StringComparison.Ordinal)) origin = "transcript";
            else origin = "not_found";
            result.Add(new WritingPaperAdminFindingMap(
                e.PrimaryCriterionCode, e.Severity, wording.Length > 300 ? wording[..300] : wording,
                hit.Line is null ? null : hit.PageNo, origin, hit.Line?.Box, !cites && origin != "printed"));
        }
        return result;
    }

    /// <summary>
    /// P0-07: every graded paper letter whose assessed text, or whose published feedback, holds printed booklet wording. Read-only;
    /// the fix is Read again and regrade (or Correct and regrade) on each affected letter.
    /// </summary>
    public async Task<WritingPaperBookletAuditResponse> BookletAuditAsync(CancellationToken ct)
    {
        var attempts = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.SubmissionId != null)
            .OrderByDescending(a => a.CreatedAt)
            .Take(2000)
            .Select(a => new { a.Id, a.SubmissionId, a.UserId, a.UploadCompletedAt, a.Status, a.VerificationState, a.TranscriptText })
            .ToListAsync(ct);
        var submissionIds = attempts.Select(a => a.SubmissionId!.Value).ToList();
        var feedback = await (from e in db.WritingAssessmentErrors.AsNoTracking()
                              join r in db.WritingAssessmentReportsV11.AsNoTracking() on e.ReportId equals r.Id
                              where submissionIds.Contains(r.SubmissionId)
                              select new { r.SubmissionId, e.CandidateWording, e.WhyItMatters, e.Correction })
            .ToListAsync(ct);
        var regradedIds = (await db.AuditEvents.AsNoTracking()
                .Where(e => e.ResourceType == "WritingPaperAttempt"
                    && (e.Action == "writing.paper.reread_regraded" || e.Action == "writing.paper.corrected_regraded" || e.Action == "writing.paper.self_corrected_regraded")
                    && e.OccurredAt >= new DateTimeOffset(2026, 11, 10, 0, 0, 0, TimeSpan.Zero))
                .Select(e => e.ResourceId)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var rows = new List<WritingPaperBookletAuditRow>();
        foreach (var a in attempts)
        {
            var transcriptLines = (a.TranscriptText ?? string.Empty).Replace("\r\n", "\n").Split('\n')
                .Where(l => WritingPaperBookletFilter.FamilyOf(l) is not null)
                .Select(l => l.Trim())
                .Distinct()
                .Take(10)
                .ToList();
            var feedbackLines = feedback
                .Where(f => f.SubmissionId == a.SubmissionId
                    && (WritingPaperBookletFilter.ContainsBookletText(f.CandidateWording)
                        || WritingPaperBookletFilter.ContainsBookletText(f.WhyItMatters)
                        || WritingPaperBookletFilter.ContainsBookletText(f.Correction)))
                .Select(f => (f.CandidateWording ?? f.Correction ?? string.Empty).Trim())
                .Distinct()
                .Take(10)
                .ToList();
            if (transcriptLines.Count == 0 && feedbackLines.Count == 0) continue;
            rows.Add(new WritingPaperBookletAuditRow(
                a.Id, a.SubmissionId, a.UserId.Length > 8 ? a.UserId[..8] : a.UserId, a.UploadCompletedAt, a.Status, a.VerificationState,
                transcriptLines, feedbackLines, regradedIds.Contains(a.Id.ToString("N"))));
        }
        return new WritingPaperBookletAuditResponse(attempts.Count, rows.Count, rows);
    }

    private sealed record LetterRef(Guid SubmissionId, string UserId, string LetterContent, DateTimeOffset SubmittedAt);

    private static WritingPaperAdminGradingCall ToCall(AiUsageRecord r, string stage, string link)
    {
        // Priced by the same model-aware ledger as the cost report: a Haiku call is not billed at Opus rates, and a
        // subscription route is an API-equivalent estimate (CostUsd) with zero cash (CashUsd).
        var priced = AiUsageGroup.OfRecord(r);
        return new(r.CreatedAt, r.FeatureCode, r.ProviderId, r.Model, r.Outcome.ToString(), r.ErrorCode,
            priced.PricedUsd, r.PromptTokens, r.CompletionTokens, r.LatencyMs, r.RetryCount, r.AttemptNumber,
            r.PromptTemplateId, stage, link, priced.IncrementalApiUsd, priced.IsSubscription);
    }

    private static string StageOf(string featureCode) => featureCode switch
    {
        AiFeatureCodes.WritingGrade => "grade",
        AiFeatureCodes.WritingGradeReview => "review",
        AiFeatureCodes.WritingCanonDetectV1 => "canon",
        _ => "advisory",
    };

    /// <summary>The key TypeSafe Jev stamps on its letter-level operations (<c>JevWritingPilot.ComputeLetterKey</c>): a digest of the letter text.</summary>
    private static string LetterDigest(string letterText)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(letterText)))[..32];

    /// <summary>
    /// Every recorded AI call a letter's grading generated, per submission. A row is tied to the letter in this order:
    /// <list type="number">
    /// <item><b>exact</b>: its AI operation carries the submission id (grade, reviewer attempts that opened an operation);</item>
    /// <item><b>exact</b>: its AI operation carries the digest of this letter's own text for this learner (Jev guard, criteria, outcome);</item>
    /// <item><b>window</b>: it carries no operation link at all (canon detection, Jev verify/findings, reviewer attempts that
    /// failed before an operation existed), so it is matched by learner inside the letter's processing window: from the
    /// submission until 30 minutes after the last exactly-linked call, never past the learner's next submission. Rows an
    /// operation already ties to another resource are never taken.</item>
    /// </list>
    /// Only the feature codes of a Writing grade run are considered, so unrelated usage by the learner is never counted.
    /// </summary>
    private async Task<Dictionary<Guid, List<WritingPaperAdminGradingCall>>> LoadLetterAiCallsAsync(
        IReadOnlyList<LetterRef> letters, CancellationToken ct)
    {
        var result = letters.ToDictionary(l => l.SubmissionId, _ => new List<WritingPaperAdminGradingCall>());
        if (letters.Count == 0) return result;

        var keys = letters.Select(l => l.SubmissionId.ToString("N")).ToList();
        var digests = letters.Select(l => LetterDigest(l.LetterContent)).Distinct().ToList();
        var users = letters.Select(l => l.UserId).Distinct().ToList();
        var seen = new HashSet<string>();
        var lastExact = letters.ToDictionary(l => l.SubmissionId, l => l.SubmittedAt);

        var linked = await (from r in db.AiUsageRecords.AsNoTracking()
                            join o in db.AiOperations.AsNoTracking() on r.OperationId equals o.Id
                            where WritingGradeFeatureCodes.Contains(r.FeatureCode) && o.ResourceId != null
                                && (keys.Contains(o.ResourceId) || (o.ResourceType == "writing_letter" && digests.Contains(o.ResourceId)))
                            select new { Row = r, o.ResourceId })
            .ToListAsync(ct);
        foreach (var hit in linked.OrderBy(h => h.Row.CreatedAt))
        {
            var letter = letters.FirstOrDefault(l => l.SubmissionId.ToString("N") == hit.ResourceId)
                ?? letters.Where(l => l.UserId == hit.Row.UserId && LetterDigest(l.LetterContent) == hit.ResourceId && l.SubmittedAt <= hit.Row.CreatedAt.AddMinutes(1))
                    .OrderByDescending(l => l.SubmittedAt).FirstOrDefault();
            if (letter is null || !seen.Add(hit.Row.Id)) continue;
            result[letter.SubmissionId].Add(ToCall(hit.Row, StageOf(hit.Row.FeatureCode), "exact"));
            if (hit.Row.CreatedAt > lastExact[letter.SubmissionId]) lastExact[letter.SubmissionId] = hit.Row.CreatedAt;
        }

        var earliest = letters.Min(l => l.SubmittedAt).AddSeconds(-5);
        var loose = await (from r in db.AiUsageRecords.AsNoTracking()
                           join o in db.AiOperations.AsNoTracking() on r.OperationId equals o.Id into ops
                           from o in ops.DefaultIfEmpty()
                           where r.UserId != null && users.Contains(r.UserId) && WritingGradeFeatureCodes.Contains(r.FeatureCode)
                               && r.CreatedAt >= earliest && (o == null || o.ResourceId == null)
                           select r)
            .ToListAsync(ct);
        if (loose.Count > 0)
        {
            var submissions = await db.WritingSubmissions.AsNoTracking()
                .Where(s => users.Contains(s.UserId) && s.SubmittedAt >= earliest)
                .Select(s => new { s.UserId, s.SubmittedAt })
                .ToListAsync(ct);
            var windows = letters.Select(l =>
            {
                var next = submissions.Where(s => s.UserId == l.UserId && s.SubmittedAt > l.SubmittedAt).Select(s => (DateTimeOffset?)s.SubmittedAt).Min();
                var end = lastExact[l.SubmissionId].AddMinutes(30);
                return (Letter: l, Start: l.SubmittedAt.AddSeconds(-5), End: next is { } n && n < end ? n : end);
            }).ToList();
            foreach (var r in loose.OrderBy(r => r.CreatedAt))
            {
                var window = windows.Where(w => w.Letter.UserId == r.UserId && r.CreatedAt >= w.Start && r.CreatedAt < w.End)
                    .OrderByDescending(w => w.Start).FirstOrDefault();
                if (window.Letter is null || !seen.Add(r.Id)) continue;
                result[window.Letter.SubmissionId].Add(ToCall(r, StageOf(r.FeatureCode), "window"));
            }
        }

        foreach (var list in result.Values) list.Sort((a, b) => a.At.CompareTo(b.At));
        return result;
    }

    private static WritingPaperAdminSpan ToAdminSpan(PaperSpan s) => new(s.Page, s.Kind, s.Text, s.Reason);

    /// <summary>Copies what the downstream pipeline decided (credit reference, report/reviewer versions) onto the attempt record.</summary>
    private async Task SyncDownstreamAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        if (attempt.SubmissionId is not { } submissionId) return;
        var changed = false;

        if (string.IsNullOrWhiteSpace(attempt.CreditReference))
        {
            var reference = await db.WritingSubmissions.AsNoTracking()
                .Where(s => s.Id == submissionId).Select(s => s.CreditReference).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(reference)) { attempt.CreditReference = reference; changed = true; }
        }
        if (string.IsNullOrWhiteSpace(attempt.GradingVersion))
        {
            var report = await db.WritingAssessmentReportsV11.AsNoTracking()
                .Where(r => r.SubmissionId == submissionId)
                .OrderByDescending(r => r.Id)
                .Select(r => new { r.RulePackVersion, r.ModelVersion })
                .FirstOrDefaultAsync(ct);
            if (report is not null && !string.IsNullOrWhiteSpace(report.RulePackVersion))
            {
                attempt.GradingVersion = Truncate($"{report.RulePackVersion}", 64);
                changed = true;
            }
        }
        if (string.IsNullOrWhiteSpace(attempt.ReviewerVersion))
        {
            var key = submissionId.ToString();
            var reviewer = await db.AiReviewerRuns.AsNoTracking()
                .Where(r => r.SubmissionId == key || r.SubmissionId == submissionId.ToString("N"))
                .OrderByDescending(r => r.CompletedAt)
                .Select(r => r.ReviewerProvider)
                .FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(reviewer)) { attempt.ReviewerVersion = Truncate(reviewer, 64); changed = true; }
        }
        if (changed)
        {
            attempt.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
    }

    // Actions (every one is audited)

    public async Task<WritingPaperAdminAttemptDetail> ApproveAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "approve", WritingPaperStatuses.Held, WritingPaperStatuses.Unable, WritingPaperStatuses.Delayed, WritingPaperStatuses.NeedsConfirmation,
            WritingPaperStatuses.AwaitingWordReview);
        if (string.IsNullOrWhiteSpace(attempt.TranscriptText))
        {
            throw ApiException.Validation("writing_paper_no_transcript", "There is no transcript to approve. Correct the transcript instead.");
        }
        attempt.AdminHold = false;
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        flags.AdminConfirmed = true;
        // An admin approving the letter as read closes any open word-review task: it is no longer waiting on the owner.
        WritingPaperService.ResetReviewState(flags, clock.GetUtcNow());
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        Audit(adminId, "writing.paper.approved", attempt, new { reason, transcriptLength = attempt.TranscriptText.Length });
        await processing.StartAssessmentAsync(attempt, attempt.TranscriptText, WritingPaperVerification.Approved, ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<WritingPaperAdminAttemptDetail> CorrectAsync(
        Guid attemptId, string adminId, string transcriptText, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(transcriptText))
        {
            throw ApiException.Validation("writing_paper_empty_transcript", "The corrected transcript cannot be empty.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.Validation("writing_paper_reason_required", "A reason is required to correct a transcript.");
        }
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "correct", WritingPaperStatuses.Held, WritingPaperStatuses.Unable, WritingPaperStatuses.Delayed, WritingPaperStatuses.NeedsConfirmation);
        var before = attempt.TranscriptText;
        var corrected = transcriptText.Replace("\r\n", "\n").Trim();
        attempt.AdminHold = false;
        // Before/after text is kept in the audit row: the correction is evidence checked against the original pages.
        Audit(adminId, "writing.paper.corrected", attempt, new { reason, before, after = corrected });
        await processing.StartAssessmentAsync(attempt, corrected, WritingPaperVerification.Corrected, ct);
        return await GetDetailAsync(attemptId, ct);
    }

    /// <summary>
    /// The audited correction after the fact (Paper-Based has no admin step BEFORE grading; owner directive 2026-10-22).
    /// A submission has one grade and one report, so the regrade replaces them in place: same submission, same credit
    /// reference (no second charge), and the previous text and result stay in the audit row. Everything is one SaveChanges,
    /// and the grading sweep picks the letter up as due.
    /// </summary>
    public async Task<WritingPaperAdminAttemptDetail> CorrectAndRegradeAsync(
        Guid attemptId, string adminId, string transcriptText, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(transcriptText))
        {
            throw ApiException.Validation("writing_paper_empty_transcript", "The corrected transcript cannot be empty.");
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.Validation("writing_paper_reason_required", "A reason is required to correct a transcript.");
        }
        var attempt = await LoadAsync(attemptId, ct);
        var submission = await LoadFinishedSubmissionAsync(attempt, ct);
        await ReplaceResultAsync(
            attempt, submission, adminId, "writing.paper.corrected_regraded", reason,
            transcriptText.Replace("\r\n", "\n").Trim(), WritingPaperVerification.Corrected, ct);
        return await GetDetailAsync(attemptId, ct);
    }

    /// <summary>
    /// Asks the sweep to read a finished letter's pages again with the current second read and then replace its result. Nobody
    /// checks the transcript, so unlike <see cref="CorrectAndRegradeAsync"/> the grader is told what the two reads really did.
    /// The current result stays until the new one replaces it; a due <see cref="WritingPaperAttempt.NextProcessAt"/> on a
    /// Completed (or still Assessing) attempt is the request (nothing else sets one).
    /// </summary>
    public async Task<WritingPaperAdminAttemptDetail> RequestRereadAsync(Guid attemptId, string adminId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.Validation("writing_paper_reason_required", "A reason is required to read a letter again.");
        }
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "read again", WritingPaperStatuses.Assessing, WritingPaperStatuses.Completed);
        await LoadFinishedSubmissionAsync(attempt, ct);
        var settings = await settingsService.GetAsync(ct);
        if (!settings.SecondReadEnabled || !await vision.IsConfiguredAsync(ct))
        {
            throw ApiException.Conflict("writing_paper_second_read_unavailable", "The second read is off or not configured, so the pages cannot be read again.");
        }
        var now = clock.GetUtcNow();
        attempt.ProcessAttempts = 0;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = now;
        attempt.LastErrorCode = null;
        attempt.UpdatedAt = now;
        Audit(adminId, "writing.paper.reread_requested", attempt, new { reason, previousFlags = attempt.OcrFlagsJson });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<IReadOnlyList<Guid>> DueRereadIdsAsync(int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var leaseCutoff = now - TimeSpan.FromMinutes(Tunables.WritingPaperClaimLeaseMinutes.Value);
        return await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => (a.Status == WritingPaperStatuses.Assessing || a.Status == WritingPaperStatuses.Completed)
                && !a.AdminHold
                && a.NextProcessAt != null && a.NextProcessAt <= now
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .OrderBy(a => a.NextProcessAt)
            .Select(a => a.Id)
            .Take(Math.Max(1, take))
            .ToListAsync(ct);
    }

    public async Task RereadAndRegradeAsync(Guid attemptId, CancellationToken ct)
    {
        var claimedAt = clock.GetUtcNow();
        var leaseCutoff = claimedAt - TimeSpan.FromMinutes(Tunables.WritingPaperClaimLeaseMinutes.Value);
        var claimed = await db.WritingPaperAttempts
            .Where(a => a.Id == attemptId
                && (a.Status == WritingPaperStatuses.Assessing || a.Status == WritingPaperStatuses.Completed)
                && !a.AdminHold
                && a.NextProcessAt != null && a.NextProcessAt <= claimedAt
                && (a.ProcessingClaimedAt == null || a.ProcessingClaimedAt < leaseCutoff))
            .ExecuteUpdateAsync(set => set
                .SetProperty(a => a.ProcessingClaimedAt, claimedAt)
                .SetProperty(a => a.ProcessAttempts, a => a.ProcessAttempts + 1), ct);
        if (claimed == 0) return;

        var attempt = await LoadAsync(attemptId, ct);
        await db.Entry(attempt).ReloadAsync(ct);
        var attemptsSoFar = attempt.ProcessAttempts;
        try
        {
            await RereadClaimedAsync(attempt, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            await db.WritingPaperAttempts.Where(a => a.Id == attemptId)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.ProcessingClaimedAt, (DateTimeOffset?)null), CancellationToken.None);
            throw;
        }
        catch (ApiException ex) when (ex.StatusCode is >= 400 and < 500)
        {
            logger.LogWarning(ex, "Paper attempt {AttemptId} cannot be read again ({Code}); its result stands.", attemptId, ex.ErrorCode);
            await EndRereadAsync(attemptId, ex.ErrorCode, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Reading paper attempt {AttemptId} again failed (try {Attempt}); its result stands.", attemptId, attemptsSoFar);
            // Computed in double so a high admin attempt cap can never overflow into a negative (immediate) retry.
            var delaySeconds = (int)Math.Min(
                Tunables.WritingPaperRetryCapSeconds.Value,
                Tunables.WritingPaperRetryBaseSeconds.Value * Math.Pow(2, Math.Max(0, attemptsSoFar - 1)));
            await EndRereadAsync(
                attemptId,
                "reread_failed",
                attemptsSoFar >= Tunables.WritingPaperMaxProcessAttempts.Value ? null : clock.GetUtcNow().AddSeconds(delaySeconds));
        }
    }

    private async Task RereadClaimedAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        var submission = await LoadFinishedSubmissionAsync(attempt, ct);

        var settings = await settingsService.GetAsync(ct);
        var pages = await db.WritingPaperPages
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);
        var evidence = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);

        // Read 1 is not repeated: the gate decides again which read each page is marked on. Read 2 reads images only, as on the first run.
        foreach (var page in pages.Where(p => p.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            if (page.FileDeleted || !await storage.ExistsAsync(page.StorageKey, ct))
            {
                throw ApiException.Conflict("writing_paper_page_missing", "A page of this letter is no longer stored.");
            }

            byte[] bytes;
            await using (var stream = await storage.OpenReadAsync(page.StorageKey, ct))
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
            }

            // Heartbeat: a long second read can outlast the claim lease.
            attempt.ProcessingClaimedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);

            var read = await vision.ReadPageAsync(attempt.UserId, attempt.Id, page.PageNo, bytes, page.ContentType, ct)
                ?? throw new InvalidOperationException("The second read returned nothing.");
            page.OcrSecondaryText = read.Text;
            WritingPaperProcessingService.RecordSecondRead(evidence, page, read, clock.GetUtcNow());
        }

        var reads = WritingPaperProcessingService.BuildReads(pages, evidence, out var orderNote);
        var gate = WritingPaperConfidenceGate.Evaluate(
            reads, WritingPaperProcessingService.GateOptions(true, settings.DriftThresholdPercent, reads));
        if (gate.BlankPages.Count > 0 || string.IsNullOrWhiteSpace(gate.Transcript))
        {
            throw ApiException.Conflict("writing_paper_reread_blank", "The reads left a page or the letter blank, so the result stands.");
        }

        WritingPaperProcessingService.StoreGate(evidence, gate, true, orderNote);
        attempt.OcrFlagsJson = JsonSerializer.Serialize(evidence);
        attempt.OcrVersion = WritingPaperConfidenceGate.OcrVersion;
        await db.SaveChangesAsync(ct);

        // The same photo check as a new letter: a result is never replaced on text the photographs do not confirm.
        var verified = await processing.VerifyTranscriptAsync(attempt, pages, gate, ct);
        if (verified.Unavailable)
        {
            throw new InvalidOperationException("The photo check could not run; the read-again request is retried.");
        }
        if (!verified.Verified)
        {
            Audit("paper-reread", "writing.paper.reread_unconfirmed", attempt, new { concerns = verified.Concerns, transcript = verified.Transcript });
            await db.SaveChangesAsync(ct);
            throw ApiException.Conflict("writing_paper_reread_unconfirmed",
                "The photo check could not confirm the new transcript, so the result stands. Correct and regrade it after checking the pages.");
        }

        attempt.NextProcessAt = null;
        attempt.ProcessingClaimedAt = null;
        attempt.LastErrorCode = null;
        await ReplaceResultAsync(
            attempt, submission, "paper-reread", "writing.paper.reread_regraded", "Pages read again on an admin request.",
            verified.Transcript, verified.Verification, ct);
    }

    /// <summary>Ends or re-schedules a read-again run without touching the result. Cleared first: a failed save must not be saved again here.</summary>
    private async Task EndRereadAsync(Guid attemptId, string code, DateTimeOffset? retryAt)
    {
        db.ChangeTracker.Clear();
        var failedCode = Truncate(code, 64);
        var now = clock.GetUtcNow();
        await db.WritingPaperAttempts.Where(a => a.Id == attemptId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(a => a.NextProcessAt, retryAt)
                .SetProperty(a => a.ProcessingClaimedAt, (DateTimeOffset?)null)
                .SetProperty(a => a.LastErrorCode, failedCode)
                .SetProperty(a => a.UpdatedAt, now), CancellationToken.None);
    }

    /// <summary>The letter's submission when it can be replaced: a run in flight would write its grade for the old text, and a person's marking is never discarded by a new machine grade.</summary>
    private async Task<WritingSubmission> LoadFinishedSubmissionAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        if (attempt.SubmissionId is not { } submissionId)
        {
            throw ApiException.Conflict("writing_paper_not_assessed", "This attempt has not gone to assessment yet. Use Correct transcript instead.");
        }
        var submission = await db.WritingSubmissions.FirstOrDefaultAsync(s => s.Id == submissionId, ct)
            ?? throw ApiException.NotFound("writing_submission_not_found", "Submission was not found.");

        if (submission.Status is not (WritingSubmissionStatuses.Graded or WritingSubmissionStatuses.Failed))
        {
            throw ApiException.Conflict("writing_paper_assessment_running", "This letter is being assessed right now. Correct it when that run has finished.");
        }
        if (await db.WritingTutorReviews.AnyAsync(r => r.SubmissionId == submissionId && r.Status == "submitted", ct)
            || await db.WritingModerations.AnyAsync(m => m.SubmissionId == submissionId && m.Status == "finalized", ct)
            || await db.WritingScoreAppeals.AnyAsync(a => a.SubmissionId == submissionId, ct))
        {
            throw ApiException.Conflict("writing_paper_human_marked", "A tutor has reviewed this letter or the candidate has appealed it, so it cannot be regraded.");
        }
        return submission;
    }

    private async Task ReplaceResultAsync(
        WritingPaperAttempt attempt, WritingSubmission submission, string actorId, string auditAction, string reason,
        string transcript, string verification, CancellationToken ct)
    {
        var submissionId = submission.Id;
        var grades = await db.WritingGrades.Where(g => g.SubmissionId == submissionId).ToListAsync(ct);
        var report = await db.WritingAssessmentReportsV11.FirstOrDefaultAsync(r => r.SubmissionId == submissionId, ct);
        var violations = await db.WritingCanonViolations.Where(v => v.SubmissionId == submissionId).ToListAsync(ct);

        var before = submission.LetterContent;
        Audit(actorId, auditAction, attempt, new
        {
            reason,
            submissionId,
            transcriptChanged = !string.Equals(before, transcript, StringComparison.Ordinal),
            before,
            after = transcript,
            previousVerification = attempt.VerificationState,
            newVerification = verification,
            previousScaledScore = report?.EstimatedPracticeScore,
            previousGrades = grades.Select(g => new
            {
                g.RawTotal, g.C1Purpose, g.C2Content, g.C3Conciseness, g.C4Genre, g.C5Organisation, g.C6Language,
                g.BandLabel, g.ModelUsed, g.GradedAt, g.PerCriterionFeedbackJson, g.TopThreePrioritiesJson,
            }),
        });

        await WithdrawLetterEvidenceAsync(attempt.UserId, report?.Id, violations, ct);
        db.WritingGrades.RemoveRange(grades);
        if (report is not null) db.WritingAssessmentReportsV11.Remove(report);
        db.WritingCanonViolations.RemoveRange(violations);

        var now = clock.GetUtcNow();
        submission.LetterContent = transcript;
        submission.LetterContentHash = WritingSubmissionEvaluationPipeline.ComputeHash(transcript);
        submission.WordCount = WritingSubmissionEvaluationPipeline.CountWords(transcript);
        // The stored provider result is the old text's grade: left in place, the next run would resume from it.
        submission.ProviderResultJson = null;
        submission.ReuseKeyHash = null;
        submission.Status = WritingSubmissionStatuses.Queued;
        submission.ClaimedAt = null;
        submission.ClaimOwner = null;
        submission.AutoRetryCount = 0;
        submission.NextAutoRetryAt = now;
        submission.LastFailureAt = null;
        submission.FailureCode = null;
        submission.FailureRetryable = null;

        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        flags.NotifyLearnerOnGrade = true;
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.Status = WritingPaperStatuses.Assessing;
        attempt.TranscriptText = transcript;
        attempt.VerificationState = verification;
        attempt.AdminHold = false;
        attempt.GradingVersion = null;
        attempt.ReviewerVersion = null;
        attempt.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        await OetLearner.Api.Services.Performance.LearnerEvidenceFreshness.ExpireAsync(db, attempt.UserId, ct);
    }

    /// <summary>Takes back what the replaced result fed into the learner's error record and mistake counts, so a misread never keeps counting as the learner's own mistake. Stages only.</summary>
    /// <summary>Stages the removal of what one report fed into the learner's Error DNA, so a replaced result is not counted twice.</summary>
    internal static async Task WithdrawErrorDnaAsync(LearnerDbContext db, string userId, Guid reportId, CancellationToken ct)
    {
        var sourceId = reportId.ToString();
        var occurrences = await db.ErrorDnaOccurrences
            .Where(o => o.UserId == userId && o.SourceKind == "writing_grade" && o.SourceId == sourceId)
            .ToListAsync(ct);
        var keys = occurrences.Select(o => o.PatternKey).Distinct().ToList();
        var entries = await db.ErrorDnaEntries.Where(e => e.UserId == userId && keys.Contains(e.PatternKey)).ToListAsync(ct);
        foreach (var entry in entries)
        {
            entry.EvidenceCount -= occurrences.Count(o => o.PatternKey == entry.PatternKey);
            if (entry.EvidenceCount <= 0) db.ErrorDnaEntries.Remove(entry);
        }
        db.ErrorDnaOccurrences.RemoveRange(occurrences);
    }

    private async Task WithdrawLetterEvidenceAsync(
        string userId, Guid? reportId, IReadOnlyList<WritingCanonViolation> violations, CancellationToken ct)
    {
        if (reportId is { } id) await WithdrawErrorDnaAsync(db, userId, id, ct);

        var byRule = violations.GroupBy(v => v.RuleId).ToDictionary(g => g.Key, g => g.Count());
        if (byRule.Count == 0) return;
        var ruleIds = byRule.Keys.ToList();
        var mistakes = await db.WritingCommonMistakes.AsNoTracking()
            .Where(m => m.CanonRuleId != null && ruleIds.Contains(m.CanonRuleId))
            .Select(m => new { m.Id, m.CanonRuleId })
            .ToListAsync(ct);
        var mistakeIds = mistakes.Select(m => m.Id).ToList();
        var stats = await db.WritingLearnerMistakeStats.Where(s => s.UserId == userId && mistakeIds.Contains(s.MistakeId)).ToListAsync(ct);
        foreach (var stat in stats)
        {
            stat.OccurrenceCount -= byRule.GetValueOrDefault(mistakes.First(m => m.Id == stat.MistakeId).CanonRuleId!);
            if (stat.OccurrenceCount <= 0) db.WritingLearnerMistakeStats.Remove(stat);
        }
    }

    public async Task<WritingPaperAdminAttemptDetail> RequestReuploadAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "request a re-upload for", WritingPaperStatuses.Held, WritingPaperStatuses.Unable, WritingPaperStatuses.NeedsConfirmation,
            WritingPaperStatuses.Delayed, WritingPaperStatuses.Checking, WritingPaperStatuses.ReadingHandwriting, WritingPaperStatuses.AwaitingWordReview);
        var reuploadFlags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        WritingPaperService.ResetReviewState(reuploadFlags, clock.GetUtcNow());
        attempt.OcrFlagsJson = JsonSerializer.Serialize(reuploadFlags);
        attempt.Status = WritingPaperStatuses.NeedsReupload;
        attempt.StatusReason = ReuploadMessage;
        attempt.VerificationState = WritingPaperVerification.None;
        attempt.AdminHold = false;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = clock.GetUtcNow();
        Audit(adminId, "writing.paper.reupload_requested", attempt, new { reason });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<WritingPaperAdminAttemptDetail> HoldAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        attempt.AdminHold = true;
        attempt.UpdatedAt = clock.GetUtcNow();
        Audit(adminId, "writing.paper.admin_hold", attempt, new { reason });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<WritingPaperAdminAttemptDetail> ReleaseAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        attempt.AdminHold = false;
        // A due NextProcessAt on an Assessing or Completed attempt is a read-again request, so releasing one must not set it.
        if (attempt.Status is not (WritingPaperStatuses.Assessing or WritingPaperStatuses.Completed)) attempt.NextProcessAt = clock.GetUtcNow();
        attempt.UpdatedAt = clock.GetUtcNow();
        Audit(adminId, "writing.paper.admin_release", attempt, new { reason });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<WritingPaperAdminAttemptDetail> RequeueAsync(Guid attemptId, string adminId, string? reason, bool keepPagesAlreadyRead, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "requeue", WritingPaperStatuses.Held, WritingPaperStatuses.Unable, WritingPaperStatuses.Delayed, WritingPaperStatuses.NeedsConfirmation,
            WritingPaperStatuses.Checking, WritingPaperStatuses.ReadingHandwriting, WritingPaperStatuses.AwaitingWordReview);
        var previousFlagsJson = attempt.OcrFlagsJson;
        var requeueFlags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        WritingPaperService.ResetReviewState(requeueFlags, clock.GetUtcNow());
        attempt.OcrFlagsJson = JsonSerializer.Serialize(requeueFlags);
        var pages = await db.WritingPaperPages.Where(p => p.AttemptId == attempt.Id && !p.IsRemoved).ToListAsync(ct);
        var pagesKept = 0;
        foreach (var page in pages.Where(p => !p.FileDeleted))
        {
            // Opt-in: a page that already has a stored handwriting read keeps it (it was paid for) and is not read again.
            if (keepPagesAlreadyRead && !string.IsNullOrWhiteSpace(page.OcrPrimaryText))
            {
                pagesKept++;
                continue;
            }
            // Read the pages again (the earlier reads stay in the audit row below, never silently discarded).
            page.OcrState = "pending";
            page.OcrError = null;
        }
        attempt.Status = WritingPaperStatuses.Checking;
        attempt.VerificationState = WritingPaperVerification.None;
        attempt.StatusReason = null;
        attempt.ProcessAttempts = 0;
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = clock.GetUtcNow();
        attempt.AdminHold = false;
        attempt.UpdatedAt = clock.GetUtcNow();
        Audit(adminId, "writing.paper.requeued", attempt, new { reason, previousFlags = previousFlagsJson, keepPagesAlreadyRead, pagesKept });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    // Stalled or failed assessment (15 Dec 2026 incident)

    private static readonly string[] CloseableStatuses =
    [
        WritingPaperStatuses.Assessing, WritingPaperStatuses.AssessmentFailed, WritingPaperStatuses.Unable, WritingPaperStatuses.Delayed,
        WritingPaperStatuses.Held, WritingPaperStatuses.NeedsReupload, WritingPaperStatuses.NeedsConfirmation,
        WritingPaperStatuses.AwaitingWordReview, WritingPaperStatuses.Checking, WritingPaperStatuses.ReadingHandwriting,
    ];

    public async Task<WritingPaperAdminAttemptDetail> RetryGradingAsync(Guid attemptId, string adminId, string? reason, CancellationToken ct)
    {
        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "retry the assessment of", WritingPaperStatuses.Assessing, WritingPaperStatuses.AssessmentFailed);
        if (attempt.SubmissionId is not { } submissionId)
        {
            throw ApiException.Conflict("writing_paper_not_assessed", "This attempt has not gone to assessment yet. Use Requeue instead.");
        }
        var submission = await db.WritingSubmissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == submissionId, ct)
            ?? throw ApiException.NotFound("writing_submission_not_found", "Submission was not found.");
        if (submission.Status == WritingSubmissionStatuses.Graded || await db.WritingGrades.AnyAsync(g => g.SubmissionId == submissionId, ct))
        {
            throw ApiException.Conflict("writing_paper_already_assessed", "This letter already has a result. Use Correct and regrade if it must change.");
        }

        // No unauthorised debit and no credit grant: the letter continues only when it is already paid for (a live hold) or the learner's
        // OWN balance covers the one assessment they submitted it for. Otherwise the admin is told why and can close the attempt instead.
        var holdReferences = await HoldReferencesAsync(attempt, ct);
        var holdLive = await db.AiCreditReservations.AsNoTracking().AnyAsync(r =>
            r.UserId == attempt.UserId && r.State != AiCreditReservationState.Released
            && holdReferences.Contains(r.BusinessReference), ct);
        string funding = holdLive ? "live_hold" : "none";
        if (!holdLive)
        {
            if (await new OetLearner.Api.Services.FreeSamples.FreeSampleService(db).IsOfferedAsync(
                    attempt.UserId, OetLearner.Api.Services.FreeSamples.FreeSampleService.Writing, attempt.ScenarioId.ToString("D"), ct))
            {
                funding = "free_sample";
            }
            else
            {
                var entitlement = await writingEntitlement.CheckAsync(attempt.UserId, ct);
                if (entitlement.Allowed && !string.Equals(entitlement.Tier, "free", StringComparison.OrdinalIgnoreCase))
                {
                    funding = entitlement.Remaining == int.MaxValue ? "unlimited" : "learner_balance";
                }
            }
        }
        if (funding == "none")
        {
            throw ApiException.Conflict("writing_paper_not_funded",
                "This letter has no assessment credit reserved and the learner's balance cannot cover it. Nothing was charged or granted. "
                + "Ask the learner to add credits and choose Retry in My Writing Submissions, or close the attempt.");
        }

        // The learner's own Retry, run for them: same submission, same pages and transcript, same hold.
        await submissions.RetryGradeAsync(attempt.UserId, submissionId, ct);
        db.ChangeTracker.Clear();
        attempt = await LoadAsync(attemptId, ct);
        await WritingPaperAssessmentSync.SyncAsync(db, attempt, clock.GetUtcNow(), ct);
        Audit(adminId, "writing.paper.admin_retry_grading", attempt, new
        {
            reason,
            submissionId,
            previousSubmissionStatus = submission.Status,
            previousFailureCode = submission.FailureCode,
            funding,
        });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public async Task<WritingPaperAdminAttemptDetail> CloseAsync(Guid attemptId, string adminId, string reason, CancellationToken ct)
    {
        reason = (reason ?? string.Empty).Trim();
        if (reason.Length < 5)
        {
            throw ApiException.Validation("writing_paper_close_reason_required",
                "Write the reason for closing this attempt. It is kept in the audit trail.");
        }

        var attempt = await LoadAsync(attemptId, ct);
        EnsureStatus(attempt, "close", CloseableStatuses);
        var now = clock.GetUtcNow();
        var previousStatus = attempt.Status;

        // A processing run in flight would write its own result after this close.
        if (attempt.ProcessingClaimedAt is { } claimedAt
            && claimedAt > now - TimeSpan.FromMinutes(Tunables.WritingPaperClaimLeaseMinutes.Value))
        {
            throw ApiException.Conflict("writing_paper_processing_running",
                "This attempt is being processed right now. Close it when that run has finished or its claim has expired.");
        }

        string? submissionStatus = null;
        string? failureCode = null;
        if (attempt.SubmissionId is { } submissionId)
        {
            var submission = await db.WritingSubmissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == submissionId, ct);
            if (submission is not null)
            {
                if (submission.Status == WritingSubmissionStatuses.Graded
                    || await db.WritingGrades.AnyAsync(g => g.SubmissionId == submissionId, ct))
                {
                    throw ApiException.Conflict("writing_paper_already_assessed",
                        "This letter already has a result, so it cannot be closed. Use Correct and regrade if the result must change.");
                }
                var stalled = submission.Status == WritingSubmissionStatuses.Failed
                    || WritingGradeRecovery.IsStaleQueued(submission, now)
                    || WritingGradeRecovery.IsStaleGrading(submission, now);
                if (!stalled)
                {
                    throw ApiException.Conflict("writing_paper_assessment_running",
                        "This letter is being assessed right now (or is waiting for its automatic retry). Close it only after it has failed or stalled.");
                }

                submissionStatus = submission.Status;
                failureCode = submission.FailureCode;
                // Terminal and fenced on the state just read: a grade that lands first (status graded) or a new claim leaves the row alone,
                // and clearing the claim fences a late write from the grader this close outlived.
                var owner = submission.ClaimOwner;
                var terminalCode = submission.FailureCode ?? WritingGradeFailureCodes.ManualReview;
                var written = await db.WritingSubmissions
                    .Where(s => s.Id == submissionId && s.Status != WritingSubmissionStatuses.Graded
                        && s.Status == submission.Status && s.ClaimOwner == owner)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(s => s.Status, WritingSubmissionStatuses.Failed)
                        .SetProperty(s => s.FailureCode, terminalCode)
                        .SetProperty(s => s.FailureRetryable, false)
                        .SetProperty(s => s.ClaimOwner, (string?)null)
                        .SetProperty(s => s.ClaimedAt, (DateTimeOffset?)null)
                        .SetProperty(s => s.NextAutoRetryAt, (DateTimeOffset?)null), CancellationToken.None);
                if (written == 0)
                {
                    throw ApiException.Conflict("writing_paper_assessment_running",
                        "The letter changed while it was being closed. Open it again and check its status.");
                }
            }
        }

        // The learner's own reserved credit goes back (their own debit refunded; nothing new is granted). A zero-unit hold (unlimited,
        // free sample, campaign) is just closed, and a campaign unit is given back by its own ledger.
        var references = await HoldReferencesAsync(attempt, ct);
        var released = new List<object>();
        if (creditReservations is not null)
        {
            var holds = await db.AiCreditReservations.AsNoTracking()
                .Where(r => r.UserId == attempt.UserId && r.State == AiCreditReservationState.Reserved && references.Contains(r.BusinessReference))
                .Select(r => new { r.Id, r.BusinessReference, r.Units, r.BucketKind })
                .ToListAsync(ct);
            foreach (var hold in holds)
            {
                await creditReservations.ReleaseAsync(hold.Id, ct);
                released.Add(new { kind = hold.BusinessReference.Split(':')[0], hold.Units, hold.BucketKind });
            }
        }
        if (freePractice is not null)
        {
            // The campaign / trial unit of a Paper letter is keyed to the Start reference (see WritingPaperService.SubmitAsync); no result
            // exists, so the learner's own unit goes back. A key that holds nothing is a no-op.
            var promoKey = WritingCreditReferences.Start(
                attempt.UserId, attempt.ScenarioId, await WritingCreditReferences.GradedCountAsync(db, attempt.UserId, attempt.ScenarioId, ct));
            await freePractice.ReleaseAsync(promoKey, "admin_closed", ct);
        }

        db.ChangeTracker.Clear();
        attempt = await LoadAsync(attemptId, ct);
        attempt.Status = WritingPaperStatuses.Abandoned;
        attempt.StatusReason = released.Count > 0
            ? "This attempt was closed by our team because its assessment could not be completed. The assessment credit reserved for it has been returned to your account. Your pages are kept, and you can start a new attempt at any time."
            : "This attempt was closed by our team because its assessment could not be completed. No assessment credit was used. Your pages are kept, and you can start a new attempt at any time.";
        attempt.ProcessingClaimedAt = null;
        attempt.NextProcessAt = null;
        attempt.UpdatedAt = now;
        Audit(adminId, "writing.paper.admin_closed", attempt, new
        {
            reason,
            previousStatus,
            submissionId = attempt.SubmissionId,
            submissionStatus,
            failureCode,
            holdsReleased = released,
        });
        await db.SaveChangesAsync(ct);
        return await GetDetailAsync(attemptId, ct);
    }

    public WritingPaperSelfCheckResponse RunSelfCheck()
    {
        var cases = WritingPaperConfidenceGate.RunSelfCheck()
            .Concat(WritingPaperIncidentSelfCheck.Run())
            .Select(c => new WritingPaperSelfCheckCase(c.Name, c.Passed, c.Expected, c.Actual))
            .ToList();
        return new WritingPaperSelfCheckResponse(cases.Count(c => c.Passed), cases.Count(c => !c.Passed), cases);
    }

    private async Task<WritingPaperAttempt> LoadAsync(Guid attemptId, CancellationToken ct)
        => await db.WritingPaperAttempts.FirstOrDefaultAsync(a => a.Id == attemptId, ct)
           ?? throw ApiException.NotFound("writing_paper_attempt_not_found", "That attempt was not found.");

    private static void EnsureStatus(WritingPaperAttempt attempt, string action, params string[] allowed)
    {
        if (allowed.Contains(attempt.Status)) return;
        throw ApiException.Conflict("writing_paper_invalid_state", $"You cannot {action} an attempt that is {attempt.Status}.");
    }

    private void Audit(string adminId, string action, WritingPaperAttempt attempt, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = adminId,
            ActorName = adminId,
            Action = action,
            ResourceType = "WritingPaperAttempt",
            ResourceId = attempt.Id.ToString("N"),
            Details = JsonSerializer.Serialize(details),
        });

    private static string? Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}
