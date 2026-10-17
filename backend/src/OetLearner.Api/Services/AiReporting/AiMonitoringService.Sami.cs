using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant;

namespace OetLearner.Api.Services.AiReporting;

// Candidate Sami routing monitor: DeepSeek V4.1 Flash (High) primary, GLM-5.3-Flash (High) fallback, no Claude and no
// third hop. Alert-only: the allowance is an estimate from recorded cost and never blocks a candidate (no AI token
// quotas, owner directive 2026-10-12).
public sealed partial class AiMonitoringService
{
    private const string SamiRoute = "/admin/ai-assistant/analytics";
    private const string OpenCodeProvider = "opencode";

    private sealed record SamiRow(
        string? ProviderId, string? Model, AiCallOutcome Outcome, string? ErrorCode,
        int LatencyMs, int PromptTokens, int CompletionTokens, decimal CostUsd);

    /// <summary>"opencode|deepseek-v4.1-flash|effort=high" and "deepseek-v4.1-flash" are the same model.</summary>
    internal static string ModelKey(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return string.Empty;
        var parts = model.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !p.StartsWith("effort=", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return parts.Length == 0 ? string.Empty : parts[^1].ToLowerInvariant();
    }

    public async Task<SamiMonitorReport> BuildSamiAsync(string window, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        // Candidate chat plus the companion calls that run on the OpenCode account (the same scope as the capacity alerts).
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => (r.FeatureCode == AiFeatureCodes.AiAssistantLearner
                    || (r.FeatureCode.StartsWith("companion.") && r.ProviderId == OpenCodeProvider))
                && r.CreatedAt >= start && r.CreatedAt < end && r.Outcome != AiCallOutcome.Cancelled)
            .OrderByDescending(r => r.CreatedAt)
            .Take(100_000)
            .Select(r => new SamiRow(
                r.ProviderId, r.Model, r.Outcome, r.ErrorCode, r.LatencyMs, r.PromptTokens, r.CompletionTokens,
                r.CalculatedCostUsd ?? r.CostEstimateUsd))
            .ToListAsync(ct);

        var (primary, fallback) = await ConfiguredSamiModelsAsync(ct);
        var primaryKey = ModelKey(primary);

        static bool IsThrottle(SamiRow r) => r.ErrorCode is "provider_429" or "quota_exhausted";

        var models = rows
            .GroupBy(r => (Provider: r.ProviderId ?? "unknown", Model: r.Model ?? "unknown"))
            .Select(g =>
            {
                var ok = g.Where(x => x.Outcome == AiCallOutcome.Success).ToList();
                var lat = ok.Where(x => x.LatencyMs > 0).Select(x => x.LatencyMs).OrderBy(x => x).ToList();
                return new SamiModelUsage(
                    ProviderId: g.Key.Provider,
                    Model: g.Key.Model,
                    IsPrimary: primaryKey.Length > 0 && ModelKey(g.Key.Model) == primaryKey,
                    Requests: g.LongCount(),
                    Successes: ok.Count,
                    Failures: g.LongCount() - ok.Count,
                    SuccessPct: Pct(ok.Count, g.LongCount()),
                    AvgLatencyMs: lat.Count > 0 ? (int?)lat.Average() : null,
                    P95LatencyMs: Percentile(lat, 0.95),
                    InputTokens: g.Sum(x => (long)x.PromptTokens),
                    OutputTokens: g.Sum(x => (long)x.CompletionTokens),
                    CostUsd: Math.Round(g.Sum(x => x.CostUsd), 4),
                    Throttled: g.LongCount(IsThrottle));
            })
            .OrderByDescending(m => m.Requests)
            .ToList();

        long requests = rows.Count;
        long successes = rows.Count(r => r.Outcome == AiCallOutcome.Success);
        var throttled = rows.LongCount(IsThrottle);

        // Fallback rate = answered turns served by a model other than the configured primary.
        var servedByPrimary = models.Where(m => m.IsPrimary).Sum(m => m.Successes);
        double? fallbackPct = primaryKey.Length > 0 && successes > 0
            ? Math.Round((successes - servedByPrimary) * 100.0 / successes, 1)
            : null;

        var allowances = await SamiAllowanceAsync(end, ct);

        var alerts = new List<MonitoringAlert>();
        if (requests >= 10 && (requests - successes) * 10 >= requests)
        {
            alerts.Add(new MonitoringAlert("sami_failed_requests",
                (requests - successes) * 4 >= requests ? "critical" : "warning", "Sami failed requests",
                $"{requests - successes} of {requests} Sami model calls failed in {window}.", SamiRoute));
        }

        if (throttled > 0)
        {
            alerts.Add(new MonitoringAlert("sami_provider_throttled", "critical", "Sami provider throttled",
                $"{throttled} Sami call(s) were throttled or hit a quota in {window}; check the OpenCode console allowance.", SamiRoute));
        }

        if (fallbackPct is >= 25.0 && successes >= 20)
        {
            alerts.Add(new MonitoringAlert("sami_fallback_rate", "warning", "Sami is leaning on its fallback",
                $"{fallbackPct:0.#}% of answered Sami turns in {window} were served by the fallback model instead of the primary.", SamiRoute));
        }

        foreach (var a in allowances.Where(a => a.Ratio >= 0.75))
        {
            alerts.Add(new MonitoringAlert($"sami_allowance:{a.ModelKey}", a.Ratio >= 0.9 ? "critical" : "warning",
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
            Alerts: alerts);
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
