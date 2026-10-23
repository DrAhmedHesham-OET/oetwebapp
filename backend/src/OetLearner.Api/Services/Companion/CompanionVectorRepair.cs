using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Indexing;
using Pgvector;

namespace OetLearner.Api.Services.Companion;

public sealed record CompanionVectorRepairResult(
    bool ProviderConfigured,
    int Repaired,
    int Remaining,
    string? Error);

public sealed record CompanionVectorHealth(
    int Chunks,
    int Semantic,
    int Unverified,
    int WithoutVector,
    string? Label);

public interface ICompanionVectorRepair
{
    /// <summary>
    /// Re-embeds, with the configured SEMANTIC provider, every knowledge chunk whose vector
    /// is not labelled as a verified semantic vector for the current model. At most
    /// <paramref name="maxBatches"/> batches of 100 per call. Never throws.
    /// </summary>
    Task<CompanionVectorRepairResult> RepairAsync(int maxBatches, CancellationToken ct);

    /// <summary>Counts for the admin view: how many chunks hold a verified semantic vector.</summary>
    Task<CompanionVectorHealth> GetHealthAsync(CancellationToken ct);
}

/// <summary>
/// Repairs the companion knowledge index after the embedding-operation key defect.
///
/// <para>
/// The legacy embedding call opened its operation with a 70+ character resource id into a
/// <c>varchar(64)</c> column, so the operation store refused it before the provider was
/// reached and <see cref="IEmbeddingService.EmbedBatchAsync"/> silently substituted a
/// deterministic hash vector. Chunks indexed that way look embedded but carry no meaning,
/// and a vector score computed against them is noise that carried 70% of the ranking.
/// </para>
///
/// <para>
/// A chunk now carries <c>EmbeddingModelId = "sem:{model}"</c> only when its vector came
/// from the semantic provider. Vector search is restricted to such chunks (everything else
/// is found by keyword), and this pass re-embeds the rest, a bounded number per cycle. It
/// stores nothing when no semantic provider is configured: a missing vector is honest, a
/// hash vector is not.
/// </para>
/// </summary>
public sealed class CompanionVectorRepair(
    LearnerDbContext db,
    IEmbeddingService embeddings,
    ILogger<CompanionVectorRepair> logger) : ICompanionVectorRepair
{
    private static int BatchSize => OetLearner.Api.Services.TunableConfig.Tunables.SamiVectorRepairBatchSize.Value;
    private static int MaxInputChars => OetLearner.Api.Services.TunableConfig.Tunables.SamiVectorRepairMaxInputChars.Value;

    public async Task<CompanionVectorRepairResult> RepairAsync(int maxBatches, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return new CompanionVectorRepairResult(false, 0, 0, null);

        string? label;
        try
        {
            label = CompanionIndexWriter.SemanticLabel(await embeddings.TryGetSemanticModelAsync(ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Companion vector repair could not read the embedding model.");
            return new CompanionVectorRepairResult(false, 0, 0, "The embedding model could not be read.");
        }

        if (label is null) return new CompanionVectorRepairResult(false, 0, 0, null);

        var repaired = 0;
        string? error = null;

        // Chunks this pass already tried and could not embed: not re-selected within the pass,
        // so one input the provider rejects can neither starve the rest nor be retried 30 times.
        var skipped = new HashSet<Guid>();

        try
        {
            for (var batch = 0; batch < Math.Max(1, maxBatches); batch++)
            {
                ct.ThrowIfCancellationRequested();

                // Not labelled for the current model, OR labelled but holding no vector (its text
                // changed and the re-embed failed): both are invisible to vector search.
                var chunks = await db.CompanionChunks
                    .Where(c => c.EmbeddingModelId != label || (c.Embedding == null && c.Text.Trim() != string.Empty))
                    .Where(c => !skipped.Contains(c.Id))
                    .OrderBy(c => c.Id)
                    .Take(BatchSize)
                    .ToListAsync(ct);
                if (chunks.Count == 0) break;

                var now = DateTimeOffset.UtcNow;
                var embeddable = new List<CompanionChunk>(chunks.Count);
                foreach (var chunk in chunks)
                {
                    if (string.IsNullOrWhiteSpace(chunk.Text))
                    {
                        // Nothing to embed: stop it counting as pending, and keep it keyword-only.
                        chunk.Embedding = null;
                        chunk.EmbeddingModelId = label;
                        chunk.UpdatedAt = now;
                        skipped.Add(chunk.Id);
                    }
                    else
                    {
                        embeddable.Add(chunk);
                    }
                }

                var done = await EmbedAsync(embeddable, label, now, ct);
                if (done is null)
                {
                    error = "The semantic embedding provider did not accept the batch; it will retry.";
                    await db.SaveChangesAsync(ct);
                    break;
                }

                // Whatever is still unlabelled after the attempt is set aside for this pass.
                foreach (var chunk in embeddable)
                {
                    if (chunk.EmbeddingModelId != label || chunk.Embedding is null) skipped.Add(chunk.Id);
                }

                repaired += done.Value;
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();

                // No progress at all on a non-empty batch: the provider is refusing everything
                // (rate limit, budget, kill switch). Stop instead of burning the remaining batches.
                if (done.Value == 0 && embeddable.Count > 0)
                {
                    error = "The semantic embedding provider accepted no chunk; it will retry next cycle.";
                    break;
                }

                // Be a polite client of the embedding endpoint.
                await Task.Delay(150, ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Companion vector repair stopped.");
            error = "The repair pass failed and will retry.";
            db.ChangeTracker.Clear();
        }

        var remaining = 0;
        try
        {
            remaining = await db.CompanionChunks.CountAsync(
                c => c.EmbeddingModelId != label || (c.Embedding == null && c.Text.Trim() != string.Empty), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Companion vector repair could not count what remains.");
        }

        return new CompanionVectorRepairResult(true, repaired, remaining, error);
    }

    /// <summary>
    /// Embeds the batch. Text that already has a vector under the current model (the same text in another source version)
    /// reuses it and costs nothing; the rest goes out in groups of 20. A group the provider rejected on its input is isolated
    /// text by text; a rate limit, outage, timeout or key problem stops the pass and is never expanded into single-text
    /// requests. Null when nothing could be embedded because the provider stopped.
    /// </summary>
    private async Task<int?> EmbedAsync(
        List<CompanionChunk> chunks, string label, DateTimeOffset now, CancellationToken ct)
    {
        if (chunks.Count == 0) return 0;

        using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.CompanionRepair);

        static string Input(CompanionChunk c) =>
            c.Text.Length <= MaxInputChars ? c.Text : c.Text[..MaxInputChars];

        var embedded = 0;
        var held = await CompanionIndexWriter.HeldVectorsAsync(db, label, chunks.Where(c => c.Text.Length <= MaxInputChars), ct);
        var toEmbed = new List<CompanionChunk>(chunks.Count);
        foreach (var chunk in chunks)
        {
            if (held.TryGetValue(chunk.ContentHash, out var reused))
            {
                chunk.Embedding = reused;
                chunk.EmbeddingModelId = label;
                chunk.UpdatedAt = now;
                embedded++;
            }
            else
            {
                toEmbed.Add(chunk);
            }
        }

        if (toEmbed.Count == 0) return embedded;

        var vectors = await EmbeddingBatchRunner.EmbedAsync(embeddings, toEmbed.Select(Input).ToList(), logger, ct);
        if (vectors is null) return embedded == 0 ? null : embedded;

        for (var i = 0; i < toEmbed.Count; i++)
        {
            if (vectors[i] is not { Length: > 0 } vector) continue;
            toEmbed[i].Embedding = new Vector(vector);
            toEmbed[i].EmbeddingModelId = label;
            toEmbed[i].UpdatedAt = now;
            embedded++;
        }

        return embedded;
    }

    public async Task<CompanionVectorHealth> GetHealthAsync(CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return new CompanionVectorHealth(0, 0, 0, 0, null);

        string? label = null;
        try
        {
            label = CompanionIndexWriter.SemanticLabel(await embeddings.TryGetSemanticModelAsync(ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Companion vector health could not read the embedding model.");
        }

        try
        {
            var chunks = await db.CompanionChunks.CountAsync(ct);
            var semantic = label is null
                ? await db.CompanionChunks.CountAsync(
                    c => c.Embedding != null
                        && c.EmbeddingModelId.StartsWith(CompanionIndexWriter.SemanticLabelPrefix), ct)
                : await db.CompanionChunks.CountAsync(
                    c => c.Embedding != null && c.EmbeddingModelId == label, ct);
            var withoutVector = await db.CompanionChunks.CountAsync(c => c.Embedding == null, ct);
            return new CompanionVectorHealth(chunks, semantic, Math.Max(0, chunks - semantic), withoutVector, label);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Companion vector health could not be counted.");
            return new CompanionVectorHealth(0, 0, 0, 0, label);
        }
    }
}
