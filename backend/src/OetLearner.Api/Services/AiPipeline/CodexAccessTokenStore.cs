using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiPipeline;

// Codex access tokens (owner directive 2026-10-21). An admin pastes a ChatGPT Business "Codex access token" for one of
// the three Codex accounts in /admin/ai-pipelines; it is stored here, encrypted, and sent to that account's sidecar on
// each call (WritingSubscriptionProviderDefaults.AccessTokenHeaderName). It replaces the device-code login ONLY as the
// preferred credential: with no usable token the sidecar serves the call from its own stored login exactly as before.
//
// Storage reuses what already exists, so there is no migration: the token is one AiProviderAccount row under the
// account's provider row (same Data Protection purpose as AiProvider.EncryptedApiKey, AiProviderAccount's own
// verification columns), and the few facts that row has no column for (expiry, who added it, when a call last fell back
// to the stored login) are a small JSON document in a FeatureFlag row, the same pattern as the account-drain switch.
// Nothing here writes AiPipelineStages or touches the saved order, the rotation pool or the Max record.

/// <summary>What the dashboard may know about one account's pasted token. Never the token itself.</summary>
public sealed record CodexAccessTokenStatus(
    string ProviderCode,
    bool HasToken,
    /// <summary>none | ok | expiring | expired | rejected | unverified</summary>
    string State,
    string? Last4,
    DateTimeOffset? ExpiresAt,
    bool NoExpiry,
    int? DaysLeft,
    DateTimeOffset? AddedAt,
    string? AddedBy,
    DateTimeOffset? LastVerifiedAt,
    string? LastVerifyStatus,
    string? LastVerifyMessage,
    DateTimeOffset? LastFallbackAt,
    /// <summary>When a live call last came back marked as served by the token (throttled to one note per few minutes).</summary>
    DateTimeOffset? LastServedAt = null);

public interface ICodexAccessTokenStore
{
    /// <summary>The decrypted token to send with the next call to this account, or null when there is none, it is
    /// switched off or it has expired (the sidecar then serves the call from its stored login).</summary>
    Task<string?> GetActiveTokenAsync(string providerCode, CancellationToken ct);

    Task<CodexAccessTokenStatus> GetStatusAsync(string providerCode, CancellationToken ct);

    Task<IReadOnlyDictionary<string, CodexAccessTokenStatus>> GetAllStatusesAsync(CancellationToken ct);

    /// <summary>Stores (or replaces) the token. Call only after the sidecar accepted it.</summary>
    Task SaveAsync(
        string providerCode, string token, DateTimeOffset? expiresAt, bool noExpiry,
        string actorId, string actorName, string? reason, CodexTokenCheckResult verified, CancellationToken ct);

    Task<bool> RemoveAsync(string providerCode, string actorId, string actorName, string? reason, CancellationToken ct);

    /// <summary>Records the outcome of an on-demand verification of the stored token.</summary>
    Task RecordCheckAsync(string providerCode, CodexTokenCheckResult result, string actorId, string actorName, CancellationToken ct);

    /// <summary>A live call named the stored login as the credential that served it although a token was sent: the
    /// sidecar refused the token. Recorded so the dashboard shows it; never changes routing.</summary>
    Task NoteFallbackAsync(string providerCode, CancellationToken ct);

    /// <summary>A live call came back marked as served by the pasted token: positive evidence, throttled.</summary>
    Task NoteServedAsync(string providerCode, CancellationToken ct, bool force = false);
}

public sealed class CodexAccessTokenStore(
    IServiceScopeFactory scopes,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    ILogger<CodexAccessTokenStore> logger) : ICodexAccessTokenStore
{
    // Same purpose as AiProvider.EncryptedApiKey / AiProviderAccount.EncryptedApiKey.
    private const string ProtectorPurpose = "AiProvider.PlatformKey.v1";
    internal const string AccountLabel = "codex-access-token";
    internal const string MetaFlagPrefix = "codex_token_meta.";

    /// <summary>The state turns "expiring" this many days before the token runs out.</summary>
    public static int ExpiringSoonDays => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftCodexTokenExpiringSoonDays.Value;

    private static TimeSpan FallbackWriteGap => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftCodexTokenFallbackWriteGapMinutes.Value);
    private static TimeSpan ServedWriteGap => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftCodexTokenServedWriteGapMinutes.Value);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);

    private sealed record Meta(
        DateTimeOffset? ExpiresAt, bool NoExpiry, DateTimeOffset AddedAt, string? AddedBy, DateTimeOffset? FallbackAt,
        DateTimeOffset? ServedAt = null);

    /// <summary>The Codex accounts a token may be pasted for.</summary>
    public static bool IsCodexAccount(string? providerCode)
        => !string.IsNullOrWhiteSpace(providerCode)
           && WritingSubscriptionProviderDefaults.CodexGroupCodes.Contains(providerCode.Trim().ToLowerInvariant());

    private static string? Normalize(string? providerCode)
        => IsCodexAccount(providerCode) ? providerCode!.Trim().ToLowerInvariant() : null;

    public async Task<string?> GetActiveTokenAsync(string providerCode, CancellationToken ct)
    {
        var code = Normalize(providerCode);
        if (code is null) return null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var account = await FindAccountAsync(db, code, track: false, ct);
            if (account is null || !account.IsActive || string.IsNullOrEmpty(account.EncryptedApiKey)) return null;
            var meta = await ReadMetaAsync(db, code, ct);
            if (IsExpired(meta, clock.GetUtcNow())) return null;
            return _protector.Unprotect(account.EncryptedApiKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A store fault must never fail a grade: no token means the sidecar uses its stored login.
            logger.LogWarning(ex, "Codex access token for {Provider} could not be read; the stored login will serve the call.", code);
            return null;
        }
    }

    public async Task<CodexAccessTokenStatus> GetStatusAsync(string providerCode, CancellationToken ct)
    {
        var code = Normalize(providerCode) ?? (providerCode ?? string.Empty).Trim().ToLowerInvariant();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var account = await FindAccountAsync(db, code, track: false, ct);
        var meta = account is null ? null : await ReadMetaAsync(db, code, ct);
        return BuildStatus(code, account, meta, clock.GetUtcNow());
    }

    public async Task<IReadOnlyDictionary<string, CodexAccessTokenStatus>> GetAllStatusesAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();
        var codes = WritingSubscriptionProviderDefaults.CodexGroupCodes.ToArray();

        var accounts = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where codes.Contains(p.Code) && a.Label == AccountLabel
            select new { p.Code, Account = a }).ToListAsync(ct);
        var flagKeys = codes.Select(c => MetaFlagPrefix + c).ToList();
        var flags = await db.FeatureFlags.AsNoTracking().Where(f => flagKeys.Contains(f.Key)).ToListAsync(ct);

        var result = new Dictionary<string, CodexAccessTokenStatus>(StringComparer.Ordinal);
        foreach (var code in codes)
        {
            var account = accounts.FirstOrDefault(x => x.Code == code)?.Account;
            var meta = ParseMeta(flags.FirstOrDefault(f => f.Key == MetaFlagPrefix + code)?.Description);
            result[code] = BuildStatus(code, account, meta, now);
        }
        return result;
    }

    public async Task SaveAsync(
        string providerCode, string token, DateTimeOffset? expiresAt, bool noExpiry,
        string actorId, string actorName, string? reason, CodexTokenCheckResult verified, CancellationToken ct)
    {
        var code = Normalize(providerCode) ?? throw new ArgumentException("Not a Codex subscription account.", nameof(providerCode));
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var provider = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code, ct)
            ?? throw new InvalidOperationException($"Provider '{code}' is not registered.");
        var now = clock.GetUtcNow();

        var account = await FindAccountAsync(db, code, track: true, ct);
        if (account is null)
        {
            account = new AiProviderAccount
            {
                Id = Guid.NewGuid().ToString("N"),
                ProviderId = provider.Id,
                Label = AccountLabel,
                Priority = 0,
                CreatedAt = now,
            };
            db.AiProviderAccounts.Add(account);
        }

        account.EncryptedApiKey = _protector.Protect(token);
        account.ApiKeyHint = Last4(token);
        account.IsActive = true;
        account.ExhaustedUntil = null;
        account.PeriodMonthKey = now.ToString("yyyy-MM");
        account.LastTestedAt = now;
        account.LastTestStatus = Trim(verified.Status, 32);
        account.LastTestError = Trim(verified.Message, 512);
        account.UpdatedAt = now;
        account.UpdatedByAdminId = Trim(actorId, 64);

        await WriteMetaAsync(db, code, new Meta(expiresAt, noExpiry, now, Trim(actorName, 64), null), now, ct);
        db.AuditEvents.Add(Audit(now, actorId, actorName, "CodexAccessTokenSaved", code, new
        {
            provider = code,
            last4 = account.ApiKeyHint,
            expiresAt,
            noExpiry,
            verified = verified.Status,
            reason,
        }));
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> RemoveAsync(string providerCode, string actorId, string actorName, string? reason, CancellationToken ct)
    {
        var code = Normalize(providerCode);
        if (code is null) return false;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var account = await FindAccountAsync(db, code, track: true, ct);
        if (account is null) return false;

        var now = clock.GetUtcNow();
        var last4 = account.ApiKeyHint;
        db.AiProviderAccounts.Remove(account);
        var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == MetaFlagPrefix + code, ct);
        if (flag is not null) db.FeatureFlags.Remove(flag);
        db.AuditEvents.Add(Audit(now, actorId, actorName, "CodexAccessTokenRemoved", code, new { provider = code, last4, reason }));
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task RecordCheckAsync(string providerCode, CodexTokenCheckResult result, string actorId, string actorName, CancellationToken ct)
    {
        var code = Normalize(providerCode);
        if (code is null) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var account = await FindAccountAsync(db, code, track: true, ct);
        if (account is null) return;

        var now = clock.GetUtcNow();
        account.LastTestedAt = now;
        account.LastTestStatus = Trim(result.Status, 32);
        account.LastTestError = Trim(result.Message, 512);
        account.UpdatedAt = now;

        // A fresh pass clears the "a live call fell back to the stored login" note.
        if (result.Accepted)
        {
            var meta = await ReadMetaAsync(db, code, ct);
            if (meta is { FallbackAt: not null })
                await WriteMetaAsync(db, code, meta with { FallbackAt = null }, now, ct);
        }

        db.AuditEvents.Add(Audit(now, actorId, actorName, "CodexAccessTokenVerified", code, new
        {
            provider = code,
            status = result.Status,
            accepted = result.Accepted,
            credential = result.Credential,
            durationMs = result.DurationMs,
        }));
        await db.SaveChangesAsync(ct);
    }

    public async Task NoteFallbackAsync(string providerCode, CancellationToken ct)
    {
        var code = Normalize(providerCode);
        if (code is null) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var account = await FindAccountAsync(db, code, track: true, ct);
            if (account is null) return;
            var now = clock.GetUtcNow();
            var meta = await ReadMetaAsync(db, code, ct);
            if (meta is null || (meta.FallbackAt is { } at && now - at < FallbackWriteGap)) return;

            account.LastTestedAt = now;
            account.LastTestStatus = "rejected";
            account.LastTestError = "Refused during a live call; the stored login served it.";
            account.UpdatedAt = now;
            await WriteMetaAsync(db, code, meta with { FallbackAt = now }, now, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record that {Provider} fell back to its stored login.", code);
        }
    }

    public async Task NoteServedAsync(string providerCode, CancellationToken ct, bool force = false)
    {
        var code = Normalize(providerCode);
        if (code is null) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = clock.GetUtcNow();
            var meta = await ReadMetaAsync(db, code, ct);
            if (meta is null || (!force && meta.ServedAt is { } at && now - at < ServedWriteGap)) return;
            await WriteMetaAsync(db, code, meta with { ServedAt = now }, now, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not record that {Provider} served a call on its access token.", code);
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static async Task<AiProviderAccount?> FindAccountAsync(LearnerDbContext db, string code, bool track, CancellationToken ct)
    {
        // Two queries on purpose: AsNoTracking() anywhere in one query (the provider side of a join) makes the whole query
        // untracked, and an untracked account is silently not saved when its fields change.
        var providerId = await db.AiProviders.AsNoTracking()
            .Where(p => p.Code == code)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(ct);
        if (providerId is null) return null;

        IQueryable<AiProviderAccount> query = db.AiProviderAccounts
            .Where(a => a.ProviderId == providerId && a.Label == AccountLabel);
        if (!track) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(ct);
    }

    private static async Task<Meta?> ReadMetaAsync(LearnerDbContext db, string code, CancellationToken ct)
    {
        var description = await db.FeatureFlags.AsNoTracking()
            .Where(f => f.Key == MetaFlagPrefix + code)
            .Select(f => f.Description)
            .FirstOrDefaultAsync(ct);
        return ParseMeta(description);
    }

    private static Meta? ParseMeta(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        try { return JsonSerializer.Deserialize<Meta>(description, Json); }
        catch (JsonException) { return null; }
    }

    private static async Task WriteMetaAsync(LearnerDbContext db, string code, Meta meta, DateTimeOffset now, CancellationToken ct)
    {
        var key = MetaFlagPrefix + code;
        var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
        if (flag is null)
        {
            flag = new FeatureFlag
            {
                Id = $"FLG-{Guid.NewGuid():N}"[..12],
                Name = $"Codex access token details for {code}",
                Key = key,
                FlagType = FeatureFlagType.Operational,
                Owner = "Owner",
                CreatedAt = now,
            };
            db.FeatureFlags.Add(flag);
        }

        flag.Enabled = true;
        flag.RolloutPercentage = 0;
        flag.Description = JsonSerializer.Serialize(meta, Json);
        flag.UpdatedAt = now;
    }

    private static bool IsExpired(Meta? meta, DateTimeOffset now)
        => meta is { NoExpiry: false, ExpiresAt: { } at } && at <= now;

    private static CodexAccessTokenStatus BuildStatus(string code, AiProviderAccount? account, Meta? meta, DateTimeOffset now)
    {
        if (account is null || string.IsNullOrEmpty(account.EncryptedApiKey))
            return new CodexAccessTokenStatus(code, false, "none", null, null, false, null, null, null, null, null, null, null);

        int? daysLeft = meta is { NoExpiry: false, ExpiresAt: { } expires }
            ? (int)Math.Floor((expires - now).TotalDays)
            : null;
        var verified = account.LastTestStatus is "ok" or "quota";
        string state;
        if (IsExpired(meta, now)) state = "expired";
        else if (account.LastTestStatus == "rejected") state = "rejected";
        else if (!verified) state = "unverified";
        else if (daysLeft is { } left && left <= ExpiringSoonDays) state = "expiring";
        else state = "ok";

        return new CodexAccessTokenStatus(
            code, true, state, account.ApiKeyHint, meta?.ExpiresAt, meta?.NoExpiry ?? false, daysLeft,
            meta?.AddedAt ?? account.CreatedAt, meta?.AddedBy,
            account.LastTestedAt, account.LastTestStatus, account.LastTestError, meta?.FallbackAt, meta?.ServedAt);
    }

    private static AuditEvent Audit(DateTimeOffset now, string actorId, string actorName, string action, string code, object details) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        OccurredAt = now,
        ActorId = actorId,
        ActorName = actorName,
        Action = action,
        ResourceType = "AiConfig",
        ResourceId = code,
        // The details never carry the token, only its last four characters.
        Details = JsonSerializer.Serialize(details, Json),
    };

    private static string Last4(string token) => token.Length <= 4 ? token : token[^4..];

    private static string? Trim(string? value, int max)
        => string.IsNullOrEmpty(value) ? null : value.Length <= max ? value : value[..max];
}

/// <summary>Rules for a pasted Codex access token. Nothing here sends it anywhere.</summary>
public static class CodexAccessTokenFormat
{
    public const int MinLength = 20;
    // AiProviderAccount.EncryptedApiKey holds 4096 characters of Data Protection ciphertext (about 1.4x the token).
    public const int MaxLength = 2500;

    /// <summary>Cleans what an admin pasted (whitespace, wrapping quotes, a leading "Bearer ") and refuses things that
    /// are clearly not a Codex access token. Returns the token, or null with <paramref name="error"/> set.</summary>
    public static string? Clean(string? pasted, out string? error)
    {
        error = null;
        var value = (pasted ?? string.Empty).Trim().Trim('"', '\'', '`').Trim();
        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) value = value[7..].Trim();
        if (value.Length == 0)
        {
            error = "Paste the access token.";
            return null;
        }

        if (value.StartsWith('{') || value.Contains("refresh_token", StringComparison.OrdinalIgnoreCase))
        {
            error = "That is a Codex auth.json file, not an access token. Create an access token at chatgpt.com/admin/access-tokens and paste that.";
            return null;
        }

        if (value.StartsWith("sk-", StringComparison.Ordinal))
        {
            error = "That looks like an OpenAI Platform API key. Codex access tokens come from chatgpt.com/admin/access-tokens and cannot be a Platform API key.";
            return null;
        }

        if (value.Any(char.IsWhiteSpace))
        {
            error = "The token contains spaces or line breaks. Paste it as one piece.";
            return null;
        }

        if (value.Length < MinLength || value.Length > MaxLength)
        {
            error = $"That does not look like an access token (expected {MinLength}-{MaxLength} characters, got {value.Length}).";
            return null;
        }

        return value;
    }

    /// <summary>The expiry inside a JWT-shaped token, if it has one (unverified read, for display and the expiry
    /// warning only; the token's real validity is decided by OpenAI).</summary>
    public static DateTimeOffset? TryReadJwtExpiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("exp", out var exp)
                && exp.ValueKind == JsonValueKind.Number
                && exp.TryGetInt64(out var seconds)
                && seconds > 0)
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            // Not a JWT: the admin-entered expiry decides.
        }

        return null;
    }
}
