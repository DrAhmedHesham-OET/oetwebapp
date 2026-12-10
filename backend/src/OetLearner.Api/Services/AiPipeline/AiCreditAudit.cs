using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

public sealed record AiCreditAuditWindow(
    string GrantId, string ProviderCode, decimal GrantUsd, DateTimeOffset StartsAt, DateTimeOffset? WindowEnd,
    bool Live, bool Superseded, bool Expired, decimal SpentUsd, decimal CoveredUsd, decimal UncoveredUsd,
    decimal RemainingUsd, decimal ForfeitedUsd, string Basis, decimal? ConsoleBalanceUsd, DateTimeOffset? ConsoleBalanceAt,
    decimal? ConsoleDeltaUsd, string? Organization, string? Project, string? ConsoleGrantRef);

public sealed record AiCreditAuditOverlap(
    string ProviderCode, decimal PreviousMethodConsumedUsd, decimal CanonicalConsumedUsd, decimal DoubleCountedUsd,
    decimal PreviousMethodRemainingUsd, decimal CanonicalRemainingUsd, string Explanation);

public sealed record AiCreditAuditDay(string Day, string Workflow, string ActorType, long Calls, long Failures, long Retries, decimal Usd);

/// <summary><paramref name="UsageIds"/> are the first 25 usage-row ids of the job (the rest are counted in <c>Calls</c>).</summary>
public sealed record AiCreditAuditJob(
    string JobKey, string Workflow, string ActorType, long Calls, long Failures, long Retries,
    DateTimeOffset FirstAt, DateTimeOffset LastAt, decimal Usd, bool RepeatedPrompt, IReadOnlyList<string> UsageIds);

/// <summary>Totals per model and credential source (platform key, BYOK, none): the "model / key totals" the audit asks for.</summary>
public sealed record AiCreditAuditModelTotal(string Model, string KeySource, long Calls, long Failures, long Retries, decimal Usd);

public sealed record AiCreditAuditReport(
    DateTimeOffset AsOf, string ProviderCode, DateTimeOffset From, DateTimeOffset To, string KeyFingerprint,
    IReadOnlyList<AiCreditAuditWindow> Windows, IReadOnlyList<AiCreditAuditOverlap> Overlap,
    IReadOnlyList<AiCreditAuditDay> DailyMatrix, IReadOnlyList<AiCreditAuditJob> TopJobs,
    decimal PeriodStoredEstimateUsd, long PeriodCalls, long TruncatedAt,
    IReadOnlyList<AiCreditAuditModelTotal> ByModelAndKey, IReadOnlyList<string> Notes);

/// <summary>
/// Read-only evidence for the Anthropic credit audit (10 Dec 2026): the canonical grant windows, how much the previous
/// per-grant method double-counted, a day x workflow x actor-type cost matrix and the 20 most expensive jobs, built only
/// from the platform's own usage rows. It never writes, never calls a provider and never exposes a student, a prompt or a
/// key (only a masked fingerprint). It cannot know what the provider billed: the Console export stays an owner step.
/// </summary>
public static class AiCreditAudit
{
    private const int RowCap = 200_000;

    public static async Task<AiCreditAuditReport> BuildAsync(
        LearnerDbContext db, OetLearner.Api.Services.Rulebook.IAiProviderRegistry? registry,
        string providerCode, DateTimeOffset from, DateTimeOffset to, DateTimeOffset asOf, CancellationToken ct)
    {
        var balances = (await AiCreditCalculator.ComputeAsync(db, AiCreditGrantKinds.ApiCredit, asOf, ct))
            .Where(b => string.Equals(b.Grant.ProviderCode, providerCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(b => b.Window.Start)
            .ToList();

        var windows = balances.Select(b => new AiCreditAuditWindow(
            b.Grant.Id, b.Grant.ProviderCode, b.Grant.GrantUsd, b.Grant.StartsAt, b.Window.End,
            b.Window.Current && !b.Window.Expired, b.Window.Superseded, b.Window.Expired,
            b.SpentUsd, b.CoveredUsd, b.UncoveredUsd, b.RemainingUsd, b.ForfeitedUsd, b.Basis,
            b.ConsoleBalanceUsd, b.ConsoleBalanceAt, b.ConsoleDeltaUsd,
            b.Grant.ConsoleOrganization, b.Grant.ConsoleProject, b.Grant.ConsoleGrantRef)).ToList();

        // What the previous method reported: every not-yet-expired grant summed priced usage from its own start with no upper bound.
        var previousConsumed = 0m;
        var previousAllocated = 0m;
        foreach (var b in balances.Where(b => b.Grant.ExpiresAt is null || b.Grant.ExpiresAt > asOf))
        {
            previousConsumed += await AiUsageLedger.SpendUsdAsync(db, b.Grant.ProviderCode, b.Grant.StartsAt, null, ct);
            previousAllocated += b.Grant.GrantUsd;
        }

        var live = balances.Where(b => b.Window.Current && !b.Window.Expired).ToList();
        var canonicalConsumed = live.Sum(b => b.SpentUsd);
        var canonicalRemaining = live.Sum(b => b.RemainingUsd);
        var overlap = new List<AiCreditAuditOverlap>
        {
            new(providerCode, Math.Round(previousConsumed, 4), Math.Round(canonicalConsumed, 4),
                Math.Round(previousConsumed - canonicalConsumed, 4),
                Math.Round(previousAllocated - previousConsumed, 4), Math.Round(canonicalRemaining, 4),
                "Previous method: every unexpired grant summed priced usage from its own start with no upper bound, so usage inside "
                + "two overlapping grants counted twice. Canonical: each usage row belongs to exactly one grant window."),
        };

        // Usage rows of this provider in the period; the stored per-call estimate is used (the ledger's re-pricing is per group).
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.ProviderId == providerCode && r.CreatedAt >= from && r.CreatedAt < to)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new
            {
                r.Id, r.UserId, r.FeatureCode, r.OperationId, r.UserPromptHash, r.CreatedAt, r.Outcome, r.RetryCount,
                r.Model, r.KeySource,
                Usd = r.CalculatedCostUsd ?? r.CostEstimateUsd,
            })
            .Take(RowCap + 1)
            .ToListAsync(ct);
        var truncated = rows.Count > RowCap ? RowCap : 0;
        if (truncated > 0) rows.RemoveAt(rows.Count - 1);

        var classified = rows.Select(r => new
        {
            r.Id, r.FeatureCode, r.OperationId, r.UserPromptHash, r.CreatedAt, r.RetryCount, r.Usd,
            Model = r.Model ?? "(none)",
            Key = r.KeySource.ToString(),
            Failed = r.Outcome != AiCallOutcome.Success,
            Workflow = AiUsageStageBuckets.For(r.FeatureCode),
            Actor = ActorType(r.UserId, r.FeatureCode),
        }).ToList();

        var daily = classified
            .GroupBy(r => (Day: r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd"), r.Workflow, r.Actor))
            .Select(g => new AiCreditAuditDay(g.Key.Day, g.Key.Workflow, g.Key.Actor, g.Count(), g.Count(x => x.Failed),
                g.Sum(x => (long)x.RetryCount), Math.Round(g.Sum(x => x.Usd), 4)))
            .OrderBy(d => d.Day, StringComparer.Ordinal).ThenByDescending(d => d.Usd)
            .ToList();

        // A job is a control-plane operation; calls without one are grouped by identical prompt hash (a repeated request), else alone.
        var promptCounts = classified.Where(r => r.UserPromptHash != null)
            .GroupBy(r => r.UserPromptHash!).ToDictionary(g => g.Key, g => g.Count());
        var jobs = classified
            .GroupBy(r => r.OperationId is { Length: > 0 } op ? "op:" + op
                : r.UserPromptHash is { Length: > 0 } h ? "prompt:" + h[..Math.Min(12, h.Length)] : "row:" + r.Id)
            .Select(g =>
            {
                var first = g.First();
                var repeated = first.UserPromptHash is { } ph && promptCounts.GetValueOrDefault(ph) > 1;
                return new AiCreditAuditJob(g.Key, first.Workflow, first.Actor, g.Count(), g.Count(x => x.Failed),
                    g.Sum(x => (long)x.RetryCount), g.Min(x => x.CreatedAt), g.Max(x => x.CreatedAt),
                    Math.Round(g.Sum(x => x.Usd), 4), repeated, g.Take(25).Select(x => x.Id.ToString()).ToList());
            })
            .OrderByDescending(j => j.Usd).Take(20).ToList();

        var byModel = classified
            .GroupBy(r => (r.Model, r.Key))
            .Select(g => new AiCreditAuditModelTotal(g.Key.Model, g.Key.Key, g.Count(), g.Count(x => x.Failed),
                g.Sum(x => (long)x.RetryCount), Math.Round(g.Sum(x => x.Usd), 4)))
            .OrderByDescending(m => m.Usd)
            .ToList();

        var fingerprint = await AiCreditCalculator.KeyFingerprintAsync(registry, providerCode, ct) ?? "Unknown";
        return new AiCreditAuditReport(asOf, providerCode, from, to, fingerprint, windows, overlap, daily, jobs,
            Math.Round(classified.Sum(r => r.Usd), 4), classified.Count, truncated, byModel,
            [
                "Built only from the platform's own usage rows (stored per-call estimates). It is not a provider invoice and cannot see another API key, project or organization.",
                "Actor type is derived from the feature code and whether a user id is present: 'system_or_worker' = no user, 'admin_feature' = an admin/Command Centre feature code, 'user_request' = a request made for a user (candidate or staff are not distinguishable from usage rows). Do not label a charge beyond what the job key and feature code prove.",
                "Reconciling against the Console 'Spend this month' needs the Console usage export by key, model and UTC hour; that export is an owner step and is not available to the platform.",
            ]);
    }

    private static string ActorType(string? userId, string featureCode)
    {
        var f = featureCode ?? string.Empty;
        if (f.StartsWith("admin.", StringComparison.OrdinalIgnoreCase) || f.StartsWith("aicc", StringComparison.OrdinalIgnoreCase)
            || f.Contains(".admin", StringComparison.OrdinalIgnoreCase)) return "admin_feature";
        return string.IsNullOrEmpty(userId) ? "system_or_worker" : "user_request";
    }
}
