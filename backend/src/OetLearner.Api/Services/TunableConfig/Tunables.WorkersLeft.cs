namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Worker leftovers (wave 2): start-up delays, small recheck intervals, per-pass batch caps and the short caches that were still
/// code-only after wave 1. Every default equals the value the code carried before. The fail-closed remote-job bounds
/// (switch cache, stale limit, credential cache) have narrow ranges on purpose. Start-up delays are read once when the worker starts
/// and so apply after the next restart; everything else applies within about 20 seconds.
/// </summary>
public static partial class Tunables
{
    private const string AreaWorkersLeft = "Workers and jobs (more)";

    public static readonly Tunable<int> WorkerLeftAuthRetentionStartDelaySeconds = Int(
        "worker.auth_retention_start_delay_seconds", AreaWorkersLeft, "Auth retention: start delay",
        "Wait after startup before the first auth data clean-up (so it does not collide with migrations and warm-up). Read once when the worker starts, so it applies after the next restart.",
        60, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftCreditCostRefreshSeconds = Int(
        "worker.credit_cost_refresh_seconds", AreaWorkersLeft, "AI credit prices: reload interval",
        "How often each process re-reads the AI credit price table (an unreadable table keeps the last prices and never blocks a debit).",
        20, 5, 3600, "seconds");

    public static readonly Tunable<int> WorkerLeftBillingReconOffRecheckMinutes = Int(
        "worker.billing_recon_off_recheck_minutes", AreaWorkersLeft, "Billing reconciliation: re-check while off",
        "While billing reconciliation is switched off, how often the worker looks again so turning it back on does not wait a whole interval.",
        5, 1, 120, "minutes");

    public static readonly Tunable<int> WorkerLeftChurnStartDelaySeconds = Int(
        "worker.churn_start_delay_seconds", AreaWorkersLeft, "Churn scoring: start delay",
        "Wait after startup before the first churn scoring pass (staggers it behind the metrics roll-up). Read once when the worker starts, so it applies after the next restart.",
        30, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftExperimentStartDelaySeconds = Int(
        "worker.experiment_start_delay_seconds", AreaWorkersLeft, "Experiment conversions: start delay",
        "Wait after startup before the first experiment conversion pass. Read once when the worker starts, so it applies after the next restart.",
        90, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftFxStartDelaySeconds = Int(
        "worker.fx_start_delay_seconds", AreaWorkersLeft, "Exchange rates: start delay",
        "Wait after startup before the first exchange-rate refresh. Read once when the worker starts, so it applies after the next restart.",
        60, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftRetentionDispatchStartDelaySeconds = Int(
        "worker.retention_dispatch_start_delay_seconds", AreaWorkersLeft, "Retention actions: start delay",
        "Wait after startup before the first retention action dispatch. Read once when the worker starts, so it applies after the next restart.",
        120, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftUsageForecastStartDelaySeconds = Int(
        "worker.usage_forecast_start_delay_seconds", AreaWorkersLeft, "Usage forecast: start delay",
        "Wait after startup before the first usage forecast. Read once when the worker starts, so it applies after the next restart.",
        45, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftWebhookPiiStartDelaySeconds = Int(
        "worker.webhook_pii_start_delay_seconds", AreaWorkersLeft, "Webhook PII clean-up: start delay",
        "Wait after startup before the first webhook personal-data clean-up. Read once when the worker starts, so it applies after the next restart.",
        180, 0, 7200, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftDataRetentionStartDelaySeconds = Int(
        "worker.data_retention_start_delay_seconds", AreaWorkersLeft, "Data retention: start delay",
        "Wait after startup (so migrations finish first) before the first data retention sweep. Read once when the worker starts, so it applies after the next restart.",
        120, 0, 7200, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftListeningRemarkStartDelaySeconds = Int(
        "worker.listening_remark_start_delay_seconds", AreaWorkersLeft, "Listening re-mark: start delay",
        "Wait after startup before the authored-answer re-mark pass looks at its switch. Read once when the worker starts, so it applies after the next restart.",
        240, 0, 7200, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftListeningBackfillStartDelaySeconds = Int(
        "worker.listening_backfill_start_delay_seconds", AreaWorkersLeft, "Listening backfill: start delay",
        "Wait after startup before the Listening v2 backfill touches the database. Read once when the worker starts, so it applies after the next restart.",
        15, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftPartitionStartDelaySeconds = Int(
        "worker.partition_start_delay_seconds", AreaWorkersLeft, "Partition maintenance: start delay",
        "Wait after startup before the first database partition maintenance pass. Read once when the worker starts, so it applies after the next restart.",
        60, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftReadingRemarkStartDelaySeconds = Int(
        "worker.reading_remark_start_delay_seconds", AreaWorkersLeft, "Reading re-mark: start delay",
        "Wait after startup before the authored-answer re-mark pass looks at its switch. Read once when the worker starts, so it applies after the next restart.",
        360, 0, 7200, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftRemoteShadowStartDelaySeconds = Int(
        "worker.remote_shadow_start_delay_seconds", AreaWorkersLeft, "Remote job shadow compare: start delay",
        "Wait after startup before the first remote-job shadow comparison. Read once when the worker starts, so it applies after the next restart.",
        45, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftRemoteBootStartDelaySeconds = Int(
        "worker.remote_boot_start_delay_seconds", AreaWorkersLeft, "Remote jobs boot check: start delay",
        "Wait after startup before the remote-job start-up bookkeeping runs. Read once when the worker starts, so it applies after the next restart.",
        25, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftWritingPaperStartDelaySeconds = Int(
        "worker.writing_paper_start_delay_seconds", AreaWorkersLeft, "Paper-Based Writing workers: start delay",
        "Wait after startup before the Paper-Based Writing background workers start. Changes no grading rule. Read once when the worker starts, so it applies after the next restart.",
        120, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftUbagSyncStartDelaySeconds = Int(
        "worker.ubag_sync_start_delay_seconds", AreaWorkersLeft, "UBAG model sync: start delay",
        "Wait after startup (to let the app and UBAG come up) before the first model sync. Read once when the worker starts, so it applies after the next restart.",
        10, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftUbagSyncIntervalSeconds = Int(
        "worker.ubag_sync_interval_seconds", AreaWorkersLeft, "UBAG model sync: interval",
        "How often the UBAG model list is synced.",
        60, 10, 86400, "seconds");

    public static readonly Tunable<int> WorkerLeftSeedStartupDelaySeconds = Int(
        "worker.seed_startup_delay_seconds", AreaWorkersLeft, "Start-up seeders: wait for the database",
        "Wait after startup, for the database to be ready, before the assistant, Antigravity, Speaking AI route and UBAG seeders run. Read once when the worker starts, so it applies after the next restart.",
        5, 0, 300, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftStuckJobSweepBatch = Int(
        "worker.stuck_job_sweep_batch", AreaWorkersLeft, "Stuck jobs recovered per sweep",
        "Most stuck Processing jobs one sweep recovers (oldest first); the next sweep takes the rest.",
        200, 10, 5000, "jobs");

    public static readonly Tunable<int> WorkerLeftRemoteFlagsCacheSeconds = Int(
        "worker.remote_flags_cache_seconds", AreaWorkersLeft, "Remote job switches: cache time",
        "How long each process reuses the remote-job on/off switches before it reads them again. Shorter = a switch change (including the kill switch) is felt sooner but the database is read more often.",
        5, 1, 30, "seconds");

    public static readonly Tunable<int> WorkerLeftRemoteFlagsMaxStaleSeconds = Int(
        "worker.remote_flags_max_stale_seconds", AreaWorkersLeft, "Remote job switches: trust an old answer for",
        "If the database cannot be read, the last known switches are trusted for at most this long, then every remote-job switch turns OFF (fail closed). Lower fails closed sooner; do not raise it above what you are willing to run on stale switches.",
        60, 5, 600, "seconds");

    public static readonly Tunable<int> WorkerLeftRemoteAuthCacheSeconds = Int(
        "worker.remote_auth_cache_seconds", AreaWorkersLeft, "Remote worker credential cache time",
        "How long a verified remote-worker credential is reused on the heartbeat routes. The presented secret is always re-verified; this is the longest a revoked or rotated credential could still pass a heartbeat. Keep it short.",
        5, 1, 30, "seconds");

    public static readonly Tunable<int> WorkerLeftPronunciationCredentialCacheSeconds = Int(
        "worker.pronunciation_credential_cache_seconds", AreaWorkersLeft, "Pronunciation credentials: cache time",
        "How long the resolved pronunciation provider credential is reused before the database is read again. A key rotation is felt after at most this long.",
        30, 1, 600, "seconds");

    public static readonly Tunable<int> WorkerLeftConversationOptionsCacheSeconds = Int(
        "worker.conversation_options_cache_seconds", AreaWorkersLeft, "Conversation settings: cache time",
        "How long the merged conversation settings are reused before the database is read again. A settings change is felt after at most this long.",
        30, 1, 600, "seconds");

    public static readonly Tunable<int> WorkerLeftUserCacheStartDelaySeconds = Int(
        "worker.user_cache_start_delay_seconds", AreaWorkersLeft, "User cache switch: start delay",
        "Wait after startup before the user cache switch worker first reads its setting. Read once when the worker starts, so it applies after the next restart.",
        5, 0, 300, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftUserCacheReadTimeoutSeconds = Int(
        "worker.user_cache_read_timeout_seconds", AreaWorkersLeft, "User cache switch: read timeout",
        "Time one read of the user cache switch may take before it is skipped for this poll.",
        5, 1, 60, "seconds");

    public static readonly Tunable<int> WorkerLeftVocabAudioStartDelaySeconds = Int(
        "worker.vocab_audio_start_delay_seconds", AreaWorkersLeft, "Vocabulary audio sweep: start delay",
        "Wait after startup before the first vocabulary audio reconciliation sweep. Read once when the worker starts, so it applies after the next restart.",
        30, 0, 3600, "seconds", restartRequired: true);

    public static readonly Tunable<int> WorkerLeftVocabAudioRateLimitRequeueSeconds = Int(
        "worker.vocab_audio_rate_limit_requeue_seconds", AreaWorkersLeft, "Vocabulary audio: re-queue after a rate limit",
        "Wait before a job that hit a provider rate limit (HTTP 429) is put back on the queue (without counting an attempt).",
        5, 1, 300, "seconds");

    public static readonly Tunable<int> WorkerLeftVocabAudioResumeBatch = Int(
        "worker.vocab_audio_resume_batch", AreaWorkersLeft, "Vocabulary audio: terms resumed per batch",
        "Most terms of one interrupted recall-audio batch that are re-queued in one resume pass.",
        10000, 100, 100000, "terms");

    public static readonly Tunable<int> WorkerLeftLiveKitReadinessBatch = Int(
        "worker.livekit_readiness_batch", AreaWorkersLeft, "LiveKit recordings checked per pass",
        "Most still-processing LiveKit recordings the readiness worker checks in one pass.",
        10, 1, 200, "recordings");

    public static readonly Tunable<int> WorkerLeftTutorRoomBatch = Int(
        "worker.tutor_room_batch", AreaWorkersLeft, "Tutor rooms handled per pass",
        "Most private-Speaking bookings the tutor room lifecycle worker provisions or closes in one pass (soonest first).",
        250, 10, 5000, "bookings");

    public static readonly Tunable<int> WorkerLeftExamAutoAdvanceBatch = Int(
        "worker.exam_auto_advance_batch", AreaWorkersLeft, "Speaking exams advanced per pass",
        "Most active Speaking exam sessions the auto-advance worker examines in one pass (oldest update first).",
        500, 10, 10000, "sessions");
}
