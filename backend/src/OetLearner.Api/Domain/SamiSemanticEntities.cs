using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// SAMI hybrid matching (13 Oct 2026): one stored embedding of one canonical
/// wording of one intent (the owner's question, its English / Arabic / mixed
/// variants, an admin-added wording, or a promoted learner paraphrase).
///
/// <para>
/// The vectors are held as little-endian float32 bytes rather than a native
/// pgvector column: the matcher compares a query against roughly two thousand
/// vectors in memory (a few milliseconds), so no database vector search is
/// needed and the table works without the vector extension. A row is valid only
/// for the embedding model it was produced by (<see cref="ModelId"/>); changing
/// the configured embedding model orphans the rows, and the index rebuilds.
/// </para>
///
/// <para>
/// Global platform knowledge: never contains anything about a learner.
/// </para>
/// </summary>
public class SamiIntentEmbedding
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string IntentId { get; set; } = default!;

    /// <summary>SHA-256 (hex) of the normalised wording; the row is unchanged when this is.</summary>
    [MaxLength(64)]
    public string TextHash { get; set; } = default!;

    /// <summary>The normalised wording that was embedded.</summary>
    [MaxLength(400)]
    public string Text { get; set; } = default!;

    /// <summary>catalog | admin | learned</summary>
    [MaxLength(12)]
    public string Source { get; set; } = "catalog";

    /// <summary>The embedding model that produced <see cref="Vector"/>.</summary>
    [MaxLength(64)]
    public string ModelId { get; set; } = default!;

    public int Dimension { get; set; }

    /// <summary>Little-endian float32 vector, unit length.</summary>
    public byte[] Vector { get; set; } = Array.Empty<byte>();

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A learner wording the hybrid matcher resolved to an intent that the fixed
/// vocabulary could not (by embedding similarity or by the model classifier),
/// remembered so the next learner who words it the same way costs nothing.
///
/// <para>
/// This is the "cache resolved wording → intent" store and also the queue for
/// "add successful new paraphrases to the registry": a wording that keeps
/// resolving, with no wrong-link report against it, is promoted to an
/// <see cref="SamiMappingOverride"/> intent variant. Only PII-screened,
/// normalised wording is stored, never an identifier of the learner.
/// </para>
/// </summary>
public class SamiResolvedWording
{
    public const string StatusActive = "active";
    public const string StatusPromoted = "promoted";
    public const string StatusRejected = "rejected";

    [Key]
    public Guid Id { get; set; }

    /// <summary>SHA-256 (hex) of the normalised wording. Unique.</summary>
    [MaxLength(64)]
    public string TextHash { get; set; } = default!;

    [MaxLength(300)]
    public string Text { get; set; } = default!;

    [MaxLength(64)]
    public string IntentId { get; set; } = default!;

    /// <summary>embedding | model: how the wording was first resolved.</summary>
    [MaxLength(12)]
    public string Method { get; set; } = "embedding";

    /// <summary>The similarity (embedding) or confidence (model) at first resolution.</summary>
    public double Score { get; set; }

    /// <summary>How many learner turns this wording has resolved.</summary>
    public int Hits { get; set; }

    /// <summary>active | promoted | rejected</summary>
    [MaxLength(12)]
    public string Status { get; set; } = StatusActive;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset LastUsedAt { get; set; } = DateTimeOffset.UtcNow;
}
