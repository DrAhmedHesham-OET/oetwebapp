namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Placement assessment tunables (backlog PL-01..PL-08). One file per area; see <see cref="Tunables"/>.
/// Defaults equal the values that were fixed in code before the owner directive of 2026-10-23. The engine's scoring,
/// routing, block sizes and claims policy are not tunables and stay in code.
/// </summary>
public static partial class Tunables
{
    private const string AreaPlacement = "Placement";

    private static readonly string[] PlacementEfforts = ["low", "medium", "high", "xhigh", "max"];

    // The second rater (GLM) exposes the same three efforts its live check has always accepted.
    private static readonly string[] PlacementSecondRaterEfforts = ["low", "high", "max"];

    // ── AI raters (PL-01) ─────────────────────────────────────────────────────

    public static readonly Tunable<string> PlacementRatingModel = Text(
        "placement.rating_model", AreaPlacement, "Rater model",
        "Model on the OpenCode subscription that rates every Writing response and every Speaking report (default DeepSeek V4.1 Flash). Fixed here rather than read from the provider row, so changing the row's default never changes who rates.",
        "deepseek-v4.1-flash");

    public static readonly Tunable<string> PlacementRatingEffort = Choice(
        "placement.rating_effort", AreaPlacement, "Rater reasoning effort",
        "Reasoning effort requested from the rater model. Use only an effort the live check showed the model accepts.",
        "max", PlacementEfforts);

    public static readonly Tunable<string> PlacementListenerModel = Text(
        "placement.listener_model", AreaPlacement, "Listener model",
        "Audio-capable model that listens to a Speaking recording and writes the structured listening report (default MiMo V2.6 Flash). The rater model cannot hear audio.",
        "mimo-v2.6-flash");

    public static readonly Tunable<string> PlacementListenerBackupModel = Text(
        "placement.listener_backup_model", AreaPlacement, "Listener backup model",
        "Audio-capable model tried in the same run when the listener model gives no usable report (default MiMo V2.5).",
        "mimo-v2.5");

    public static readonly Tunable<string> PlacementListenerEffort = Choice(
        "placement.listener_effort", AreaPlacement, "Listener reasoning effort",
        "Reasoning effort requested from the listener models.",
        "max", PlacementEfforts);

    public static readonly Tunable<bool> PlacementSecondRaterEnabled = Bool(
        "placement.second_rater_enabled", AreaPlacement, "Second rater when the rater fails",
        "On: when the rater model cannot return a readable rating, the second rater rates the identical prompt before the response is held for the automatic retry. It never hears audio.",
        true);

    public static readonly Tunable<string> PlacementSecondRaterModel = Text(
        "placement.second_rater_model", AreaPlacement, "Second rater model",
        "Model on the OpenCode subscription that rates the same text when the rater model fails (default GLM-5.3 Flash). Text only; it never hears audio.",
        "glm-5.3-flash");

    public static readonly Tunable<string> PlacementSecondRaterEffort = Choice(
        "placement.second_rater_effort", AreaPlacement, "Second rater reasoning effort",
        "Reasoning effort requested from the second rater model. Use only an effort the live check showed the model accepts.",
        "max", PlacementSecondRaterEfforts);

    public static readonly Tunable<string> PlacementAudioFallbackModel = Text(
        "placement.audio_fallback_model", AreaPlacement, "Audio proof model",
        "Model used by the admin audio proof when the OpenAI audio provider row has no default model of its own. Never part of the production chain.",
        "gpt-audio-1.5");

    // ── Rating call budgets and deadlines (PL-02) ─────────────────────────────

    public static readonly Tunable<double> PlacementRatingTemperature = Decimal(
        "placement.rating_temperature", AreaPlacement, "Rating temperature",
        "Sampling temperature of the placement rating and listening calls.",
        0.2, 0, 1);

    public static readonly Tunable<int> PlacementSpeakingMaxTokens = Int(
        "placement.speaking_max_tokens", AreaPlacement, "Speaking rating answer length",
        "Output-length parameter for the Speaking rating call. It includes the model's own reasoning tokens, so it is far above what the JSON itself needs.",
        6000, 1000, 64000, "tokens");

    public static readonly Tunable<int> PlacementWritingMaxTokens = Int(
        "placement.writing_max_tokens", AreaPlacement, "Writing rating answer length",
        "Output-length parameter for the Writing rating call (includes reasoning tokens).",
        4000, 1000, 64000, "tokens");

    public static readonly Tunable<int> PlacementListenMaxTokens = Int(
        "placement.listen_max_tokens", AreaPlacement, "Listening report answer length",
        "Output-length parameter for the Speaking listening call (includes reasoning tokens).",
        2500, 500, 32000, "tokens");

    public static readonly Tunable<int> PlacementListenDeadlineSeconds = Int(
        "placement.listen_deadline_seconds", AreaPlacement, "Listening call deadline",
        "Time limit for ONE listening attempt. A listener that takes longer is treated like one that is down and the backup model starts. Listening normally answers in under 10 seconds.",
        120, 20, 900, "seconds");

    public static readonly Tunable<int> PlacementRatingDeadlineSeconds = Int(
        "placement.rating_deadline_seconds", AreaPlacement, "Rating call deadline",
        "Time limit for ONE rating attempt. A provider that takes longer is treated like one that is down: the second rater or the automatic retry starts instead of the candidate waiting on a stuck call.",
        240, 30, 1200, "seconds");

    public static readonly Tunable<int> PlacementQuickRetrySeconds = Int(
        "placement.quick_retry_seconds", AreaPlacement, "Quick retry delay",
        "Wait before the one quick second try, inside the same attempt, after a failure that proves the call never finished (gateway busy, failed call, empty reply).",
        20, 1, 300, "seconds");

    public static readonly Tunable<int> PlacementProviderGate = Int(
        "placement.provider_gate", AreaPlacement, "Parallel rating calls",
        "Most provider calls in flight per process, so a burst of submissions cannot starve the platform's other AI traffic. Applies after the next restart.",
        3, 1, 16, "calls", restartRequired: true);

    public static readonly Tunable<int> PlacementMaxCandidateTextChars = Int(
        "placement.max_candidate_text_chars", AreaPlacement, "Longest candidate text rated",
        "A candidate's Writing text longer than this is cut to it before it is sent to the rater.",
        10000, 1000, 50000, "characters");

    // ── Productive service timing (PL-03) ─────────────────────────────────────

    public static readonly Tunable<int> PlacementInFlightStaleMinutes = Int(
        "placement.in_flight_stale_minutes", AreaPlacement, "Rating marker stale after",
        "A rating marker older than this belongs to a rating that died with its process. Keep it longer than a rating call's deadline plus a wait at the parallel-call gate, or a queued rating may be started (and billed) twice.",
        12, 6, 240, "minutes");

    public static readonly Tunable<int> PlacementMaxAssessingMinutes = Int(
        "placement.max_assessing_minutes", AreaPlacement, "Longest 'being assessed' wait",
        "How long a submitted task may wait for its automated rating before the sweep stops waiting on it, so a response is never 'being assessed' forever.",
        30, 5, 1440, "minutes");

    public static readonly Tunable<int> PlacementSweepRestartMinutes = Int(
        "placement.sweep_restart_minutes", AreaPlacement, "Restart a lost rating after",
        "A submitted task with no rating after this long (and nothing in flight here) is restarted by the sweep. Keep it longer than a rating call's deadline.",
        12, 6, 240, "minutes");

    public static readonly Tunable<int> PlacementRatingRetryMinutes = Int(
        "placement.rating_retry_minutes", AreaPlacement, "Automatic retry interval",
        "After a temporary provider error the rating sweep retries the held task every this many minutes.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> PlacementRatingRetryWindowDays = Int(
        "placement.rating_retry_window_days", AreaPlacement, "Automatic retry window",
        "How long a held task keeps being retried automatically. After it, the task ends as a plain technical outcome that the candidate can retry with one button at no cost (never a person's queue). Owner brief 2 Dec 2026: retries are bounded.",
        7, 1, 3650, "days");

    public static readonly Tunable<int> PlacementRatingFastAttempts = Int(
        "placement.rating_fast_attempts", AreaPlacement, "Fast automatic retries",
        "How many automatic attempts run at the normal retry interval before the retries slow down to the slow interval.",
        8, 1, 200, "attempts");

    public static readonly Tunable<int> PlacementRatingSlowRetryMinutes = Int(
        "placement.rating_slow_retry_minutes", AreaPlacement, "Slow retry interval",
        "After the fast attempts, a held task is retried every this many minutes until the retry window ends, so a long provider outage does not hammer the provider.",
        60, 1, 1440, "minutes");

    public static readonly Tunable<int> PlacementResultsTargetMinutes = Int(
        "placement.results_target_minutes", AreaPlacement, "Results service target",
        "The target the candidate is shown: results expected within this many minutes of the final submission (or of the stand-alone skill's submission). The countdown runs from a persisted server deadline, so a refresh or a new sign-in never restarts it. When it passes with the result not ready, the screen says the result is delayed and the automatic recovery goes on.",
        20, 1, 240, "minutes");

    public static readonly Tunable<int> PlacementLegacyRecoveryDays = Int(
        "placement.legacy_recovery_days", AreaPlacement, "Old queued attempts: recovery window",
        "Attempts started within this many days that were left 'queued' by the retired review step are assessed automatically after each release, once (the rating is repeated with the saved response, with no new test and no extra credit).",
        90, 1, 365, "days");

    public static readonly Tunable<double> PlacementSpeakingMinSeconds = Decimal(
        "placement.speaking_min_seconds", AreaPlacement, "Shortest assessable recording",
        "A Speaking recording shorter than this has nothing to assess and gets a plain 'could not be assessed' outcome. Anything longer is assessed, however short or weak.",
        1.0, 0.1, 10, "seconds");

    public static readonly Tunable<double> PlacementSpeakingMinSpeechShare = Decimal(
        "placement.speaking_min_speech_share", AreaPlacement, "Least speech in a recording",
        "When the server can measure it, a recording whose share of speech is below this has no speech to assess and gets a plain 'could not be assessed' outcome.",
        0.08, 0, 0.5);

    public static readonly Tunable<int> PlacementMaxDraftChars = Int(
        "placement.max_draft_chars", AreaPlacement, "Longest Writing draft",
        "Longest Writing draft or submission text the server accepts.",
        20000, 1000, 100000, "characters");

    // ── Workers (PL-04) ───────────────────────────────────────────────────────

    public static readonly Tunable<int> PlacementAlertInitialMinutes = Int(
        "placement.alert_initial_minutes", AreaPlacement, "Alert worker: first pass after boot",
        "Wait after startup before the first launch-alert pass.",
        3, 1, 60, "minutes");

    public static readonly Tunable<int> PlacementAlertPassMinutes = Int(
        "placement.alert_pass_minutes", AreaPlacement, "Alert worker: pass interval",
        "How often the placement launch alert rules are evaluated and critical ones sent to the admins.",
        5, 1, 240, "minutes");

    public static readonly Tunable<int> PlacementAudioCatalogInitialSeconds = Int(
        "placement.audio_catalog_initial_seconds", AreaPlacement, "Audio index: first read after boot",
        "Wait after startup before the first read of the shared audio index.",
        20, 1, 600, "seconds");

    public static readonly Tunable<int> PlacementAudioCatalogRefreshMinutes = Int(
        "placement.audio_catalog_refresh_minutes", AreaPlacement, "Audio index: refresh interval",
        "How often each server re-reads the shared audio index so an approved clip reaches both blue/green slots.",
        5, 1, 240, "minutes");

    public static readonly Tunable<int> PlacementExposureInitialSeconds = Int(
        "placement.exposure_initial_seconds", AreaPlacement, "Exposure ledger: first rebuild after boot",
        "Wait after startup before the first item-exposure rebuild.",
        45, 1, 600, "seconds");

    public static readonly Tunable<int> PlacementExposureRefreshMinutes = Int(
        "placement.exposure_refresh_minutes", AreaPlacement, "Exposure ledger: rebuild interval",
        "How often the item-exposure ledger is rebuilt from persisted attempts.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> PlacementExposureWindowDays = Int(
        "placement.exposure_window_days", AreaPlacement, "Exposure window",
        "Attempts started in this many days count towards item exposure.",
        60, 7, 365, "days");

    public static readonly Tunable<int> PlacementRatingSweepInitialMinutes = Int(
        "placement.rating_sweep_initial_minutes", AreaPlacement, "Rating sweep: first pass after boot",
        "Wait after startup before the first rating sweep.",
        2, 1, 60, "minutes");

    public static readonly Tunable<int> PlacementRatingSweepMinutes = Int(
        "placement.rating_sweep_minutes", AreaPlacement, "Rating sweep: interval",
        "How often the sweep restarts lost ratings and retries held ones that are due.",
        2, 1, 240, "minutes");

    public static readonly Tunable<int> PlacementRetentionInitialMinutes = Int(
        "placement.retention_initial_minutes", AreaPlacement, "Retention sweep: first pass after boot",
        "Wait after startup before the first retention sweep.",
        5, 1, 120, "minutes");

    public static readonly Tunable<int> PlacementRetentionSweepHours = Int(
        "placement.retention_sweep_hours", AreaPlacement, "Retention sweep: interval",
        "How often old recordings are expired and stale sessions pruned (the retention period itself is the Placement runtime setting).",
        12, 1, 168, "hours");

    // ── Readiness gate (PL-05) ────────────────────────────────────────────────

    public static readonly Tunable<bool> PlacementReadinessGateEnabled = Bool(
        "placement.readiness_gate_enabled", AreaPlacement, "Item-bank readiness gate",
        "On: new attempts start only when the item bank is the approved, checksum-verified bank with every band deliverable. Turning it off lets attempts start on an unverified bank (rollback path only).",
        true, configKey: "ASSESSMENT_READINESS_GATE");

    // ── Limits (PL-06) ────────────────────────────────────────────────────────

    public static readonly Tunable<int> PlacementMaxRecordingMb = Int(
        "placement.max_recording_mb", AreaPlacement, "Largest Speaking recording",
        "Largest Speaking recording the server accepts.",
        20, 1, 100, "MB");

    public static readonly Tunable<int> PlacementMaxInlineAudioMb = Int(
        "placement.max_inline_audio_mb", AreaPlacement, "Largest recording rated automatically",
        "A recording larger than this is not sent to the listener model; it gets a plain 'could not be assessed' outcome and the candidate is asked to record a shorter answer.",
        14, 1, 50, "MB");

    // ── Ops alert thresholds (PL-07) ──────────────────────────────────────────

    public static readonly Tunable<double> PlacementErrorRateAlertPercent = Decimal(
        "placement.error_rate_alert_percent", AreaPlacement, "Alert: server error rate",
        "Raise the alert when more than this share of requests in the last 10 minutes failed with a server error.",
        2.0, 0.1, 100, "%");

    public static readonly Tunable<int> PlacementErrorRateMinRequests = Int(
        "placement.error_rate_min_requests", AreaPlacement, "Alert: server errors, minimum requests",
        "Fewest requests in 10 minutes before the error-rate alert can fire.",
        10, 1, 10000, "requests");

    public static readonly Tunable<double> PlacementMediaRateAlertPercent = Decimal(
        "placement.media_rate_alert_percent", AreaPlacement, "Alert: audio failure rate",
        "Raise the alert when more than this share of delivered units in the last 15 minutes had a technical audio failure.",
        5.0, 0.1, 100, "%");

    public static readonly Tunable<int> PlacementMediaRateMinUnits = Int(
        "placement.media_rate_min_units", AreaPlacement, "Alert: audio failures, minimum units",
        "Fewest delivered units in 15 minutes before the audio-failure alert can fire.",
        20, 1, 10000, "units");

    public static readonly Tunable<int> PlacementRejectedUploadCluster = Int(
        "placement.rejected_upload_cluster", AreaPlacement, "Alert: rejected uploads",
        "Raise the alert when this many recordings were rejected for their format in 15 minutes.",
        3, 1, 1000, "uploads");

    public static readonly Tunable<int> PlacementNotReadyRepeat = Int(
        "placement.not_ready_repeat", AreaPlacement, "Alert: engine not ready",
        "Raise the alert when the engine answered 'not ready' this many times in 10 minutes.",
        3, 1, 1000, "times");

    public static readonly Tunable<double> PlacementCostSpikeFactor = Decimal(
        "placement.cost_spike_factor", AreaPlacement, "Alert: cost spike factor",
        "Raise the alert when the last 24 hours cost more than this many times the previous 14 days per completed attempt.",
        2.0, 1.1, 100, "x");

    public static readonly Tunable<int> PlacementCostSpikeMinAttempts = Int(
        "placement.cost_spike_min_attempts", AreaPlacement, "Alert: cost spike, minimum attempts",
        "Fewest completed attempts in each period before the cost-spike alert can fire.",
        5, 1, 1000, "attempts");

    public static readonly Tunable<int> PlacementPendingWindowDays = Int(
        "placement.pending_window_days", AreaPlacement, "Alert: pending look-back",
        "Pending ratings older than this are not counted by the pending-rating alert.",
        3, 1, 90, "days");

    public static readonly Tunable<int> PlacementPendingWarningMinutes = Int(
        "placement.pending_warning_minutes", AreaPlacement, "Alert: pending warning age",
        "A pending rating older than this raises a warning (critical comes at the longest 'being assessed' wait).",
        10, 1, 1440, "minutes");

    // ── Cost and abuse controls (spec C-01 / C-02, 1 Dec 2026) ────────────────
    // Spend lines are ALERT ONLY: they never stop, delay or downgrade a rating (owner directive: no AI token quotas).

    public static readonly Tunable<double> PlacementSpendAlertDayUsd = Decimal(
        "placement.spend_alert_day_usd", AreaPlacement, "Alert: placement AI spend per day",
        "Alert the admins when the placement AI spend recorded today (the UTC day so far) reaches this many US dollars. 0 switches the alert off (default). Alert only: it never stops or delays a rating.",
        0.0, 0.0, 100000.0, "USD");

    public static readonly Tunable<double> PlacementSpendAlertMonthUsd = Decimal(
        "placement.spend_alert_month_usd", AreaPlacement, "Alert: placement AI spend per month",
        "Alert the admins when the placement AI spend recorded this month (the UTC month so far) reaches this many US dollars. 0 switches the alert off (default). Alert only: it never stops or delays a rating.",
        0.0, 0.0, 1000000.0, "USD");

    public static readonly Tunable<int> PlacementMaxStartsPer24h = Int(
        "placement.max_starts_per_24h", AreaPlacement, "Attempts one learner may start per 24 hours",
        "Abuse protection: the most placement attempts one learner may START in a rolling 24 hours. 0 means unlimited (default); set a number only after the owner has approved it from the Cost report. Resuming an unfinished attempt is never counted, and a retake after the 24 hours is always allowed.",
        0, 0, 100, "attempts");

    public static readonly Tunable<int> PlacementCostProjectionMinAttempts = Int(
        "placement.cost_projection_min_attempts", AreaPlacement, "Cost report: attempts needed for reliable figures",
        "Fewest completed attempts in the last 30 days before the cost report treats its averages, 95th percentiles and projections as reliable. Below this it still shows the figures but says there is not enough data.",
        20, 1, 10000, "attempts");

    public static readonly Tunable<double> PlacementAiFailureAlertPercent = Decimal(
        "placement.ai_failure_alert_percent", AreaPlacement, "Alert: AI call failure share",
        "Raise the alert when at least this share of the placement AI calls in the last 24 hours failed.",
        25.0, 1.0, 100.0, "%");

    public static readonly Tunable<int> PlacementAiFailureMinCalls = Int(
        "placement.ai_failure_min_calls", AreaPlacement, "Alert: AI failures, minimum calls",
        "Fewest placement AI calls in 24 hours before the failure-share alert can fire.",
        4, 1, 10000, "calls");

    // ── Audio studio (PL-08) ──────────────────────────────────────────────────

    public static readonly Tunable<int> PlacementStudioGapMs = Int(
        "placement.studio_gap_ms", AreaPlacement, "Audio studio: pause between lines",
        "Silence inserted between the spoken lines of one generated listening clip.",
        350, 0, 5000, "milliseconds");

    public static readonly Tunable<int> PlacementStudioTailMs = Int(
        "placement.studio_tail_ms", AreaPlacement, "Audio studio: silence after the last word",
        "Silence added at the end of every generated clip so the last word is never cut off by the player. Default 400, valid 0 to 3000.",
        400, 0, 3000, "milliseconds");

    public static readonly Tunable<int> PlacementStudioMaxSegments = Int(
        "placement.studio_max_segments", AreaPlacement, "Audio studio: lines per clip",
        "Most spoken lines one generated listening clip may have.",
        24, 1, 200, "lines");

    public static readonly Tunable<int> PlacementStudioMaxSegmentChars = Int(
        "placement.studio_max_segment_chars", AreaPlacement, "Audio studio: line length",
        "Longest single line sent to the voice provider; a longer line is cut to it.",
        700, 100, 5000, "characters");

    public static readonly Tunable<int> PlacementStudioMaxBulkBatch = Int(
        "placement.studio_max_bulk_batch", AreaPlacement, "Audio studio: clips per bulk run",
        "Most clips made in one bulk 'make every missing clip' run (the run is repeated until none are missing).",
        3, 1, 20, "clips");

    // ── Audio studio: generation quality and the automatic quality gate (specification of 1 Dec 2026, L-01 / L-02) ──
    // Admin controls only; none of them approves a clip. A person still listens to every new clip and approves it.

    private static readonly string[] PlacementStudioFormats = ["pcm_24000", "pcm_44100"];

    public static readonly Tunable<string> PlacementStudioOutputFormat = Choice(
        "placement.studio_output_format", AreaPlacement, "Audio studio: recording quality",
        "Format requested from the voice provider for NEW clips. pcm_24000 is a compact 24 kHz recording (about 2.9 MB a minute). pcm_44100 is full 44.1 kHz quality (about 5.3 MB a minute) and is allowed only on higher ElevenLabs plans: when the account refuses it the studio falls back to 24 kHz by itself and records which one it used. Bigger files take longer to load on a slow connection. Default pcm_24000.",
        "pcm_24000", PlacementStudioFormats);

    public static readonly Tunable<string> PlacementStudioModelId = Text(
        "placement.studio_model_id", AreaPlacement, "Audio studio: voice model",
        "Voice model used for NEW clips (for example eleven_multilingual_v2). Leave blank to use the model saved under Admin > Voice design. The model must accept the voice settings saved there; a request the provider refuses shows the provider's message.",
        "");

    public static readonly Tunable<int> PlacementAudioQcMinWpm = Int(
        "placement.audio_qc_min_wpm", AreaPlacement, "Audio check: slowest pace",
        "A clip that speaks slower than this many words a minute (between its first and last sound) gets a warning for the reviewer. Default 70, valid 30 to 200.",
        70, 30, 200, "words a minute");

    public static readonly Tunable<int> PlacementAudioQcMaxWpm = Int(
        "placement.audio_qc_max_wpm", AreaPlacement, "Audio check: fastest pace",
        "A clip that speaks faster than this many words a minute gets a warning for the reviewer. Default 200, valid 100 to 400.",
        200, 100, 400, "words a minute");

    public static readonly Tunable<int> PlacementAudioQcMaxPauseMs = Int(
        "placement.audio_qc_max_pause_ms", AreaPlacement, "Audio check: longest pause",
        "A silence longer than this inside a clip gets a warning. The pause the studio puts between lines is set separately (Audio studio: pause between lines). Default 2000, valid 300 to 10000.",
        2000, 300, 10000, "milliseconds");

    public static readonly Tunable<int> PlacementAudioQcMaxEdgeSilenceMs = Int(
        "placement.audio_qc_max_edge_silence_ms", AreaPlacement, "Audio check: longest start or end silence",
        "A clip that starts or ends with more silence than this gets a warning. Default 1500, valid 100 to 10000.",
        1500, 100, 10000, "milliseconds");

    public static readonly Tunable<int> PlacementAudioQcMinEndSilenceMs = Int(
        "placement.audio_qc_min_end_silence_ms", AreaPlacement, "Audio check: least silence after the last word",
        "A clip with less silence than this after its last sound gets an 'ends abruptly' warning. Default 20 (only a clip whose very last 20 ms still holds speech), valid 0 to 2000.",
        20, 0, 2000, "milliseconds");

    public static readonly Tunable<double> PlacementAudioQcSilenceDbfs = Decimal(
        "placement.audio_qc_silence_dbfs", AreaPlacement, "Audio check: level counted as silence",
        "A 20 ms stretch quieter than this counts as silence when the checks measure pauses and pace. Default -45, valid -80 to -20.",
        -45, -80, -20, "dBFS");

    public static readonly Tunable<double> PlacementAudioQcMinSpeechDbfs = Decimal(
        "placement.audio_qc_min_speech_dbfs", AreaPlacement, "Audio check: quietest speech",
        "A clip whose average speech level is below this gets a 'too quiet' warning. Default -32, valid -60 to -10.",
        -32, -60, -10, "dBFS");

    public static readonly Tunable<int> PlacementAudioQcMaxClippedSamples = Int(
        "placement.audio_qc_max_clipped_samples", AreaPlacement, "Audio check: most clipped samples",
        "A clip with more samples than this at the loudest possible level gets a 'may be distorted' warning. Default 20, valid 0 to 100000.",
        20, 0, 100000, "samples");

    public static readonly Tunable<double> PlacementAudioQcMaxLevelSpreadDb = Decimal(
        "placement.audio_qc_max_level_spread_db", AreaPlacement, "Audio check: largest volume gap between lines",
        "A conversation whose loudest and quietest lines differ by more than this gets an 'uneven volume' warning. Default 8, valid 1 to 30.",
        8, 1, 30, "dB");

    public static readonly Tunable<bool> PlacementStudioBulkIncludeShipped = Bool(
        "placement.studio_bulk_include_shipped", AreaPlacement, "Audio studio: bulk run replaces shipped recordings too",
        "Off (default): the bulk 'make every clip' run makes clips only for recordings that have no playable audio. On: it makes a clip for every recording that has no approved clip yet, including the recordings that already ship a recording (the 'replace all audio' run). The run never approves anything: a person listens to each clip and approves it, and until then the shipped recording keeps serving.",
        false);
}
