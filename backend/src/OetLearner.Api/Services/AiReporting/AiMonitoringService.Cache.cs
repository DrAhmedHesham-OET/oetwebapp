using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiReporting;

// Cache effectiveness (cache programme 2026-10-24). Read-only: it reads the usage ledger and the result-cache counters
// and writes nothing, and a cache hit is never a usage row. It measures; it never changes a route, a budget, a credit, a
// quota, the credit guard or subscription rotation, and it never skips or reorders the Claude Max hop.
public sealed partial class AiMonitoringService
{
    private const string CacheAttributionPaidApi = "paid_api";
    private const string CacheAttributionSubscription = "subscription";
    private const string CacheAttributionOther = "other";

    // The default prompt-cache lifetime the platform requests: 5 minutes (a feature on the admin 1-hour list asks for 1 hour).
    private const long CacheCadenceBucketSeconds = 300;

    private sealed record CadenceRow(string FeatureCode, string? Model, string Hash, DateTimeOffset At);

    public async Task<CacheEffectivenessReport> BuildCacheAsync(
        string window, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var cap = Tunables.AiLeftMonitorUsageRowCap.Value;

        // Successful calls only: a refused or failed call reports no cache tokens, and a failed attempt retried with the
        // same prompt is not a repeated request.
        var calls = db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CreatedAt >= start && r.CreatedAt < end && r.Outcome == AiCallOutcome.Success && r.ProviderId != null);

        var groups = await calls
            .GroupBy(r => new { r.FeatureCode, r.ProviderId, r.Model })
            .Select(g => new
            {
                g.Key.FeatureCode,
                ProviderId = g.Key.ProviderId!,
                g.Key.Model,
                Calls = (long)g.Count(),
                Uncached = g.Sum(x => (long)x.PromptTokens),
                Write = g.Sum(x => (long)(x.CacheWriteTokens ?? 0)),
                // Writes of calls recorded as 1-hour writes (billed class ends _1h): priced above the 5-minute write in the saving.
                Write1h = g.Sum(x => x.BilledTokenClass != null && x.BilledTokenClass.Contains("1h") ? (long)(x.CacheWriteTokens ?? 0) : 0L),
                Read = g.Sum(x => (long)(x.CacheReadTokens ?? 0)),
                Hashed = (long)g.Count(x => x.SystemPromptHash != null && x.UserPromptHash != null),
                Prefixes = g.Select(x => x.SystemPromptHash).Distinct().Count(),
            })
            .ToListAsync(ct);

        // Identical (system prompt, user prompt) pairs seen more than once in the window, per feature. This is what decides
        // whether any result cache could ever pay off, so it is counted across every route of the feature.
        var repeats = await calls
            .Where(r => r.SystemPromptHash != null && r.UserPromptHash != null)
            .GroupBy(r => new { r.FeatureCode, r.SystemPromptHash, r.UserPromptHash })
            .Where(g => g.Count() > 1)
            .Select(g => new { g.Key.FeatureCode, N = g.Count() })
            .ToListAsync(ct);
        var repeatedByFeature = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var repeat in repeats)
        {
            repeatedByFeature[repeat.FeatureCode] = (repeatedByFeature.TryGetValue(repeat.FeatureCode, out var seen) ? seen : 0L) + (repeat.N - 1);
        }

        // How often one fixed prompt start is called inside the same 5-minute window. Paid API only (the one route whose
        // cache counters are attributable); newest rows first, bounded by the monitoring scan limit.
        var sample = await calls
            .Where(r => r.ProviderId == AiPipelineDefaults.ClaudeApiProvider && r.SystemPromptHash != null)
            .OrderByDescending(r => r.CreatedAt)
            .Take(cap)
            .Select(r => new CadenceRow(r.FeatureCode, r.Model, r.SystemPromptHash!, r.CreatedAt))
            .ToListAsync(ct);
        var cadence = sample
            .GroupBy(s => (s.FeatureCode, s.Model, s.Hash, Bucket: s.At.ToUnixTimeSeconds() / CacheCadenceBucketSeconds))
            .GroupBy(g => (g.Key.FeatureCode, g.Key.Model))
            .ToDictionary(g => g.Key, g => (double)g.Sum(x => x.Count()) / g.Count());

        // A route is listed when it reported cache tokens, or when it is the paid API (so "reached the API but cached
        // nothing" is visible). Other providers without cache counters appear only in the feature table.
        var lines = groups
            .Where(x => x.Write + x.Read > 0 || x.ProviderId == AiPipelineDefaults.ClaudeApiProvider)
            .Select(x => CacheLineOf(
                x.FeatureCode, x.ProviderId, x.Model, x.Calls, x.Uncached, x.Write, x.Write1h, x.Read, x.Prefixes,
                cadence.TryGetValue((x.FeatureCode, x.Model), out var perPrefix) ? perPrefix : (double?)null))
            .OrderBy(l => l.Attribution == CacheAttributionPaidApi ? 0 : 1)
            .ThenByDescending(l => l.CacheReadTokens + l.CacheWriteTokens)
            .ThenByDescending(l => l.Calls)
            .ToList();

        var features = groups
            .GroupBy(x => x.FeatureCode, StringComparer.Ordinal)
            .Select(g =>
            {
                var total = g.Sum(x => x.Calls);
                var api = g.Where(x => x.ProviderId == AiPipelineDefaults.ClaudeApiProvider).Sum(x => x.Calls);
                var hashed = g.Sum(x => x.Hashed);
                var repeated = repeatedByFeature.TryGetValue(g.Key, out var again) ? again : 0L;
                return new CacheFeatureLine(g.Key, total, api, Pct(api, total), hashed, repeated, Pct(repeated, hashed));
            })
            .OrderByDescending(f => f.RepeatedCalls)
            .ThenByDescending(f => f.Calls)
            .ToList();

        var paid = lines.Where(l => l.Attribution == CacheAttributionPaidApi).ToList();
        var paidUncached = paid.Sum(l => l.UncachedInputTokens);
        var paidWrite = paid.Sum(l => l.CacheWriteTokens);
        var paidRead = paid.Sum(l => l.CacheReadTokens);

        // Share of the calls that reached the paid API, over the features that used it at all: the credit guard can keep
        // the API out of grading, and this shows how much of a feature it actually served.
        var apiFeatures = features.Where(f => f.PaidApiCalls > 0).ToList();
        var hashedCalls = features.Sum(f => f.HashedCalls);
        var repeatedCalls = features.Sum(f => f.RepeatedCalls);

        var totals = new CacheEffectivenessTotals(
            PaidApiCalls: paid.Sum(l => l.Calls),
            PaidApiSharePct: Pct(apiFeatures.Sum(f => f.PaidApiCalls), apiFeatures.Sum(f => f.Calls)),
            UncachedInputTokens: paidUncached,
            CacheWriteTokens: paidWrite,
            CacheReadTokens: paidRead,
            HitRatioPct: Pct(paidRead, paidUncached + paidWrite + paidRead),
            NetSavingUsd: Math.Round(paid.Sum(l => l.NetSavingUsd ?? 0m), 4),
            WritesWithoutReadsLines: paid.Count(l => l.WritesWithoutReads),
            NotAttributableCalls: lines.Where(l => l.Attribution == CacheAttributionSubscription).Sum(l => l.Calls),
            HashedCalls: hashedCalls,
            RepeatedCalls: repeatedCalls,
            RepeatedSharePct: Pct(repeatedCalls, hashedCalls));

        var resultCache = await ResultCacheSavingsAsync(start, end, cap, ct);

        return new CacheEffectivenessReport(
            Window: window,
            From: start,
            To: end,
            Totals: totals,
            Lines: lines,
            Features: features,
            ResultCache: resultCache,
            ResultCacheEstimatedSavingUsd: Math.Round(resultCache.Sum(r => r.EstimatedAvoidedUsd ?? 0m), 4),
            CadenceSampled: sample.Count >= cap,
            RateCardVerifiedOn: AiModelRateCard.VerifiedOn,
            Notes:
            [
                "Successful calls only. Refused, failed and cancelled calls report no cache tokens.",
                "Prompt-cache figures are attributable only on the paid Anthropic API. Claude Max and Codex subscription routes report the command-line tool's own prompt, so they are shown for information and left out of the saving and the writes-without-reads flag.",
                $"Saving is priced from the model rate card (verified {AiModelRateCard.VerifiedOn}) as cache-read tokens times (input price minus cache-read price), minus cache-write tokens times the write premium (1-hour writes at the 1-hour write price). An estimate, not a charge.",
                "Result-cache savings are an estimate, not a charge: times served multiplied by the median cost of that feature's paid calls in the window. Counts are lifetime for each stored result served in the window, so a short window can over-count.",
            ]);
    }

    private static CacheEffectivenessLine CacheLineOf(
        string featureCode, string providerId, string? model, long calls,
        long uncached, long write, long write1h, long read, int prefixes, double? callsPerPrefix)
    {
        var attribution = providerId == AiPipelineDefaults.ClaudeApiProvider ? CacheAttributionPaidApi
            : SubscriptionAccountGroups.GroupOf(providerId) is not null ? CacheAttributionSubscription
            : CacheAttributionOther;
        var attributable = attribution == CacheAttributionPaidApi;

        decimal? saving = null;
        if (attributable && AiModelRateCard.TryGet(model, out var rate))
        {
            // A 1-hour write costs the input price times the admin multiplier, not the 5-minute write price.
            saving = Math.Round(
                (read * (rate.InputPer1k - rate.CacheReadPer1k)
                    - (write - write1h) * (rate.CacheWritePer1k - rate.InputPer1k)
                    - write1h * rate.InputPer1k * (AiUsageLedger.LongWriteMultiplier - 1m)) / 1000m, 4);
        }

        string? note = attribution switch
        {
            CacheAttributionSubscription => "Not attributable: a subscription route measures the command-line tool's own prompt, so it is left out of the saving and the writes-without-reads flag.",
            CacheAttributionOther => "No rate card for this route, so no saving is estimated.",
            _ when write + read == 0 => "Calls reached the paid API but no cache tokens were reported, so nothing was cached.",
            _ when saving is null => "No rate card entry for this model, so no saving is estimated.",
            _ when write1h > 0 => "Includes 1-hour cache writes, priced at the 1-hour write price. They pay off only when reads follow over the hour, so judge this line over a window of several hours, not minutes.",
            _ => null,
        };

        return new CacheEffectivenessLine(
            FeatureCode: featureCode,
            ProviderId: providerId,
            Model: model,
            Attribution: attribution,
            Calls: calls,
            UncachedInputTokens: uncached,
            CacheWriteTokens: write,
            CacheReadTokens: read,
            HitRatioPct: Pct(read, uncached + write + read),
            DistinctPrefixes: prefixes,
            CallsPerPrefixPer5Min: attributable && callsPerPrefix is { } c ? Math.Round(c, 2) : null,
            NetSavingUsd: saving,
            WritesWithoutReads: attributable && write > 0 && read == 0,
            Note: note);
    }

    // AiResultCaches.ServedCount is a lifetime counter per stored result, so the figure covers every result that was served
    // in the window (LastServedAt), not only the serves inside it.
    private async Task<List<ResultCacheSavingLine>> ResultCacheSavingsAsync(
        DateTimeOffset start, DateTimeOffset end, int cap, CancellationToken ct)
    {
        var served = await db.AiResultCaches.AsNoTracking()
            .Where(e => e.ServedCount > 0 && e.LastServedAt >= start)
            .GroupBy(e => e.FeatureCode)
            .Select(g => new { FeatureCode = g.Key, Entries = g.Count(), Served = g.Sum(x => (long)x.ServedCount) })
            .ToListAsync(ct);
        if (served.Count == 0) return [];

        var featureCodes = served.Select(s => s.FeatureCode).ToList();
        var costRows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => featureCodes.Contains(r.FeatureCode) && r.CreatedAt >= start && r.CreatedAt < end
                && r.Outcome == AiCallOutcome.Success && r.ProviderId != null)
            .OrderByDescending(r => r.CreatedAt)
            .Take(cap)
            .Select(r => new { r.FeatureCode, r.ProviderId, Cost = r.CalculatedCostUsd ?? r.CostEstimateUsd })
            .ToListAsync(ct);

        // A subscription call is not a cash cost and a zero-cost row has no price, so neither sets the typical cost.
        var typicalCost = costRows
            .Where(c => c.Cost > 0m && SubscriptionAccountGroups.GroupOf(c.ProviderId) is null)
            .GroupBy(c => c.FeatureCode, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var sorted = g.Select(x => x.Cost).OrderBy(x => x).ToList();
                    return sorted[sorted.Count / 2];
                },
                StringComparer.Ordinal);

        return served
            .Select(s =>
            {
                decimal? typical = typicalCost.TryGetValue(s.FeatureCode, out var cost) ? cost : (decimal?)null;
                return new ResultCacheSavingLine(
                    s.FeatureCode,
                    s.Entries,
                    s.Served,
                    typical is { } t ? Math.Round(t, 4) : null,
                    typical is { } m ? Math.Round(m * s.Served, 4) : null);
            })
            .OrderByDescending(l => l.EstimatedAvoidedUsd ?? 0m)
            .ThenByDescending(l => l.TimesServed)
            .ToList();
    }
}
