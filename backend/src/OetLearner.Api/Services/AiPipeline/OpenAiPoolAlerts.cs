using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>Alert-only e-mails for the OpenAI funding pool. There is deliberately one hard-coded recipient source:
/// the single <c>openai.pool.reset_alert_email</c> tunable. No CC/BCC, admin broadcast or fallback exists.</summary>
public interface IOpenAiPoolAlerts
{
    /// <summary>Live voice was served by the configured paid key after the pool had no usable credit account.</summary>
    Task NotePaidFallbackAsync(string featureLabel, CancellationToken ct);

    /// <summary>Called by the background scan. Sends only when every active Codex seat is exhausted and the
    /// repeat/dedup rule allows it; clears the latch when at least one seat serves again.</summary>
    Task ReportCodexStateAsync(bool allExhausted, IReadOnlyList<string> exhaustedSeatLines, CancellationToken ct);
}

public sealed class OpenAiPoolAlerts(
    LearnerDbContext db,
    IEmailSender email,
    TimeProvider clock,
    ILogger<OpenAiPoolAlerts> logger) : IOpenAiPoolAlerts
{
    public const string PaidFlagPrefix = "openai_pool_paid_alert.";
    public const string CodexStateFlagKey = "openai_pool_codex_alert_state";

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

            try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, Tunables.OpenAiPoolAlertScanMinutes.Value)), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
