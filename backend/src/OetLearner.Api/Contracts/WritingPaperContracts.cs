namespace OetLearner.Api.Contracts;

// ─────────────────────────────────────────────────────────────────────────────
// Paper-Based Writing Assessment — learner contract (docs/WRITING-PAPER-BASED.md).
// Candidate-safe by construction: no vendor names, no model names, no raw OCR confidence.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>What the Writing hub needs before a Paper-Based start: is it offered, what does it cost, how many letters remain.</summary>
public sealed record WritingPaperAvailabilityResponse(
    bool Enabled,
    string? DisabledReason,
    int CreditsPerAssessment,
    /// <summary>Whole Writing letters the learner can still fund; int.MaxValue when unlimited.</summary>
    int RemainingAssessments,
    bool Unlimited,
    int ReadingSeconds,
    int WritingSeconds,
    int UploadSeconds,
    int MaxPages,
    long MaxTotalBytes,
    int RetentionDays,
    /// <summary>Free Practice Campaign covers this learner right now, so a start must not be blocked for lack of paid credits.
    /// A flag only: never a count, and the server still decides at start.</summary>
    bool FreePractice = false);

public sealed record WritingPaperStartRequest(Guid ScenarioId);

public sealed record WritingPaperPageResponse(
    Guid Id,
    int PageNo,
    string ContentType,
    long Bytes,
    int? Width,
    int? Height,
    /// <summary>web | phone.</summary>
    string Source,
    /// <summary>ok | warn | retake.</summary>
    string Quality,
    string? QualityMessage,
    DateTimeOffset UploadedAt);

/// <summary>
/// One attempt as the candidate sees it. <see cref="State"/> is the single value the UI switches on:
/// reading | writing | upload | late_upload | checking_image | reading_handwriting | verification_needed |
/// needs_reupload | assessing | temporary_delay | unable_to_assess | abandoned | expired.
/// All three remaining-seconds values are computed on the server from stored timestamps, so a refresh,
/// a reconnect or a second device always sees the same clock.
/// </summary>
public sealed record WritingPaperAttemptResponse(
    Guid Id,
    Guid ScenarioId,
    string Profession,
    string State,
    /// <summary>reading | writing | upload | late_upload | closed — the clock phase.</summary>
    string Phase,
    DateTimeOffset ServerNow,
    DateTimeOffset ReadingStartedAt,
    DateTimeOffset WritingStartsAt,
    DateTimeOffset? WritingEndsAt,
    DateTimeOffset? UploadEndsAt,
    int ReadingSeconds,
    int WritingSeconds,
    int UploadSeconds,
    int ReadingSecondsRemaining,
    int WritingSecondsRemaining,
    int UploadSecondsRemaining,
    IReadOnlyList<WritingPaperPageResponse> Pages,
    int MaxPages,
    long MaxTotalBytes,
    Guid? SubmissionId,
    /// <summary>Candidate-safe explanation of the current state and the next action.</summary>
    string? Message,
    string? NextAction,
    bool SubmittedLate,
    DateTimeOffset? UploadCompletedAt,
    bool TranscriptAvailable);

public sealed record WritingPaperPageOrderRequest(IReadOnlyList<Guid> PageIds);

public sealed record WritingPaperTranscriptPage(int PageNo, string Text);

/// <summary>Read-only transcript of what was assessed (never editable by the candidate).</summary>
public sealed record WritingPaperTranscriptResponse(
    Guid AttemptId,
    IReadOnlyList<WritingPaperTranscriptPage> Pages,
    string Text,
    string Source,
    bool Verified);

public sealed record WritingPaperTranscriptionErrorRequest(
    int? PageNo,
    string? Span,
    string? Note);

public sealed record WritingPaperHandoffResponse(
    string Token,
    string Url,
    DateTimeOffset ExpiresAt);

/// <summary>What the phone page may see: nothing about the case, only the upload state of this attempt.</summary>
public sealed record WritingPaperHandoffStateResponse(
    Guid AttemptId,
    string Phase,
    int UploadSecondsRemaining,
    int MaxPages,
    long MaxTotalBytes,
    bool CanUpload,
    IReadOnlyList<WritingPaperPageResponse> Pages,
    DateTimeOffset ExpiresAt);

// ─────────────────────────────────────────────────────────────────────────────
// Admin
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingPaperSettingsResponse(
    bool GlobalEnabled,
    int UploadSeconds,
    int LateGraceMinutes,
    int MaxPages,
    long MaxTotalBytes,
    int OcrTimeoutSeconds,
    int OcrMaxRetries,
    bool FallbackEnabled,
    bool SecondReadEnabled,
    int DriftThresholdPercent,
    int RetentionDays,
    int HandoffTokenMinutes,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy,
    /// <summary>Provider/model currently serving read 1 (handwriting OCR) and read 2, for display only.</summary>
    string OcrProvider,
    string SecondReadProvider,
    bool SecondReadConfigured);

public sealed record WritingPaperSettingsUpdateRequest(
    bool? GlobalEnabled,
    int? UploadSeconds,
    int? LateGraceMinutes,
    int? MaxPages,
    long? MaxTotalBytes,
    int? OcrTimeoutSeconds,
    int? OcrMaxRetries,
    bool? FallbackEnabled,
    bool? SecondReadEnabled,
    int? DriftThresholdPercent,
    int? RetentionDays,
    int? HandoffTokenMinutes);

public sealed record WritingPaperAccessRuleResponse(
    Guid Id,
    string Scope,
    string Key,
    bool Enabled,
    string? Note,
    DateTimeOffset UpdatedAt,
    string? UpdatedBy);

public sealed record WritingPaperAccessRuleUpsertRequest(
    string Scope,
    string Key,
    bool Enabled,
    string? Note);

public sealed record WritingPaperStageStat(
    string Stage,
    int Total,
    int Failed,
    double FailPercent);

public sealed record WritingPaperProfessionStat(
    string Profession,
    int Uploads,
    int Held,
    int Ready);

public sealed record WritingPaperOverviewResponse(
    string Window,
    int Started,
    int Uploads,
    int OcrPassed,
    int Retakes,
    int HeldForReview,
    int Assessing,
    int Unable,
    int LateUploads,
    double? ProcessingP50Seconds,
    double? ProcessingP95Seconds,
    double? OldestQueueAgeSeconds,
    /// <summary>OCR (read 1 + read 2) spend, separate from the grading spend of the same letters.</summary>
    decimal OcrCostUsd,
    decimal GradingCostUsd,
    decimal TotalCostUsd,
    decimal? CostPerCompletedLetterUsd,
    decimal ApiCostUsd,
    decimal SubscriptionCostUsd,
    IReadOnlyList<WritingPaperStageStat> Stages,
    IReadOnlyList<WritingPaperProfessionStat> Professions);

public sealed record WritingPaperAdminAttemptRow(
    Guid Id,
    string UserId,
    string Profession,
    Guid ScenarioId,
    string Status,
    string VerificationState,
    int PageCount,
    bool AdminHold,
    bool SubmittedLate,
    string? StatusReason,
    int ProcessAttempts,
    string? LastErrorCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UploadCompletedAt,
    DateTimeOffset? ProcessingCompletedAt,
    Guid? SubmissionId);

public sealed record WritingPaperAdminAttemptListResponse(
    IReadOnlyList<WritingPaperAdminAttemptRow> Items,
    int Total);

public sealed record WritingPaperAdminPage(
    Guid Id,
    int PageNo,
    string ContentType,
    long Bytes,
    string Source,
    string Quality,
    string? QualityMessage,
    bool Removed,
    bool FileDeleted,
    string OcrState,
    string? OcrPrimaryText,
    string? OcrSecondaryText,
    string? OcrError,
    DateTimeOffset UploadedAt,
    /// <summary>How the second read ended: null when no record exists (a read from before 2026-11-04, or no second read).</summary>
    string? SecondReadFinishReason = null,
    bool? SecondReadComplete = null);

public sealed record WritingPaperAdminSpan(
    int Page,
    string Kind,
    string Text,
    string Reason);

public sealed record WritingPaperAdminAttemptDetail(
    WritingPaperAdminAttemptRow Attempt,
    IReadOnlyList<WritingPaperAdminPage> Pages,
    string? TranscriptText,
    IReadOnlyList<WritingPaperAdminSpan> Flags,
    IReadOnlyList<WritingPaperAdminSpan> CrossedOut,
    decimal OcrCostUsd,
    int OcrCalls,
    string? OcrVersion,
    WritingPaperAdminSubmissionSummary? Submission = null,
    IReadOnlyList<WritingPaperAdminGradingCall>? GradingCalls = null,
    decimal GradingCostUsd = 0,
    IReadOnlyList<WritingPaperAdminGradingCall>? OcrCallRows = null,
    decimal TotalCostUsd = 0,
    decimal CashCostUsd = 0,
    decimal SubscriptionEquivalentUsd = 0,
    /// <summary>A person confirmed this transcript. False on an automatic approval, which nobody checked.</summary>
    bool AdminConfirmed = false);

/// <summary>Where the graded letter stands downstream of the paper intake (the attempt row itself stays "assessing").</summary>
public sealed record WritingPaperAdminSubmissionSummary(
    Guid Id,
    string Status,
    int GradeEpoch,
    int AutoRetryCount,
    string? FailureCode,
    DateTimeOffset SubmittedAt);

/// <summary>
/// One recorded provider call of the letter. <c>Stage</c> is grade | review | canon | advisory | ocr. <c>Link</c> says how it
/// was tied to this letter: "exact" (AI operation on the submission, or on the letter's own text digest) or "window" (no
/// operation link exists for the row, so it is matched by learner and the letter's processing window).
/// </summary>
public sealed record WritingPaperAdminGradingCall(
    DateTimeOffset At,
    string FeatureCode,
    string? Provider,
    string? Model,
    string Outcome,
    string? ErrorCode,
    decimal CostUsd,
    int PromptTokens,
    int CompletionTokens,
    int LatencyMs,
    int RetryCount,
    int? AttemptNumber,
    string? PromptTemplateId,
    string Stage = "grade",
    string Link = "exact",
    // CostUsd is the model-priced figure; CashUsd is what was actually charged (0 on a subscription route,
    // where CostUsd is only the API-equivalent estimate).
    decimal CashUsd = 0,
    bool IsSubscription = false);

public sealed record WritingPaperAdminCorrectRequest(
    string TranscriptText,
    string Reason);

public sealed record WritingPaperAdminActionRequest(string? Reason);

public sealed record WritingPaperSelfCheckCase(
    string Name,
    bool Passed,
    string Expected,
    string Actual);

public sealed record WritingPaperSelfCheckResponse(
    int Passed,
    int Failed,
    IReadOnlyList<WritingPaperSelfCheckCase> Cases);
