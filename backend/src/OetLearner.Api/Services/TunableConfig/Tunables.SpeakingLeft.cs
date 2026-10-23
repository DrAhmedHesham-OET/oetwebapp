namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Speaking tunables, wave 2 (backlog SP-10, SP-11 and the Speaking leftovers; owner approved converting the formerly held items
/// on 2026-10-23). Every default equals the value the code used before. None of these is an OetScoring scoring threshold:
/// the 350 pass mark and the raw-to-scaled formulas stay in code.
/// </summary>
public static partial class Tunables
{
    private const string AreaSpeakingLeft = "Speaking";
    private const string AreaSpeakingLeftBooking = "Speaking booking";
    private const string AreaSpeakingLeftCalibration = "Speaking calibration and evidence";

    // ---- SP-10: recording signal checks and evidence gates ---------------------------------------------------------------------

    public static readonly Tunable<int> SpeakingLeftSignalMaxFrames = Int(
        "speaking.signal_max_frames", AreaSpeakingLeftCalibration, "Audio signal check: frames read",
        "A WAV recording longer than this many frames is sampled (every n-th frame) instead of read in full, which bounds the work per recording.",
        1_000_000, 10_000, 20_000_000, "frames");

    public static readonly Tunable<double> SpeakingLeftSignalClippingSample = Decimal(
        "speaking.signal_clipping_sample", AreaSpeakingLeftCalibration, "Audio signal check: clipped sample level",
        "A sample at or above this fraction of full scale (0 to 1) counts as clipped.",
        0.999, 0.5, 1.0);

    public static readonly Tunable<double> SpeakingLeftSignalClippingRatio = Decimal(
        "speaking.signal_clipping_ratio", AreaSpeakingLeftCalibration, "Audio signal check: clipping share",
        "When at least this share of samples is clipped (0.01 = 1 %) the recording is flagged as clipped.",
        0.01, 0.0001, 0.5);

    public static readonly Tunable<double> SpeakingLeftSignalNearSilenceRms = Decimal(
        "speaking.signal_near_silence_rms", AreaSpeakingLeftCalibration, "Audio signal check: near-silence level",
        "A recording whose overall loudness (RMS, 0 to 1) is below this is flagged as near silent.",
        0.003, 0.0001, 0.1);

    public static readonly Tunable<double> SpeakingLeftSignalNoiseRms = Decimal(
        "speaking.signal_noise_rms", AreaSpeakingLeftCalibration, "Audio signal check: severe noise loudness",
        "A recording at or above this loudness (RMS, 0 to 1) with a high zero-crossing rate is flagged as severe noise.",
        0.65, 0.1, 1.0);

    public static readonly Tunable<double> SpeakingLeftSignalNoiseZeroCrossing = Decimal(
        "speaking.signal_noise_zero_crossing", AreaSpeakingLeftCalibration, "Audio signal check: severe noise crossing rate",
        "The zero-crossing rate (0 to 1) at or above which loud audio is flagged as severe noise.",
        0.20, 0.01, 1.0);

    public static readonly Tunable<double> SpeakingLeftEvidenceMinAsrConfidence = Decimal(
        "speaking.evidence_min_asr_confidence", AreaSpeakingLeftCalibration, "Evidence: lowest transcript confidence",
        "A candidate turn whose speech-to-text confidence (0 to 1) is below this sends a simulation to technical review (asr_confidence_low).",
        0.60, 0.0, 1.0);

    public static readonly Tunable<int> SpeakingLeftEvidencePauseGapMs = Int(
        "speaking.evidence_pause_gap_ms", AreaSpeakingLeftCalibration, "Evidence: pause length",
        "A gap of at least this long between two turns of the same speaker counts as a pause in the turn evidence.",
        1000, 100, 10_000, "milliseconds");

    public static readonly Tunable<int> SpeakingLeftEvidenceMonologueMs = Int(
        "speaking.evidence_monologue_ms", AreaSpeakingLeftCalibration, "Evidence: monologue length",
        "A single candidate turn at least this long is recorded as a monologue in the turn evidence.",
        30_000, 5_000, 300_000, "milliseconds");

    public static readonly Tunable<int> SpeakingLeftModerationVarianceThreshold = Int(
        "speaking.moderation_variance_threshold", AreaSpeakingLeftCalibration, "Double-marking variance",
        "When two tutors mark a Speaking session, the largest allowed gap in projected scaled score (0 to 500) between them before the case escalates to a senior moderator.",
        30, 0, 500, "points");

    public static readonly Tunable<double> SpeakingLeftTutorCalibrationRedDrift = Decimal(
        "speaking.tutor_calibration_red_drift", AreaSpeakingLeftCalibration, "Tutor calibration: red drift",
        "A tutor whose mean calibration error (0 to 100 scale) is above this cannot take new bookings until an admin override.",
        40.0, 1.0, 100.0, "points");

    // ---- SP-10: grader calibration pass criteria (owner approved 2026-10-05; strict by design, change deliberately) ------------

    public static readonly Tunable<double> SpeakingLeftCalLinguisticMae = Decimal(
        "speaking.cal_linguistic_mae", AreaSpeakingLeftCalibration, "Calibration: linguistic mean error",
        "Largest allowed mean absolute error (in bands) on each linguistic criterion.", 0.75, 0.05, 3.0, "bands");

    public static readonly Tunable<double> SpeakingLeftCalLinguisticBias = Decimal(
        "speaking.cal_linguistic_bias", AreaSpeakingLeftCalibration, "Calibration: linguistic bias",
        "Largest allowed average over- or under-scoring (in bands) on each linguistic criterion.", 0.5, 0.01, 3.0, "bands");

    public static readonly Tunable<double> SpeakingLeftCalLinguisticAdjacent = Decimal(
        "speaking.cal_linguistic_adjacent", AreaSpeakingLeftCalibration, "Calibration: linguistic within one band",
        "Smallest allowed share of linguistic scores within one band of the expert (0 to 1).", 0.90, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalClinicalMae = Decimal(
        "speaking.cal_clinical_mae", AreaSpeakingLeftCalibration, "Calibration: clinical mean error",
        "Largest allowed mean absolute error (in bands) on each clinical criterion.", 0.5, 0.05, 3.0, "bands");

    public static readonly Tunable<double> SpeakingLeftCalClinicalBias = Decimal(
        "speaking.cal_clinical_bias", AreaSpeakingLeftCalibration, "Calibration: clinical bias",
        "Largest allowed average over- or under-scoring (in bands) on each clinical criterion.", 0.35, 0.01, 3.0, "bands");

    public static readonly Tunable<double> SpeakingLeftCalClinicalExact = Decimal(
        "speaking.cal_clinical_exact", AreaSpeakingLeftCalibration, "Calibration: clinical exact agreement",
        "Smallest allowed share of clinical scores that equal the expert's exactly (0 to 1).", 0.60, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalAudioIntelligibilityMae = Decimal(
        "speaking.cal_audio_intelligibility_mae", AreaSpeakingLeftCalibration, "Calibration: intelligibility from audio",
        "Largest allowed mean absolute error (in bands) on Intelligibility judged from the audio.", 0.75, 0.05, 3.0, "bands");

    public static readonly Tunable<double> SpeakingLeftCalScaledMae = Decimal(
        "speaking.cal_scaled_mae", AreaSpeakingLeftCalibration, "Calibration: score mean error",
        "Largest allowed mean absolute error on the reported score (0 to 500 scale).", 30, 1, 200, "points");

    public static readonly Tunable<double> SpeakingLeftCalScaledBias = Decimal(
        "speaking.cal_scaled_bias", AreaSpeakingLeftCalibration, "Calibration: score bias",
        "Largest allowed average over- or under-scoring on the reported score (0 to 500 scale).", 15, 1, 200, "points");

    public static readonly Tunable<double> SpeakingLeftCalScaledWithin40 = Decimal(
        "speaking.cal_scaled_within_40", AreaSpeakingLeftCalibration, "Calibration: score within 40 points",
        "Smallest allowed share of scores within 40 points of the expert (0 to 1).", 0.80, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalGradeExact = Decimal(
        "speaking.cal_grade_exact", AreaSpeakingLeftCalibration, "Calibration: grade exact agreement",
        "Smallest allowed share of grade letters equal to the expert's (0 to 1).", 0.70, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalGradeAdjacent = Decimal(
        "speaking.cal_grade_adjacent", AreaSpeakingLeftCalibration, "Calibration: grade within one",
        "Smallest allowed share of grade letters within one grade of the expert (0 to 1).", 0.95, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalPassAgreement = Decimal(
        "speaking.cal_pass_agreement", AreaSpeakingLeftCalibration, "Calibration: pass/fail agreement",
        "Smallest allowed share of performances where the grader and the expert agree on pass or fail (0 to 1).", 0.85, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalFalsePass = Decimal(
        "speaking.cal_false_pass", AreaSpeakingLeftCalibration, "Calibration: false passes",
        "Largest allowed share of performances the grader passes but the expert failed (0 to 1).", 0.10, 0.0, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalCriterionRepeat = Decimal(
        "speaking.cal_criterion_repeat", AreaSpeakingLeftCalibration, "Calibration: criterion repeatability",
        "Smallest allowed share of criterion scores that repeat exactly across repeated grades (0 to 1).", 0.80, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalScaledWithin20 = Decimal(
        "speaking.cal_scaled_within_20", AreaSpeakingLeftCalibration, "Calibration: score repeats within 20",
        "Smallest allowed share of repeated scores within 20 points of each other (0 to 1).", 0.90, 0.05, 1.0);

    public static readonly Tunable<double> SpeakingLeftCalPassStable = Decimal(
        "speaking.cal_pass_stable", AreaSpeakingLeftCalibration, "Calibration: pass/fail stability",
        "Smallest allowed share of performances whose pass or fail never flips across repeated grades (0 to 1).", 0.95, 0.05, 1.0);

    public static readonly Tunable<int> SpeakingLeftCalMinimumRepeats = Int(
        "speaking.cal_minimum_repeats", AreaSpeakingLeftCalibration, "Calibration: minimum repeats",
        "How many times every performance must be graded in a validation run.", 2, 1, 5, "grades");

    public static readonly Tunable<int> SpeakingLeftCalRequiredLabelled = Int(
        "speaking.cal_required_labelled", AreaSpeakingLeftCalibration, "Calibration: performances to mark",
        "How many expert-marked performances a calibration report needs before it means anything.", 30, 1, 500, "performances");

    public static readonly Tunable<int> SpeakingLeftCalRequiredPerGrade = Int(
        "speaking.cal_required_per_grade", AreaSpeakingLeftCalibration, "Calibration: marks per grade",
        "How many expert-marked performances each grade letter needs.", 3, 1, 50, "performances");

    public static readonly Tunable<int> SpeakingLeftCalRequiredNearPassLine = Int(
        "speaking.cal_required_near_pass_line", AreaSpeakingLeftCalibration, "Calibration: marks near the pass line",
        "How many expert-marked performances must fall between 320 and 380.", 10, 1, 100, "performances");

    public static readonly Tunable<double> SpeakingLeftCalRequiredAudioShare = Decimal(
        "speaking.cal_required_audio_share", AreaSpeakingLeftCalibration, "Calibration: share with audio",
        "Smallest share of expert-marked performances that must have audio (0 to 1).", 0.8, 0.0, 1.0);

    public static readonly Tunable<int> SpeakingLeftCalRequiredEachSide = Int(
        "speaking.cal_required_each_side", AreaSpeakingLeftCalibration, "Calibration: marks each side of the pass line",
        "How many expert-marked performances are needed just below (320-340) and at or just above (350-380) the pass line.", 4, 1, 50, "performances");

    public static readonly Tunable<int> SpeakingLeftCalMaxAttemptsPerGrade = Int(
        "speaking.cal_max_attempts_per_grade", AreaSpeakingLeftCalibration, "Calibration: attempts per grade",
        "How many times a failed calibration grade is retried before it is left failed.", 3, 1, 10, "attempts");

    public static readonly Tunable<int> SpeakingLeftCalMaxRepeats = Int(
        "speaking.cal_max_repeats", AreaSpeakingLeftCalibration, "Calibration: most repeats",
        "The most repeats an admin may request for one calibration run (never below the minimum repeats).", 5, 1, 20, "grades");

    public static readonly Tunable<int> SpeakingLeftCalQueuedGradeTimeoutMinutes = Int(
        "speaking.cal_queued_grade_timeout_minutes", AreaSpeakingLeftCalibration, "Calibration: queued grade timeout",
        "A calibration grade queued longer than this is treated as stuck and retried.", 60, 5, 1440, "minutes");

    public static readonly Tunable<int> SpeakingLeftCalLearnerDueWindowMinutes = Int(
        "speaking.cal_learner_due_window_minutes", AreaSpeakingLeftCalibration, "Calibration: yield to learners window",
        "The calibration harness waits while a learner grade is due within this many minutes.", 10, 1, 120, "minutes");

    public static readonly Tunable<int> SpeakingLeftCalLearnerStaleMinutes = Int(
        "speaking.cal_learner_stale_minutes", AreaSpeakingLeftCalibration, "Calibration: stranded learner grade",
        "A queued or retrying learner grade untouched for this long is treated as stranded and no longer blocks the calibration harness.", 120, 10, 2880, "minutes");

    // ---- SP-11: tutor booking and no-show policy (PDF values are the defaults; the admin value wins) ---------------------------

    public static readonly Tunable<int> SpeakingLeftBookingTutorWindowDays = Int(
        "speaking.booking_tutor_window_days", AreaSpeakingLeftBooking, "Tutor booking closes before exam",
        "Tutor-led Speaking cannot be booked when the candidate's exam is fewer than this many days away (or no exam date is set).",
        7, 0, 90, "days");

    public static readonly Tunable<int> SpeakingLeftBookingCancellationHours = Int(
        "speaking.booking_cancellation_hours", AreaSpeakingLeftBooking, "Full-refund cancellation window",
        "A candidate cancelling more than this many hours before the session starts gets a full refund; inside it there is none. The cancellation policy text shown to candidates updates with it.",
        24, 1, 168, "hours");

    public static readonly Tunable<IReadOnlyList<string>> SpeakingLeftBookingReminderMinutes = Csv(
        "speaking.booking_reminder_minutes", AreaSpeakingLeftBooking, "Session reminders",
        "Whole minutes before a booked session at which reminders are sent, comma-separated. The default 1440,60,15 is 24 hours, 1 hour and 15 minutes.",
        "1440,60,15");

    public static readonly Tunable<int> SpeakingLeftBookingNoShowGraceMinutes = Int(
        "speaking.booking_no_show_grace_minutes", AreaSpeakingLeftBooking, "No-show grace period",
        "Minutes after a session's scheduled end before an unattended booking is flagged as a no-show.",
        15, 1, 240, "minutes");

    public static readonly Tunable<int> SpeakingLeftBookingNoShowSweepBatch = Int(
        "speaking.booking_no_show_sweep_batch", AreaSpeakingLeftBooking, "No-show sweep batch",
        "Most bookings the no-show sweep handles in one pass.",
        500, 10, 5000, "bookings");

    // ---- Other Speaking leftovers -------------------------------------------------------------------------------------------

    public static readonly Tunable<int> SpeakingLeftReviewVoiceNoteMaxSeconds = Int(
        "speaking.review_voice_note_max_seconds", AreaSpeakingLeft, "Reviewer voice note length",
        "Longest voice note a reviewer may attach to a Speaking review.",
        3600, 30, 14400, "seconds");

    public static readonly Tunable<int> SpeakingLeftPatientOlderFromAge = Int(
        "speaking.patient_older_from_age", AreaSpeakingLeft, "AI patient: older voice from age",
        "A role-play patient aged this many years or more gets the older voice of the live voice provider.",
        45, 18, 90, "years");

    public static readonly Tunable<int> SpeakingLeftPreviewMaxSeconds = Int(
        "speaking.preview_max_seconds", AreaSpeakingLeft, "Voice preview length",
        "How long an admin live-voice preview session runs before it ends.",
        20, 5, 120, "seconds");

    public static readonly Tunable<int> SpeakingLeftImportScannedTextChars = Int(
        "speaking.import_scanned_text_chars", AreaSpeakingLeft, "Card import: scanned PDF threshold",
        "A card PDF with fewer extractable characters than this is treated as a scan and read with OCR.",
        60, 1, 5000, "characters");

    public static readonly Tunable<int> SpeakingLeftDrillRecordingMaxMb = Int(
        "speaking.drill_recording_max_mb", AreaSpeakingLeft, "Drill recording size",
        "Largest short drill audio recording a learner may upload.",
        5, 1, 100, "MB");

    public static readonly Tunable<int> SpeakingLeftAnalyticsMonthDays = Int(
        "speaking.analytics_month_days", AreaSpeakingLeft, "Speaking analytics: long window",
        "Days of sessions in the learner and admin Speaking analytics (the 30-day view).",
        30, 1, 365, "days");

    public static readonly Tunable<int> SpeakingLeftAnalyticsWeekDays = Int(
        "speaking.analytics_week_days", AreaSpeakingLeft, "Speaking analytics: short window",
        "Days of sessions in the short (7-day) Speaking analytics view.",
        7, 1, 90, "days");

    public static readonly Tunable<int> SpeakingLeftTranscriptRetryMinutes = Int(
        "speaking.transcript_retry_minutes", AreaSpeakingLeft, "Grade retry while transcript is pending",
        "When a card's transcript or grade is still on its way, the grading operation is looked at again after this long.",
        1, 1, 60, "minutes");

    public static readonly Tunable<int> SpeakingLeftLiveContentValidationMs = Int(
        "speaking.live_content_validation_ms", AreaSpeakingLeft, "Live voice content check time",
        "Time one live voice content-readiness validation may take before it is cancelled.",
        250, 50, 5000, "milliseconds");

    public static readonly Tunable<int> SpeakingLeftAdmissionDefaultMaxConcurrent = Int(
        "speaking.admission_default_max_concurrent", AreaSpeakingLeft, "Live AI sessions cap (fallback)",
        "Concurrent live AI Speaking sessions allowed when no cap has been saved on the live admission settings. The saved admission setting, when present, still wins.",
        100, 1, 10_000, "sessions", configKey: "Speaking:LiveAdmission:DefaultMaxConcurrent");

    public static readonly Tunable<int> SpeakingLeftPinnedTimeoutSeconds = Int(
        "speaking.pinned_timeout_seconds", AreaSpeakingLeft, "Pinned grading route time",
        "Wall-clock budget for the whole first (pinned) Speaking grading call before it is cancelled and grading falls back to the next route. 0 means no cap beyond the chain ceiling.",
        900, 0, 1500, "seconds", configKey: "Speaking:Grading:PinnedTimeoutSeconds");
}
