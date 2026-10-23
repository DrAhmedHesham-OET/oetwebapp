using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Indexing;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin evidence for embedding spend (owner order 23 Oct 2026): what the embeddings provider was called for, how often,
/// how many tokens, and what is still waiting to be embedded.
///
///   GET /v1/admin/ai/embeddings/usage?days=7
///
/// Read-only, on demand, calls no provider and writes nothing. The split by source comes from the <c>src=</c> tag
/// <see cref="EmbeddingService"/> writes into each call's policy trace (<see cref="EmbeddingPurpose"/>); calls made before
/// that tag existed appear as <c>other</c>. Costs are the INTERNAL estimate (billed tokens x the provider row's price); the
/// provider's own dashboard is the only record of what was actually charged.
/// </summary>
public static class EmbeddingUsageAdminEndpoints
{
    /// <summary>Voyage's published free allowance per account for the Voyage 4 models (docs.voyageai.com/docs/pricing); admin tunable ai.voyage_free_tokens_millions.</summary>
    private static long VoyageFreeTokens => Tunables.AiVoyageFreeTokensMillions.Value * 1_000_000L;

    public static IEndpointRouteBuilder MapEmbeddingUsageAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/admin/ai/embeddings/usage", async (
                int? days,
                LearnerDbContext db,
                ICompanionVectorRepair companion,
                IStoredEmbeddingRepair stored,
                CancellationToken ct) =>
            {
                var windowDays = Math.Clamp(days ?? 7, 1, 14);
                var now = DateTimeOffset.UtcNow;
                var since = now.AddDays(-windowDays);

                var embeddings = db.AiUsageRecords.AsNoTracking()
                    .Where(r => r.FeatureCode == AiFeatureCodes.EmbeddingsGenerate);

                // Grouped by the policy trace in the database (a few dozen distinct values), parsed afterwards.
                var grouped = await embeddings
                    .Where(r => r.CreatedAt >= since)
                    .GroupBy(r => new { r.ProviderId, r.PolicyTrace, r.Outcome })
                    .Select(g => new
                    {
                        g.Key.ProviderId,
                        g.Key.PolicyTrace,
                        g.Key.Outcome,
                        Calls = g.Count(),
                        Tokens = g.Sum(x => (long)x.PromptTokens),
                        Cost = g.Sum(x => x.CostEstimateUsd),
                    })
                    .ToListAsync(ct);

                var bySource = grouped
                    .GroupBy(g => SourceOf(g.PolicyTrace), StringComparer.Ordinal)
                    .Select(g => new
                    {
                        source = g.Key,
                        calls = g.Sum(x => x.Calls),
                        failedCalls = g.Where(x => x.Outcome != AiCallOutcome.Success).Sum(x => x.Calls),
                        tokens = g.Sum(x => x.Tokens),
                        estimatedCostUsd = g.Sum(x => x.Cost),
                    })
                    .OrderByDescending(x => x.calls)
                    .ToList();

                // Why calls failed: the stored error code, per source (http_429, http_401, timeout, ...).
                var failureReasons = (await embeddings
                        .Where(r => r.CreatedAt >= since && r.Outcome != AiCallOutcome.Success)
                        .GroupBy(r => new { r.PolicyTrace, r.ErrorCode })
                        .Select(g => new { g.Key.PolicyTrace, g.Key.ErrorCode, Calls = g.Count() })
                        .ToListAsync(ct))
                    .GroupBy(x => new { Source = SourceOf(x.PolicyTrace), Code = x.ErrorCode ?? "unknown" })
                    .Select(g => new { source = g.Key.Source, errorCode = g.Key.Code, calls = g.Sum(x => x.Calls) })
                    .OrderByDescending(x => x.calls)
                    .ToList();

                var byProvider = grouped
                    .GroupBy(g => g.ProviderId ?? "unknown", StringComparer.Ordinal)
                    .Select(g => new
                    {
                        providerId = g.Key,
                        calls = g.Sum(x => x.Calls),
                        tokens = g.Sum(x => x.Tokens),
                        estimatedCostUsd = g.Sum(x => x.Cost),
                    })
                    .OrderByDescending(x => x.calls)
                    .ToList();

                // One small query per UTC day, each on the (FeatureCode, CreatedAt) index.
                var perDay = new List<object>(windowDays);
                for (var i = windowDays - 1; i >= 0; i--)
                {
                    var start = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-i);
                    var end = start.AddDays(1);
                    var day = await embeddings
                        .Where(r => r.CreatedAt >= start && r.CreatedAt < end)
                        .GroupBy(_ => 1)
                        .Select(g => new
                        {
                            calls = g.Count(),
                            tokens = g.Sum(x => (long)x.PromptTokens),
                            estimatedCostUsd = g.Sum(x => x.CostEstimateUsd),
                        })
                        .FirstOrDefaultAsync(ct);
                    perDay.Add(new
                    {
                        day = start.ToString("yyyy-MM-dd"),
                        calls = day?.calls ?? 0,
                        tokens = day?.tokens ?? 0L,
                        estimatedCostUsd = day?.estimatedCostUsd ?? 0m,
                    });
                }

                var voyage = await db.AiUsageRecords.AsNoTracking()
                    .Where(r => r.ProviderId == VoyageProviderDefaults.ProviderCode && r.Outcome == AiCallOutcome.Success)
                    .GroupBy(_ => 1)
                    .Select(g => new
                    {
                        Calls = g.Count(),
                        Tokens = g.Sum(x => (long)x.PromptTokens),
                        Cost = g.Sum(x => x.CostEstimateUsd),
                    })
                    .FirstOrDefaultAsync(ct);
                var voyageTokens = voyage?.Tokens ?? 0L;
                var voyageCost = voyage?.Cost ?? 0m;
                var billableShare = voyageTokens > VoyageFreeTokens ? (decimal)(voyageTokens - VoyageFreeTokens) / voyageTokens : 0m;

                var companionHealth = await companion.GetHealthAsync(ct);
                var storedHealth = await stored.GetHealthAsync(ct);

                return Results.Ok(new
                {
                    windowDays,
                    sinceUtc = since,
                    totals = new
                    {
                        calls = grouped.Sum(x => x.Calls),
                        failedCalls = grouped.Where(x => x.Outcome != AiCallOutcome.Success).Sum(x => x.Calls),
                        tokens = grouped.Sum(x => x.Tokens),
                        estimatedCostUsd = grouped.Sum(x => x.Cost),
                    },
                    bySource,
                    byProvider,
                    failureReasons,
                    perDay,
                    voyageAllTime = new
                    {
                        calls = voyage?.Calls ?? 0,
                        tokens = voyageTokens,
                        internalEstimateUsd = voyageCost,
                        publishedFreeAllowanceTokens = VoyageFreeTokens,
                        freeAllowanceRemainingTokens = Math.Max(0L, VoyageFreeTokens - voyageTokens),
                        estimatedBillableUsdAfterFreeAllowance = Math.Round(voyageCost * billableShare, 4),
                        note = "Internal estimate = billed tokens x the provider row's price. The Voyage dashboard is the only record of what was actually charged; the free allowance is Voyage's published figure for the Voyage 4 models and may differ for this account.",
                    },
                    pending = new
                    {
                        companionKnowledge = new { companionHealth.Chunks, companionHealth.Semantic, companionHealth.Unverified, companionHealth.WithoutVector },
                        codebase = storedHealth.Codebase,
                        writingScenarios = storedHealth.WritingScenarios,
                        recordings = storedHealth.Recordings,
                        model = storedHealth.Label,
                    },
                    backoff = BackgroundEmbeddingGate.Waiting(now)
                        .Select(w => new { job = w.Job, failures = w.Failures, retryAt = w.RetryAt })
                        .ToList(),
                    settings = new
                    {
                        backgroundEmbeddingEnabled = Tunables.AiBackgroundEmbeddingEnabled.Value,
                        backgroundEmbeddingIntervalMinutes = Tunables.SamiIndexCycleMinutes.Value,
                        codebaseIndexIntervalHours = Tunables.AiIndexReindexHours.Value,
                    },
                });
            })
            .RequireAuthorization("AdminAiConfig");

        return app;
    }

    /// <summary>"embeddings.n=20;src=codebase.repair" gives "codebase.repair"; no tag gives "other".</summary>
    internal static string SourceOf(string? policyTrace)
    {
        const string marker = "src=";
        var at = policyTrace?.IndexOf(marker, StringComparison.Ordinal) ?? -1;
        if (at < 0) return "other";
        var rest = policyTrace![(at + marker.Length)..];
        var end = rest.IndexOf(';');
        var name = (end < 0 ? rest : rest[..end]).Trim();
        return name.Length == 0 ? "other" : name;
    }
}
