using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>The providers the Command Centre may call, read from the live tunable (the same rule <c>AiccModelCaller</c> enforces).</summary>
public static class AiccPgProviders
{
    public static HashSet<string> Allowed()
        => Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
}

public sealed record AiccPgCircuitView(string State, DateTimeOffset? OpenUntil, int FailureCount, string? LastFailureCode, DateTimeOffset? LastFailureAt, bool AlwaysOn);

/// <summary>One provider row for the status board. There is deliberately no key, key hint, base URL or provider error text here (a provider's error body can echo part of a
/// request or a key): only whether a key exists and the status of the last connection test.</summary>
public sealed record AiccPgProviderStatus(
    string Code, string Name, string Dialect, string Category, string DefaultModel, bool KeyPresent, bool AllowedByCommandCentre,
    bool UsableByCommandCentre, string UsableNote, int FailoverPriority, bool ParticipatesInAutoSelection, AiccPgCircuitView? Circuit,
    DateTimeOffset? LastTestedAt, string? LastTestStatus, DateTimeOffset? LastProbeAt, double? LastProbeAgeHours,
    int ProbedModels, int Calls24h, int Failures24h);

public sealed record AiccPgCatalogueModel(
    string Model, bool Probed, string ProbeStatus, string? ProbeDetail, DateTimeOffset? ProbedAt, bool IsDefaultModel, bool Tools, bool Vision,
    bool Documents, bool JsonMode, bool Embeddings, bool Streaming, bool Thinking, bool ThinkingCanBeDisabled, IReadOnlyList<string> Efforts,
    int MaxTokensCeiling, int ContextTokens);

public sealed record AiccPgCatalogueProvider(
    string Code, string Name, string Dialect, string Category, bool KeyPresent, bool AllowedByCommandCentre, string DefaultModel, IReadOnlyList<AiccPgCatalogueModel> Models);

public sealed record AiccPgSpendAlert(int ThresholdPct, string Level, string Day, decimal SpentUsd, decimal CapUsd, double Pct, string Message);

/// <summary>The month figures (owner cost brief, 2 Dec 2026) use the same percentage ladder against the monthly dollar limit. Display only: an alert never stops a call.</summary>
public sealed record AiccPgSpendAlerts(
    decimal SpentTodayUsd, decimal DailyCapUsd, bool CapSet, double PctOfCap, IReadOnlyList<int> Ladder, int HighestThresholdReached,
    IReadOnlyList<AiccPgSpendAlert> Alerts, bool Truncated, string Note,
    decimal SpentThisMonthUsd = 0m, decimal MonthlyCapUsd = 0m, bool MonthlyCapSet = false, double PctOfMonthlyCap = 0d, int MonthlyHighestThresholdReached = 0,
    string? MonthlyMessage = null);

public sealed record AiccPgEstimate(
    string Kind, int Calls, string? Provider, string? Model, int SampleSize, int WindowCalls, decimal? AverageCostUsd, decimal? EstimateUsd,
    decimal DailyCapUsd, decimal SpentTodayUsd, decimal? RemainingTodayUsd, bool? ExceedsRemaining, string Label);

/// <summary>One provider's API-credit grant in force: the newest grant that has started (the rule the ledger's funding label and the AI Pipelines credit guard use).</summary>
public sealed record AiccPgCreditGrantLine(
    string Provider, decimal GrantUsd, decimal SpentUsd, decimal RemainingUsd, DateTimeOffset StartsAt, DateTimeOffset? ExpiresAt, bool Expired, string? Note);

/// <summary>The included credit left on the API-credit grants an admin entered on AI Pipelines. Entered by hand, never read from a provider.</summary>
public sealed record AiccPgCreditBalance(decimal RemainingUsd, IReadOnlyList<AiccPgCreditGrantLine> Grants, string Note);

public sealed record AiccPgFailedStep(string Name, int Ordinal, int AttemptCount, int MaxAttempts, string? ErrorMessage);

public sealed record AiccPgFailedJob(
    string Id, string AgentId, string BundleId, string Kind, string Status, string? ErrorCode, string? ErrorMessage, DateTimeOffset UpdatedAt,
    IReadOnlyList<AiccPgFailedStep> FailedSteps);

public sealed record AiccPgFailedCall(
    string Id, string Kind, string Provider, string? Model, string Status, string? ErrorCode, int LatencyMs, string? JobId, string? AgentId,
    string? AssetVersionId, string? ActorId, DateTimeOffset CreatedAt);

public sealed record AiccPgErrorCount(string Code, int Count);

public sealed record AiccPgErrorView(IReadOnlyList<AiccPgFailedJob> Jobs, IReadOnlyList<AiccPgFailedCall> Calls, IReadOnlyList<AiccPgErrorCount> ErrorCodes);

/// <summary>Provider status board, model catalogue, spend alerts, batch estimates and the failure trace view (spec sections 04 and 12, "Operations").
/// Read-only: nothing here changes a provider, a route or a setting, and no key material is ever read into a result.</summary>
public interface IAiccPgOperationsService
{
    Task<IReadOnlyList<AiccPgProviderStatus>> ProviderBoardAsync(CancellationToken ct);
    Task<IReadOnlyList<AiccPgCatalogueProvider>> ModelCatalogueAsync(CancellationToken ct);
    Task<AiccPgSpendAlerts> SpendAlertsAsync(CancellationToken ct);

    /// <summary>The remaining balance of the active API-credit grants entered on AI Pipelines (read-only, same "remaining" rule as AI Pipelines).</summary>
    Task<AiccPgCreditBalance> CreditBalanceAsync(CancellationToken ct);
    Task<AiccPgEstimate> EstimateAsync(string kind, int count, string? provider, string? model, CancellationToken ct);
    Task<AiccPgErrorView> ErrorsAsync(int take, CancellationToken ct);
}

public sealed class AiccPgOperationsService(LearnerDbContext db, IAiProviderRegistry registry, IAiccSpendGuard guard) : IAiccPgOperationsService
{
    /// <summary>Safety bound for the spend history; the alert list says so when it was reached.</summary>
    private const int MaxLedgerRows = 100_000;

    public async Task<IReadOnlyList<AiccPgProviderStatus>> ProviderBoardAsync(CancellationToken ct)
    {
        var providers = await registry.ListActiveAsync(ct);
        var allowed = AiccPgProviders.Allowed();
        var circuits = await db.AiCircuitStates.AsNoTracking().Where(s => s.Kind == AiCircuitBreakerStore.KindProvider).ToListAsync(ct);
        var probes = await db.AiProviderModelCapabilities.AsNoTracking()
            .Select(c => new { c.ProviderCode, c.ProbedAtUtc, c.ProbeStatus })
            .ToListAsync(ct);
        var since = DateTimeOffset.UtcNow.AddHours(-24);
        var activity = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since)
            .GroupBy(l => l.Provider)
            .Select(g => new { Provider = g.Key, Calls = g.Count(), Failures = g.Count(l => l.Status != "ok") })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var board = new List<AiccPgProviderStatus>();
        foreach (var provider in providers)
        {
            // Only whether a key exists is read: the decrypted value never leaves this loop iteration and is never logged or returned.
            var keyPresent = !string.IsNullOrEmpty(await registry.GetPlatformKeyAsync(provider.Code, ct));
            var allowedHere = allowed.Contains(provider.Code.ToLowerInvariant());
            var isChat = provider.Category == AiProviderCategory.TextChat;
            var usable = allowedHere && keyPresent && isChat;
            var note = !isChat ? $"A {provider.Category} provider: the Command Centre calls text providers only."
                : !allowedHere ? "Not in the list of providers the Command Centre may call (Tunables)."
                : !keyPresent ? "No platform key is stored for this provider."
                : "Ready for Command Centre calls.";

            AiccPgCircuitView? circuit = null;
            if (AiCircuitBreakerStore.IsAlwaysOn(AiCircuitBreakerStore.KindProvider, provider.Code))
            {
                circuit = new AiccPgCircuitView("always_on", null, 0, null, null, true);
            }
            else
            {
                var row = circuits.FirstOrDefault(s => string.Equals(s.Key, provider.Code, StringComparison.OrdinalIgnoreCase));
                if (row is not null)
                    circuit = new AiccPgCircuitView(row.State, row.OpenUntil, row.FailureCount, row.LastFailureCode, row.LastFailureAt, false);
            }

            var providerProbes = probes.Where(x => string.Equals(x.ProviderCode, provider.Code, StringComparison.OrdinalIgnoreCase)).ToList();
            DateTimeOffset? lastProbe = providerProbes.Where(x => x.ProbedAtUtc.HasValue).Select(x => x.ProbedAtUtc).Max();
            var probedModels = providerProbes.Count(x => x.ProbeStatus is "ok" or "partial");
            var seen = activity.FirstOrDefault(a => string.Equals(a.Provider, provider.Code, StringComparison.OrdinalIgnoreCase));

            board.Add(new AiccPgProviderStatus(
                provider.Code, provider.Name, provider.Dialect.ToString(), provider.Category.ToString(), provider.DefaultModel, keyPresent, allowedHere, usable, note,
                provider.FailoverPriority, provider.ParticipatesInAutoSelection, circuit, provider.LastTestedAt, provider.LastTestStatus,
                lastProbe, lastProbe is null ? null : Math.Round((now - lastProbe.Value).TotalHours, 1), probedModels, seen?.Calls ?? 0, seen?.Failures ?? 0));
        }

        return board;
    }

    public async Task<IReadOnlyList<AiccPgCatalogueProvider>> ModelCatalogueAsync(CancellationToken ct)
    {
        var providers = (await registry.ListActiveAsync(ct)).Where(p => p.Category == AiProviderCategory.TextChat).ToList();
        var allowed = AiccPgProviders.Allowed();
        var capabilities = await db.AiProviderModelCapabilities.AsNoTracking().ToListAsync(ct);

        var catalogue = new List<AiccPgCatalogueProvider>();
        foreach (var provider in providers)
        {
            var rows = capabilities
                .Where(c => string.Equals(c.ProviderCode, provider.Code, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Model, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var models = rows.Select(c => ToModel(c, string.Equals(c.Model, provider.DefaultModel, StringComparison.OrdinalIgnoreCase))).ToList();
            if (!string.IsNullOrWhiteSpace(provider.DefaultModel)
                && !rows.Any(c => string.Equals(c.Model, provider.DefaultModel, StringComparison.OrdinalIgnoreCase)))
            {
                models.Insert(0, NotProbed(provider.DefaultModel));
            }

            var keyPresent = !string.IsNullOrEmpty(await registry.GetPlatformKeyAsync(provider.Code, ct));
            catalogue.Add(new AiccPgCatalogueProvider(
                provider.Code, provider.Name, provider.Dialect.ToString(), provider.Category.ToString(), keyPresent,
                allowed.Contains(provider.Code.ToLowerInvariant()), provider.DefaultModel, models));
        }

        return catalogue;
    }

    public async Task<AiccPgSpendAlerts> SpendAlertsAsync(CancellationToken ct)
    {
        var cap = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        var ladder = ParseLadder();
        var spentToday = await guard.SpentTodayAsync(ct);
        var todayStart = new DateTimeOffset(DateTimeOffset.UtcNow.Date, TimeSpan.Zero);
        var since = todayStart.AddDays(-Tunables.AiccPgAlertHistoryDays.Value);

        // The month, against the monthly dollar limit, on the same ladder.
        var monthCap = (decimal)Tunables.AiccMonthlySpendCapUsd.Value;
        var spentMonth = await guard.SpentThisMonthAsync(ct);
        var monthPct = monthCap > 0 ? Math.Round((double)(spentMonth / monthCap * 100m), 1) : 0d;
        var monthHighest = monthCap > 0 ? ladder.Where(t => monthPct >= t).DefaultIfEmpty(0).Max() : 0;
        string? monthMessage;
        if (monthCap <= 0) monthMessage = "No monthly limit is set (Tunables: Monthly spend limit), so there are no monthly alerts.";
        else if (monthHighest >= 100) monthMessage = "This month: the monthly limit of " + AiccSpend.Usd(monthCap) + " USD was reached (" + AiccSpend.Usd(spentMonth) + " USD).";
        else if (monthHighest > 0)
            monthMessage = "This month: spend reached " + monthPct.ToString("0.#", CultureInfo.InvariantCulture) + " percent of the monthly limit (" + AiccSpend.Usd(spentMonth)
                + " of " + AiccSpend.Usd(monthCap) + " USD), past the " + monthHighest + " percent threshold.";
        else monthMessage = null;

        if (cap <= 0)
        {
            return new AiccPgSpendAlerts(spentToday, 0, false, 0, ladder, 0, [], false,
                "No daily limit is set (Tunables: Daily spend limit), so there are no daily spend alerts. Set a limit to get alerts at the thresholds above.",
                spentMonth, monthCap, monthCap > 0, monthPct, monthHighest, monthMessage);
        }

        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.CreatedAt >= since)
            .OrderByDescending(l => l.CreatedAt)
            .Take(MaxLedgerRows + 1)
            .Select(l => new { l.CreatedAt, l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);
        var truncated = rows.Count > MaxLedgerRows;
        if (truncated) rows = rows.Take(MaxLedgerRows).ToList();

        var perDay = rows
            .GroupBy(r => r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparer.Ordinal)
            .Select(g => new { Day = g.Key, Spent = g.Sum(r => r.ActualChargeUsd ?? r.EstimatedCostUsd) })
            .OrderByDescending(x => x.Day, StringComparer.Ordinal)
            .ToList();

        var today = todayStart.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var alerts = new List<AiccPgSpendAlert>();
        foreach (var day in perDay)
        {
            // Today's figure always comes from the spend guard (the one the daily limit itself uses), not from the bounded history query.
            var spent = day.Day == today ? spentToday : day.Spent;
            var alert = BuildAlert(day.Day, spent, cap, ladder, day.Day == today);
            if (alert is not null) alerts.Add(alert);
        }

        if (!alerts.Any(a => a.Day == today))
        {
            var todayAlert = BuildAlert(today, spentToday, cap, ladder, true);
            if (todayAlert is not null) alerts.Insert(0, todayAlert);
        }

        var pct = (double)(spentToday / cap * 100m);
        var highest = ladder.Where(t => pct >= t).DefaultIfEmpty(0).Max();
        return new AiccPgSpendAlerts(spentToday, cap, true, Math.Round(pct, 1), ladder, highest, alerts, truncated,
            "Alerts are shown only: they never stop a call. The daily and monthly limits themselves refuse new paid actions when they are reached. Past days are compared against today's limit.",
            spentMonth, monthCap, monthCap > 0, monthPct, monthHighest, monthMessage);
    }

    public async Task<AiccPgCreditBalance> CreditBalanceAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Only API credits: Cloud Session Credits are a separate balance and never offset API spend (owner directive 2026-10-15).
        var grants = await db.AiCreditGrants.AsNoTracking()
            .Where(g => g.Kind == AiCreditGrantKinds.ApiCredit && g.StartsAt <= now)
            .OrderByDescending(g => g.StartsAt)
            .ToListAsync(ct);

        var lines = new List<AiccPgCreditGrantLine>();
        foreach (var grant in grants.GroupBy(g => g.ProviderCode, StringComparer.Ordinal).Select(g => g.First()).OrderBy(g => g.ProviderCode, StringComparer.Ordinal))
        {
            // The same computation AI Pipelines shows: the grant minus the provider's priced usage since the grant started. An expired grant is exhausted.
            var spent = await AiUsageLedger.SpendUsdAsync(db, grant.ProviderCode, grant.StartsAt, null, ct);
            var expired = grant.ExpiresAt is { } expiresAt && expiresAt <= now;
            var remaining = expired ? 0m : Math.Max(0m, grant.GrantUsd - spent);
            lines.Add(new AiccPgCreditGrantLine(
                grant.ProviderCode, grant.GrantUsd, decimal.Round(spent, 4), decimal.Round(remaining, 4), grant.StartsAt, grant.ExpiresAt, expired,
                expired ? "This grant has expired, so nothing is left on it." : null));
        }

        var note = lines.Count == 0
            ? "No API-credit grant has been entered on AI Pipelines, so no included credit is known. Entered on AI Pipelines, not read from Anthropic."
            : "Entered on AI Pipelines, not read from Anthropic. Remaining = the grant minus the provider's priced usage since the grant started, across all of the platform's "
              + "calls on that provider (not only the Command Centre's). The provider's own billing console decides what a credit really covers.";
        return new AiccPgCreditBalance(lines.Sum(l => l.RemainingUsd), lines, note);
    }

    public async Task<AiccPgEstimate> EstimateAsync(string kind, int count, string? provider, string? model, CancellationToken ct)
    {
        if (kind is not (AiccPurposes.Generation or AiccPurposes.Review or AiccPurposes.Simulation))
            throw ApiException.Validation("aicc_estimate_kind_invalid", "The kind must be generation, review or simulation.");
        if (count is < 1 or > 100000)
            throw ApiException.Validation("aicc_estimate_count_invalid", "The number of calls must be between 1 and 100,000.");

        var window = Tunables.AiccPgEstimateWindowCalls.Value;
        var query = db.AiccLedgerEntries.AsNoTracking().Where(l => l.Kind == kind && l.Status == "ok");
        var providerCode = AiccPgText.Blank(provider)?.ToLowerInvariant();
        if (providerCode is not null) query = query.Where(l => l.Provider == providerCode);
        var modelId = AiccPgText.Blank(model);
        if (modelId is not null) query = query.Where(l => l.Model == modelId);

        var rows = await query.OrderByDescending(l => l.CreatedAt).Take(window)
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);

        var cap = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        var spent = await guard.SpentTodayAsync(ct);
        decimal? average = rows.Count == 0 ? null : rows.Average(r => r.ActualChargeUsd ?? r.EstimatedCostUsd);
        decimal? estimate = average is null ? null : decimal.Round(average.Value * count, 4);
        decimal? remaining = cap > 0 ? Math.Max(0m, cap - spent) : null;
        bool? exceeds = estimate is null || remaining is null ? null : estimate > remaining;

        var label = rows.Count == 0
            ? "No earlier successful calls of this kind are in the ledger, so there is nothing to estimate from. Run one call first."
            : $"Estimate only: {count:N0} calls times the average cost of the last {rows.Count} successful {kind} calls. Real cost depends on input size and the provider's pricing.";
        return new AiccPgEstimate(kind, count, providerCode, modelId, rows.Count, window, average is null ? null : decimal.Round(average.Value, 6), estimate,
            cap, spent, remaining, exceeds, label);
    }

    public async Task<AiccPgErrorView> ErrorsAsync(int take, CancellationToken ct)
    {
        var limit = Math.Clamp(take <= 0 ? Tunables.AiccPgErrorViewRows.Value : take, 1, 500);

        var jobs = await db.AiccJobs.AsNoTracking()
            .Where(j => j.Status == AiccJobStatuses.Failed || j.Status == AiccJobStatuses.Blocked)
            .OrderByDescending(j => j.UpdatedAt)
            .Take(limit)
            .ToListAsync(ct);
        var jobIds = jobs.Select(j => j.Id).ToList();
        var failedSteps = jobIds.Count == 0
            ? new List<AiccJobStep>()
            : await db.AiccJobSteps.AsNoTracking().Where(s => jobIds.Contains(s.JobId) && s.Status == AiccStepStatuses.Failed).OrderBy(s => s.Ordinal).ToListAsync(ct);

        var calls = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.Status != "ok")
            .OrderByDescending(l => l.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);

        var jobViews = jobs.Select(j => new AiccPgFailedJob(
            j.Id, j.AgentId, j.BundleId, j.Kind, j.Status, j.ErrorCode, j.ErrorMessage, j.UpdatedAt,
            failedSteps.Where(s => s.JobId == j.Id).Select(s => new AiccPgFailedStep(s.Name, s.Ordinal, s.AttemptCount, s.MaxAttempts, s.ErrorMessage)).ToList())).ToList();
        var callViews = calls.Select(c => new AiccPgFailedCall(
            c.Id, c.Kind, c.Provider, c.Model, c.Status, c.ErrorCode, c.LatencyMs, c.JobId, c.AgentId, c.AssetVersionId, c.ActorId, c.CreatedAt)).ToList();
        var codes = calls.GroupBy(c => c.ErrorCode ?? "(none)", StringComparer.Ordinal)
            .Select(g => new AiccPgErrorCount(g.Key, g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        return new AiccPgErrorView(jobViews, callViews, codes);
    }

    // ── internals ───────────────────────────────────────────────────────────

    private static int[] ParseLadder()
    {
        var parsed = Tunables.AiccPgAlertLadderPct.Value
            .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= 1000 ? value : 0)
            .Where(value => value > 0)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
        return parsed.Length > 0 ? parsed : new[] { 50, 75, 90, 100 };
    }

    private static AiccPgSpendAlert? BuildAlert(string day, decimal spent, decimal cap, int[] ladder, bool isToday)
    {
        var pct = (double)(spent / cap * 100m);
        var crossed = ladder.Where(t => pct >= t).ToList();
        if (crossed.Count == 0) return null;
        var threshold = crossed.Max();
        var level = threshold >= 100 ? "limit_reached" : threshold >= 90 ? "critical" : threshold >= 75 ? "warning" : "notice";
        var whose = isToday ? "Today" : day;
        var message = threshold >= 100
            ? $"{whose}: the daily limit of {cap:0.####} USD was reached ({spent:0.####} USD)."
            : $"{whose}: spend reached {Math.Round(pct, 1)} percent of the daily limit ({spent:0.####} of {cap:0.####} USD), past the {threshold} percent threshold.";
        return new AiccPgSpendAlert(threshold, level, day, spent, cap, Math.Round(pct, 1), message);
    }

    private static AiccPgCatalogueModel ToModel(AiProviderModelCapability c, bool isDefault)
    {
        var usable = c.ProbeStatus is "ok" or "partial";
        var efforts = c.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return new AiccPgCatalogueModel(
            c.Model, usable, c.ProbeStatus, c.ProbeDetail, c.ProbedAtUtc, isDefault, c.SupportsTools, c.SupportsVision, c.SupportsDocuments, c.SupportsJsonMode,
            c.SupportsEmbeddings, c.SupportsStreaming, c.SupportsThinking, c.ThinkingCanBeDisabled, efforts, c.MaxTokensCeiling, c.ContextTokens);
    }

    private static AiccPgCatalogueModel NotProbed(string model)
        => new(model, false, "not live-probed", "This model has never been live-probed. Run the capability probe on the AI providers page before relying on it.", null, true,
            false, false, false, false, false, false, false, false, Array.Empty<string>(), 0, 0);
}
