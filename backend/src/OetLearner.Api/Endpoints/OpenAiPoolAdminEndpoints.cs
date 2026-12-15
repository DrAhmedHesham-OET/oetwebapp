using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>Admin control plane for the OpenAI funding pool: API credit grants, expiry-first ordering, Codex seat
/// state and the single-recipient alert controls. It never returns key material and never writes a saved pipeline order.</summary>
public static class OpenAiPoolAdminEndpoints
{
    public static IEndpointRouteBuilder MapOpenAiPoolAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai/openai-pool")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("", async (
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            CancellationToken ct) => Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct)));

        group.MapPost("/grants", async (
            OpenAiGrantDto dto,
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            await registry.SaveGrantAsync(ToInput(null, dto), actor.Id, actor.Name, ct);
            return Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct));
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/grants/{id}", async (
            string id,
            OpenAiGrantDto dto,
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            await registry.SaveGrantAsync(ToInput(id, dto), actor.Id, actor.Name, ct);
            return Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct));
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/grants/{id}", async (
            string id,
            IOpenAiPoolRegistry registry,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            if (!await registry.DeleteGrantAsync(id, actor.Id, actor.Name, ct))
                throw ApiException.NotFound("openai_grant_missing", "That grant no longer exists.");
            return Results.Ok(new { deleted = id });
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private static OpenAiPoolGrantInput ToInput(string? id, OpenAiGrantDto dto) => new(
        id ?? dto.Id, dto.AccountId ?? string.Empty, dto.Label ?? string.Empty, dto.Kind ?? "promo", dto.AmountUsd,
        dto.StartsAt ?? DateTimeOffset.UtcNow, dto.ExpiresAt ?? DateTimeOffset.UtcNow, dto.Notes, dto.IsActive);

    private static (string Id, string Name) Actor(HttpContext http)
    {
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        return (id, http.User.FindFirstValue(ClaimTypes.Name) ?? id);
    }

    private static async Task<object> OverviewAsync(
        IOpenAiPoolRegistry registry,
        LearnerDbContext db,
        ISubscriptionAccountPool pool,
        ISubscriptionAccountStateProvider state,
        ICodexAccessTokenStore tokens,
        LiveVoiceOptions liveVoice,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var accounts = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where p.Code == OpenAiFundingPool.ProviderCode
            select new { a.Id, a.Label, a.ApiKeyHint, a.IsActive, a.Priority, a.ExhaustedUntil, a.RequestsUsedThisMonth })
            .ToListAsync(ct);
        var order = await registry.GetOrderedApiAccountIdsAsync(ct);
        var orderRank = order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var grants = await registry.ListGrantsAsync(ct);
        var grantViews = grants.Select(g =>
        {
            var grantState = !g.IsActive ? "disabled" : g.ExpiresAt <= now ? "expired" : g.StartsAt > now ? "upcoming" : "active";
            return new
            {
                g.Id, g.AccountId, g.Label, g.Kind, g.AmountUsd, g.StartsAt, g.ExpiresAt, g.Notes, g.IsActive,
                state = grantState, g.UpdatedAt, g.UpdatedBy,
            };
        }).ToList();

        var apiAccounts = accounts
            .Select(a => new
            {
                a.Id, a.Label, a.ApiKeyHint, a.IsActive, a.Priority, a.ExhaustedUntil, a.RequestsUsedThisMonth,
                order = orderRank.TryGetValue(a.Id, out var rank) ? rank + 1 : accounts.Count + 1,
                grants = grantViews.Where(g => g.AccountId == a.Id).ToList(),
            })
            .OrderBy(a => a.order).ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Codex seats: refresh the read-only state, then pair it with the token status for each seeded/dedicated row.
        await pool.RefreshAsync(state, ct);
        var codexCodes = WritingSubscriptionProviderDefaults.CodexGroupCodes;
        var providerRows = await db.AiProviders.AsNoTracking()
            .Where(p => codexCodes.Contains(p.Code))
            .Select(p => new { p.Code, p.Name, p.IsActive })
            .ToListAsync(ct);
        var tokenStatuses = await tokens.GetAllStatusesAsync(ct);
        var seatStatuses = pool.Accounts.Where(a => codexCodes.Contains(a.ProviderCode, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(a => a.ProviderCode, StringComparer.OrdinalIgnoreCase);
        var codexSeats = codexCodes.Select(code =>
        {
            seatStatuses.TryGetValue(code, out var status);
            var p = providerRows.FirstOrDefault(r => r.Code == code);
            var windows = (status?.Windows ?? Array.Empty<SubscriptionAccountWindow>())
                .Select(w => new { w.Label, w.UsedTokens, w.Cap, w.UsedPct, w.ResetsAt }).ToList();
            tokenStatuses.TryGetValue(code, out var token);
            return new
            {
                providerCode = code,
                name = p?.Name ?? status?.Name ?? code,
                isActive = p?.IsActive ?? false,
                standing = status?.Standing.ToString().ToLowerInvariant() ?? "unknown",
                reachable = status?.Reachable ?? false,
                cooldownUntil = status?.CooldownUntil,
                lastQuotaErrorAt = status?.LastQuotaErrorAt,
                lastQuotaErrorKind = status?.LastQuotaErrorKind,
                windows,
                accessToken = token,
            };
        }).ToList();

        var alertEmail = Tunables.OpenAiPoolResetAlertEmail.Value;
        var lastCodexAlertAt = await ReadLastAlertAsync(db, OpenAiPoolAlerts.CodexStateFlagKey, ct);
        var activeNowUsd = grantViews.Where(g => g.state == "active").Sum(g => g.AmountUsd);
        var nextExpiry = grantViews.Where(g => g.state == "active").OrderBy(g => g.ExpiresAt).Select(g => (DateTimeOffset?)g.ExpiresAt).FirstOrDefault();

        return new
        {
            generatedAt = now,
            switches = new
            {
                liveVoicePoolEnabled = Tunables.SpeakingOpenAiFundingPoolEnabled.Value,
                parkHours = Tunables.SpeakingOpenAiFundingParkHours.Value,
                resetAlertEnabled = Tunables.OpenAiPoolResetAlertEnabled.Value,
                resetAlertEmail = alertEmail,
                resetAlertRepeatHours = Tunables.OpenAiPoolResetAlertRepeatHours.Value,
                paidAlertEnabled = Tunables.OpenAiPoolPaidAlertEnabled.Value,
                paidAlertCooldownHours = Tunables.OpenAiPoolPaidAlertCooldownHours.Value,
                alertScanMinutes = Tunables.OpenAiPoolAlertScanMinutes.Value,
            },
            totals = new
            {
                activeCreditUsd = activeNowUsd,
                nextExpiry,
                apiAccountCount = apiAccounts.Count,
                codexSeatCount = codexSeats.Count,
                codexSeatsServing = codexSeats.Count(s => s.isActive && s.standing == "serving"),
                paidFallbackConfigured = !string.IsNullOrWhiteSpace(liveVoice.OpenAiApiKey),
            },
            apiAccounts,
            grants = grantViews,
            codexSeats,
            lastCodexAlertAt,
            alertsSingleRecipient = string.IsNullOrWhiteSpace(alertEmail) ? null : alertEmail.Trim(),
        };
    }

    private static async Task<DateTimeOffset?> ReadLastAlertAsync(LearnerDbContext db, string key, CancellationToken ct)
    {
        var description = await db.FeatureFlags.AsNoTracking()
            .Where(f => f.Key == key).Select(f => f.Description).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(description)) return null;
        try
        {
            using var doc = JsonDocument.Parse(description);
            if (doc.RootElement.TryGetProperty("lastSentAt", out var value) && value.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(value.GetString(), out var at)) return at;
        }
        catch (JsonException) { }
        return null;
    }

    public sealed record OpenAiGrantDto(
        string? Id,
        string? AccountId,
        string? Label,
        string? Kind,
        decimal AmountUsd,
        DateTimeOffset? StartsAt,
        DateTimeOffset? ExpiresAt,
        string? Notes,
        bool IsActive = true);
}
