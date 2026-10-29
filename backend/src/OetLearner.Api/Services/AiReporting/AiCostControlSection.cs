using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Indexing;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>One provider's requests and estimated cost: today against yesterday and the previous seven days.</summary>
public sealed record AiCostControlProviderDay(
    string ProviderId,
    long Calls,
    long Failures,
    decimal CostUsd,
    long YesterdayCalls,
    decimal YesterdayCostUsd,
    double AverageCalls7,
    decimal AverageCostUsd7);

/// <summary>Why calls failed: the stored error code, how many, and one example of the provider's own wording.</summary>
public sealed record AiCostControlFailureReason(string ProviderId, string ErrorCode, long Calls, string? Example, string FeatureCodes = "");

/// <summary>One call source (a background job or a question path) of the Voyage usage.</summary>
public sealed record AiCostControlVoyageSource(string Source, long Calls, long Tokens, decimal ListPriceUsd);

/// <summary>Voyage embeddings: tokens against the free allowance, and what is left that could be cash.</summary>
public sealed record AiCostControlVoyage(
    long CallsToday,
    long TokensToday,
    decimal ListPriceUsdToday,
    long LifetimeTokens,
    long FreeAllowanceTokens,
    long FreeTokensUsedToday,
    long FreeTokensRemaining,
    decimal EstimatedCashUsdToday,
    IReadOnlyList<AiCostControlVoyageSource> Sources,
    decimal BackgroundSpentTodayUsd,
    decimal BackgroundBudgetUsd,
    bool BackgroundBudgetEnforced,
    string? ProviderHold);

/// <summary>Recurring operating cost against one-off projects, and the per-candidate figure.</summary>
public sealed record AiCostControlSplit(
    decimal RecurringUsd,
    long RecurringCalls,
    decimal ProjectUsd,
    long ProjectCalls,
    long ActiveCandidates,
    decimal CandidateUsd);

/// <summary>Section H-K of the daily report (owner order 2026-10-23): day-over-day, failure reasons, Voyage allowance, cost split.</summary>
public sealed record AiCostControlSection(
    IReadOnlyList<AiCostControlProviderDay> Providers,
    IReadOnlyList<AiCostControlFailureReason> FailureReasons,
    AiCostControlVoyage? Voyage,
    AiCostControlSplit Split,
    IReadOnlyList<string> Alerts);

internal static class AiCostControlBuilder
{
    /// <summary>Feature codes of one-off projects (a transcription or re-index run), not normal operating cost.</summary>
    private static bool IsProject(string feature, string? source)
        => feature.StartsWith("admin.listening.", StringComparison.Ordinal)
           || (feature == AiFeatureCodes.EmbeddingsGenerate
               && source is not null
               && !source.EndsWith(".query", StringComparison.Ordinal)
               && source != "other");

    public static async Task<AiCostControlSection> BuildAsync(
        LearnerDbContext db, DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct)
    {
        var yesterdayStart = periodStart.AddDays(-1);
        var weekStart = periodStart.AddDays(-7);

        async Task<Dictionary<string, (long Calls, long Failures, decimal Cost)>> ByProviderAsync(DateTimeOffset from, DateTimeOffset to)
            => (await db.AiUsageRecords.AsNoTracking()
                    .Where(r => r.CreatedAt >= from && r.CreatedAt < to && r.ProviderId != null)
                    .GroupBy(r => r.ProviderId!)
                    .Select(g => new
                    {
                        Provider = g.Key,
                        Calls = g.Count(),
                        Failures = g.Count(x => x.Outcome != AiCallOutcome.Success),
                        Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd),
                    })
                    .ToListAsync(ct))
                .ToDictionary(x => x.Provider, x => ((long)x.Calls, (long)x.Failures, x.Cost), StringComparer.Ordinal);

        var today = await ByProviderAsync(periodStart, periodEnd);
        var yesterday = await ByProviderAsync(yesterdayStart, periodStart);
        var week = await ByProviderAsync(weekStart, periodStart);

        var providers = today.Keys.Concat(yesterday.Keys).Distinct(StringComparer.Ordinal)
            .Select(p =>
            {
                today.TryGetValue(p, out var t);
                yesterday.TryGetValue(p, out var y);
                week.TryGetValue(p, out var w);
                return new AiCostControlProviderDay(p, t.Calls, t.Failures, t.Cost, y.Calls, y.Cost, w.Calls / 7d, w.Cost / 7m);
            })
            .OrderByDescending(p => p.CostUsd).ThenByDescending(p => p.Calls)
            .ToList();

        // Why calls failed: grouped by the stored error code (AiUsageRecord.ErrorCode), with one example wording each.
        var failureReasons = (await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.CreatedAt >= periodStart && r.CreatedAt < periodEnd && r.Outcome != AiCallOutcome.Success)
                .GroupBy(r => new { r.ProviderId, r.ErrorCode, r.FeatureCode })
                .Select(g => new { g.Key.ProviderId, g.Key.ErrorCode, g.Key.FeatureCode, Calls = g.Count(), Example = g.Max(x => x.ErrorMessage) })
                .OrderByDescending(x => x.Calls)
                .Take(80)
                .ToListAsync(ct))
            // One row per provider and error code; the feature codes behind it are listed so a refusal such as
            // feature_not_in_plan names the feature it hit instead of only a count.
            .GroupBy(x => (x.ProviderId, x.ErrorCode))
            .Select(g =>
            {
                var example = g.Select(x => x.Example).FirstOrDefault(m => !string.IsNullOrEmpty(m));
                return new AiCostControlFailureReason(
                    g.Key.ProviderId ?? "(refused before a provider)",
                    g.Key.ErrorCode ?? "unknown",
                    g.Sum(x => (long)x.Calls),
                    example is { Length: > 140 } ? example[..140] : example,
                    string.Join(", ", g.OrderByDescending(x => x.Calls).Take(5).Select(x => $"{x.FeatureCode ?? "?"} x{x.Calls}")));
            })
            .OrderByDescending(f => f.Calls)
            .Take(40)
            .ToList();

        var voyage = await BuildVoyageAsync(db, periodStart, periodEnd, ct);
        var split = await BuildSplitAsync(db, periodStart, periodEnd, ct);
        var alerts = BuildAlerts(providers, voyage);
        return new AiCostControlSection(providers, failureReasons, voyage, split, alerts);
    }

    private static async Task<AiCostControlVoyage?> BuildVoyageAsync(
        LearnerDbContext db, DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct)
    {
        var voyage = db.AiUsageRecords.AsNoTracking().Where(r => r.ProviderId == VoyageProviderDefaults.ProviderCode);
        var todayRows = await voyage
            .Where(r => r.CreatedAt >= periodStart && r.CreatedAt < periodEnd)
            .GroupBy(r => new { r.PolicyTrace, r.Outcome })
            .Select(g => new
            {
                g.Key.PolicyTrace,
                g.Key.Outcome,
                Calls = g.Count(),
                Tokens = g.Sum(x => (long)x.PromptTokens),
                Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd),
            })
            .ToListAsync(ct);
        if (todayRows.Count == 0) return null;

        var ok = todayRows.Where(r => r.Outcome == AiCallOutcome.Success).ToList();
        var tokensToday = ok.Sum(r => r.Tokens);
        var listToday = ok.Sum(r => r.Cost);
        var lifetimeBefore = await voyage
            .Where(r => r.Outcome == AiCallOutcome.Success && r.CreatedAt < periodStart)
            .SumAsync(r => (long?)r.PromptTokens, ct) ?? 0L;

        // Free tokens are used up in time order: what was free before today leaves the remainder for today.
        var allowance = Tunables.AiVoyageFreeTokensMillions.Value * 1_000_000L;
        var freeBefore = Math.Min(allowance, lifetimeBefore);
        var freeToday = Math.Min(tokensToday, allowance - freeBefore);
        var billableToday = tokensToday - freeToday;
        var perToken = tokensToday > 0 ? listToday / tokensToday : 0m;

        var sources = ok
            .GroupBy(r => AiCostControlSources.SourceOf(r.PolicyTrace), StringComparer.Ordinal)
            .Select(g => new AiCostControlVoyageSource(g.Key, g.Sum(x => (long)x.Calls), g.Sum(x => x.Tokens), g.Sum(x => x.Cost)))
            .OrderByDescending(s => s.Tokens)
            .Take(10)
            .ToList();

        var spent = 0m;
        try { spent = await BackgroundEmbeddingBudget.SpentTodayAsync(db, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { /* the figure is optional */ }

        var hold = EmbeddingProviderHealth.Current(DateTimeOffset.UtcNow);
        return new AiCostControlVoyage(
            todayRows.Sum(r => (long)r.Calls),
            tokensToday,
            listToday,
            lifetimeBefore + tokensToday,
            allowance,
            freeToday,
            Math.Max(0L, allowance - freeBefore - freeToday),
            Math.Round(billableToday * perToken, 4),
            sources,
            spent,
            (decimal)Tunables.AiBackgroundEmbeddingDailyBudgetUsd.Value,
            Tunables.AiBackgroundBudgetEnforced.Value,
            hold is { } h ? $"{h.Reason} until {h.Until:yyyy-MM-dd HH:mm} UTC ({(h.Permanent ? "credential or account problem" : "transient, backing off")})" : null);
    }

    private static async Task<AiCostControlSplit> BuildSplitAsync(
        LearnerDbContext db, DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct)
    {
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CreatedAt >= periodStart && r.CreatedAt < periodEnd && r.Outcome == AiCallOutcome.Success)
            .GroupBy(r => new { r.FeatureCode, r.PolicyTrace })
            .Select(g => new { g.Key.FeatureCode, g.Key.PolicyTrace, Calls = g.Count(), Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd) })
            .ToListAsync(ct);

        decimal recurring = 0, project = 0;
        long recurringCalls = 0, projectCalls = 0;
        foreach (var row in rows)
        {
            var source = row.FeatureCode == AiFeatureCodes.EmbeddingsGenerate ? AiCostControlSources.SourceOf(row.PolicyTrace) : null;
            if (IsProject(row.FeatureCode, source)) { project += row.Cost; projectCalls += row.Calls; }
            else { recurring += row.Cost; recurringCalls += row.Calls; }
        }

        var candidates = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CreatedAt >= periodStart && r.CreatedAt < periodEnd && r.UserId != null && r.Outcome == AiCallOutcome.Success)
            .GroupBy(_ => 1)
            .Select(g => new { Users = g.Select(x => x.UserId).Distinct().Count(), Cost = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd) })
            .FirstOrDefaultAsync(ct);

        return new AiCostControlSplit(recurring, recurringCalls, project, projectCalls, candidates?.Users ?? 0, candidates?.Cost ?? 0m);
    }

    private static List<string> BuildAlerts(IReadOnlyList<AiCostControlProviderDay> providers, AiCostControlVoyage? voyage)
    {
        var alerts = new List<string>();
        var multiple = Tunables.AiCostSpikeMultiple.Value;
        var minCalls = Tunables.AiCostSpikeMinRequests.Value;
        foreach (var p in providers.Where(p => p.Calls >= minCalls))
        {
            var baseline = Math.Max(1d, p.AverageCalls7);
            if (p.Calls >= baseline * multiple)
            {
                alerts.Add($"Request spike on {p.ProviderId}: {p.Calls:N0} requests today against a previous 7-day daily average of {p.AverageCalls7:N0} (x{p.Calls / baseline:0.#}); estimated cost ${p.CostUsd:0.00} against ${p.AverageCostUsd7:0.00}.");
            }
        }

        if (voyage is not null)
        {
            if (voyage.ProviderHold is not null)
                alerts.Add($"The embeddings provider is being held back: {voyage.ProviderHold}.");
            if (voyage.BackgroundSpentTodayUsd >= voyage.BackgroundBudgetUsd)
                alerts.Add($"Background embedding reached its daily budget: ${voyage.BackgroundSpentTodayUsd:0.00} of ${voyage.BackgroundBudgetUsd:0.00} (list price)"
                    + (voyage.BackgroundBudgetEnforced ? "; the jobs are paused until tomorrow (UTC)." : "; the budget is alert-only, nothing was paused."));
            if (voyage.FreeTokensRemaining == 0 && voyage.FreeAllowanceTokens > 0)
                alerts.Add("ESTIMATE, not confirmed by Voyage: our own count of lifetime embedding tokens has reached the configured free allowance (every model counted together, only calls this platform recorded), so further embeddings may now cost cash. Verify the real remaining balance on the Voyage dashboard before acting; a real exhaustion also shows as http_402/429 failures in the failure-reason table.");
        }

        return alerts;
    }
}

internal static class AiCostControlSources
{
    /// <summary>"embeddings.n=20;src=codebase.repair" gives "codebase.repair"; no tag gives "other".</summary>
    public static string SourceOf(string? policyTrace)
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

internal static class AiCostControlTables
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(long v) => v.ToString("N0", Inv);
    private static string Usd(decimal v) => "$" + v.ToString("0.0000", Inv);

    private static string Change(double now, double baseline)
        => baseline <= 0 ? (now > 0 ? "new" : "-") : ((now - baseline) / baseline * 100d).ToString("+0;-0;0", Inv) + "%";

    public static IEnumerable<ReportTable> Tables(AiCostControlSection s)
    {
        if (!Tunables.AiCostReportDayCompare.Value) yield break;

        yield return new ReportTable(
            "H. Requests and cost against recent days (by provider)",
            ["Provider", "Requests", "Failed", "Est. cost", "Yesterday", "Yesterday cost", "7-day avg/day", "Change vs avg"],
            s.Providers.Select(p => new[]
            {
                p.ProviderId, N(p.Calls), N(p.Failures), Usd(p.CostUsd), N(p.YesterdayCalls), Usd(p.YesterdayCostUsd),
                p.AverageCalls7.ToString("N0", Inv), Change(p.Calls, p.AverageCalls7),
            }).ToList(),
            "Estimated cost = the stored per-call estimate (subscription routes carry no cash). The previous 7 days exclude today.");

        yield return new ReportTable(
            "I. Why calls failed (grouped by error code)",
            ["Provider", "Error code", "Calls", "Feature codes (top 5)", "Example (provider's own wording)"],
            s.FailureReasons.Select(f => new[] { f.ProviderId, f.ErrorCode, N(f.Calls), f.FeatureCodes, f.Example ?? string.Empty }).ToList(),
            "A refused call is a failed row but is not billed. 'http_429' on Voyage is a rate limit, 'http_401/403' a rejected key, 'timeout'/'network_error' a call that never got an answer.");

        if (s.Voyage is { } v)
        {
            var rows = new List<string[]>
            {
                new[] { "Calls today", N(v.CallsToday), "all Voyage embeddings calls, failures included" },
                new[] { "Tokens billed today", N(v.TokensToday), "successful calls only" },
                new[] { "List-price estimate today", Usd(v.ListPriceUsdToday), "tokens x the provider row's price, before the free allowance" },
                new[] { "Free allowance (setting)", N(v.FreeAllowanceTokens), "Admin > Settings > All backend tunables > Voyage free-token allowance" },
                new[] { "Free tokens used today", N(v.FreeTokensUsedToday), "free tokens are consumed in time order" },
                new[] { "Free tokens remaining", N(v.FreeTokensRemaining), "estimate; the Voyage dashboard is the real balance" },
                new[] { "ESTIMATED CASH today (after free allowance)", Usd(v.EstimatedCashUsdToday), "what is left to pay for today, estimate only" },
                new[] { "Background jobs spent today (list price)", Usd(v.BackgroundSpentTodayUsd),
                    $"budget ${v.BackgroundBudgetUsd:0.00}/day, {(v.BackgroundBudgetEnforced ? "pauses the jobs" : "alert only")}" },
                new[] { "Provider hold", v.ProviderHold ?? "none", "set after a rate limit, outage or rejected key; background jobs wait, one probe call follows" },
            };
            foreach (var src in v.Sources)
                rows.Add([$"Source: {src.Source}", $"{N(src.Calls)} calls", $"{N(src.Tokens)} tokens, {Usd(src.ListPriceUsd)}"]);
            yield return new ReportTable("J. Voyage embeddings: free allowance and cash", ["Item", "Value", "Note"], rows);
        }

        yield return new ReportTable(
            "K. Recurring operating cost, one-off projects and per-candidate cost",
            ["Item", "Calls", "Est. cost"],
            [
                ["Recurring operations (assessments, Sami, OCR, live use)", N(s.Split.RecurringCalls), Usd(s.Split.RecurringUsd)],
                ["One-off projects (Listening transcription/audit, indexing and repair)", N(s.Split.ProjectCalls), Usd(s.Split.ProjectUsd)],
                [$"Candidates with AI usage today: {N(s.Split.ActiveCandidates)}", "-",
                    s.Split.ActiveCandidates > 0 ? Usd(s.Split.CandidateUsd / s.Split.ActiveCandidates) + " each" : "n/a"],
            ],
            "Per-candidate cost counts only calls made on behalf of a signed-in user. Subscription-served calls are $0 cash.");
    }
}
