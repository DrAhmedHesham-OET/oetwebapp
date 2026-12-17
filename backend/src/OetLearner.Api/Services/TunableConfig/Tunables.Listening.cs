namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening tunables (backlog LS-01..LS-15). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaListening = "Listening";

    // LS-01 Part A AI advisory marking: the paid-cost switch (live)
    public static readonly Tunable<bool> ListeningPartAScoringEnabled = Bool(
        "listening.parta_ai_scoring_enabled", AreaListening, "Part A AI advisory marking",
        "Paid AI cost switch. When on, the worker reviews submitted Part A short answers with an AI provider (advisory only; the deterministic mark is never changed). When off the worker does nothing and costs nothing. Takes effect within about a minute.",
        false, configKey: "Listening:PartAAiScoring:Enabled");

    // LS-02 Part A worker and retry policy (live)
    public static readonly Tunable<int> ListeningPartAPollSeconds = Int(
        "listening.parta_poll_seconds", AreaListening, "Part A worker poll interval",
        "How often the Part A advisory worker looks for submitted attempts to review.",
        20, 5, 3600, "seconds");

    public static readonly Tunable<int> ListeningPartABatchAttempts = Int(
        "listening.parta_batch_attempts", AreaListening, "Part A attempts per poll",
        "Submitted attempts handed to the Part A reviewer in one poll.",
        10, 1, 200, "attempts");

    public static readonly Tunable<int> ListeningPartAMaxAttempts = Int(
        "listening.parta_max_attempts", AreaListening, "Part A review attempts per answer",
        "Provider attempts scheduled for one answer before it is parked as retries exhausted. Bounds the retry loop.",
        3, 1, 10, "attempts");

    public static readonly Tunable<int> ListeningPartAUnconfiguredCooldownMinutes = Int(
        "listening.parta_unconfigured_cooldown_minutes", AreaListening, "Part A wait when no provider is configured",
        "Cool-off applied when the platform provider credential is not configured. It does not consume an attempt.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningPartALeaseDeniedCooldownMinutes = Int(
        "listening.parta_lease_denied_cooldown_minutes", AreaListening, "Part A wait after a refused lease",
        "Cool-off applied when the AI operation control plane will not lease the work (another slot owns it).",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningPartAMaxLeaseDeniedRounds = Int(
        "listening.parta_max_lease_denied_rounds", AreaListening, "Part A refused-lease rounds before parking",
        "Consecutive lease denials after which an answer is parked as operation_lease_denied.",
        3, 1, 20, "rounds");

    public static readonly Tunable<int> ListeningPartABackoffBaseSeconds = Int(
        "listening.parta_backoff_base_seconds", AreaListening, "Part A retry back-off: first wait",
        "Base wait before the second attempt; it doubles each attempt (with 20% jitter).",
        30, 1, 3600, "seconds");

    public static readonly Tunable<int> ListeningPartABackoffMaxMinutes = Int(
        "listening.parta_backoff_max_minutes", AreaListening, "Part A retry back-off: longest wait",
        "Upper bound of the doubling retry back-off.",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningPartARetryAfterCapHours = Int(
        "listening.parta_retry_after_cap_hours", AreaListening, "Part A provider Retry-After cap",
        "The longest provider-advertised Retry-After wait that is honoured.",
        6, 1, 72, "hours");

    // LS-03 Part A scoring call
    public static readonly Tunable<int> ListeningPartAScoringMaxTokens = Int(
        "listening.parta_scoring_max_tokens", AreaListening, "Part A review reply size",
        "Provider max_tokens request parameter for a Part A advisory review. A required request parameter, not a quota.",
        4000, 256, 64000, "tokens");

    // LS-04 extraction calls (Part A and Part B/C paper extraction)
    public static readonly Tunable<int> ListeningExtractionMaxTokens = Int(
        "listening.extraction_max_tokens", AreaListening, "Paper extraction reply size",
        "Provider max_tokens request parameter for the admin AI extraction of Listening Part A and Part B/C papers.",
        8000, 512, 64000, "tokens");

    // LS-05 script transcription from the paper's own audio
    public static readonly Tunable<bool> ListeningTranscribeEnabled = Bool(
        "listening.transcribe_enabled", AreaListening, "Transcribe missing scripts from audio",
        "When on, a paper whose Audio Script was never supplied gets one transcribed from its own audio (paid Gemini plus a Whisper cross-read). Checked each cycle.",
        true, configKey: "Listening:ScriptTranscription:Enabled");

    public static readonly Tunable<int> ListeningTranscribeMaxParallelPapers = Int(
        "listening.transcribe_max_parallel_papers", AreaListening, "Transcription: papers at once",
        "Papers transcribed in parallel in one cycle (1 to 6).",
        2, 1, 6, "papers", configKey: "Listening:ScriptTranscription:MaxParallelPapers");

    public static readonly Tunable<int> ListeningTranscribeCycleMinutes = Int(
        "listening.transcribe_cycle_minutes", AreaListening, "Transcription cycle",
        "How often the transcription worker looks for papers that still need a script.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningTranscribeMaxCallsPerSection = Int(
        "listening.transcribe_max_calls_per_section", AreaListening, "Transcription: provider calls per section",
        "Gemini calls the provider answered (a transcript, or one the checks rejected) allowed per section and prompt revision.",
        6, 1, 30, "calls");

    public static readonly Tunable<int> ListeningTranscribeMaxRunsPerRevision = Int(
        "listening.transcribe_max_runs_per_revision", AreaListening, "Transcription: runs per paper",
        "Runs per paper and prompt revision before the worker leaves a paper alone for a person to look at.",
        6, 1, 30, "runs");

    public static readonly Tunable<int> ListeningTranscribeMinGapMinutes = Int(
        "listening.transcribe_min_gap_minutes", AreaListening, "Transcription: gap between runs",
        "Shortest wait before a paper is run again; each consecutive refused run triples it.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningTranscribeMaxRefusedBackoffMinutes = Int(
        "listening.transcribe_max_refused_backoff_minutes", AreaListening, "Transcription: longest refused wait",
        "Upper bound of the wait after repeated provider refusals (a refused call costs nothing).",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningTranscribeMaxAttemptsPerRun = Int(
        "listening.transcribe_max_attempts_per_run", AreaListening, "Transcription: attempts per section per run",
        "Attempts at one section in one run; each waits longer than the last.",
        6, 1, 20, "attempts");

    public static readonly Tunable<int> ListeningTranscribeRetryDelaySeconds = Int(
        "listening.transcribe_retry_delay_seconds", AreaListening, "Transcription: pause before a retry",
        "Pause before the second attempt (twice that before the third), so a rate limit or overload can clear.",
        45, 1, 600, "seconds");

    public static readonly Tunable<int> ListeningTranscribeFreshUploadGraceHours = Int(
        "listening.transcribe_fresh_upload_grace_hours", AreaListening, "Transcription: wait after a new upload",
        "A freshly uploaded script is given this long to be read by the PDF reader and OCR repair before audio transcription is considered.",
        6, 0, 168, "hours");

    public static readonly Tunable<int> ListeningTranscribeMaxInlineAudioMb = Int(
        "listening.transcribe_max_inline_audio_mb", AreaListening, "Transcription: largest audio sent inline",
        "Audio sections larger than this are not sent to the provider (the section fails instead).",
        14, 1, 100, "MB");

    // Store gates: a transcript is stored only when every section passes all of these.
    public static readonly Tunable<double> ListeningTranscribeMinAgreement = Decimal(
        "listening.transcribe_min_agreement", AreaListening, "Transcription store gate: agreement",
        "A transcript is not stored when its two readings (Gemini and Whisper) agree less than this (0 to 1). 0.75 also catches one missing a third of the audio.",
        0.75, 0.1, 1);

    public static readonly Tunable<double> ListeningTranscribeMinWordRatio = Decimal(
        "listening.transcribe_min_word_ratio", AreaListening, "Transcription store gate: fewest words",
        "Not stored when the transcript has fewer than this share of the other recogniser's words.",
        0.70, 0.1, 1);

    public static readonly Tunable<double> ListeningTranscribeMaxWordRatio = Decimal(
        "listening.transcribe_max_word_ratio", AreaListening, "Transcription store gate: most words",
        "Not stored when the transcript has more than this multiple of the other recogniser's words.",
        1.40, 1, 3);

    public static readonly Tunable<double> ListeningTranscribeMinAnswerCoverage = Decimal(
        "listening.transcribe_min_answer_coverage", AreaListening, "Transcription store gate: Part A answers heard",
        "Not stored when fewer than this share of Part A's authored answers are heard in the transcript (0 to 1).",
        0.60, 0, 1);

    public static readonly Tunable<int> ListeningTranscribeMaxWordsPerPartATurn = Int(
        "listening.transcribe_max_words_per_parta_turn", AreaListening, "Transcription structure gate: longest Part A turn",
        "A Part A consultation is a conversation: no turn may average more words than this (real ones average 40 to 60).",
        150, 40, 1000, "words");

    public static readonly Tunable<int> ListeningTranscribeMinTurnsInPartB = Int(
        "listening.transcribe_min_turns_in_partb", AreaListening, "Transcription structure gate: fewest Part B turns",
        "Part B is six short exchanges with announcements between them: it must split into at least this many turns (real ones have 40 or more).",
        12, 2, 100, "turns");

    public static readonly Tunable<int> ListeningTranscribeMinAnnouncements = Int(
        "listening.transcribe_min_announcements", AreaListening, "Transcription: announcements that count as announced audio",
        "When the audio contains at least this many Part B announcements, announcements the audio does not contain are kept rather than removed.",
        3, 1, 6, "announcements");

    // LS-06 script-against-audio audit
    public static readonly Tunable<bool> ListeningAuditEnabled = Bool(
        "listening.audit_enabled", AreaListening, "Script-against-audio audit",
        "When on, supplied scripts are measured against their own audio with the Whisper recogniser (paid reads, never repeated). Checked each cycle.",
        true, configKey: "Listening:ScriptAudit:Enabled");

    public static readonly Tunable<int> ListeningAuditMaxParallelPapers = Int(
        "listening.audit_max_parallel_papers", AreaListening, "Audit: papers at once",
        "Papers audited in parallel in one cycle (1 to 4).",
        2, 1, 4, "papers", configKey: "Listening:ScriptAudit:MaxParallelPapers");

    public static readonly Tunable<int> ListeningAuditCycleMinutes = Int(
        "listening.audit_cycle_minutes", AreaListening, "Audit cycle",
        "How often the audit worker looks for papers not yet audited.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningAuditMaxInlineAudioMb = Int(
        "listening.audit_max_inline_audio_mb", AreaListening, "Audit: largest audio read inline",
        "Audio sections larger than this are not read by the audit.",
        24, 1, 100, "MB");

    public static readonly Tunable<double> ListeningAuditMinAgreement = Decimal(
        "listening.audit_min_agreement", AreaListening, "Audit: agreement to match",
        "A script section matches its audio at this agreement or better (0 to 1); anything lower is flagged for a person.",
        0.80, 0.1, 1);

    public static readonly Tunable<double> ListeningAuditMinLengthRatio = Decimal(
        "listening.audit_min_length_ratio", AreaListening, "Audit: shortest script",
        "A script shorter than this share of the audio's words is flagged.",
        0.75, 0.1, 1);

    public static readonly Tunable<double> ListeningAuditMaxLengthRatio = Decimal(
        "listening.audit_max_length_ratio", AreaListening, "Audit: longest script",
        "A script longer than this multiple of the audio's words is flagged.",
        1.30, 1, 3);

    public static readonly Tunable<int> ListeningWhisperMaxBilledReadsPerPiece = Int(
        "listening.whisper_max_billed_reads_per_piece", AreaListening, "Whisper: paid reads per audio piece",
        "Most paid Whisper reads of one 30-second audio piece before it is left as unread.",
        3, 1, 10, "reads");

    public static readonly Tunable<int> ListeningWhisperSpacingMs = Int(
        "listening.whisper_spacing_ms", AreaListening, "Whisper: spacing between calls",
        "Calls from one process start at least this far apart.",
        1500, 0, 60000, "milliseconds");

    // LS-07 script repair (OCR re-read of unreadable script PDFs)
    public static readonly Tunable<int> ListeningRepairMaxAttempts = Int(
        "listening.repair_max_attempts", AreaListening, "Script repair: automatic attempts per PDF",
        "Automatic re-reads of one unreadable script PDF (paid OCR tier) before it is left for a person.",
        3, 1, 10, "attempts");

    public static readonly Tunable<int> ListeningRepairMinGapHours = Int(
        "listening.repair_min_gap_hours", AreaListening, "Script repair: gap between attempts",
        "Shortest wait before the same script PDF is re-read again.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> ListeningRepairCycleMinutes = Int(
        "listening.repair_cycle_minutes", AreaListening, "Script repair cycle",
        "How often the repair worker looks for unreadable script PDFs.",
        30, 1, 1440, "minutes");

    // LS-08 script maintenance
    public static readonly Tunable<int> ListeningMaintenanceCycleMinutes = Int(
        "listening.maintenance_cycle_minutes", AreaListening, "Script maintenance cycle",
        "How often the maintenance worker checks for script corrections, per-part script PDFs and the integrity snapshot.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<bool> ListeningScriptMaterialsSyncEnabled = Bool(
        "listening.script_materials_sync_enabled", AreaListening, "Keep the Jahshan script downloads current",
        "Keeps Materials > Listening > Jahshan > Jahshan Script in step with the verified scripts of Atlas 10-15: when a script changes, its complete and Part A/B/C PDFs are replaced (never deleted). Audited. The update button on Admin > Content > Listening does the same on demand.",
        true);

    // LS-09 authored-variant re-mark
    public static readonly Tunable<bool> ListeningAuthoredVariantRemarkEnabled = Bool(
        "listening.authored_variant_remark_enabled", AreaListening, "Re-mark attempts for authored alternatives",
        "Once after each start, re-marks submitted Listening attempts that lost credit for an authored accepted answer. Audited and idempotent.",
        true, configKey: "Listening:AuthoredVariantRemark:Enabled");

    // LS-10 audio transcriber model ids
    public static readonly Tunable<string> ListeningGeminiDefaultModel = Text(
        "listening.gemini_default_model", AreaListening, "Audio transcriber: fallback Gemini model",
        "The Gemini model used to transcribe audio when the gemini-text provider row has no default model. The row's own default model wins.",
        "gemini-3.5-flash");

    public static readonly Tunable<string> ListeningWhisperDefaultModel = Text(
        "listening.whisper_default_model", AreaListening, "Audio cross-reader: fallback Whisper model",
        "The Whisper model used for the independent second reading when no Whisper model is set in the conversation or Speaking settings.",
        "whisper-1");

    public static readonly Tunable<int> ListeningGeminiMaxOutputTokens = Int(
        "listening.gemini_max_output_tokens", AreaListening, "Audio transcriber reply size",
        "Provider maxOutputTokens request parameter for one transcribed section. Generous on purpose: a thinking model spends part of it before writing a word.",
        32768, 4096, 65536, "tokens");

    public static readonly Tunable<int> ListeningGeminiMinSpacingSeconds = Int(
        "listening.gemini_min_spacing_seconds", AreaListening, "Audio transcriber: spacing between calls",
        "Calls from one process start at least this far apart (a per-minute quota is the usual limit on a small plan).",
        13, 0, 300, "seconds");

    public static readonly Tunable<int> ListeningGeminiSpentModelRetryMinutes = Int(
        "listening.gemini_spent_model_retry_minutes", AreaListening, "Audio transcriber: wait on a spent model",
        "A model whose daily quota is spent is tried again after at most this long, whatever the provider says.",
        20, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningGeminiCoolingMinutes = Int(
        "listening.gemini_cooling_minutes", AreaListening, "Audio transcriber: wait on an overloaded model",
        "A model that answers with a server error is left alone this long while another is used.",
        3, 1, 120, "minutes");

    public static readonly Tunable<int> ListeningGeminiDiscoveryCacheMinutes = Int(
        "listening.gemini_discovery_cache_minutes", AreaListening, "Audio transcriber: model list cache",
        "How long the list of models the key can use is cached.",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningGeminiUnavailableHours = Int(
        "listening.gemini_unavailable_hours", AreaListening, "Audio transcriber: wait on an unavailable model",
        "A model that answers 404 (no longer available) is left alone this long.",
        24, 1, 168, "hours");

    // LS-11 TTS job worker (live)
    public static readonly Tunable<int> ListeningTtsBatchSize = Int(
        "listening.tts_batch_size", AreaListening, "TTS jobs per poll",
        "Pending text-to-speech jobs processed in one poll.",
        50, 1, 500, "jobs");

    public static readonly Tunable<int> ListeningTtsPollSeconds = Int(
        "listening.tts_poll_seconds", AreaListening, "TTS poll interval",
        "How often the worker looks for pending text-to-speech jobs.",
        15, 1, 3600, "seconds");

    public static readonly Tunable<int> ListeningTtsMaxRetries = Int(
        "listening.tts_max_retries", AreaListening, "TTS retries per job",
        "A job that has failed this many times is marked Failed; an admin must enqueue it again.",
        3, 1, 20, "attempts");

    public static readonly Tunable<int> ListeningTtsBackoffFirstSeconds = Int(
        "listening.tts_backoff_first_seconds", AreaListening, "TTS back-off after the first failure",
        "Wait before the first retry.",
        30, 1, 86400, "seconds");

    public static readonly Tunable<int> ListeningTtsBackoffSecondSeconds = Int(
        "listening.tts_backoff_second_seconds", AreaListening, "TTS back-off after the second failure",
        "Wait before the second retry.",
        120, 1, 86400, "seconds");

    public static readonly Tunable<int> ListeningTtsBackoffLaterSeconds = Int(
        "listening.tts_backoff_later_seconds", AreaListening, "TTS back-off after later failures",
        "Wait before the third and every later retry.",
        600, 1, 86400, "seconds");

    // LS-12 TTS provider (live: read on every synthesis call)
    public static readonly Tunable<string> ListeningTtsProvider = Choice(
        "listening.tts_provider", AreaListening, "Listening TTS provider",
        "Which engine synthesises Listening section audio: elevenlabs (real audio, needs the ElevenLabs key in Speaking settings) or stub (silence, dev only; refused in production). Applies to the next synthesis.",
        "elevenlabs", ["elevenlabs", "stub"], configKey: "Listening:TtsProvider");

    public static readonly Tunable<bool> ListeningTtsBlockUploadedPapers = Bool(
        "listening.tts_block_uploaded_papers", AreaListening, "Protect uploaded recordings from generated audio",
        "When on, no generated voice is made for a paper that has an uploaded recording, so an approved recording is never re-generated or replaced. Default: on.",
        true);

    // LS-15 TTS pacing and voice fallback
    public static readonly Tunable<string> ListeningElevenLabsFallbackModel = Text(
        "listening.elevenlabs_fallback_model", AreaListening, "ElevenLabs fallback model",
        "The ElevenLabs model used for Listening audio when none is set in the conversation settings.",
        "eleven_multilingual_v2");

    // LS-13 attempt-expire worker (live)
    public static readonly Tunable<int> ListeningExpireSweepMinutes = Int(
        "listening.expire_sweep_minutes", AreaListening, "Expired-attempt sweep interval",
        "How often abandoned or timer-expired Listening attempts are closed.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> ListeningExpireSweepBatch = Int(
        "listening.expire_sweep_batch", AreaListening, "Expired attempts closed per sweep",
        "Most attempts closed in one sweep.",
        500, 10, 5000, "attempts");

    // LS-14 explanation / Q&A calls
    public static readonly Tunable<double> ListeningExplanationTemperature = Decimal(
        "listening.explanation_temperature", AreaListening, "Grounded explanation temperature",
        "Sampling temperature for the grounded Listening explanation call.",
        0.2, 0, 2);

    public static readonly Tunable<int> ListeningExplanationCacheDays = Int(
        "listening.explanation_cache_days", AreaListening, "Explanation result cache",
        "How long a generated grounded explanation is reused before it is generated again.",
        30, 1, 365, "days");

    public static readonly Tunable<double> ListeningQnaTemperature = Decimal(
        "listening.qna_temperature", AreaListening, "Question Q&A temperature",
        "Sampling temperature for the Listening question-and-answer call.",
        0.2, 0, 2);

    public static readonly Tunable<int> ListeningQnaMaxTokens = Int(
        "listening.qna_max_tokens", AreaListening, "Question Q&A reply size",
        "Provider max_tokens request parameter for a Listening Q&A answer.",
        700, 64, 16000, "tokens");

    // Checking time = the section clock minus the audio actually played (owner decision 16 Dec 2026, Option B).
    public static readonly Tunable<bool> ListeningReviewFromSectionClock = Bool(
        "listening.review_from_section_clock", AreaListening, "Checking time follows each paper's audio length",
        "When on, a strict exam section's checking time is the section clock minus the time already used since its audio started, so a paper with longer or shorter audio gets the right checking time. When off, or for an attempt that began before this was switched on, or for a paper with an authored sequence, the fixed checking windows on the Listening policy page apply.",
        true);

    public static readonly Tunable<int> ListeningSectionClockSecondsA1 = Int(
        "listening.section_clock_seconds_a1", AreaListening, "Part A1 section clock",
        "Total time for Part A1 (audio plus checking). Official clock 8:00. Default 480.",
        480, 60, 3600, "seconds");

    public static readonly Tunable<int> ListeningSectionClockSecondsA2 = Int(
        "listening.section_clock_seconds_a2", AreaListening, "Part A2 section clock",
        "Total time for Part A2 (audio plus checking). Official clock 8:00. Default 480.",
        480, 60, 3600, "seconds");

    public static readonly Tunable<int> ListeningSectionClockSecondsC1 = Int(
        "listening.section_clock_seconds_c1", AreaListening, "Part C1 section clock",
        "Total time for Part C1 (audio plus checking). Official clock 10:00. Default 600.",
        600, 60, 3600, "seconds");

    public static readonly Tunable<int> ListeningSectionClockSecondsC2 = Int(
        "listening.section_clock_seconds_c2", AreaListening, "Part C2 section clock",
        "Total time for Part C2 (audio plus checking). Official clock 10:00. Default 600.",
        600, 60, 3600, "seconds");

    public static readonly Tunable<int> ListeningSectionTransitionAllowanceSeconds = Int(
        "listening.section_transition_allowance_seconds", AreaListening, "Time allowed between strict sections",
        "A strict test stays open for its section clocks plus this allowance (moving between sections, audio buffering), and never for less than the full-paper timer. Applies to new attempts. Default 180.",
        180, 0, 1800, "seconds");

    // attempt limits
    public static readonly Tunable<int> ListeningAnnotationsMaxKb = Int(
        "listening.annotations_max_kb", AreaListening, "Notes size per attempt",
        "Largest notes payload accepted for one Listening session.",
        64, 8, 1024, "KB");
}
