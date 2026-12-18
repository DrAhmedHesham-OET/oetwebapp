using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.Review;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiPipeline;

public sealed record PipelineBucketUsage(string Bucket, long Calls, long Successes, decimal CostUsd);

public sealed record PipelineProviderUsage(
    string ProviderId,
    long Calls,
    long Successes,
    long Failures,
    long PromptTokens,
    long CompletionTokens,
    decimal CostUsd,
    IReadOnlyList<PipelineBucketUsage> Stages);

public sealed record PipelineCostPerUnit(long Count, decimal TotalUsd, decimal? AvgUsd);

public sealed record PipelineLiveVoiceUsage(string Provider, long Sessions);

public sealed record PipelineClaudeMaxSnapshot(
    double? UtilizationPct,
    DateTimeOffset? ResetsAt,
    string Source,
    long WeeklyTokensUsed,
    long WeeklyTokenCap,
    long WritingTokens7d,
    long SpeakingTokens7d);

public sealed record PipelineReviewerQueueItem(
    string AssessmentType,
    long Arrived,
    long InFlight,
    long CodexTotal,
    long CodexSuccess,
    long CodexQuota,
    long CodexTimeout,
    long ApiFallbacks,
    long Completed,
    string? LastFallbackReason);

public sealed record PipelineCodexReviewerSnapshot(
    string Source,
    long RequestsThisWeek,
    long InputTokensThisWeek,
    long OutputTokensThisWeek,
    double? UtilizationPct,
    DateTimeOffset? WeekStartedAt,
    IReadOnlyList<PipelineReviewerQueueItem> Queue);

/// <summary>One usage window of one subscription account (5-hour rolling or weekly).</summary>
public sealed record PipelineSubscriptionAccountWindow(
    string Label,
    long UsedTokens,
    long? Cap,
    double? UsedPct,
    DateTimeOffset? ResetsAt);

/// <summary>
/// One subscription account as the rotation sees it (owner directive 2026-10-10): which engine group,
/// where it stands in that group's order and why, and its own counters. All figures are the sidecar's
/// estimates unless the CLI reported a real number; <see cref="PipelineSubscriptionAccountView.Reachable"/>
/// false means no information at all, never "out of quota".
/// </summary>
public sealed record PipelineSubscriptionAccountView(
    string ProviderCode,
    string Group,
    string? Name,
    string Standing,
    string? StandingReason,
    IReadOnlyList<PipelineSubscriptionAccountWindow> Windows,
    DateTimeOffset? LastQuotaErrorAt,
    string? LastQuotaErrorKind,
    DateTimeOffset? CooldownUntil,
    DateTimeOffset SampledAt,
    bool Reachable,
    /// <summary>A Codex account's pasted access token (never the token itself); null for a Claude account.</summary>
    CodexAccessTokenStatus? AccessToken = null);

/// <summary>The rotation policy the runtime is using right now.</summary>
public sealed record SubscriptionPoolPolicyView(
    double SwitchPercent,
    int CooldownFloorMinutes,
    int RefreshSeconds);

public sealed record PipelineCreditGrantView(
    string Id,
    string ProviderCode,
    string Kind,
    decimal GrantUsd,
    DateTimeOffset StartsAt,
    DateTimeOffset? ExpiresAt,
    int? RenewalMonths,
    string? Note,
    decimal SpentSinceStartUsd,
    decimal? RemainingUsd,
    string CreatedByAdminName,
    DateTimeOffset CreatedAt,
    // Canonical window accounting (AiCreditCalculator): SpentSinceStartUsd above is the usage counted INSIDE this grant's
    // own window, so overlapping grants never count the same call twice.
    DateTimeOffset? WindowEnd = null,
    bool Superseded = false,
    bool Expired = false,
    bool Live = true,
    string Basis = AiCreditBasis.LedgerEstimate,
    decimal UncoveredUsd = 0m,
    decimal ForfeitedUsd = 0m,
    string? ConsoleOrganization = null,
    string? ConsoleProject = null,
    string? ConsoleGrantRef = null,
    decimal? ConsoleBalanceUsd = null,
    DateTimeOffset? ConsoleBalanceAt = null,
    decimal? ConsoleDeltaUsd = null,
    // Hours since this live API-credit balance was last verified (the anchoring Console reading, else the grant's entry) and
    // whether that passes ai.credit_guard_console_max_age_hours. Null / false for a grant that is not live or not an API credit.
    double? ConsoleAgeHours = null,
    bool ConsoleStale = false);

/// <summary>
/// One credit entitlement bucket. API credits and Cloud Session Credits are reported SEPARATELY and never
/// summed (owner directive 2026-10-15). Every figure is computed internally (grant minus tracked spend);
/// <see cref="ProviderVerified"/> is always false — neither vendor exposes a balance API.
/// </summary>
public sealed record PipelineCreditEntitlement(
    string Kind,
    string Label,
    string ProviderCode,
    decimal AllocatedUsd,
    decimal ConsumedUsd,
    decimal? RemainingUsd,
    DateTimeOffset? NextRenewalOrExpiryAt,
    int? RenewalMonths,
    int ActiveGrants,
    bool ProviderVerified);

/// <summary>The credit picture split by kind, plus the runtime guard and whether any API credit is recorded.</summary>
public sealed record PipelineEntitlements(
    IReadOnlyList<PipelineCreditEntitlement> ApiCredits,
    IReadOnlyList<PipelineCreditEntitlement> SessionCredits,
    AiCreditGuardState? Guard,
    bool AnyApiCreditRecorded,
    string Note,
    AnthropicCreditProbeResult? CreditProbe = null);

/// <summary>
/// Everything the AI Pipeline Control Center usage dashboard needs for ONE window, in one payload.
/// All numbers are internally tracked — the exact call counts from <see cref="AiUsageRecord"/>, USD
/// from the stored rate-card estimates, subscription figures from the sidecars' own counters. The
/// UI labels them accordingly; nothing here claims provider verification.
/// </summary>
public sealed record PipelineOverview(
    string Window,
    DateTimeOffset? WindowStart,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<PipelineProviderUsage> Providers,
    IReadOnlyList<PipelineBucketUsage> StageTotals,
    PipelineCostPerUnit WritingLetter,
    PipelineCostPerUnit SpeakingAssessment,
    PipelineCostPerUnit ReviewerRun,
    IReadOnlyList<PipelineLiveVoiceUsage> LiveVoiceSessions,
    PipelineClaudeMaxSnapshot ClaudeMax,
    PipelineCodexReviewerSnapshot CodexReviewer,
    IReadOnlyList<PipelineCreditGrantView> Credits,
    IReadOnlyList<PipelineSubscriptionAccountView> SubscriptionAccounts,
    SubscriptionPoolPolicyView SubscriptionPool,
    AiCreditGuardState? CreditGuard = null,
    PipelineEntitlements? Entitlements = null,
    IReadOnlyList<ReviewerPerformance>? ReviewerPerformance = null);

public interface IAiPipelineOverviewService
{
    Task<PipelineOverview> BuildAsync(string? window, CancellationToken ct);

    /// <summary>Drops the cached payloads after a credit-grant write so the next read recomputes.</summary>
    void InvalidateCache();
}

/// <summary>
/// Aggregates <see cref="AiUsageRecord"/> rows, the subscription sidecar gauges, the shared reviewer
/// queue counters, the live-voice session audit and the operator credit grants into the dashboard
/// payload. Singleton with a 60-second cache per window: the dashboard is a monitoring surface, not
/// the run path, and every figure it shows already lags at most a write.
/// </summary>
public sealed class AiPipelineOverviewService(
    IServiceScopeFactory scopeFactory,
    IWritingSubscriptionQuotaService claudeQuota,
    ICodexSubscriptionQuotaService codexQuota,
    ISubscriptionAccountPool accountPool,
    IReviewerPerformanceService reviewerPerformance,
    TimeProvider clock,
    ILogger<AiPipelineOverviewService> logger) : IAiPipelineOverviewService
{
    public static readonly string[] Windows = ["today", "7d", "30d", "all"];

    private static readonly ConcurrentDictionary<string, (PipelineOverview Overview, DateTimeOffset At)> Cache = new();

    public async Task<PipelineOverview> BuildAsync(string? window, CancellationToken ct)
    {
        var key = Normalize(window);
        var now = clock.GetUtcNow();
        if (Cache.TryGetValue(key, out var hit) && now - hit.At < TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiRateOverviewCacheSeconds.Value))
            return hit.Overview;

        var overview = await BuildUncachedAsync(key, now, ct);
        Cache[key] = (overview, now);
        return overview;
    }

    private static string Normalize(string? window) =>
        Windows.Contains(window, StringComparer.OrdinalIgnoreCase) ? window!.ToLowerInvariant() : "7d";

    private static int OrderOf(string bucket)
    {
        for (var i = 0; i < AiUsageStageBuckets.All.Count; i++)
        {
            if (string.Equals(AiUsageStageBuckets.All[i], bucket, StringComparison.Ordinal)) return i;
        }
        return int.MaxValue;
    }

    /// <summary>Drops the cached payloads after a credit-grant write so the next read recomputes.</summary>
    public void InvalidateCache() => Cache.Clear();

    private async Task<PipelineOverview> BuildUncachedAsync(string window, DateTimeOffset now, CancellationToken ct)
    {
        var start = window switch
        {
            "today" => new DateTimeOffset(now.Date, TimeSpan.Zero),
            "7d" => now.AddDays(-7),
            "30d" => now.AddDays(-30),
            _ => (DateTimeOffset?)null,
        };

        var providers = await ProviderUsageAsync(start, ct);
        var stageTotals = TotalPerBucket(providers);
        var (writing, speaking, reviewer) = CostPerUnit(providers);
        var liveVoice = await LiveVoiceAsync(start, now, ct);
        var claudeMax = await ClaudeMaxAsync(providers, now, ct);
        var codex = await CodexAsync(ct);
        var credits = await CreditsAsync(ct);
        var accounts = await SubscriptionAccountsAsync(ct);
        var policy = new SubscriptionPoolPolicyView(
            accountPool.Policy.SwitchPercent,
            (int)accountPool.Policy.CooldownFloor.TotalMinutes,
            (int)accountPool.Policy.RefreshTtl.TotalSeconds);
        var creditGuard = await CreditGuardAsync(ct);
        var entitlements = Entitlements(credits, creditGuard, CreditProbeSnapshot(), now);
        var reviewers = await reviewerPerformance.BuildAsync(start, null, ct);

        logger.LogDebug(
            "AI pipeline overview built (window={Window}): {Providers} providers, {Calls} calls, ${Cost}.",
            window, providers.Count, providers.Sum(p => p.Calls), providers.Sum(p => p.CostUsd));

        return new PipelineOverview(
            Window: window,
            WindowStart: start,
            GeneratedAt: now,
            Providers: providers,
            StageTotals: stageTotals,
            WritingLetter: writing,
            SpeakingAssessment: speaking,
            ReviewerRun: reviewer,
            LiveVoiceSessions: liveVoice,
            ClaudeMax: claudeMax,
            CodexReviewer: codex,
            Credits: credits,
            SubscriptionAccounts: accounts,
            SubscriptionPool: policy,
            CreditGuard: creditGuard,
            Entitlements: entitlements,
            ReviewerPerformance: reviewers);
    }

    /// <summary>
    /// The last Anthropic credit probe this process took, if any. The overview never triggers a probe (that would
    /// be an unexpected API call on every dashboard load); it only surfaces the cached result, which the admin
    /// button or the daily report refreshes.
    /// </summary>
    private AnthropicCreditProbeResult? CreditProbeSnapshot()
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            return scope.ServiceProvider.GetService<IAnthropicCreditProbe>()?.LastResult;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Credit-probe snapshot unavailable; the dashboard omits it.");
            return null;
        }
    }

    /// <summary>
    /// Splits the grants into API credits and Cloud Session Credits (never summed) and attaches the runtime
    /// guard. Pure projection over <paramref name="credits"/> — no extra query. Only <b>active</b> grants
    /// (no expiry, or expiry in the future) count towards the allocation, so a monthly renewal shows the
    /// current period's amount rather than the sum of every historical month.
    /// </summary>
    private static PipelineEntitlements Entitlements(
        IReadOnlyList<PipelineCreditGrantView> credits, AiCreditGuardState? guard, AnthropicCreditProbeResult? probe,
        DateTimeOffset now)
    {
        static PipelineCreditEntitlement Bucket(
            string kind, string label, IEnumerable<PipelineCreditGrantView> grants, DateTimeOffset now)
        {
            var all = grants.ToList();
            // Only the LIVE grant counts (not expired, not replaced by a newer one): history is never added in.
            var active = all.Where(g => g.Live).ToList();
            var allocated = active.Sum(g => g.GrantUsd);
            var consumed = active.Sum(g => g.SpentSinceStartUsd);
            var remaining = active.Count == 0 ? (decimal?)null : active.Sum(g => g.RemainingUsd ?? 0m);
            var next = active.Where(g => g.ExpiresAt is not null).Select(g => g.ExpiresAt!.Value)
                .OrderBy(x => x).Cast<DateTimeOffset?>().FirstOrDefault();
            var renewal = active.Where(g => g.RenewalMonths is not null).Select(g => g.RenewalMonths!.Value)
                .DefaultIfEmpty(0).Max();
            return new PipelineCreditEntitlement(
                kind, label, active.FirstOrDefault()?.ProviderCode ?? all.FirstOrDefault()?.ProviderCode ?? string.Empty,
                allocated, Math.Round(consumed, 4), remaining, next,
                renewal == 0 ? null : renewal, active.Count, ProviderVerified: false);
        }

        var api = Bucket(AiCreditGrantKinds.ApiCredit, "API credits", credits.Where(c => c.Kind == AiCreditGrantKinds.ApiCredit), now);
        var session = Bucket(AiCreditGrantKinds.SessionCredit, "Cloud Session Credits", credits.Where(c => c.Kind == AiCreditGrantKinds.SessionCredit), now);
        return new PipelineEntitlements(
            [api],
            [session],
            guard,
            AnyApiCreditRecorded: api.ActiveGrants > 0,
            Note: "Computed internally from operator-entered grants minus tracked spend. Not provider-verified: neither Anthropic nor OpenAI exposes a balance API, so a renewal/expiry date is the operator's expectation, never a confirmed issue. Cloud Session Credits are kept separate from API credits.",
            CreditProbe: probe);
    }

    /// <summary>The promotional-credit guard snapshot; null when it cannot be read (monitoring only).</summary>
    private async Task<AiCreditGuardState?> CreditGuardAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var guard = scope.ServiceProvider.GetRequiredService<IAiCreditGuard>();
            return await guard.GetStateAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Credit guard snapshot failed; the dashboard omits it.");
            return null;
        }
    }

    /// <summary>
    /// The rotation's own view of every subscription account. Refreshing here also keeps the pool warm
    /// for the next grading run; a probe failure degrades to an empty list (the run path is unaffected).
    /// </summary>
    private async Task<IReadOnlyList<PipelineSubscriptionAccountView>> SubscriptionAccountsAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var state = scope.ServiceProvider.GetRequiredService<ISubscriptionAccountStateProvider>();
            await accountPool.RefreshAsync(state, ct);
            IReadOnlyDictionary<string, CodexAccessTokenStatus> tokens;
            try
            {
                tokens = await scope.ServiceProvider.GetRequiredService<ICodexAccessTokenStore>().GetAllStatusesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Token details are display-only: losing them must not hide the accounts themselves.
                logger.LogDebug(ex, "Codex access token status unavailable; the dashboard omits it.");
                tokens = new Dictionary<string, CodexAccessTokenStatus>();
            }

            return accountPool.Accounts.Select(a => new PipelineSubscriptionAccountView(
                a.ProviderCode,
                a.Group,
                a.Name,
                a.Standing.ToString().ToLowerInvariant(),
                a.StandingReason,
                a.Windows.Select(w => new PipelineSubscriptionAccountWindow(
                    w.Label, w.UsedTokens, w.Cap, w.UsedPct is { } pct ? Math.Round(pct * 100.0, 1) : null, w.ResetsAt))
                    .ToList(),
                a.LastQuotaErrorAt,
                a.LastQuotaErrorKind,
                a.CooldownUntil,
                a.SampledAt,
                a.Reachable,
                tokens.GetValueOrDefault(a.ProviderCode))).ToList();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Subscription account probe failed; the dashboard shows no accounts.");
            return [];
        }
    }

    // One grouped query over the window: (provider, feature) → calls/tokens/cost. Everything else
    // (per-provider rows, per-stage splits, cost per unit) aggregates in memory via the bucket map.
    private async Task<List<PipelineProviderUsage>> ProviderUsageAsync(DateTimeOffset? start, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        // Priced by AiUsageLedger (model rate card incl. cache tokens): a subscription route's tokens carry an
        // API-equivalent value here, so its "USD" column is zeroed below — a subscription is never a charge.
        var groups = await AiUsageLedger.LoadGroupsAsync(db, start, null, null, ct);
        var rows = groups
            .Select(g => new
            {
                g.ProviderId,
                g.FeatureCode,
                g.Calls,
                g.Successes,
                PromptTokens = g.PromptTokens + g.CacheWriteTokens + g.CacheReadTokens,
                CompletionTokens = g.CompletionTokens,
                CostUsd = g.IncrementalApiUsd,
            })
            .ToList();

        return rows
            .GroupBy(r => r.ProviderId, StringComparer.Ordinal)
            .Select(g =>
            {
                var stages = g
                    .GroupBy(r => AiUsageStageBuckets.For(r.FeatureCode), StringComparer.Ordinal)
                    .Select(b => new PipelineBucketUsage(
                        Bucket: b.Key,
                        Calls: b.Sum(x => x.Calls),
                        Successes: b.Sum(x => x.Successes),
                        CostUsd: b.Sum(x => x.CostUsd)))
                    .OrderBy(b => OrderOf(b.Bucket))
                    .ToList();
                return new PipelineProviderUsage(
                    ProviderId: g.Key,
                    Calls: g.Sum(x => x.Calls),
                    Successes: g.Sum(x => x.Successes),
                    Failures: g.Sum(x => x.Calls - x.Successes),
                    PromptTokens: g.Sum(x => x.PromptTokens),
                    CompletionTokens: g.Sum(x => x.CompletionTokens),
                    CostUsd: g.Sum(x => x.CostUsd),
                    Stages: stages);
            })
            .OrderByDescending(p => p.CostUsd)
            .ThenByDescending(p => p.Calls)
            .ToList();
    }

    private static List<PipelineBucketUsage> TotalPerBucket(List<PipelineProviderUsage> providers) =>
        providers
            .SelectMany(p => p.Stages)
            .GroupBy(s => s.Bucket, StringComparer.Ordinal)
            .Select(g => new PipelineBucketUsage(g.Key, g.Sum(s => s.Calls), g.Sum(s => s.Successes), g.Sum(s => s.CostUsd)))
            .OrderBy(s => OrderOf(s.Bucket))
            .ToList();

    private static (PipelineCostPerUnit Writing, PipelineCostPerUnit Speaking, PipelineCostPerUnit Reviewer) CostPerUnit(
        List<PipelineProviderUsage> providers)
    {
        static PipelineBucketUsage? Bucket(List<PipelineProviderUsage> ps, string bucket) =>
            ps.SelectMany(p => p.Stages).Where(s => s.Bucket == bucket)
                .Aggregate((PipelineBucketUsage?)null, (acc, s) => acc is null
                    ? s
                    : new PipelineBucketUsage(bucket, acc!.Calls + s.Calls, acc.Successes + s.Successes, acc.CostUsd + s.CostUsd));

        static PipelineCostPerUnit Per(PipelineBucketUsage? costBuckets, long successCount)
        {
            var total = costBuckets?.CostUsd ?? 0m;
            return new PipelineCostPerUnit(successCount, total, successCount > 0 ? Math.Round(total / successCount, 4) : null);
        }

        var writingGrade = Bucket(providers, AiUsageStageBuckets.WritingGrade);
        var speakingGrade = Bucket(providers, AiUsageStageBuckets.SpeakingGrade);
        var speakingAudio = Bucket(providers, AiUsageStageBuckets.SpeakingAudio);
        var review = Sum(Bucket(providers, AiUsageStageBuckets.WritingReview), Bucket(providers, AiUsageStageBuckets.SpeakingReview), AiUsageStageBuckets.WritingReview);

        // One letter's cost = everything the grading chain spent on the writing-grade bucket;
        // one assessment = the text grade plus its acoustic half; one review = both reviewers.
        var writing = Per(writingGrade, writingGrade?.Successes ?? 0);
        var speakingCost = Sum(speakingGrade, speakingAudio, AiUsageStageBuckets.SpeakingGrade);
        var speaking = Per(speakingCost, speakingGrade?.Successes ?? 0);
        var reviewer = Per(review, review?.Successes ?? 0);
        return (writing, speaking, reviewer);
    }

    private static PipelineBucketUsage? Sum(PipelineBucketUsage? a, PipelineBucketUsage? b, string bucket) =>
        (a, b) switch
        {
            (null, null) => null,
            (_, null) => a,
            (null, _) => b,
            (_, _) => new PipelineBucketUsage(bucket, a!.Calls + b!.Calls, a.Successes + b.Successes, a.CostUsd + b.CostUsd),
        };

    // Live voice sessions are the provider-session audit rows the mint path persists
    // (Role == live_session, Text == "{provider}:{model}"); the realtime audio itself never
    // flows through AiUsageRecord, so token/USD figures would be fabricated — sessions only.
    private async Task<List<PipelineLiveVoiceUsage>> LiveVoiceAsync(DateTimeOffset? start, DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var q = db.SpeakingPatientTurns.AsNoTracking()
            .Where(t => t.Role == LiveVoiceService.LiveVoiceSessionRole);
        // "all" gets a sane cap: the session audit is rolling-history, not an accounting ledger.
        var effectiveStart = start ?? now.AddDays(-365);
        var rows = await q
            .Where(t => t.CreatedAt >= effectiveStart)
            .OrderByDescending(t => t.CreatedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftLiveSessionRowCap.Value)
            .Select(t => new { t.SessionId, t.Text })
            .ToListAsync(ct);

        return rows
            .Select(r =>
            {
                var sep = r.Text.IndexOf(':');
                return new { SessionId = r.SessionId, Provider = sep > 0 ? r.Text[..sep] : r.Text };
            })
            .GroupBy(x => x.Provider, StringComparer.Ordinal)
            .Select(g => new PipelineLiveVoiceUsage(g.Key, g.Select(x => x.SessionId).Distinct(StringComparer.Ordinal).LongCount()))
            .OrderByDescending(x => x.Sessions)
            .ToList();
    }

    private async Task<PipelineClaudeMaxSnapshot> ClaudeMaxAsync(List<PipelineProviderUsage> providers, DateTimeOffset now, CancellationToken ct)
    {
        var snapshot = await claudeQuota.GetSnapshotAsync(ct);
        if (snapshot.Source == "unknown")
        {
            return new PipelineClaudeMaxSnapshot(null, null, snapshot.Source, snapshot.WeeklyTokensUsed, snapshot.WeeklyTokenCap, 0, 0);
        }

        // Writing-vs-Speaking split is always the trailing 7 days, regardless of the selected window.
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var weekAgo = now.AddDays(-7);
        var split = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.ProviderId == WritingSubscriptionProviderDefaults.ClaudeCode && r.CreatedAt >= weekAgo)
            .GroupBy(r => r.FeatureCode)
            .Select(g => new { g.Key, Tokens = (long)g.Sum(x => x.PromptTokens) + g.Sum(x => x.CompletionTokens) })
            .ToListAsync(ct);
        long writing = 0, speaking = 0;
        foreach (var row in split)
        {
            switch (AiUsageStageBuckets.For(row.Key))
            {
                case AiUsageStageBuckets.WritingGrade: writing += row.Tokens; break;
                case AiUsageStageBuckets.SpeakingGrade: speaking += row.Tokens; break;
            }
        }

        return new PipelineClaudeMaxSnapshot(
            snapshot.UtilizationPct,
            snapshot.ResetsAt,
            snapshot.Source,
            snapshot.WeeklyTokensUsed,
            snapshot.WeeklyTokenCap,
            writing,
            speaking);
    }

    private async Task<PipelineCodexReviewerSnapshot> CodexAsync(CancellationToken ct)
    {
        var snapshot = await codexQuota.GetSnapshotAsync(ct);
        var queue = ReviewerQueueMetrics.Instance.Snapshot().Items
            .Select(i => new PipelineReviewerQueueItem(
                i.AssessmentType, i.Arrived, i.InFlight, i.CodexTotal, i.CodexSuccess,
                i.CodexQuota, i.CodexTimeout, i.ApiFallbacks, i.TotalCompleted, i.LastFallbackReason))
            .ToList();
        return new PipelineCodexReviewerSnapshot(
            snapshot.Source,
            snapshot.RequestsThisWeek,
            snapshot.InputTokensThisWeek,
            snapshot.OutputTokensThisWeek,
            snapshot.UtilizationPct,
            snapshot.WeekStartedAt,
            queue);
    }

    private async Task<List<PipelineCreditGrantView>> CreditsAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        // The one canonical calculator: usage is counted inside each grant's own window (grants are operator-entered and
        // stay in the dozens at most). Cloud Session Credits are a separate balance and are never reduced by API usage
        // rows (owner directive 2026-10-15), which the calculator enforces per kind.
        var now = DateTimeOffset.UtcNow;
        var balances = new List<AiCreditBalance>();
        foreach (var kind in new[] { AiCreditGrantKinds.ApiCredit, AiCreditGrantKinds.SessionCredit })
            balances.AddRange(await AiCreditCalculator.ComputeAsync(db, kind, now, ct));

        var views = new List<PipelineCreditGrantView>(balances.Count);
        foreach (var b in balances.OrderByDescending(b => b.Grant.StartsAt))
        {
            var grant = b.Grant;
            var live = b.Window.Current && !b.Window.Expired;
            var (_, ageHours, stale) = AiCreditGuard.ReadingAge(b.Basis, grant.ConsoleBalanceAt, grant.CreatedAt, now,
                OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardConsoleMaxAgeHours.Value);
            // The guard (and the stale alert) act on one provider only; show the reading age for that provider's live grant.
            var apiLive = live && grant.Kind == AiCreditGrantKinds.ApiCredit
                && string.Equals(grant.ProviderCode, OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardProviderCode.Value, StringComparison.OrdinalIgnoreCase);
            views.Add(new PipelineCreditGrantView(
                grant.Id,
                grant.ProviderCode,
                grant.Kind,
                grant.GrantUsd,
                grant.StartsAt,
                grant.ExpiresAt,
                grant.RenewalMonths,
                grant.Note,
                b.SpentUsd,
                live ? b.RemainingUsd : 0m,
                grant.CreatedByAdminName ?? string.Empty,
                grant.CreatedAt,
                b.Window.End,
                b.Window.Superseded,
                b.Window.Expired,
                live,
                b.Basis,
                b.UncoveredUsd,
                b.ForfeitedUsd,
                grant.ConsoleOrganization,
                grant.ConsoleProject,
                grant.ConsoleGrantRef,
                grant.ConsoleBalanceUsd,
                grant.ConsoleBalanceAt,
                b.ConsoleDeltaUsd,
                apiLive ? ageHours : null,
                apiLive && stale));
        }

        return views;
    }
}
