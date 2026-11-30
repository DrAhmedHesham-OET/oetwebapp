using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Contracts;

/// <summary>
/// Writing Module V2 — request/response DTOs.
///
/// The shape of every record here is the API contract with the frontend
/// (<c>lib/writing/api.ts</c> + <c>lib/writing/types.ts</c>). ASP.NET Core's
/// default minimal-API JSON serializer converts PascalCase property names to
/// camelCase, which matches the TS expectations exactly.
///
/// Do NOT duplicate DTOs already declared in <see cref="WritingPathwayContracts" />.
/// V2 shapes use the <c>V2</c> suffix where their structure diverges from V1.
/// </summary>

// ─────────────────────────────────────────────────────────────────────────────
// Onboarding & profile
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingAccommodationProfileDto(
    decimal ExtendedTimerMultiplier,
    bool LargeText,
    bool ScreenReaderMode,
    bool DyslexiaFriendlyFont);

public sealed record WritingProfileResponseV2(
    string UserId,
    string CurrentStage,
    string Profession,
    string? SubDiscipline,
    int? YearsExperience,
    string TargetBand,
    string? ExamDate,
    int DaysPerWeek,
    int MinutesPerDay,
    string TargetCountry,
    IReadOnlyList<string> LetterTypeFocus,
    int? ReadinessScore,
    int? PredictedScore,
    DateTimeOffset? OnboardingCompletedAt,
    DateTimeOffset? PathwayGeneratedAt,
    int? WeeksRemaining,
    bool DiagnosticCompleted,
    bool OptInCommunity,
    bool OptInLeaderboard,
    bool OptInDataForTraining,
    WritingAccommodationProfileDto? AccommodationProfile,
    string? CanonVersionPinned);

public sealed record WritingProfileUpdateRequest(
    [property: Required, StringLength(64)] string Profession,
    [property: StringLength(64)] string? SubDiscipline,
    [property: Range(0, 80)] int? YearsExperience,
    [property: Required, StringLength(8)] string TargetBand,
    string? ExamDate,
    [property: Range(1, 7)] int DaysPerWeek,
    [property: Range(15, 240)] int MinutesPerDay,
    [property: StringLength(32)] string? TargetCountry,
    IReadOnlyList<string>? LetterTypeFocus,
    bool? OptInCommunity,
    bool? OptInLeaderboard,
    bool? OptInDataForTraining);

public sealed record WritingBudgetAssessmentResponse(
    int MinutesAvailablePerDay,
    int MinutesPerDayMin,
    int MinutesPerDayMax,
    int DaysPerWeek,
    int? WeeksToExam,
    int TotalMinutes,
    IReadOnlyList<string> ConflictsWithOtherModules);

// ─────────────────────────────────────────────────────────────────────────────
// Pathway V2 / today
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingPathwayItemResponse(
    Guid Id,
    int OrderIndex,
    string Stage,
    string Phase,
    int WeekNumber,
    string? FocusSkill,
    string? FocusCriterion,
    string ItemKind,
    string? ContentRefId,
    string Title,
    string Description,
    int EstimatedMinutes,
    bool IsCompleted);

public sealed record WritingPathwayResponseV2(
    string CurrentStage,
    int TotalWeeks,
    int CurrentWeek,
    int WeeksRemaining,
    int ReadinessScore,
    string? PredictedBand,
    DateTimeOffset? GeneratedAt,
    DateTimeOffset? LastRecalculatedAt,
    IReadOnlyDictionary<string, double> WeaknessVector,
    IReadOnlyDictionary<string, double> SubSkillMastery,
    IReadOnlyList<WritingPathwayItemResponse> Items);

public sealed record WritingTodayPlanItemResponseV2(
    Guid Id,
    int Ordinal,
    string ItemKind,
    string? FocusSkill,
    string? FocusCriterion,
    int EstimatedMinutes,
    string Title,
    string Description,
    string ActionHref,
    string? ContentId,
    string Status);

public sealed record WritingTodayPlanResponseV2(
    string Date,
    IReadOnlyList<WritingTodayPlanItemResponseV2> Items,
    int TotalMinutes,
    int CompletedCount,
    int RegenerationsRemaining);

// ─────────────────────────────────────────────────────────────────────────────
// Submissions / grades / appeals / disputes
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingSubmissionCreateRequest(
    [property: Required] Guid ScenarioId,
    [property: Required, StringLength(16)] string Mode,
    // Submit-for-grading is always available regardless of response length:
    // empty/short/blank letters are valid submissions that receive a (poor)
    // assessment — never a pre-submission validation block.
    [property: Required(AllowEmptyStrings = true)] string LetterContent,
    [property: Range(0, 5000)] int WordCount,
    [property: Range(0, 7200)] int TimeSpentSeconds,
    [property: StringLength(16)] string? InputSource,
    [property: StringLength(32)] string? SimulationMode,
    // JSON snapshot of the learner's Case Notes highlights (`Record<page, Highlight[]>`).
    // Optional — when absent the server falls back to the user's saved highlights.
    string? CaseNoteHighlightsJson = null,
    [property: StringLength(128)] string? IdempotencyKey = null,
    // manual_confirmed | timer_expired. Null only from a page loaded before this field shipped.
    [property: StringLength(32)] string? SubmitTrigger = null);

public sealed record WritingDisputeViolationRequest(
    [property: Required] Guid ViolationId,
    // Candidates are no longer sent the rule id (the violation id alone identifies what is disputed), so a
    // client may omit it or send it empty. The server never reads it.
    [property: StringLength(8)] string? RuleId,
    [property: Required, StringLength(500)] string Reason);

public sealed record WritingSubmissionResponse(
    Guid Id,
    string UserId,
    Guid ScenarioId,
    string Mode,
    string LetterContent,
    string ContentHash,
    int WordCount,
    int TimeSpentSeconds,
    DateTimeOffset StartedAt,
    DateTimeOffset SubmittedAt,
    bool IsRevision,
    Guid? OriginalSubmissionId,
    string Status,
    string GradingTier,
    string InputSource,
    // WAI-03 grading recovery (candidate-safe; computed by WritingV2ResponseMapper).
    string? FailureCode = null,
    bool CanRetry = false,
    bool AutoRetrying = false,
    int AttemptCount = 0,
    // Result-release window (owner handoff, 6 Oct 2026). Status is the EFFECTIVE status: a
    // graded row inside the window reads "grading". ReleaseState is processing | held | released;
    // ReleaseAt is the server release instant (null for allowlisted accounts and failed rows) and
    // ServerNow the server clock of this response, so a client anchors its countdown to the server
    // difference and never to the device clock.
    string ReleaseState = "processing",
    DateTimeOffset? ReleaseAt = null,
    DateTimeOffset? ServerNow = null);

/// <summary>
/// <see cref="ExemplarFix"/> and <see cref="SuggestedFix"/> carry the same plain-English suggested fix (the
/// older key is kept for one release). For a candidate <see cref="CitedRuleIds"/> is always empty and the
/// text is free of rule ids and labels; <see cref="Quote"/> is the candidate's own wording, verbatim.
/// </summary>
public sealed record WritingPerCriterionFeedbackResponse(
    int Score,
    string Feedback,
    string? ExemplarFix,
    IReadOnlyList<string> CitedRuleIds,
    string? Quote = null,
    string? SuggestedFix = null);

/// <summary>
/// The legacy grade response. For a candidate, <see cref="ModelUsed"/> and <see cref="CanonVersion"/> are
/// empty, <see cref="ConfidenceFlag"/> never reads "jev_review" (it reads "medium") and a canon
/// violation carries no rule id or rule text. There is no revision invitation.
/// </summary>
public sealed record WritingGradeResponseV2(
    Guid Id,
    Guid SubmissionId,
    int C1Purpose,
    int C2Content,
    int C3Conciseness,
    int C4Genre,
    int C5Organisation,
    int C6Language,
    int RawTotal,
    int EstimatedBand,
    string BandLabel,
    IReadOnlyDictionary<string, WritingPerCriterionFeedbackResponse> PerCriterion,
    IReadOnlyList<string> TopThreePriorities,
    string ConfidenceFlag,
    string ModelUsed,
    string CanonVersion,
    IReadOnlyList<WritingCanonViolationResponse> CanonViolations,
    DateTimeOffset GradedAt);

public sealed record WritingAssessmentV11CriterionResponse(
    string CriterionCode,
    int Score,
    int MaximumScore,
    string StrengthObservation,
    string LimitationObservation,
    IReadOnlyList<string> Evidence,
    string ImprovementAction,
    // One or two short sentences from this criterion's most important findings
    // (WritingReportDigest.CriterionSummary); null when it has none.
    string? Summary = null);

/// <summary>
/// One correction as a candidate sees it: <see cref="Severity"/>, the criterion name, the problematic
/// wording, a suggested fix and a plain-English explanation. <see cref="Severity"/> is lowercase
/// critical | major | minor | advisory; advisory is coaching only, carries no score effect and is listed
/// after the scored corrections. For a candidate <see cref="Category"/> is the plain criterion name and
/// <see cref="Location"/>, <see cref="RuleSource"/>, <see cref="ProvenanceTag"/> and
/// <see cref="CandidateBehavior"/> are null and <see cref="Confidence"/> is empty (the keys stay for one
/// release; internal rule data is kept in backend and admin records only).
/// </summary>
public sealed record WritingAssessmentV11ErrorResponse(
    string Id,
    string? Location,
    string? CandidateWording,
    string? Correction,
    string Category,
    string? RuleSource,
    string? WhyItMatters,
    string Severity,
    string Confidence,
    string PrimaryCriterionCode,
    IReadOnlyList<string> SecondaryCriterionCodes,
    int? StartOffset,
    int? EndOffset,
    // Ultimate Final §15.1 — rule provenance (authority layer) and whether
    // the finding is score-bearing for the candidate or coaching-only house
    // style. Resolved from the rule registry at read time.
    string? ProvenanceTag = null,
    string? CandidateBehavior = null,
    // Owner QA report 30 Nov 2026 (Finding B): the row is information the letter leaves out. CandidateWording is then
    // null (only the candidate's own text is ever quoted) and Correction is the sentence to add.
    bool MissingFromLetter = false);

public sealed record WritingAssessmentV11FactResponse(
    string FactText,
    string SourceReference,
    string Classification,
    string CandidateStatus,
    string? CandidateExcerpt,
    string? Explanation);

public sealed record WritingAssessmentV11ModelAnswerResponse(
    string Status,
    string? ModelAnswerText,
    string? CorrectedCandidateLetter,
    IReadOnlyList<string> WhyThisWorks,
    IReadOnlyList<string> GroundedFactReferences,
    bool IsCandidateVisible);

/// <summary>
/// The candidate report. <see cref="RulePackVersion"/>, <see cref="ModelVersion"/> and
/// <see cref="CalibrationSetVersion"/> are empty, <see cref="BlockingCodes"/> is empty and
/// <see cref="ConfidenceRange"/> is null for a candidate (the keys stay for one release), and
/// <see cref="LetterType"/> is the display name (for example "Routine referral"), never an LT-xx code.
/// <see cref="TopPriorities"/> are plain label-free sentences; there may be fewer than three, or none.
/// </summary>
public sealed record WritingAssessmentV11ReportResponse(
    string Id,
    string SubmissionId,
    string Status,
    string Profession,
    string LetterType,
    string RulePackVersion,
    string ModelVersion,
    string CalibrationSetVersion,
    int? EstimatedPracticeScore,
    string ScoreLabel,
    string? GradeBand,
    string? ScoreRange,
    string? ConfidenceLabel,
    string? ConfidenceRange,
    bool CandidateNumericScoreEnabled,
    bool CandidateReportVisible,
    IReadOnlyList<string> BlockingCodes,
    IReadOnlyList<string> TopPriorities,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> StudyPlan,
    IReadOnlyList<WritingAssessmentV11CriterionResponse> Criteria,
    IReadOnlyList<WritingAssessmentV11ErrorResponse> Errors,
    IReadOnlyList<WritingAssessmentV11FactResponse> Facts,
    WritingAssessmentV11ModelAnswerResponse? ModelAnswer);

// ─────────────────────────────────────────────────────────────────────────────
// Drafts V2
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// <see cref="ExpectedVersion"/>: 0 = create-only, n = compare-and-set (409
/// <c>draft_version_conflict</c> on a mismatch), null = legacy unconditional
/// write. Timers are seconds left at this save (pause-while-away).
/// </summary>
public sealed record WritingDraftV2UpsertRequest(
    [property: Required(AllowEmptyStrings = true)] string Content,
    [property: Range(0, 5000)] int WordCount,
    [property: Range(0, 7200)] int TimeSpentSeconds,
    int? ExpectedVersion = null,
    [property: StringLength(16)] string? Phase = null,
    int? ReadingSecondsRemaining = null,
    int? WritingSecondsRemaining = null);

public sealed record WritingDraftV2Response(
    string UserId,
    Guid ScenarioId,
    string Mode,
    string Content,
    int WordCount,
    int TimeSpentSeconds,
    DateTimeOffset LastSavedAt,
    Guid DraftId,
    int Version,
    string Status,
    Guid? SubmissionId,
    string? SubmissionStatus,
    string? Phase,
    int? ReadingSecondsRemaining,
    int? WritingSecondsRemaining,
    DateTimeOffset? AttemptStartedAt);

// ─────────────────────────────────────────────────────────────────────────────
// My work (Post Submissions) — lib/writing/types.ts WritingMyWork*
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Kind: resume | wait | retry | open_result | view_letter.</summary>
public sealed record WritingMyWorkActionResponse(string Kind, string Href);

public sealed record WritingMyWorkItemResponse(
    string Key,
    string Kind,
    string State,
    string RawStatus,
    Guid ScenarioId,
    string Title,
    string? LetterType,
    string Mode,
    bool IsRevision,
    bool IsFreeSample,
    Guid? DraftId,
    Guid? SubmissionId,
    int WordCount,
    string? Phase,
    int? ReadingSecondsRemaining,
    int? WritingSecondsRemaining,
    DateTimeOffset LastActivityAt,
    bool CanRetry,
    bool AutoRetrying,
    IReadOnlyList<WritingMyWorkActionResponse> Actions,
    // Release window: processing | held | released for a submission row, null for a draft.
    // ReleaseAt is null for allowlisted accounts and failed rows.
    string? ReleaseState = null,
    DateTimeOffset? ReleaseAt = null,
    // How the letter reached the grader: editor | paper-ocr | voice-draft (null for a draft). "paper-ocr" is the
    // Paper-Based format; the list shows a Paper-Based label from it.
    string? InputSource = null);

public sealed record WritingMyWorkResponse(
    IReadOnlyList<WritingMyWorkItemResponse> Items,
    bool HasMore,
    // One server clock for the whole list, so every row's countdown is anchored to it.
    DateTimeOffset? ServerNow = null);

// ─────────────────────────────────────────────────────────────────────────────
// Case-note highlights (persist per user + scenario across attempts)
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingHighlightsUpsertRequest(
    [property: Required, StringLength(200_000)] string HighlightsJson);

public sealed record WritingHighlightsResponse(string HighlightsJson);

/// <summary>
/// Read-only Case Notes view for the results page + tutor marking surface: the
/// stimulus PDF download path plus the learner's highlight snapshot for the
/// submission. <see cref="StimulusPdfDownloadPath"/> is null when no PDF is attached.
/// </summary>
public sealed record WritingCaseNotesResponse(
    string? StimulusPdfDownloadPath,
    string CaseNoteHighlightsJson);

// ─────────────────────────────────────────────────────────────────────────────
// Scenarios
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingScenarioStructuredSentenceResponse(
    int Index,
    string Text,
    string Relevance);

public sealed record WritingScenarioResponse(
    Guid Id,
    string Title,
    string LetterType,
    string Profession,
    string? SubDiscipline,
    IReadOnlyList<string> Topics,
    int Difficulty,
    IReadOnlyList<WritingScenarioStructuredSentenceResponse> CaseNotesStructured,
    bool IsDiagnostic,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? StimulusPdfMediaAssetId = null,
    string? StimulusPdfDownloadPath = null,
    // Candidate-facing task-screen fields (Writing Addendum Rev8 §16).
    // Internal marking aids (ExpectedPurpose/ExpectedAction) never ship here.
    string? TaskPromptMarkdown = null,
    IReadOnlyList<string>? FixedInstructions = null,
    int? ReadingTimeSeconds = null,
    int? WritingTimeSeconds = null,
    int? WordGuideMin = null,
    int? WordGuideMax = null,
    string? WriterRole = null,
    string? TodayDate = null);

public sealed record WritingScenarioListResponse(
    IReadOnlyList<WritingScenarioResponse> Items,
    int Total);

public sealed record WritingScenarioUpsertRequest(
    [property: Required, StringLength(200)] string Title,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession,
    [property: StringLength(64)] string? SubDiscipline,
    IReadOnlyList<string>? Topics,
    [property: Range(1, 5)] int Difficulty,
    IReadOnlyList<WritingScenarioStructuredSentenceResponse>? CaseNotesStructured,
    bool? IsDiagnostic,
    [property: StringLength(16)] string? Status);

public sealed record WritingScenarioGenerateRequest(
    [property: Required, StringLength(32)] string Profession,
    [property: Required, StringLength(8)] string LetterType,
    [property: Range(1, 5)] int Difficulty,
    [property: StringLength(500)] string? Topic,
    [property: StringLength(500)] string? Instructions);

// ─────────────────────────────────────────────────────────────────────────────
// Drills
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingDrillResponse(
    Guid Id,
    string DrillType,
    string InputVariant,
    string TargetSubSkill,
    string? TargetCanonRuleId,
    IReadOnlyList<string> AppliesToProfessions,
    IReadOnlyList<string> AppliesToLetterTypes,
    int Difficulty,
    string PromptMarkdown,
    string? ExpectedAnswer,
    IReadOnlyList<string>? Alternatives,
    IReadOnlyList<string>? Options,
    string GradingMethod,
    string Status);

public sealed record WritingDrillListResponse(
    IReadOnlyList<WritingDrillResponse> Items,
    int Total);

public sealed record WritingDrillAttemptRequestV2(
    [property: Required] Guid DrillId,
    [property: Required, StringLength(4000)] string ResponseText,
    int? SelectedOptionIndex,
    IReadOnlyList<string>? OrderedItems);

public sealed record WritingDrillAttemptResultResponse(
    Guid DrillId,
    bool IsCorrect,
    string FeedbackText,
    string? CitedRuleId,
    DateTimeOffset NextDueAt,
    double EaseFactor);

public sealed record WritingDrillUpsertRequest(
    [property: Required, StringLength(64)] string DrillType,
    [property: Required, StringLength(8)] string InputVariant,
    [property: Required, StringLength(4)] string TargetSubSkill,
    [property: StringLength(8)] string? TargetCanonRuleId,
    IReadOnlyList<string>? AppliesToProfessions,
    IReadOnlyList<string>? AppliesToLetterTypes,
    [property: Range(1, 5)] int Difficulty,
    [property: Required] string PromptMarkdown,
    string? ExpectedAnswer,
    IReadOnlyList<string>? Alternatives,
    IReadOnlyList<string>? Options,
    [property: Required, StringLength(16)] string GradingMethod,
    [property: StringLength(16)] string? Status);

// ─────────────────────────────────────────────────────────────────────────────
// Case-note drills
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingCaseNoteDrillSentenceResponseV2(
    int Index,
    string Text,
    string? Relevance);

public sealed record WritingCaseNoteDrillResponseV2(
    Guid Id,
    string Format,
    Guid? ScenarioId,
    string Profession,
    string PromptMarkdown,
    IReadOnlyList<WritingCaseNoteDrillSentenceResponseV2> Sentences,
    IReadOnlyList<string>? Options,
    string Status);

public sealed record WritingCaseNoteDrillListResponseV2(
    IReadOnlyList<WritingCaseNoteDrillResponseV2> Items,
    int Total);

public sealed record WritingCaseNoteDrillAttemptRequestV2(
    [property: Required] IReadOnlyList<int> SelectedIndices);

public sealed record WritingCaseNoteDrillSentenceVerdictResponse(
    int Index,
    string? LearnerLabel,
    string CorrectLabel,
    string Verdict);

public sealed record WritingCaseNoteDrillAttemptResultResponseV2(
    Guid DrillId,
    int ScorePercent,
    IReadOnlyList<WritingCaseNoteDrillSentenceVerdictResponse> PerSentence);

// ─────────────────────────────────────────────────────────────────────────────
// Lessons V2
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingLessonQuizQuestionResponseV2(
    string Id,
    string Question,
    IReadOnlyList<string> Options,
    int CorrectIndex,
    string Explanation);

public sealed record WritingLessonResponseV2(
    Guid Id,
    string SubSkill,
    int OrderInCourse,
    string Title,
    string BodyMarkdown,
    string? VideoUrl,
    int EstimatedMinutes,
    IReadOnlyList<WritingLessonQuizQuestionResponseV2> QuizQuestions,
    string Status);

public sealed record WritingLessonCompletionResponseV2(
    Guid LessonId,
    DateTimeOffset CompletedAt,
    int QuizScore,
    int QuizAttempts);

public sealed record WritingLessonListResponseV2(
    IReadOnlyList<WritingLessonResponseV2> Items,
    IReadOnlyList<WritingLessonCompletionResponseV2> Completions);

public sealed record WritingLessonCompleteRequestV2(
    [property: Range(0, 5)] int QuizScore,
    IReadOnlyList<int>? QuizAnswers);

public sealed record WritingLessonUpsertRequest(
    [property: Required, StringLength(4)] string SubSkill,
    [property: Range(0, 999)] int OrderInCourse,
    [property: Required, StringLength(200)] string Title,
    [property: Required] string BodyMarkdown,
    [property: StringLength(500)] string? VideoUrl,
    [property: Range(1, 60)] int EstimatedMinutes,
    IReadOnlyList<WritingLessonQuizQuestionResponseV2>? QuizQuestions,
    [property: StringLength(16)] string? Status);

// ─────────────────────────────────────────────────────────────────────────────
// Mocks
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingMockResponse(
    Guid Id,
    Guid ScenarioId,
    string Title,
    string Status);

public sealed record WritingMockListResponse(
    IReadOnlyList<WritingMockResponse> Items);

public sealed record WritingMockStartRequest([property: Required] Guid MockId, bool IsPractice = false);

public sealed record WritingMockSessionResponse(
    Guid Id,
    Guid MockId,
    Guid ScenarioId,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? ReadingPhaseEndedAt,
    DateTimeOffset? SubmittedAt,
    Guid? SubmissionId,
    int ReadingSecondsRemaining,
    int WritingSecondsRemaining,
    bool IsPractice);

public sealed record WritingMockSubmitRequest(
    // An empty letter is a valid timer-expiry submission, exactly as on the practice surface.
    [property: Required(AllowEmptyStrings = true)] string LetterContent,
    [property: Range(0, 5000)] int WordCount,
    [property: Range(0, 7200)] int TimeSpentSeconds,
    [property: StringLength(32)] string? SubmitTrigger = null);

public sealed record WritingMockResultsResponse(
    WritingMockSessionResponse Session,
    // Null while a mock submission has no AI grade yet (e.g. grading failed
    // and awaits retry). Under the W8 Mock policy mock Writing IS AI-graded
    // for instant band feedback, alongside human examiner marking.
    WritingGradeResponseV2? Grade,
    // "graded" once a result exists; "awaiting_review" while neither an AI
    // grade nor a human mark is available yet.
    string Status = "graded",
    // Release window (the same rule as a practice submission): processing | held | released.
    // Grade is null while the result is held. ReleaseAt is null for allowlisted accounts.
    string ReleaseState = "released",
    DateTimeOffset? ReleaseAt = null,
    DateTimeOffset? ServerNow = null);

// ─────────────────────────────────────────────────────────────────────────────
// Coach (Haiku 4.5 hints)
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingCoachHintRequest(
    [property: Required] string SessionId,
    [property: Required] Guid ScenarioId,
    [property: Required] string LetterContent,
    [property: Range(0, 5000)] int WordCount,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession);

public sealed record WritingCoachHintResponse(
    string Id,
    string SessionId,
    string Category,
    string Text,
    string? RuleId,
    int? CharStart,
    int? CharEnd,
    DateTimeOffset CreatedAt,
    bool Dismissed);

public sealed record WritingCoachHintsResponse(IReadOnlyList<WritingCoachHintResponse> Hints);

public sealed record WritingCoachGuidedRequest(
    [property: Required] string SessionId,
    [property: Required] Guid ScenarioId,
    [property: Required] string LetterContent,
    [property: Range(0, 5000)] int WordCount,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession);

public sealed record WritingCoachGuidedStep(int Order, string Instruction);

public sealed record WritingCoachGuidedResponse(
    bool Available,
    IReadOnlyList<WritingCoachGuidedStep> Steps);

public sealed record WritingCoachCompareRequest(
    [property: Required] string SessionId,
    [property: Required] Guid ScenarioId,
    [property: Required] string VersionA,
    [property: Required] string VersionB,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession);

public sealed record WritingCoachCompareResponse(
    bool Available,
    string StrongerVersion,
    IReadOnlyList<string> Reasons);

// ─────────────────────────────────────────────────────────────────────────────
// Stats & readiness
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingReadinessSubScoresResponse(
    int MockAverage,
    int Trajectory,
    int CanonCleanRate,
    int TimeMgmt,
    int TypeConsistency);

public sealed record WritingReadinessResponseV2(
    string Date,
    int Score,
    WritingReadinessSubScoresResponse SubScores,
    string? PredictedBand,
    int? DeltaVsLastWeek,
    DateTimeOffset ComputedAt);

public sealed record WritingBandHistoryPointResponse(
    Guid SubmissionId,
    string Date,
    int RawTotal,
    int EstimatedBand,
    string LetterType,
    bool IsRevision);

public sealed record WritingCriteriaScoresResponse(
    double C1,
    double C2,
    double C3,
    double C4,
    double C5,
    double C6);

public sealed record WritingStatsDashboardResponse(
    string? LatestBand,
    int? LatestRawTotal,
    int TrendDeltaLastFive,
    string TargetBand,
    int? DaysToExam,
    int StreakDays,
    string? TopWeaknessCriterion,
    string? TopWeaknessLabel,
    WritingReadinessResponseV2? Readiness);

public sealed record WritingStatsBandsResponse(
    IReadOnlyList<WritingBandHistoryPointResponse> History,
    int? TargetBand);

public sealed record WritingStatsCriteriaResponse(
    WritingCriteriaScoresResponse Current,
    WritingCriteriaScoresResponse Target);

public sealed record WritingStatsLetterTypeRowResponse(
    string LetterType,
    int Attempts,
    double AverageBand);

public sealed record WritingStatsLetterTypesResponse(IReadOnlyList<WritingStatsLetterTypeRowResponse> Rows);

public sealed record WritingStatsCanonRuleStatResponse(
    string RuleId,
    string RuleText,
    int Count,
    int TrendLast30Days);

public sealed record WritingStatsCanonResponse(IReadOnlyList<WritingStatsCanonRuleStatResponse> TopViolations);

public sealed record WritingStatsTimeBucketResponse(string BucketLabel, int Count);

public sealed record WritingStatsTimeResponse(
    int AverageCompletionSeconds,
    int PercentCompletedWithin40Min,
    IReadOnlyList<WritingStatsTimeBucketResponse> Distribution);

public sealed record WritingStatsSkillsResponse(IReadOnlyDictionary<string, double> Mastery);

public sealed record WritingStatsCalendarDayResponse(string Date, int Count);

public sealed record WritingStatsCalendarResponse(IReadOnlyList<WritingStatsCalendarDayResponse> Days);

public sealed record WritingStatsExportResponse(string Url);

// ─────────────────────────────────────────────────────────────────────────────
// Canon library
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingCanonRuleResponseV2(
    string Id,
    string Category,
    IReadOnlyList<string> AppliesToLetterTypes,
    IReadOnlyList<string> AppliesToProfessions,
    string Severity,
    string RuleText,
    IReadOnlyList<string> CorrectExamples,
    IReadOnlyList<string> IncorrectExamples,
    string DetectionType,
    string? LessonId,
    string Version,
    bool Active);

public sealed record WritingCanonRuleListResponseV2(IReadOnlyList<WritingCanonRuleResponseV2> Items);

public sealed record WritingCanonViolationResponse(
    Guid Id,
    Guid SubmissionId,
    string RuleId,
    string RuleText,
    string Severity,
    string Snippet,
    int LineNumber,
    int CharStart,
    int CharEnd,
    string? SuggestedFix,
    bool Disputed,
    string? DisputeResolution);

public sealed record WritingCanonViolationListResponse(IReadOnlyList<WritingCanonViolationResponse> Items);

public sealed record WritingCanonRuleUpsertRequest(
    [property: Required, StringLength(64)] string Id,
    [property: Required, StringLength(64)] string Category,
    IReadOnlyList<string>? AppliesToLetterTypes,
    IReadOnlyList<string>? AppliesToProfessions,
    [property: Required, StringLength(16)] string Severity,
    [property: Required] string RuleText,
    IReadOnlyList<string>? CorrectExamples,
    IReadOnlyList<string>? IncorrectExamples,
    [property: Required, StringLength(16)] string DetectionType,
    string? DetectionConfigJson,
    string? LessonId,
    [property: StringLength(32)] string? Version,
    bool? Active);

public sealed record WritingCanonRuleTestRequest(
    [property: Required] string Letter,
    [property: StringLength(8)] string? LetterType,
    [property: StringLength(32)] string? Profession);

public sealed record WritingCanonRuleTestResponse(
    string RuleId,
    bool Triggered,
    IReadOnlyList<WritingCanonViolationResponse> Violations);

// ─────────────────────────────────────────────────────────────────────────────
// Mistakes
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingCommonMistakeResponse(
    Guid Id,
    string Category,
    string Summary,
    string ExampleWrong,
    string ExampleRight,
    string? CanonRuleId,
    string? RelatedSubSkill);

public sealed record WritingCommonMistakeListResponse(IReadOnlyList<WritingCommonMistakeResponse> Items);

public sealed record WritingLearnerMistakeStatResponse(
    Guid MistakeId,
    int OccurrenceCount,
    DateTimeOffset LastOccurredAt);

public sealed record WritingLearnerMistakeRowResponse(
    Guid Id,
    string Category,
    string Summary,
    string ExampleWrong,
    string ExampleRight,
    string? CanonRuleId,
    string? RelatedSubSkill,
    WritingLearnerMistakeStatResponse Stat);

public sealed record WritingLearnerMistakeListResponse(IReadOnlyList<WritingLearnerMistakeRowResponse> Items);

public sealed record WritingMistakeUpsertRequest(
    [property: Required, StringLength(64)] string Category,
    [property: Required, StringLength(500)] string Summary,
    [property: Required] string ExampleWrong,
    [property: Required] string ExampleRight,
    [property: StringLength(8)] string? CanonRuleId,
    [property: StringLength(4)] string? RelatedSubSkill);

// ─────────────────────────────────────────────────────────────────────────────
// Tutor review (learner-facing)
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingTutorReviewResponse(
    Guid Id,
    Guid SubmissionId,
    string TutorId,
    string? TutorDisplayName,
    string Status,
    string? FreeTextFeedback,
    IReadOnlyDictionary<string, string>? PerCriterionComments,
    IReadOnlyDictionary<string, double>? ScoreOverride,
    DateTimeOffset? SubmittedAt);

public sealed record WritingTutorReviewRequestPayload(
    [property: StringLength(16)] string? Priority);

// ─────────────────────────────────────────────────────────────────────────────
// Tutor portal
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingTutorQueueItemResponse(
    Guid SubmissionId,
    string UserId,
    string Profession,
    string LetterType,
    int WordCount,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ClaimedAt,
    string? ClaimedByTutorId,
    string Status,
    string? ReviewReason = null);

public sealed record WritingTutorQueueResponse(IReadOnlyList<WritingTutorQueueItemResponse> Items);

public sealed record WritingTutorReviewSubmitRequest(
    [property: Required] Guid SubmissionId,
    [property: StringLength(4000)] string? FreeTextFeedback,
    IReadOnlyDictionary<string, string>? PerCriterionComments,
    IReadOnlyDictionary<string, double>? ScoreOverride);

public sealed record WritingTutorReviewDetailResponse(
    WritingSubmissionResponse Submission,
    WritingGradeResponseV2? Grade);

public sealed record WritingTutorCalibrationResponse(
    string TutorId,
    double AgreementCoefficient,
    bool RequiresRecalibration,
    DateTimeOffset? LastCalibratedAt);

// ─────────────────────────────────────────────────────────────────────────────
// OCR
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingOcrJobResponse(
    Guid Id,
    Guid? SubmissionId,
    string Status,
    string? Provider,
    int? ConfidenceScore,
    string? ExtractedText,
    IReadOnlyList<string> ImageUrls,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

// ─────────────────────────────────────────────────────────────────────────────
// Showcase
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingShowcasePostResponse(
    Guid Id,
    Guid SubmissionId,
    string AnonymizedLetterContent,
    string Profession,
    string LetterType,
    string Status,
    DateTimeOffset PublishedAt,
    int ReactionCount);

public sealed record WritingShowcaseListResponse(
    IReadOnlyList<WritingShowcasePostResponse> Items,
    int Total);

// ─────────────────────────────────────────────────────────────────────────────
// Tools (rewrite / paraphrase / ask / outline)
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingRewriteRequest(
    [property: Required] string Text,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession,
    bool? PreserveFacts);

public sealed record WritingDiffSegmentResponse(string Kind, string Text);

public sealed record WritingRewriteResultResponse(
    string OriginalText,
    string RewrittenText,
    IReadOnlyList<WritingDiffSegmentResponse> Diff);

public sealed record WritingParaphraseRequest(
    [property: Required] string Text,
    [property: StringLength(16)] string? Formality);

public sealed record WritingParaphraseAlternativeResponse(string Formality, string Text);

public sealed record WritingParaphraseResultResponse(
    string OriginalText,
    IReadOnlyList<WritingParaphraseAlternativeResponse> Alternatives);

public sealed record WritingAskRequest(
    [property: StringLength(64)] string? ThreadId,
    [property: Required] string LetterContent,
    [property: Required] Guid ScenarioId,
    [property: Required, StringLength(2000)] string Question);

public sealed record WritingAskMessageResponse(
    string Role,
    string Content,
    DateTimeOffset CreatedAt);

public sealed record WritingAskTurnResponse(
    string ThreadId,
    WritingAskMessageResponse Reply);

public sealed record WritingOutlineRequest(
    [property: Required] Guid ScenarioId,
    [property: Required, StringLength(8)] string LetterType,
    [property: Required, StringLength(32)] string Profession);

public sealed record WritingOutlineParagraphResponse(
    int Paragraph,
    string Purpose,
    IReadOnlyList<string> SuggestedSentences);

public sealed record WritingOutlineResultResponse(
    Guid ScenarioId,
    IReadOnlyList<WritingOutlineParagraphResponse> Outline);

// ─────────────────────────────────────────────────────────────────────────────
// Admin content audit
// ─────────────────────────────────────────────────────────────────────────────

public sealed record WritingContentAuditEntryResponse(
    Guid Id,
    string EntityType,
    string EntityId,
    string Action,
    string ActorUserId,
    string? Note,
    DateTimeOffset OccurredAt);

public sealed record WritingContentAuditListResponse(IReadOnlyList<WritingContentAuditEntryResponse> Items);
