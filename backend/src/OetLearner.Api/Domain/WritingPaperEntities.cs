using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// Paper-Based Writing Assessment (owner brief "OET_Writing_Paper_Based_Design v2.0", 16 Oct 2026).
///
/// A paper attempt is the SAME Writing assessment the candidate takes on screen, with a different
/// submission format: the candidate reads the case notes on screen (5 min), handwrites on paper
/// (40 min), then uploads photos or a PDF in an upload-only window. Verified text then enters the
/// existing Writing grader, reviewer, report and credit rules unchanged. See docs/WRITING-PAPER-BASED.md.
/// </summary>
public static class WritingPaperStatuses
{
    /// <summary>Pre-upload: the reading / writing / upload phase is DERIVED from the stored timestamps, never stored.</summary>
    public const string InProgress = "in_progress";
    /// <summary>Upload accepted; pages are being checked and read.</summary>
    public const string Checking = "checking";
    public const string ReadingHandwriting = "reading_handwriting";
    /// <summary>The gate held the transcript for an uncertain span. The paper sweep approves it within about a minute: nothing waits for an admin (owner directive 2026-10-22).</summary>
    public const string Held = "held";
    /// <summary>One or more pages must be replaced (same attempt, never a second charge).</summary>
    public const string NeedsReupload = "needs_reupload";
    /// <summary>
    /// RETIRED 13 Nov 2026 (owner directive "Paper-Based Writing: repeated transcript-check loop"): a candidate never checks or edits a transcript.
    /// Nothing sets this any more; a letter still carrying it is released back to the pipeline by the sweep (<c>ReleaseLegacyCandidateGatesAsync</c>).
    /// </summary>
    public const string NeedsConfirmation = "needs_confirmation";
    /// <summary>
    /// One to a few words of the letter stayed unresolved after the bounded internal reads and the verified handwriting memory: a word-level
    /// task waits on the Admin Home for the owner (docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md). The candidate sees a neutral "reviewing your
    /// handwriting" status and has nothing to do; once every word is decided the same attempt continues to grading by itself, with no new charge.
    /// </summary>
    public const string AwaitingWordReview = "awaiting_word_review";
    /// <summary>Verified text was handed to the existing Writing grading pipeline (a WritingSubmission exists).</summary>
    public const string Assessing = "assessing";
    /// <summary>
    /// The linked submission is graded. Set and cleared by <c>WritingPaperAssessmentSync</c> (16 Dec 2026: graded letters stayed
    /// "Assessing" for ever). A regrade moves the attempt back to <see cref="Assessing"/>.
    /// </summary>
    public const string Completed = "completed";
    /// <summary>
    /// The linked submission failed (15 Dec 2026 incident: <c>credits_insufficient</c> left the attempt "Assessing" for ever). Set and cleared by
    /// <c>WritingPaperAssessmentSync</c> from the submission's own status; the letter, pages and credit hold are kept so a Retry or an admin
    /// recovery continues the SAME submission with no new charge and no re-upload. Not an open status: the learner may start another attempt.
    /// </summary>
    public const string AssessmentFailed = "assessment_failed";
    /// <summary>A transient provider problem; the recovery cron retries without any candidate action.</summary>
    public const string Delayed = "delayed";
    public const string Unable = "unable";
    public const string Abandoned = "abandoned";
}

/// <summary>How a stored transcript came to be the text that was graded.</summary>
public static class WritingPaperVerification
{
    public const string None = "none";
    /// <summary>Two independent reads agreed.</summary>
    public const string Passed = "passed";
    public const string Held = "held";
    /// <summary>Assessed on read 1 although the gate did not pass: automatically unless the attempt's flags say an admin confirmed it.</summary>
    public const string Approved = "approved";
    /// <summary>An admin checked the transcript against the pages.</summary>
    public const string Corrected = "corrected";
    /// <summary>The two reads did not fully agree, and the independent photo check confirmed every unsettled reading against the photographs.</summary>
    public const string PhotoChecked = "photo_checked";
    /// <summary>RETIRED for new letters (13 Nov 2026). Old letters keep it: the candidate checked the transcript against their own pages.</summary>
    public const string CandidateConfirmed = "candidate_confirmed";
    /// <summary>
    /// The reads and the photo checks could not settle some words, and the owner decided each of them from the page photograph (Admin Home word review).
    /// The decision verifies the TRANSCRIPTION only: the grader still judges the candidate's actual writing.
    /// </summary>
    public const string OwnerConfirmed = "owner_confirmed";
}

public class WritingPaperAttempt
{
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    public Guid ScenarioId { get; set; }

    /// <summary>The scenario's profession at start (the learner's profession lock is checked when the attempt starts).</summary>
    [MaxLength(64)]
    public string Profession { get; set; } = default!;

    [MaxLength(16)]
    public string ExamMode { get; set; } = "paper";

    [MaxLength(24)]
    public string Status { get; set; } = WritingPaperStatuses.InProgress;

    /// <summary>Why the attempt is in its current state, in candidate-safe words (shown on the status screen).</summary>
    [MaxLength(512)]
    public string? StatusReason { get; set; }

    // Server-authoritative clock
    public DateTimeOffset ReadingStartedAt { get; set; }

    /// <summary>Snapshots of the windows at start, so a later settings change never moves a running clock.</summary>
    public int ReadingSeconds { get; set; }
    public int WritingSeconds { get; set; }
    public int UploadSeconds { get; set; }

    /// <summary>Set once, when writing ends (candidate finished early, or the 40 minutes elapsed). Starts the upload window.</summary>
    public DateTimeOffset? WritingEndedAt { get; set; }

    public DateTimeOffset? UploadDeadlineAt { get; set; }
    public DateTimeOffset? UploadCompletedAt { get; set; }

    /// <summary>The upload arrived after the upload window (recovered upload). Never lowers a grade.</summary>
    public bool SubmittedLate { get; set; }

    // Verified transcript (the text the grader receives)
    public string? TranscriptText { get; set; }

    [MaxLength(24)]
    public string VerificationState { get; set; } = WritingPaperVerification.None;

    /// <summary>Uncertain spans, crossed-out spans and per-page reading flags (JSON, candidate-visible fields only).</summary>
    public string? OcrFlagsJson { get; set; }

    [MaxLength(64)]
    public string? OcrVersion { get; set; }

    [MaxLength(64)]
    public string? GradingVersion { get; set; }

    [MaxLength(64)]
    public string? ReviewerVersion { get; set; }

    public Guid? SubmissionId { get; set; }

    /// <summary>The Writing ledger reference the letter is paid under (copied from the submission once grading reserves it).</summary>
    [MaxLength(160)]
    public string? CreditReference { get; set; }

    // Processing bookkeeping
    public int ProcessAttempts { get; set; }
    public DateTimeOffset? ProcessingClaimedAt { get; set; }
    public DateTimeOffset? NextProcessAt { get; set; }
    public DateTimeOffset? ProcessingStartedAt { get; set; }
    public DateTimeOffset? ProcessingCompletedAt { get; set; }

    [MaxLength(64)]
    public string? LastErrorCode { get; set; }

    /// <summary>An admin held this attempt by hand (separate from an automatic verification hold).</summary>
    public bool AdminHold { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class WritingPaperPage
{
    public Guid Id { get; set; }
    public Guid AttemptId { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>1-based position among the attempt's live pages.</summary>
    public int PageNo { get; set; }

    /// <summary>IFileStorage key of the ORIGINAL upload. Never overwritten: a replacement is a new row.</summary>
    [MaxLength(512)]
    public string StorageKey { get; set; } = default!;

    [MaxLength(64)]
    public string Sha256 { get; set; } = default!;

    [MaxLength(64)]
    public string ContentType { get; set; } = default!;

    public long Bytes { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }

    /// <summary>Number of pages inside a PDF upload (1 for an image). Counts against the attempt's page limit.</summary>
    public int PdfPageCount { get; set; } = 1;

    /// <summary>web | phone (QR handoff).</summary>
    [MaxLength(16)]
    public string Source { get; set; } = "web";

    /// <summary>ok | warn | retake.</summary>
    [MaxLength(16)]
    public string QualityState { get; set; } = "ok";

    [MaxLength(256)]
    public string? QualityMessage { get; set; }

    public bool IsRemoved { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }

    /// <summary>pending | done | no_text | failed.</summary>
    [MaxLength(16)]
    public string OcrState { get; set; } = "pending";

    /// <summary>Read 1 (handwriting OCR) and read 2 (independent vision read), kept verbatim as evidence.</summary>
    public string? OcrPrimaryText { get; set; }
    public string? OcrSecondaryText { get; set; }

    [MaxLength(64)]
    public string? OcrError { get; set; }

    public DateTimeOffset UploadedAt { get; set; }

    /// <summary>The retention worker deleted the original file (the row stays for the audit trail).</summary>
    public bool FileDeleted { get; set; }
}

/// <summary>
/// One owner-verified handwriting example (owner directive 13 Nov 2026, "Verified handwriting memory"): a reviewed image-to-transcription label,
/// not a dictionary autocorrect rule. It stores where the word was (page fingerprint and crop), what the reads said, what the owner decided and
/// who decided it, so an identical crop is never put to the owner twice and a validated pattern can later be reused. It holds no copy of the
/// candidate's letter and no image: only the short word, the neighbouring context and a fingerprint of the photo.
/// </summary>
public class WritingPaperVerifiedWord
{
    /// <summary>The review id.</summary>
    public Guid Id { get; set; }

    /// <summary>Pseudonymous: the internal candidate id, removed with the candidate's account.</summary>
    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    public Guid AttemptId { get; set; }

    public int PageNo { get; set; }

    /// <summary>SHA-256 of the page photograph (the image fingerprint). A re-read of the same photo hits the same fingerprint.</summary>
    [MaxLength(64)]
    public string PageSha256 { get; set; } = default!;

    /// <summary>The crop: [ymin,xmin,ymax,xmax] on a 0-1000 grid, as "y0,x0,y1,x1"; "none" when the position was unknown.</summary>
    [MaxLength(32)]
    public string BoxKey { get; set; } = "none";

    /// <summary>The kind of word: dose, date, frequency, negation, number, ratio, illegible, crossed_out, source_unconfirmed, word ...</summary>
    [MaxLength(24)]
    public string Kind { get; set; } = "word";

    /// <summary>Dates, doses, frequencies, ratios, numbers and negations: never reused across writers.</summary>
    public bool HighRisk { get; set; }

    /// <summary>Normalised, sorted readings the reads gave for this word (the pair "tophus|tophes"): the key patterns are matched on.</summary>
    [MaxLength(200)]
    public string AltKey { get; set; } = default!;

    /// <summary>The readings themselves, as shown to the owner (JSON array of strings, capped).</summary>
    [MaxLength(1000)]
    public string AlternativesJson { get; set; } = "[]";

    /// <summary>One or two words before and after, so a reviewer can tell where it was (never the letter).</summary>
    [MaxLength(200)]
    public string Context { get; set; } = string.Empty;

    /// <summary>The exact transcription the owner confirmed or entered. Empty for illegible / removed.</summary>
    [MaxLength(300)]
    public string ConfirmedText { get; set; } = string.Empty;

    /// <summary>confirm | enter | illegible | remove.</summary>
    [MaxLength(16)]
    public string Decision { get; set; } = "confirm";

    [MaxLength(64)]
    public string ReviewerId { get; set; } = default!;

    public DateTimeOffset ReviewedAt { get; set; }

    /// <summary>Pipeline version the example was learned under (the OCR version string).</summary>
    [MaxLength(64)]
    public string PipelineVersion { get; set; } = string.Empty;

    /// <summary>Model that gave the blind re-read, for the audit trail.</summary>
    [MaxLength(64)]
    public string? ModelVersion { get; set; }

    /// <summary>active | disabled. A retracted or amended decision disables the entry; it is never deleted (audit).</summary>
    [MaxLength(16)]
    public string Status { get; set; } = "active";

    public DateTimeOffset? DisabledAt { get; set; }

    [MaxLength(64)]
    public string? DisabledBy { get; set; }

    [MaxLength(300)]
    public string? DisabledReason { get; set; }

    /// <summary>Feedback and correction history: one short line per change (JSON array, capped).</summary>
    [MaxLength(2000)]
    public string HistoryJson { get; set; } = "[]";

    /// <summary>Times the same crop (same photo, same place) was resolved from this entry instead of asking the owner again.</summary>
    public int ExactHits { get; set; }

    /// <summary>Times it served as supporting evidence for the same candidate's handwriting (never decided alone).</summary>
    public int WriterHits { get; set; }

    /// <summary>Times it resolved a word for another candidate, after passing the shadow test and the image checks.</summary>
    public int GlobalAutoHits { get; set; }

    /// <summary>Shadow mode: a later owner decision on the same pattern agreed (or not) with this entry. Auto-reuse needs agreements and no disagreement.</summary>
    public int ShadowAgreements { get; set; }
    public int ShadowDisagreements { get; set; }

    /// <summary>Attempts that were resolved from this entry (JSON array of attempt ids, capped), so a retraction can trace what it touched.</summary>
    [MaxLength(2000)]
    public string HitAttemptsJson { get; set; } = "[]";

    /// <summary>retained | image_deleted: the page photograph's retention state when the entry was last checked (the entry stays; the fingerprint no longer matches a stored file).</summary>
    [MaxLength(16)]
    public string RetentionStatus { get; set; } = "retained";
}

/// <summary>Singleton (Id = "default") admin settings for the Paper-Based format.</summary>
public class WritingPaperSettings
{
    [MaxLength(32)]
    public string Id { get; set; } = "default";

    public bool GlobalEnabled { get; set; } = true;

    /// <summary>The upload-only window after writing ends. Not extra Writing time. Default 15 minutes.</summary>
    public int UploadSeconds { get; set; } = 900;

    /// <summary>A completed paper may still be uploaded this long after the window (recovery path, never a penalty).</summary>
    public int LateGraceMinutes { get; set; } = 1440;

    public int MaxPages { get; set; } = 5;
    public long MaxTotalBytes { get; set; } = 25L * 1024 * 1024;

    public int OcrTimeoutSeconds { get; set; } = 90;
    public int OcrMaxRetries { get; set; } = 2;

    /// <summary>When read 1 fails, an independent vision read may stand in as read 1. The attempt is then ALWAYS held.</summary>
    public bool FallbackEnabled { get; set; } = true;

    /// <summary>Run the independent second read (vision model) and compare high-risk spans.</summary>
    public bool SecondReadEnabled { get; set; } = true;

    /// <summary>Ordinary-text disagreement between the two reads (percent of words) that forces a hold.</summary>
    public int DriftThresholdPercent { get; set; } = 12;

    public int RetentionDays { get; set; } = 365;
    public int HandoffTokenMinutes { get; set; } = 15;

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedBy { get; set; }
}

/// <summary>
/// Per profession / package (plan code) / candidate switch. Resolution: user rule, then plan rule,
/// then profession rule, then the global switch. No rule means "follow the global switch".
/// </summary>
public class WritingPaperAccessRule
{
    public Guid Id { get; set; }

    /// <summary>profession | plan | user.</summary>
    [MaxLength(16)]
    public string Scope { get; set; } = default!;

    [MaxLength(128)]
    public string Key { get; set; } = default!;

    public bool Enabled { get; set; }

    [MaxLength(256)]
    public string? Note { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedBy { get; set; }
}
