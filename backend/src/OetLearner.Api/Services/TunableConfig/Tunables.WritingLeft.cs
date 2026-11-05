namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Writing tunables, wave 2 (backlog WR-09, WR-10 and the Writing leftovers; owner approved converting the formerly held items
/// on 2026-10-23). Every default equals the value the code used before. The saved AI pipeline order still decides which route
/// serves a grade; the model ids here are pins only and Claude Max is never switched off by any value in this file.
/// </summary>
public static partial class Tunables
{
    private const string AreaWritingLeft = "Writing";

    // ---- WR-09 / WR-10: result release and unrestricted accounts ------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftResultReleaseWindowMinutes = Int(
        "writing.result_release_window_minutes", AreaWritingLeft, "Result release window",
        "How long after submission a normal candidate's final Writing result is held back (the countdown on the grading screen). Applies to every candidate except the unrestricted accounts. 0 releases a result as soon as it is graded.",
        15, 0, 1440, "minutes");

    public static readonly Tunable<IReadOnlyList<string>> WritingLeftUnrestrictedAccounts = Csv(
        "writing.unrestricted_accounts", AreaWritingLeft, "Unrestricted Writing accounts",
        "Sign-in email addresses (comma-separated, compared ignoring case, no alias folding) that skip the result release window and the copy/paste restrictions. Owner and testing accounts only.",
        "drahmedheshamuk2025@gmail.com,drahmedhesham9595@gmail.com,ahmedibrahimabdrabuibrahim@gmail.com,drahmedhesham.work@gmail.com,tutorcommerceacademy2026@gmail.com");

    public static readonly Tunable<int> WritingLeftStaleClaimLeaseMinutes = Int(
        "writing.stale_claim_lease_minutes", AreaWritingLeft, "Stuck grading lease",
        "A letter left in grading longer than this is presumed orphaned (its grader died) and is re-queued. Must stay above the grade run deadline and the reviewer pass, so the lowest allowed value is 25 minutes.",
        25, 25, 180, "minutes");

    public static readonly Tunable<int> WritingLeftModerationVarianceThreshold = Int(
        "writing.moderation_variance_threshold", AreaWritingLeft, "Double-marking variance",
        "When two tutors mark a letter, the largest allowed gap (in raw points) between their totals before the case escalates to a senior moderator.",
        3, 0, 38, "points");

    public static readonly Tunable<int> WritingLeftPrioritySweepWindow = Int(
        "writing.priority_sweep_window", AreaWritingLeft, "Grading queue window",
        "How many of the oldest due letters the recovery sweep orders at a time (the priority lane ordering works inside this window).",
        500, 50, 5000, "letters");

    // ---- Model answer generation loops ---------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftModelAnswerMaxAttempts = Int(
        "writing.model_answer_max_attempts", AreaWritingLeft, "Model answer repair attempts",
        "Generation attempts per model answer: one generation plus targeted repairs, each followed by the full validator run.",
        4, 1, 10, "attempts");

    public static readonly Tunable<int> WritingLeftModelAnswerDuplicateRetries = Int(
        "writing.model_answer_duplicate_retries", AreaWritingLeft, "Model answer duplicate-call retries",
        "How many times a model answer call that collided with an already completed identical call is retried with a new version before the task is held.",
        10, 0, 30, "retries");

    public static readonly Tunable<int> WritingLeftModelAnswerInFlightWaitRounds = Int(
        "writing.model_answer_in_flight_wait_rounds", AreaWritingLeft, "Model answer wait rounds",
        "How many 4-second rounds a model answer waits for an identical call that is still running before it falls back to a new version (90 rounds is about 6 minutes).",
        90, 1, 600, "rounds");

    // ---- Writing coach pacing ------------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftCoachPacingCacheMinutes = Int(
        "writing.coach_pacing_cache_minutes", AreaWritingLeft, "Coach pacing memory",
        "How long the coach remembers when it last gave a hint in a session (used for the minimum time between hints). Keep it longer than the minimum seconds between hints.",
        5, 1, 60, "minutes");

    public static readonly Tunable<int> WritingLeftCoachSessionCacheHours = Int(
        "writing.coach_session_cache_hours", AreaWritingLeft, "Coach session hint count memory",
        "How long the number of hints already given in a coaching session is remembered (the per-session hint cap counts against it).",
        6, 1, 48, "hours");

    // ---- Paper-Based Writing -------------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftPaperDefaultReadingSeconds = Int(
        "writing.paper_default_reading_seconds", AreaWritingLeft, "Paper-Based reading time",
        "Reading time given to a Paper-Based attempt when the case has no reading time of its own.",
        300, 30, 1800, "seconds");

    public static readonly Tunable<int> WritingLeftPaperDefaultWritingSeconds = Int(
        "writing.paper_default_writing_seconds", AreaWritingLeft, "Paper-Based writing time",
        "Writing time given to a Paper-Based attempt when the case has no writing time of its own.",
        2400, 300, 7200, "seconds");

    public static readonly Tunable<int> WritingLeftPaperPhotoRetakeLongEdge = Int(
        "writing.paper_photo_retake_long_edge", AreaWritingLeft, "Photo: smallest long edge",
        "A page photo whose longer side is below this many pixels is refused with a retake message.",
        800, 100, 4000, "pixels");

    public static readonly Tunable<int> WritingLeftPaperPhotoRetakeShortEdge = Int(
        "writing.paper_photo_retake_short_edge", AreaWritingLeft, "Photo: smallest short edge",
        "A page photo whose shorter side is below this many pixels is refused with a retake message.",
        500, 100, 3000, "pixels");

    public static readonly Tunable<int> WritingLeftPaperPhotoWarnLongEdge = Int(
        "writing.paper_photo_warn_long_edge", AreaWritingLeft, "Photo: small-photo warning",
        "A page photo whose longer side is below this many pixels is accepted with a 'move closer' warning.",
        1200, 200, 6000, "pixels");

    public static readonly Tunable<int> WritingLeftPaperPhotoMinKb = Int(
        "writing.paper_photo_min_kb", AreaWritingLeft, "Photo: smallest file size",
        "A page file smaller than this is treated as empty and refused with a retake message.",
        10, 1, 1000, "KB");

    // ---- Model pins (WritingSubscriptionProviders) ---------------------------------------------------------------------------

    public static readonly Tunable<string> WritingLeftClaudeMaxModel = Text(
        "writing.claude_max_model", AreaWritingLeft, "Claude Max model for Writing grading",
        "Model id requested on the Claude Max subscription route and the paid Claude route for Writing grading. Max is never switched off by this value; a wrong id only makes that route fail over inside the run.",
        "claude-opus-5-5");

    public static readonly Tunable<string> WritingLeftCodexModel = Text(
        "writing.codex_model", AreaWritingLeft, "Codex model for Writing and Speaking review",
        "Model id requested on the Codex subscription route (the Writing reviewer and the Codex fallback hop).",
        "gpt-6.1-sol");

    // ---- Crons and caches ----------------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftCronIntervalMinutes = Int(
        "writing.cron_interval_minutes", AreaWritingLeft, "Hourly Writing jobs: check interval",
        "How often the four once-a-day Writing jobs (daily plan, readiness, analytics, draft clean-up) wake up to check whether their hour has come. Keep it at 60 or lower so the hour is never skipped.",
        60, 5, 60, "minutes");

    public static readonly Tunable<int> WritingLeftCronIdleCheckMinutes = Int(
        "writing.cron_idle_check_minutes", AreaWritingLeft, "Writing jobs paused: re-check time",
        "While the Writing crons are switched off in runtime settings, how often each job looks again whether they were switched back on.",
        5, 1, 120, "minutes");

    public static readonly Tunable<int> WritingLeftCaseNotePdfCacheMinutes = Int(
        "writing.case_note_pdf_cache_minutes", AreaWritingLeft, "Case-note PDF cache",
        "How long a filtered case-note PDF is cached before it is rebuilt from the stored file.",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> WritingLeftCaseNotePdfFailureCacheSeconds = Int(
        "writing.case_note_pdf_failure_cache_seconds", AreaWritingLeft, "Case-note PDF failure cache",
        "How long a failed case-note PDF build is remembered before another attempt is made.",
        20, 1, 600, "seconds");

    public static readonly Tunable<int> WritingLeftGradeMinimumAttemptSeconds = Int(
        "writing.grade_minimum_attempt_seconds", AreaWritingLeft, "Smallest useful grade attempt",
        "When less than this much time is left in a grading run, no further route is started (it could not finish).",
        20, 5, 300, "seconds");

    public static readonly Tunable<int> WritingLeftOptionsCacheSeconds = Int(
        "writing.options_cache_seconds", AreaWritingLeft, "Writing settings cache",
        "How long the Writing options row is cached in each process, so an admin change is seen after at most this long.",
        30, 5, 600, "seconds");

    // ---- Mock test -----------------------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftMockReadingSeconds = Int(
        "writing.mock_reading_seconds", AreaWritingLeft, "Writing mock: reading phase",
        "Length of the reading phase of a Writing mock test.",
        300, 30, 1800, "seconds");

    public static readonly Tunable<int> WritingLeftMockWritingSeconds = Int(
        "writing.mock_writing_seconds", AreaWritingLeft, "Writing mock: writing phase",
        "Length of the writing phase of a Writing mock test.",
        2400, 300, 7200, "seconds");

    // ---- Buddy, analytics and tutor review -----------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftBuddyMessagesPerDay = Int(
        "writing.buddy_messages_per_day", AreaWritingLeft, "Writing buddy messages per day",
        "Most messages one learner may send to a Writing buddy in 24 hours (a rate limit against spam).",
        10, 1, 500, "messages");

    public static readonly Tunable<int> WritingLeftBuddyMessageMaxLength = Int(
        "writing.buddy_message_max_length", AreaWritingLeft, "Writing buddy message length",
        "Longest allowed Writing buddy message.",
        500, 50, 4000, "characters");

    public static readonly Tunable<int> WritingLeftAdminAnalyticsTopN = Int(
        "writing.admin_analytics_top_n", AreaWritingLeft, "Admin Writing analytics list length",
        "How many rows the 'top' lists on the admin Writing analytics page show.",
        10, 3, 50, "rows");

    public static readonly Tunable<int> WritingLeftAdminAnalyticsAbandonWords = Int(
        "writing.admin_analytics_abandon_words", AreaWritingLeft, "Abandoned draft word count",
        "A draft with fewer words than this counts as abandoned in the admin Writing analytics.",
        20, 1, 500, "words");

    public static readonly Tunable<int> WritingLeftTutorReviewDueHours = Int(
        "writing.tutor_review_due_hours", AreaWritingLeft, "Tutor review due time",
        "How long after a letter is assigned to the tutor review queue it is due.",
        24, 1, 720, "hours");

    public static readonly Tunable<int> WritingLeftReviewMinWindowLeftMinutes = Int(
        "writing.review_min_window_left_minutes", AreaWritingLeft, "Review skipped near release time",
        "A re-queued letter with less than this much of its release window left completes on its primary grade instead of starting a reviewer pass.",
        5, 0, 60, "minutes");

    public static readonly Tunable<int> WritingLeftReviewHoldMarginMinutes = Int(
        "writing.review_hold_margin_minutes", AreaWritingLeft, "Review hold safety margin",
        "Extra minutes kept free inside the release window after a reviewer hold's back-off, for one more review attempt.",
        4, 0, 30, "minutes");

    public static readonly Tunable<int> WritingLeftMarkingVoiceNoteMaxSeconds = Int(
        "writing.marking_voice_note_max_seconds", AreaWritingLeft, "Tutor voice note length",
        "Longest tutor voice note attached to a Writing marking.",
        600, 30, 7200, "seconds");

    public static readonly Tunable<bool> WritingCaseNoteOcrEnabled = Bool(
        "writing.case_note_ocr.enabled", AreaWritingLeft, "Read scanned case-note PDFs with OCR",
        "On (default): a task PDF with image-only pages is read once by Mistral OCR in the background, so the answer guard can check those pages. Paid per page. Off: no new reading is started and unread pages show in the answer-exposure scan; readings already stored stay in use. Candidates never start a reading.",
        true);

    public static readonly Tunable<int> WritingCaseNoteOcrIntervalMinutes = Int(
        "writing.case_note_ocr.interval_minutes", AreaWritingLeft, "Scanned case-note PDFs: how often to look",
        "How often the background job looks for task PDFs with no stored reading.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> WritingCaseNoteOcrBatchSize = Int(
        "writing.case_note_ocr.batch_size", AreaWritingLeft, "Scanned case-note PDFs: PDFs per run",
        "How many task PDFs one run may read. Identical files reuse a stored reading for free.",
        20, 1, 200, "PDFs");

    public static readonly Tunable<int> WritingCaseNoteOcrMaxAttempts = Int(
        "writing.case_note_ocr.max_attempts", AreaWritingLeft, "Scanned case-note PDFs: tries before stopping",
        "A PDF that keeps failing stops being retried after this many runs in a row and shows its error in the answer-exposure scan, where an admin can read it again.",
        12, 1, 100, "tries");

    public static readonly Tunable<int> WritingLeftAnswerAuditParallelism = Int(
        "writing.answer_audit_parallelism", AreaWritingLeft, "Answer-exposure scan parallelism",
        "How many case-note PDFs the admin answer-exposure scan reads at the same time.",
        4, 1, 16, "tasks");

    public static readonly Tunable<int> WritingLeftAttemptEventMaxBatch = Int(
        "writing.attempt_event_max_batch", AreaWritingLeft, "Attempt events per upload",
        "Most editor events accepted in one upload; the rest are dropped.",
        50, 1, 500, "events");

    public static readonly Tunable<int> WritingLeftAttemptEventMaxPayloadChars = Int(
        "writing.attempt_event_max_payload_chars", AreaWritingLeft, "Attempt event payload size",
        "Longest payload kept per editor event; longer ones are cut.",
        4096, 256, 65536, "characters");

    public static readonly Tunable<int> WritingLeftBulkErrorCap = Int(
        "writing.bulk_error_cap", AreaWritingLeft, "Bulk authoring error list length",
        "How many individual errors a Writing task bulk import reports before it only counts the rest.",
        100, 10, 1000, "errors");

    public static readonly Tunable<int> WritingLeftMaxSentencesPerExtraction = Int(
        "writing.max_sentences_per_extraction", AreaWritingLeft, "Case-note extraction size",
        "Most lines kept when case notes are extracted from a source document.",
        500, 50, 5000, "lines");

    // ---- Lookback windows ----------------------------------------------------------------------------------------------------

    public static readonly Tunable<int> WritingLeftRecentLookbackDays = Int(
        "writing.recent_lookback_days", AreaWritingLeft, "Recent Writing activity window",
        "Days of released letters the readiness score, top-weakness card, canon clean rate, pathway and analytics look at.",
        30, 1, 365, "days");

    public static readonly Tunable<int> WritingLeftPathwayViolationDays = Int(
        "writing.pathway_violation_days", AreaWritingLeft, "Pathway rule-violation window",
        "Days of rule violations that lower the learner pathway's readiness figure.",
        21, 1, 365, "days");

    public static readonly Tunable<int> WritingLeftPracticeRecentDays = Int(
        "writing.practice_recent_days", AreaWritingLeft, "Practice selection window",
        "Days of recent letters used to pick practice items.",
        7, 1, 90, "days");
}
