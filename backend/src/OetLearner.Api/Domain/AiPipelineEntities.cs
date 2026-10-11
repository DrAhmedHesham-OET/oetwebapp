using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// The saved, owner-set provider order of ONE AI pipeline stage (Writing grading, Writing reviewer,
/// Speaking grading, Speaking reviewer, Speaking live voice). Owner directive 2026-10-09: this row is the
/// source of truth once it exists; the built-in default order is used only to create the row at first
/// setup (insert-only) and never overrides a saved decision.
///
/// <see cref="ChainJson"/> holds the ordered hops (see AiPipelineHop). <see cref="Version"/> is bumped by
/// every write and compared with the client's expected version (optimistic concurrency). Each write also
/// appends an <see cref="AiPipelineStageRevision"/>, which is the audit trail and the rollback source.
/// </summary>
[Index(nameof(StageKey), IsUnique = true)]
public class AiPipelineStage
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>writing.grade, writing.grade.review, speaking.grade, speaking.grade.review, speaking.live_voice.</summary>
    [MaxLength(64)]
    public string StageKey { get; set; } = default!;

    /// <summary>JSON array of hops, in priority order.</summary>
    public string ChainJson { get; set; } = "[]";

    /// <summary>Whole stage switch (reviewers: off; grading stages stay true).</summary>
    public bool StageEnabled { get; set; } = true;

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }
}

/// <summary>One immutable saved version of a stage: audit trail, last-known-good and rollback source.</summary>
[Index(nameof(StageKey), nameof(Version), IsUnique = true)]
public class AiPipelineStageRevision
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string StageKey { get; set; } = default!;

    public int Version { get; set; }

    public string ChainJson { get; set; } = "[]";

    public bool StageEnabled { get; set; } = true;

    /// <summary>create | update | rollback.</summary>
    [MaxLength(16)]
    public string Kind { get; set; } = "update";

    [MaxLength(512)]
    public string? Reason { get; set; }

    [MaxLength(64)]
    public string? ChangedByAdminId { get; set; }

    [MaxLength(128)]
    public string? ChangedByName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// An owner-authored FUTURE change of one stage's provider order and on/off switches (owner directive 2026-10-11:
/// "use the promo credit first until 24 Oct, then Claude Max first from 25 Oct, automatically").
///
/// The row is only a request. When it falls due, <c>AiPipelineStore</c> — still the single writer of
/// <see cref="AiPipelineStage"/> — applies it as an ordinary new saved version (kind <c>scheduled</c>, with its own
/// revision and audit event), so the saved order, its history and rollback behave exactly as for a manual save.
/// Nothing a run observes can create, move or apply one.
/// </summary>
public class AiPipelineScheduledChange
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string StageKey { get; set; } = default!;

    /// <summary>The instant the change becomes the saved order (UTC).</summary>
    public DateTimeOffset EffectiveAt { get; set; }

    /// <summary>JSON array of hops (the target order and on/off flags; see AiPipelineHop).</summary>
    public string ChainJson { get; set; } = "[]";

    public bool StageEnabled { get; set; } = true;

    /// <summary>pending | applying | applied | cancelled | failed.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = "pending";

    [MaxLength(256)]
    public string? Title { get; set; }

    [MaxLength(512)]
    public string? Reason { get; set; }

    /// <summary>What happened when it fell due (the applied version, or why it could not be applied).</summary>
    [MaxLength(512)]
    public string? Outcome { get; set; }

    public int? AppliedVersion { get; set; }

    public DateTimeOffset? AppliedAt { get; set; }

    [MaxLength(64)]
    public string? CreatedByAdminId { get; set; }

    [MaxLength(128)]
    public string? CreatedByName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
