using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiReporting;

// Paper-Based Writing OCR monitoring. Read 1 = `ocr.writing.handwriting` (Mistral OCR), Read 2 =
// `ocr.writing.verify_read` (independent vision read). Quality first: nothing here removes or conditions the
// second read; the second-read block only reports whether it is earning its cost.
public sealed partial class AiMonitoringService
{
    private static readonly string[] OcrCodes = [AiFeatureCodes.OcrWritingHandwriting, AiFeatureCodes.OcrWritingVerifyRead, AiFeatureCodes.OcrWritingSourceCheck];

    private const string OcrRoute = "/admin/writing/paper#ocr-monitor";
    private static double OcrFailureWarnPct => Tunables.AiMonitorOcrFailureWarnPct.Value;
    private static double OcrFailureCriticalPct => Tunables.AiMonitorOcrFailureCriticalPct.Value;

    private sealed record OcrRow(
        string FeatureCode, string? ProviderId, string? Model, AiCallOutcome Outcome,
        string? ErrorCode, int LatencyMs, int RetryCount, int? AttemptNumber, decimal CostUsd);

    private sealed record OcrAttemptRow(Guid Id, string Status, string VerificationState, string? OcrFlagsJson);

    private static string OcrRole(string featureCode)
        => featureCode == AiFeatureCodes.OcrWritingHandwriting ? "Read 1"
            : featureCode == AiFeatureCodes.OcrWritingSourceCheck ? "Photo check"
            : "Read 2";

    public async Task<OcrMonitorReport> BuildOcrAsync(
        string window, DateTimeOffset start, DateTimeOffset end, int secondReadSample, CancellationToken ct)
    {
        var settings = await paperSettings.GetAsync(ct);
        var status = await OcrStatusAsync(settings, ct);

        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => OcrCodes.Contains(r.FeatureCode) && r.CreatedAt >= start && r.CreatedAt < end
                && r.Outcome != AiCallOutcome.Cancelled)
            .OrderByDescending(r => r.CreatedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorUsageRowCap.Value)
            .Select(r => new OcrRow(
                r.FeatureCode, r.ProviderId, r.Model, r.Outcome, r.ErrorCode, r.LatencyMs, r.RetryCount,
                r.AttemptNumber, r.CalculatedCostUsd ?? r.CostEstimateUsd))
            .ToListAsync(ct);

        var attempts = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.UploadCompletedAt != null && a.UploadCompletedAt >= start && a.UploadCompletedAt < end)
            .OrderByDescending(a => a.UploadCompletedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorOcrAttemptRowCap.Value)
            .Select(a => new OcrAttemptRow(a.Id, a.Status, a.VerificationState, a.OcrFlagsJson))
            .ToListAsync(ct);
        var retakes = await db.WritingPaperPages.AsNoTracking()
            .CountAsync(p => p.QualityState == "retake" && p.UploadedAt >= start && p.UploadedAt < end, ct);

        long reads = rows.Count;
        long successes = rows.Count(r => r.Outcome == AiCallOutcome.Success);
        var failures = reads - successes;
        var latencies = SuccessLatencies(rows);
        var cost = rows.Sum(r => r.CostUsd);
        var submissions = attempts.Count;

        var providers = rows
            .GroupBy(r => (r.FeatureCode, Provider: r.ProviderId ?? "unknown", r.Model))
            .Select(g =>
            {
                var lat = SuccessLatencies(g);
                return new OcrProviderLine(
                    Role: OcrRole(g.Key.FeatureCode),
                    ProviderId: g.Key.Provider,
                    Model: g.Key.Model,
                    Reads: g.LongCount(),
                    Successes: g.LongCount(x => x.Outcome == AiCallOutcome.Success),
                    Failures: g.LongCount(x => x.Outcome != AiCallOutcome.Success),
                    Retries: g.LongCount(x => x.AttemptNumber > 1) + g.Sum(x => (long)x.RetryCount),
                    AvgLatencyMs: lat.Count > 0 ? (int?)lat.Average() : null,
                    P95LatencyMs: Percentile(lat, 0.95),
                    CostUsd: Math.Round(g.Sum(x => x.CostUsd), 4));
            })
            .OrderBy(p => p.Role, StringComparer.Ordinal)
            .ThenByDescending(p => p.Reads)
            .ToList();

        var errors = rows
            .Where(r => r.Outcome != AiCallOutcome.Success)
            .GroupBy(r => (Role: OcrRole(r.FeatureCode), Provider: r.ProviderId ?? "unknown", Code: r.ErrorCode ?? r.Outcome.ToString()))
            .Select(g => new OcrErrorLine(g.Key.Role, g.Key.Provider, g.Key.Code, g.LongCount()))
            .OrderByDescending(e => e.Count)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorTopErrorsShown.Value)
            .ToList();

        var passed = attempts.Count(a => a.VerificationState == WritingPaperVerification.Passed);
        var held = attempts.Count(a => a.VerificationState is WritingPaperVerification.Held
            or WritingPaperVerification.Approved or WritingPaperVerification.Corrected
            or WritingPaperVerification.PhotoChecked or WritingPaperVerification.CandidateConfirmed or WritingPaperVerification.OwnerConfirmed);

        var secondCost = rows.Where(r => r.FeatureCode == AiFeatureCodes.OcrWritingVerifyRead).Sum(r => r.CostUsd);
        var second = await SecondReadStatsAsync(attempts, settings, secondCost, submissions, secondReadSample, ct);
        var alerts = await OcrAlertsAsync(window, start, reads, failures, providers, submissions, cost, ct);

        return new OcrMonitorReport(
            Window: window,
            From: start,
            To: end,
            Status: status,
            Submissions: submissions,
            Reads: reads,
            Successes: successes,
            Failures: failures,
            SuccessPct: Pct(successes, reads),
            FailurePct: Pct(failures, reads),
            GateProcessed: passed + held,
            GatePassed: passed,
            GatePassPct: Pct(passed, passed + held),
            Retakes: retakes,
            Held: held,
            Unreadable: attempts.Count(a => a.Status == WritingPaperStatuses.Unable),
            Retries: rows.LongCount(r => r.AttemptNumber > 1) + rows.Sum(r => (long)r.RetryCount),
            Fallbacks: attempts.Count(a => HasFallbackRead(a.OcrFlagsJson)),
            AvgLatencyMs: latencies.Count > 0 ? (int?)latencies.Average() : null,
            P95LatencyMs: Percentile(latencies, 0.95),
            CostUsd: Math.Round(cost, 4),
            CostPerSubmissionUsd: submissions > 0 ? Math.Round(cost / submissions, 4) : null,
            CostPerReadUsd: reads > 0 ? Math.Round(cost / reads, 4) : null,
            Providers: providers,
            Errors: errors,
            SecondRead: second,
            Alerts: alerts);
    }

    private static List<int> SuccessLatencies(IEnumerable<OcrRow> rows)
        => rows.Where(r => r.Outcome == AiCallOutcome.Success && r.LatencyMs > 0)
            .Select(r => r.LatencyMs).OrderBy(x => x).ToList();

    private static bool HasFallbackRead(string? json)
        => !string.IsNullOrWhiteSpace(json)
           && WritingPaperService.ReadFlags(json).Flags.Any(f => f.Kind == "fallback_read");

    private async Task<OcrMonitorStatus> OcrStatusAsync(WritingPaperSettings settings, CancellationToken ct)
    {
        var ocrRow = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == "mistral-ocr", ct);
        var secondRow = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == vision.ProviderCode, ct);
        return new OcrMonitorStatus(
            PaperEnabled: settings.GlobalEnabled,
            SecondReadEnabled: settings.SecondReadEnabled,
            SecondReadConfigured: await vision.IsConfiguredAsync(ct),
            FallbackEnabled: settings.FallbackEnabled,
            PrimaryProvider: ocrRow is null ? "mistral-ocr (not registered)" : $"{ocrRow.Code} / {ocrRow.DefaultModel}",
            SecondReadProvider: secondRow is null ? $"{vision.ProviderCode} (not registered)" : $"{secondRow.Code} / {secondRow.DefaultModel}");
    }

    // The gate's comparison findings (a clinical value or ordinary-text drift where the two reads disagree). Illegible
    // markers, strike-throughs, fallback reads and single-read warnings are not disagreements between the reads.
    private static bool IsComparisonFlag(string kind)
        => kind is "ratio" or "dose" or "frequency" or "date" or "negation" or "number" or "drift";

    /// <summary>
    /// Re-runs the unchanged confidence gate over the stored reads of the newest attempts to answer: how often do the
    /// two reads agree, and would read 1 alone have been enough? Display-only; no attempt is touched.
    /// </summary>
    private async Task<OcrSecondReadStats> SecondReadStatsAsync(
        List<OcrAttemptRow> attempts, WritingPaperSettings settings, decimal secondCost,
        int submissions, int sampleCap, CancellationToken ct)
    {
        var corrected = attempts.Count(a => a.VerificationState == WritingPaperVerification.Corrected);
        var cost = Math.Round(secondCost, 4);
        decimal? perSubmission = submissions > 0 ? Math.Round(secondCost / submissions, 4) : null;
        var none = new OcrSecondReadStats(0, 0, 0, null, 0, 0, null, corrected, cost, perSubmission, false);

        var processed = attempts.Where(a => a.VerificationState != WritingPaperVerification.None).ToList();
        if (sampleCap <= 0 || processed.Count == 0) return none;

        var ids = processed.Take(sampleCap).Select(a => a.Id).ToList();
        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => ids.Contains(p.AttemptId) && !p.IsRemoved)
            .Select(p => new { p.AttemptId, p.PageNo, p.OcrPrimaryText, p.OcrSecondaryText })
            .ToListAsync(ct);

        int compared = 0, agreed = 0, aloneHolds = 0, alonePasses = 0;
        foreach (var attempt in pages.GroupBy(p => p.AttemptId))
        {
            var pageReads = attempt.OrderBy(p => p.PageNo)
                .Select(p => new PaperPageRead(p.PageNo, p.OcrPrimaryText, p.OcrSecondaryText))
                .ToList();
            // Only attempts where every live page has both reads can say anything about agreement.
            if (pageReads.Any(r => string.IsNullOrWhiteSpace(r.Primary) || string.IsNullOrWhiteSpace(r.Secondary))) continue;

            try
            {
                var both = WritingPaperConfidenceGate.Evaluate(
                    pageReads, new PaperGateOptions(
                        true, settings.DriftThresholdPercent,
                        ShortReadPercent: Tunables.WritingPaperReadShortPercent.Value,
                        RepeatLimit: Tunables.WritingPaperReadRepeatLimit.Value));
                // A second read that stopped early says nothing about agreement.
                if (both.Flags.Any(f => f.Kind == WritingPaperConfidenceGate.KindSecondReadIncomplete)) continue;
                var alone = WritingPaperConfidenceGate.Evaluate(
                    pageReads.Select(r => r with { Secondary = null }).ToList(),
                    new PaperGateOptions(false, settings.DriftThresholdPercent));
                compared++;
                if (!both.Flags.Any(f => IsComparisonFlag(f.Kind))) agreed++;
                if (alone.Flags.Any(f => f.Kind == "unverified_high_risk")) aloneHolds++; else alonePasses++;
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological page is left out of the sample rather than failing the whole report.
            }
        }

        return new OcrSecondReadStats(
            AttemptsCompared: compared,
            Agreed: agreed,
            Disagreed: compared - agreed,
            AgreementPct: Pct(agreed, compared),
            ReadOneAloneWouldHold: aloneHolds,
            ReadOneAloneWouldPass: alonePasses,
            ReadOneAlonePassPct: Pct(alonePasses, compared),
            AdminCorrected: corrected,
            SecondReadCostUsd: cost,
            SecondReadCostPerSubmissionUsd: perSubmission,
            Sampled: processed.Count > sampleCap);
    }

    private const string HeldRoute = "/admin/writing/paper";
    private static int HeldWarnMinutes => Tunables.AiMonitorHeldWarnMinutes.Value;
    private static int HeldCriticalMinutes => Tunables.AiMonitorHeldCriticalMinutes.Value;

    // The gate no longer parks a letter for an admin: the processing sweep auto-approves a held one within a minute. A
    // letter still held after 30 minutes therefore means the release is stuck (an admin hold, or the sweep failing), so
    // the candidate would wait unnoticed. Age is measured from UpdatedAt, which processing sets when it holds the letter.
    private async Task<IReadOnlyList<MonitoringAlert>> PaperHeldAlertsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = now.AddMinutes(-HeldWarnMinutes);
        var waiting = await db.WritingPaperAttempts.AsNoTracking()
            .Where(a => a.Status == WritingPaperStatuses.Held && a.UpdatedAt <= cutoff)
            .OrderBy(a => a.UpdatedAt)
            .Select(a => a.UpdatedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorHeldRowCap.Value)
            .ToListAsync(ct);
        if (waiting.Count == 0) return [];

        var oldest = now - waiting[0];
        var age = oldest.TotalMinutes >= 60 ? $"{(int)oldest.TotalHours} h {oldest.Minutes} min" : $"{(int)oldest.TotalMinutes} min";
        return [new MonitoringAlert("paper_held_too_long",
            oldest.TotalMinutes >= HeldCriticalMinutes ? "critical" : "warning",
            "Handwritten letters stuck before assessment",
            $"{waiting.Count} Paper-Based letter(s) have been held for over {HeldWarnMinutes} minutes; the oldest has waited {age}. "
            + "They should have been released automatically: look for an admin hold or a failing paper processing sweep.",
            HeldRoute)];
    }

    private async Task<IReadOnlyList<MonitoringAlert>> OcrAlertsAsync(
        string window, DateTimeOffset start, long reads, long failures,
        IReadOnlyList<OcrProviderLine> providers, int submissions, decimal cost, CancellationToken ct)
    {
        var alerts = new List<MonitoringAlert>();

        if (reads >= Tunables.AiMonitorMinSamples.Value && failures * 100.0 / reads >= OcrFailureWarnPct)
        {
            var pct = failures * 100.0 / reads;
            alerts.Add(new MonitoringAlert("ocr_failure_rate", pct >= OcrFailureCriticalPct ? "critical" : "warning",
                "OCR failure rate high",
                $"{failures} of {reads} OCR reads failed ({pct:0.#}%) in {window}. Handwritten letters may be delayed or held.", OcrRoute));
        }

        foreach (var p in providers.Where(p => p.Reads >= Tunables.AiMonitorMinSamples.Value && p.Failures * 100.0 / p.Reads >= Tunables.AiMonitorOcrProviderFailPct.Value))
        {
            alerts.Add(new MonitoringAlert($"ocr_provider_failing:{p.Role}:{p.ProviderId}", "warning",
                $"OCR provider failing: {p.ProviderId}",
                $"{p.Role} on {p.ProviderId}: {p.Failures} of {p.Reads} calls failed in {window}.", OcrRoute));
        }

        // Cost spike: this window's OCR cost per submission against the seven days before it.
        if (window != "all" && start != DateTimeOffset.MinValue && submissions >= 3)
        {
            var baselineStart = start.AddDays(-Tunables.AiMonitorBaselineDays.Value);
            var baselineCost = await db.AiUsageRecords.AsNoTracking()
                .Where(r => OcrCodes.Contains(r.FeatureCode) && r.CreatedAt >= baselineStart && r.CreatedAt < start
                    && r.Outcome != AiCallOutcome.Cancelled)
                .SumAsync(r => r.CalculatedCostUsd ?? r.CostEstimateUsd, ct);
            var baselineSubmissions = await db.WritingPaperAttempts.AsNoTracking()
                .CountAsync(a => a.UploadCompletedAt != null && a.UploadCompletedAt >= baselineStart && a.UploadCompletedAt < start, ct);
            if (baselineSubmissions >= 3 && baselineCost > 0)
            {
                var now = cost / submissions;
                var before = baselineCost / baselineSubmissions;
                if (now >= before * (decimal)Tunables.AiMonitorCostSpikeMultiple.Value && now >= 0.01m)
                {
                    alerts.Add(new MonitoringAlert("ocr_cost_spike", "warning", "OCR cost per submission jumped",
                        $"${now:0.0000} per submission in {window} against ${before:0.0000} over the previous {Tunables.AiMonitorBaselineDays.Value} days.", OcrRoute));
                }
            }
        }

        return alerts;
    }
}
