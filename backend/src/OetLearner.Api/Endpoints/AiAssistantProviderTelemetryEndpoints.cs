using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin-only provider/model comparison for the AI assistant ("Sami"):
/// <c>GET /v1/admin/ai-assistant/stats/providers</c>.
///
/// <para>
/// Every figure is aggregated from real <see cref="AiUsageRecord"/> rows (one
/// row per physical provider call). Nothing is estimated or invented: a metric
/// with no underlying samples is returned as <c>null</c>, never as <c>0</c>,
/// because a zero reads as "measured and fine".
/// </para>
///
/// <para>
/// Aggregation happens in memory over a bounded projection (most recent
/// <see cref="SampleLimit"/> rows in the window). <c>sampleCapped</c> says when
/// the window held more rows than that, and <c>coveredFrom</c> then reports the
/// timestamp of the oldest row actually counted. Percentiles use the
/// nearest-rank method over successful calls only; failed and refused calls
/// carry no meaningful latency.
/// </para>
///
/// <para>
/// Authorisation is the same <c>AdminAiConfig</c> policy as the rest of
/// <c>/v1/admin/ai-assistant</c>. Read-only; no audit row; no existing endpoint
/// or table is touched.
/// </para>
/// </summary>
public static class AiAssistantProviderTelemetryEndpoints
{
    private const int SampleLimit = 20_000;
    private const int RecentLimit = 100;
    private const int TopErrorLimit = 5;

    /// <summary>
    /// Feature codes whose usage rows belong to the assistant. Mirrors the private
    /// <c>AiAssistantEndpoints.AssistantFeatureCodes</c> (admin/expert/learner) and
    /// adds the companion chat and action codes so a call routed under either is
    /// not silently dropped from the comparison.
    /// </summary>
    private static readonly string[] TelemetryFeatureCodes =
    [
        AiFeatureCodes.AiAssistantAdmin,
        AiFeatureCodes.AiAssistantExpert,
        AiFeatureCodes.AiAssistantLearner,
        AiFeatureCodes.CompanionChat,
        AiFeatureCodes.CompanionAction,
    ];

    public static IEndpointRouteBuilder MapAiAssistantProviderTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai-assistant")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser")
            .WithTags("AI Assistant Admin");

        group.MapGet("/stats/providers", async (
            LearnerDbContext db,
            CancellationToken ct,
            int days = 30,
            string? featureCode = null,
            string? providerId = null,
            string? model = null) =>
        {
            var windowDays = Math.Clamp(days, 1, 365);
            var now = DateTimeOffset.UtcNow;
            // Same window arithmetic as /stats/analytics: N whole UTC days ending today.
            var windowStart = new DateTimeOffset(
                now.UtcDateTime.Date.AddDays(-(windowDays - 1)), TimeSpan.Zero);

            string[] codes = TelemetryFeatureCodes;
            if (!string.IsNullOrWhiteSpace(featureCode))
            {
                var wanted = featureCode.Trim();
                if (!TelemetryFeatureCodes.Contains(wanted, StringComparer.Ordinal))
                {
                    throw ApiException.Validation(
                        "AI_TELEMETRY_FEATURE_CODE_UNKNOWN",
                        "featureCode must be one of: " + string.Join(", ", TelemetryFeatureCodes) + ".");
                }
                codes = [wanted];
            }

            var query = db.AiUsageRecords
                .AsNoTracking()
                .Where(r => r.CreatedAt >= windowStart && codes.Contains(r.FeatureCode));

            if (!string.IsNullOrWhiteSpace(providerId))
            {
                var wantedProvider = providerId.Trim();
                query = query.Where(r => r.ProviderId == wantedProvider);
            }

            if (!string.IsNullOrWhiteSpace(model))
            {
                var wantedModel = model.Trim();
                query = query.Where(r => r.Model == wantedModel);
            }

            // One extra row tells us whether the window overflowed the sample cap
            // without a second COUNT query.
            var rows = await query
                .OrderByDescending(r => r.CreatedAt)
                .Take(SampleLimit + 1)
                .Select(r => new
                {
                    r.ProviderId,
                    r.Model,
                    r.Outcome,
                    r.ErrorCode,
                    r.LatencyMs,
                    r.PromptTokens,
                    r.CompletionTokens,
                    Cost = r.CalculatedCostUsd ?? r.CostEstimateUsd,
                    r.CreatedAt,
                })
                .ToListAsync(ct);

            var sampleCapped = rows.Count > SampleLimit;
            if (sampleCapped) rows.RemoveAt(rows.Count - 1);

            var providers = rows
                .GroupBy(r => new { r.ProviderId, r.Model })
                .Select(g =>
                {
                    var calls = g.Count();
                    var successes = g.Count(x => x.Outcome == AiCallOutcome.Success);
                    var latencies = g
                        .Where(x => x.Outcome == AiCallOutcome.Success)
                        .Select(x => x.LatencyMs)
                        .OrderBy(x => x)
                        .ToArray();

                    return new
                    {
                        providerId = g.Key.ProviderId,
                        model = g.Key.Model,
                        calls,
                        successes,
                        failures = calls - successes,
                        successRate = calls == 0 ? (double?)null : (double)successes / calls,
                        latencySamples = latencies.Length,
                        avgLatencyMs = latencies.Length == 0 ? (double?)null : Math.Round(latencies.Average(), 1),
                        p50LatencyMs = Percentile(latencies, 0.50),
                        p95LatencyMs = Percentile(latencies, 0.95),
                        inputTokens = g.Sum(x => (long)x.PromptTokens),
                        outputTokens = g.Sum(x => (long)x.CompletionTokens),
                        costUsd = Math.Round(g.Sum(x => x.Cost), 6),
                        topErrors = g
                            .Where(x => x.Outcome != AiCallOutcome.Success)
                            .GroupBy(x => new { x.ErrorCode, x.Outcome })
                            .Select(e => new
                            {
                                errorCode = e.Key.ErrorCode,
                                outcome = e.Key.Outcome.ToString(),
                                count = e.Count(),
                            })
                            .OrderByDescending(e => e.count)
                            .ThenBy(e => e.errorCode, StringComparer.Ordinal)
                            .Take(TopErrorLimit)
                            .ToArray(),
                        firstCallAt = g.Min(x => x.CreatedAt),
                        lastCallAt = g.Max(x => x.CreatedAt),
                    };
                })
                .OrderByDescending(p => p.calls)
                .ThenBy(p => p.providerId, StringComparer.Ordinal)
                .ThenBy(p => p.model, StringComparer.Ordinal)
                .ToArray();

            // Full row detail only for the latest page; the aggregation projection
            // above deliberately omits the long trace columns.
            var recentRows = await query
                .OrderByDescending(r => r.CreatedAt)
                .Take(RecentLimit)
                .Select(r => new
                {
                    r.Id,
                    r.CreatedAt,
                    r.ProviderId,
                    r.Model,
                    r.FeatureCode,
                    r.LatencyMs,
                    r.PromptTokens,
                    r.CompletionTokens,
                    Cost = r.CalculatedCostUsd ?? r.CostEstimateUsd,
                    r.Outcome,
                    r.ErrorCode,
                    r.PolicyTrace,
                    r.FailoverTrace,
                })
                .ToListAsync(ct);

            var recent = recentRows
                .Select(r => new
                {
                    id = r.Id,
                    createdAt = r.CreatedAt,
                    providerId = r.ProviderId,
                    model = r.Model,
                    featureCode = r.FeatureCode,
                    latencyMs = r.LatencyMs,
                    inputTokens = r.PromptTokens,
                    outputTokens = r.CompletionTokens,
                    costUsd = Math.Round(r.Cost, 6),
                    outcome = r.Outcome.ToString(),
                    success = r.Outcome == AiCallOutcome.Success,
                    errorCode = r.ErrorCode,
                    policyTrace = r.PolicyTrace,
                    failoverTrace = r.FailoverTrace,
                })
                .ToArray();

            return Results.Ok(new
            {
                generatedAt = now,
                windowDays,
                windowStart,
                // When capped, the oldest counted row is the true start of coverage.
                coveredFrom = sampleCapped && rows.Count > 0 ? rows[^1].CreatedAt : windowStart,
                sampleCapped,
                sampleLimit = SampleLimit,
                featureCodes = codes,
                providers,
                recent,
            });
        });

        return app;
    }

    /// <summary>Nearest-rank percentile of an ascending-sorted array; null when empty.</summary>
    private static int? Percentile(int[] sortedAscending, double quantile)
    {
        if (sortedAscending.Length == 0) return null;
        var rank = (int)Math.Ceiling(quantile * sortedAscending.Length);
        return sortedAscending[Math.Clamp(rank - 1, 0, sortedAscending.Length - 1)];
    }
}
