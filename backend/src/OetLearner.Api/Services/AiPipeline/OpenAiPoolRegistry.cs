using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>One API credit grant recorded against an OpenAI funding account. Amounts are face value in USD;
/// the OpenAI billing console remains the authority on the remaining balance.</summary>
public sealed record OpenAiPoolGrant(
    string Id,
    string AccountId,
    string Label,
    string Kind,
    decimal AmountUsd,
    DateTimeOffset StartsAt,
    DateTimeOffset ExpiresAt,
    string? Notes,
    bool IsActive,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy);

public sealed record OpenAiPoolGrantInput(
    string? Id,
    string AccountId,
    string Label,
    string Kind,
    decimal AmountUsd,
    DateTimeOffset StartsAt,
    DateTimeOffset ExpiresAt,
    string? Notes,
    bool IsActive);

/// <summary>Admin-managed credit grants for the OpenAI API funding pool. One FeatureFlag row per grant keeps this
/// additive (no migration); the flag key is the grant id, so concurrent loss is limited to one grant at a time.</summary>
public interface IOpenAiPoolRegistry
{
    Task<IReadOnlyList<OpenAiPoolGrant>> ListGrantsAsync(CancellationToken ct);

    /// <summary>Active API funding accounts in the order the pool tries them: earliest unexpired grant first,
    /// then the remaining accounts by their saved priority.</summary>
    Task<IReadOnlyList<string>> GetOrderedApiAccountIdsAsync(CancellationToken ct);

    Task<OpenAiPoolGrant> SaveGrantAsync(OpenAiPoolGrantInput input, string actorId, string actorName, CancellationToken ct);

    Task<bool> DeleteGrantAsync(string id, string actorId, string actorName, CancellationToken ct);

    Task RecomputeAccountPrioritiesAsync(CancellationToken ct);
}

public sealed class OpenAiPoolRegistry(
    LearnerDbContext db,
    TimeProvider clock,
    ILogger<OpenAiPoolRegistry> logger) : IOpenAiPoolRegistry
{
    public const string GrantKeyPrefix = "openai_pool_grant.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllowedKinds = ["promo", "monthly", "other"];

    public async Task<IReadOnlyList<OpenAiPoolGrant>> ListGrantsAsync(CancellationToken ct)
    {
        var rows = await db.FeatureFlags.AsNoTracking()
            .Where(f => f.Key.StartsWith(GrantKeyPrefix))
            .ToListAsync(ct);
        var grants = new List<OpenAiPoolGrant>(rows.Count);
        foreach (var row in rows)
        {
            var grant = Parse(row);
            if (grant is not null) grants.Add(grant);
        }
        return grants.OrderBy(g => g.ExpiresAt).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<string>> GetOrderedApiAccountIdsAsync(CancellationToken ct)
    {
        var providerId = await db.AiProviders.AsNoTracking()
            .Where(p => p.Code == OpenAiFundingPool.ProviderCode)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(ct);
        if (providerId is null) return [];

        var accounts = await db.AiProviderAccounts.AsNoTracking()
            .Where(a => a.ProviderId == providerId && a.IsActive)
            .OrderBy(a => a.Priority).ThenBy(a => a.Label)
            .Select(a => new { a.Id, a.Priority, a.Label, a.RequestsUsedThisMonth })
            .ToListAsync(ct);
        var now = clock.GetUtcNow();
        var grants = await ListGrantsAsync(ct);
        var nextExpiry = grants
            .Where(g => g.IsActive && g.StartsAt <= now && g.ExpiresAt > now)
            .GroupBy(g => g.AccountId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Min(x => x.ExpiresAt), StringComparer.Ordinal);

        return accounts
            .OrderBy(a => nextExpiry.ContainsKey(a.Id) ? 0 : 1)
            .ThenBy(a => nextExpiry.TryGetValue(a.Id, out var at) ? at : DateTimeOffset.MaxValue)
            .ThenBy(a => a.Priority)
            .ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase)
            .Select(a => a.Id)
            .ToList();
    }

    public async Task<OpenAiPoolGrant> SaveGrantAsync(
        OpenAiPoolGrantInput input, string actorId, string actorName, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var accountId = (input.AccountId ?? string.Empty).Trim();
        var label = (input.Label ?? string.Empty).Trim();
        var kind = (input.Kind ?? string.Empty).Trim().ToLowerInvariant();
        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();

        if (accountId.Length == 0) throw ApiException.Validation("openai_grant_account_required", "Choose an OpenAI API funding account.");
        var accountExists = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where a.Id == accountId && p.Code == OpenAiFundingPool.ProviderCode
            select a.Id).AnyAsync(ct);
        if (!accountExists) throw ApiException.Validation("openai_grant_account_unknown", "That account is not an OpenAI API funding account.");
        if (label.Length == 0) throw ApiException.Validation("openai_grant_label_required", "Enter a label for the grant.");
        if (label.Length > 60) throw ApiException.Validation("openai_grant_label_too_long", "Keep the grant label within 60 characters.");
        if (!AllowedKinds.Contains(kind, StringComparer.Ordinal))
            throw ApiException.Validation("openai_grant_kind_invalid", "Choose promo, monthly or other.");
        if (input.AmountUsd <= 0m || input.AmountUsd > 100000m)
            throw ApiException.Validation("openai_grant_amount_invalid", "Enter an amount above zero.");
        if (input.ExpiresAt <= input.StartsAt)
            throw ApiException.Validation("openai_grant_window_invalid", "The expiry must be after the start.");
        if (input.ExpiresAt <= now)
            throw ApiException.Validation("openai_grant_expired", "The expiry is already in the past.");
        if (notes is { Length: > 80 }) throw ApiException.Validation("openai_grant_notes_too_long", "Keep notes within 80 characters.");

        var requestedId = (input.Id ?? string.Empty).Trim();
        var id = requestedId.Length > 0 ? requestedId : Guid.NewGuid().ToString("N");
        if (id.Length > 64 || !id.All(char.IsLetterOrDigit))
            throw ApiException.Validation("openai_grant_id_invalid", "Invalid grant id.");

        var key = GrantKeyPrefix + id;
        var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
        var existing = flag is null ? null : Parse(flag);
        if (flag is not null && existing is null)
            throw ApiException.Conflict("openai_grant_unreadable", "The stored grant could not be read. Delete it and add it again.");

        var grant = new OpenAiPoolGrant(
            id, accountId, label, kind, decimal.Round(input.AmountUsd, 2), input.StartsAt.ToUniversalTime(),
            input.ExpiresAt.ToUniversalTime(), notes, input.IsActive, now, Trim(actorName, 32));
        if (flag is null)
        {
            flag = new FeatureFlag
            {
                Id = "FLG-" + Guid.NewGuid().ToString("N")[..8],
                Name = "OpenAI funding grant",
                Key = key,
                FlagType = FeatureFlagType.Operational,
                Owner = "Owner",
                CreatedAt = now,
            };
            db.FeatureFlags.Add(flag);
        }
        flag.Enabled = grant.IsActive;
        flag.RolloutPercentage = 0;
        flag.Description = JsonSerializer.Serialize(new StoredGrant(
            grant.AccountId, grant.Label, grant.Kind, grant.AmountUsd, grant.StartsAt, grant.ExpiresAt,
            grant.Notes, grant.IsActive, grant.UpdatedAt, grant.UpdatedBy), Json);
        flag.UpdatedAt = now;

        db.AuditEvents.Add(Audit(now, actorId, actorName, existing is null ? "OpenAiPoolGrantAdded" : "OpenAiPoolGrantUpdated", grant.Id,
            new { grant.AccountId, grant.Label, grant.Kind, grant.AmountUsd, grant.StartsAt, grant.ExpiresAt, grant.IsActive }));
        await db.SaveChangesAsync(ct);
        await RecomputeAccountPrioritiesAsync(ct);
        logger.LogInformation("OpenAI pool grant {GrantId} saved for account {AccountId} ({Amount} USD, expires {ExpiresAt}).",
            grant.Id, grant.AccountId, grant.AmountUsd, grant.ExpiresAt);
        return grant;
    }

    public async Task<bool> DeleteGrantAsync(string id, string actorId, string actorName, CancellationToken ct)
    {
        var clean = (id ?? string.Empty).Trim();
        if (clean.Length == 0 || clean.Length > 64 || !clean.All(char.IsLetterOrDigit)) return false;
        var key = GrantKeyPrefix + clean;
        var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
        if (flag is null) return false;
        db.FeatureFlags.Remove(flag);
        var now = clock.GetUtcNow();
        db.AuditEvents.Add(Audit(now, actorId, actorName, "OpenAiPoolGrantDeleted", clean, new { }));
        await db.SaveChangesAsync(ct);
        await RecomputeAccountPrioritiesAsync(ct);
        return true;
    }

    public async Task RecomputeAccountPrioritiesAsync(CancellationToken ct)
    {
        var providerId = await db.AiProviders.AsNoTracking()
            .Where(p => p.Code == OpenAiFundingPool.ProviderCode)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(ct);
        if (providerId is null) return;
        var accounts = await db.AiProviderAccounts
            .Where(a => a.ProviderId == providerId)
            .OrderBy(a => a.Priority).ThenBy(a => a.Label)
            .ToListAsync(ct);
        var ordered = await GetOrderedApiAccountIdsAsync(ct);
        var rank = ordered.Select((id, i) => (id, (i + 1) * 10)).ToDictionary(x => x.id, x => x.Item2, StringComparer.Ordinal);
        var now = clock.GetUtcNow();
        var changed = false;
        var inactiveIndex = 0;
        foreach (var account in accounts)
        {
            var next = rank.TryGetValue(account.Id, out var p) ? p : 100000 + (++inactiveIndex) * 10;
            if (account.Priority == next) continue;
            account.Priority = next;
            account.UpdatedAt = now;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
    }

    private static OpenAiPoolGrant? Parse(FeatureFlag row)
    {
        if (string.IsNullOrWhiteSpace(row.Description)) return null;
        try
        {
            var stored = JsonSerializer.Deserialize<StoredGrant>(row.Description, Json);
            if (stored is null) return null;
            return new OpenAiPoolGrant(
                row.Key[GrantKeyPrefix.Length..], stored.AccountId, stored.Label, stored.Kind, stored.AmountUsd,
                stored.StartsAt, stored.ExpiresAt, stored.Notes, stored.IsActive, stored.UpdatedAt, stored.UpdatedBy);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Trim(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? "Admin" : (value.Length <= max ? value : value[..max]);

    private static AuditEvent Audit(DateTimeOffset now, string actorId, string actorName, string action, string id, object details) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        OccurredAt = now,
        ActorId = actorId,
        ActorName = actorName,
        Action = action,
        ResourceType = "AiConfig",
        ResourceId = id,
        Details = JsonSerializer.Serialize(details, Json),
    };

    private sealed record StoredGrant(
        string AccountId, string Label, string Kind, decimal AmountUsd, DateTimeOffset StartsAt, DateTimeOffset ExpiresAt,
        string? Notes, bool IsActive, DateTimeOffset UpdatedAt, string? UpdatedBy);
}
