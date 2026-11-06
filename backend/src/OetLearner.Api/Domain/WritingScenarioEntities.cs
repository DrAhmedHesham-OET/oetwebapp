using System.ComponentModel.DataAnnotations;
using Pgvector;

namespace OetLearner.Api.Domain;

public class WritingScenario
{
    public Guid Id { get; set; }

    [MaxLength(200)]
    public string Title { get; set; } = default!;

    [MaxLength(8)]
    public string LetterType { get; set; } = default!;

    [MaxLength(64)]
    public string Profession { get; set; } = default!;

    [MaxLength(64)]
    public string? SubDiscipline { get; set; }

    public string TopicsJson { get; set; } = "[]";

    public int Difficulty { get; set; }

    /// <summary>
    /// Optional stimulus PDF (the exam "question paper") shown to learners during the
    /// forced reading window and the writing view. When null, learner UIs show the
    /// task prompt and fixed instructions only. References a <c>MediaAsset.Id</c>.
    /// </summary>
    [MaxLength(64)]
    public string? StimulusPdfMediaAssetId { get; set; }

    /// <summary>
    /// Optional answer-sheet / model-answer PDF revealed to the learner on the results page
    /// (post-submission only) so they can tally their letter against the official answer.
    /// Never exposed on the live exam surface. References a <c>MediaAsset.Id</c>.
    /// </summary>
    [MaxLength(64)]
    public string? AnswerSheetPdfMediaAssetId { get; set; }

    public int EstimatedReadingMinutes { get; set; } = 5;

    public bool IsDiagnostic { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = "draft";

    public int Version { get; set; } = 1;

    public Guid? PreviousVersionId { get; set; }

    [MaxLength(64)]
    public string AuthorId { get; set; } = default!;

    [MaxLength(64)]
    public string? ApprovedById { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ── OET exam-faithful authored task fields (spec §4/§5/§6/§9) ──────────────
    // Added by AddWritingExamModuleClosure. All nullable / defaulted so existing
    // seeded scenarios remain valid; the admin Task Builder populates them and the
    // publish gate requires the key ones (recipient, model answer, ≥1 key item).

    /// <summary>Internal task code, e.g. MED-WR-S01 (spec §3.2).</summary>
    [MaxLength(32)]
    public string? InternalCode { get; set; }

    /// <summary>Explicit learner-facing writing task instruction (spec §5.1).</summary>
    public string? TaskPromptMarkdown { get; set; }

    /// <summary>Candidate role, e.g. "You are a doctor at Newtown Medical Clinic".</summary>
    [MaxLength(256)]
    public string? WriterRole { get; set; }

    /// <summary>Today's date assumption shown to the candidate, e.g. "18 June 2018".</summary>
    [MaxLength(64)]
    public string? TodayDate { get; set; }

    /// <summary>Internal-only expected purpose (marking aid, spec §5.1).</summary>
    public string? ExpectedPurpose { get; set; }

    /// <summary>Internal-only expected action/request (marking aid, spec §5.1).</summary>
    public string? ExpectedAction { get; set; }

    /// <summary>Fixed instruction lines JSON array shown on the task screen (spec §5.2).</summary>
    public string FixedInstructionsJson { get; set; } = "[]";

    public int WordGuideMin { get; set; } = 180;

    public int WordGuideMax { get; set; } = 200;

    public int ReadingTimeSeconds { get; set; } = 300;

    public int WritingTimeSeconds { get; set; } = 2400;

    /// <summary>paper | computer | both (spec §1.1 simulation modes).</summary>
    [MaxLength(16)]
    public string SimulationModes { get; set; } = "both";

    /// <summary>tutor | ai_assisted | double (spec §3.2 marking mode).</summary>
    [MaxLength(16)]
    public string MarkingMode { get; set; } = "tutor";

    /// <summary>Retake policy JSON: { maxAttempts, cooldownHours }.</summary>
    public string? RetakePolicyJson { get; set; }

    /// <summary>Source/license provenance for the audit trail (spec §3.2).</summary>
    [MaxLength(512)]
    public string? SourceProvenance { get; set; }

    [MaxLength(64)]
    public string? IntegrityAcknowledgedById { get; set; }

    public DateTimeOffset? IntegrityAcknowledgedAt { get; set; }

    /// <summary>Content owner (spec §3.2). Distinct from AuthorId for transfer.</summary>
    [MaxLength(64)]
    public string? ContentOwnerId { get; set; }

    /// <summary>Bridge: the writing ContentPaper this scenario was projected from.</summary>
    [MaxLength(64)]
    public string? SourceContentPaperId { get; set; }

    /// <summary>
    /// Admin-confirmed recipient wording, as it should appear/be understood in
    /// the letter (e.g. "Dr Helena Vance, Dermatologist"). When set, this
    /// overrides WritingTaskUnderstandingService's heuristic recipient
    /// detection at the publish gate — the recipient is never guessed once an
    /// admin has confirmed or corrected it. See RecipientNormalizedJson for
    /// the machine-readable form.
    /// </summary>
    public string? RecipientRawText { get; set; }

    /// <summary>
    /// Admin-confirmed recipient, normalised: {"name": "...", "role": "...",
    /// "category": "..."} where category matches
    /// WritingTaskUnderstandingResult.RecipientCategory's vocabulary
    /// (nurse, gp, named_or_unnamed_clinician, etc.). Nullable JSON string.
    /// </summary>
    public string? RecipientNormalizedJson { get; set; }

    /// <summary>
    /// Admin-confirmed purpose/clinical request for this task (e.g. "Refer
    /// for assessment of severe acne and possible rosacea"). When set,
    /// overrides WritingTaskUnderstandingService's heuristic diagnosis/plan
    /// extraction at the publish gate — a task is never blocked on
    /// diagnosis_or_request_unresolved once an admin has confirmed the
    /// clinical purpose in their own words.
    /// </summary>
    public string? ConfirmedPurposeText { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Values of <see cref="WritingCaseNoteReading.Status"/>.</summary>
public static class WritingCaseNoteReadingStatus
{
    /// <summary>Every page has a usable text layer: no OCR was needed.</summary>
    public const string NotNeeded = "not_needed";
    public const string Read = "read";
    public const string Failed = "failed";
}

/// <summary>
/// The stored OCR reading of a Writing case-note PDF that has image-only pages (owner decision, 5 Nov 2026). The answer guard uses
/// it so a scan can be classified without any OCR call on the candidate path. See <c>WritingCaseNoteReadingService</c>.
/// </summary>
[Microsoft.EntityFrameworkCore.Index(nameof(Sha256))]
public class WritingCaseNoteReading
{
    [Key]
    [MaxLength(64)]
    public string MediaAssetId { get; set; } = default!;

    /// <summary>SHA-256 of the file that was read (hex, lowercase): the guard finds a reading by the bytes it is holding.</summary>
    [MaxLength(64)]
    public string Sha256 { get; set; } = default!;

    public int PageCount { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = WritingCaseNoteReadingStatus.Failed;

    /// <summary>JSON array, index 0 = page 1: the OCR text of each page that had no text layer, empty for the others.</summary>
    public string? PagesJson { get; set; }

    [MaxLength(64)]
    public string? Model { get; set; }

    /// <summary>Failed attempts in a row; a success resets it.</summary>
    public int Attempts { get; set; }

    [MaxLength(300)]
    public string? LastError { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public class WritingScenarioStructuredSentence
{
    public Guid Id { get; set; }

    public Guid ScenarioId { get; set; }

    public int Ordinal { get; set; }

    public string SentenceText { get; set; } = default!;

    [MaxLength(16)]
    public string RelevanceLabel { get; set; } = "relevant";

    [MaxLength(512)]
    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One pre-generated, reusable Model Answer per Writing task (1:1 with
/// <see cref="WritingScenario"/> via <see cref="ScenarioId"/>). Generated once
/// ahead of time by an admin action, never regenerated on a normal candidate
/// submission — <see cref="WritingSubmissionEvaluationPipeline"/> reuses this
/// row for every candidate grading the same task instead of calling the AI
/// gateway again. Mirrors the HeldForReview/Ready/Rejected +
/// IsCandidateVisible gate already used by the per-submission
/// <c>WritingAssessmentModelAnswer</c>, so the same admin review mental model
/// applies here.
/// </summary>
public class WritingTaskModelAnswer
{
    public Guid Id { get; set; }

    public Guid ScenarioId { get; set; }

    public WritingAssessmentModelAnswerStatus Status { get; set; } = WritingAssessmentModelAnswerStatus.HeldForReview;

    /// <summary>Only candidate-visible once an admin has approved a Ready answer.</summary>
    public bool IsCandidateVisible { get; set; }

    public string? ModelAnswerText { get; set; }

    public string GroundedFactReferencesJson { get; set; } = "[]";

    [MaxLength(64)]
    public string? HoldReason { get; set; }

    /// <summary>Hash of the task prompt + case-note sentences used at generation
    /// time, so a later edit to either can be detected as "answer may be stale"
    /// without forcing an automatic (costly) regeneration.</summary>
    [MaxLength(64)]
    public string? SourceContentHash { get; set; }

    [MaxLength(32)]
    public string? RulebookVersion { get; set; }

    [MaxLength(64)]
    public string? PromptVersion { get; set; }

    [MaxLength(128)]
    public string? ModelUsed { get; set; }

    public DateTimeOffset? GeneratedAt { get; set; }

    [MaxLength(64)]
    public string? ApprovedByUserId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>
    /// Deterministic validator version (<c>WritingRuleEngine.ValidatorVersion</c>)
    /// this exact text last passed with zero violations. Addendum Rev8 §14: a
    /// stored VERIFIED/CLEAN flag is invalid after a rule-pack or validator
    /// version change until the saved answer is revalidated — so a row whose
    /// value differs from the running engine's is never shown to candidates.
    /// </summary>
    [MaxLength(64)]
    public string? ValidatorVersion { get; set; }

    /// <summary>Fingerprint of the active profession rule pack at verification
    /// (<c>WritingRuleEngine.RulePackFingerprint</c>).</summary>
    [MaxLength(64)]
    public string? RulePackHash { get; set; }

    /// <summary>When the full gate (word count, grounding, deterministic rules,
    /// semantic validator) last passed for the current text.</summary>
    public DateTimeOffset? ValidatedAt { get; set; }

    /// <summary>Last full validation report (deterministic findings, semantic
    /// validator verdict, word count, versions) — the audit evidence for why
    /// the row is Ready or held.</summary>
    public string ValidationReportJson { get; set; } = "{}";

    /// <summary>Repair iterations the generator needed before this text passed.</summary>
    public int RepairCount { get; set; }

    /// <summary>Body (introduction to closure) word count of the stored text.</summary>
    public int? BodyWordCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Values of <see cref="WritingModelAnswerSignOff.Decision"/>.</summary>
public static class WritingModelAnswerSignOffDecision
{
    public const string Approved = "approved";
    public const string NeedsSourceReview = "needs_source_review";
    public const string NeedsClinicalReview = "needs_clinical_review";
    public const string Rejected = "rejected";
}

/// <summary>
/// One source-grounded editorial decision on the exact text of a Model Answer (owner P0 handover, 6 Nov 2026): a stored Ready flag
/// or a validator pass says nothing about the opening, the clinical relevance or the reasoning, so this is recorded separately.
/// Append-only: the newest row for a task is its decision, and it counts only while the hashes still match the live text and source.
/// </summary>
public class WritingModelAnswerSignOff
{
    public Guid Id { get; set; }

    public Guid ScenarioId { get; set; }

    /// <summary>SHA-256 of the exact stored answer text this decision covers.</summary>
    [MaxLength(64)]
    public string AnswerSha256 { get; set; } = default!;

    /// <summary>The exact text this decision covers, kept for rollback and for the diff against the next decision.</summary>
    public string AnswerText { get; set; } = string.Empty;

    /// <summary>The task + case notes hash at the time of the decision.</summary>
    [MaxLength(64)]
    public string SourceContentHash { get; set; } = default!;

    /// <summary>SHA-256 of the source PDF at the time of the decision.</summary>
    [MaxLength(64)]
    public string? SourcePdfSha256 { get; set; }

    [MaxLength(64)]
    public string? ValidatorVersion { get; set; }

    [MaxLength(64)]
    public string? HouseStyleVersion { get; set; }

    [MaxLength(32)]
    public string Decision { get; set; } = WritingModelAnswerSignOffDecision.NeedsSourceReview;

    [MaxLength(32)]
    public string RecipientRelationship { get; set; } = string.Empty;

    public string RecipientEvidence { get; set; } = string.Empty;

    /// <summary>Who settled an unclear reader and how. Required when the classifier says unclear.</summary>
    public string? RecipientHumanDecision { get; set; }

    [MaxLength(32)]
    public string FunctionalType { get; set; } = string.Empty;

    public string FunctionEvidence { get; set; } = string.Empty;

    /// <summary>How the original page was read: pdf_text, ocr_reading or page_image.</summary>
    [MaxLength(32)]
    public string SourceEvidence { get; set; } = string.Empty;

    public string SourceComparison { get; set; } = string.Empty;

    public string DefectsJson { get; set; } = "[]";

    public string? FixSummary { get; set; }

    /// <summary>The editorial flags on this exact text, each with its written disposition.</summary>
    public string FlagsJson { get; set; } = "[]";

    [MaxLength(128)]
    public string ReviewerA { get; set; } = string.Empty;

    [MaxLength(128)]
    public string ReviewerB { get; set; } = string.Empty;

    public string? SemanticReview { get; set; }

    [MaxLength(64)]
    public string? ExceptionRef { get; set; }

    public string? Note { get; set; }

    [MaxLength(64)]
    public string RecordedByUserId { get; set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>The owner's or qualified clinician's own sign-off. Null until a person gives it: reviewers never fill this.</summary>
    [MaxLength(64)]
    public string? OwnerSignedByUserId { get; set; }

    public DateTimeOffset? OwnerSignedAt { get; set; }

    public string? OwnerNote { get; set; }
}

public class WritingScenarioEmbedding
{
    public Guid Id { get; set; }

    public Guid ScenarioId { get; set; }

    [MaxLength(64)]
    public string ModelId { get; set; } = "text-embedding-3-small";

    public int Dimensions { get; set; } = 1536;

    /// <summary>
    /// JSON-encoded <c>float[1536]</c> array. Retained as the source of truth
    /// for backward compatibility with the pre-pgvector C# cosine-similarity
    /// path. <see cref="Embedding"/> is the pgvector mirror — populated lazily
    /// at write time, and backfilled by
    /// <c>WritingExemplarEmbeddingService.BackfillFromJsonAsync</c>.
    /// </summary>
    public string EmbeddingJson { get; set; } = "[]";

    /// <summary>
    /// Native pgvector column (<c>vector(1536)</c>). Nullable so legacy rows
    /// can be backfilled without blocking inserts.
    /// </summary>
    public Vector? Embedding { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
