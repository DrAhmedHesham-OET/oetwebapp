namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Reading tunables (backlog RD-02..RD-09). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaReading = "Reading";
    private const string AreaReadingPromptCache = "AI prompt cache";

    // ---- RD-02 Reading reasoning worker cadence (read every loop iteration: live) ----
    public static readonly Tunable<int> ReadingReasoningBusyMinutes = Int(
        "reading.reasoning_busy_minutes", AreaReading, "Reasoning worker: wait after a productive pass",
        "How long the Source Evidence worker waits before its next pass when the last pass generated or refreshed explanations.",
        2, 1, 1440, "minutes");

    public static readonly Tunable<int> ReadingReasoningIdleMinutes = Int(
        "reading.reasoning_idle_minutes", AreaReading, "Reasoning worker: wait when nothing to do",
        "How long the worker waits before checking again when every question is already covered.",
        45, 1, 1440, "minutes");

    public static readonly Tunable<int> ReadingReasoningFailureMinutes = Int(
        "reading.reasoning_failure_minutes", AreaReading, "Reasoning worker: wait after a failed pass",
        "How long the worker waits after a pass that produced only provider failures (a spent subscription window, a refused model).",
        20, 1, 1440, "minutes");

    // ---- RD-03 Reading reasoning attempts / retry / thresholds ----
    public static readonly Tunable<int> ReadingReasoningMaxAttempts = Int(
        "reading.reasoning_max_attempts", AreaReading, "Reasoning attempts per question",
        "Generation attempts per question version before it stays flagged for an administrator.",
        3, 1, 20, "attempts");

    public static readonly Tunable<int> ReadingReasoningRetryHours = Int(
        "reading.reasoning_retry_hours", AreaReading, "Reasoning retry wait (content reason)",
        "A question held for a content reason is tried again no sooner than this.",
        6, 1, 720, "hours");

    public static readonly Tunable<int> ReadingReasoningTransientRetryMinutes = Int(
        "reading.reasoning_transient_retry_minutes", AreaReading, "Reasoning retry wait (provider outage)",
        "An outage says nothing about the question, so it is tried again after this long.",
        20, 1, 1440, "minutes");

    public static readonly Tunable<int> ReadingReasoningMaxConsecutiveFailures = Int(
        "reading.reasoning_max_consecutive_failures", AreaReading, "Reasoning failures before a pass stops",
        "Provider failures in a row after which one pass stops instead of failing every remaining question.",
        8, 1, 100, "failures");

    public static readonly Tunable<int> ReadingReasoningMinSourceWords = Int(
        "reading.reasoning_min_source_words", AreaReading, "Minimum paper text for quotations",
        "Below this many words the extracted paper text cannot support quotations, so the question is held instead of generated.",
        120, 20, 2000, "words");

    public static readonly Tunable<int> ReadingReasoningMaxSourceChars = Int(
        "reading.reasoning_max_source_chars", AreaReading, "Paper text sent to the model",
        "Maximum characters of the paper's own text included in a reasoning prompt.",
        60000, 5000, 400000, "characters");

    public static readonly Tunable<int> ReadingReasoningAccountCeilingPercent = Int(
        "reading.reasoning_account_ceiling_percent", AreaReading, "Reasoning backfill: pause an account at this usage",
        "The Source Evidence backfill stops using a Claude Max account once its 5-hour or weekly usage reaches this percentage (estimate set on AI Pipelines), so Writing and Speaking grading keep headroom. A drained or quota-parked account is skipped too. 100 turns the usage guard off.",
        75, 10, 100, "percent");

    // ---- RD-03 Reading reasoning: the account estimates the usage guard measures against ----
    // The sidecar reports its own caps only when it was started with WRITING_CLAUDE_*_TOKEN_CAP. Nothing reads those
    // from the admin panel, so the guard could never fire; these two settings are the admin-owned estimate instead.
    // They measure the WHOLE account (Writing, Speaking and Reading), which is what the subscription window is.
    public static readonly Tunable<int> ReadingReasoningFiveHourTokenEstimate = Int(
        "reading.reasoning_claude_5h_token_estimate", AreaReading, "Claude Max account: 5-hour token estimate",
        "Roughly how many tokens one Claude Max account may use in its rolling 5-hour window. The reasoning backfill leaves the account alone at or above the pause percentage, so Writing and Speaking keep headroom. Measured against the account's real use; 0 = no estimate (the guard cannot fire on the 5-hour window).",
        0, 0, 500_000_000, "tokens");

    public static readonly Tunable<int> ReadingReasoningWeeklyTokenEstimate = Int(
        "reading.reasoning_claude_weekly_token_estimate", AreaReading, "Claude Max account: weekly token estimate",
        "Roughly how many tokens one Claude Max account may use in its weekly window. Same guard as the 5-hour estimate. 0 = no estimate.",
        0, 0, 2_000_000_000, "tokens");

    public static readonly Tunable<int> ReadingReasoningRereadRetryHours = Int(
        "reading.reasoning_reread_retry_hours", AreaReading, "Scanned paper: read again after a provider error",
        "A scanned PDF whose text read failed because the OCR provider was unavailable is read again after this long. A PDF the OCR did read and could not make usable is not read again until it is replaced.",
        6, 1, 720, "hours");

    // ---- RD-03 Reading reasoning model calls (generation and blind second reading) ----
    public static readonly Tunable<double> ReadingReasoningTemperature = Decimal(
        "reading.reasoning_temperature", AreaReading, "Reasoning generation temperature",
        "Sampling temperature for writing the Source Evidence & Reasoning. Lower is more literal.",
        0.1, 0, 2);

    public static readonly Tunable<int> ReadingReasoningMaxTokens = Int(
        "reading.reasoning_max_tokens", AreaReading, "Reasoning generation reply size (no thinking)",
        "Provider max_tokens request parameter for the reasoning reply when extended thinking is off. A required request parameter, not a quota.",
        3000, 256, 64000, "tokens");

    public static readonly Tunable<int> ReadingReasoningThinkingMaxTokens = Int(
        "reading.reasoning_thinking_max_tokens", AreaReading, "Reasoning generation reply size (with thinking)",
        "Provider max_tokens request parameter when extended thinking is on; thinking tokens count against it, so it needs ample room.",
        32000, 1024, 128000, "tokens");

    public static readonly Tunable<int> ReadingReasoningSupportMaxTokens = Int(
        "reading.reasoning_support_max_tokens", AreaReading, "Second-reading reply size (no thinking)",
        "Provider max_tokens request parameter for the blind multiple-choice confirmation when thinking is off.",
        600, 64, 16000, "tokens");

    public static readonly Tunable<int> ReadingReasoningSupportThinkingMaxTokens = Int(
        "reading.reasoning_support_thinking_max_tokens", AreaReading, "Second-reading reply size (with thinking)",
        "Provider max_tokens request parameter for the blind confirmation when extended thinking is on.",
        8000, 512, 64000, "tokens");

    // ---- RD-03 Reading reasoning: reusing the paper text between questions (owner programme 2026-10-24) ----
    public static readonly Tunable<string> ReadingReasoningPromptLayout = Choice(
        "reading.reasoning_prompt_layout", AreaReadingPromptCache, "Reasoning: where the question goes in the prompt",
        "question_first (default): every prompt starts with the question and its approved answer, then the guidance, then the paper's exam text, exactly as today. The exam text (up to the size set in 'Paper text sent to the model') follows a different start for every question, so a provider that remembers the unchanged start of a request can never reuse it. shared_first: the prompt starts with the fixed opening instructions and the paper's exam text, which are identical for every question of one part, and the question, its approved answer and the guidance follow them; the reply format and the rules stay at the end. A provider that remembers the unchanged start of a request can then reuse the exam text across the questions of a part (best together with 'Reasoning: which Max account takes a question' set to part). The facts, the rules, the checks on the reply and who answers are unchanged; only the opening line that points to the exam text says 'supplied below, before the question' instead of 'supplied at the end'. Explanations already stored are not rewritten, and switching regenerates nothing. After switching to shared_first, let the batch write a few new explanations, read three of them against the stored explanations of the same questions, then look for cached tokens on reading.explanation.v1 on the Cache tab in AI Pipelines. Switching back restores the old layout within about 20 seconds; a call already in progress finishes the way it started. It changes the request only, never the model, the effort or a limit.",
        "question_first", ["question_first", "shared_first"]);

    /// <summary>True when the owner has moved the paper's exam text in front of the question in the reasoning prompt.</summary>
    public static bool ReadingReasoningPromptSharedFirst
        => string.Equals(ReadingReasoningPromptLayout.Value, "shared_first", StringComparison.OrdinalIgnoreCase);

    public static readonly Tunable<string> ReadingReasoningAccountPin = Choice(
        "reading.reasoning_account_pin", AreaReadingPromptCache, "Reasoning: which Max account takes a question",
        "question (default): the batch shares the questions of a paper between the Claude Max accounts by a stable hash of the question, so every part is split across both accounts. part: every question of one part of a paper goes to the same account (the parts of a paper are shared between the accounts, and a different paper tends to start on a different account), so an account that remembers the unchanged start of a request can reuse that part's exam text for the next question. Inside one paper the work is then shared less evenly (Part A has the most questions); over many papers it evens out. An account that an admin drained, that a real quota error parked or that reached the usage ceiling ('Reasoning backfill: pause an account at this usage') is skipped exactly as before: the part simply goes to an account that is left. It changes only which account answers, never the model, the effort, a limit or the saved order on AI Pipelines. It applies to the next question within about 20 seconds; a call already in progress finishes where it started.",
        "question", ["question", "part"]);

    /// <summary>True when the owner has pinned each part of a paper to one Max account.</summary>
    public static bool ReadingReasoningAccountPinByPart
        => string.Equals(ReadingReasoningAccountPin.Value, "part", StringComparison.OrdinalIgnoreCase);

    // ---- RD-04 authored-variant re-mark ----
    public static readonly Tunable<bool> ReadingAuthoredVariantRemarkEnabled = Bool(
        "reading.authored_variant_remark_enabled", AreaReading, "Re-mark attempts for authored alternatives",
        "Once after each start, re-marks submitted Reading attempts that lost a mark for an answer equal to an authored accepted answer. Audited, idempotent, skips hand-overridden scores. Built-in default OFF (owner hold, 10 Dec 2026: no automatic historical re-marking while the Reading Part A corrections are pending); turn it on here only on the owner's written say-so.",
        false, configKey: "Reading:AuthoredVariantRemark:Enabled");

    // ---- RD-04b guarded apply of reviewed Reading corrections (owner decisions of 10 Dec 2026, R1 / gate G4) ----
    public static readonly Tunable<bool> ReadingGuardedApplyEnabled = Bool(
        "reading.guarded_apply_enabled", AreaReading, "Allow the guarded apply of reviewed Reading corrections",
        "OFF (default): the guarded apply (POST /v1/admin/reading/correction-apply) only previews. Turn it on only after the owner's SEPARATE WRITTEN G4 approval, and also enter that approval's reference in 'Written approval reference'. Even then each run needs the typed confirmation, the plan hash of a fresh preview and an unchanged state of every guarded question; a rollback never needs this switch.",
        false);

    public static readonly Tunable<string> ReadingGuardedApplyApprovalRef = Text(
        "reading.guarded_apply_approval_ref", AreaReading, "Written approval reference for the guarded apply",
        "Blank (default) = no approval recorded, so no production apply can run. Enter the reference of the owner's written G4 approval here; a run must quote the same reference.",
        "");

    // ---- RD-05 extraction call ----
    public static readonly Tunable<double> ReadingExtractionTemperature = Decimal(
        "reading.extraction_temperature", AreaReading, "Paper extraction temperature",
        "Sampling temperature for the admin AI draft that extracts a Reading paper's structure.",
        0.1, 0, 2);

    public static readonly Tunable<int> ReadingExtractionMaxTokens = Int(
        "reading.extraction_max_tokens", AreaReading, "Paper extraction reply size",
        "Provider max_tokens request parameter for the paper extraction draft.",
        8000, 512, 64000, "tokens");

    // ---- RD-06 Q&A / explanation calls ----
    public static readonly Tunable<double> ReadingExplanationTemperature = Decimal(
        "reading.explanation_temperature", AreaReading, "Grounded explanation temperature",
        "Sampling temperature for the grounded Reading explanation call.",
        0.2, 0, 2);

    public static readonly Tunable<int> ReadingExplanationCacheDays = Int(
        "reading.explanation_cache_days", AreaReading, "Explanation result cache",
        "How long a generated grounded explanation is reused before it is generated again.",
        30, 1, 365, "days");

    public static readonly Tunable<double> ReadingQnaTemperature = Decimal(
        "reading.qna_temperature", AreaReading, "Passage Q&A temperature",
        "Sampling temperature for the passage question-and-answer call.",
        0.2, 0, 2);

    public static readonly Tunable<int> ReadingQnaMaxTokens = Int(
        "reading.qna_max_tokens", AreaReading, "Passage Q&A reply size",
        "Provider max_tokens request parameter for a passage Q&A answer.",
        700, 64, 16000, "tokens");

    public static readonly Tunable<int> ReadingQnaSessionTurnCap = Int(
        "reading.qna_session_turn_cap", AreaReading, "Passage Q&A turns per attempt",
        "Questions a learner may ask per submitted attempt and passage. A fairness limit on a free feature, not a token quota.",
        50, 1, 1000, "turns");

    // ---- RD-07 attempt-expire worker (read every loop iteration: live) ----
    public static readonly Tunable<int> ReadingExpireSweepMinutes = Int(
        "reading.expire_sweep_minutes", AreaReading, "Expired-attempt sweep interval",
        "How often abandoned or timer-expired Reading attempts are closed.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> ReadingExpireSweepBatch = Int(
        "reading.expire_sweep_batch", AreaReading, "Expired attempts closed per sweep",
        "Most attempts closed in one sweep.",
        500, 10, 5000, "attempts");

    // ---- RD-08 item-analysis thresholds ----
    public static readonly Tunable<int> ReadingAnalyticsMinSampleSize = Int(
        "reading.analytics_min_sample_size", AreaReading, "Item analysis: minimum answers",
        "Answers per question needed before analytics reports a statistic for it.",
        5, 1, 1000, "answers");

    public static readonly Tunable<double> ReadingAnalyticsTooHardRate = Decimal(
        "reading.analytics_too_hard_rate", AreaReading, "Item analysis: too-hard cut-off",
        "A question whose correct-rate is at or below this is flagged too hard (0 to 1).",
        0.20, 0, 1);

    public static readonly Tunable<double> ReadingAnalyticsTooEasyRate = Decimal(
        "reading.analytics_too_easy_rate", AreaReading, "Item analysis: too-easy cut-off",
        "A question whose correct-rate is at or above this is flagged too easy (0 to 1).",
        0.95, 0, 1);

    public static readonly Tunable<double> ReadingAnalyticsLowDiscrimination = Decimal(
        "reading.analytics_low_discrimination", AreaReading, "Item analysis: low-discrimination cut-off",
        "A discrimination index at or below this is flagged low_discrimination.",
        0.20, -1, 1);

    public static readonly Tunable<double> ReadingAnalyticsGroupFraction = Decimal(
        "reading.analytics_group_fraction", AreaReading, "Item analysis: upper/lower group size",
        "Fraction of ranked attempts used as the upper and the lower group for the discrimination index (classic 27% rule).",
        0.27, 0.05, 0.5);

    // ---- RD-09 attempt limits ----
    public static readonly Tunable<int> ReadingAttemptMaxElapsedMsPerSave = Int(
        "reading.attempt_max_elapsed_ms_per_save", AreaReading, "Largest time-on-question per save",
        "A single autosave may add at most this much time on a question; a larger client value is capped (guards against clock skew and hostile payloads).",
        14400000, 60000, 86400000, "milliseconds");

    public static readonly Tunable<int> ReadingAnnotationsMaxKb = Int(
        "reading.annotations_max_kb", AreaReading, "Highlights and notes size per attempt",
        "Largest highlights and notes payload accepted for one Reading attempt.",
        64, 8, 1024, "KB");
}
