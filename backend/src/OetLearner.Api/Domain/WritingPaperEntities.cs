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
    /// <summary>The reads and the photo check could not confirm part of the transcript: the CANDIDATE checks it against their own pages (owner decision 10 Nov 2026). No admin step, no credit until graded.</summary>
    public const string NeedsConfirmation = "needs_confirmation";
    /// <summary>Verified text was handed to the existing Writing grading pipeline (a WritingSubmission exists).</summary>
    public const string Assessing = "assessing";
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
    /// <summary>The candidate checked the transcript against their own pages; any change they made was confirmed by the photo check.</summary>
    public const string CandidateConfirmed = "candidate_confirmed";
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

    // ── Server-authoritative clock ────────────────────────────────────────────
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

    // ── Verified transcript (the text the grader receives) ────────────────────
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

    // ── Processing bookkeeping ────────────────────────────────────────────────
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
