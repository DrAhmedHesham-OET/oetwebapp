using System.Collections.Concurrent;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>Thrown instead of calling the embeddings provider while it is known to be refusing work.</summary>
public sealed class EmbeddingProviderBlockedException(string message) : InvalidOperationException(message);

/// <summary>
/// What the embeddings provider has recently done to us, so a provider that is known to be refusing work is not called
/// again until it has had time to recover (owner order 2026-10-23: never repeatedly attempt a provider known to be down).
///
/// <list type="bullet">
///   <item><b>Transient</b> (429, 408, 5xx, timeout, network): background jobs wait, doubling with jitter from the first wait
///   to the ceiling (admin tunables ai.embedding_failure_backoff_minutes / _max_minutes), honouring Retry-After. A learner
///   question is never held back by this: it is cheap and falls back to keyword search.</item>
///   <item><b>Permanent</b> (401, 402, 403, 404: a rejected key, missing permission, payment or model problem): retrying
///   cannot help. Every caller stops for ai.embedding_auth_block_minutes, then ONE call goes through as the probe.</item>
///   <item><b>Input rejected</b> (400, 413, 422) says nothing about the provider and is ignored here.</item>
/// </list>
/// In memory per process; a restart starts clean, which is the safe direction (one probe call, then the state is rebuilt).
/// </summary>
public static class EmbeddingProviderHealth
{
    private static readonly object Gate = new();
    private static int _transientFailures;
    private static DateTimeOffset _transientUntil;
    private static DateTimeOffset _permanentUntil;
    private static string? _lastReason;

    /// <summary>A learner or admin question (purpose ends in ".query", or none was named). Everything else is a background job.</summary>
    public static bool IsInteractive(string? purpose)
        => string.IsNullOrEmpty(purpose) || purpose.EndsWith(".query", StringComparison.Ordinal);

    public static void ThrowIfBlocked(string? purpose, DateTimeOffset now)
    {
        lock (Gate)
        {
            if (now < _permanentUntil)
                throw new EmbeddingProviderBlockedException(
                    $"The embeddings provider rejected our credentials or account ({_lastReason}); calls resume at {_permanentUntil:HH:mm} UTC with one probe.");
            if (!IsInteractive(purpose) && now < _transientUntil)
                throw new EmbeddingProviderBlockedException(
                    $"The embeddings provider is refusing work ({_lastReason}); background jobs resume at {_transientUntil:HH:mm} UTC.");
        }
    }

    public static void Succeeded()
    {
        lock (Gate)
        {
            _transientFailures = 0;
            _transientUntil = default;
            _permanentUntil = default;
            _lastReason = null;
        }
    }

    public static void Failed(HttpStatusCode? status, TimeSpan? retryAfter, DateTimeOffset now)
    {
        var code = status is null ? "network_or_timeout" : $"http_{(int)status}";
        if (status is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity) return;

        lock (Gate)
        {
            _lastReason = code;
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                _permanentUntil = now.AddMinutes(Tunables.AiEmbeddingAuthBlockMinutes.Value);
                return;
            }

            _transientFailures++;
            var first = TimeSpan.FromMinutes(Tunables.AiEmbeddingFailureBackoffMinutes.Value);
            var ceiling = TimeSpan.FromMinutes(Tunables.AiEmbeddingFailureBackoffMaxMinutes.Value);
            var wait = TimeSpan.FromTicks(Math.Min(ceiling.Ticks, first.Ticks << Math.Min(_transientFailures - 1, 10)));
            wait = OetLearner.Api.Services.Ai.AiBackoff.WithJitter(wait);
            if (retryAfter is { } asked && asked > wait) wait = asked < ceiling ? asked : ceiling;
            _transientUntil = now + wait;
        }
    }

    /// <summary>For the admin report: current block state, or null when the provider is not being held back.</summary>
    public static (string Reason, DateTimeOffset Until, bool Permanent)? Current(DateTimeOffset now)
    {
        lock (Gate)
        {
            if (now < _permanentUntil) return (_lastReason ?? "unknown", _permanentUntil, true);
            if (now < _transientUntil) return (_lastReason ?? "unknown", _transientUntil, false);
            return null;
        }
    }
}

/// <summary>
/// Remembers the vector of a recently seen question, so the same question is never embedded (and billed) twice. Keyed by
/// provider, model, input kind and text. Bounded; in memory per process (admin tunable ai.embedding_query_cache_minutes, 0 = off).
/// </summary>
internal static class EmbeddingQueryCache
{
    private sealed record Entry(float[] Vector, DateTimeOffset At);

    private const int Limit = 2048;
    private const int MaxKeyChars = 2000;
    private static readonly ConcurrentDictionary<string, Entry> Map = new(StringComparer.Ordinal);

    public static bool TryGet(string key, out float[] vector)
    {
        vector = Array.Empty<float>();
        var minutes = Tunables.AiEmbeddingQueryCacheMinutes.Value;
        if (minutes <= 0 || key.Length > MaxKeyChars || !Map.TryGetValue(key, out var entry)) return false;
        if (DateTimeOffset.UtcNow - entry.At > TimeSpan.FromMinutes(minutes))
        {
            Map.TryRemove(key, out _);
            return false;
        }

        vector = (float[])entry.Vector.Clone();
        return true;
    }

    public static void Store(string key, float[] vector)
    {
        if (Tunables.AiEmbeddingQueryCacheMinutes.Value <= 0 || key.Length > MaxKeyChars || vector.Length == 0) return;
        if (Map.Count >= Limit)
        {
            foreach (var old in Map.OrderBy(e => e.Value.At).Take(Limit / 4).Select(e => e.Key).ToList())
                Map.TryRemove(old, out _);
        }

        Map[key] = new Entry((float[])vector.Clone(), DateTimeOffset.UtcNow);
    }
}

/// <summary>
/// Embeds a list of stored texts for a background job without turning one refusal into many requests.
///
/// <para>
/// Each group (ai.embedding_batch_size, default 20) is one request. Vectors of groups that succeeded are kept even when a later group fails (a fault in
/// group 3 no longer pays again for groups 1 and 2). Only an input the provider rejected (400, 413, 422) is isolated by
/// embedding that one group's texts singly; a rate limit, a server error, a timeout, a rejected key or a blocked provider
/// stops the pass at once and is never expanded into single-text requests.
/// </para>
/// </summary>
internal static class EmbeddingBatchRunner
{
    private static int GroupSize => Tunables.AiEmbeddingBatchSize.Value;

    public static bool IsInputRejection(Exception ex)
        => ex is HttpRequestException
        {
            StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity,
        };

    /// <summary>One entry per text (null where it could not be embedded). Null overall when nothing could be embedded because the provider stopped.</summary>
    public static async Task<List<float[]?>?> EmbedAsync(
        IEmbeddingService embeddings, IReadOnlyList<string> texts, ILogger logger, CancellationToken ct)
    {
        var result = new List<float[]?>(texts.Count);
        if (texts.Count == 0) return result;

        var stopped = false;
        var groupSize = GroupSize;
        for (var offset = 0; offset < texts.Count && !stopped; offset += groupSize)
        {
            ct.ThrowIfCancellationRequested();
            var group = texts.Skip(offset).Take(groupSize).ToList();
            try
            {
                var vectors = await embeddings.TryEmbedSemanticBatchAsync(group, ct);
                if (vectors is null)
                {
                    stopped = true;
                    break;
                }

                for (var i = 0; i < group.Count; i++)
                    result.Add(i < vectors.Count && vectors.Count == group.Count && vectors[i].Length > 0 ? vectors[i] : null);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                if (!IsInputRejection(ex))
                {
                    logger.LogInformation(ex, "Embedding pass stopped at text {Offset}/{Total}: the provider is not accepting work.", offset, texts.Count);
                    stopped = true;
                    break;
                }

                // The provider rejected something in THIS group: find out which text, for this group only.
                foreach (var text in group)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var single = await embeddings.TryEmbedSemanticBatchAsync(new[] { text }, ct);
                        if (single is null) { stopped = true; break; }
                        result.Add(single.Count == 1 && single[0].Length > 0 ? single[0] : null);
                    }
                    catch (Exception inner) when (!ct.IsCancellationRequested)
                    {
                        if (IsInputRejection(inner)) { result.Add(null); continue; }
                        stopped = true;
                        break;
                    }
                }
            }
        }

        while (result.Count < texts.Count) result.Add(null);
        return stopped && result.All(v => v is null) ? null : result;
    }
}

/// <summary>
/// One leader across the two API slots and the ai-worker for a background embedding cycle. Each process runs the same
/// hosted services, and without this every one of them picked the same pending rows and embedded them (up to three times
/// over). A Postgres session advisory lock on its own non-pooled connection: it is released explicitly, and if the process
/// dies the session ends and the lock goes with it.
///
/// <para>FAIL-CLOSED by design: when the lock cannot be taken or checked the cycle is skipped and tried again next time,
/// because the cost of a wrong "yes" is repeated paid work, and a skipped background cycle costs nothing.</para>
/// </summary>
public static class EmbeddingMaintenanceLock
{
    public const long SamiCycle = 4_720_260_801L;
    public const long CodebaseCycle = 4_720_260_802L;

    private sealed class Handle(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT pg_advisory_unlock(@k)";
                cmd.Parameters.AddWithValue("k", key);
                await cmd.ExecuteScalarAsync(CancellationToken.None);
            }
            catch
            {
                // The session ends with the connection below, which releases the lock anyway.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }

    private sealed class NoLock : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The held lock, or null when another process holds it or its state cannot be read.</summary>
    public static async Task<IAsyncDisposable?> TryAcquireAsync(
        DbContext db, long key, ILogger logger, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return new NoLock();

        NpgsqlConnection? connection = null;
        try
        {
            var raw = db.Database.GetConnectionString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var builder = new NpgsqlConnectionStringBuilder(raw) { Pooling = false, MaxPoolSize = 1 };
            connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct);

            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT pg_try_advisory_lock(@k)";
            cmd.Parameters.AddWithValue("k", key);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) return new Handle(connection, key);

            await connection.DisposeAsync();
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogInformation(ex, "Embedding maintenance lock {Key} could not be checked; this cycle is skipped.", key);
            if (connection is not null) await connection.DisposeAsync();
            return null;
        }
    }
}

/// <summary>
/// The optional daily budget of the background embedding jobs (admin tunables ai.background_budget_enforced and
/// ai.background_embedding_daily_budget_usd). It never touches a candidate question: only calls whose usage record names a
/// background job (<c>src=</c> not ending in <c>.query</c>) count, and only the background jobs are paused.
/// </summary>
public static class BackgroundEmbeddingBudget
{
    /// <summary>Estimated list-price cost of today's (UTC) background embedding calls.</summary>
    public static async Task<decimal> SpentTodayAsync(OetLearner.Api.Data.LearnerDbContext db, CancellationToken ct)
    {
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero);
        return await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.FeatureCode == OetLearner.Api.Domain.AiFeatureCodes.EmbeddingsGenerate
                && r.CreatedAt >= start
                && r.PolicyTrace != null && r.PolicyTrace.Contains("src=") && !r.PolicyTrace.Contains(".query"))
            .SumAsync(r => (decimal?)r.CostEstimateUsd, ct) ?? 0m;
    }

    /// <summary>True only when the budget is enforced (off by default) and today's background spend has reached it.</summary>
    public static async Task<bool> IsPausedAsync(OetLearner.Api.Data.LearnerDbContext db, CancellationToken ct)
    {
        if (!Tunables.AiBackgroundBudgetEnforced.Value) return false;
        try
        {
            return await SpentTodayAsync(db, ct) >= (decimal)Tunables.AiBackgroundEmbeddingDailyBudgetUsd.Value;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false; // an unreadable ledger never switches a job off
        }
    }
}
