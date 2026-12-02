using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

// AI Command Centre (owner specification v2.1, 12 Nov 2026; docs/ai-command-centre/). One additive, admin-only
// control plane for content production: an immutable release-bundle registry with Draft/Staging/Production pointers,
// resumable jobs, a per-call ledger, versioned assets behind a server-side state machine, independent multi-review
// findings, human approval, publication and an append-only, hash-chained audit log. It never touches candidate
// marking: the live Writing Assessment and Speaking runtimes keep their own pipelines until the owner adopts a bundle.
// Hand-authored migration 20270312090000_AiCommandCentreFoundation (ModelSnapshot updated by hand).

/// <summary>String vocabularies persisted by the AI Command Centre (strings, not enum ints, so a rename never reorders data).</summary>
public static class AiccSkills
{
    public const string Writing = "writing";
    public const string Speaking = "speaking";
    public const string Reading = "reading";
    public const string Listening = "listening";
    public static readonly string[] All = [Writing, Speaking, Reading, Listening];
}

public static class AiccAgentTypes
{
    public const string WritingAssessment = "writing_assessment";
    public const string WritingGenerator = "writing_generator";
    public const string SpeakingLive = "speaking_live";
    public const string SpeakingFactory = "speaking_factory";
    public const string ReadingFactory = "reading_factory";
    public const string ListeningFactory = "listening_factory";
    public static readonly string[] All =
        [WritingAssessment, WritingGenerator, SpeakingLive, SpeakingFactory, ReadingFactory, ListeningFactory];
}

public static class AiccActivation
{
    public const string Active = "active";
    public const string Planned = "planned";
    public const string Disabled = "disabled";
}

/// <summary>Whether an agent's live runtime reads its pinned bundle. observe_only = the registry records it but the
/// candidate-facing runtime still uses its own pipeline (owner release approval required before adoption).</summary>
public static class AiccRuntimeBinding
{
    public const string ObserveOnly = "observe_only";
    public const string Pinned = "pinned";
    public const string NotApplicable = "not_applicable";
}

public static class AiccEnvironments
{
    public const string Draft = "draft";
    public const string Staging = "staging";
    public const string Production = "production";
    public static readonly string[] All = [Draft, Staging, Production];
}

public static class AiccJobStatuses
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Blocked = "blocked";

    /// <summary>An admin asked for the job to run; the ai-worker picks it up. Long model calls never run inside a web request.</summary>
    public const string RunRequested = "run_requested";
}

public static class AiccStepStatuses
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
}

/// <summary>The asset-version lifecycle. The API, not the UI, enforces every transition (AiccStateMachine).</summary>
public static class AiccAssetStatuses
{
    public const string Draft = "draft";
    public const string Generated = "generated";
    public const string SchemaValidated = "schema_validated";
    public const string CodeValidated = "code_validated";
    public const string InReview = "in_review";
    public const string Revising = "revising";
    public const string ReReview = "re_review";
    public const string Pass = "pass";
    public const string PassWithMinorFindings = "pass_with_minor_findings";
    public const string NeedsRevision = "needs_revision";
    public const string Blocked = "blocked";
    public const string Approved = "approved";
    public const string Staged = "staged";
    public const string Published = "published";
    public const string Unpublished = "unpublished";
    public const string Archived = "archived";
}

public static class AiccSeverities
{
    public const string Critical = "critical";
    public const string High = "high";
    public const string Medium = "medium";
    public const string Low = "low";
    public static readonly string[] All = [Critical, High, Medium, Low];
}

public static class AiccFindingStatuses
{
    public const string Open = "open";
    public const string Resolved = "resolved";
    public const string Dismissed = "dismissed";
    public const string Overridden = "overridden";
    public const string Duplicate = "duplicate";
}

public static class AiccReviewProfiles
{
    public const string Light = "light";
    public const string Standard = "standard";
    public const string Deep = "deep";
    public static readonly string[] All = [Light, Standard, Deep];
}

public static class AiccPublicationStatuses
{
    public const string Staged = "staged";
    public const string Published = "published";
    public const string Unpublished = "unpublished";
    public const string RolledBack = "rolled_back";
}

public static class AiccDocumentKinds
{
    public const string GoldenCase = "golden_case";
    public const string PlantedError = "planted_error";
    public const string EvaluationRun = "evaluation_run";
    public const string RegressionCase = "regression_case";
    public const string CorrectionPatch = "correction_patch";
    public const string LicensedVoice = "licensed_voice";
    public const string ConsentRecord = "consent_record";
    public const string KnowledgeSource = "knowledge_source";
    public const string RuleClassification = "rule_classification";
    public const string ExampleCorrection = "example_correction";
    public const string FixtureRoundTrip = "fixture_round_trip";
    public const string OwnerDecision = "owner_decision";
}

/// <summary>One agent (a generator, factory or live runtime). Reading and Listening factories are seeded PLANNED with their missing dependencies.</summary>
[Index(nameof(AgentType))]
public class AiccAgent
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(32)]
    public string AgentType { get; set; } = default!;

    [MaxLength(16)]
    public string Skill { get; set; } = default!;

    [MaxLength(128)]
    public string DisplayName { get; set; } = default!;

    /// <summary>active | planned | disabled. A planned agent can never generate or publish.</summary>
    [MaxLength(16)]
    public string Activation { get; set; } = AiccActivation.Planned;

    /// <summary>observe_only | pinned | not_applicable.</summary>
    [MaxLength(24)]
    public string RuntimeBinding { get; set; } = AiccRuntimeBinding.NotApplicable;

    /// <summary>JSON array of named dependencies still missing (owner-supplied rulebooks, blueprints ...).</summary>
    public string MissingDependenciesJson { get; set; } = "[]";

    [MaxLength(1024)]
    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedBy { get; set; }
}

/// <summary>An immutable agent release bundle. Its content never changes; any change is a new bundle. Only <see cref="IsRetired"/> can be set later.</summary>
[Index(nameof(AgentId), nameof(Number), IsUnique = true)]
[Index(nameof(AgentId), nameof(ContentHash), IsUnique = true)]
public class AiccReleaseBundle
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AgentId { get; set; } = default!;

    /// <summary>Per-agent sequence, starting at 1.</summary>
    public int Number { get; set; }

    [MaxLength(128)]
    public string? Label { get; set; }

    /// <summary>Validated provider + model id + supported reasoning/temperature controls and limits (JSON).</summary>
    public string ModelConfigJson { get; set; } = "{}";

    /// <summary>Content-addressed prompt version: sha256 of <see cref="PromptText"/>, first 16 hex characters.</summary>
    [MaxLength(64)]
    public string PromptVersion { get; set; } = default!;

    public string PromptText { get; set; } = "";

    [MaxLength(128)]
    public string? RulebookVersion { get; set; }

    /// <summary>Required reviewer roles, providers, isolation rules and correction limits (JSON).</summary>
    public string ReviewPolicyJson { get; set; } = "{}";

    /// <summary>Versioned JSON schema of the target asset type.</summary>
    public string OutputSchemaJson { get; set; } = "{}";

    /// <summary>Exact indexed document/version references and approved examples (JSON array).</summary>
    public string KnowledgeSourcesJson { get; set; } = "[]";

    [MaxLength(2000)]
    public string? ReleaseNotes { get; set; }

    /// <summary>sha256 over the canonical content fields; verified on every read that matters.</summary>
    [MaxLength(64)]
    public string ContentHash { get; set; } = default!;

    public bool IsRetired { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Draft / Staging / Production pointer of one agent. Promote and rollback only ever move a pointer.</summary>
[Index(nameof(AgentId), nameof(Environment), IsUnique = true)]
public class AiccEnvironmentPointer
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AgentId { get; set; } = default!;

    [MaxLength(16)]
    public string Environment { get; set; } = default!;

    [MaxLength(64)]
    public string BundleId { get; set; } = default!;

    /// <summary>The bundle this pointer pointed at before the last move: the one-action rollback target.</summary>
    [MaxLength(64)]
    public string? PreviousBundleId { get; set; }

    [MaxLength(64)]
    public string UpdatedBy { get; set; } = default!;

    public DateTimeOffset UpdatedAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;
}

/// <summary>A resumable unit of work pinned to the exact bundle it started with.</summary>
[Index(nameof(IdempotencyKey), IsUnique = true)]
[Index(nameof(Status), nameof(CreatedAt))]
public class AiccJob
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AgentId { get; set; } = default!;

    [MaxLength(64)]
    public string BundleId { get; set; } = default!;

    [MaxLength(48)]
    public string Kind { get; set; } = default!;

    [MaxLength(16)]
    public string Status { get; set; } = AiccJobStatuses.Queued;

    [MaxLength(128)]
    public string IdempotencyKey { get; set; } = default!;

    public string InputJson { get; set; } = "{}";

    /// <summary>The asset version this job produced, when it produced one.</summary>
    [MaxLength(64)]
    public string? ResultAssetVersionId { get; set; }

    [MaxLength(64)]
    public string? ErrorCode { get; set; }

    [MaxLength(1000)]
    public string? ErrorMessage { get; set; }

    /// <summary>Pre-run estimate in USD (batches show it before they start).</summary>
    public decimal EstimatedCostUsd { get; set; }

    /// <summary>Per-job spend cap in USD; 0 = no cap.</summary>
    public decimal SpendCapUsd { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;
}

[Index(nameof(JobId), nameof(Ordinal), IsUnique = true)]
[Index(nameof(IdempotencyKey), IsUnique = true)]
public class AiccJobStep
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string JobId { get; set; } = default!;

    public int Ordinal { get; set; }

    [MaxLength(64)]
    public string Name { get; set; } = default!;

    [MaxLength(16)]
    public string Status { get; set; } = AiccStepStatuses.Pending;

    [MaxLength(160)]
    public string IdempotencyKey { get; set; } = default!;

    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 3;

    [MaxLength(64)]
    public string? InputHash { get; set; }

    public string? OutputJson { get; set; }

    [MaxLength(1000)]
    public string? ErrorMessage { get; set; }

    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One logical ledger entry per actual generation / review / audio call (never an app subscription, never a guess of the bill).</summary>
[Index(nameof(CreatedAt))]
[Index(nameof(JobId))]
public class AiccLedgerEntry
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string? JobId { get; set; }

    [MaxLength(64)]
    public string? StepId { get; set; }

    [MaxLength(64)]
    public string? ReviewRunId { get; set; }

    [MaxLength(64)]
    public string? AgentId { get; set; }

    [MaxLength(64)]
    public string? AssetVersionId { get; set; }

    /// <summary>generation | review | audio | voice | embedding.</summary>
    [MaxLength(24)]
    public string Kind { get; set; } = default!;

    [MaxLength(64)]
    public string Provider { get; set; } = default!;

    /// <summary>The model the provider reported, not the one that was asked for.</summary>
    [MaxLength(128)]
    public string? Model { get; set; }

    [MaxLength(16)]
    public string? ReasoningEffort { get; set; }

    public long InputUnits { get; set; }
    public long OutputUnits { get; set; }
    public long CachedUnits { get; set; }

    public double AudioSeconds { get; set; }
    public int Retries { get; set; }
    public int LatencyMs { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = default!;

    [MaxLength(64)]
    public string? ErrorCode { get; set; }

    public decimal EstimatedCostUsd { get; set; }

    /// <summary>The provider's own charge when it reports one; null otherwise (never filled with the estimate).</summary>
    public decimal? ActualChargeUsd { get; set; }

    /// <summary>The gateway usage row of this physical call, when there is one.</summary>
    [MaxLength(64)]
    public string? UsageRecordId { get; set; }

    [MaxLength(64)]
    public string? ActorId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Per-call detail as JSON (owner cost brief, 2 Dec 2026): operation, reviewer role, asset id, cache-read / cache-write tokens, OCR pages,
    /// started / finished times, billing account label (provider row code + key fingerprint, never the key), funding source, outcome, failure reason,
    /// fallback-served flag and correlation id. Null on rows written before the column existed.</summary>
    public string? DetailJson { get; set; }
}

/// <summary>A content asset (case notes + model answer, speaking scenario, reading exam, listening exam ...). Its content lives in immutable versions.</summary>
[Index(nameof(Skill), nameof(AssetType))]
public class AiccAsset
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(16)]
    public string Skill { get; set; } = default!;

    [MaxLength(32)]
    public string? Profession { get; set; }

    [MaxLength(48)]
    public string AssetType { get; set; } = default!;

    [MaxLength(256)]
    public string? Topic { get; set; }

    [MaxLength(24)]
    public string? Difficulty { get; set; }

    [MaxLength(256)]
    public string Title { get; set; } = default!;

    [MaxLength(64)]
    public string? CurrentVersionId { get; set; }

    [MaxLength(64)]
    public string? PublishedVersionId { get; set; }

    /// <summary>High-impact or externally released content needs two distinct human approvals (feature F22).</summary>
    public bool RequiresSecondApproval { get; set; }

    public bool IsArchived { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>An immutable version of an asset. The content never changes after creation; only the lifecycle status moves, through the state machine.</summary>
[Index(nameof(AssetId), nameof(VersionNumber), IsUnique = true)]
[Index(nameof(Status))]
public class AiccAssetVersion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AssetId { get; set; } = default!;

    public int VersionNumber { get; set; }

    [MaxLength(32)]
    public string Status { get; set; } = AiccAssetStatuses.Draft;

    public string ContentJson { get; set; } = "{}";

    /// <summary>sha256 of <see cref="ContentJson"/>; approval and publication bind to it.</summary>
    [MaxLength(64)]
    public string ContentHash { get; set; } = default!;

    [MaxLength(64)]
    public string? SourceBundleId { get; set; }

    [MaxLength(128)]
    public string? RulebookVersion { get; set; }

    [MaxLength(64)]
    public string? ParentVersionId { get; set; }

    [MaxLength(64)]
    public string Author { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;
}

[Index(nameof(AssetVersionId), nameof(Round))]
public class AiccReviewRun
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AssetVersionId { get; set; } = default!;

    /// <summary>light | standard | deep.</summary>
    [MaxLength(16)]
    public string Profile { get; set; } = AiccReviewProfiles.Standard;

    public int Round { get; set; } = 1;

    /// <summary>running | completed | failed.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = "running";

    /// <summary>pass | pass_with_minor_findings | needs_revision | blocked (set when the run completes).</summary>
    [MaxLength(32)]
    public string? Result { get; set; }

    /// <summary>True when a required role or the provider diversity was lost; a degraded run can never be a PASS.</summary>
    public bool Degraded { get; set; }

    [MaxLength(512)]
    public string? DegradedReason { get; set; }

    public string RequiredRolesJson { get; set; } = "[]";

    public string? ReportJson { get; set; }

    [MaxLength(64)]
    public string StartedBy { get; set; } = default!;

    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One isolated reviewer execution: the full input it saw and the full output it produced, kept for Super Admin audit (SIGN-04).</summary>
[Index(nameof(ReviewRunId))]
public class AiccReviewerInputSnapshot
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReviewRunId { get; set; } = default!;

    [MaxLength(24)]
    public string Role { get; set; } = default!;

    [MaxLength(64)]
    public string Provider { get; set; } = default!;

    [MaxLength(128)]
    public string Model { get; set; } = default!;

    [MaxLength(16)]
    public string? ReasoningEffort { get; set; }

    public string InputText { get; set; } = "";

    [MaxLength(64)]
    public string InputHash { get; set; } = default!;

    public string? OutputText { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = "running";

    [MaxLength(1000)]
    public string? ErrorMessage { get; set; }

    public int LatencyMs { get; set; }

    [MaxLength(64)]
    public string? LedgerEntryId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

[Index(nameof(ReviewRunId))]
[Index(nameof(AssetVersionId), nameof(Status))]
public class AiccFinding
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReviewRunId { get; set; } = default!;

    [MaxLength(64)]
    public string? ExecutionId { get; set; }

    [MaxLength(64)]
    public string AssetVersionId { get; set; } = default!;

    [MaxLength(24)]
    public string ReviewerRole { get; set; } = default!;

    [MaxLength(64)]
    public string? Provider { get; set; }

    [MaxLength(128)]
    public string? Model { get; set; }

    [MaxLength(16)]
    public string Severity { get; set; } = AiccSeverities.Medium;

    [MaxLength(64)]
    public string Category { get; set; } = default!;

    /// <summary>The exact asset-location anchor (sentence id, line number, item id).</summary>
    [MaxLength(256)]
    public string LocationSpan { get; set; } = default!;

    public string EvidenceQuote { get; set; } = "";

    [MaxLength(256)]
    public string? SourceRef { get; set; }

    [MaxLength(64)]
    public string? RuleId { get; set; }

    public string Explanation { get; set; } = "";

    public string? SuggestedFix { get; set; }

    public double Confidence { get; set; }

    /// <summary>False when the software could not find the quotation at the stated anchor: a hallucinated or mismatching quote.</summary>
    public bool QuoteVerified { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = AiccFindingStatuses.Open;

    [MaxLength(64)]
    public string? DuplicateOfId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A decision on a finding. A critical finding can only be set aside by a labelled, human Super Admin override; never by majority or by a model.</summary>
[Index(nameof(FindingId))]
public class AiccAdjudication
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string FindingId { get; set; } = default!;

    /// <summary>upheld | dismissed | merged | override.</summary>
    [MaxLength(24)]
    public string Decision { get; set; } = default!;

    [MaxLength(2000)]
    public string Reason { get; set; } = default!;

    /// <summary>model | human.</summary>
    [MaxLength(16)]
    public string ActorKind { get; set; } = default!;

    [MaxLength(64)]
    public string Actor { get; set; } = default!;

    public bool IsOverride { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A recorded human sign-off of one exact asset version (bound to its content hash).</summary>
[Index(nameof(AssetVersionId), nameof(Ordinal))]
public class AiccApproval
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AssetVersionId { get; set; } = default!;

    /// <summary>1 for the first approver, 2 for the second approver when the asset requires two.</summary>
    public int Ordinal { get; set; } = 1;

    [MaxLength(64)]
    public string Approver { get; set; } = default!;

    [MaxLength(128)]
    public string ApproverName { get; set; } = default!;

    /// <summary>approved | rejected | override.</summary>
    [MaxLength(16)]
    public string Decision { get; set; } = default!;

    public string OpenLowFindingsJson { get; set; } = "[]";

    [MaxLength(2000)]
    public string? OverrideReason { get; set; }

    /// <summary>HMAC-style signature over version id, content hash, approver, decision and time.</summary>
    [MaxLength(128)]
    public string Signature { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

[Index(nameof(AssetVersionId))]
[Index(nameof(TargetKind), nameof(TargetRef), nameof(Status))]
public class AiccPublication
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AssetVersionId { get; set; } = default!;

    [MaxLength(32)]
    public string TargetKind { get; set; } = default!;

    [MaxLength(128)]
    public string TargetRef { get; set; } = default!;

    [MaxLength(16)]
    public string Status { get; set; } = AiccPublicationStatuses.Staged;

    [MaxLength(64)]
    public string Actor { get; set; } = default!;

    [MaxLength(64)]
    public string? RollbackTargetVersionId { get; set; }

    /// <summary>Snapshot of the places this version appears in, taken when it was published (feature F06).</summary>
    public string WhereUsedJson { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? UnpublishedAt { get; set; }
}

/// <summary>Append-only, hash-chained audit entry. No update or delete endpoint exists; a database trigger refuses both.</summary>
[Index(nameof(Seq), IsUnique = true)]
[Index(nameof(EntityKind), nameof(EntityId))]
public class AiccAuditEntry
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    public long Seq { get; set; }

    [MaxLength(64)]
    public string Actor { get; set; } = default!;

    [MaxLength(128)]
    public string ActorName { get; set; } = default!;

    [MaxLength(32)]
    public string ActorRole { get; set; } = default!;

    [MaxLength(64)]
    public string Action { get; set; } = default!;

    [MaxLength(48)]
    public string EntityKind { get; set; } = default!;

    [MaxLength(64)]
    public string EntityId { get; set; } = default!;

    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }

    [MaxLength(1000)]
    public string? Reason { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    [MaxLength(64)]
    public string PrevHash { get; set; } = default!;

    [MaxLength(64)]
    public string Hash { get; set; } = default!;
}

/// <summary>Kind-discriminated document store for the long tail of governance records (golden cases, planted errors, evaluation runs,
/// licensed voices, consent records, knowledge sources, rule classifications, owner decisions ...).</summary>
[Index(nameof(Kind), nameof(RefId))]
public class AiccDocument
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(48)]
    public string Kind { get; set; } = default!;

    [MaxLength(64)]
    public string? RefId { get; set; }

    [MaxLength(24)]
    public string? Status { get; set; }

    public string BodyJson { get; set; } = "{}";

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
