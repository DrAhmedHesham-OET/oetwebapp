using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// List prices (USD per 1,000 tokens) for the Claude models the platform routes grading through
/// (owner directive 2026-10-10, cost transparency). The provider row's flat price is ONE number per
/// provider, so it priced every <c>anthropic</c> call at the row's default model (Sonnet-class,
/// $3/$15 per million) even when the pipeline sent <c>claude-opus-5-5</c> ($4/$20), and it ignored
/// prompt-cache tokens entirely although the grading prompts are cached. This card is the single
/// model-aware price source of the AI Pipelines dashboard, the promotional-credit ledger and the
/// credit guard. It is a REPORTING rate card: it never feeds per-call budget enforcement.
/// Cache write is the 5-minute ephemeral rate; the optional 1-hour lifetime (admin list ai.prompt_cache.long_ttl_features) is
/// priced at the input price times ai.prompt_cache.write_1h_multiplier, for the tokens the response reports as 1-hour writes.
/// </summary>
public static class AiModelRateCard
{
    public sealed record Rate(decimal InputPer1k, decimal OutputPer1k, decimal CacheWritePer1k, decimal CacheReadPer1k);

    /// <summary>Date the card was last checked against Anthropic's published API prices.</summary>
    public const string VerifiedOn = "2026-10-10";

    private static readonly Dictionary<string, Rate> Rates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude-opus-5-5"] = new(0.004m, 0.020m, 0.005m, 0.0002m),
        ["claude-opus-5"] = new(0.005m, 0.025m, 0.00625m, 0.0005m),
        ["claude-opus-4-8"] = new(0.005m, 0.025m, 0.00625m, 0.0005m),
        ["claude-opus-4-7"] = new(0.005m, 0.025m, 0.00625m, 0.0005m),
        ["claude-opus-4-6"] = new(0.005m, 0.025m, 0.00625m, 0.0005m),
        ["claude-sonnet-5-5"] = new(0.002m, 0.010m, 0.0025m, 0.0002m),
        ["claude-sonnet-5"] = new(0.002m, 0.010m, 0.0025m, 0.0002m),
        ["claude-sonnet-4-6"] = new(0.003m, 0.015m, 0.00375m, 0.0003m),
        ["claude-haiku-5-5"] = new(0.0001m, 0.0005m, 0.000125m, 0.00001m),
        ["claude-haiku-4-5"] = new(0.001m, 0.005m, 0.00125m, 0.0001m),
        ["claude-fable-5-1"] = new(0.010m, 0.050m, 0.0125m, 0.00025m),
        ["claude-fable-5"] = new(0.010m, 0.050m, 0.0125m, 0.00025m),
    };

    /// <summary>The built-in prices, used as the admin tunables' defaults (the per-1k input, output, cache write and cache read
    /// price of each model is editable in Admin &gt; Settings &gt; All backend tunables).</summary>
    internal static IReadOnlyDictionary<string, Rate> Defaults => Rates;

    public static bool TryGet(string? model, out Rate rate)
    {
        if (!string.IsNullOrWhiteSpace(model))
        {
            var key = model.Trim();
            if (Rates.TryGetValue(key, out var found))
            {
                rate = WithAdminPrices(key, found);
                return true;
            }

            // Anthropic serves models under dated snapshot ids ("claude-haiku-4-5-20251001") while the
            // card keys on the base family, so a trailing -YYYYMMDD suffix is stripped before giving up;
            // otherwise the call silently falls back to the stored estimate and the reconciliation's
            // rate-card check flags a priced model as unpriced (observed 10 Oct 2026).
            var dash = key.LastIndexOf('-');
            if (dash > 0 && key.Length - dash - 1 == 8
                && key[(dash + 1)..].All(char.IsDigit)
                && Rates.TryGetValue(key[..dash], out found))
            {
                rate = WithAdminPrices(key[..dash], found);
                return true;
            }
        }

        rate = null!;
        return false;
    }

    // The admin-edited prices replace the built-in ones; an untouched tunable returns the built-in value.
    private static Rate WithAdminPrices(string modelKey, Rate builtIn)
        => OetLearner.Api.Services.TunableConfig.Tunables.AiRateCardPrices.TryGetValue(modelKey, out var prices)
            ? builtIn with
            {
                InputPer1k = (decimal)prices.Input.Value,
                OutputPer1k = (decimal)prices.Output.Value,
                CacheWritePer1k = (decimal)prices.CacheWrite.Value,
                CacheReadPer1k = (decimal)prices.CacheRead.Value,
            }
            : builtIn;
}

/// <summary>What one call cost at list prices and which price source produced it (stored as the usage row's pricing version).</summary>
public readonly record struct AiCallPrice(decimal Usd, string? PricingVersion);

/// <summary>One (provider, model, feature) aggregate of <see cref="AiUsageRecord"/> rows.</summary>
public sealed record AiUsageGroup(
    string ProviderId,
    string? Model,
    string FeatureCode,
    long Calls,
    long Successes,
    long Retries,
    long PromptTokens,
    long CompletionTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    decimal StoredCostUsd,
    decimal LongWriteExtraUsd = 0m)
{
    public long Failures => Calls - Successes;

    /// <summary>
    /// What these calls cost at API list prices. A Claude model on the paid API, or on a subscription route
    /// (where it is the API-EQUIVALENT value, never a charge), is priced from <see cref="AiModelRateCard"/>
    /// over provider-reported tokens including the cache buckets. Any other provider keeps the stored
    /// per-call estimate, which is the best number the platform has for it. Calls that wrote the 1-hour prompt cache add
    /// <see cref="LongWriteExtraUsd"/>, so they keep the cost they were really priced at (see <see cref="LongWriteExtra"/>).
    /// </summary>
    public decimal PricedUsd
    {
        get
        {
            if (IsClaudeRoute(ProviderId) && AiModelRateCard.TryGet(Model, out var r))
            {
                return (PromptTokens * r.InputPer1k
                    + CompletionTokens * r.OutputPer1k
                    + CacheWriteTokens * r.CacheWritePer1k
                    + CacheReadTokens * r.CacheReadPer1k) / 1000m + LongWriteExtraUsd;
            }

            return StoredCostUsd;
        }
    }

    /// <summary>True when <see cref="PricedUsd"/> came from the model rate card, not a stored estimate.</summary>
    public bool FromRateCard => IsClaudeRoute(ProviderId) && AiModelRateCard.TryGet(Model, out _);

    public bool IsSubscription => SubscriptionAccountGroups.GroupOf(ProviderId) is not null;

    /// <summary>Money actually incurred per call: zero on a subscription route, the priced amount otherwise.</summary>
    public decimal IncrementalApiUsd => IsSubscription ? 0m : PricedUsd;

    /// <summary>One recorded call as a single-call group, so per-call views price exactly like the aggregate ledger
    /// (a Haiku call on the <c>anthropic</c> row is priced at Haiku rates, never at the row's Opus-class rate).</summary>
    public static AiUsageGroup OfRecord(AiUsageRecord r)
    {
        var providerId = r.ProviderId ?? string.Empty;
        var write = r.CacheWriteTokens ?? 0;
        var read = r.CacheReadTokens ?? 0;
        var stored = r.CalculatedCostUsd ?? r.CostEstimateUsd;
        return new AiUsageGroup(
            providerId, r.Model, r.FeatureCode, 1, r.Outcome == AiCallOutcome.Success ? 1 : 0, r.RetryCount,
            r.PromptTokens, r.CompletionTokens, write, read, stored,
            r.BilledTokenClass is not null && r.BilledTokenClass.Contains("1h", StringComparison.Ordinal)
                ? LongWriteExtra(providerId, r.Model, r.PromptTokens, r.CompletionTokens, write, read, stored)
                : 0m);
    }

    /// <summary>
    /// What calls that wrote Anthropic's 1-hour prompt cache cost beyond the group's 5-minute re-pricing: their stored cost
    /// (priced per physical call, with the 1-hour write price) minus the same tokens at the card's 5-minute write price. Such
    /// calls are recognised by a billed-token class ending in <c>_1h</c>, so no schema change is needed. 0 when the route is
    /// not priced from the card or the call has no stored price (it is then re-priced from its tokens as before).
    /// </summary>
    public static decimal LongWriteExtra(string providerId, string? model, long prompt, long completion, long write, long read, decimal storedUsd)
    {
        if (storedUsd <= 0m || !IsClaudeRoute(providerId) || !AiModelRateCard.TryGet(model, out var r)) return 0m;
        return storedUsd - (prompt * r.InputPer1k + completion * r.OutputPer1k + write * r.CacheWritePer1k + read * r.CacheReadPer1k) / 1000m;
    }

    public static bool IsClaudeRoute(string providerId) =>
        string.Equals(providerId, AiPipelineDefaults.ClaudeApiProvider, StringComparison.OrdinalIgnoreCase)
        || SubscriptionAccountGroups.GroupOf(providerId) == SubscriptionAccountGroups.ClaudeMax;
}

/// <summary>
/// The one place usage rows are aggregated and priced for the AI Pipelines page, the promotional-credit
/// ledger and the credit guard, so the three can never disagree about what a call cost.
/// </summary>
public static class AiUsageLedger
{
    /// <summary>Pricing-version tag of a call priced from the model rate card (the card's verification date).</summary>
    public static string RateCardPricingVersion => "ratecard-" + AiModelRateCard.VerifiedOn;

    /// <summary>Pricing-version tag of a call priced from the provider row's flat per-1k prices.</summary>
    public const string ProviderRowPricingVersion = "provider-row";

    /// <summary>
    /// The one per-call price estimate, shared by the gateway and the assistant gateway so the two cannot drift. A Claude
    /// route on the rate card is priced per MODEL including its cache write and read prices; any other provider by its row
    /// (see <see cref="PriceFromProviderRow"/>). A reporting estimate: it never limits a call.
    /// </summary>
    public static AiCallPrice PriceCall(string providerCode, string? model, OetLearner.Api.Services.Rulebook.AiUsage usage, AiProvider? providerRow)
        => TryPriceFromRateCard(providerCode, model, usage, out var price) ? price : PriceFromProviderRow(providerCode, providerRow, usage);

    /// <summary>True (with the price) when <paramref name="providerCode"/> is a Claude route whose model is on the rate card.
    /// A Claude model is priced from the card, not from the provider row's single flat rate, so a Haiku call on the shared
    /// <c>anthropic</c> row is never billed at Opus rates.</summary>
    public static bool TryPriceFromRateCard(string providerCode, string? model, OetLearner.Api.Services.Rulebook.AiUsage usage, out AiCallPrice price)
    {
        if (AiUsageGroup.IsClaudeRoute(providerCode) && AiModelRateCard.TryGet(model, out var rate))
        {
            // The response splits cache writes by lifetime: the 1-hour part costs the input price times the admin multiplier,
            // the rest the card's 5-minute write price. A call that used no 1-hour marker has no 1-hour part.
            var longWrite = Math.Clamp(usage.CacheWrite1hTokens, 0, Math.Max(usage.CacheWriteTokens, 0));
            price = new AiCallPrice(
                (usage.PromptTokens * rate.InputPer1k + usage.CompletionTokens * rate.OutputPer1k
                    + (usage.CacheWriteTokens - longWrite) * rate.CacheWritePer1k
                    + longWrite * rate.InputPer1k * LongWriteMultiplier
                    + usage.CacheReadTokens * rate.CacheReadPer1k) / 1000m,
                RateCardPricingVersion);
            return true;
        }

        price = default;
        return false;
    }

    /// <summary>The 1-hour cache-write price as a multiple of the model's input price (admin tunable, default 2).</summary>
    internal static decimal LongWriteMultiplier => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiPromptCacheWrite1hMultiplier.Value;

    /// <summary>
    /// Flat-row price: normal input tokens and cache write tokens at the row's prompt price, cached input tokens at that
    /// price times the admin share (<see cref="CachedInputShare"/>, 100 % unless an admin lowers it). An unknown row is free,
    /// as before. <see cref="OetLearner.Api.Services.Rulebook.AiUsage.PromptTokens"/> excludes the cache buckets, so with the
    /// default share the cost of a call equals what it was when the cached tokens were still inside the prompt total.
    /// </summary>
    public static AiCallPrice PriceFromProviderRow(string providerCode, AiProvider? providerRow, OetLearner.Api.Services.Rulebook.AiUsage usage)
    {
        if (providerRow is null) return new AiCallPrice(0m, null);

        var promptCost = providerRow.PricePer1kPromptTokens
            * (usage.PromptTokens + usage.CacheWriteTokens + usage.CacheReadTokens * CachedInputShare(providerCode)) / 1000m;
        var completionCost = providerRow.PricePer1kCompletionTokens * usage.CompletionTokens / 1000m;
        return new AiCallPrice(promptCost + completionCost, ProviderRowPricingVersion);
    }

    /// <summary>The fraction (0 to 1) of the normal input price that cached input tokens cost on this provider, from the admin
    /// list <c>ai.cache.cached_input_percent_by_provider</c>; 1 when the provider is not listed or its item is malformed.</summary>
    public static decimal CachedInputShare(string providerCode)
    {
        foreach (var item in OetLearner.Api.Services.TunableConfig.Tunables.AiCacheCachedInputPercentByProvider.Value)
        {
            var eq = item.IndexOf('=');
            if (eq <= 0 || !string.Equals(item[..eq].Trim(), providerCode, StringComparison.OrdinalIgnoreCase)) continue;
            if (decimal.TryParse(item[(eq + 1)..].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
                && percent is >= 0m and <= 100m)
                return percent / 100m;
        }

        return 1m;
    }

    public static async Task<List<AiUsageGroup>> LoadGroupsAsync(
        LearnerDbContext db,
        DateTimeOffset? since,
        DateTimeOffset? until,
        string? providerCode,
        CancellationToken ct,
        Expression<Func<AiUsageRecord, bool>>? extraFilter = null)
    {
        var q = db.AiUsageRecords.AsNoTracking().Where(r => r.ProviderId != null);
        if (since is { } sinceAt) q = q.Where(r => r.CreatedAt >= sinceAt);
        if (until is { } untilAt) q = q.Where(r => r.CreatedAt < untilAt);
        if (!string.IsNullOrEmpty(providerCode)) q = q.Where(r => r.ProviderId == providerCode);
        if (extraFilter is not null) q = q.Where(extraFilter);

        var rows = await q
            .GroupBy(r => new { r.ProviderId, r.Model, r.FeatureCode })
            .Select(g => new
            {
                ProviderId = g.Key.ProviderId!,
                g.Key.Model,
                g.Key.FeatureCode,
                Calls = (long)g.Count(),
                Successes = (long)g.Count(x => x.Outcome == AiCallOutcome.Success),
                Retried = (long)g.Count(x => x.AttemptNumber > 1),
                RetryCount = g.Sum(x => (long)x.RetryCount),
                PromptTokens = g.Sum(x => (long)x.PromptTokens),
                CompletionTokens = g.Sum(x => (long)x.CompletionTokens),
                CacheWrite = g.Sum(x => (long)(x.CacheWriteTokens ?? 0)),
                CacheRead = g.Sum(x => (long)(x.CacheReadTokens ?? 0)),
                Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd),
            })
            .ToListAsync(ct);

        // Calls that wrote the 1-hour prompt cache (billed class ends _1h) keep the cost they were really priced at instead of
        // being re-priced at the 5-minute write price. A separate, fail-soft query: if it cannot run, those calls price at the
        // 5-minute write price and every other figure (and the credit guard) is unaffected.
        var longExtra = new Dictionary<(string ProviderId, string? Model, string FeatureCode), decimal>();
        try
        {
            var longGroups = await q
                .Where(r => r.BilledTokenClass != null && r.BilledTokenClass.Contains("1h"))
                .GroupBy(r => new { r.ProviderId, r.Model, r.FeatureCode })
                .Select(g => new
                {
                    ProviderId = g.Key.ProviderId!,
                    g.Key.Model,
                    g.Key.FeatureCode,
                    Prompt = g.Sum(x => (long)x.PromptTokens),
                    Completion = g.Sum(x => (long)x.CompletionTokens),
                    Write = g.Sum(x => (long)(x.CacheWriteTokens ?? 0)),
                    Read = g.Sum(x => (long)(x.CacheReadTokens ?? 0)),
                    Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd),
                })
                .ToListAsync(ct);
            foreach (var l in longGroups)
                longExtra[(l.ProviderId, l.Model, l.FeatureCode)] =
                    AiUsageGroup.LongWriteExtra(l.ProviderId, l.Model, l.Prompt, l.Completion, l.Write, l.Read, l.Cost);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Left empty on purpose: see the comment above.
            _ = ex;
        }

        return rows.Select(r => new AiUsageGroup(
            r.ProviderId, r.Model, r.FeatureCode, r.Calls, r.Successes, r.Retried + r.RetryCount,
            r.PromptTokens, r.CompletionTokens, r.CacheWrite, r.CacheRead, r.Cost,
            longExtra.TryGetValue((r.ProviderId, r.Model, r.FeatureCode), out var extra) ? extra : 0m)).ToList();
    }

    /// <summary>Total priced spend of one provider between two instants (null = open ended).</summary>
    public static async Task<decimal> SpendUsdAsync(
        LearnerDbContext db,
        string providerCode,
        DateTimeOffset? since,
        DateTimeOffset? until,
        CancellationToken ct)
    {
        var groups = await LoadGroupsAsync(db, since, until, providerCode, ct);
        return groups.Sum(g => g.PricedUsd);
    }
}
