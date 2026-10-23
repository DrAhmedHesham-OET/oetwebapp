using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Indexing;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// The numbers that decide what the hybrid matcher may do with a similarity.
/// They are admin tunables (Admin &gt; Settings &gt; All backend tunables, area Sami, keys <c>sami.semantic_*</c>).
/// The admin <c>calibrate</c> report measures precision and coverage at each of them against the owner's
/// own wordings, so they should be changed from that evidence, not from taste.
/// </summary>
public static class SamiSemanticThresholds
{
    /// <summary>Best similarity at or above which an embedding match may be answered deterministically (default 0.72).</summary>
    public static double AcceptScore => OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticAcceptScore.Value;

    /// <summary>Required lead over the nearest rival that would give a different answer (default 0.06).</summary>
    public static double AcceptMargin => OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticAcceptMargin.Value;

    /// <summary>Below this the embedding result is noise; nothing is offered to the model (default 0.50).</summary>
    public static double ModelBandFloor => OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticModelBandFloor.Value;

    /// <summary>The model classifier's own confidence must reach this for its choice to be used (default 0.75).</summary>
    public static double ModelAcceptConfidence => OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticModelAcceptConfidence.Value;

    /// <summary>Candidates the model classifier chooses between (default 6).</summary>
    public static int ModelCandidates => OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticModelCandidates.Value;

    /// <summary>A wording that has resolved this many learner turns, unreported, is promoted to the registry (default 3).</summary>
    public static int PromoteHits => OetLearner.Api.Services.TunableConfig.Tunables.SamiPromoteHits.Value;

    /// <summary>Minimum first-resolution similarity / confidence for a wording to be promoted (default 0.78).</summary>
    public static double PromoteScore => OetLearner.Api.Services.TunableConfig.Tunables.SamiPromoteScore.Value;

    /// <summary>Distinct learners who must have been resolved by a wording before it is promoted (default 2).</summary>
    public static int PromoteDistinctUsers => OetLearner.Api.Services.TunableConfig.Tunables.SamiPromoteDistinctUsers.Value;
}

/// <summary>One intent's best-matching stored wording for a query.</summary>
public sealed record SamiSemanticHit(SamiIntent Intent, double Score, string Wording);

/// <summary>
/// The embedding stage's answer. <see cref="Available"/> is false when it could not
/// run at all (no semantic provider, empty index, provider error): the caller then
/// falls through to the next stage, it never treats "unavailable" as "no match".
/// </summary>
public sealed record SamiSemanticSearch(
    bool Available,
    string? Reason,
    IReadOnlyList<SamiSemanticHit> Hits,
    double Margin)
{
    public SamiSemanticHit? Best => Hits.Count > 0 ? Hits[0] : null;

    public static SamiSemanticSearch Unavailable(string reason) =>
        new(false, reason, Array.Empty<SamiSemanticHit>(), 0d);
}

public sealed record SamiSemanticStatus(
    bool ProviderConfigured,
    string? ModelId,
    int Wordings,
    int Intents,
    int Missing,
    DateTimeOffset? LoadedAt,
    bool Ready,
    string? LastError);

public sealed record SamiCalibrationRow(double Threshold, int Accepted, double Coverage, double Precision);

public sealed record SamiSemanticCalibration(
    int Samples,
    double Margin,
    IReadOnlyList<SamiCalibrationRow> Rows,
    double? RecommendedThreshold,
    double AcceptScore,
    double AcceptMargin);

public interface ISamiSemanticIndex
{
    /// <summary>Ranks the intents by meaning-similarity to the text. Never throws for provider problems.</summary>
    Task<SamiSemanticSearch> SearchAsync(string? text, int topK, CancellationToken ct);

    /// <summary>Provider, model, index size and what is still missing. Cheap; embeds nothing.</summary>
    Task<SamiSemanticStatus> GetStatusAsync(CancellationToken ct);

    /// <summary>
    /// Embeds every wording that has no stored vector and persists it. <paramref name="full"/>
    /// discards the stored vectors for the current model first.
    /// </summary>
    Task<SamiSemanticStatus> BuildAsync(bool full, CancellationToken ct);

    /// <summary>
    /// Leave-one-out accuracy of the stored vectors against the owner's wordings, per
    /// threshold. Null when no index is loaded.
    /// </summary>
    Task<SamiSemanticCalibration?> CalibrateAsync(CancellationToken ct);
}

/// <summary>
/// Multilingual semantic stage of the hybrid matcher: every canonical wording of
/// every intent (English, Arabic, mixed, admin-added) is embedded once, kept in
/// memory, and a learner's unmatched wording is compared against all of them.
///
/// <para>
/// <b>Why in memory.</b> About two thousand 1536-float vectors are ten megabytes
/// and a query is a few milliseconds of SIMD arithmetic, so there is no database
/// vector query, no pgvector dependency for this table and no per-turn I/O beyond
/// the one query embedding.
/// </para>
///
/// <para>
/// <b>Never hash vectors.</b> Everything here goes through
/// <see cref="IEmbeddingService.TryEmbedSemanticAsync"/> /
/// <see cref="IEmbeddingService.TryEmbedSemanticBatchAsync"/>, which return null
/// when only deterministic hash vectors are available, so a hash can never be
/// stored or compared as if it carried meaning. With no semantic provider the stage
/// reports itself unavailable and the pipeline moves on.
/// </para>
///
/// <para>
/// It chooses an <i>intent</i> only. The resource, entitlement and route are
/// resolved afterwards by the registry, exactly as for a fixed match, so a semantic
/// match can never open anything that is not verified for that learner.
/// </para>
/// </summary>
public sealed class SamiSemanticIndex(
    IServiceScopeFactory scopes,
    ILogger<SamiSemanticIndex> logger) : ISamiSemanticIndex
{
    private sealed record Wording(string IntentId, string Text, string Hash, string Source);

    private sealed record Entry(string IntentId, string Hash, string Text, string Source, float[] Vector);

    private sealed class Snapshot
    {
        public required string ModelId { get; init; }
        public required Entry[] Entries { get; init; }
        public required DateTimeOffset LoadedAt { get; init; }
        public required TimeSpan Ttl { get; init; }
        public string? LastError { get; init; }
    }

    private sealed record QueryVector(float[] Vector, DateTimeOffset At);

    // Cache lifetimes are admin tunables (area Sami, keys sami.semantic_*_ttl_*).
    private static TimeSpan SnapshotTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticSnapshotTtlMinutes.Value);
    private static TimeSpan FailureTtl => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticFailureTtlSeconds.Value);
    private static TimeSpan QueryCacheTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiSemanticQueryCacheMinutes.Value);
    private const int QueryCacheLimit = 512;
    private const int MaxQueryChars = 300;
    private const int EmbedChunk = 100;

    /// <summary>
    /// The Sami wording index stores QUESTION-to-QUESTION vectors made without Voyage's query/document
    /// distinction (a learner's wording against stored wordings is not retrieval of a document), so its
    /// rows carry this suffix and are never mixed with vectors made the other way.
    /// </summary>
    private const string PlainSuffix = "+q2q";

    private static string IndexTag(string model) => model + PlainSuffix;

    private readonly SemaphoreSlim _buildLock = new(1, 1);
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly ConcurrentDictionary<string, QueryVector> _queries = new(StringComparer.Ordinal);
    private Snapshot? _snapshot;

    // ─────────────────────────────────────────────────────────────────────────
    // Search
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<SamiSemanticSearch> SearchAsync(string? text, int topK, CancellationToken ct)
    {
        var normalised = SamiText.Normalize(text);
        if (normalised.Length < 2) return SamiSemanticSearch.Unavailable("empty_query");
        if (normalised.Length > MaxQueryChars) normalised = normalised[..MaxQueryChars];

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();

            var model = await embeddings.TryGetSemanticModelAsync(ct);
            if (model is null) return SamiSemanticSearch.Unavailable("no_provider");

            var tag = IndexTag(model);
            var snapshot = await EnsureLoadedAsync(scope.ServiceProvider, tag, ct);
            if (snapshot.Entries.Length == 0) return SamiSemanticSearch.Unavailable("index_empty");

            // Keyed by model too: a cached vector from the previous provider must never be ranked
            // against an index built under another one (switching to Voyage changes the tag).
            var cacheKey = tag + "\u001f" + normalised;
            if (!TryGetQuery(cacheKey, out var vector))
            {
                // The batch method, with one text: it gives every call its own operation
                // identity, so a repeated wording is never refused as a duplicate. It is a
                // learner/admin query (the stored wordings are documents), which Voyage embeds
                // differently.
                using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.SamiQuery);
                var embedded = await embeddings.TryEmbedSemanticBatchAsync(new[] { normalised }, ct, plain: true);
                if (embedded is null || embedded.Count != 1 || embedded[0].Length == 0)
                {
                    return SamiSemanticSearch.Unavailable("no_provider");
                }

                vector = Normalise(embedded[0]);
                StoreQuery(cacheKey, vector);
            }

            return Rank(snapshot, vector, Math.Clamp(topK, 1, 12));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The embeddings endpoint refusing a repeat of an identical request, a
            // timeout, a provider outage: the pipeline simply continues without this stage.
            logger.LogInformation(ex, "Sami semantic search was unavailable for one turn.");
            return SamiSemanticSearch.Unavailable("embed_failed");
        }
    }

    private static SamiSemanticSearch Rank(Snapshot snapshot, float[] query, int topK)
    {
        var best = new Dictionary<string, (double Score, string Text)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in snapshot.Entries)
        {
            if (entry.Vector.Length != query.Length) continue;
            var score = Dot(entry.Vector, query);
            if (!best.TryGetValue(entry.IntentId, out var current) || score > current.Score)
            {
                best[entry.IntentId] = (score, entry.Text);
            }
        }

        var ranked = new List<SamiSemanticHit>(best.Count);
        foreach (var (intentId, value) in best)
        {
            var intent = SamiIntentCatalog.ById(intentId);
            if (intent is null) continue;
            ranked.Add(new SamiSemanticHit(intent, value.Score, value.Text));
        }

        ranked.Sort((a, b) =>
        {
            var byScore = b.Score.CompareTo(a.Score);
            return byScore != 0 ? byScore : a.Intent.Number.CompareTo(b.Intent.Number);
        });

        if (ranked.Count == 0) return new SamiSemanticSearch(true, null, Array.Empty<SamiSemanticHit>(), 0d);

        var top = ranked[0];
        var rival = ranked.Skip(1).FirstOrDefault(h => h.Intent.HandlerKey != top.Intent.HandlerKey);
        var margin = rival is null ? top.Score : top.Score - rival.Score;

        var hits = new List<SamiSemanticHit>(topK);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hit in ranked)
        {
            if (hits.Count >= topK) break;
            if (seen.Add(hit.Intent.HandlerKey)) hits.Add(hit);
        }

        return new SamiSemanticSearch(true, null, hits, margin);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Status / build
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<SamiSemanticStatus> GetStatusAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();
            var model = await embeddings.TryGetSemanticModelAsync(ct);
            if (model is null)
            {
                return new SamiSemanticStatus(false, null, 0, 0, 0, null, false,
                    "No semantic embedding provider is configured. " + VoyageProviderDefaults.AdminHint);
            }

            var snapshot = await EnsureLoadedAsync(scope.ServiceProvider, IndexTag(model), ct);
            var mappings = scope.ServiceProvider.GetRequiredService<ISamiMappingOverrides>();
            var desired = await ComputeDesiredAsync(mappings, ct);
            var have = new HashSet<string>(snapshot.Entries.Select(e => Key(e.IntentId, e.Hash)), StringComparer.Ordinal);
            var missing = desired.Keys.Count(k => !have.Contains(k));

            return new SamiSemanticStatus(
                true,
                model,
                snapshot.Entries.Length,
                snapshot.Entries.Select(e => e.IntentId).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                missing,
                snapshot.LoadedAt,
                snapshot.Entries.Length > 0 && missing == 0,
                snapshot.LastError);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami semantic index status could not be read.");
            return new SamiSemanticStatus(false, null, 0, 0, 0, null, false, "The semantic index status could not be read.");
        }
    }

    public async Task<SamiSemanticStatus> BuildAsync(bool full, CancellationToken ct)
    {
        await _buildLock.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var embeddings = sp.GetRequiredService<IEmbeddingService>();
            var db = sp.GetRequiredService<LearnerDbContext>();
            var mappings = sp.GetRequiredService<ISamiMappingOverrides>();

            var model = await embeddings.TryGetSemanticModelAsync(ct);
            if (model is null)
            {
                return new SamiSemanticStatus(false, null, 0, 0, 0, null, false,
                    "No semantic embedding provider is configured. " + VoyageProviderDefaults.AdminHint);
            }

            var desired = await ComputeDesiredAsync(mappings, ct);
            var tag = IndexTag(model);

            if (full)
            {
                await db.SamiIntentEmbeddings.Where(e => e.ModelId == tag).ExecuteDeleteAsync(ct);
            }

            var existing = await db.SamiIntentEmbeddings.AsNoTracking()
                .Where(e => e.ModelId == tag)
                .Select(e => new { e.IntentId, e.TextHash })
                .ToListAsync(ct);
            var have = new HashSet<string>(existing.Select(e => Key(e.IntentId, e.TextHash)), StringComparer.Ordinal);
            var missing = desired.Where(p => !have.Contains(p.Key)).Select(p => p.Value).ToList();

            string? error = null;
            for (var offset = 0; offset < missing.Count; offset += EmbedChunk)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = missing.Skip(offset).Take(EmbedChunk).ToList();
                var texts = chunk.Select(w => w.Text).Distinct(StringComparer.Ordinal).ToList();

                List<float[]>? vectors;
                try
                {
                    using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.SamiWordings);
                    vectors = await embeddings.TryEmbedSemanticBatchAsync(texts, ct, plain: true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    error = "The embedding provider failed while building the index; it will retry.";
                    logger.LogWarning(ex, "Sami semantic index build stopped at {Offset}/{Total}.", offset, missing.Count);
                    break;
                }

                if (vectors is null)
                {
                    error = "The semantic embedding provider became unavailable while building the index.";
                    break;
                }

                // The vectors are stored under `model`; if an admin switched the embedding
                // model while this batch was in flight they belong to the other model.
                var modelNow = await embeddings.TryGetSemanticModelAsync(ct);
                if (!string.Equals(modelNow, model, StringComparison.Ordinal))
                {
                    error = "The embedding model changed while building the index; it will rebuild.";
                    break;
                }

                var byText = new Dictionary<string, float[]>(StringComparer.Ordinal);
                for (var i = 0; i < texts.Count && i < vectors.Count; i++) byText[texts[i]] = Normalise(vectors[i]);

                var now = DateTimeOffset.UtcNow;
                foreach (var wording in chunk)
                {
                    if (!byText.TryGetValue(wording.Text, out var vector)) continue;
                    db.SamiIntentEmbeddings.Add(new SamiIntentEmbedding
                    {
                        Id = Guid.NewGuid(),
                        IntentId = wording.IntentId,
                        TextHash = wording.Hash,
                        Text = wording.Text.Length <= 400 ? wording.Text : wording.Text[..400],
                        Source = wording.Source,
                        ModelId = tag,
                        Dimension = vector.Length,
                        Vector = ToBytes(vector),
                        CreatedAt = now,
                    });
                }

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex)
                {
                    // Another API process built the same rows first (blue/green overlap).
                    logger.LogInformation(ex, "Sami semantic index rows already existed; continuing.");
                    db.ChangeTracker.Clear();
                }
            }

            Snapshot snapshot;
            await _loadLock.WaitAsync(ct);
            try
            {
                snapshot = await LoadAsync(sp, tag, ct, error);
            }
            finally
            {
                _loadLock.Release();
            }

            var haveAfter = new HashSet<string>(snapshot.Entries.Select(e => Key(e.IntentId, e.Hash)), StringComparer.Ordinal);
            var stillMissing = desired.Keys.Count(k => !haveAfter.Contains(k));

            return new SamiSemanticStatus(
                true,
                model,
                snapshot.Entries.Length,
                snapshot.Entries.Select(e => e.IntentId).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                stillMissing,
                snapshot.LoadedAt,
                snapshot.Entries.Length > 0 && stillMissing == 0,
                error ?? snapshot.LastError);
        }
        finally
        {
            _buildLock.Release();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Calibration
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<SamiSemanticCalibration?> CalibrateAsync(CancellationToken ct)
    {
        Snapshot snapshot;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();
            var model = await embeddings.TryGetSemanticModelAsync(ct);
            if (model is null) return null;
            snapshot = await EnsureLoadedAsync(scope.ServiceProvider, IndexTag(model), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami semantic calibration could not load the index.");
            return null;
        }

        var entries = snapshot.Entries;
        if (entries.Length < 20) return null;

        var intentOf = new Dictionary<string, SamiIntent>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (intentOf.ContainsKey(entry.IntentId)) continue;
            var intent = SamiIntentCatalog.ById(entry.IntentId);
            if (intent is not null) intentOf[entry.IntentId] = intent;
        }

        var samples = new List<(double Score, double Margin, bool Correct)>(entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (!intentOf.TryGetValue(entries[i].IntentId, out var own)) continue;

            // Leave this wording out; the best other wording must still point at an
            // intent that would answer the same way.
            double bestScore = -1d;
            SamiIntent? bestIntent = null;
            var bestByIntent = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < entries.Length; j++)
            {
                if (i == j || entries[j].Vector.Length != entries[i].Vector.Length) continue;
                var score = Dot(entries[i].Vector, entries[j].Vector);
                if (!intentOf.TryGetValue(entries[j].IntentId, out var other)) continue;
                if (!bestByIntent.TryGetValue(entries[j].IntentId, out var current) || score > current)
                {
                    bestByIntent[entries[j].IntentId] = score;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestIntent = other;
                }
            }

            if (bestIntent is null) continue;

            var rivalScore = -1d;
            foreach (var (intentId, score) in bestByIntent)
            {
                if (intentOf.TryGetValue(intentId, out var candidate)
                    && candidate.HandlerKey != bestIntent.HandlerKey
                    && score > rivalScore)
                {
                    rivalScore = score;
                }
            }

            var margin = rivalScore < 0 ? bestScore : bestScore - rivalScore;
            samples.Add((bestScore, margin, bestIntent.HandlerKey == own.HandlerKey));
        }

        if (samples.Count == 0) return null;

        var rows = new List<SamiCalibrationRow>();
        double? recommended = null;
        for (var t = 0.50d; t <= 0.951d; t += 0.05d)
        {
            var threshold = Math.Round(t, 2);
            var accepted = samples.Where(s => s.Score >= threshold && s.Margin >= SamiSemanticThresholds.AcceptMargin).ToList();
            var precision = accepted.Count == 0 ? 0d : (double)accepted.Count(s => s.Correct) / accepted.Count;
            var coverage = (double)accepted.Count / samples.Count;
            rows.Add(new SamiCalibrationRow(threshold, accepted.Count, Math.Round(coverage, 4), Math.Round(precision, 4)));
            if (recommended is null && accepted.Count >= 20 && precision >= 0.98d) recommended = threshold;
        }

        return new SamiSemanticCalibration(
            samples.Count,
            SamiSemanticThresholds.AcceptMargin,
            rows,
            recommended,
            SamiSemanticThresholds.AcceptScore,
            SamiSemanticThresholds.AcceptMargin);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Loading
    // ─────────────────────────────────────────────────────────────────────────

    private async Task<Snapshot> EnsureLoadedAsync(IServiceProvider sp, string model, CancellationToken ct)
    {
        var current = _snapshot;
        var sameModel = current is not null && string.Equals(current.ModelId, model, StringComparison.Ordinal);
        if (sameModel && DateTimeOffset.UtcNow - current!.LoadedAt < current.Ttl) return current;

        // One reload at a time. While another turn is reloading, this one keeps serving the
        // last snapshot (a few minutes stale is harmless); only a turn with nothing to serve
        // waits, so a burst of concurrent chat turns cannot each read the whole table.
        var acquired = await _loadLock.WaitAsync(sameModel ? 0 : Timeout.Infinite, ct);
        if (!acquired) return current!;

        try
        {
            current = _snapshot;
            if (current is not null
                && string.Equals(current.ModelId, model, StringComparison.Ordinal)
                && DateTimeOffset.UtcNow - current.LoadedAt < current.Ttl)
            {
                return current;
            }

            return await LoadAsync(sp, model, ct, null);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    private async Task<Snapshot> LoadAsync(IServiceProvider sp, string model, CancellationToken ct, string? error)
    {
        try
        {
            var db = sp.GetRequiredService<LearnerDbContext>();
            var mappings = sp.GetRequiredService<ISamiMappingOverrides>();
            var desired = await ComputeDesiredAsync(mappings, ct);

            var rows = await db.SamiIntentEmbeddings.AsNoTracking()
                .Where(e => e.ModelId == model)
                .Select(e => new { e.IntentId, e.TextHash, e.Text, e.Source, e.Vector, e.Dimension })
                .ToListAsync(ct);

            var entries = new List<Entry>(rows.Count);
            foreach (var row in rows)
            {
                // A wording that is no longer wanted (an admin removed it) must stop matching.
                if (!desired.ContainsKey(Key(row.IntentId, row.TextHash))) continue;
                var vector = FromBytes(row.Vector);
                if (vector is null || vector.Length == 0 || vector.Length != row.Dimension) continue;
                entries.Add(new Entry(row.IntentId, row.TextHash, row.Text, row.Source, vector));
            }

            var snapshot = new Snapshot
            {
                ModelId = model,
                Entries = entries.ToArray(),
                LoadedAt = DateTimeOffset.UtcNow,
                Ttl = SnapshotTtl,
                LastError = error,
            };
            _snapshot = snapshot;
            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The table not existing yet (rolling deploy), a transient DB error: an empty
            // index means "stage unavailable", never a failed turn.
            logger.LogWarning(ex, "Sami semantic index could not be loaded.");
            var snapshot = new Snapshot
            {
                ModelId = model,
                Entries = Array.Empty<Entry>(),
                LoadedAt = DateTimeOffset.UtcNow,
                Ttl = FailureTtl,
                LastError = "The semantic index could not be loaded.",
            };
            _snapshot = snapshot;
            return snapshot;
        }
    }

    /// <summary>Every wording that should have a vector: the catalog plus admin-added variants.</summary>
    private static async Task<Dictionary<string, Wording>> ComputeDesiredAsync(
        ISamiMappingOverrides mappings, CancellationToken ct)
    {
        var map = new Dictionary<string, Wording>(StringComparer.Ordinal);

        void Add(string intentId, string? raw, string source)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            var text = SamiText.Normalize(raw);
            if (text.Length < 2) return;
            if (text.Length > MaxQueryChars) text = text[..MaxQueryChars];
            var hash = HashText(text);
            map.TryAdd(Key(intentId, hash), new Wording(intentId, text, hash, source));
        }

        foreach (var intent in SamiIntentCatalog.All)
        {
            Add(intent.IntentId, intent.Question, "catalog");
            foreach (var variant in intent.Variants) Add(intent.IntentId, variant, "catalog");
        }

        var extras = await mappings.GetIntentVariantsAsync(ct);
        foreach (var (intentId, variants) in extras)
        {
            if (SamiIntentCatalog.ById(intentId) is null) continue;
            foreach (var variant in variants) Add(intentId, variant, "admin");
        }

        return map;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Vectors
    // ─────────────────────────────────────────────────────────────────────────

    internal static string HashText(string normalisedText) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalisedText)));

    private static string Key(string intentId, string hash) => intentId + "|" + hash;

    private static float[] Normalise(float[] vector)
    {
        double sum = 0d;
        foreach (var v in vector) sum += (double)v * v;
        if (sum <= 0d) return vector;

        var inv = (float)(1d / Math.Sqrt(sum));
        var result = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++) result[i] = vector[i] * inv;
        return result;
    }

    private static float Dot(float[] a, float[] b)
    {
        var n = Math.Min(a.Length, b.Length);
        var i = 0;
        var sum = 0f;

        if (Vector.IsHardwareAccelerated && n >= Vector<float>.Count)
        {
            var step = Vector<float>.Count;
            var acc = Vector<float>.Zero;
            for (; i <= n - step; i += step)
            {
                acc += new Vector<float>(a, i) * new Vector<float>(b, i);
            }

            sum = Vector.Sum(acc);
        }

        for (; i < n; i++) sum += a[i] * b[i];
        return sum;
    }

    private static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[]? FromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0 || bytes.Length % sizeof(float) != 0) return null;
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
        return vector;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Query vector cache (an identical wording is not embedded twice)
    // ─────────────────────────────────────────────────────────────────────────

    private bool TryGetQuery(string normalised, out float[] vector)
    {
        vector = Array.Empty<float>();
        if (_queries.TryGetValue(normalised, out var cached)
            && DateTimeOffset.UtcNow - cached.At < QueryCacheTtl)
        {
            vector = cached.Vector;
            return true;
        }

        return false;
    }

    private void StoreQuery(string normalised, float[] vector)
    {
        if (_queries.Count >= QueryCacheLimit)
        {
            var cutoff = DateTimeOffset.UtcNow - QueryCacheTtl;
            foreach (var pair in _queries)
            {
                if (pair.Value.At < cutoff) _queries.TryRemove(pair.Key, out _);
            }

            if (_queries.Count >= QueryCacheLimit) _queries.Clear();
        }

        _queries[normalised] = new QueryVector(vector, DateTimeOffset.UtcNow);
    }
}
