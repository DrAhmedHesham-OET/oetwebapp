using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// W5 — versioned AI result cache. Fail-soft in both directions: a miss or
/// store failure never fails the caller. Admin tunables
/// <c>ai.result_cache.enabled</c> (off = no lookups, no stores) and
/// <c>ai.result_cache.epoch</c> (folded into every key) apply to all callers.
/// </summary>
public interface IAiResultCacheService
{
    string BuildCacheKey(
        string featureCode,
        string module,
        string? attemptId,
        string? questionRevisionId,
        string? storedAnswerHash,
        string? language,
        string? promptVersion,
        string? rulebookVersion);

    /// <summary>
    /// Key for a result that depends on a provider call (OCR, TTS ...): length-prefixed fields so no value can
    /// run into its neighbour. <paramref name="inputSha256"/> is the digest of the exact input bytes/text;
    /// <paramref name="epoch"/> is the caller's own invalidation counter (the platform epoch is added on top).
    /// </summary>
    string BuildProviderKey(
        string kind,
        string? provider,
        string? model,
        string? paramsVersion,
        string inputSha256,
        string? scope,
        int epoch = 0);

    Task<string?> TryGetAsync(string cacheKey, CancellationToken ct);

    Task StoreAsync(
        string cacheKey,
        string featureCode,
        string module,
        string payloadJson,
        string? promptVersion,
        string? rulebookVersion,
        string? resourceVersion,
        TimeSpan? ttl,
        CancellationToken ct);
}

public sealed class AiResultCacheService(
    IServiceScopeFactory scopeFactory,
    ILogger<AiResultCacheService> logger) : IAiResultCacheService
{
    // Hits are counted here and written together (Tunables.AiResultCacheHitFlushSeconds), not one UPDATE per hit.
    private readonly ConcurrentDictionary<string, (int Count, DateTimeOffset Last)> _pendingHits = new(StringComparer.Ordinal);
    private long _nextFlushTicks;

    public string BuildCacheKey(
        string featureCode,
        string module,
        string? attemptId,
        string? questionRevisionId,
        string? storedAnswerHash,
        string? language,
        string? promptVersion,
        string? rulebookVersion)
    {
        var canonical = new StringBuilder()
            .Append(Norm(featureCode)).Append('|')
            .Append(Norm(module)).Append('|')
            .Append(Norm(attemptId)).Append('|')
            .Append(Norm(questionRevisionId)).Append('|')
            .Append(Norm(storedAnswerHash)).Append('|')
            .Append(Norm(language)).Append('|')
            .Append(Norm(promptVersion)).Append('|')
            .Append(Norm(rulebookVersion));

        // Epoch 1 leaves the key as it was before the epoch existed, so rows already stored keep serving; a higher epoch starts a new key space.
        var epoch = Tunables.AiResultCacheEpoch.Value;
        if (epoch > 1) canonical.Append('|').Append(epoch.ToString(CultureInfo.InvariantCulture));

        return Digest(canonical.ToString());
    }

    public string BuildProviderKey(
        string kind,
        string? provider,
        string? model,
        string? paramsVersion,
        string inputSha256,
        string? scope,
        int epoch = 0)
    {
        var canonical = new StringBuilder("provider-key.v1");
        foreach (var field in new[]
        {
            kind, provider, model, paramsVersion, inputSha256?.ToLowerInvariant(), scope,
            epoch.ToString(CultureInfo.InvariantCulture),
            Tunables.AiResultCacheEpoch.Value.ToString(CultureInfo.InvariantCulture),
        })
        {
            var value = field ?? string.Empty;
            canonical.Append('|').Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        return Digest(canonical.ToString());
    }

    public async Task<string?> TryGetAsync(string cacheKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cacheKey) || !Tunables.AiResultCacheEnabled.Value) return null;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = DateTimeOffset.UtcNow;
            var hit = await db.AiResultCaches.AsNoTracking()
                .FirstOrDefaultAsync(e => e.CacheKey == cacheKey
                    && (e.ExpiresAt == null || e.ExpiresAt > now), ct);
            if (hit is null) return null;

            await CountHitAsync(db, hit.Id, now);

            return hit.PayloadJson;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "AiResultCacheService.TryGetAsync failed for {CacheKey}.", cacheKey);
            return null;
        }
    }

    public async Task StoreAsync(
        string cacheKey,
        string featureCode,
        string module,
        string payloadJson,
        string? promptVersion,
        string? rulebookVersion,
        string? resourceVersion,
        TimeSpan? ttl,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cacheKey) || string.IsNullOrWhiteSpace(payloadJson)
            || !Tunables.AiResultCacheEnabled.Value) return;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = DateTimeOffset.UtcNow;

            // CacheKey is unique, so an expired row left under it would block this insert for good: clear it first.
            // A row that is still live keeps serving and wins.
            var existing = await db.AiResultCaches.AsNoTracking()
                .Where(e => e.CacheKey == cacheKey)
                .Select(e => new { e.Id, e.ExpiresAt })
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
            {
                if (existing.ExpiresAt is null || existing.ExpiresAt > now) return;

                db.AiResultCaches.Remove(new AiResultCacheEntry { Id = existing.Id });
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateConcurrencyException)
                {
                    // A concurrent store or the sweep already removed it; drop the stale tracked delete and carry on.
                    db.ChangeTracker.Clear();
                }
            }

            db.AiResultCaches.Add(new AiResultCacheEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                CacheKey = cacheKey,
                FeatureCode = featureCode,
                Module = module,
                PromptVersion = promptVersion,
                RulebookVersion = rulebookVersion,
                ResourceVersion = resourceVersion,
                PayloadJson = payloadJson,
                CreatedAt = now,
                LastServedAt = now,
                ExpiresAt = ttl is { } t ? now.Add(t) : null,
                ServedCount = 0,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            // Concurrent identical store — the other row will serve future hits.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "AiResultCacheService.StoreAsync failed for {CacheKey}.", cacheKey);
        }
    }

    // Never throws: a failed counter write only loses statistics, never the cached payload.
    private async Task CountHitAsync(LearnerDbContext db, string entryId, DateTimeOffset now)
    {
        _pendingHits.AddOrUpdate(entryId, (1, now), (_, current) => (current.Count + 1, now));

        var due = Volatile.Read(ref _nextFlushTicks);
        if (now.UtcTicks < due) return;
        var next = now.UtcTicks + TimeSpan.FromSeconds(Tunables.AiResultCacheHitFlushSeconds.Value).Ticks;
        if (Interlocked.CompareExchange(ref _nextFlushTicks, next, due) != due) return; // another hit is flushing

        foreach (var id in _pendingHits.Keys)
        {
            if (!_pendingHits.TryRemove(id, out var pending)) continue;
            var (count, last) = pending;
            try
            {
                await db.AiResultCaches.Where(e => e.Id == id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(e => e.ServedCount, e => e.ServedCount + count)
                        .SetProperty(e => e.LastServedAt, last), CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "AiResultCacheService hit-count update failed for entry {EntryId}.", id);
            }
        }
    }

    private static string Norm(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToLowerInvariant();

    private static string Digest(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
