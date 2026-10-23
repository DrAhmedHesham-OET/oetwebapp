using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiReporting;

// Reviewer (Writing + Speaking) token and subscription monitoring. A review that runs on a flat-rate subscription
// is NOT a cash charge: its dollar figure is an internal API-equivalent estimate and is always reported apart from
// real paid-API spend. Measuring only; the reviewer prompt, logic and scoring are never changed to reduce tokens.
public sealed partial class AiMonitoringService
{
    private static readonly string[] ReviewerCodes = [AiFeatureCodes.WritingGradeReview, AiFeatureCodes.SpeakingGradeReview];

    private const string ReviewerRoute = "/admin/ai-pipelines#ai-monitoring";

    // A single review is "abnormal" at 250k tokens, or once there are 10+ reviews, at 50k+ tokens and 2.5x the
    // window's median. Relative on purpose: a steady ~100k review is the baseline, a sudden 3x is the signal.
    private static long AbnormalAbsoluteTokens => Tunables.AiMonitorAbnormalTokens.Value;
    private static long AbnormalMinTokens => Tunables.AiMonitorAbnormalMinTokens.Value;
    private static double AbnormalMedianMultiple => Tunables.AiMonitorAbnormalMedianMultiple.Value;
    public static string AbnormalRuleText =>
        $"A review is flagged abnormal at {AbnormalAbsoluteTokens:N0} tokens, or (with {Tunables.AiMonitorMinSamples.Value}+ reviews of its type in the window) at {AbnormalMinTokens:N0}+ tokens and {AbnormalMedianMultiple:0.#}x that type's median.";

    private sealed record ReviewRow(
        DateTimeOffset At, string FeatureCode, string ProviderId, int PromptTokens, int CompletionTokens,
        int CacheTokens, AiCallOutcome Outcome, int RetryCount, int? AttemptNumber)
    {
        public long Total => (long)PromptTokens + CacheTokens + CompletionTokens;
    }

    public async Task<ReviewerUsageReport> BuildReviewerAsync(
        string window, DateTimeOffset start, DateTimeOffset end, bool includeExtras, CancellationToken ct)
    {
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => ReviewerCodes.Contains(r.FeatureCode) && r.CreatedAt >= start && r.CreatedAt < end
                && r.Outcome != AiCallOutcome.Cancelled && r.ProviderId != null)
            .OrderByDescending(r => r.CreatedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReviewerRowCap.Value)
            .Select(r => new ReviewRow(
                r.CreatedAt, r.FeatureCode, r.ProviderId!, r.PromptTokens, r.CompletionTokens,
                (r.CacheWriteTokens ?? 0) + (r.CacheReadTokens ?? 0), r.Outcome, r.RetryCount, r.AttemptNumber))
            .ToListAsync(ct);

        // Dollars come from the same priced ledger as the cost report, so the two cannot disagree.
        var priced = await AiUsageLedger.LoadGroupsAsync(db, start, end, null, ct, r => ReviewerCodes.Contains(r.FeatureCode));

        var totals = rows.Select(r => r.Total).OrderBy(x => x).ToList();

        // The median is taken per review type: a Writing review is normally ~100k tokens and a Speaking review far less,
        // so one shared median would flag every normal Writing review. Failed reviews record 0 tokens and are left out,
        // otherwise a failing account drags the median to 0 and every real review looks abnormal.
        var medians = rows.Where(r => r.Total > 0).GroupBy(r => r.FeatureCode, StringComparer.Ordinal)
            .Where(g => g.Count() >= Tunables.AiMonitorMinSamples.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Total).OrderBy(x => x).ElementAt(g.Count() / 2), StringComparer.Ordinal);
        bool IsAbnormal(ReviewRow r) => r.Total >= AbnormalAbsoluteTokens
            || (medians.TryGetValue(r.FeatureCode, out var median)
                && r.Total >= AbnormalMinTokens && r.Total >= AbnormalMedianMultiple * median);

        var accounts = rows
            .GroupBy(r => r.ProviderId, StringComparer.Ordinal)
            .Select(g =>
            {
                var tokens = g.Select(x => x.Total).OrderBy(x => x).ToList();
                var ledger = priced.Where(x => x.ProviderId == g.Key).ToList();
                var kind = SubscriptionAccountGroups.GroupOf(g.Key);
                return new ReviewerAccountUsage(
                    Account: g.Key,
                    Kind: kind ?? "api",
                    IsSubscription: kind is not null,
                    Reviews: g.LongCount(),
                    Successes: g.LongCount(x => x.Outcome == AiCallOutcome.Success),
                    Failures: g.LongCount(x => x.Outcome != AiCallOutcome.Success),
                    Retries: g.LongCount(x => x.AttemptNumber > 1) + g.Sum(x => (long)x.RetryCount),
                    InputTokens: g.Sum(x => (long)x.PromptTokens + x.CacheTokens),
                    OutputTokens: g.Sum(x => (long)x.CompletionTokens),
                    AvgTokensPerReview: tokens.Count > 0 ? (long?)tokens.Average() : null,
                    P95TokensPerReview: Percentile(tokens, 0.95),
                    MaxTokensPerReview: tokens.Count > 0 ? tokens[^1] : 0L,
                    AbnormalReviews: g.LongCount(IsAbnormal),
                    EstimatedEquivalentUsd: kind is not null ? Math.Round(ledger.Sum(x => x.PricedUsd), 4) : 0m,
                    CashUsd: kind is null ? Math.Round(ledger.Sum(x => x.IncrementalApiUsd), 4) : 0m);
            })
            .OrderByDescending(a => a.Reviews)
            .ToList();

        var abnormalCount = rows.Count(IsAbnormal);
        var abnormal = rows
            .Where(IsAbnormal)
            .OrderByDescending(r => r.Total)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorAbnormalShown.Value)
            .Select(r => new ReviewerAbnormalReview(r.At, r.ProviderId, r.FeatureCode, r.PromptTokens + (long)r.CacheTokens, r.CompletionTokens))
            .ToList();

        var alerts = new List<MonitoringAlert>();
        if (abnormal.Count > 0)
        {
            var biggest = abnormal[0];
            alerts.Add(new MonitoringAlert("reviewer_abnormal_tokens", "warning", "Reviewer prompt unusually large",
                $"{abnormalCount} review(s) in {window} used an unusually large number of tokens (largest {biggest.InputTokens + biggest.OutputTokens:N0} on {biggest.Account}). Measurement only: reviewer logic is unchanged.",
                ReviewerRoute));
        }

        // Average tokens per review against the seven days before this window, per review type (Writing and Speaking
        // reviews differ by an order of magnitude, so a change in their mix must not look like a surge).
        if (window != "all" && start != DateTimeOffset.MinValue && rows.Count >= 5)
        {
            var baselineStart = start.AddDays(-Tunables.AiMonitorBaselineDays.Value);
            var baselineRows = await db.AiUsageRecords.AsNoTracking()
                .Where(r => ReviewerCodes.Contains(r.FeatureCode) && r.CreatedAt >= baselineStart && r.CreatedAt < start
                    && r.Outcome == AiCallOutcome.Success)
                .Select(r => new { r.FeatureCode, Total = (long)r.PromptTokens + r.CompletionTokens + (r.CacheWriteTokens ?? 0) + (r.CacheReadTokens ?? 0) })
                .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReviewerRowCap.Value)
                .ToListAsync(ct);
            foreach (var type in ReviewerCodes)
            {
                var now = rows.Where(r => r.FeatureCode == type).Select(r => r.Total).ToList();
                var before = baselineRows.Where(r => r.FeatureCode == type).Select(r => r.Total).ToList();
                if (now.Count < 5 || before.Count < 5) continue;
                var avgNow = now.Average();
                var avgBefore = before.Average();
                if (avgNow >= AbnormalMinTokens && avgNow >= Tunables.AiMonitorCostSpikeMultiple.Value * avgBefore)
                {
                    alerts.Add(new MonitoringAlert($"reviewer_tokens_surge:{type}", "warning", "Reviewer tokens per review surged",
                        $"{type}: average {avgNow:N0} tokens per review in {window} against {avgBefore:N0} over the previous {Tunables.AiMonitorBaselineDays.Value} days.", ReviewerRoute));
                }
            }
        }

        var allowances = new List<ReviewerAllowanceLine>();
        var fallbacks = new List<ReviewerFallbackLine>();
        if (includeExtras)
        {
            try
            {
                var snapshot = await codexQuota.GetSnapshotAsync(ct);
                allowances.Add(new ReviewerAllowanceLine("ChatGPT/Codex subscription", snapshot.UtilizationPct, snapshot.Source, snapshot.WeekStartedAt));
                if (snapshot.UtilizationPct is { } used && used >= Tunables.AiMonitorAllowanceWarnPct.Value)
                {
                    alerts.Add(new MonitoringAlert("reviewer_allowance_high", used >= Tunables.AiMonitorAllowanceCriticalPct.Value ? "critical" : "warning",
                        "Reviewer subscription allowance high",
                        $"The Codex reviewer subscription is at {used:0.#}% of its measurable weekly window (source: {snapshot.Source}).",
                        ReviewerRoute));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Codex allowance unavailable for the reviewer monitor.");
            }

            var performance = await reviewerPerformance.BuildAsync(start == DateTimeOffset.MinValue ? null : start, end, ct);

            // The same window from the usage ledger, cancelled attempts included, so the run table and the ledger
            // reconcile in one line instead of reading as two different "review" counts.
            var calls = await db.AiUsageRecords.AsNoTracking()
                .Where(r => ReviewerCodes.Contains(r.FeatureCode) && r.CreatedAt >= start && r.CreatedAt < end && r.ProviderId != null)
                .GroupBy(r => new { r.FeatureCode, r.ProviderId, Ok = r.Outcome == AiCallOutcome.Success })
                .Select(g => new { g.Key.FeatureCode, ProviderId = g.Key.ProviderId!, g.Key.Ok, N = g.Count() })
                .ToListAsync(ct);
            var runsSince = await db.AiReviewerRuns.AsNoTracking().MinAsync(r => (DateTimeOffset?)r.CompletedAt, ct);

            fallbacks.AddRange(performance.Select(p =>
            {
                var type = p.AssessmentType == AiReviewerRunTypes.Speaking ? AiFeatureCodes.SpeakingGradeReview : AiFeatureCodes.WritingGradeReview;
                var mine = calls.Where(c => c.FeatureCode == type).ToList();
                return new ReviewerFallbackLine(
                    p.AssessmentType, p.TotalRuns, p.ApiFallbacks, p.ApiFallbackPct, p.ApiFallbackSpendUsd,
                    ProviderCalls: mine.Sum(c => (long)c.N),
                    FailedCalls: mine.Where(c => !c.Ok).Sum(c => (long)c.N),
                    PaidApiCalls: mine.Where(c => SubscriptionAccountGroups.GroupOf(c.ProviderId) is null).Sum(c => (long)c.N),
                    RunsRecordedSince: runsSince);
            }));
        }

        return new ReviewerUsageReport(
            Window: window,
            From: start,
            To: end,
            Reviews: rows.Count,
            InputTokens: accounts.Sum(a => a.InputTokens),
            OutputTokens: accounts.Sum(a => a.OutputTokens),
            AvgTokensPerReview: totals.Count > 0 ? (long?)totals.Average() : null,
            P95TokensPerReview: Percentile(totals, 0.95),
            CashUsd: Math.Round(accounts.Sum(a => a.CashUsd), 4),
            SubscriptionEquivalentUsd: Math.Round(accounts.Sum(a => a.EstimatedEquivalentUsd), 4),
            AbnormalRule: AbnormalRuleText,
            Accounts: accounts,
            Abnormal: abnormal,
            Allowances: allowances,
            Fallbacks: fallbacks,
            Alerts: alerts);
    }
}
