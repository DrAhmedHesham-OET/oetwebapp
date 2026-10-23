using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.Review;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// Reviewer performance persistence for the Speaking reviewer (owner directive 2026-10-15): one durable row per
/// review so the dashboard and the daily report can show avg/P95 processing time and the average score
/// adjustment. Best effort only — <see cref="IAiReviewerRunRecorder"/> swallows its own failures, so this can
/// never block, delay or change a candidate result, and the fixed 15-minute release is untouched.
/// </summary>
public sealed partial class SpeakingAiAssessmentService
{
    private static Task RecordSpeakingReviewerRunAsync(
        IAiReviewerRunRecorder recorder,
        string logKey,
        DateTimeOffset startedAt,
        int durationMs,
        SpeakingReviewTrace trace,
        CancellationToken ct)
    {
        // A review that ran on the paid API route (or carries a fallback reason) is a paid fallback; a Codex
        // review is not. This mirrors the shared runner's own classification.
        // "unavailable" carries a reason but ran on no route, so it is not a paid fallback.
        var usedFallback = trace.Status != "unavailable" && (!string.IsNullOrWhiteSpace(trace.FallbackReason)
            || string.Equals(trace.Provider, WritingSubscriptionProviders.ClaudeApi, StringComparison.OrdinalIgnoreCase));

        return recorder.RecordAsync(new AiReviewerRunRecord(
            AssessmentType: AiReviewerRunTypes.Speaking,
            SubmissionId: null,
            AssessmentId: logKey,
            ReviewerProvider: trace.Provider,
            UsedApiFallback: usedFallback,
            FallbackReason: trace.FallbackReason,
            StartedAt: startedAt,
            CompletedAt: DateTimeOffset.UtcNow,
            DurationMs: durationMs,
            ScoreBefore: MeanCriterionScore(trace.PrimaryScores),
            ScoreAfter: ReviewedCriterionScore(trace),
            Succeeded: trace.Status is "ran" or "unchanged" or "advisory",
            Status: trace.Status,
            ErrorClass: null), ct);
    }

    /// <summary>The mean criterion band, a stable single number for "score before/after the reviewer".</summary>
    private static decimal? MeanCriterionScore(IReadOnlyDictionary<string, int>? scores)
        => scores is { Count: > 0 }
            ? Math.Round((decimal)scores.Values.Sum() / scores.Count, 2)
            : null;

    /// <summary>The mean band after the reviewer's (at most one-band) moves are applied.</summary>
    private static decimal? ReviewedCriterionScore(SpeakingReviewTrace trace)
    {
        if (trace.PrimaryScores.Count == 0) return null;
        var final = trace.PrimaryScores.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        foreach (var change in trace.Changes) final[change.Criterion] = change.To;
        return MeanCriterionScore(final);
    }
}
