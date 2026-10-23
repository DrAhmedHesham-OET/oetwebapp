namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Sami (AI Learning Companion) tunables (backlog CS-01..CS-04, CS-06..CS-10). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaSami = "Sami";

    // ── CS-09 Free Sami trial (owner-approved commercial trial, not a token quota) ──
    public static readonly Tunable<int> SamiFreeTrialMessages = Int(
        "sami.free_trial_messages", AreaSami, "Free Sami trial messages",
        "Text-only messages a learner who has never bought a paid package may send to Sami, once, for life (the learner's own message counts as one; Sami's reply costs nothing). A learner already on the trial keeps the allowance their trial started with; a change applies to learners who start the trial afterwards. 0 stops new trials.",
        10, 0, 1000, "messages");

    // ── CS-01 Model intent classifier (last-resort fallback of navigation matching) ──
    public static readonly Tunable<int> SamiClassifierTimeoutSeconds = Int(
        "sami.classifier_timeout_seconds", AreaSami, "Intent classifier timeout",
        "How long the model intent classifier may take before the turn proceeds without it.",
        8, 1, 120, "seconds");

    public static readonly Tunable<int> SamiClassifierRateWindowMinutes = Int(
        "sami.classifier_rate_window_minutes", AreaSami, "Intent classifier rate window",
        "Window over which the per-learner classifier call limit is counted.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiClassifierRateLimit = Int(
        "sami.classifier_rate_limit", AreaSami, "Intent classifier calls per window",
        "Most classifier model calls one learner may trigger in the rate window (a request-rate guard against loops, not a usage quota).",
        8, 1, 1000, "calls");

    public static readonly Tunable<int> SamiClassifierMaxMessageChars = Int(
        "sami.classifier_max_message_chars", AreaSami, "Intent classifier message length",
        "Characters of the learner's message shown to the classifier.",
        300, 50, 2000, "characters");

    // ── CS-02 Matching thresholds ───────────────────────────────────────────────
    public static readonly Tunable<double> SamiMatcherConfidentScore = Decimal(
        "sami.matcher_confident_score", AreaSami, "Fixed matcher: confident score",
        "Fixed-vocabulary match score (0 to 1) at or above which a clear winner is answered without any model.",
        0.78, 0, 1);

    public static readonly Tunable<double> SamiMatcherConfidentMargin = Decimal(
        "sami.matcher_confident_margin", AreaSami, "Fixed matcher: confident margin",
        "Lead (0 to 1) the winner needs over the nearest rival that would give a different answer.",
        0.08, 0, 1);

    public static readonly Tunable<double> SamiMatcherHintScore = Decimal(
        "sami.matcher_hint_score", AreaSami, "Fixed matcher: hint score",
        "Score (0 to 1) at or above which a candidate is offered to the model as a hint.",
        0.50, 0, 1);

    public static readonly Tunable<double> SamiMatcherCandidateFloor = Decimal(
        "sami.matcher_candidate_floor", AreaSami, "Fixed matcher: candidate floor",
        "Score (0 to 1) below which a wording is never listed as a candidate.",
        0.35, 0, 1);

    public static readonly Tunable<int> SamiMatcherMaxCandidates = Int(
        "sami.matcher_max_candidates", AreaSami, "Fixed matcher: candidates kept",
        "Most distinct candidate intents the fixed matcher passes on.",
        3, 1, 10, "candidates");

    public static readonly Tunable<double> SamiSemanticAcceptScore = Decimal(
        "sami.semantic_accept_score", AreaSami, "Semantic match: accept score",
        "Embedding similarity (0 to 1) at or above which a match is answered deterministically. Change from the Calibrate report, not from taste.",
        0.72, 0, 1);

    public static readonly Tunable<double> SamiSemanticAcceptMargin = Decimal(
        "sami.semantic_accept_margin", AreaSami, "Semantic match: accept margin",
        "Lead (0 to 1) the best embedding match needs over the nearest rival.",
        0.06, 0, 1);

    public static readonly Tunable<double> SamiSemanticModelBandFloor = Decimal(
        "sami.semantic_model_band_floor", AreaSami, "Semantic match: model band floor",
        "Below this similarity (0 to 1) the embedding result is treated as noise and nothing is offered to the model.",
        0.50, 0, 1);

    public static readonly Tunable<double> SamiSemanticModelAcceptConfidence = Decimal(
        "sami.semantic_model_accept_confidence", AreaSami, "Semantic match: model accept confidence",
        "The classifier model's own confidence (0 to 1) must reach this for its choice to be used.",
        0.75, 0, 1);

    public static readonly Tunable<int> SamiSemanticModelCandidates = Int(
        "sami.semantic_model_candidates", AreaSami, "Semantic match: model candidates",
        "How many candidate intents the model classifier chooses between.",
        6, 1, 20, "candidates");

    public static readonly Tunable<int> SamiPromoteHits = Int(
        "sami.promote_hits", AreaSami, "Wording promotion: hits",
        "Learner turns a new wording must have resolved, unreported, before it is promoted to the registry.",
        3, 1, 1000, "turns");

    public static readonly Tunable<double> SamiPromoteScore = Decimal(
        "sami.promote_score", AreaSami, "Wording promotion: score",
        "Minimum first-resolution similarity or confidence (0 to 1) for a wording to be promoted.",
        0.78, 0, 1);

    public static readonly Tunable<int> SamiPromoteDistinctUsers = Int(
        "sami.promote_distinct_users", AreaSami, "Wording promotion: distinct learners",
        "Distinct learners who must have been resolved by a wording before it is promoted.",
        2, 1, 1000, "learners");

    // ── CS-03 Indexing workers ──────────────────────────────────────────────────
    public static readonly Tunable<int> SamiIndexStartupDelaySeconds = Int(
        "sami.index_startup_delay_seconds", AreaSami, "Semantic index startup delay",
        "How long after boot the semantic index worker waits before its first cycle. Applies after the next restart.",
        45, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> SamiIndexCycleMinutes = Int(
        "sami.index_cycle_minutes", AreaSami, "Semantic index cycle",
        "How often the semantic index worker checks for missing wording vectors and promotable wordings.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiIndexIdleCycleMinutes = Int(
        "sami.index_idle_cycle_minutes", AreaSami, "Semantic index idle cycle",
        "How long the worker waits when nothing can run (no embedding provider, companion off, or not on Postgres).",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiCorpusBootstrapDelaySeconds = Int(
        "sami.corpus_bootstrap_delay_seconds", AreaSami, "Companion corpus bootstrap delay",
        "How long after boot the first-time knowledge corpus build waits. Applies after the next restart.",
        20, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> SamiDocumentIndexMaxPerRun = Int(
        "sami.document_index_max_per_run", AreaSami, "Documents indexed per run",
        "Most uploaded documents the knowledge indexer extracts in one run; the rest wait for the next run.",
        200, 1, 5000, "documents");

    public static readonly Tunable<int> SamiPaperIndexMaxPerRun = Int(
        "sami.paper_index_max_per_run", AreaSami, "Papers indexed per run",
        "Most paper assets the knowledge indexer extracts in one run; the rest wait for the next run.",
        150, 1, 5000, "papers");

    public static readonly Tunable<int> SamiIndexFailureBackoffMinutes = Int(
        "sami.index_failure_backoff_minutes", AreaSami, "Indexing failure back-off",
        "How long a document or paper that produced nothing is deferred behind the rest of the backlog.",
        60, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiVectorRepairBatchSize = Int(
        "sami.vector_repair_batch_size", AreaSami, "Vector repair batch size",
        "Chunks re-embedded per batch when repairing missing knowledge vectors.",
        100, 1, 1000, "chunks");

    public static readonly Tunable<int> SamiVectorRepairMaxInputChars = Int(
        "sami.vector_repair_max_input_chars", AreaSami, "Vector repair input length",
        "Characters of one chunk sent to the embedding model during repair.",
        8000, 500, 32000, "characters");

    // ── CS-04 Retriever weights ─────────────────────────────────────────────────
    public static readonly Tunable<double> SamiRetrieverVectorWeight = Decimal(
        "sami.retriever_vector_weight", AreaSami, "Retriever: meaning-match weight",
        "How much the embedding (meaning) score counts when ranking knowledge chunks, against the keyword weight.",
        0.7, 0, 1);

    public static readonly Tunable<double> SamiRetrieverKeywordWeight = Decimal(
        "sami.retriever_keyword_weight", AreaSami, "Retriever: keyword weight",
        "How much the keyword score counts when ranking knowledge chunks, against the meaning weight.",
        0.3, 0, 1);

    // ── CS-06 Live response run ─────────────────────────────────────────────────
    public static readonly Tunable<int> SamiLiveRunTurnTimeoutSeconds = Int(
        "sami.live_run_turn_timeout_seconds", AreaSami, "Live run: turn timeout",
        "A turn that takes longer is recorded as a timeout and the run continues.",
        180, 10, 1800, "seconds");

    public static readonly Tunable<int> SamiLiveRunHangGraceSeconds = Int(
        "sami.live_run_hang_grace_seconds", AreaSami, "Live run: hang grace",
        "Extra time past the turn timeout the run waits for a provider that ignores cancellation.",
        15, 1, 300, "seconds");

    public static readonly Tunable<int> SamiLiveRunOpenLookbackHours = Int(
        "sami.live_run_open_lookback_hours", AreaSami, "Live run: open-run lookback",
        "A started run without a finished row inside this window blocks a second run.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> SamiLiveRunStaleMinutes = Int(
        "sami.live_run_stale_minutes", AreaSami, "Live run: stale after",
        "An open run with no activity for this long is treated as lost and no longer blocks a new run.",
        20, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiLiveRunMaxAnswerChars = Int(
        "sami.live_run_max_answer_chars", AreaSami, "Live run: stored answer length",
        "An answer longer than this is cut when stored in the run record.",
        12000, 1000, 100000, "characters");

    // ── CS-07 Voice ─────────────────────────────────────────────────────────────
    public static readonly Tunable<int> SamiVoiceMaxSpokenChars = Int(
        "sami.voice_max_spoken_chars", AreaSami, "Voice: longest spoken reply",
        "A reply longer than this is cut before it is spoken aloud (the learner can still read all of it).",
        1500, 100, 10000, "characters");

    public static readonly Tunable<double> SamiVoiceUncertainWordThreshold = Decimal(
        "sami.voice_uncertain_word_threshold", AreaSami, "Voice: uncertain word threshold",
        "A transcribed word below this probability (0 to 1) is read back to the learner instead of trusted.",
        0.5, 0, 1);

    public static readonly Tunable<double> SamiVoiceUncertainNumberThreshold = Decimal(
        "sami.voice_uncertain_number_threshold", AreaSami, "Voice: uncertain number threshold",
        "A transcribed number or date below this probability (0 to 1) is read back; stricter than words because one misheard digit changes the fact.",
        0.7, 0, 1);

    public static readonly Tunable<int> SamiVoiceMaxUncertainWords = Int(
        "sami.voice_max_uncertain_words", AreaSami, "Voice: most read-back items",
        "Most uncertain words or risks Sami reads back in one turn.",
        8, 1, 50, "items");

    // ── CS-08 Memory and calendar ───────────────────────────────────────────────
    public static readonly Tunable<IReadOnlyList<string>> SamiErrorReviewIntervalsDays = Csv(
        "sami.error_review_intervals_days", AreaSami, "Mistake review ladder",
        "Days until a mistake pattern is reviewed again, from the first rung up (2 to 12 whole numbers between 1 and 365). A wrong answer or new evidence restarts at the first rung. A malformed value falls back to 1,3,7,14,30.",
        "1,3,7,14,30");

    public static readonly Tunable<int> SamiErrorDecayBandDays = Int(
        "sami.error_decay_band_days", AreaSami, "Mistake mastery decay",
        "One mastery band is lost for every this-many days a review is overdue.",
        14, 1, 365, "days");

    public static readonly Tunable<int> SamiCalendarClosedDayBusyMinutes = Int(
        "sami.calendar_closed_day_busy_minutes", AreaSami, "Calendar: closed-day busy time",
        "Busy minutes in the 06:00 to 22:00 window at or above which a day is closed for study.",
        600, 60, 960, "minutes");

    public static readonly Tunable<int> SamiCalendarLongDayBusyMinutes = Int(
        "sami.calendar_long_day_busy_minutes", AreaSami, "Calendar: long-day busy time",
        "Busy minutes at or above which the learner's declared study time for that day is halved.",
        420, 60, 960, "minutes");

    public static readonly Tunable<int> SamiCalendarHorizonDays = Int(
        "sami.calendar_horizon_days", AreaSami, "Calendar: look-ahead",
        "Days ahead of today whose busy time is read from the learner's calendar; later days plan on declared availability.",
        14, 1, 90, "days");

    public static readonly Tunable<int> SamiCalendarSessionHour = Int(
        "sami.calendar_session_hour", AreaSami, "Calendar: session start hour",
        "Local hour of day (0 to 23) at which a planned study session is placed when pushed to the calendar.",
        18, 0, 23, "hour");

    public static readonly Tunable<int> SamiCalendarCacheMinutes = Int(
        "sami.calendar_cache_minutes", AreaSami, "Calendar: busy-time cache",
        "How long a learner's calendar busy time is cached.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiCalendarFailureCacheMinutes = Int(
        "sami.calendar_failure_cache_minutes", AreaSami, "Calendar: failure cache",
        "How long a failed calendar read is remembered before trying again.",
        2, 1, 1440, "minutes");

    // ── CS-10 Caches ────────────────────────────────────────────────────────────
    public static readonly Tunable<int> SamiMappingCacheSeconds = Int(
        "sami.mapping_cache_seconds", AreaSami, "Resource mapping cache",
        "How long the stored resource-to-route mappings are cached before being re-read.",
        60, 1, 3600, "seconds");

    public static readonly Tunable<int> SamiMappingFailureCacheSeconds = Int(
        "sami.mapping_failure_cache_seconds", AreaSami, "Resource mapping failure cache",
        "How long an unreadable mapping store is remembered before trying again.",
        30, 1, 3600, "seconds");

    public static readonly Tunable<int> SamiRouteManifestCacheMinutes = Int(
        "sami.route_manifest_cache_minutes", AreaSami, "Web route manifest cache",
        "How long the deployed web build's route list is cached.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiRouteManifestFailureCacheMinutes = Int(
        "sami.route_manifest_failure_cache_minutes", AreaSami, "Web route manifest failure cache",
        "How long a failed route-list fetch is remembered before trying again.",
        2, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiWordingCacheMinutes = Int(
        "sami.wording_cache_minutes", AreaSami, "Learned wording cache",
        "How long a learned wording lookup is kept in memory.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiWordingCacheEntries = Int(
        "sami.wording_cache_entries", AreaSami, "Learned wording cache size",
        "Most wording lookups kept in memory; the cache is cleared when it is full.",
        1024, 16, 100000, "entries");

    public static readonly Tunable<int> SamiSemanticSnapshotTtlMinutes = Int(
        "sami.semantic_snapshot_ttl_minutes", AreaSami, "Semantic index snapshot cache",
        "How long the loaded semantic index is kept before being re-read from the database.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> SamiSemanticFailureTtlSeconds = Int(
        "sami.semantic_failure_ttl_seconds", AreaSami, "Semantic index failure cache",
        "How long a failed index load is remembered before trying again.",
        45, 1, 3600, "seconds");

    public static readonly Tunable<int> SamiSemanticQueryCacheMinutes = Int(
        "sami.semantic_query_cache_minutes", AreaSami, "Semantic query vector cache",
        "How long the embedding of a learner question is cached.",
        30, 1, 1440, "minutes");

    // ── Persona (code-only knob found outside the backlog) ──────────────────────
    public static readonly Tunable<string> SamiPersonaName = Text(
        "sami.persona_name", AreaSami, "Companion persona name",
        "The name the AI Learning Companion uses for itself in prompts and learner-facing text. The owner settled it as Sami; leave blank to reset to Sami.",
        "Sami", configKey: "Companion:PersonaName");
}
