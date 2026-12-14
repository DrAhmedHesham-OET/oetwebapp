namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Writing grading, review, model-answer, cron and paper tunables (backlog WR-01..WR-08, WR-11..WR-13). Every default equals the
/// value the code used before this file existed. WR-09 (15-minute result-release window) and WR-10 (unrestricted accounts) are
/// owner decisions and are deliberately NOT here. Model/provider text values are pins only: the saved AI pipeline order
/// (AiPipelineStages) still decides which route serves a grade, and Claude Max is never switched off by any value here.
/// </summary>
public static partial class Tunables
{
    private const string AreaWriting = "Writing";

    // ---- WR-01: grade chain (WritingGradeChainOptions now reads these) ------------------------------------------------------

    public static readonly Tunable<int> WritingGradeL1AttemptSeconds = Int(
        "writing.grade_l1_attempt_seconds", AreaWriting, "Grade attempt time: Claude Max route",
        "Time one grading attempt may take on the Claude Max subscription route before it is cancelled and the run moves on (legacy fixed plan).",
        420, 20, 1500, "seconds", configKey: "Writing:GradeChain:L1AttemptSeconds");

    public static readonly Tunable<int> WritingGradeL2AttemptSeconds = Int(
        "writing.grade_l2_attempt_seconds", AreaWriting, "Grade attempt time: paid API route",
        "Time the single grading attempt may take on the paid Anthropic API route (legacy fixed plan).",
        150, 20, 1500, "seconds", configKey: "Writing:GradeChain:L2AttemptSeconds");

    public static readonly Tunable<int> WritingGradeL3AttemptSeconds = Int(
        "writing.grade_l3_attempt_seconds", AreaWriting, "Grade attempt time: Codex route",
        "Time one grading attempt may take on the Codex subscription route (legacy fixed plan).",
        420, 20, 1500, "seconds", configKey: "Writing:GradeChain:L3AttemptSeconds");

    public static readonly Tunable<int> WritingGradeChainDeadlineSeconds = Int(
        "writing.grade_chain_deadline_seconds", AreaWriting, "Grade run deadline",
        "Total time one grading run (all routes together) may take before it gives up. Keep it below the 25-minute stale-claim lease (1500 seconds).",
        1200, 60, 1440, "seconds", configKey: "Writing:GradeChain:ChainDeadlineSeconds");

    public static readonly Tunable<int> WritingGradeMaxAutoRetries = Int(
        "writing.grade_max_auto_retries", AreaWriting, "Automatic grade re-queues",
        "How many times a letter is automatically re-queued after a retryable grading failure before it shows as failed. 0 = never re-queue.",
        4, 0, 20, "times", configKey: "Writing:GradeChain:MaxAutoRetries");

    public static readonly Tunable<IReadOnlyList<string>> WritingGradeBackoffMinutes = Csv(
        "writing.grade_backoff_minutes", AreaWriting, "Grade re-queue waits",
        "Whole minutes to wait before automatic re-queue number 1, 2, 3 ... as a comma-separated list. The last value repeats. Example: 2,5,15,30.",
        "2,5,15,30", configKey: "Writing:GradeChain:BackoffMinutes");

    public static readonly Tunable<int> WritingReviewAttempts = Int(
        "writing.review_attempts", AreaWriting, "Reviewer attempts per pass",
        "Attempts per secondary-review pass on a Codex account (a quota or sign-in refusal skips the second attempt).",
        2, 1, 5, "attempts", configKey: "Writing:GradeChain:ReviewAttempts");

    public static readonly Tunable<int> WritingReviewAttemptSeconds = Int(
        "writing.review_attempt_seconds", AreaWriting, "Reviewer attempt time",
        "Time one reviewer attempt may take when the saved reviewer step does not set its own budget.",
        240, 20, 1500, "seconds", configKey: "Writing:GradeChain:ReviewAttemptSeconds");

    public static readonly Tunable<int> WritingReviewDeadlineSeconds = Int(
        "writing.review_deadline_seconds", AreaWriting, "Reviewer pass deadline",
        "Ceiling for ONE secondary-review pass. The time left in the claim lease can only lower it.",
        600, 30, 1500, "seconds", configKey: "Writing:GradeChain:ReviewDeadlineSeconds");

    public static readonly Tunable<int> WritingReviewLeaseMarginSeconds = Int(
        "writing.review_lease_margin_seconds", AreaWriting, "Reviewer lease margin",
        "Safety margin kept clear of the 25-minute stale-claim lease so the recovery sweep never reclaims a live review.",
        90, 0, 600, "seconds", configKey: "Writing:GradeChain:ReviewLeaseMarginSeconds");

    public static readonly Tunable<int> WritingReviewMaxHolds = Int(
        "writing.review_max_holds", AreaWriting, "Reviewer outage holds",
        "How many times a reviewer outage may re-queue (hold) a letter. After that the letter completes on its primary result, flagged for a tutor. 0 = the first failed review already falls back.",
        2, 0, 10, "times", configKey: "Writing:GradeChain:ReviewMaxHolds");

    public static readonly Tunable<int> WritingReviewGiveUpMinutes = Int(
        "writing.review_give_up_minutes", AreaWriting, "Reviewer give-up time",
        "Minutes after submission past which a failed review no longer holds the letter (the 15-minute release window is near).",
        9, 1, 14, "minutes", configKey: "Writing:GradeChain:ReviewGiveUpMinutes");

    public static readonly Tunable<int> WritingPriorityAgingMinutes = Int(
        "writing.priority_aging_minutes", AreaWriting, "Priority lane aging",
        "While a priority-lane letter waits, a standard letter due for at least this long is served in the same class (oldest first). 0 = strict priority. It never makes a letter due earlier.",
        10, 0, 120, "minutes", configKey: "Writing:GradeChain:PriorityAgingMinutes");

    public static readonly Tunable<int> WritingDuplicateSubmitWindowMinutes = Int(
        "writing.duplicate_submit_window_minutes", AreaWriting, "Duplicate submission window",
        "An identical letter (same learner, task and mode) submitted again inside this window is treated as the same grading attempt (double taps, browser retries).",
        10, 1, 120, "minutes");

    // ---- WR-02: reviewer policy numbers (WritingReviewOptions now reads these) -----------------------------------------------

    public static readonly Tunable<int> WritingReviewEnhancedThreshold = Int(
        "writing.review_enhanced_threshold", AreaWriting, "Enhanced verification score",
        "Reported /500 score at or above which the reviewer's enhanced (high-score) verification runs.",
        OetScoring.WritingEnhancedVerificationScaled, 100, 500, "/500", configKey: "Writing:Review:EnhancedThreshold");

    public static readonly Tunable<int> WritingReviewMaxCriterionDelta = Int(
        "writing.review_max_criterion_delta", AreaWriting, "Reviewer criterion move cap",
        "Largest move of one criterion score the reviewer may make in one pass.",
        2, 0, 7, "points", configKey: "Writing:Review:MaxCriterionDeltaPerPass");

    public static readonly Tunable<int> WritingReviewMaxScaledDelta = Int(
        "writing.review_max_scaled_delta", AreaWriting, "Reviewer /500 move cap",
        "Largest move of the /500 estimate in one reviewer pass.",
        60, 0, 500, "/500 points", configKey: "Writing:Review:MaxScaledDeltaPerPass");

    public static readonly Tunable<int> WritingReviewMaxScaledDeltaRawMoves = Int(
        "writing.review_max_scaled_delta_raw_moves", AreaWriting, "Reviewer /500 move cap when raw moves",
        "The same cap when the raw total moved by 3 or more.",
        100, 0, 500, "/500 points", configKey: "Writing:Review:MaxScaledDeltaWhenRawMoves");

    public static readonly Tunable<int> WritingReviewScaledPerRawPoint = Int(
        "writing.review_scaled_per_raw_point", AreaWriting, "Corridor slope",
        "Reviewer consistency corridor: /500 points per raw-total point.",
        10, 1, 50, "/500 points", configKey: "Writing:Review:ScaledPerRawPoint");

    public static readonly Tunable<int> WritingReviewCorridorLowerOffset = Int(
        "writing.review_corridor_lower_offset", AreaWriting, "Corridor lower offset",
        "A reviewer-changed /500 score must be at least slope x raw + this offset.",
        20, 0, 300, "/500 points", configKey: "Writing:Review:CorridorLowerOffset");

    public static readonly Tunable<int> WritingReviewCorridorUpperOffset = Int(
        "writing.review_corridor_upper_offset", AreaWriting, "Corridor upper offset",
        "A reviewer-changed /500 score must be at most slope x raw + this offset.",
        100, 0, 500, "/500 points", configKey: "Writing:Review:CorridorUpperOffset");

    public static readonly Tunable<int> WritingReviewCorridorOpenFromRaw = Int(
        "writing.review_corridor_open_from_raw", AreaWriting, "Corridor open from raw",
        "From this raw total upwards the corridor is open above.",
        36, 0, 38, "raw points", configKey: "Writing:Review:CorridorOpenFromRaw");

    public static readonly Tunable<int> WritingReviewEnhanced400MinPurpose = Int(
        "writing.review_enhanced_min_purpose", AreaWriting, "Enhanced check: minimum Purpose",
        "Enhanced (400+) checklist: Purpose must score at least this (0-3).",
        2, 0, 3, "points", configKey: "Writing:Review:Enhanced400MinPurpose");

    public static readonly Tunable<int> WritingReviewEnhanced400MinOther = Int(
        "writing.review_enhanced_min_other", AreaWriting, "Enhanced check: minimum other criteria",
        "Enhanced (400+) checklist: every other criterion must score at least this (0-7).",
        5, 0, 7, "points", configKey: "Writing:Review:Enhanced400MinOther");

    public static readonly Tunable<int> WritingReviewEnhanced400MaxMinorFindings = Int(
        "writing.review_enhanced_max_minor", AreaWriting, "Enhanced check: minor findings",
        "Enhanced (400+) checklist: at most this many surviving scored minor findings.",
        5, 0, 50, "findings", configKey: "Writing:Review:Enhanced400MaxMinorFindings");

    public static readonly Tunable<int> WritingReviewMaxAddedFindings = Int(
        "writing.review_max_added_findings", AreaWriting, "Reviewer added findings",
        "Findings the reviewer may add (false negatives of the primary grade) in one pass.",
        5, 0, 20, "findings", configKey: "Writing:Review:MaxAddedFindings");

    public static readonly Tunable<int> WritingReviewMaxEnhancedRounds = Int(
        "writing.review_max_enhanced_rounds", AreaWriting, "Enhanced rounds",
        "Enhanced passes after which a still-failing 400+ is published as recalibrated and flagged for a tutor.",
        2, 0, 5, "rounds", configKey: "Writing:Review:MaxEnhancedRounds");

    // ---- WR-03: the reviewer call -------------------------------------------------------------------------------------------

    public static readonly Tunable<double> WritingReviewTemperature = Decimal(
        "writing.review_temperature", AreaWriting, "Reviewer temperature",
        "Sampling temperature of the secondary reviewer call.",
        0.1, 0, 1);

    public static readonly Tunable<int> WritingReviewMaxTokens = Int(
        "writing.review_max_tokens", AreaWriting, "Reviewer reply size",
        "Output tokens the reviewer reply may use (a size for the reply, not a usage quota).",
        12000, 1000, 64000, "tokens");

    public static readonly Tunable<string> WritingReviewCodexModelFallback = Text(
        "writing.review_codex_model", AreaWriting, "Reviewer Codex model (fallback)",
        "Model id used for a reviewer Codex step that names no model of its own. The saved reviewer order still wins when it names a model.",
        "gpt-6.1-sol");

    public static readonly Tunable<string> WritingReviewApiModelFallback = Text(
        "writing.review_api_model", AreaWriting, "Reviewer API model (fallback)",
        "Model id used for the reviewer's paid API fallback step when the saved reviewer order names no model.",
        "claude-opus-5-5");

    // ---- WR-04: the evaluation (grade) call ---------------------------------------------------------------------------------

    public static readonly Tunable<double> WritingGradeTemperature = Decimal(
        "writing.grade_temperature", AreaWriting, "Grade temperature",
        "Sampling temperature of the Writing grade call (also the legacy attempt-based grading path).",
        0.2, 0, 1);

    public static readonly Tunable<int> WritingGradeMaxTokens = Int(
        "writing.grade_max_tokens", AreaWriting, "Grade reply size",
        "Output tokens the grade reply may use. The reply (findings, six criteria, scores) must fit or it truncates mid-JSON, so keep it generous. A size for the reply, not a usage quota.",
        16000, 4000, 128000, "tokens");

    public static readonly Tunable<string> WritingGradeModelLabelFallback = Text(
        "writing.grade_model_label", AreaWriting, "Grade model label (fallback)",
        "Model name recorded on a grade when the provider reports no model. Display only.",
        "claude-sonnet-5");

    // ---- WR-05: Model Answer generator and semantic validator pins ---------------------------------------------------------

    public static readonly Tunable<string> WritingModelAnswerProvider = Text(
        "writing.model_answer_provider", AreaWriting, "Model Answer provider",
        "Provider code the Model Answer generator is pinned to. Changing it changes who is paid for Model Answer generation.",
        "anthropic");

    public static readonly Tunable<string> WritingModelAnswerModel = Text(
        "writing.model_answer_model", AreaWriting, "Model Answer model",
        "Model id the Model Answer generator is pinned to.",
        "claude-sonnet-5");

    public static readonly Tunable<string> WritingModelAnswerEffort = Choice(
        "writing.model_answer_effort", AreaWriting, "Model Answer thinking effort",
        "Thinking effort of the Model Answer generator. 'max' once produced no answer because thinking used the whole reply budget: raise the reply size first.",
        "high", ["low", "medium", "high", "xhigh", "max"]);

    public static readonly Tunable<int> WritingModelAnswerMaxTokens = Int(
        "writing.model_answer_max_tokens", AreaWriting, "Model Answer reply size",
        "Output tokens (thinking plus answer) the Model Answer generator may use per call.",
        64000, 4000, 128000, "tokens");

    public static readonly Tunable<double> WritingModelAnswerTemperature = Decimal(
        "writing.model_answer_temperature", AreaWriting, "Model Answer temperature",
        "Sampling temperature of the Model Answer generator.",
        0.1, 0, 1);

    public static readonly Tunable<string> WritingModelAnswerValidatorProvider = Text(
        "writing.model_answer_validator_provider", AreaWriting, "Semantic validator provider",
        "Provider code the Model Answer semantic validator is pinned to.",
        "anthropic");

    public static readonly Tunable<string> WritingModelAnswerValidatorModel = Text(
        "writing.model_answer_validator_model", AreaWriting, "Semantic validator model",
        "Model id the Model Answer semantic validator is pinned to.",
        "claude-sonnet-5");

    public static readonly Tunable<string> WritingModelAnswerValidatorEffort = Choice(
        "writing.model_answer_validator_effort", AreaWriting, "Semantic validator thinking effort",
        "Thinking effort of the Model Answer semantic validator.",
        "high", ["low", "medium", "high", "xhigh", "max"]);

    public static readonly Tunable<int> WritingModelAnswerValidatorMaxTokens = Int(
        "writing.model_answer_validator_max_tokens", AreaWriting, "Semantic validator reply size",
        "Output tokens (thinking plus verdict) the semantic validator may use per call.",
        16000, 2000, 128000, "tokens");

    public static readonly Tunable<double> WritingModelAnswerValidatorTemperature = Decimal(
        "writing.model_answer_validator_temperature", AreaWriting, "Semantic validator temperature",
        "Sampling temperature of the Model Answer semantic validator (0 = most deterministic).",
        0, 0, 1);

    // ---- WR-06 / WR-07: temperatures of the Writing V2 AI calls and the other Writing AI calls -------------------------------
    // (The prompt-template registry holds model and size metadata that no call site reads, so only the temperature each call
    // site really sends is exposed.)

    public static readonly Tunable<double> WritingRewriteTemperature = Decimal(
        "writing.rewrite_temperature", AreaWriting, "Rewrite temperature",
        "Sampling temperature of the letter rewrite tool.", 0.7, 0, 1);

    public static readonly Tunable<double> WritingParaphraseTemperature = Decimal(
        "writing.paraphrase_temperature", AreaWriting, "Paraphrase temperature",
        "Sampling temperature of the paraphrase tool.", 0.7, 0, 1);

    public static readonly Tunable<double> WritingAskTemperature = Decimal(
        "writing.ask_temperature", AreaWriting, "Ask-the-tutor temperature",
        "Sampling temperature of the Writing ask tool.", 0.2, 0, 1);

    public static readonly Tunable<double> WritingOutlineTemperature = Decimal(
        "writing.outline_temperature", AreaWriting, "Outline temperature",
        "Sampling temperature of the outline tool.", 0.2, 0, 1);

    public static readonly Tunable<double> WritingScenarioGenerateTemperature = Decimal(
        "writing.scenario_generate_temperature", AreaWriting, "Scenario generator temperature",
        "Sampling temperature of the Writing scenario generator.", 0.7, 0, 1);

    public static readonly Tunable<double> WritingCoachTemperature = Decimal(
        "writing.coach_temperature", AreaWriting, "Coach temperature",
        "Sampling temperature of the live coach hints, guided steps and compare calls.", 0.2, 0, 1);

    public static readonly Tunable<double> WritingCoachSuggestTemperature = Decimal(
        "writing.coach_suggest_temperature", AreaWriting, "Coach suggestion temperature",
        "Sampling temperature of the coach suggestion call.", 0.3, 0, 1);

    public static readonly Tunable<double> WritingCanonDetectTemperature = Decimal(
        "writing.canon_detect_temperature", AreaWriting, "Canon detector temperature",
        "Sampling temperature of the canon-rule detection call.", 0.2, 0, 1);

    public static readonly Tunable<int> WritingCanonLlmBudgetSeconds = Int(
        "writing.canon_llm_budget_seconds", AreaWriting, "Time allowed for the AI house-style notes",
        "The AI-checked house-style rules run inside grading. When they take longer than this, the notes found so far are kept and grading goes on, so results are not delayed.",
        150, 10, 900, "seconds");

    public static readonly Tunable<double> WritingCalibrationGradeTemperature = Decimal(
        "writing.calibration_grade_temperature", AreaWriting, "Calibration grade temperature",
        "Sampling temperature of the calibration letter grade call.", 0.1, 0, 1);

    public static readonly Tunable<double> WritingDraftTemperature = Decimal(
        "writing.draft_temperature", AreaWriting, "Admin draft temperature",
        "Sampling temperature of the admin Writing draft assistant.", 0.4, 0, 1);

    public static readonly Tunable<double> WritingModelAnswerFeedbackTemperature = Decimal(
        "writing.model_answer_feedback_temperature", AreaWriting, "Learner model answer temperature",
        "Sampling temperature of the per-submission learning model answer.", 0.1, 0, 1);

    public static readonly Tunable<int> WritingModelAnswerFeedbackMaxTokens = Int(
        "writing.model_answer_feedback_max_tokens", AreaWriting, "Learner model answer reply size",
        "Output tokens the per-submission learning model answer may use.", 1800, 200, 16000, "tokens");

    public static readonly Tunable<int> WritingPaperReadMaxTokens = Int(
        "writing.paper_read_max_tokens", AreaWriting, "Paper second-read reply size",
        "Output tokens the paper handwriting second read may use per page. The model's thinking counts against this budget, so too small a value cuts the transcript off part-way down the page.", 16000, 500, 65536, "tokens");

    public static readonly Tunable<int> WritingPaperReadRetryMaxTokens = Int(
        "writing.paper_read_retry_max_tokens", AreaWriting, "Paper second-read replay size",
        "Output tokens of the one replay when a second read stops early or comes back empty. At or below the reply size above, no replay runs.", 32000, 500, 65536, "tokens");

    public static readonly Tunable<int> WritingPaperReadShortPercent = Int(
        "writing.paper_read_short_percent", AreaWriting, "Paper second-read minimum coverage",
        "A second read shorter than this share of the handwriting read counts as incomplete (never as disagreement), even when the provider reports a normal finish. 0 turns the check off.", 70, 0, 100, "percent");

    public static readonly Tunable<bool> WritingPaperMarkOnSecondRead = Bool(
        "writing.paper_mark_on_second_read", AreaWriting, "Mark paper letters on the second read",
        "On (default, owner order 5 Nov 2026): a handwritten letter is marked on the second read of each page when that read finished the page, and the first read stays as the cross-check and the backup. Off: marked on the first read, with the second read as the cross-check only. Applies to the next letter assessed; nothing is regraded by changing it.", true);

    public static readonly Tunable<int> WritingReviewPhaseSeconds = Int(
        "writing.review_phase_seconds", AreaWriting, "Writing reviewer Codex phase budget",
        "Total time one Writing review may spend across the Codex accounts before the API step. Default 600: a letter with many corrections needs longer than the shared 480, and primary grade plus this stays inside the 15-minute release window. Speaking keeps ai.reviewer_codex_budget_seconds.",
        600, 60, 780, "seconds");

    public static readonly Tunable<int> WritingReReviewAttemptSeconds = Int(
        "writing.re_review_attempt_seconds", AreaWriting, "Admin re-review attempt time",
        "Time one account may take on an admin re-review of a finished letter. No candidate is waiting, so it is far longer than a live letter's budget. Default 840. Keep it under the Codex sidecar's limit (WRITING_CODEX_CLI_TIMEOUT_MS, 900 s).",
        840, 60, 880, "seconds");

    public static readonly Tunable<int> WritingReReviewPollSeconds = Int(
        "writing.re_review_poll_seconds", AreaWriting, "Admin re-review poll",
        "How often the worker looks for the next queued re-review. It runs one at a time, so a batch never crowds out live letters.",
        30, 5, 600, "seconds");

    public static readonly Tunable<bool> WritingReReviewMayLower = Bool(
        "writing.re_review_may_lower", AreaWriting, "Admin re-review may lower a released result",
        "Off (default, owner order 6 Nov 2026): when an admin re-review of a finished letter would lower its score, the result the candidate already has stays and the proposed scores are kept in the audit row. On: the re-review result replaces it either way. Only the Writing hub's Re-review panel uses this; a new letter's normal review is never limited by it.", false);

    public static readonly Tunable<bool> WritingModelAnswerSignOffRequired = Bool(
        "writing.model_answer_signoff_required", AreaWriting, "Publishing a Model Answer needs an editorial sign-off",
        "On (default, owner handover 6 Nov 2026): a Model Answer can be approved for candidates only when a source-grounded, independently reviewed sign-off is recorded for its exact text. A validator pass or a Ready flag alone is not enough. Off: approval goes back to the validator gate alone. Answers already live stay live either way; candidate grading never reads a Model Answer.", true);

    public static readonly Tunable<bool> WritingResultsShowAnswerSheet = Bool(
        "writing.results_show_answer_sheet", AreaWriting, "Show the answer-sheet PDF on Writing results",
        "On (default, today's behaviour): a task with an answer-sheet PDF shows it on the candidate's result page next to the Model Answer. These PDFs are source sample responses, not the reviewed Model Answer, so they may differ from it. Off: the result page shows only the reviewed Model Answer. The PDFs stay attached to their tasks either way.", true);

    public static readonly Tunable<bool> WritingValidWordingGuardEnabled = Bool(
        "writing.valid_wording_guard_enabled", AreaWriting, "Valid-wording guard (every profession)",
        "On (default, owner order 5 Nov 2026): a correction that calls valid English a fault becomes optional coaching with no score effect, in every profession. It covers a person descriptor such as lady or woman, a correctly written age such as a 20-year-old or aged 20, and a correctly spaced value and unit such as 70 kg. Since 25 Nov 2026 it also covers the owner-taught clinical wording: at or of before a result or vital-sign value, HbA1c at 10% or an HbA1c level of 10% or an HbA1c of 10%, HBA1C and LDLC notation, a family history in or related to or through a named relative, and introductions such as who has presented with symptoms suggestive of or consistent with. It only acts when the quoted wording is the candidate's own and the message names no real defect. Off: such corrections keep the severity the grader gave them. Applies to the next letter graded and to every result page opened afterwards; stored scores are never recalculated.", true);

    public static readonly Tunable<int> WritingPaperReadRepeatLimit = Int(
        "writing.paper_read_repeat_limit", AreaWriting, "Paper read looping-line limit",
        "A line a read repeats this many times or more on a page is a read that looped, not the candidate's writing: every copy is removed before the reads are compared and the words counted, and the page is flagged. Default 5. 0 turns the check off.", 5, 0, 100, "lines");

    public static readonly Tunable<string> WritingPaperReadModelFallback = Text(
        "writing.paper_read_model", AreaWriting, "Paper second-read model (fallback)",
        "Model id used when the second-read provider row has no default model of its own.", "gemini-3.5-flash");

    // ---- Paper-Based booklet-text incident (owner brief 10 Nov 2026, docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md) ------

    public static readonly Tunable<bool> WritingPaperBookletFilterEnabled = Bool(
        "writing.paper_booklet_filter_enabled", AreaWriting, "Remove printed booklet text from paper reads",
        "On (default): printed answer-booklet text (instructions such as \"Please record your answer on this page\", headers, page numbers, the SAMPLE watermark) and every line the second read saw as printed are removed from both handwriting reads before they are compared, marked or graded. A line the second read saw as handwritten is kept and checked against the photographs. Off: the reads are compared as read (the behaviour that let booklet text be graded on 9 Nov 2026).", true);

    public static readonly Tunable<bool> WritingPaperSourceCheckEnabled = Bool(
        "writing.paper_source_check_enabled", AreaWriting, "Photo check before a paper letter is graded",
        "On (default, owner order 10 Nov 2026): before a handwritten letter is graded, an independent vision check compares the transcript with the page photographs (printed text, missing lines, every reading the two reads did not agree on). Anything it cannot confirm is re-read internally and, only if it stays unresolved, goes to the owner as a single word on the Admin Home. A candidate is never asked to check or edit a transcript. Off: a letter whose reads agreed is graded without the check, and any other is resolved by the blind re-read and the owner word review alone.", true);

    public static readonly Tunable<string> WritingPaperSourceCheckModel = Text(
        "writing.paper_source_check_model", AreaWriting, "Photo check model",
        "Model id for the photo check on the second-read provider row (gemini-text). Blank (default) uses that row's own default model.", "");

    public static readonly Tunable<int> WritingPaperSourceCheckMaxTokens = Int(
        "writing.paper_source_check_max_tokens", AreaWriting, "Photo check reply size",
        "Output tokens the photo check may use, thinking included. A reply that is cut off is replayed once on the second-read replay size.", 16000, 1000, 65536, "tokens");

    public static readonly Tunable<bool> WritingPaperRetakeOnUnreadable = Bool(
        "writing.paper_retake_on_unreadable", AreaWriting, "Ask for a retake when a page photo is unreadable",
        "On (default): when the second read reports that an answer page cannot be read reliably because of the photo (blur, darkness, glare, a cut-off edge), the candidate is asked to retake that page before anything is graded. Off: the page is read as it is and its uncertain words go to the internal re-read and, if unresolved, the owner word review.", true);

    public static readonly Tunable<bool> WritingPaperFailClosed = Bool(
        "writing.paper_fail_closed", AreaWriting, "Paper letters are never released unchecked",
        "On (default, owner order 10 Nov 2026): a handwritten letter is never published while a release check is missing, failed or unresolved. A reviewer outage or time-out, or feedback that criticises text the candidate did not write, holds the letter and retries it automatically; it never falls back to the primary grade. Computer-Based letters are not affected. Off: paper letters follow the Computer-Based rule.", true);

    public static readonly Tunable<int> WritingPaperHoldRetryMinutes = Int(
        "writing.paper_hold_retry_minutes", AreaWriting, "Held paper letter: longest wait between retries",
        "The longest wait between automatic retries of a held paper letter. Default 15 (as Placement).", 15, 1, 120, "minutes");

    public static readonly Tunable<int> WritingPaperHoldAlertMinutes = Int(
        "writing.paper_hold_alert_minutes", AreaWriting, "Held paper letter: alert admins after",
        "Admins get one alert when a handwritten letter has been submitted for assessment this long and still has no released result. Default 60.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> WritingPaperHoldMaxHours = Int(
        "writing.paper_hold_max_hours", AreaWriting, "Held paper letter: stop retrying after",
        "Automatic retries of a held paper letter stop after this long; the letter then stays unpublished (an admin can correct or regrade it) and no credit is spent twice. Default 72.", 72, 1, 720, "hours");

    public static readonly Tunable<int> WritingPaperFeedbackGateMaxRegrades = Int(
        "writing.paper_feedback_gate_max_regrades", AreaWriting, "Feedback check: fresh grades before holding",
        "When a paper letter's feedback criticises text the candidate did not write (printed booklet text, a removed line), the result is discarded and graded again from scratch, at most this many times; after that it is held for an admin. Default 2.", 2, 0, 5, "regrades");

    // ---- Paper-Based word review (owner directive 13 Nov 2026, docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md) ------------------

    public static readonly Tunable<bool> WritingPaperWordReviewEnabled = Bool(
        "writing.paper_word_review_enabled", AreaWriting, "Paper letters: owner word review for unresolved words",
        "On (default, owner directive 13 Nov 2026): a word the reads and the blind re-read could not settle is put to the owner as ONE small task on the Admin Home (a highlighted crop, one or two neighbouring words), the owner is e-mailed once, and the letter continues to grading by itself after the decision, on the same charge. A candidate is never asked to check or edit a transcript. Off: such a letter is graded as read, with the unconfirmed readings named to the grader, and nobody is asked.", true);

    public static readonly Tunable<int> WritingPaperResolveMaxRounds = Int(
        "writing.paper_resolve_max_rounds", AreaWriting, "Paper letters: blind re-read rounds per unclear word",
        "How many times an unclear word is re-read from the page photograph (a blind read of just that region, with no sight of the transcript) before it goes to the owner. Each round is one paid vision call per letter. 0 sends every unclear word to the owner without re-reading. Default 2.", 2, 0, 4, "rounds");

    public static readonly Tunable<string> WritingPaperCropReadModel = Text(
        "writing.paper_crop_read_model", AreaWriting, "Blind re-read model",
        "Model id for the blind re-read of an unclear word on the second-read provider row (gemini-text). A different model from the photo check makes the two readings more independent. Blank (default) uses the photo check model, then the row's own default.", "");

    public static readonly Tunable<int> WritingPaperCropReadMaxTokens = Int(
        "writing.paper_crop_read_max_tokens", AreaWriting, "Blind re-read reply size",
        "Output tokens the blind re-read may use, thinking included. A reply that is cut off is replayed once on the second-read replay size.", 8000, 500, 65536, "tokens");

    public static readonly Tunable<int> WritingPaperWordReviewMaxWords = Int(
        "writing.paper_word_review_max_words", AreaWriting, "Owner word review: most words per letter",
        "The most unresolved words put to the owner for ONE letter, highest risk first (dates, doses, frequencies and negations before ordinary words). Words beyond it are graded as read and named to the grader as unconfirmed. The review page groups them three at a time. Default 12.", 12, 1, 40, "words");

    public static readonly Tunable<int> WritingPaperWordReviewOverdueHours = Int(
        "writing.paper_word_review_overdue_hours", AreaWriting, "Owner word review: overdue after",
        "A word-review task that has waited this long is shown as overdue on the Admin Home and the owner gets ONE reminder e-mail. 0 turns the reminder off. Default 12.", 12, 0, 720, "hours");

    public static readonly Tunable<IReadOnlyList<string>> WritingPaperWordReviewOwnerEmails = Csv(
        "writing.paper_word_review_owner_emails", AreaWriting, "Owner word review: who is told",
        "Comma-separated e-mail addresses of the administrators who receive the word-review alert. Blank (default) tells every Super Admin. Only a Super Admin can open or decide a task either way; no other staff are substituted.", "");

    public static readonly Tunable<int> WritingPaperWordReviewWiderPercent = Int(
        "writing.paper_word_review_wider_percent", AreaWriting, "Owner word review: wider crop step",
        "How much wider (percent of the page) each 'Show wider crop' click makes the highlighted area around a word. Default 25.", 25, 5, 100, "percent");

    public static readonly Tunable<bool> WritingPaperMemoryEnabled = Bool(
        "writing.paper_memory_enabled", AreaWriting, "Verified handwriting memory",
        "On (default, owner directive 13 Nov 2026): every word the owner decides is saved as a verified example (photo fingerprint, crop, readings, decision). The SAME photograph and crop is resolved from it with no second question to the owner; the same candidate's earlier verified words count as supporting evidence only; and other candidates' words are measured in shadow mode (see below). It stores no letter text and no image. Off: nothing is saved or reused.", true);

    public static readonly Tunable<bool> WritingPaperMemoryGlobalAuto = Bool(
        "writing.paper_memory_global_auto", AreaWriting, "Verified handwriting memory: reuse across candidates",
        "Off (default): other candidates' verified words are only compared in shadow mode, and every match is counted as agreeing or disagreeing with the owner's later decision. On: a word with ordinary (not date, dose, frequency, ratio, number or negation) content may be settled from another candidate's verified entry, but only when the blind re-read of this photograph gives the same word and the entry has the agreements below with no disagreement.", false);

    public static readonly Tunable<int> WritingPaperMemoryGlobalMinAgreements = Int(
        "writing.paper_memory_global_min_agreements", AreaWriting, "Verified handwriting memory: agreements before cross-candidate reuse",
        "How many later owner decisions must have agreed with a verified entry, with none disagreeing, before it may settle another candidate's word. Only used while reuse across candidates is on. Default 5.", 5, 1, 100, "agreements");

    // ---- WR-08: Writing crons (the interval is read on every loop, so a change applies without a restart) --------------------

    public static readonly Tunable<int> WritingGradingSweepSeconds = Int(
        "writing.grading_sweep_seconds", AreaWriting, "Grading sweep interval",
        "How often the batch grading sweep looks for due, stale or re-queued letters.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WritingGradingSweepBatchSize = Int(
        "writing.grading_sweep_batch_size", AreaWriting, "Grading sweep batch size",
        "Letters graded per sweep tick (graders run one after another).", 5, 1, 50, "letters");

    public static readonly Tunable<int> WritingExpressGraceMinutes = Int(
        "writing.express_grace_minutes", AreaWriting, "Express grading grace",
        "An express letter whose detached grade never started is picked up by the sweep after this long.", 2, 1, 30, "minutes");

    public static readonly Tunable<int> WritingDailyPlanHourUtc = Int(
        "writing.daily_plan_hour_utc", AreaWriting, "Daily plan hour",
        "UTC hour at which the daily plan cron generates the next-day plans.", 2, 0, 23, "hour (UTC)");

    public static readonly Tunable<int> WritingDailyPlanActiveDays = Int(
        "writing.daily_plan_active_days", AreaWriting, "Daily plan active window",
        "A learner counts as active for the daily plan if their Writing profile changed within this many days.", 7, 1, 90, "days");

    public static readonly Tunable<int> WritingReadinessHourUtc = Int(
        "writing.readiness_hour_utc", AreaWriting, "Readiness cron hour",
        "UTC hour at which readiness is computed for recently active learners.", 3, 0, 23, "hour (UTC)");

    public static readonly Tunable<int> WritingReadinessLookbackDays = Int(
        "writing.readiness_lookback_days", AreaWriting, "Readiness lookback",
        "Readiness is computed for learners who submitted a letter within this many days.", 30, 1, 365, "days");

    public static readonly Tunable<int> WritingAnalyticsHourUtc = Int(
        "writing.analytics_hour_utc", AreaWriting, "Analytics cron hour",
        "UTC hour at which the analytics aggregation cron runs.", 4, 0, 23, "hour (UTC)");

    public static readonly Tunable<int> WritingAnalyticsLookbackDays = Int(
        "writing.analytics_lookback_days", AreaWriting, "Analytics lookback",
        "Analytics are aggregated for learners who submitted a letter within this many days.", 30, 1, 365, "days");

    public static readonly Tunable<int> WritingDraftCleanupHourUtc = Int(
        "writing.draft_cleanup_hour_utc", AreaWriting, "Draft cleanup hour",
        "UTC hour at which expired Writing drafts are removed (the cron acts in the first 35 minutes of that hour).", 4, 0, 23, "hour (UTC)");

    public static readonly Tunable<int> WritingDraftKeepShortDays = Int(
        "writing.draft_keep_short_days", AreaWriting, "Spent draft retention",
        "Submitted drafts and empty legacy drafts are removed this many days after their last save.", 30, 1, 365, "days");

    public static readonly Tunable<int> WritingDraftKeepLongDays = Int(
        "writing.draft_keep_long_days", AreaWriting, "Active draft retention",
        "An active draft with text (work the learner can still resume) is kept this many days after its last save.", 180, 1, 730, "days");

    public static readonly Tunable<int> WritingTutorQueueAlertMinutes = Int(
        "writing.tutor_queue_alert_minutes", AreaWriting, "Tutor queue alert interval",
        "How often the tutor queue depth and oldest-wait alert check runs.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> WritingContentAuditMinutes = Int(
        "writing.content_audit_minutes", AreaWriting, "Content audit interval",
        "How often recently changed Writing content is scanned. The scan looks back over the same span.", 60, 5, 1440, "minutes");

    // ---- WR-11: Paper-Based workers ------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingPaperSweepSeconds = Int(
        "writing.paper_sweep_seconds", AreaWriting, "Paper processing sweep interval",
        "How often the paper processing sweep picks up stalled, delayed or never-started attempts.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WritingPaperSweepBatchSize = Int(
        "writing.paper_sweep_batch_size", AreaWriting, "Paper sweep batch size",
        "Paper attempts processed per sweep tick.", 5, 1, 50, "attempts");

    public static readonly Tunable<int> WritingPaperExpireLookbackHours = Int(
        "writing.paper_expire_lookback_hours", AreaWriting, "Paper expiry minimum age",
        "An unfinished paper attempt is considered for expiry only once its reading phase started at least this long ago.", 2, 1, 72, "hours");

    public static readonly Tunable<int> WritingPaperExpireBatchSize = Int(
        "writing.paper_expire_batch_size", AreaWriting, "Paper expiry batch size",
        "Unfinished paper attempts checked for expiry per sweep tick.", 200, 10, 2000, "attempts");

    public static readonly Tunable<int> WritingPaperRetentionSweepHours = Int(
        "writing.paper_retention_sweep_hours", AreaWriting, "Paper page retention sweep interval",
        "How often stored original page files past the retention window are deleted.", 6, 1, 168, "hours");

    public static readonly Tunable<int> WritingPaperRetentionBatchSize = Int(
        "writing.paper_retention_batch_size", AreaWriting, "Paper page retention batch size",
        "Original page files deleted per retention sweep.", 200, 10, 2000, "pages");

    public static readonly Tunable<int> WritingPaperClaimLeaseMinutes = Int(
        "writing.paper_claim_lease_minutes", AreaWriting, "Paper processing claim lease",
        "A paper attempt claimed longer than this ago is presumed orphaned (the worker died) and is picked up again.", 10, 2, 120, "minutes");

    public static readonly Tunable<int> WritingPaperMaxProcessAttempts = Int(
        "writing.paper_max_process_attempts", AreaWriting, "Paper processing attempts",
        "Transient failures after which a paper attempt is marked unable (no credit is used).", 8, 1, 30, "attempts");

    public static readonly Tunable<int> WritingPaperRetryBaseSeconds = Int(
        "writing.paper_retry_base_seconds", AreaWriting, "Paper retry first wait",
        "Wait before the first paper retry; each further retry doubles it up to the cap.", 30, 5, 3600, "seconds");

    public static readonly Tunable<int> WritingPaperRetryCapSeconds = Int(
        "writing.paper_retry_cap_seconds", AreaWriting, "Paper retry longest wait",
        "Longest wait between paper retries.", 1800, 30, 86400, "seconds");

    // ---- WR-12: subscription usage gauge (display only; sidecar URLs are infrastructure and stay in configuration) -----------

    public static readonly Tunable<double> WritingClaudeWeeklyTokenEstimate = Decimal(
        "writing.claude_weekly_token_estimate", AreaWriting, "Claude Max weekly token estimate",
        "Denominator of the legacy Claude Max weekly gauge when the sidecar reports none. Display only: it never limits, routes or blocks anything. 0 = unknown.",
        0, 0, 1_000_000_000_000, "tokens", configKey: "WritingAi:ClaudeWeeklyTokenCap");

    public static readonly Tunable<int> WritingQuotaPollMinutes = Int(
        "writing.quota_poll_minutes", AreaWriting, "Subscription gauge refresh",
        "How often the Claude and Codex usage gauges read their sidecar.", 5, 1, 120, "minutes");

    public static readonly Tunable<int> WritingQuotaPollTimeoutSeconds = Int(
        "writing.quota_poll_timeout_seconds", AreaWriting, "Subscription gauge timeout",
        "Time a sidecar usage read may take before the gauge shows unknown.", 8, 1, 60, "seconds");

    // ---- WR-13: Writing OCR upload caps -------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingOcrMaxFiles = Int(
        "writing.ocr_max_files", AreaWriting, "OCR images per job",
        "Most images one handwriting OCR job may contain.", 5, 1, 20, "images");

    public static readonly Tunable<int> WritingOcrMaxFileMb = Int(
        "writing.ocr_max_file_mb", AreaWriting, "OCR image size",
        "Largest single image accepted for handwriting OCR.", 8, 1, 50, "MB");

    public static readonly Tunable<int> WritingOcrMaxJobMb = Int(
        "writing.ocr_max_job_mb", AreaWriting, "OCR job size",
        "Largest total of all images in one handwriting OCR job.", 30, 1, 200, "MB");

    public static readonly Tunable<int> WritingOcrRequestLimitMb = Int(
        "writing.ocr_request_limit_mb", AreaWriting, "OCR upload request limit",
        "Largest HTTP upload body the OCR endpoint accepts. Keep it at least the OCR job size. Applies after the next restart.",
        30, 1, 200, "MB", restartRequired: true);

    // ---- Repeat grading and reviewer evidence rule (owner order 11 Dec 2026, closeout W1; docs/ai-command-centre/16-WRITING-SPEAKING-CLOSEOUT-2026-12-11.md) --
    // The same letter text graded four times scored 460, 460, 460 and 410, so a first grade can sit a band low on its own. Both switches ship OFF.

    public static readonly Tunable<bool> WritingSecondGradeEnabled = Bool(
        "writing.second_grade_enabled", AreaWriting, "Second grade near a band boundary",
        "Off (default). On: when a letter's first grade lands near an OET band boundary (see the two margins), the grader is run again on the same letter, case notes and rules, and a letter whose two grades differ by the disagreement size or more gets a third. The median grade is used. A letter whose two grades agree keeps its first grade. No extra credit is used, the extra grades are best-effort (any failure keeps the first grade) and they are skipped when too little of the 15-minute release window is left. Applies to the next letter graded.", false);

    public static readonly Tunable<int> WritingSecondGradeBelowMargin = Int(
        "writing.second_grade_below_margin", AreaWriting, "Second grade: marks below a boundary",
        "A first grade this many marks (or fewer) BELOW a band boundary (450, 350, 300, 200, 100) triggers a second grade. 50 catches a 410 that should have been a 460.",
        50, 0, 200, "marks");

    public static readonly Tunable<int> WritingSecondGradeAboveMargin = Int(
        "writing.second_grade_above_margin", AreaWriting, "Second grade: marks above a boundary",
        "A first grade at a boundary or up to this many marks ABOVE it triggers a second grade.",
        20, 0, 100, "marks");

    public static readonly Tunable<int> WritingSecondGradeDisagreement = Int(
        "writing.second_grade_disagreement", AreaWriting, "Second grade: disagreement that needs a third",
        "When the first and second grades differ by at least this many marks, a third grade is run and the median of the three is used.",
        30, 10, 200, "marks");

    public static readonly Tunable<int> WritingSecondGradeMinWindowLeftMinutes = Int(
        "writing.second_grade_min_window_left_minutes", AreaWriting, "Second grade needs this much release window left",
        "An extra grade only starts when at least this much of the result release window is left, so a re-queued letter is never pushed past its release time. The review itself needs about 8 minutes.",
        9, 0, 60, "minutes");

    public static readonly Tunable<bool> WritingReviewEvidenceRuleEnabled = Bool(
        "writing.review_evidence_rule_enabled", AreaWriting, "Reviewer: every deduction needs evidence",
        "Off (default). On: for the criteria listed below, the secondary reviewer must show evidence for any score below the maximum (a surviving scored correction in that criterion). A deduction it cannot support is named as unevidenced and may be raised back, within the usual per-pass cap. A criterion that has a scored correction is never raised by this rule. Applies to the next review.", false);

    public static readonly Tunable<IReadOnlyList<string>> WritingReviewEvidenceCriteria = Csv(
        "writing.review_evidence_criteria", AreaWriting, "Reviewer evidence rule: criteria",
        "Criteria the evidence rule covers, comma separated. Allowed: purpose, content, conciseness_clarity, genre_style, organisation_layout, language. Default: the two where the 11 Dec 2026 repeat grading showed unevidenced drops.",
        "conciseness_clarity,organisation_layout");

    public static readonly Tunable<IReadOnlyList<string>> WritingQaDraftTaskUserIds = Csv(
        "writing.qa_draft_task_user_ids", AreaWriting, "QA accounts that may open draft tasks",
        "Learner account ids, comma separated, that may start a DRAFT Writing task of their own profession, so test content runs through the real learner route without being published. Empty (default) = nobody. Never list a real learner.",
        "");
}
