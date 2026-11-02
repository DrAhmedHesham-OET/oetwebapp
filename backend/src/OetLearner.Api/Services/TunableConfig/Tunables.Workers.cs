namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Background workers and jobs (backlog WK-01 .. WK-11). Every worker loop reads its interval, batch size and thresholds from
/// here on EACH iteration, so an admin change applies within about 20 seconds without a restart (the few exceptions say so).
/// Defaults equal the values the code carried before 2026-10-23.
/// </summary>
public static partial class Tunables
{
    private const string AreaWorkers = "Workers and jobs";

    // ── WK-01 BackgroundJobProcessor ────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerJobClaimBatchSize = Int(
        "worker.job_claim_batch_size", AreaWorkers, "Jobs claimed per pass",
        "How many queued background jobs one process claims in a pass and runs one after another. Lower keeps bursts spread across processes.",
        20, 1, 100, "jobs");

    public static readonly Tunable<int> WorkerJobIdlePollSeconds = Int(
        "worker.job_idle_poll_seconds", AreaWorkers, "Job poll when idle",
        "Seconds between passes when the previous pass found no queued job.", 6, 1, 60, "seconds");

    public static readonly Tunable<int> WorkerJobBusyPollSeconds = Int(
        "worker.job_busy_poll_seconds", AreaWorkers, "Job poll when busy",
        "Seconds between passes when the previous pass ran jobs.", 2, 1, 30, "seconds");

    public static readonly Tunable<int> WorkerJobMaxRetries = Int(
        "worker.job_max_retries", AreaWorkers, "Job attempts before failing",
        "A failing background job is re-queued with growing delays until it has failed this many times, then it is marked failed and admins are alerted.",
        3, 1, 10, "attempts");

    public static readonly Tunable<int> WorkerJobRetryBackoffSeconds = Int(
        "worker.job_retry_backoff_seconds", AreaWorkers, "Job retry delay base",
        "Delay after a failure is this many seconds times 2 to the power of the failure count (5 s gives 10 s, 20 s ...).", 5, 1, 120, "seconds");

    public static readonly Tunable<int> WorkerJobMaxExecutionMinutes = Int(
        "worker.job_max_execution_minutes", AreaWorkers, "Longest a single job may run",
        "A job still running after this long is cancelled and retried, so one hung call cannot block every other job. The stuck-job threshold is kept above this automatically.",
        20, 1, 30, "minutes");

    public static readonly Tunable<int> WorkerJobStartStampMinutes = Int(
        "worker.job_start_stamp_minutes", AreaWorkers, "Claim re-check age",
        "A claimed job that waited at least this long behind slower jobs confirms it is still owned before it starts.", 5, 1, 10, "minutes");

    public static readonly Tunable<int> WorkerStuckJobSweepMinutes = Int(
        "worker.stuck_job_sweep_minutes", AreaWorkers, "Stuck-job sweep interval",
        "How often jobs left in Processing by a restart are looked for.", 5, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerStuckJobStaleMinutes = Int(
        "worker.stuck_job_stale_minutes", AreaWorkers, "Stuck-job age",
        "A job in Processing longer than this is presumed dead and re-queued. Never applied below the longest-job setting plus the re-check age.",
        30, 15, 240, "minutes");

    public static readonly Tunable<int> WorkerStuckJobRetryMaxAgeHours = Int(
        "worker.stuck_job_retry_max_age_hours", AreaWorkers, "Stuck-job retry cut-off",
        "A job stuck longer than this is failed without a retry or a learner notification.", 24, 1, 168, "hours");

    public static readonly Tunable<int> WorkerHourlyReconciliationMinutes = Int(
        "worker.hourly_reconciliation_minutes", AreaWorkers, "Subscription and reminder sweep interval",
        "How often the subscription lifecycle, review SLA alert, drip campaign and companion progress sweeps run.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> WorkerExpertAutoAssignSeconds = Int(
        "worker.expert_auto_assign_seconds", AreaWorkers, "Expert auto-assign interval",
        "How often waiting expert reviews are matched to experts.", 30, 5, 3600, "seconds");

    public static readonly Tunable<int> WorkerExpertSlaCheckSeconds = Int(
        "worker.expert_sla_check_seconds", AreaWorkers, "Expert SLA escalation interval",
        "How often expert reviews are checked for an SLA escalation.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WorkerReadinessRolloverHours = Int(
        "worker.readiness_rollover_hours", AreaWorkers, "Readiness rollover interval",
        "How often stale readiness snapshots of recently active learners are recomputed.", 24, 1, 168, "hours");

    public static readonly Tunable<int> WorkerReadinessStaleHours = Int(
        "worker.readiness_stale_hours", AreaWorkers, "Readiness snapshot age",
        "A readiness snapshot older than this is recomputed for learners who were recently active.", 24, 1, 168, "hours");

    public static readonly Tunable<int> WorkerReadinessActiveDays = Int(
        "worker.readiness_active_days", AreaWorkers, "Readiness active-learner window",
        "Only learners who finished an attempt within this many days get their readiness recomputed by the rollover.", 7, 1, 90, "days");

    public static readonly Tunable<int> WorkerReadinessRolloverBatch = Int(
        "worker.readiness_rollover_batch", AreaWorkers, "Readiness rollover batch",
        "Most learners looked at per rollover pass.", 100, 1, 1000, "learners");

    public static readonly Tunable<int> WorkerReadinessHistoryWeeks = Int(
        "worker.readiness_history_weeks", AreaWorkers, "Readiness history kept",
        "Weekly readiness history older than this is deleted.", 26, 4, 260, "weeks");

    public static readonly Tunable<int> WorkerSpeakingTranscriptionPollSeconds = Int(
        "worker.speaking_transcription_poll_seconds", AreaWorkers, "Speaking transcription poll",
        "Seconds between polls of the Speaking transcription queue (recorder-fallback sessions).", 10, 2, 300, "seconds");

    public static readonly Tunable<int> WorkerSpeakingTranscriptionRecoverySeconds = Int(
        "worker.speaking_transcription_recovery_seconds", AreaWorkers, "Speaking transcription recovery interval",
        "How often rows stuck mid-transcription by a dead process are put back in the queue.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WorkerSpeakingTranscriptionBatch = Int(
        "worker.speaking_transcription_batch", AreaWorkers, "Speaking transcriptions per poll",
        "Most queued Speaking recordings worked in one poll.", 5, 1, 50, "recordings");

    public static readonly Tunable<int> WorkerFreezeReconcileSeconds = Int(
        "worker.freeze_reconcile_seconds", AreaWorkers, "Freeze safety-net interval",
        "How often subscription freezes whose start or end job never ran are reconciled.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WorkerFreezeActivePauseCheckMinutes = Int(
        "worker.freeze_active_pause_check_minutes", AreaWorkers, "Frozen-account pause check interval",
        "How often every running freeze is checked for access added while it runs (for example a package granted by an administrator), so that new access is paused too. Purchases made by the candidate are paused straight away.", 15, 1, 240, "minutes");

    // ── WK-02 scheduling extras (billing dunning dispatch, Private Speaking sweeps) ────────────
    public static readonly Tunable<int> WorkerDunningDispatchMinutes = Int(
        "worker.dunning_dispatch_minutes", AreaWorkers, "Dunning retry dispatch interval",
        "How often due billing dunning retries are queued.", 5, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerDunningDispatchBatch = Int(
        "worker.dunning_dispatch_batch", AreaWorkers, "Dunning retries per dispatch",
        "Most due dunning attempts queued per dispatch.", 50, 1, 500, "attempts");

    public static readonly Tunable<int> WorkerPrivateSpeakingNoShowMinutes = Int(
        "worker.private_speaking_no_show_minutes", AreaWorkers, "Private Speaking no-show sweep",
        "How often Private Speaking sessions are checked for a no-show.", 5, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerPrivateSpeakingReminderMinutes = Int(
        "worker.private_speaking_reminder_minutes", AreaWorkers, "Private Speaking reminder sweep",
        "How often Private Speaking reminders are queued. Keep it well under the smallest reminder offset (15 minutes).", 2, 1, 10, "minutes");

    public static readonly Tunable<int> WorkerPrivateSpeakingReservationExpiryMinutes = Int(
        "worker.private_speaking_reservation_expiry_minutes", AreaWorkers, "Unpaid reservation expiry sweep",
        "How often unpaid Private Speaking reservations are expired.", 2, 1, 60, "minutes");

    // ── WK-03 auth data retention ──────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerAuthOtpRetentionDays = Int(
        "worker.auth_otp_retention_days", AreaWorkers, "Expired sign-in code retention",
        "Expired e-mail one-time codes are deleted this many days after they expire.", 30, 1, 365, "days");

    public static readonly Tunable<int> WorkerAuthRevokedRefreshRetentionDays = Int(
        "worker.auth_revoked_refresh_retention_days", AreaWorkers, "Revoked session retention",
        "Revoked refresh tokens are kept this long so replay detection keeps working, then deleted.", 14, 1, 365, "days");

    public static readonly Tunable<int> WorkerAuthRetentionBatchSize = Int(
        "worker.auth_retention_batch_size", AreaWorkers, "Auth retention batch",
        "Most rows deleted (or idle sessions revoked) per sweep, so a large backlog clears over several sweeps.", 500, 10, 10000, "rows");

    public static readonly Tunable<int> WorkerAuthRetentionSweepHours = Int(
        "worker.auth_retention_sweep_hours", AreaWorkers, "Auth retention sweep interval",
        "How often expired codes, revoked tokens and idle sessions are cleaned up.", 12, 1, 168, "hours");

    // ── WK-04 cleanup workers ──────────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerAdminUploadCleanupMinutes = Int(
        "worker.admin_upload_cleanup_minutes", AreaWorkers, "Admin upload cleanup interval",
        "How often incomplete admin uploads past their time limit are expired and their staging files removed.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> WorkerPartitionSweepHours = Int(
        "worker.partition_sweep_hours", AreaWorkers, "Table partition sweep interval",
        "How often monthly partitions of the high-volume event tables are created ahead of time.", 24, 1, 168, "hours");

    public static readonly Tunable<int> WorkerPartitionLookaheadMonths = Int(
        "worker.partition_lookahead_months", AreaWorkers, "Partitions created ahead",
        "How many months ahead event-table partitions are pre-created (the current month is always created).", 2, 1, 12, "months");

    public static readonly Tunable<int> WorkerConversationAudioSweepHours = Int(
        "worker.conversation_audio_sweep_hours", AreaWorkers, "Conversation audio cleanup interval",
        "How often conversation audio past its retention period is deleted.", 6, 1, 168, "hours");

    public static readonly Tunable<int> WorkerConversationAudioSweepBatch = Int(
        "worker.conversation_audio_sweep_batch", AreaWorkers, "Conversation audio per sweep",
        "Most conversation turns whose audio is deleted per sweep.", 500, 10, 5000, "turns");

    public static readonly Tunable<int> WorkerPronunciationAudioSweepHours = Int(
        "worker.pronunciation_audio_sweep_hours", AreaWorkers, "Pronunciation audio cleanup interval",
        "How often pronunciation recordings past their reap time are deleted.", 6, 1, 168, "hours");

    public static readonly Tunable<int> WorkerPronunciationAudioSweepBatch = Int(
        "worker.pronunciation_audio_sweep_batch", AreaWorkers, "Pronunciation audio per sweep",
        "Most pronunciation attempts whose audio is deleted per sweep.", 200, 10, 5000, "attempts");

    // ── WK-05 AI cost and credit workers ───────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerAiCostReportTickSeconds = Int(
        "worker.ai_cost_report_tick_seconds", AreaWorkers, "AI cost report check interval",
        "How often the daily AI cost report worker checks whether the report is due or a delivery needs a retry.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WorkerAiCostReportRetryDays = Int(
        "worker.ai_cost_report_retry_days", AreaWorkers, "AI cost report retry window",
        "Failed recipient deliveries of scheduled reports are retried for this many days.", 3, 1, 30, "days");

    public static readonly Tunable<int> WorkerAiCostReportRetryGapMinutes = Int(
        "worker.ai_cost_report_retry_gap_minutes", AreaWorkers, "AI cost report retry gap",
        "A failed recipient is retried no more often than this.", 15, 1, 1440, "minutes");

    public static readonly Tunable<int> WorkerAiCreditRenewalMinutes = Int(
        "worker.ai_credit_renewal_minutes", AreaWorkers, "AI credit renewal check interval",
        "How often monthly credit renewals and expired credit grants are processed.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> WorkerAiAccountQuotaResetMinutes = Int(
        "worker.ai_account_quota_reset_minutes", AreaWorkers, "AI account counter reset check",
        "How often per-account monthly request counters are reset after the month changes.", 60, 5, 1440, "minutes");

    // ── WK-09 vocabulary audio worker ──────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerVocabAudioConcurrency = Int(
        "worker.vocab_audio_concurrency", AreaWorkers, "Vocabulary audio jobs at once",
        "How many vocabulary audio syntheses run at the same time. Applies after the next restart.", 1, 1, 8, "jobs", restartRequired: true);

    public static readonly Tunable<int> WorkerVocabAudioMaxAttempts = Int(
        "worker.vocab_audio_max_attempts", AreaWorkers, "Vocabulary audio attempts",
        "A vocabulary audio job that keeps failing is retried this many times before it is recorded as failed.", 8, 1, 20, "attempts");

    public static readonly Tunable<int> WorkerVocabAudioMaxTextBytes = Int(
        "worker.vocab_audio_max_text_bytes", AreaWorkers, "Vocabulary audio text limit",
        "A term whose text is longer than this is skipped by the speech synthesis.", 4096, 256, 16384, "bytes");

    public static readonly Tunable<int> WorkerVocabAudioInterJobDelayMs = Int(
        "worker.vocab_audio_inter_job_delay_ms", AreaWorkers, "Vocabulary audio pacing",
        "Pause after each vocabulary audio job so the speech provider is not flooded.", 1100, 0, 10000, "ms");

    public static readonly Tunable<int> WorkerVocabAudioBackoffCapSeconds = Int(
        "worker.vocab_audio_backoff_cap_seconds", AreaWorkers, "Vocabulary audio retry delay cap",
        "Longest wait between retries of a failing vocabulary audio job (the wait doubles each attempt).", 60, 1, 600, "seconds");

    public static readonly Tunable<int> WorkerVocabAudioSweepMinutes = Int(
        "worker.vocab_audio_sweep_minutes", AreaWorkers, "Vocabulary audio re-scan interval",
        "How often terms without playable audio are found and queued again.", 5, 1, 1440, "minutes");

    public static readonly Tunable<int> WorkerVocabAudioSweepCap = Int(
        "worker.vocab_audio_sweep_cap", AreaWorkers, "Vocabulary audio queued per re-scan",
        "Most terms queued per re-scan.", 500, 1, 5000, "terms");

    // ── WK-10 short-cycle workers ──────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerAccessActivationPollSeconds = Int(
        "worker.access_activation_poll_seconds", AreaWorkers, "Access activation poll",
        "How often the access-activation e-mail queue is drained. Keep it short so a new grant is announced within a minute.", 10, 2, 300, "seconds");

    public static readonly Tunable<int> WorkerBunnyStatusSweepMinutes = Int(
        "worker.bunny_status_sweep_minutes", AreaWorkers, "Video encode status sweep",
        "How often stuck video encodes are re-read from the video host and old attestation challenges removed.", 5, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerBunnyStaleAfterMinutes = Int(
        "worker.bunny_stale_after_minutes", AreaWorkers, "Video encode considered stuck after",
        "A video in an unfinished encode state for longer than this is re-read from the video host.", 10, 1, 120, "minutes");

    public static readonly Tunable<int> WorkerBunnyReconcileBatch = Int(
        "worker.bunny_reconcile_batch", AreaWorkers, "Video encodes re-read per sweep",
        "Most stuck videos re-read per sweep.", 25, 1, 200, "videos");

    public static readonly Tunable<int> WorkerVideoChallengeRetentionMinutes = Int(
        "worker.video_challenge_retention_minutes", AreaWorkers, "Attestation challenge retention",
        "Expired video attestation challenges older than this are deleted.", 60, 5, 1440, "minutes");

    // ── WK-07 per-user state cache ─────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerUserCacheTtlSeconds = Int(
        "worker.user_cache_ttl_seconds", AreaWorkers, "Per-user state cache lifetime",
        "How long the per-user liveness, entitlement and freeze cache is reused. It is also the longest a change made by another process can stay hidden. Shorter is safer, longer is faster.",
        15, 1, 30, "seconds", configKey: "Performance:UserStateCache:TtlSeconds");

    public static readonly Tunable<int> WorkerUserCacheMaxEntries = Int(
        "worker.user_cache_max_entries", AreaWorkers, "Per-user state cache size",
        "Past this many entries the cache is swept, then cleared. A memory bound only.", 50000, 1000, 5000000, "entries", configKey: "Performance:UserStateCache:MaxEntries");

    public static readonly Tunable<int> WorkerUserCacheSwitchPollSeconds = Int(
        "worker.user_cache_switch_poll_seconds", AreaWorkers, "Cache kill-switch poll",
        "How often the user_state_cache feature flag is re-read, so the cache can be switched off without a deploy.", 30, 5, 600, "seconds");

    // ── WK-11 other cache lifetimes ────────────────────────────────────────────────────────────
    public static readonly Tunable<int> WorkerProfessionCacheMinutes = Int(
        "worker.profession_cache_minutes", AreaWorkers, "Profession list cache",
        "How long the profession catalogue and learner reference lists are cached (an admin edit clears it at once).", 5, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerRulebookCacheSeconds = Int(
        "worker.rulebook_cache_seconds", AreaWorkers, "Rulebook cache",
        "How long a database-backed rulebook is cached before it is re-read.", 60, 5, 3600, "seconds");

    public static readonly Tunable<int> WorkerAnswerKeyTriageCacheMinutes = Int(
        "worker.answer_key_triage_cache_minutes", AreaWorkers, "Answer-key triage cache",
        "How long an answer-key report triage hint is reused.", 30, 1, 1440, "minutes");

    public static readonly Tunable<int> WorkerAnswerKeyTriageFailureMinutes = Int(
        "worker.answer_key_triage_failure_minutes", AreaWorkers, "Answer-key triage failure cache",
        "How long a failed triage attempt is remembered before it is tried again.", 2, 1, 60, "minutes");

    public static readonly Tunable<int> WorkerAccessLinkOkCacheMinutes = Int(
        "worker.access_link_ok_cache_minutes", AreaWorkers, "Access link check (working)",
        "How long a working access-confirmation link check is reused.", 30, 1, 1440, "minutes");

    public static readonly Tunable<int> WorkerAccessLinkFailCacheMinutes = Int(
        "worker.access_link_fail_cache_minutes", AreaWorkers, "Access link check (failing)",
        "How long a failing access-confirmation link check is remembered before it is re-checked.", 5, 1, 60, "minutes");

    // ── WK-06 remote worker jobs (RemoteJobs:*; master and per-kind switches stay feature flags) ─
    public static readonly Tunable<int> WorkerRemoteLeaseSeconds = Int(
        "worker.remote_lease_seconds", AreaWorkers, "Remote job lease",
        "How long a helper holds a job before it must report back or lose it.", 120, 30, 900, "seconds", configKey: "RemoteJobs:LeaseSeconds");

    public static readonly Tunable<int> WorkerRemoteHeartbeatEverySeconds = Int(
        "worker.remote_heartbeat_every_seconds", AreaWorkers, "Remote job heartbeat",
        "How often a helper must renew a job lease while it works.", 20, 5, 300, "seconds", configKey: "RemoteJobs:HeartbeatEverySeconds");

    public static readonly Tunable<int> WorkerRemoteNodeHeartbeatSeconds = Int(
        "worker.remote_node_heartbeat_seconds", AreaWorkers, "Helper heartbeat",
        "How often an idle helper reports it is alive.", 15, 5, 300, "seconds", configKey: "RemoteJobs:NodeHeartbeatSeconds");

    public static readonly Tunable<int> WorkerRemoteNodeStaleAfterSeconds = Int(
        "worker.remote_node_stale_after_seconds", AreaWorkers, "Helper stale after",
        "A helper silent for this long is shown stale and receives no new jobs.", 45, 15, 3600, "seconds", configKey: "RemoteJobs:NodeStaleAfterSeconds");

    public static readonly Tunable<int> WorkerRemoteNodeOfflineAfterSeconds = Int(
        "worker.remote_node_offline_after_seconds", AreaWorkers, "Helper offline after",
        "A helper silent for this long is shown offline.", 600, 60, 86400, "seconds", configKey: "RemoteJobs:NodeOfflineAfterSeconds");

    public static readonly Tunable<int> WorkerRemoteMaxAttempts = Int(
        "worker.remote_max_attempts", AreaWorkers, "Remote job attempts",
        "How many times a remote job is tried before it is quarantined and done on the primary instead.", 3, 1, 10, "attempts", configKey: "RemoteJobs:MaxAttempts");

    public static readonly Tunable<int> WorkerRemoteReleaseLimit = Int(
        "worker.remote_release_limit", AreaWorkers, "Remote job voluntary releases",
        "How many times a helper may hand a job back without it counting as a failure.", 5, 0, 50, "releases", configKey: "RemoteJobs:ReleaseLimit");

    public static readonly Tunable<int> WorkerRemoteBackoffBaseSeconds = Int(
        "worker.remote_backoff_base_seconds", AreaWorkers, "Remote retry delay base",
        "First wait before a failed remote job is offered again (it doubles each attempt).", 5, 1, 600, "seconds", configKey: "RemoteJobs:BackoffBaseSeconds");

    public static readonly Tunable<int> WorkerRemoteBackoffMaxSeconds = Int(
        "worker.remote_backoff_max_seconds", AreaWorkers, "Remote retry delay cap",
        "Longest wait before a failed remote job is offered again.", 300, 1, 3600, "seconds", configKey: "RemoteJobs:BackoffMaxSeconds");

    public static readonly Tunable<int> WorkerRemoteBackoffJitterPercent = Int(
        "worker.remote_backoff_jitter_percent", AreaWorkers, "Remote retry jitter",
        "Random spread added to each retry delay so retries do not arrive together.", 20, 0, 100, "%", configKey: "RemoteJobs:BackoffJitterPercent");

    public static readonly Tunable<int> WorkerRemoteReaperIntervalSeconds = Int(
        "worker.remote_reaper_interval_seconds", AreaWorkers, "Remote job reaper interval",
        "How often expired leases, stale checks and old outputs are cleaned up.", 15, 5, 600, "seconds", configKey: "RemoteJobs:ReaperIntervalSeconds");

    public static readonly Tunable<int> WorkerRemoteReaperBatch = Int(
        "worker.remote_reaper_batch", AreaWorkers, "Remote job reaper batch",
        "Most expired jobs handled per reaper pass.", 100, 1, 1000, "jobs", configKey: "RemoteJobs:ReaperBatch");

    public static readonly Tunable<int> WorkerRemoteFallbackAfterMinutes = Int(
        "worker.remote_fallback_after_minutes", AreaWorkers, "Primary fallback after",
        "A job no healthy helper picked up for this long is allowed to run on the primary.", 10, 1, 1440, "minutes", configKey: "RemoteJobs:FallbackAfterMinutes");

    public static readonly Tunable<int> WorkerRemoteFallbackHardAfterMinutes = Int(
        "worker.remote_fallback_hard_after_minutes", AreaWorkers, "Primary fallback (hard) after",
        "After this long the primary does the work whatever its load, so nothing waits forever for a helper.", 60, 1, 10080, "minutes", configKey: "RemoteJobs:FallbackHardAfterMinutes");

    public static readonly Tunable<int> WorkerRemoteJobRetentionDays = Int(
        "worker.remote_job_retention_days", AreaWorkers, "Remote job history kept",
        "Finished remote job rows are deleted after this many days.", 30, 1, 3650, "days", configKey: "RemoteJobs:JobRetentionDays");

    public static readonly Tunable<int> WorkerRemoteDeferredResultRetentionDays = Int(
        "worker.remote_deferred_result_retention_days", AreaWorkers, "Deferred result retention",
        "Helper results kept for later use are cleared after this many days.", 7, 1, 365, "days", configKey: "RemoteJobs:DeferredResultRetentionDays");

    public static readonly Tunable<int> WorkerRemoteSpeakingJoinTtlHours = Int(
        "worker.remote_speaking_join_ttl_hours", AreaWorkers, "Prepared Speaking audio kept",
        "A prepared Speaking audio join that no grade used is deleted after this many hours (learner audio).", 24, 1, 168, "hours", configKey: "RemoteJobs:SpeakingJoinOutputTtlHours");

    public static readonly Tunable<int> WorkerRemoteAudioExtractTtlHours = Int(
        "worker.remote_audio_extract_ttl_hours", AreaWorkers, "Extracted class audio kept",
        "Audio chunks extracted from a Live Class recording are deleted after this many hours if the transcription stage did not remove them.", 48, 1, 720, "hours", configKey: "RemoteJobs:AudioExtractOutputTtlHours");

    public static readonly Tunable<int> WorkerRemoteLiveClassChunkBudgetMinutes = Int(
        "worker.remote_live_class_chunk_budget_minutes", AreaWorkers, "Live Class transcribe run budget",
        "Minutes one Live Class transcription run works before it queues a continuation. Keep it a few minutes so other jobs are not delayed.", 4, 1, 15, "minutes", configKey: "RemoteJobs:LiveClassChunkRunBudgetMinutes");

    public static readonly Tunable<int> WorkerRemoteIntegrityStrikeLimit = Int(
        "worker.remote_integrity_strike_limit", AreaWorkers, "Helper integrity strikes",
        "A helper that returns this many bad results within the strike window is suspended.", 3, 1, 100, "strikes", configKey: "RemoteJobs:IntegrityStrikeLimit");

    public static readonly Tunable<int> WorkerRemoteStrikeWindowMinutes = Int(
        "worker.remote_strike_window_minutes", AreaWorkers, "Helper strike window",
        "The period over which integrity strikes are counted.", 60, 1, 1440, "minutes", configKey: "RemoteJobs:StrikeWindowMinutes");

    public static readonly Tunable<bool> WorkerRemoteFairShareGate = Bool(
        "worker.remote_fair_share_gate", AreaWorkers, "Fair-share job placement",
        "Spread jobs fairly across helpers. Turn on once two or more helpers are active.", false, configKey: "RemoteJobs:FairShareGate");

    public static readonly Tunable<int> WorkerRemoteClaimRatePerMinute = Int(
        "worker.remote_claim_rate_per_minute", AreaWorkers, "Helper claim rate limit",
        "Most job requests one helper may make per minute.", 60, 1, 6000, "requests", configKey: "RemoteJobs:ClaimRatePerMinute");

    public static readonly Tunable<int> WorkerRemoteTokenTtlDays = Int(
        "worker.remote_token_ttl_days", AreaWorkers, "Helper token lifetime",
        "How long a helper credential stays valid before it must be rotated.", 30, 1, 365, "days", configKey: "RemoteJobs:TokenTtlDays");

    public static readonly Tunable<int> WorkerRemoteFleetTokenTtlDays = Int(
        "worker.remote_fleet_token_ttl_days", AreaWorkers, "Fleet manager token lifetime",
        "How long a fleet manager credential stays valid before it must be rotated.", 90, 1, 365, "days", configKey: "RemoteJobs:FleetTokenTtlDays");

    public static readonly Tunable<int> WorkerRemoteTokenRotationGraceSeconds = Int(
        "worker.remote_token_rotation_grace_seconds", AreaWorkers, "Token rotation grace",
        "After a credential is rotated the old one keeps working for this long.", 3600, 0, 86400, "seconds", configKey: "RemoteJobs:TokenRotationGraceSeconds");

    public static readonly Tunable<IReadOnlyList<string>> WorkerRemoteFleetAllowedCidrs = Csv(
        "worker.remote_fleet_allowed_cidrs", AreaWorkers, "Fleet service allowed networks",
        "Comma-separated CIDR ranges allowed to call the fleet service. Empty means no restriction. A wrong entry locks the fleet manager out of the API.",
        "", configKey: "RemoteJobs:FleetAllowedCidrs");

    public static readonly Tunable<double> WorkerRemoteVerifySampleRate = Decimal(
        "worker.remote_verify_sample_rate", AreaWorkers, "Helper result re-check rate",
        "Fraction (0 to 1) of applied helper results re-checked on the primary. 0 turns re-checking off, 0.05 checks one in twenty.", 0, 0, 1, "fraction", configKey: "RemoteJobs:VerifySampleRate");

    public static readonly Tunable<string> WorkerRemoteEnginePdfExtract = Text(
        "worker.remote_engine_pdf_extract", AreaWorkers, "Pinned engine: PDF text",
        "Engine string offered to helpers for pdf.extract. Blank keeps the built-in one.", "");

    public static readonly Tunable<string> WorkerRemoteEngineCompanionIndexPrep = Text(
        "worker.remote_engine_companion_prep", AreaWorkers, "Pinned engine: Sami index prep",
        "Engine string offered to helpers for companion.index-prep. Blank keeps the built-in one.", "");

    public static readonly Tunable<string> WorkerRemoteEngineAudioExtract = Text(
        "worker.remote_engine_audio_extract", AreaWorkers, "Pinned engine: audio extract",
        "Engine string offered to helpers for media.audio-extract. Blank leaves the kind disabled until one is pinned.", "");

    public static readonly Tunable<string> WorkerRemoteEngineSpeakingJoin = Text(
        "worker.remote_engine_speaking_join", AreaWorkers, "Pinned engine: Speaking join",
        "Engine string offered to helpers for media.speaking-join. Blank leaves the kind disabled until one is pinned.", "");

    public static readonly Tunable<int> WorkerRemoteFleetRequestsPerMinute = Int(
        "worker.remote_fleet_requests_per_minute", AreaWorkers, "Fleet service rate limit",
        "Most requests per minute one fleet credential may make.", 120, 1, 6000, "requests");

    public static readonly Tunable<double> WorkerRemoteHeadroomCpuPressure = Decimal(
        "worker.remote_headroom_cpu_pressure", AreaWorkers, "Primary headroom: CPU pressure",
        "The primary counts as having spare room only while its CPU pressure (10 s average) is below this.", 25, 1, 100, "%");

    public static readonly Tunable<double> WorkerRemoteHeadroomMemoryPressure = Decimal(
        "worker.remote_headroom_memory_pressure", AreaWorkers, "Primary headroom: memory pressure",
        "The primary counts as having spare room only while its memory pressure (10 s average) is below this.", 5, 1, 100, "%");

    public static readonly Tunable<double> WorkerRemoteHeadroomMemoryUsage = Decimal(
        "worker.remote_headroom_memory_usage", AreaWorkers, "Primary headroom: memory use",
        "The primary counts as having spare room only while its memory use is below this fraction of its limit.", 0.75, 0.1, 0.95, "fraction");

    public static readonly Tunable<int> WorkerRemoteSpeakingJoinSweepSeconds = Int(
        "worker.remote_speaking_join_sweep_seconds", AreaWorkers, "Speaking join sweep interval",
        "How often waiting Speaking grades are checked for audio that can be prepared on a helper.", 20, 5, 3600, "seconds");

    public static readonly Tunable<int> WorkerRemoteSpeakingJoinMaxAgeHours = Int(
        "worker.remote_speaking_join_max_age_hours", AreaWorkers, "Speaking join: oldest grade considered",
        "A grade operation older than this is no longer worth preparing audio for.", 2, 1, 48, "hours");

    public static readonly Tunable<int> WorkerRemoteSpeakingJoinPerPass = Int(
        "worker.remote_speaking_join_per_pass", AreaWorkers, "Speaking joins queued per pass",
        "Most Speaking sessions queued for audio preparation per sweep.", 25, 1, 200, "sessions");

    public static readonly Tunable<int> WorkerRemoteSpeakingJoinCandidateWindow = Int(
        "worker.remote_speaking_join_candidate_window", AreaWorkers, "Speaking join candidates looked at",
        "How many waiting grades one sweep looks at before already-handled sessions are filtered out.", 100, 1, 1000, "grades");

    public static readonly Tunable<int> WorkerRemoteShadowSweepSeconds = Int(
        "worker.remote_shadow_sweep_seconds", AreaWorkers, "Helper result comparison interval",
        "How often helper PDF results are compared with the primary's own extraction.", 60, 10, 3600, "seconds");

    public static readonly Tunable<int> WorkerRemoteShadowBatch = Int(
        "worker.remote_shadow_batch", AreaWorkers, "Comparisons per pass",
        "Most in-process re-extractions per purpose per pass (they use primary CPU).", 3, 1, 50, "jobs");

    public static readonly Tunable<int> WorkerRemoteShadowScanWindow = Int(
        "worker.remote_shadow_scan_window", AreaWorkers, "Comparison candidates scanned",
        "Applied jobs looked at per pass when sampling results to re-check.", 50, 1, 500, "jobs");

    public static readonly Tunable<int> WorkerRemoteShadowMaxPerTick = Int(
        "worker.remote_shadow_max_per_tick", AreaWorkers, "Shadow jobs queued per pass",
        "Most shadow jobs queued per pass for papers that are already fully extracted.", 5, 1, 100, "jobs");

    public static readonly Tunable<int> WorkerRemoteAudioJustFinishedMinutes = Int(
        "worker.remote_audio_just_finished_minutes", AreaWorkers, "Class audio read-race window",
        "A class-audio job that finished this recently with no manifest on the recording is treated as a read race, not a lost result.", 2, 1, 30, "minutes");

    public static readonly Tunable<int> WorkerRemoteAudioWaitIdleResetMinutes = Int(
        "worker.remote_audio_wait_idle_reset_minutes", AreaWorkers, "Class audio wait reset",
        "A wait nobody asked about for this long restarts its clock (for example after an admin retries a recording much later).", 15, 1, 240, "minutes");
}
