using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>One fallback reason and how many reviews used it.</summary>
public sealed record ReviewerFallbackReasonCount(string Reason, long Count);

/// <summary>
/// Reviewer performance for one assessment type over one window (owner directive 2026-10-15). Built from the
/// durable <see cref="AiReviewerRun"/> rows so it survives restarts and can be grouped by submission, unlike the
/// in-process counters. Every percentage is null when its denominator is zero (shown as "Unknown", never
/// invented). Monitoring only: the fixed 15-minute candidate release is never shortened or bypassed by this.
/// </summary>
public sealed record ReviewerPerformance(
    string AssessmentType,
    long UniqueSubmissions,
    long TotalRuns,
    long Succeeded,
    long Failed,
    double? SuccessPct,
    long CodexRuns,
    long CodexSuccess,
    long CodexFailure,
    double? CodexSuccessPct,
    double? CodexFailurePct,
    long ApiFallbacks,
    double? ApiFallbackPct,
    IReadOnlyList<ReviewerFallbackReasonCount> FallbackReasons,
    decimal ApiFallbackSpendUsd,
    int? AvgDurationMs,
    int? P95DurationMs,
    decimal? AvgScoreBefore,
    decimal? AvgScoreAfter,
    decimal? AvgAdjustment,
    long SignificantChanges,
    double? SignificantChangePct,
    string SignificantChangeDefinition);

public interface IReviewerPerformanceService
{
    Task<IReadOnlyList<ReviewerPerformance>> BuildAsync(DateTimeOffset? start, DateTimeOffset? end, CancellationToken ct);
}

public sealed class ReviewerPerformanceService(
    IServiceScopeFactory scopeFactory,
    ILogger<ReviewerPerformanceService> logger) : IReviewerPerformanceService
{
    /// <summary>
    /// A change counts as "significant" at this size. Writing is on the 0-500 OET scaled score; Speaking is
    /// reported as the mean criterion band, so half a band is the comparable unit.
    /// </summary>
    private static decimal WritingSignificantDelta => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReviewerWritingSignificantDelta.Value;
    private static decimal SpeakingSignificantDelta => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReviewerSpeakingSignificantDelta.Value;

    public async Task<IReadOnlyList<ReviewerPerformance>> BuildAsync(
        DateTimeOffset? start, DateTimeOffset? end, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            var query = db.AiReviewerRuns.AsNoTracking();
            if (start is { } s) query = query.Where(r => r.CompletedAt >= s);
            if (end is { } e) query = query.Where(r => r.CompletedAt < e);

            // Bounded like the rest of the dashboard: reviewer rows are small, but never unbounded.
            var rows = await query.OrderByDescending(r => r.CompletedAt).Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReviewerRowCap.Value).ToListAsync(ct);

            var fallbackSpend = await ApiFallbackSpendAsync(db, start, end, ct);

            return rows
                .GroupBy(r => r.AssessmentType, StringComparer.Ordinal)
                .Select(g => Build(g.Key, g.ToList(), fallbackSpend))
                .OrderBy(p => p.AssessmentType, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Reviewer performance could not be built ({Type}); the dashboard shows none.", ex.GetType().Name);
            return [];
        }
    }

    private static ReviewerPerformance Build(
        string assessmentType,
        List<AiReviewerRun> runs,
        IReadOnlyDictionary<string, decimal> fallbackSpend)
    {
        var total = runs.Count;
        var succeeded = runs.Count(r => r.Succeeded);
        var failed = total - succeeded;

        // "Codex" = the preferred subscription route: not the paid API fallback and not a null provider.
        var codex = runs.Where(r => !r.UsedApiFallback && r.ReviewerProvider is not null).ToList();
        var codexSuccess = codex.Count(r => r.Succeeded);
        var codexFailure = codex.Count - codexSuccess;

        var fallbacks = runs.Where(r => r.UsedApiFallback).ToList();

        var durations = runs.Where(r => r.DurationMs > 0).Select(r => r.DurationMs).OrderBy(x => x).ToList();
        var withScores = runs.Where(r => r.ScoreBefore is not null && r.ScoreAfter is not null).ToList();
        var threshold = assessmentType == AiReviewerRunTypes.Speaking ? SpeakingSignificantDelta : WritingSignificantDelta;
        var significant = withScores.Count(r => Math.Abs(r.ScoreAfter!.Value - r.ScoreBefore!.Value) >= threshold);

        var reasonCounts = runs
            .Where(r => !string.IsNullOrWhiteSpace(r.FallbackReason))
            .GroupBy(r => r.FallbackReason!, StringComparer.Ordinal)
            .Select(g => new ReviewerFallbackReasonCount(g.Key, g.LongCount()))
            .OrderByDescending(x => x.Count)
            .ToList();

        return new ReviewerPerformance(
            AssessmentType: assessmentType,
            UniqueSubmissions: runs.Select(r => r.SubmissionId ?? r.AssessmentId ?? r.Id).Distinct(StringComparer.Ordinal).LongCount(),
            TotalRuns: total,
            Succeeded: succeeded,
            Failed: failed,
            SuccessPct: Pct(succeeded, total),
            CodexRuns: codex.Count,
            CodexSuccess: codexSuccess,
            CodexFailure: codexFailure,
            CodexSuccessPct: Pct(codexSuccess, codex.Count),
            CodexFailurePct: Pct(codexFailure, codex.Count),
            ApiFallbacks: fallbacks.Count,
            ApiFallbackPct: Pct(fallbacks.Count, total),
            FallbackReasons: reasonCounts,
            ApiFallbackSpendUsd: fallbackSpend.TryGetValue(assessmentType, out var spend) ? spend : 0m,
            AvgDurationMs: durations.Count > 0 ? (int)durations.Average() : null,
            P95DurationMs: Percentile(durations, 0.95),
            AvgScoreBefore: withScores.Count > 0 ? Math.Round(withScores.Average(r => r.ScoreBefore!.Value), 2) : null,
            AvgScoreAfter: withScores.Count > 0 ? Math.Round(withScores.Average(r => r.ScoreAfter!.Value), 2) : null,
            AvgAdjustment: withScores.Count > 0
                ? Math.Round(withScores.Average(r => r.ScoreAfter!.Value - r.ScoreBefore!.Value), 2)
                : null,
            SignificantChanges: significant,
            SignificantChangePct: Pct(significant, withScores.Count),
            SignificantChangeDefinition: assessmentType == AiReviewerRunTypes.Speaking
                ? "A change of at least half a band in the mean criterion score."
                : $"A change of at least {WritingSignificantDelta:0} points on the 0-500 OET scaled score.");
    }

    /// <summary>Paid reviewer-fallback spend from the usage ledger, split by assessment type.</summary>
    private static async Task<IReadOnlyDictionary<string, decimal>> ApiFallbackSpendAsync(
        LearnerDbContext db, DateTimeOffset? start, DateTimeOffset? end, CancellationToken ct)
    {
        var groups = await AiUsageLedger.LoadGroupsAsync(db, start, end, null, ct);
        var result = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var bucket = AiUsageStageBuckets.For(group.FeatureCode);
            if (bucket is not (AiUsageStageBuckets.WritingReview or AiUsageStageBuckets.SpeakingReview)) continue;
            if (group.IsSubscription) continue; // a subscription review is never a paid charge
            var key = bucket == AiUsageStageBuckets.SpeakingReview ? AiReviewerRunTypes.Speaking : AiReviewerRunTypes.Writing;
            result[key] = result.TryGetValue(key, out var existing) ? existing + group.IncrementalApiUsd : group.IncrementalApiUsd;
        }

        return result;
    }

    private static double? Pct(long numerator, long denominator)
        => denominator > 0 ? Math.Round((double)numerator / denominator * 100.0, 1) : null;

    /// <summary>Nearest-rank percentile over an ascending list (P95 of reviewer processing time).</summary>
    private static int? Percentile(List<int> ascending, double percentile)
    {
        if (ascending.Count == 0) return null;
        var rank = (int)Math.Ceiling(percentile * ascending.Count) - 1;
        return ascending[Math.Clamp(rank, 0, ascending.Count - 1)];
    }
}
