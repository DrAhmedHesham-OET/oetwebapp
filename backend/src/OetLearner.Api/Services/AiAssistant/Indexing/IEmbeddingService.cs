namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>
/// Generates vector embeddings for text content. Used by the RAG indexing
/// and retrieval pipeline.
/// </summary>
public interface IEmbeddingService
{
    /// <summary>Embed a single text string.</summary>
    Task<float[]> EmbedAsync(string text, CancellationToken ct);

    /// <summary>Returns a semantic query vector, or null when only hash embeddings are configured.</summary>
    Task<float[]?> TryEmbedSemanticAsync(string text, CancellationToken ct);

    /// <summary>Embed multiple texts in batches.</summary>
    Task<List<float[]>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct);

    /// <summary>
    /// The embedding model id when a SEMANTIC provider is configured, or null when only
    /// hash embeddings are (no provider, or the deterministic UBAG facade). Callers that
    /// compare meaning must not use hash vectors; this is how they find out.
    /// </summary>
    Task<string?> TryGetSemanticModelAsync(CancellationToken ct);

    /// <summary>
    /// Embeds every text with the semantic provider, or returns null when none is
    /// configured. Unlike <see cref="EmbedBatchAsync"/> it NEVER substitutes hash vectors:
    /// a provider failure propagates, so a caller persisting the vectors cannot store
    /// non-semantic ones by accident.
    /// <para>
    /// <paramref name="isQuery"/> is <see langword="true"/> for text a learner/admin typed that is
    /// compared against stored vectors (the Sami matcher query, the companion retriever query) and
    /// <see langword="false"/> for text that is stored (knowledge chunks, canonical wordings). Providers
    /// with a query/document distinction (Voyage <c>input_type</c>) use it; the OpenAI-shaped gateway
    /// ignores it.
    /// </para>
    /// </summary>
    Task<List<float[]>?> TryEmbedSemanticBatchAsync(
        IReadOnlyList<string> texts, CancellationToken ct, bool isQuery = false, bool plain = false);
}
