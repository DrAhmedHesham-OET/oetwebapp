using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Writing;
using Pgvector;

namespace OetLearner.Api.Services.AiAssistant.Indexing;

public sealed record StoredEmbeddingStoreHealth(int Total, int Semantic, int Pending);

public sealed record StoredEmbeddingHealth(
    StoredEmbeddingStoreHealth Codebase,
    StoredEmbeddingStoreHealth WritingScenarios,
    StoredEmbeddingStoreHealth Recordings,
    string? Label);

public sealed record StoredEmbeddingRepairResult(
    bool ProviderConfigured,
    int Codebase,
    int WritingScenarios,
    int Recordings,
    int Remaining,
    string? Error);

public interface IStoredEmbeddingRepair
{
    /// <summary>
    /// Re-embeds, with the configured SEMANTIC provider, every stored vector that was not produced
    /// by the current semantic model: the admin assistant's codebase index, the Writing scenario
    /// exemplar embeddings and the live-class recording chunks. At most
    /// <paramref name="maxBatches"/> batches per store per call. Never throws.
    /// </summary>
    Task<StoredEmbeddingRepairResult> RepairAsync(int maxBatches, CancellationToken ct);

    /// <summary>Counts for the admin view, per store.</summary>
    Task<StoredEmbeddingHealth> GetHealthAsync(CancellationToken ct);
}

/// <summary>
/// The forced re-index of the embedding stores that do not belong to the companion knowledge corpus
/// (owner instruction, 14 Oct 2026).
///
/// <para>
/// Why they needed it. Their vectors were produced by <c>EmbedAsync</c> / <c>EmbedBatchAsync</c>,
/// which fall back to a deterministic hash vector when the provider call is refused (and the legacy
/// operation key was always refused). A hash vector looks like an embedding and means nothing.
/// Worse, the recording pipeline's second fallback asked a text model to write out a "1536-number
/// vector", which yields plausible-looking numbers with no meaning at all.
/// </para>
///
/// <para>
/// What this does. Each store now records which model produced a vector (<c>sem:{model}</c>): the
/// codebase chunk's new <c>EmbeddingModelId</c>, the Writing scenario row's <c>ModelId</c>, the
/// recording chunk's <c>EmbeddingModel</c>. Anything not labelled for the current semantic model is
/// re-embedded here, a bounded number per cycle, and a model or provider switch re-embeds again. It
/// stores nothing when no semantic provider is configured: a missing vector is honest.
/// </para>
/// </summary>
public sealed class StoredEmbeddingRepair(
    LearnerDbContext db,
    IEmbeddingService embeddings,
    ILogger<StoredEmbeddingRepair> logger) : IStoredEmbeddingRepair
{
    private const int BatchSize = 100;
    private const int ScenarioBatchSize = 25;
    private const int MaxInputChars = 8000;
    private const int ExpectedDimension = 1536;

    /// <summary>The provider's input limit is in tokens; this keeps one oversized chunk from poisoning a batch.</summary>
    internal static string ForEmbedding(string text) =>
        text.Length <= MaxInputChars ? text : text[..MaxInputChars];

    public async Task<StoredEmbeddingRepairResult> RepairAsync(int maxBatches, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return new StoredEmbeddingRepairResult(false, 0, 0, 0, 0, null);

        string? label;
        try
        {
            label = CompanionIndexWriter.SemanticLabel(await embeddings.TryGetSemanticModelAsync(ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Stored embedding repair could not read the embedding model.");
            return new StoredEmbeddingRepairResult(false, 0, 0, 0, 0, "The embedding model could not be read.");
        }

        if (label is null) return new StoredEmbeddingRepairResult(false, 0, 0, 0, 0, null);

        var batches = Math.Max(1, maxBatches);
        string? error = null;

        var codebase = 0;
        var scenarios = 0;
        var recordings = 0;

        try
        {
            var c = await RepairCodebaseAsync(label, batches, ct);
            codebase = c.Repaired;
            error ??= c.Error;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Codebase embedding repair stopped.");
            error ??= "The codebase embedding repair failed and will retry.";
            db.ChangeTracker.Clear();
        }

        try
        {
            var s = await RepairScenariosAsync(label, batches, ct);
            scenarios = s.Repaired;
            error ??= s.Error;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Writing scenario embedding repair stopped.");
            error ??= "The Writing scenario embedding repair failed and will retry.";
            db.ChangeTracker.Clear();
        }

        try
        {
            var r = await RepairRecordingsAsync(label, batches, ct);
            recordings = r.Repaired;
            error ??= r.Error;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Recording embedding repair stopped.");
            error ??= "The recording embedding repair failed and will retry.";
            db.ChangeTracker.Clear();
        }

        var health = await GetHealthAsync(ct);
        var remaining = health.Codebase.Pending + health.WritingScenarios.Pending + health.Recordings.Pending;
        return new StoredEmbeddingRepairResult(true, codebase, scenarios, recordings, remaining, error);
    }

    // ── Codebase index ───────────────────────────────────────────────────────

    private async Task<(int Repaired, string? Error)> RepairCodebaseAsync(string label, int maxBatches, CancellationToken ct)
    {
        using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.CodebaseRepair);
        var repaired = 0;
        var skipped = new HashSet<string>(StringComparer.Ordinal);

        for (var batch = 0; batch < maxBatches; batch++)
        {
            ct.ThrowIfCancellationRequested();

            var chunks = await db.AiCodebaseChunks
                .Where(c => c.EmbeddingModelId == null || c.EmbeddingModelId != label || c.Embedding == null)
                .Where(c => !skipped.Contains(c.Id))
                .OrderBy(c => c.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (chunks.Count == 0) break;

            var vectors = await EmbedTextsAsync(chunks.Select(c => ForEmbedding(c.Content)).ToList(), ct);
            if (vectors is null) return (repaired, "The semantic embedding provider did not accept the codebase batch; it will retry.");

            var now = DateTimeOffset.UtcNow;
            var progress = 0;
            for (var i = 0; i < chunks.Count; i++)
            {
                if (vectors[i] is { Length: ExpectedDimension } vector)
                {
                    chunks[i].Embedding = new Vector(vector);
                    chunks[i].EmbeddingModelId = label;
                    chunks[i].EmbeddedAt = now;
                    progress++;
                }
                else
                {
                    skipped.Add(chunks[i].Id);
                }
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            repaired += progress;

            if (progress == 0) return (repaired, "The provider accepted no codebase chunk; it will retry next cycle.");
            await Task.Delay(150, ct);
        }

        return (repaired, null);
    }

    // ── Writing scenario exemplar embeddings ─────────────────────────────────

    private async Task<(int Repaired, string? Error)> RepairScenariosAsync(string label, int maxBatches, CancellationToken ct)
    {
        using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.WritingScenarioRepair);
        var repaired = 0;
        var skipped = new HashSet<Guid>();

        for (var batch = 0; batch < maxBatches; batch++)
        {
            ct.ThrowIfCancellationRequested();

            var rows = await db.WritingScenarioEmbeddings
                .Where(e => e.ModelId != label)
                .Where(e => !skipped.Contains(e.Id))
                .OrderBy(e => e.Id)
                .Take(ScenarioBatchSize)
                .ToListAsync(ct);
            if (rows.Count == 0) break;

            var scenarioIds = rows.Select(r => r.ScenarioId).Distinct().ToList();
            var scenarios = await db.WritingScenarios.AsNoTracking()
                .Where(s => scenarioIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, ct);
            var sentences = (await db.WritingScenarioStructuredSentences.AsNoTracking()
                    .Where(s => scenarioIds.Contains(s.ScenarioId))
                    .OrderBy(s => s.Ordinal)
                    .ToListAsync(ct))
                .GroupBy(s => s.ScenarioId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<WritingScenarioStructuredSentence>)g.ToList());

            var work = new List<(WritingScenarioEmbedding Row, string Text)>(rows.Count);
            foreach (var row in rows)
            {
                if (!scenarios.TryGetValue(row.ScenarioId, out var scenario))
                {
                    // The scenario was deleted; its exemplar row is an orphan.
                    db.WritingScenarioEmbeddings.Remove(row);
                    continue;
                }

                var text = WritingScenarioService.BuildExemplarEmbeddingText(
                    scenario,
                    sentences.TryGetValue(row.ScenarioId, out var list)
                        ? list
                        : Array.Empty<WritingScenarioStructuredSentence>());
                if (string.IsNullOrWhiteSpace(text))
                {
                    db.WritingScenarioEmbeddings.Remove(row);
                    continue;
                }

                work.Add((row, ForEmbedding(text)));
            }

            var vectors = await EmbedTextsAsync(work.Select(w => w.Text).ToList(), ct);
            if (vectors is null)
            {
                await db.SaveChangesAsync(ct);
                return (repaired, "The semantic embedding provider did not accept the scenario batch; it will retry.");
            }

            var progress = 0;
            for (var i = 0; i < work.Count; i++)
            {
                if (vectors[i] is { Length: ExpectedDimension } vector)
                {
                    work[i].Row.EmbeddingJson = JsonSerializer.Serialize(vector);
                    work[i].Row.Embedding = new Vector(vector);
                    work[i].Row.ModelId = label;
                    work[i].Row.Dimensions = vector.Length;
                    progress++;
                }
                else
                {
                    skipped.Add(work[i].Row.Id);
                }
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            repaired += progress;

            if (work.Count > 0 && progress == 0)
            {
                return (repaired, "The provider accepted no Writing scenario; it will retry next cycle.");
            }

            await Task.Delay(150, ct);
        }

        return (repaired, null);
    }

    // ── Live-class recording chunks ──────────────────────────────────────────

    private async Task<(int Repaired, string? Error)> RepairRecordingsAsync(string label, int maxBatches, CancellationToken ct)
    {
        using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.RecordingRepair);
        var repaired = 0;
        var skipped = new HashSet<string>(StringComparer.Ordinal);

        for (var batch = 0; batch < maxBatches; batch++)
        {
            ct.ThrowIfCancellationRequested();

            var rows = await db.ClassRecordingEmbeddings
                .Where(e => e.EmbeddingModel != label)
                .Where(e => !skipped.Contains(e.Id))
                .OrderBy(e => e.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (rows.Count == 0) break;

            var work = new List<ClassRecordingEmbedding>(rows.Count);
            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.ChunkText))
                {
                    // Nothing to embed: stop it counting as pending.
                    row.EmbeddingJson = "[]";
                    row.EmbeddingModel = label;
                }
                else
                {
                    work.Add(row);
                }
            }

            var vectors = await EmbedTextsAsync(work.Select(w => ForEmbedding(w.ChunkText)).ToList(), ct);
            if (vectors is null)
            {
                await db.SaveChangesAsync(ct);
                return (repaired, "The semantic embedding provider did not accept the recording batch; it will retry.");
            }

            var progress = 0;
            for (var i = 0; i < work.Count; i++)
            {
                if (vectors[i] is { } vector)
                {
                    work[i].EmbeddingJson = JsonSerializer.Serialize(vector);
                    work[i].EmbeddingModel = label;
                    progress++;
                }
                else
                {
                    skipped.Add(work[i].Id);
                }
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            repaired += progress;

            if (work.Count > 0 && progress == 0)
            {
                return (repaired, "The provider accepted no recording chunk; it will retry next cycle.");
            }

            await Task.Delay(150, ct);
        }

        return (repaired, null);
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Embeds the texts as one semantic batch, falling back to one call per text so a single input the
    /// provider rejects cannot block the rest. Null when the provider is unavailable altogether;
    /// otherwise one entry per text, null where that text could not be embedded.
    /// </summary>
    private async Task<List<float[]?>?> EmbedTextsAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return new List<float[]?>();

        try
        {
            var vectors = await embeddings.TryEmbedSemanticBatchAsync(texts, ct);
            if (vectors is null) return null;
            if (vectors.Count == texts.Count) return vectors.Select(v => (float[]?)v).ToList();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Stored embedding batch failed; trying texts one at a time.");
        }

        var result = new List<float[]?>(texts.Count);
        var embedded = 0;
        var consecutiveFailures = 0;
        foreach (var text in texts)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var single = await embeddings.TryEmbedSemanticBatchAsync(new[] { text }, ct);
                if (single is null)
                {
                    if (embedded == 0) return null;
                    while (result.Count < texts.Count) result.Add(null);
                    return result;
                }

                if (single.Count == 1 && single[0].Length > 0)
                {
                    result.Add(single[0]);
                    embedded++;
                    consecutiveFailures = 0;
                }
                else
                {
                    result.Add(null);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                result.Add(null);

                // An input the provider rejects is the text's fault, not the provider's.
                var inputRejected = ex is HttpRequestException
                {
                    StatusCode: HttpStatusCode.BadRequest
                        or HttpStatusCode.RequestEntityTooLarge
                        or HttpStatusCode.UnprocessableEntity,
                };
                if (inputRejected) continue;

                consecutiveFailures++;
                if (consecutiveFailures >= 3)
                {
                    // The provider, not the input: stop here instead of trying every remaining text.
                    if (embedded == 0) return null;
                    while (result.Count < texts.Count) result.Add(null);
                    return result;
                }
            }
        }

        return result;
    }

    public async Task<StoredEmbeddingHealth> GetHealthAsync(CancellationToken ct)
    {
        var empty = new StoredEmbeddingStoreHealth(0, 0, 0);
        if (!db.Database.IsNpgsql()) return new StoredEmbeddingHealth(empty, empty, empty, null);

        string? label = null;
        try
        {
            label = CompanionIndexWriter.SemanticLabel(await embeddings.TryGetSemanticModelAsync(ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Stored embedding health could not read the embedding model.");
        }

        const string prefix = CompanionIndexWriter.SemanticLabelPrefix;

        try
        {
            var codebaseTotal = await db.AiCodebaseChunks.CountAsync(ct);
            var codebaseSemantic = label is null
                ? await db.AiCodebaseChunks.CountAsync(
                    c => c.Embedding != null && c.EmbeddingModelId != null && c.EmbeddingModelId.StartsWith(prefix), ct)
                : await db.AiCodebaseChunks.CountAsync(
                    c => c.Embedding != null && c.EmbeddingModelId == label, ct);

            var scenarioTotal = await db.WritingScenarioEmbeddings.CountAsync(ct);
            var scenarioSemantic = label is null
                ? await db.WritingScenarioEmbeddings.CountAsync(e => e.ModelId.StartsWith(prefix), ct)
                : await db.WritingScenarioEmbeddings.CountAsync(e => e.ModelId == label, ct);

            var recordingTotal = await db.ClassRecordingEmbeddings.CountAsync(ct);
            var recordingSemantic = label is null
                ? await db.ClassRecordingEmbeddings.CountAsync(e => e.EmbeddingModel.StartsWith(prefix), ct)
                : await db.ClassRecordingEmbeddings.CountAsync(e => e.EmbeddingModel == label, ct);

            return new StoredEmbeddingHealth(
                new StoredEmbeddingStoreHealth(codebaseTotal, codebaseSemantic, Math.Max(0, codebaseTotal - codebaseSemantic)),
                new StoredEmbeddingStoreHealth(scenarioTotal, scenarioSemantic, Math.Max(0, scenarioTotal - scenarioSemantic)),
                new StoredEmbeddingStoreHealth(recordingTotal, recordingSemantic, Math.Max(0, recordingTotal - recordingSemantic)),
                label);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Stored embedding health could not be counted.");
            return new StoredEmbeddingHealth(empty, empty, empty, label);
        }
    }
}
