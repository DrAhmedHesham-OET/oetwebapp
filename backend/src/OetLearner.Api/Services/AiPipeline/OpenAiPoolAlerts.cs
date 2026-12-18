using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>Month-to-date Gemini spend estimate: recorded Gemini text usage plus Gemini Live minutes priced exactly as the
/// AI Pipelines cost page prices live voice. An estimate; the figure in Google AI Studio prevails.</summary>
public sealed record GeminiMonthEstimate(DateTimeOffset MonthStart, decimal TextUsd, decimal LiveUsd)
{
    public decimal TotalUsd => TextUsd + LiveUsd;
}

public static class AiSpendEstimates
{
    /// <summary>Gemini text and Gemini Live share one key (<c>LiveVoice.GeminiApiKey</c>), so one estimate covers both.
    /// The month is the UTC calendar month.</summary>
    public static async Task<GeminiMonthEstimate> GeminiMonthToDateAsync(
        LearnerDbContext db, ICostBreakdownService costs, DateTimeOffset now, CancellationToken ct)
    {
        var utc = now.UtcDateTime;
        var monthStart = new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var text = await AiUsageLedger.SpendUsdAsync(db, AiPipelineDefaults.GeminiProvider, monthStart, null, ct);
        var live = await costs.LiveVoiceCostAsync(monthStart, now, ct);
        var liveUsd = live.Component.Rows.Where(r => r.ProviderId == "gemini").Sum(r => r.CostUsd);
        return new GeminiMonthEstimate(monthStart, text, liveUsd);
    }

    /// <summary>The whole percentages of <c>ai.gemini.alert_pcts</c>, ascending, ignoring anything that is not 1 to 1000.</summary>
    public static IReadOnlyList<int> ParsePcts(IReadOnlyList<string> items) => items
        .Select(s => int.TryParse(s.Trim().TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
        .Where(n => n is > 0 and <= 1000)
        .Distinct()
        .Take(10) // the month's sent list is stored in a 512-character field, so more than ten thresholds cannot be remembered
        .OrderBy(n => n)
        .ToList();
}

/// <summary>Alert-only e-mails for the OpenAI funding pool. There is deliberately one hard-coded recipient source:
/// the single <c>openai.pool.reset_alert_email</c> tunable. No CC/BCC, admin broadcast or fallback exists.</summary>
public interface IOpenAiPoolAlerts
{
    /// <summary>Live voice was served by the configured paid key after the pool had no usable credit account.</summary>
    Task NotePaidFallbackAsync(string featureLabel, CancellationToken ct);

    /// <summary>Called by the background scan. Sends only when every active Codex seat is exhausted and the
    /// repeat/dedup rule allows it; clears the latch when at least one seat serves again.</summary>
    Task ReportCodexStateAsync(bool allExhausted, IReadOnlyList<string> exhaustedSeatLines, CancellationToken ct);

    /// <summary>Called by the background scan. Alert only, never routing: a credit grant about to expire, no gift
    /// account left so that only the paid key can serve, the Gemini month-to-date estimate against the owner's cap, and
    /// the single Claude Max account's window. Each check sends at most one e-mail per its own cooldown or month.</summary>
    Task ScanFundingAndSpendAsync(
        IOpenAiPoolRegistry registry,
        ICostBreakdownService costs,
        IReadOnlyList<SubscriptionAccountStatus> maxAccounts,
        CancellationToken ct);
}

public sealed class OpenAiPoolAlerts(
    LearnerDbContext db,
    IEmailSender email,
    TimeProvider clock,
    ILogger<OpenAiPoolAlerts> logger) : IOpenAiPoolAlerts
{
    public const string PaidFlagPrefix = "openai_pool_paid_alert.";
    public const string CodexStateFlagKey = "openai_pool_codex_alert_state";
    public const string GrantExpiryFlagPrefix = "openai_pool_grant_expiry_alert.";
    public const string NoGiftRouteFlagKey = "openai_pool_no_gift_alert_state";
    public const string GeminiMonthFlagKey = "ai_gemini_cap_alert_state";
    public const string MaxWindowFlagPrefix = "ai_max_window_alert.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task NotePaidFallbackAsync(string featureLabel, CancellationToken ct)
    {
        if (!Tunables.OpenAiPoolPaidAlertEnabled.Value) return;
        try
        {
            var now = clock.GetUtcNow();
            var feature = string.IsNullOrWhiteSpace(featureLabel) ? "openai" : featureLabel.Trim();
            var safe = new string(feature.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            if (safe.Length > 48) safe = safe[..48];
            var key = PaidFlagPrefix + safe;
            var cooldown = TimeSpan.FromHours(Math.Max(1, Tunables.OpenAiPoolPaidAlertCooldownHours.Value));
            var state = await ReadStateAsync<PaidState>(key, ct);
            if (state?.LastSentAt is { } last && now - last < cooldown) return;

            var recipient = Recipient();
            if (recipient is null) return;
            await email.SendAsync(new EmailMessage(
                To: recipient,
                Subject: "OpenAI pool: paid API fallback used",
                TextBody:
                    "The OpenAI funding pool fell through its free API credit accounts and the configured paid API key served a call.\r\n\r\n" +
                    $"Feature: {feature}\r\nTime (UTC): {now:yyyy-MM-dd HH:mm:ss}\r\n\r\n" +
                    "This is an alert only. Paid usage is never blocked by a dollar ceiling. Check the OpenAI billing console for the actual charge and add or replenish a credit account if needed.",
                Lane: EmailLane.Support,
                Category: "operations",
                EventKey: "OpenAiPoolAlert",
                CorrelationId: $"openai-paid-{safe}-{now:yyyyMMddHHmmss}"), ct);
            await WriteStateAsync(key, new PaidState(now), "OpenAI pool paid-fallback alert state", ct);
            logger.LogWarning("OpenAI pool paid fallback served {Feature}; alert sent to the configured single recipient.", feature);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "OpenAI pool paid-fallback alert could not be sent; paid usage continues.");
        }
    }

    public async Task ReportCodexStateAsync(bool allExhausted, IReadOnlyList<string> exhaustedSeatLines, CancellationToken ct)
    {
        if (!Tunables.OpenAiPoolResetAlertEnabled.Value) return;
        try
        {
            var now = clock.GetUtcNow();
            var state = await ReadStateAsync<CodexState>(CodexStateFlagKey, ct) ?? new CodexState(false, null);
            if (!allExhausted)
            {
                if (state.WasExhausted)
                    await WriteStateAsync(CodexStateFlagKey, state with { WasExhausted = false }, "OpenAI pool Codex quota alert state", ct);
                return;
            }

            var repeat = TimeSpan.FromHours(Math.Max(1, Tunables.OpenAiPoolResetAlertRepeatHours.Value));
            if (state.WasExhausted && state.LastSentAt is { } last && now - last < repeat) return;

            var recipient = Recipient();
            if (recipient is null) return;
            var lines = string.Join("\r\n", exhaustedSeatLines.Select(line => " - " + line));
            await email.SendAsync(new EmailMessage(
                To: recipient,
                Subject: "OpenAI pool: every Codex seat is exhausted — manual reset decision needed",
                TextBody:
                    "Every active Codex seat in the OpenAI pool is rate-limited or drained.\r\n\r\n" +
                    $"{lines}\r\n\r\n" +
                    "No manual reset was consumed. Review ChatGPT Usage and decide whether to use a reset; resets are never automatic.\r\n" +
                    "New OpenAI-assigned work falls through to the next enabled funding source.\r\n" +
                    $"Time (UTC): {now:yyyy-MM-dd HH:mm:ss}",
                Lane: EmailLane.Support,
                Category: "operations",
                EventKey: "OpenAiPoolAlert",
                CorrelationId: $"openai-codex-exhausted-{now:yyyyMMddHHmmss}"), ct);
            await WriteStateAsync(CodexStateFlagKey, new CodexState(true, now), "OpenAI pool Codex quota alert state", ct);
            logger.LogWarning("Every active Codex seat is exhausted; quota alert sent to the configured single recipient.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "OpenAI pool Codex quota alert could not be sent; the scan will retry.");
        }
    }

    public async Task ScanFundingAndSpendAsync(
        IOpenAiPoolRegistry registry,
        ICostBreakdownService costs,
        IReadOnlyList<SubscriptionAccountStatus> maxAccounts,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await RunCheckAsync("grant expiry", () => AlertGrantExpiryAsync(registry, now, ct));
        await RunCheckAsync("no gift account", () => AlertNoGiftRouteAsync(registry, now, ct));
        await RunCheckAsync("Gemini month", () => AlertGeminiMonthAsync(costs, now, ct));
        await RunCheckAsync("Claude Max window", () => AlertMaxWindowAsync(maxAccounts, now, ct));
    }

    private async Task RunCheckAsync(string name, Func<Task> check)
    {
        try { await check(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "OpenAI pool {Check} alert check failed; the scan will retry.", name);
        }
    }

    private async Task AlertGrantExpiryAsync(IOpenAiPoolRegistry registry, DateTimeOffset now, CancellationToken ct)
    {
        var days = Tunables.OpenAiPoolGrantExpiryAlertDays.Value;
        if (days <= 0) return;
        var horizon = now.AddDays(days);
        var cooldown = TimeSpan.FromHours(Math.Max(1, Tunables.OpenAiPoolGiftAlertCooldownHours.Value));
        var due = new List<(OpenAiPoolGrant Grant, string Key)>();
        foreach (var grant in await registry.ListGrantsAsync(ct))
        {
            if (!grant.IsActive || grant.StartsAt > now || grant.ExpiresAt <= now || grant.ExpiresAt > horizon) continue;
            var key = GrantExpiryFlagPrefix + grant.Id;
            var state = await ReadStateAsync<PaidState>(key, ct);
            if (state?.LastSentAt is { } last && now - last < cooldown) continue;
            due.Add((grant, key));
        }
        if (due.Count == 0) return;

        var recipient = Recipient();
        if (recipient is null) return;
        var labels = await PoolAccountLabelsAsync(ct);
        var lines = string.Join("\r\n", due.OrderBy(d => d.Grant.ExpiresAt).Select(d =>
            $" - {d.Grant.Label} ({labels.GetValueOrDefault(d.Grant.AccountId, d.Grant.AccountId)}): face value USD {d.Grant.AmountUsd:0.00}, expires {d.Grant.ExpiresAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC"));
        await email.SendAsync(new EmailMessage(
            To: recipient,
            Subject: "OpenAI pool: a credit grant expires soon",
            TextBody:
                $"These recorded OpenAI credit grants expire within {days} days.\r\n\r\n{lines}\r\n\r\n" +
                "The amounts are the face values an admin recorded, not a balance. Check the OpenAI billing console for what is really left.\r\n" +
                "After a grant expires its account is skipped (when that setting is on) and live voice moves to the next gift account, then to the paid key.\r\n" +
                "This is an alert only. Nothing is blocked or switched.\r\n" +
                $"Time (UTC): {now:yyyy-MM-dd HH:mm:ss}",
            Lane: EmailLane.Support,
            Category: "operations",
            EventKey: "OpenAiPoolAlert",
            CorrelationId: $"openai-grant-expiry-{now:yyyyMMddHHmmss}"), ct);
        foreach (var (_, key) in due)
            await WriteStateAsync(key, new PaidState(now), "OpenAI pool grant-expiry alert state", ct);
        logger.LogWarning("OpenAI pool grant-expiry alert sent for {Count} grant(s).", due.Count);
    }

    private async Task AlertNoGiftRouteAsync(IOpenAiPoolRegistry registry, DateTimeOffset now, CancellationToken ct)
    {
        // Only meaningful while the pool is on: with it off the paid key serves by design and the overview says so.
        if (!Tunables.OpenAiPoolNoGiftRouteAlertEnabled.Value || !Tunables.SpeakingOpenAiFundingPoolEnabled.Value) return;
        var plan = await registry.GetOrderPlanAsync(ct);
        var accountCount = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where p.Code == OpenAiFundingPool.ProviderCode
            select a.Id).CountAsync(ct);
        var noRoute = accountCount > 0 && !plan.Rows.Any(r => r.Tried);

        var state = await ReadStateAsync<LatchState>(NoGiftRouteFlagKey, ct) ?? new LatchState(false, null);
        if (!noRoute)
        {
            if (state.Active)
                await WriteStateAsync(NoGiftRouteFlagKey, state with { Active = false }, "OpenAI pool no-gift-account alert state", ct);
            return;
        }

        var cooldown = TimeSpan.FromHours(Math.Max(1, Tunables.OpenAiPoolGiftAlertCooldownHours.Value));
        if (state.Active && state.LastSentAt is { } last && now - last < cooldown) return;
        var recipient = Recipient();
        if (recipient is null) return;
        var lines = plan.Rows.Count == 0
            ? " - every gift account is switched off"
            : string.Join("\r\n", plan.Rows.Select(r => $" - {r.Label}: {r.Reason}"));
        await email.SendAsync(new EmailMessage(
            To: recipient,
            Subject: "OpenAI pool: no gift account is left, only the paid key can serve",
            TextBody:
                "Every OpenAI gift account is expired, parked, at its request cap or switched off, so live voice is served only by the configured paid key.\r\n\r\n" +
                $"{lines}\r\n\r\n" +
                "Add or renew a credit grant, or reset a parked account, if you want gift credit used first. This is an alert only; the paid key is never blocked.\r\n" +
                $"Time (UTC): {now:yyyy-MM-dd HH:mm:ss}",
            Lane: EmailLane.Support,
            Category: "operations",
            EventKey: "OpenAiPoolAlert",
            CorrelationId: $"openai-no-gift-{now:yyyyMMddHHmmss}"), ct);
        await WriteStateAsync(NoGiftRouteFlagKey, new LatchState(true, now), "OpenAI pool no-gift-account alert state", ct);
        logger.LogWarning("OpenAI pool has no gift account left; alert sent. Accounts: {Count}.", plan.Rows.Count);
    }

    private async Task AlertGeminiMonthAsync(ICostBreakdownService costs, DateTimeOffset now, CancellationToken ct)
    {
        var cap = (decimal)Tunables.AiGeminiMonthlyCapUsd.Value;
        if (cap <= 0m) return;
        var thresholds = AiSpendEstimates.ParsePcts(Tunables.AiGeminiAlertPcts.Value);
        if (thresholds.Count == 0) return;

        var estimate = await AiSpendEstimates.GeminiMonthToDateAsync(db, costs, now, ct);
        var pct = estimate.TotalUsd / cap * 100m;
        var month = now.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var state = await ReadStateAsync<GeminiMonthState>(GeminiMonthFlagKey, ct);
        var sent = state is not null && state.Month == month ? state.Sent : Array.Empty<int>();
        var reached = thresholds.Where(t => pct >= t && !sent.Contains(t)).ToList();
        if (reached.Count == 0) return;

        var recipient = Recipient();
        if (recipient is null) return;
        await email.SendAsync(new EmailMessage(
            To: recipient,
            Subject: $"Gemini: estimated spend reached {reached[^1]}% of your monthly cap",
            TextBody:
                $"The platform's month-to-date Gemini estimate is USD {estimate.TotalUsd:0.00} against the USD {cap:0.00} cap you entered ({pct:0}%).\r\n" +
                $"Estimate breakdown: Gemini text USD {estimate.TextUsd:0.00}, Gemini Live USD {estimate.LiveUsd:0.00}. Month (UTC): {month}.\r\n\r\n" +
                "This is an estimate (recorded Gemini text usage plus Gemini Live minutes at the live voice rate), not an invoice. The figure shown in Google AI Studio prevails.\r\n" +
                "Gemini text and Gemini Live use one key and share one cap.\r\n" +
                "This is an alert only. Gemini is never gated, demoted or removed from any plan.\r\n" +
                $"Time (UTC): {now:yyyy-MM-dd HH:mm:ss}",
            Lane: EmailLane.Support,
            Category: "operations",
            EventKey: "OpenAiPoolAlert",
            CorrelationId: $"gemini-cap-{month}-{reached[^1]}"), ct);
        await WriteStateAsync(GeminiMonthFlagKey, new GeminiMonthState(month, [.. sent, .. reached]), "Gemini monthly cap alert state", ct);
        logger.LogWarning("Gemini month-to-date estimate crossed {Threshold}% of the owner-entered cap; alert sent.", reached[^1]);
    }

    private async Task AlertMaxWindowAsync(IReadOnlyList<SubscriptionAccountStatus> maxAccounts, DateTimeOffset now, CancellationToken ct)
    {
        var threshold = Tunables.AiPoolMaxWindowAlertPct.Value;
        if (threshold <= 0) return;
        var cooldown = TimeSpan.FromHours(Math.Max(1, Tunables.AiPoolMaxWindowAlertCooldownHours.Value));
        foreach (var account in maxAccounts)
        {
            var worst = account.Windows
                .Where(w => w.UsedPct is not null)
                .OrderByDescending(w => w.UsedPct!.Value)
                .FirstOrDefault();
            if (worst is null || worst.UsedPct!.Value * 100.0 < threshold) continue;

            var safe = new string(account.ProviderCode.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            var key = MaxWindowFlagPrefix + safe;
            var state = await ReadStateAsync<PaidState>(key, ct);
            if (state?.LastSentAt is { } last && now - last < cooldown) continue;
            var recipient = Recipient();
            if (recipient is null) return;
            var resets = worst.ResetsAt is { } at ? $"{at.UtcDateTime:yyyy-MM-dd HH:mm} UTC" : "unknown";
            await email.SendAsync(new EmailMessage(
                To: recipient,
                Subject: $"Claude Max: {worst.Label} window is about {worst.UsedPct!.Value * 100.0:0}% used",
                TextBody:
                    $"The Claude Max account ({account.ProviderCode}) shows about {worst.UsedPct!.Value * 100.0:0}% of its {worst.Label} window used (alert threshold {threshold}%). The window resets at {resets}.\r\n\r\n" +
                    "This is an estimate from the account's own usage report. This is an alert only: Max is never switched off, demoted or removed from any plan, and no second Max account or subscription is created.\r\n" +
                    $"Time (UTC): {now:yyyy-MM-dd HH:mm:ss}",
                Lane: EmailLane.Support,
                Category: "operations",
                EventKey: "OpenAiPoolAlert",
                CorrelationId: $"max-window-{safe}-{now:yyyyMMddHHmmss}"), ct);
            await WriteStateAsync(key, new PaidState(now), "Claude Max window alert state", ct);
            logger.LogWarning("Claude Max window alert sent for {Provider}.", account.ProviderCode);
        }
    }

    private async Task<Dictionary<string, string>> PoolAccountLabelsAsync(CancellationToken ct)
    {
        var rows = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where p.Code == OpenAiFundingPool.ProviderCode
            select new { a.Id, a.Label }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => r.Label, StringComparer.Ordinal);
    }

    private static string? Recipient()
    {
        var value = Tunables.OpenAiPoolResetAlertEmail.Value?.Trim();
        return !string.IsNullOrWhiteSpace(value) && value.Contains('@') ? value : null;
    }

    private async Task<T?> ReadStateAsync<T>(string key, CancellationToken ct) where T : class
    {
        var description = await db.FeatureFlags.AsNoTracking()
            .Where(f => f.Key == key).Select(f => f.Description).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(description)) return null;
        try { return JsonSerializer.Deserialize<T>(description, Json); }
        catch (JsonException) { return null; }
    }

    private async Task WriteStateAsync<T>(string key, T state, string name, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var description = JsonSerializer.Serialize(state, Json);
        if (description.Length > 512) return;
        var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
        if (flag is null)
        {
            flag = new FeatureFlag
            {
                Id = "FLG-" + Guid.NewGuid().ToString("N")[..8],
                Name = name,
                Key = key,
                FlagType = FeatureFlagType.Operational,
                Owner = "Owner",
                CreatedAt = now,
            };
            db.FeatureFlags.Add(flag);
        }
        flag.Enabled = true;
        flag.RolloutPercentage = 0;
        flag.Description = description;
        flag.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    private sealed record PaidState(DateTimeOffset LastSentAt);
    private sealed record CodexState(bool WasExhausted, DateTimeOffset? LastSentAt);
    private sealed record LatchState(bool Active, DateTimeOffset? LastSentAt);
    private sealed record GeminiMonthState(string Month, int[] Sent);
}

/// <summary>Periodic read-only quota scan. It refreshes the subscription pool's account state and raises the single
/// all-seats-exhausted alert. It never consumes resets, changes routing or touches saved pipeline order.</summary>
public sealed class OpenAiPoolAlertWorker(
    IServiceScopeFactory scopes,
    ILogger<OpenAiPoolAlertWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var refreshed = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                var pool = scope.ServiceProvider.GetRequiredService<ISubscriptionAccountPool>();
                var state = scope.ServiceProvider.GetRequiredService<ISubscriptionAccountStateProvider>();
                var alerts = scope.ServiceProvider.GetRequiredService<IOpenAiPoolAlerts>();

                var active = await db.AiProviders.AsNoTracking()
                    .Where(p => p.IsActive && p.Code.StartsWith(WritingSubscriptionProviderDefaults.CodexCode))
                    .Select(p => p.Code).ToListAsync(stoppingToken);
                if (active.Count > 0)
                {
                    await pool.RefreshAsync(state, stoppingToken);
                    refreshed = true;
                    var activeSet = active.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var seats = pool.Accounts.Where(a => activeSet.Contains(a.ProviderCode)).ToList();
                    // Only a real quota cooldown or an admin drain makes a seat unusable for the alert. A high estimate
                    // (Parked) is still attempted and is deliberately not treated as exhausted.
                    var exhausted = seats.Count > 0
                        && seats.All(s => s.Standing is SubscriptionAccountStanding.Cooldown or SubscriptionAccountStanding.Drained)
                        && seats.Any(s => s.Standing == SubscriptionAccountStanding.Cooldown);
                    var lines = seats.Select(s =>
                    {
                        var until = s.CooldownUntil is { } at ? $" until {at:yyyy-MM-dd HH:mm} UTC" : string.Empty;
                        return $"{s.Name ?? s.ProviderCode} ({s.ProviderCode}): {s.Standing}{until}";
                    }).ToList();
                    await alerts.ReportCodexStateAsync(exhausted, lines, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "OpenAI pool quota alert scan failed; it will retry.");
            }

            // Gift-grant, Gemini month and Claude Max window alerts. Alert only: nothing here routes, gates or switches a provider.
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var pool = scope.ServiceProvider.GetRequiredService<ISubscriptionAccountPool>();
                var alerts = scope.ServiceProvider.GetRequiredService<IOpenAiPoolAlerts>();
                var registry = scope.ServiceProvider.GetRequiredService<IOpenAiPoolRegistry>();
                var costs = scope.ServiceProvider.GetRequiredService<ICostBreakdownService>();
                if (!refreshed && Tunables.AiPoolMaxWindowAlertPct.Value > 0)
                {
                    var state = scope.ServiceProvider.GetRequiredService<ISubscriptionAccountStateProvider>();
                    try { await pool.RefreshAsync(state, stoppingToken); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Claude Max usage refresh for the window alert failed; the last sample is used.");
                    }
                }

                var maxAccounts = pool.Accounts.Where(a => a.Group == SubscriptionAccountGroups.ClaudeMax).ToList();
                await alerts.ScanFundingAndSpendAsync(registry, costs, maxAccounts, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "OpenAI pool funding and spend alert scan failed; it will retry.");
            }

            try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, Tunables.OpenAiPoolAlertScanMinutes.Value)), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
