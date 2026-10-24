namespace OetLearner.Api.Services.AiReporting;

// Payloads of the Cache effectiveness report (cache programme 2026-10-24). Read-only evidence built from the usage
// ledger (AiUsageRecords) and the result-cache counters (AiResultCaches). Nothing here is a charge, and nothing here
// feeds a budget, a credit, a quota, the credit guard or subscription rotation. A missing figure is null (shown as "-"),
// never an invented zero.

/// <summary>
/// One feature x route x model line. <see cref="Attribution"/> is <c>paid_api</c> (the Anthropic API, whose cache
/// counters measure this platform's own prompts), <c>subscription</c> (Claude Max / Codex: the counters measure the
/// command-line tool's own prompt, so they are NOT attributable and are left out of the saving and the
/// writes-without-reads flag) or <c>other</c> (a route that reported cache tokens but has no rate card here).
/// </summary>
public sealed record CacheEffectivenessLine(
    string FeatureCode,
    string ProviderId,
    string? Model,
    string Attribution,
    long Calls,
    long UncachedInputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    double? HitRatioPct,
    int DistinctPrefixes,
    double? CallsPerPrefixPer5Min,
    decimal? NetSavingUsd,
    bool WritesWithoutReads,
    string? Note);

/// <summary>One feature across every route: how much of it reached the paid API and how often the same request repeats.</summary>
public sealed record CacheFeatureLine(
    string FeatureCode,
    long Calls,
    long PaidApiCalls,
    double? PaidApiSharePct,
    long HashedCalls,
    long RepeatedCalls,
    double? RepeatedSharePct);

/// <summary>Estimated cost avoided by the platform result cache for one feature. An estimate, not a charge.</summary>
public sealed record ResultCacheSavingLine(
    string FeatureCode,
    int Entries,
    long TimesServed,
    decimal? TypicalCallCostUsd,
    decimal? EstimatedAvoidedUsd);

public sealed record CacheEffectivenessTotals(
    long PaidApiCalls,
    double? PaidApiSharePct,
    long UncachedInputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    double? HitRatioPct,
    decimal NetSavingUsd,
    int WritesWithoutReadsLines,
    long NotAttributableCalls,
    long HashedCalls,
    long RepeatedCalls,
    double? RepeatedSharePct);

public sealed record CacheEffectivenessReport(
    string Window,
    DateTimeOffset From,
    DateTimeOffset To,
    CacheEffectivenessTotals Totals,
    IReadOnlyList<CacheEffectivenessLine> Lines,
    IReadOnlyList<CacheFeatureLine> Features,
    IReadOnlyList<ResultCacheSavingLine> ResultCache,
    decimal ResultCacheEstimatedSavingUsd,
    // True when the calls-per-prefix figure was read from the newest rows only (the usage-row scan limit was reached).
    bool CadenceSampled,
    string RateCardVerifiedOn,
    IReadOnlyList<string> Notes)
{
    /// <summary>The short form the daily cost report carries.</summary>
    public AiCacheSavingsSection ToSavingsSection() => new(
        Totals.HitRatioPct,
        Totals.NetSavingUsd,
        Totals.CacheReadTokens,
        Totals.CacheWriteTokens,
        ResultCacheEstimatedSavingUsd,
        "Prompt-cache saving is priced at list rates for the paid Anthropic API only (subscription routes are not attributable). The result-cache figure is an estimate, not a charge.");
}
