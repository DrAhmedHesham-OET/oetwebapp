using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiReporting;

// Candidate Sami routing monitor: DeepSeek V4.1 Flash (High) primary, GLM-5.3-Flash (High) fallback, no Claude and no
// third hop. Alert-only: the allowance is an estimate from recorded cost and never blocks a candidate (no AI token
// quotas, owner directive 2026-10-12).
public sealed partial class AiMonitoringService
{
    private const string SamiRoute = "/admin/ai-assistant/analytics";
    private const string OpenCodeProvider = "opencode";

    private sealed record SamiRow(
        string? UserId, DateTimeOffset At, string? ProviderId, string? Model, AiCallOutcome Outcome, string? ErrorCode,
        int LatencyMs, int PromptTokens, int CompletionTokens, decimal CostUsd, bool IsTrial = false);

    /// <summary>A failed primary call counts as a failover when the fallback answers the same candidate within this window.</summary>
    private static TimeSpan FailoverWindow => TimeSpan.FromMinutes(Tunables.AiMonitorSamiFailoverMinutes.Value);

    // Exact comparison of the full model tag ("opencode|deepseek-v4.1-flash|effort=high"): the same model at another
    // effort, or on another provider, is a different route and must never be counted as the configured one.
    private static bool SameModel(string? a, string? b)
        => !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b)
           && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public async Task<SamiMonitorReport> BuildSamiAsync(string window, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        // Candidate chat plus the companion calls that run on the OpenCode account (the same scope as the capacity alerts).
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => (r.FeatureCode == AiFeatureCodes.AiAssistantLearner
                    || (r.FeatureCode.StartsWith("companion.") && r.ProviderId == OpenCodeProvider))
                && r.CreatedAt >= start && r.CreatedAt < end && r.Outcome != AiCallOutcome.Cancelled)
            .OrderByDescending(r => r.CreatedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftMonitorUsageRowCap.Value)
            .Select(r => new SamiRow(
                r.UserId, r.CreatedAt, r.ProviderId, r.Model, r.Outcome, r.ErrorCode, r.LatencyMs, r.PromptTokens,
                r.CompletionTokens, r.CalculatedCostUsd ?? r.CostEstimateUsd,
                r.PolicyTrace != null && r.PolicyTrace.Contains("tier=trial")))
            .ToListAsync(ct);

        var (primary, fallback) = await ConfiguredSamiModelsAsync(ct);

        static bool IsThrottle(SamiRow r) => r.ErrorCode is "provider_429" or "quota_exhausted";

        string RoleOf(string? model) => SameModel(model, primary) ? "Primary" : SameModel(model, fallback) ? "Fallback" : "Other";

        var models = rows
            .GroupBy(r => (Provider: r.ProviderId ?? "unknown", Model: r.Model ?? "unknown"))
            .Select(g =>
            {
                var ok = g.Where(x => x.Outcome == AiCallOutcome.Success).ToList();
                var lat = ok.Where(x => x.LatencyMs > 0).Select(x => x.LatencyMs).OrderBy(x => x).ToList();
                var role = RoleOf(g.Key.Model);
                return new SamiModelUsage(
                    ProviderId: g.Key.Provider,
                    Model: g.Key.Model,
                    IsPrimary: role == "Primary",
                    Requests: g.LongCount(),
                    Successes: ok.Count,
                    Failures: g.LongCount() - ok.Count,
                    SuccessPct: Pct(ok.Count, g.LongCount()),
                    AvgLatencyMs: lat.Count > 0 ? (int?)lat.Average() : null,
                    P95LatencyMs: Percentile(lat, 0.95),
                    InputTokens: g.Sum(x => (long)x.PromptTokens),
                    OutputTokens: g.Sum(x => (long)x.CompletionTokens),
                    CostUsd: Math.Round(g.Sum(x => x.CostUsd), 4),
                    Throttled: g.LongCount(IsThrottle),
                    Role: role);
            })
            .OrderByDescending(m => m.Requests)
            .ToList();

        long requests = rows.Count;
        long successes = rows.Count(r => r.Outcome == AiCallOutcome.Success);
        var throttled = rows.LongCount(IsThrottle);

        // Failover = a failed primary call that the configured fallback then answered for the same candidate. Calls to
        // any other model (comparison runs, benchmarks, pinned threads) are never counted as a fallback.
        var primaryRequests = rows.LongCount(r => SameModel(r.Model, primary));
        long activations = 0;
        if (!string.IsNullOrWhiteSpace(primary) && !string.IsNullOrWhiteSpace(fallback))
        {
            foreach (var candidate in rows.Where(r => r.UserId != null).GroupBy(r => r.UserId))
            {
                var calls = candidate.OrderBy(r => r.At).ToList();
                for (var i = 0; i < calls.Count; i++)
                {
                    if (calls[i].Outcome == AiCallOutcome.Success || !SameModel(calls[i].Model, primary)) continue;
                    for (var j = i + 1; j < calls.Count && calls[j].At - calls[i].At <= FailoverWindow; j++)
                    {
                        if (calls[j].Outcome != AiCallOutcome.Success || !SameModel(calls[j].Model, fallback)) continue;
                        activations++;
                        break;
                    }
                }
            }
        }

        double? fallbackPct = primaryRequests > 0 && !string.IsNullOrWhiteSpace(fallback)
            ? Math.Round(activations * 100.0 / primaryRequests, 1)
            : null;

        var allowances = await SamiAllowanceAsync(end, ct);

        var alerts = new List<MonitoringAlert>();
        if (requests >= Tunables.AiMonitorMinSamples.Value
            && (requests - successes) * 100.0 >= requests * Tunables.AiMonitorSamiFailWarnPct.Value)
        {
            alerts.Add(new MonitoringAlert("sami_failed_requests",
                (requests - successes) * 100.0 >= requests * Tunables.AiMonitorSamiFailCriticalPct.Value ? "critical" : "warning", "Sami failed requests",
                $"{requests - successes} of {requests} Sami model calls failed in {window}.", SamiRoute));
        }

        if (throttled > 0)
        {
            alerts.Add(new MonitoringAlert("sami_provider_throttled", "critical", "Sami provider throttled",
                $"{throttled} Sami call(s) were throttled or hit a quota in {window}; check the OpenCode console allowance.", SamiRoute));
        }

        if (fallbackPct is { } fallbackShare && fallbackShare >= Tunables.AiMonitorSamiFallbackWarnPct.Value
            && primaryRequests >= Tunables.AiMonitorSamiFallbackMinCalls.Value)
        {
            alerts.Add(new MonitoringAlert("sami_fallback_rate", "warning", "Sami is leaning on its fallback",
                $"{activations} of {primaryRequests} primary Sami calls in {window} failed and were answered by the fallback model ({fallbackPct:0.#}%).", SamiRoute));
        }

        foreach (var a in allowances.Where(a => a.Ratio >= Tunables.AiMonitorAllowanceWarnPct.Value / 100.0))
        {
            alerts.Add(new MonitoringAlert($"sami_allowance:{a.ModelKey}", a.Ratio >= Tunables.AiMonitorAllowanceCriticalPct.Value / 100.0 ? "critical" : "warning",
                $"Sami allowance near its limit: {a.Label}",
                $"About {a.Ratio * 100:0}% of the {SamiOpenCodePlan.Name} limit used (estimate from recorded cost; the OpenCode console is the truth).", SamiRoute));
        }

        return new SamiMonitorReport(
            Window: window,
            From: start,
            To: end,
            ConfiguredPrimary: primary,
            ConfiguredFallback: fallback,
            PlanName: SamiOpenCodePlan.Name,
            Requests: requests,
            Successes: successes,
            Failures: requests - successes,
            FallbackPct: fallbackPct,
            Throttled: throttled,
            Models: models,
            Allowances: allowances,
            Alerts: alerts,
            FallbackActivations: activations,
            PrimaryRequests: primaryRequests,
            TrialRequests: rows.LongCount(r => r.IsTrial),
            TrialCostUsd: Math.Round(rows.Where(r => r.IsTrial).Sum(r => r.CostUsd), 4),
            TotalCostUsd: Math.Round(rows.Sum(r => r.CostUsd), 4));
    }

    /// <summary>The routed learner model and the saved fallback, exactly as the gateway resolves them.</summary>
    private async Task<(string? Primary, string? Fallback)> ConfiguredSamiModelsAsync(CancellationToken ct)
    {
        try
        {
            var route = await routes.ResolveAsync(AiFeatureCodes.AiAssistantLearner, ct);
            var primary = route?.Model ?? AssistantModelCatalog.LearnerDefaultModel;
            var fallback = await db.FeatureFlags.AsNoTracking()
                .Where(f => f.Key == "sami_fallback:learner" && f.Enabled)
                .Select(f => f.Description)
                .FirstOrDefaultAsync(ct);
            return (primary, string.IsNullOrWhiteSpace(fallback) ? null : fallback.Trim());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "The Sami routing could not be read for the monitor.");
            return (null, null);
        }
    }

    public async Task<IReadOnlyList<SamiAllowanceLine>> SamiAllowanceAsync(DateTimeOffset now, CancellationToken ct)
    {
        var since5h = now.AddHours(-5);
        var since7d = now.AddDays(-7);
        var since30d = now.AddDays(-30);
        var lines = new List<SamiAllowanceLine>();

        foreach (var (label, key, monthlyUsd) in SamiOpenCodePlan.Models)
        {
            var pool = db.AiUsageRecords.AsNoTracking().Where(r => r.ProviderId == OpenCodeProvider
                && r.CreatedAt >= since30d && r.Model != null && r.Model.Contains(key));
            var used5h = await pool.Where(r => r.CreatedAt >= since5h).SumAsync(r => r.CostEstimateUsd, ct);
            var used7d = await pool.Where(r => r.CreatedAt >= since7d).SumAsync(r => r.CostEstimateUsd, ct);
            var used30d = await pool.SumAsync(r => r.CostEstimateUsd, ct);

            var limit5h = monthlyUsd * SamiOpenCodePlan.Rolling5hShare;
            var limit7d = monthlyUsd * SamiOpenCodePlan.WeeklyShare;
            var ratio = new[] { used5h / limit5h, used7d / limit7d, used30d / monthlyUsd }.Max();
            lines.Add(new SamiAllowanceLine(label, key, used5h, limit5h, used7d, limit7d, used30d, monthlyUsd, (double)ratio));
        }

        return lines;
    }
}
