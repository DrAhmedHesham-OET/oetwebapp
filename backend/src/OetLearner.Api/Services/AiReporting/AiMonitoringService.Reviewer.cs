using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;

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
    private const long AbnormalAbsoluteTokens = 250_000;
    private const long AbnormalMinTokens = 50_000;
    private const double AbnormalMedianMultiple = 2.5;
    public const string AbnormalRuleText =
        "A review is flagged abnormal at 250,000 tokens, or (with 10+ reviews in the window) at 50,000+ tokens and 2.5x the window median.";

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
            .Take(50_000)
            .Select(r => new ReviewRow(
                r.CreatedAt, r.FeatureCode, r.ProviderId!, r.PromptTokens, r.CompletionTokens,
                (r.CacheWriteTokens ?? 0) + (r.CacheReadTokens ?? 0), r.Outcome, r.RetryCount, r.AttemptNumber))
            .ToListAsync(ct);

        // Dollars come from the same priced ledger as the cost report, so the two cannot disagree.
        var priced = await AiUsageLedger.LoadGroupsAsync(db, start, end, null, ct, r => ReviewerCodes.Contains(r.FeatureCode));

        var totals = rows.Select(r => r.Total).OrderBy(x => x).ToList();
        var median = totals.Count > 0 ? totals[totals.Count / 2] : 0L;
        bool IsAbnormal(long tokens) => tokens >= AbnormalAbsoluteTokens
            || (totals.Count >= 10 && tokens >= AbnormalMinTokens && tokens >= AbnormalMedianMultiple * median);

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
                    AbnormalReviews: g.LongCount(x => IsAbnormal(x.Total)),
                    EstimatedEquivalentUsd: kind is not null ? Math.Round(ledger.Sum(x => x.PricedUsd), 4) : 0m,
                    CashUsd: kind is null ? Math.Round(ledger.Sum(x => x.IncrementalApiUsd), 4) : 0m);
            })
            .OrderByDescending(a => a.Reviews)
            .ToList();

        var abnormal = rows
            .Where(r => IsAbnormal(r.Total))
            .OrderByDescending(r => r.Total)
            .Take(10)
            .Select(r => new ReviewerAbnormalReview(r.At, r.ProviderId, r.FeatureCode, r.PromptTokens + (long)r.CacheTokens, r.CompletionTokens))
            .ToList();

        var alerts = new List<MonitoringAlert>();
        if (abnormal.Count > 0)
        {
            var biggest = abnormal[0];
            alerts.Add(new MonitoringAlert("reviewer_abnormal_tokens", "warning", "Reviewer prompt unusually large",
                $"{rows.Count(r => IsAbnormal(r.Total))} review(s) in {window} used an unusually large number of tokens (largest {biggest.InputTokens + biggest.OutputTokens:N0} on {biggest.Account}). Measurement only: reviewer logic is unchanged.",
                ReviewerRoute));
        }

        // Average tokens per review against the seven days before this window.
        if (window != "all" && start != DateTimeOffset.MinValue && rows.Count >= 5)
        {
            var baselineStart = start.AddDays(-7);
            var baseline = await db.AiUsageRecords.AsNoTracking()
                .Where(r => ReviewerCodes.Contains(r.FeatureCode) && r.CreatedAt >= baselineStart && r.CreatedAt < start
                    && r.Outcome == AiCallOutcome.Success)
                .Select(r => (long)r.PromptTokens + r.CompletionTokens + (r.CacheWriteTokens ?? 0) + (r.CacheReadTokens ?? 0))
                .Take(50_000)
                .ToListAsync(ct);
            if (baseline.Count >= 5)
            {
                var avgNow = totals.Average();
                var avgBefore = baseline.Average();
                if (avgNow >= AbnormalMinTokens && avgNow >= 2 * avgBefore)
                {
                    alerts.Add(new MonitoringAlert("reviewer_tokens_surge", "warning", "Reviewer tokens per review surged",
                        $"Average {avgNow:N0} tokens per review in {window} against {avgBefore:N0} over the previous 7 days.", ReviewerRoute));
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
                if (snapshot.UtilizationPct is { } used && used >= 75.0)
                {
                    alerts.Add(new MonitoringAlert("reviewer_allowance_high", used >= 90.0 ? "critical" : "warning",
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
            fallbacks.AddRange(performance.Select(p => new ReviewerFallbackLine(
                p.AssessmentType, p.TotalRuns, p.ApiFallbacks, p.ApiFallbackPct, p.ApiFallbackSpendUsd)));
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
