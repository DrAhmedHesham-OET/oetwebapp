namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Speaking, live voice and conversation tunables (backlog SP-01..SP-09, SP-12). One file per area; see <see cref="Tunables"/>.
/// Defaults equal the values that were hard-coded before the owner directive of 2026-10-23. SP-10 and SP-11 are owner decisions
/// and are deliberately not here.
/// </summary>
public static partial class Tunables
{
    private const string AreaSpeaking = "Speaking";

    // Grade chain and grading calls (SP-01, SP-07)

    public static readonly Tunable<int> SpeakingGradeChainCeilingSeconds = Int(
        "speaking.grade_chain_ceiling_seconds", AreaSpeaking, "Grade chain total time",
        "Whole-chain ceiling for a Speaking grade run on the saved AI pipeline order: every step plus the reviewer must fit inside it. Keep it below the AI operation lease (30 minutes).",
        1500, 120, 1740, "seconds");

    public static readonly Tunable<int> SpeakingGradeHopMaxSeconds = Int(
        "speaking.grade_hop_max_seconds", AreaSpeaking, "Longest time for one grading step",
        "Upper bound applied to each pipeline step's own time limit when a Speaking grade runs (a step's configured limit above this is cut to it). Never above the 30-minute AI operation lease.",
        1500, 30, 1740, "seconds");

    public static readonly Tunable<int> SpeakingGradeChainMinRemainingSeconds = Int(
        "speaking.grade_chain_min_remaining_seconds", AreaSpeaking, "Minimum time left to try another step",
        "When less than this is left of the chain ceiling, the grade stops trying further pipeline steps.",
        20, 5, 300, "seconds");

    public static readonly Tunable<double> SpeakingGradeTemperature = Decimal(
        "speaking.grade_temperature", AreaSpeaking, "Grading temperature",
        "Sampling temperature of the Speaking grading call (classic assessor and both Simulation v1.1 calls).",
        0.1, 0, 1);

    public static readonly Tunable<int> SpeakingGradeMaxTokens = Int(
        "speaking.grade_max_tokens", AreaSpeaking, "Classic grade answer length",
        "Output-length parameter sent with the classic Speaking grading request. Too low a value can cut the grade off mid-answer.",
        4096, 1024, 64000, "tokens");

    public static readonly Tunable<int> SpeakingV11CardGradeMaxTokens = Int(
        "speaking.v11_card_grade_max_tokens", AreaSpeaking, "Simulation single-card grade answer length",
        "Output-length parameter sent with the Speaking Simulation v1.1 single-card grading request.",
        6000, 1024, 64000, "tokens");

    public static readonly Tunable<int> SpeakingV11CombinedGradeMaxTokens = Int(
        "speaking.v11_combined_grade_max_tokens", AreaSpeaking, "Simulation two-card grade answer length",
        "Output-length parameter sent with the Speaking Simulation v1.1 combined (two-card exam) grading request.",
        8000, 1024, 64000, "tokens");

    public static readonly Tunable<int> SpeakingReviewMaxTokens = Int(
        "speaking.review_max_tokens", AreaSpeaking, "Reviewer answer length",
        "Output-length parameter sent with the Speaking grade reviewer request.",
        8000, 1024, 64000, "tokens");

    // Owner decision 23 Oct 2026: on Mock 2 the reviewer's moves lowered criterion agreement with the reference (90% -> 80%).
    public static readonly Tunable<string> SpeakingReviewMode = Choice(
        "speaking.review_mode", AreaSpeaking, "Speaking reviewer: advisory or applied",
        "advisory (default): the second assessor still reviews every grade and its proposed scores and reasons are recorded for audit, but the candidate keeps the first assessor's scores. apply: the reviewer moves a criterion by at most one band, as before 23 Oct 2026. Keep advisory until human-rated evidence supports the reviewer's changes.",
        "advisory", ["advisory", "apply"]);

    // Owner handover 19 Nov 2026 ("Speaking AI critical scoring fixes"): the last line of defence against a false weakness.
    public static readonly Tunable<bool> SpeakingFeedbackGuardEnabled = Bool(
        "speaking.feedback_guard_enabled", AreaSpeaking, "Remove unsupported Speaking weaknesses",
        "On (default): before a Speaking grade is stored, a coaching weakness or drill that claims one of the reported false findings (valid empathy called robotic, a first-visit introduction demanded after an examination or for a known patient, the order of concerns and recap, \"immunisation\" as jargon, a routine-results question the visit does not need, an unfinished task list when time ran out) is removed. Scores and rationales are never changed, and a stored report is never rewritten. Off: the grader's own feedback is stored as written.",
        true);

    // Audio assessment (SP-02)

    public static readonly Tunable<string> SpeakingAudioModel = Text(
        "speaking.audio_model", AreaSpeaking, "Audio assessment model",
        "Model requested from the audio-chat provider row for the acoustic half of Speaking grading. Leave empty to use that provider row's own default model.",
        string.Empty, configKey: "Speaking:AudioAssessment:Model");

    public static readonly Tunable<int> SpeakingAudioTimeoutSeconds = Int(
        "speaking.audio_timeout_seconds", AreaSpeaking, "Audio call time limit",
        "Wall-clock budget for the whole audio call. Grading never waits longer than this for audio.",
        120, 10, 600, "seconds", configKey: "Speaking:AudioAssessment:TimeoutSeconds");

    public static readonly Tunable<int> SpeakingAudioMaxSeconds = Int(
        "speaking.audio_max_seconds", AreaSpeaking, "Longest audio sent",
        "Longest joined audio sent to the model; a longer join is cut (an OET role-play is five minutes).",
        360, 30, 1800, "seconds", configKey: "Speaking:AudioAssessment:MaxAudioSeconds");

    public static readonly Tunable<int> SpeakingAudioGapMs = Int(
        "speaking.audio_gap_ms", AreaSpeaking, "Silence between clips",
        "Silence inserted between two candidate clips so the model hears them as separate turns.",
        600, 0, 5000, "milliseconds", configKey: "Speaking:AudioAssessment:GapMilliseconds");

    public static readonly Tunable<double> SpeakingAudioMinCoverage = Decimal(
        "speaking.audio_min_coverage", AreaSpeaking, "Minimum audio coverage",
        "Smallest share (0 to 1) of the candidate's speech time the joined clips must cover for the audio to count as Intelligibility evidence. Below it the grade stays transcript-limited.",
        0.5, 0, 1, configKey: "Speaking:AudioAssessment:MinimumCoverage");

    public static readonly Tunable<double> SpeakingAudioPartialCoverageBelow = Decimal(
        "speaking.audio_partial_coverage_below", AreaSpeaking, "Low-confidence coverage line",
        "An audio judgement from clips covering less than this share (0 to 1) of the speech is kept but marked low confidence.",
        0.8, 0, 1);

    public static readonly Tunable<int> SpeakingAudioMinDurationMs = Int(
        "speaking.audio_min_duration_ms", AreaSpeaking, "Shortest usable audio",
        "A joined recording shorter than this is not sent to the audio model.",
        1500, 500, 30000, "milliseconds");

    public static readonly Tunable<double> SpeakingAudioMinOpeningMatch = Decimal(
        "speaking.audio_min_opening_match", AreaSpeaking, "Opening words match",
        "How closely (0 to 1) what the model says it heard in the first words must match the transcript before the audio judgement is accepted.",
        0.4, 0, 1);

    public static readonly Tunable<int> SpeakingAudioMinSpeechMsForCoverage = Int(
        "speaking.audio_min_speech_ms_for_coverage", AreaSpeaking, "Speech needed to measure coverage",
        "Below this much candidate speech time the transcript's timing is not trusted to measure audio coverage against.",
        5000, 1000, 120000, "milliseconds");

    public static readonly Tunable<int> SpeakingAudioMaxTokens = Int(
        "speaking.audio_max_tokens", AreaSpeaking, "Audio answer length",
        "Output-length parameter sent with the audio assessment request.",
        1500, 256, 32000, "tokens");

    public static readonly Tunable<int> SpeakingAudioDecodeTimeoutSeconds = Int(
        "speaking.audio_decode_timeout_seconds", AreaSpeaking, "Clip decode time limit",
        "Time limit for decoding one candidate clip with ffmpeg before the audio stage reports unavailable.",
        60, 10, 600, "seconds");

    public static readonly Tunable<int> SpeakingAudioEncodeTimeoutSeconds = Int(
        "speaking.audio_encode_timeout_seconds", AreaSpeaking, "Join encode time limit",
        "Time limit for encoding the joined mp3 with ffmpeg before the audio stage reports unavailable.",
        90, 10, 600, "seconds");

    // Live voice (SP-03, SP-04)

    public static readonly Tunable<string> SpeakingLiveOpenAiModel = Text(
        "speaking.live_openai_model", AreaSpeaking, "OpenAI live voice model",
        "Model id for OpenAI live voice sessions: 'gpt-live-1.1' (current) or 'gpt-live-1' (rollback; OpenAI shuts it down on 1 Jun 2027). An unsupported id makes the provider unavailable and failover carries the run.",
        "gpt-live-1.1", configKey: "LiveVoice:OpenAiModel");

    // Owner addendum 11 Dec 2026: OpenAI funding priority. The accounts themselves are managed on Admin > AI Providers
    // (row "OpenAI funding sources" > Accounts): lowest priority number first, the configured paid key always last.
    public static readonly Tunable<bool> SpeakingOpenAiFundingPoolEnabled = Bool(
        "speaking.openai_funding_pool_enabled", AreaSpeaking, "OpenAI funding priority for live voice and acoustic judge",
        "Off (default): live voice and the Speaking audio judge always use the single configured OpenAI key. On: both a new live voice session and the acoustic judge try the active accounts on Admin > AI Providers > 'OpenAI funding sources' > Accounts in priority order (lowest number first, for example Support promotional credit, then Dr Hager promotional credit) and use the configured paid key last. An account is skipped only when OpenAI says its credit or billing is exhausted or its key is refused; a timeout or ambiguous answer is never retried on another account. Keep the Gemini fallback and the configured key in place before switching this on.",
        false);

    public static readonly Tunable<int> SpeakingOpenAiFundingParkHours = Int(
        "speaking.openai_funding_park_hours", AreaSpeaking, "Hours to skip an exhausted OpenAI funding account",
        "When OpenAI says an account's credit is exhausted, that account is skipped for this long and then tried first again, so promotional credit is used again after a genuine renewal. Use Reset on the account to bring it back at once. A refused key is switched off until an admin switches it back on. Range 1 hour to 30 days.",
        6, 1, 720, "hours");

    public static readonly Tunable<string> SpeakingLiveGeminiModel = Text(
        "speaking.live_gemini_model", AreaSpeaking, "Gemini live voice model",
        "Model id for Gemini live voice sessions (with the models/ prefix).",
        "models/gemini-4-live", configKey: "LiveVoice:GeminiModel");

    public static readonly Tunable<string> SpeakingLiveOpenAiVoiceFemaleYounger = Text(
        "speaking.live_openai_voice_female_younger", AreaSpeaking, "OpenAI patient voice: woman under 45",
        "OpenAI voice name the AI patient speaks with for a woman under 45 (default quartz, Australian). Any voice in OpenAI's published catalogue works; fixed when a session is created.",
        "quartz", configKey: "LiveVoice:OpenAiVoiceFemaleYounger");

    public static readonly Tunable<string> SpeakingLiveOpenAiVoiceFemaleOlder = Text(
        "speaking.live_openai_voice_female_older", AreaSpeaking, "OpenAI patient voice: woman 45 and over",
        "OpenAI voice name for a woman aged 45 or over (default willow, Irish).",
        "willow", configKey: "LiveVoice:OpenAiVoiceFemaleOlder");

    public static readonly Tunable<string> SpeakingLiveOpenAiVoiceMaleYounger = Text(
        "speaking.live_openai_voice_male_younger", AreaSpeaking, "OpenAI patient voice: man under 45",
        "OpenAI voice name for a man under 45 (default ripple, Australian).",
        "ripple", configKey: "LiveVoice:OpenAiVoiceMaleYounger");

    public static readonly Tunable<string> SpeakingLiveOpenAiVoiceMaleOlder = Text(
        "speaking.live_openai_voice_male_older", AreaSpeaking, "OpenAI patient voice: man 45 and over",
        "OpenAI voice name for a man aged 45 or over (default vesper, British).",
        "vesper", configKey: "LiveVoice:OpenAiVoiceMaleOlder");

    public static readonly Tunable<string> SpeakingLiveGeminiVoiceFemaleYounger = Text(
        "speaking.live_gemini_voice_female_younger", AreaSpeaking, "Gemini patient voice: woman under 45",
        "Gemini voice name the AI patient speaks with for a woman under 45 (default Leda).",
        "Leda", configKey: "LiveVoice:GeminiVoiceFemaleYounger");

    public static readonly Tunable<string> SpeakingLiveGeminiVoiceFemaleOlder = Text(
        "speaking.live_gemini_voice_female_older", AreaSpeaking, "Gemini patient voice: woman 45 and over",
        "Gemini voice name for a woman aged 45 or over (default Kore).",
        "Kore", configKey: "LiveVoice:GeminiVoiceFemaleOlder");

    public static readonly Tunable<string> SpeakingLiveGeminiVoiceMaleYounger = Text(
        "speaking.live_gemini_voice_male_younger", AreaSpeaking, "Gemini patient voice: man under 45",
        "Gemini voice name for a man under 45 (default Orus).",
        "Orus", configKey: "LiveVoice:GeminiVoiceMaleYounger");

    public static readonly Tunable<string> SpeakingLiveGeminiVoiceMaleOlder = Text(
        "speaking.live_gemini_voice_male_older", AreaSpeaking, "Gemini patient voice: man 45 and over",
        "Gemini voice name for a man aged 45 or over (default Charon).",
        "Charon", configKey: "LiveVoice:GeminiVoiceMaleOlder");

    public static readonly Tunable<int> SpeakingLiveGeminiNewSessionSeconds = Int(
        "speaking.live_gemini_new_session_seconds", AreaSpeaking, "Gemini token window to start a session",
        "How long a freshly minted Gemini live token may be used to open its first connection.",
        60, 15, 120, "seconds", configKey: "LiveVoice:GeminiNewSessionLifetimeSeconds");

    public static readonly Tunable<int> SpeakingLiveGeminiMaxTokenSeconds = Int(
        "speaking.live_gemini_max_token_seconds", AreaSpeaking, "Gemini token longest life",
        "Hard upper bound on a Gemini live token's life from minting. The token also never outlives the role-play's hard stop plus 15 seconds.",
        1800, 300, 1800, "seconds");

    public static readonly Tunable<int> SpeakingLiveProviderTimeoutSeconds = Int(
        "speaking.live_provider_timeout_seconds", AreaSpeaking, "Live voice session-creation timeout",
        "Time limit for one provider session-creation call. A slow provider must give way to the next one quickly; keep it below the browser's own 22-second create-call timeout.",
        10, 2, 20, "seconds", configKey: "LiveVoice:ProviderRequestTimeoutSeconds");

    public static readonly Tunable<int> SpeakingLiveMaxRoleplaySeconds = Int(
        "speaking.live_max_roleplay_seconds", AreaSpeaking, "Longest live role-play",
        "Server-side ceiling on one live role-play. A card's own role-play time above this is capped to it.",
        600, 180, 1800, "seconds", configKey: "LiveVoice:MaxRoleplaySeconds");

    public static readonly Tunable<int> SpeakingLiveHardStopGraceSeconds = Int(
        "speaking.live_hard_stop_grace_seconds", AreaSpeaking, "Role-play hard-stop grace",
        "Slack after the role-play deadline before the server force-ends the session and closes the provider sessions.",
        30, 0, 120, "seconds", configKey: "LiveVoice:HardStopGraceSeconds");

    public static readonly Tunable<int> SpeakingLiveTranscriptFlushSeconds = Int(
        "speaking.live_transcript_flush_seconds", AreaSpeaking, "Late transcript window",
        "How long after a role-play ended a late turn, transcript or recording is still accepted, until grading freezes the transcript.",
        900, 60, 3600, "seconds", configKey: "LiveVoice:TranscriptFlushGraceSeconds");

    public static readonly Tunable<int> SpeakingLiveMaxProviderSessions = Int(
        "speaking.live_max_provider_sessions", AreaSpeaking, "Provider sessions per role-play",
        "How many provider sessions one role-play may open: retries, reloads and failover all count.",
        3, 1, 10, "sessions", configKey: "LiveVoice:MaxProviderSessionsPerRolePlay");

    public static readonly Tunable<int> SpeakingLiveRetentionDays = Int(
        "speaking.live_retention_days", AreaSpeaking, "Live voice transcript retention",
        "Days that provider transcript and connection audit metadata of live voice sessions are kept.",
        30, 1, 3650, "days", configKey: "LiveVoice:RetentionDays");

    public static readonly Tunable<int> SpeakingLiveHangupTimeoutSeconds = Int(
        "speaking.live_hangup_timeout_seconds", AreaSpeaking, "Provider hang-up timeout",
        "Time limit for one call that ends a provider live session.",
        5, 1, 30, "seconds");

    public static readonly Tunable<int> SpeakingLiveSummaryMaxChars = Int(
        "speaking.live_summary_max_chars", AreaSpeaking, "Conversation-so-far length",
        "Longest conversation-so-far text restored into a resumed live voice session.",
        4000, 500, 20000, "characters");

    public static readonly Tunable<int> SpeakingBreakerHardOpenSeconds = Int(
        "speaking.breaker_hard_open_seconds", AreaSpeaking, "Live voice breaker: quota or sign-in failure",
        "How long a provider's circuit stays open after a quota or authentication failure on a real session creation.",
        600, 30, 3600, "seconds");

    public static readonly Tunable<int> SpeakingBreakerSoftOpenSeconds = Int(
        "speaking.breaker_soft_open_seconds", AreaSpeaking, "Live voice breaker: repeated failure",
        "How long a provider's circuit stays open after repeated server, overload or network failures.",
        60, 10, 600, "seconds");

    public static readonly Tunable<int> SpeakingBreakerSoftWindowSeconds = Int(
        "speaking.breaker_soft_window_seconds", AreaSpeaking, "Live voice breaker: failure window",
        "Failures further apart than this do not count as repeated.",
        60, 10, 600, "seconds");

    public static readonly Tunable<int> SpeakingBreakerSoftThreshold = Int(
        "speaking.breaker_soft_threshold", AreaSpeaking, "Live voice breaker: failures to open",
        "How many failures inside the window open the circuit.",
        2, 1, 10, "failures");

    public static readonly Tunable<int> SpeakingBreakerRateLimitDefaultSeconds = Int(
        "speaking.breaker_rate_limit_default_seconds", AreaSpeaking, "Live voice breaker: rate limit pause",
        "Pause used when a provider rate-limits a session creation without saying how long to wait (the pause is held between 5 and 120 seconds).",
        30, 5, 120, "seconds");

    public static readonly Tunable<int> SpeakingProbeFastSeconds = Int(
        "speaking.probe_fast_seconds", AreaSpeaking, "Live voice check: fast interval",
        "How often the live voice catalog check repeats while a configured provider is unverified or its circuit is open.",
        60, 10, 600, "seconds");

    public static readonly Tunable<int> SpeakingProbeSteadySeconds = Int(
        "speaking.probe_steady_seconds", AreaSpeaking, "Live voice check: steady interval",
        "How often the live voice catalog check repeats when every configured provider is healthy.",
        300, 30, 3600, "seconds");

    // Live admission (SP-05)

    public static readonly Tunable<int> SpeakingAdmissionWaiterHeartbeatSeconds = Int(
        "speaking.admission_waiter_heartbeat_seconds", AreaSpeaking, "Queue: waiter heartbeat",
        "A waiter that has not polled for this long has left the line.",
        90, 15, 600, "seconds", configKey: "Speaking:LiveAdmission:WaiterHeartbeatSeconds");

    public static readonly Tunable<int> SpeakingAdmissionMaxWaitSeconds = Int(
        "speaking.admission_max_wait_seconds", AreaSpeaking, "Queue: longest wait kept",
        "Safety bound on how long a place in the line is kept for a learner who keeps polling.",
        7200, 60, 14400, "seconds", configKey: "Speaking:LiveAdmission:MaxWaitSeconds");

    public static readonly Tunable<int> SpeakingAdmissionMaxQueueLength = Int(
        "speaking.admission_max_queue_length", AreaSpeaking, "Queue: longest line",
        "Largest line of waiting learners; beyond it (or beyond what can be served within the longest wait) a new waiter is refused with a retryable error.",
        1000, 1, 100000, "learners", configKey: "Speaking:LiveAdmission:MaxQueueLength");

    public static readonly Tunable<int> SpeakingAdmissionClaimWindowSeconds = Int(
        "speaking.admission_claim_window_seconds", AreaSpeaking, "Queue: claim window",
        "How long a freshly admitted session counts as holding a slot before its subject has started.",
        120, 30, 900, "seconds", configKey: "Speaking:LiveAdmission:ClaimWindowSeconds");

    public static readonly Tunable<int> SpeakingAdmissionExamTtlMinutes = Int(
        "speaking.admission_exam_ttl_minutes", AreaSpeaking, "Queue: admitted exam safety limit",
        "Safety limit after which an admitted AI exam stops holding a slot (nominal length is 16 minutes).",
        45, 10, 240, "minutes", configKey: "Speaking:LiveAdmission:ExamAdmittedTtlMinutes");

    public static readonly Tunable<int> SpeakingAdmissionPracticeTtlMinutes = Int(
        "speaking.admission_practice_ttl_minutes", AreaSpeaking, "Queue: admitted practice safety limit",
        "Safety limit after which an admitted AI practice card stops holding a slot.",
        20, 10, 240, "minutes", configKey: "Speaking:LiveAdmission:PracticeAdmittedTtlMinutes");

    public static readonly Tunable<int> SpeakingAdmissionAverageSessionSeconds = Int(
        "speaking.admission_average_session_seconds", AreaSpeaking, "Queue: average session length",
        "Average time a slot is held, used only to estimate a waiter's remaining wait.",
        900, 60, 3600, "seconds", configKey: "Speaking:LiveAdmission:AverageSessionSeconds");

    public static readonly Tunable<int> SpeakingAdmissionPollSeconds = Int(
        "speaking.admission_poll_seconds", AreaSpeaking, "Queue: learner retry interval",
        "Seconds the learner page waits between admission retries.",
        4, 2, 30, "seconds", configKey: "Speaking:LiveAdmission:PollAfterSeconds");

    public static readonly Tunable<int> SpeakingAdmissionRetentionDays = Int(
        "speaking.admission_retention_days", AreaSpeaking, "Queue: ended admission retention",
        "Days an ended admission row is kept before the sweeper purges it.",
        7, 1, 90, "days", configKey: "Speaking:LiveAdmission:RetentionDays");

    // Compliance leftovers (SP-06)

    public static readonly Tunable<int> SpeakingAudioRetentionDays = Int(
        "speaking.audio_retention_days", AreaSpeaking, "Legacy attempt audio retention",
        "How long uploaded learner Speaking audio on the legacy attempt record is kept before the sweep deletes it.",
        365, 1, 3650, "days", configKey: "Speaking:Compliance:AudioRetentionDays");

    public static readonly Tunable<int> SpeakingCalibrationAudioRetentionDays = Int(
        "speaking.calibration_audio_retention_days", AreaSpeaking, "Calibration recording retention",
        "How long a recording selected as an anonymised calibration example is kept. The consent wording tells the learner 365 days: change the consent text with this value.",
        365, 30, 3650, "days");

    public static readonly Tunable<string> SpeakingConsentText = Text(
        "speaking.consent_text", AreaSpeaking, "Recording consent text",
        "Consent text shown immediately before recording starts. Changing its meaning needs a new consent version from engineering; the text must keep matching the retention periods above.",
        "Your voice is processed during the session to provide AI-powered "
        + "speaking practice and feedback. Recordings are kept for a limited "
        + "period. A recording may be selected, with your identity hidden from "
        + "the reviewer, as an example for quality assurance and calibration of "
        + "our AI grader; selected recordings are kept for up to 365 days and "
        + "may be listened to by qualified expert reviewers for that purpose "
        + "only. You can delete a recording at any time, which also removes it "
        + "from review.", configKey: "Speaking:Compliance:ConsentText");

    public static readonly Tunable<string> SpeakingScoreDisclaimer = Text(
        "speaking.score_disclaimer", AreaSpeaking, "Score disclaimer banner",
        "Banner shown on Speaking results reminding learners the score is an estimate.",
        "Estimated score, not an official OET result. Use this as a "
        + "practice indicator only.", configKey: "Speaking:Compliance:ScoreDisclaimer");

    public static readonly Tunable<string> SpeakingScoreDisclaimerCopy = Text(
        "speaking.score_disclaimer_copy", AreaSpeaking, "Short score disclaimer",
        "Shorter disclaimer shown inside the pre-recording consent banner.",
        "Practice estimate only. This is not an official OET score or result.", configKey: "Speaking:Compliance:ScoreDisclaimerCopy");

    // Workers and pipeline timing (SP-08, SP-09)

    public static readonly Tunable<int> SpeakingExamSweepSeconds = Int(
        "speaking.exam_sweep_seconds", AreaSpeaking, "Exam auto-advance sweep",
        "How often the sweeper advances overdue Speaking exams and ends role-plays past their hard stop.",
        20, 5, 600, "seconds");

    public static readonly Tunable<int> SpeakingCreditHoldSweepMinutes = Int(
        "speaking.credit_hold_sweep_minutes", AreaSpeaking, "Stale credit-hold sweep",
        "How often Speaking credit holds that were never settled are checked.",
        60, 5, 1440, "minutes");

    public static readonly Tunable<int> SpeakingRolePlaySweepHorizonHours = Int(
        "speaking.roleplay_sweep_horizon_hours", AreaSpeaking, "Overdue role-play look-back",
        "An overdue role-play is only finished this long after its hard stop; older abandoned rows are left alone.",
        12, 1, 168, "hours");

    public static readonly Tunable<int> SpeakingRolePlaySweepBatch = Int(
        "speaking.roleplay_sweep_batch", AreaSpeaking, "Role-play sweep batch",
        "Most overdue role-plays handled in one sweep.",
        500, 10, 5000, "sessions");

    public static readonly Tunable<int> SpeakingHangUpHorizonMinutes = Int(
        "speaking.hang_up_horizon_minutes", AreaSpeaking, "Provider hang-up look-back",
        "How long past its hard stop an ended role-play is still swept for provider sessions to hang up.",
        10, 1, 120, "minutes");

    public static readonly Tunable<int> SpeakingAudioRetentionSweepHours = Int(
        "speaking.audio_retention_sweep_hours", AreaSpeaking, "Audio retention sweep",
        "How often expired Speaking audio and live voice transcripts are deleted.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> SpeakingAudioRetentionBatch = Int(
        "speaking.audio_retention_batch", AreaSpeaking, "Audio retention batch",
        "Most items removed in one retention pass.",
        500, 10, 5000, "items");

    public static readonly Tunable<int> SpeakingTutorRoomSweepSeconds = Int(
        "speaking.tutor_room_sweep_seconds", AreaSpeaking, "Live tutor room sweep",
        "How often live tutor rooms are provisioned and closed.",
        30, 5, 600, "seconds");

    public static readonly Tunable<int> SpeakingTutorRoomLookbackMinutes = Int(
        "speaking.tutor_room_lookback_minutes", AreaSpeaking, "Tutor room look-back",
        "A booking that started up to this long ago is still provisioned a room.",
        120, 15, 1440, "minutes");

    public static readonly Tunable<int> SpeakingTutorRoomLookaheadMinutes = Int(
        "speaking.tutor_room_lookahead_minutes", AreaSpeaking, "Tutor room look-ahead",
        "A room is provisioned this long before the booking starts.",
        15, 1, 240, "minutes");

    public static readonly Tunable<int> SpeakingRecordingReadinessPollSeconds = Int(
        "speaking.recording_readiness_poll_seconds", AreaSpeaking, "Tutor recording readiness poll",
        "How often live tutor recordings are checked for readiness.",
        15, 5, 600, "seconds");

    public static readonly Tunable<int> SpeakingTranscriptLeaseMinutes = Int(
        "speaking.transcript_lease_minutes", AreaSpeaking, "Transcription lease",
        "A transcription job marked processing for longer than this is treated as dead and requeued.",
        15, 2, 240, "minutes");

    public static readonly Tunable<int> SpeakingInlineAssessCeilingMinutes = Int(
        "speaking.inline_assess_ceiling_minutes", AreaSpeaking, "Inline assessment ceiling",
        "Longest the grade that follows a transcript may run inline before the canonical assessment path takes over. Must stay under the 30-minute AI operation lease.",
        20, 2, 29, "minutes");

    public static readonly Tunable<int> SpeakingTranscriptClaimAttempts = Int(
        "speaking.transcript_claim_attempts", AreaSpeaking, "Transcription claim attempts",
        "How many times a transcription claim is retried when another worker wins the race.",
        5, 1, 20, "attempts");

    public static readonly Tunable<int> SpeakingGradeMaxAutoRetries = Int(
        "speaking.grade_max_auto_retries", AreaSpeaking, "Automatic Speaking grade re-queues",
        "How many times a Speaking evaluation is re-queued automatically after a retryable failure before the learner is asked to retry. 0 = no automatic retry.",
        4, 0, 20, "times");

    public static readonly Tunable<IReadOnlyList<string>> SpeakingGradeBackoffMinutes = Csv(
        "speaking.grade_backoff_minutes", AreaSpeaking, "Speaking grade re-queue waits",
        "Whole minutes to wait before automatic Speaking retry number 1, 2, 3 ... as a comma-separated list. The last value repeats. Example: 2,5,15,30.",
        "2,5,15,30");

    public static readonly Tunable<int> SpeakingCanonicalTranscriptWaitMinutes = Int(
        "speaking.canonical_transcript_wait_minutes", AreaSpeaking, "Transcript wait before a grade expires",
        "How long a Speaking grade waits for its transcript before the operation is treated as expired.",
        60, 5, 1440, "minutes");

    public static readonly Tunable<int> SpeakingCreditAbandonHours = Int(
        "speaking.credit_abandon_hours", AreaSpeaking, "Abandoned credit hold",
        "A Speaking credit hold still reserved after this long is settled as abandoned.",
        24, 1, 720, "hours");

    public static readonly Tunable<int> SpeakingExamIdleExpiryMinutes = Int(
        "speaking.exam_idle_expiry_minutes", AreaSpeaking, "Idle exam expiry",
        "An exam left idle in the unscored intro for this long is expired.",
        120, 10, 1440, "minutes");

    public static readonly Tunable<int> SpeakingExamDefaultPrepSeconds = Int(
        "speaking.exam_default_prep_seconds", AreaSpeaking, "Default preparation time",
        "Preparation time used when a role-play card carries none.",
        180, 30, 900, "seconds");

    public static readonly Tunable<int> SpeakingTutorClaimTtlMinutes = Int(
        "speaking.tutor_claim_ttl_minutes", AreaSpeaking, "Tutor review claim time-out",
        "An idle tutor review claim is released automatically after this long.",
        15, 1, 240, "minutes");

    public static readonly Tunable<int> SpeakingAnalyticsCacheMinutes = Int(
        "speaking.analytics_cache_minutes", AreaSpeaking, "Speaking analytics cache",
        "How long Speaking analytics results are cached.",
        5, 1, 120, "minutes");

    // Conversation and realtime limits (SP-12)

    public static readonly Tunable<int> SpeakingConversationReplyMaxTokens = Int(
        "speaking.conversation_reply_max_tokens", AreaSpeaking, "Conversation reply length",
        "Output-length parameter sent with each AI conversation partner reply request.",
        600, 100, 8000, "tokens");

    public static readonly Tunable<int> SpeakingConversationEvalMaxTokens = Int(
        "speaking.conversation_eval_max_tokens", AreaSpeaking, "Conversation evaluation length",
        "Output-length parameter sent with the conversation evaluation request.",
        4096, 512, 64000, "tokens");

    public static readonly Tunable<int> SpeakingConversationAdvisorySeconds = Int(
        "speaking.conversation_advisory_seconds", AreaSpeaking, "Conversation advisory time limit",
        "Hard bound on one background conversation advisory call.",
        20, 5, 120, "seconds");

    public static readonly Tunable<int> SpeakingRealtimeMaxActiveStreams = Int(
        "speaking.realtime_max_active_streams", AreaSpeaking, "Realtime transcription streams",
        "Most realtime speech-to-text streams that may be open on one server at once.",
        512, 8, 10000, "streams");

    public static readonly Tunable<int> SpeakingRealtimeMaxBufferedMb = Int(
        "speaking.realtime_max_buffered_mb", AreaSpeaking, "Realtime audio buffer",
        "Most audio held in memory across all realtime transcription streams.",
        64, 4, 1024, "MB");
}
