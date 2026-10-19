using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// One session of the native placement engine. The engine keeps each session as a single JSON
/// document (<see cref="DataJson"/>, the serialized placement session state) and updates it with
/// optimistic concurrency: <see cref="Version"/> is the compare-and-swap counter (1 on insert,
/// +1 on every save). The denormalised <see cref="HasResult"/> and <see cref="Status"/> columns
/// are derived by the store from the state on every write so reports and the retention sweep can
/// filter without parsing the document. The learner's durable, account-linked result history is
/// <see cref="PlacementResult"/>; this table is the engine's own working store.
/// Indexes are configured in LearnerDbContext.PlacementEngine.cs (CandidateUid + CreatedAt).
/// </summary>
public class PlacementEngineSession
{
    /// <summary>The engine session id (the same value the candidate app and PlacementResult.SessionId use).</summary>
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>The candidate's user id (the OET learner user id).</summary>
    [MaxLength(128)]
    public string CandidateUid { get; set; } = default!;

    /// <summary>The serialized placement session state (jsonb), written through PlacementJson.</summary>
    public string DataJson { get; set; } = default!;

    /// <summary>Compare-and-swap counter: 1 on insert, bumped by exactly one on every save.</summary>
    public long Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>True when the stored state carries a full result report (profile type full).</summary>
    public bool HasResult { get; set; }

    /// <summary><c>open</c>, <c>complete</c> or <c>abandoned</c>. The store writes <c>complete</c>
    /// when the state has a full result report and <c>open</c> otherwise.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = "open";
}

/// <summary>
/// A human-review flag raised by the placement engine (for example a Speaking recording that
/// could not be rated automatically). Replaces the original engine's review_queue document
/// table. Indexes are configured in LearnerDbContext.PlacementEngine.cs.
/// </summary>
public class PlacementEngineReviewFlag
{
    /// <summary><c>rq_</c> plus 16 hex characters.</summary>
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SessionId { get; set; } = default!;

    [MaxLength(64)]
    public string? TaskId { get; set; }

    [MaxLength(64)]
    public string FlagType { get; set; } = default!;

    /// <summary>The module code (SPK, WRT, RD ...).</summary>
    [MaxLength(16)]
    public string Module { get; set; } = default!;

    [MaxLength(2000)]
    public string Details { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}
