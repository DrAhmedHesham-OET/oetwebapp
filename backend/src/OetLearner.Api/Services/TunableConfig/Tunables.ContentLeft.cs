namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Content, PDF, Reading and Listening tunables, wave 2 (backlog CP-05 and the Reading/Listening/Content leftovers). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaContentLeft = "Content";
    private const string AreaContentLeftReading = "Reading";
    private const string AreaContentLeftListening = "Listening";

    // ── Uploads and imports ─────────────────────────────────────────────────────
    public static readonly Tunable<int> ContentLeftSpeakingImportMaxMb = Int(
        "content.speaking_import_max_mb", AreaContentLeft, "Speaking content import file size",
        "Largest PDF accepted by the Speaking content import in Admin.",
        25, 1, 500, "MB");

    public static readonly Tunable<int> ContentLeftMediaUploadMaxMb = Int(
        "content.media_upload_max_mb", AreaContentLeft, "Media upload size",
        "Largest file accepted by the general media upload endpoint (images and small files used inside content). Chunked paper uploads have their own limits.",
        10, 1, 200, "MB");

    public static readonly Tunable<int> ContentLeftImportMaxEntries = Int(
        "content.import_max_entries", AreaContentLeft, "Files per content import ZIP",
        "Most files a content-folder import ZIP may contain before it is refused.",
        2000, 10, 20000, "files");

    public static readonly Tunable<int> ContentLeftExportRowLimit = Int(
        "content.export_row_limit", AreaContentLeft, "Content export rows",
        "Most papers written into one content-paper CSV export.",
        2000, 100, 50000, "rows");

    // ── CP-05 Learner PDF download limits ───────────────────────────────────────
    public static readonly Tunable<int> ContentLeftWritingPdfDailyLimit = Int(
        "content.writing_pdf_daily_limit", AreaContentLeft, "Writing PDF downloads per day",
        "How many times one person may download the PDF of one Writing attempt in a rolling 24 hours. Past it they are asked to try again tomorrow.",
        10, 1, 1000, "downloads");

    public static readonly Tunable<int> ContentLeftSpeakingPdfDailyLimit = Int(
        "content.speaking_pdf_daily_limit", AreaContentLeft, "Speaking PDF downloads per day",
        "How many times one person may download the PDF of one Speaking result in a rolling 24 hours. Past it they are asked to try again tomorrow.",
        10, 1, 1000, "downloads");

    // ── Reading ─────────────────────────────────────────────────────────────────
    public static readonly Tunable<int> ContentLeftReadingExplanationHeldSeconds = Int(
        "reading.explanation_held_cache_seconds", AreaContentLeftReading, "Reading explanation duplicate hold",
        "How long a freshly generated Reading explanation is held to answer an immediate repeat request (double click, retry) without a second generation.",
        300, 30, 86400, "seconds");

    public static readonly Tunable<int> ContentLeftReadingLessonQuizPassScore = Int(
        "reading.lesson_quiz_pass_score", AreaContentLeftReading, "Reading lesson quiz pass mark",
        "Correct answers (out of the 5 quiz questions) needed to complete a Reading lesson.",
        4, 1, 5, "of 5");

    public static readonly Tunable<int> ContentLeftReadingSeenRecentlyDays = Int(
        "reading.practice_seen_recently_days", AreaContentLeftReading, "Reading practice: recently seen",
        "A Reading practice item the learner saw within this many days is skipped when the next practice set is picked, so sets stay fresh.",
        14, 1, 365, "days");

    public static readonly Tunable<int> ContentLeftReadingVocabDailyReviewCap = Int(
        "reading.vocab_daily_review_cap", AreaContentLeftReading, "Vocabulary reviews per day",
        "Most due vocabulary words offered for review in one day.",
        30, 1, 500, "words");

    public static readonly Tunable<int> ContentLeftReadingXpPerQuestion = Int(
        "reading.xp_per_question", AreaContentLeftReading, "XP: question answered",
        "XP awarded for answering a Reading practice question incorrectly.",
        10, 0, 10000, "XP");

    public static readonly Tunable<int> ContentLeftReadingXpPerCorrect = Int(
        "reading.xp_per_correct", AreaContentLeftReading, "XP: correct answer",
        "XP awarded for answering a Reading practice question correctly.",
        25, 0, 10000, "XP");

    public static readonly Tunable<int> ContentLeftReadingXpPerLesson = Int(
        "reading.xp_per_lesson", AreaContentLeftReading, "XP: lesson completed",
        "XP awarded for completing a Reading lesson.",
        100, 0, 10000, "XP");

    public static readonly Tunable<int> ContentLeftReadingXpPerMock = Int(
        "reading.xp_per_mock", AreaContentLeftReading, "XP: Reading session completed",
        "XP awarded for completing a Reading practice session.",
        250, 0, 10000, "XP");

    // ── Listening ───────────────────────────────────────────────────────────────
    public static readonly Tunable<int> ContentLeftListeningExplanationHeldSeconds = Int(
        "listening.explanation_held_cache_seconds", AreaContentLeftListening, "Listening explanation duplicate hold",
        "How long a freshly generated Listening explanation is held to answer an immediate repeat request (double click, retry) without a second generation.",
        300, 30, 86400, "seconds");

    public static readonly Tunable<int> ContentLeftListeningLessonQuizPassScore = Int(
        "listening.lesson_quiz_pass_score", AreaContentLeftListening, "Listening lesson quiz pass mark",
        "Correct answers (out of the 5 quiz questions) needed to complete a Listening lesson.",
        4, 1, 5, "of 5");

    public static readonly Tunable<int> ContentLeftListeningSeenRecentlyDays = Int(
        "listening.practice_seen_recently_days", AreaContentLeftListening, "Listening practice: recently seen",
        "A Listening practice item the learner saw within this many days is skipped when the next practice set is picked.",
        14, 1, 365, "days");

    public static readonly Tunable<int> ContentLeftListeningPronunciationReviewCap = Int(
        "listening.pronunciation_review_cap", AreaContentLeftListening, "Pronunciation review list size",
        "Most pronunciation review items returned in one request.",
        100, 1, 1000, "items");

    public static readonly Tunable<int> ContentLeftListeningAudioCheckValidHours = Int(
        "listening.audio_check_valid_hours", AreaContentLeftListening, "Sound check stays valid for",
        "How long a passed pathway sound check lets the learner start a strict Listening exam without repeating it.",
        24, 1, 168, "hours");

    public static readonly Tunable<double> ContentLeftListeningWhisperUsdPerMinute = Decimal(
        "listening.whisper_usd_per_minute", AreaContentLeftListening, "Whisper cost rate",
        "US dollars per audio minute recorded as the estimated cost of each Whisper script read. It changes the cost shown in AI usage only, never any limit.",
        0.006, 0, 1, "USD per minute");

    public static readonly Tunable<double> ContentLeftListeningPathwayWeakSkill = Decimal(
        "listening.pathway_weak_skill_score", AreaContentLeftListening, "Pathway: weak skill below",
        "A Listening sub-skill scoring below this (0 to 10) is treated as weak and targeted by the learner's pathway.",
        6, 1, 10);

    public static readonly Tunable<double> ContentLeftListeningPathwayWeakAccent = Decimal(
        "listening.pathway_weak_accent_percent", AreaContentLeftListening, "Pathway: weak accent below",
        "An accent scoring below this percentage is treated as weak and targeted by the learner's pathway.",
        65, 1, 100, "%");

    public static readonly Tunable<double> ContentLeftListeningPathwayAccentVariance = Decimal(
        "listening.pathway_accent_variance", AreaContentLeftListening, "Pathway: accent variance for immersion",
        "When the spread between a learner's best and worst accent exceeds this many points, the pathway adds an accent-immersion week.",
        30, 1, 100, "points");

    public static readonly Tunable<int> ContentLeftListeningPathwayMinWeeks = Int(
        "listening.pathway_min_weeks", AreaContentLeftListening, "Pathway: shortest plan",
        "Fewest weeks in a Listening pathway (also used when the exam date has already passed).",
        4, 1, 52, "weeks");

    public static readonly Tunable<int> ContentLeftListeningPathwayMaxWeeks = Int(
        "listening.pathway_max_weeks", AreaContentLeftListening, "Pathway: longest plan",
        "Most weeks in a Listening pathway built towards an exam date. Keep it at or above the shortest plan.",
        16, 1, 52, "weeks");

    public static readonly Tunable<int> ContentLeftListeningPathwayDefaultWeeks = Int(
        "listening.pathway_default_weeks", AreaContentLeftListening, "Pathway: length with no exam date",
        "Weeks in a Listening pathway when the learner has not set an exam date.",
        12, 1, 52, "weeks");

    public static readonly Tunable<int> ContentLeftListeningPathwayMaxFoundationWeeks = Int(
        "listening.pathway_max_foundation_weeks", AreaContentLeftListening, "Pathway: longest foundation phase",
        "Most weeks the pathway's foundation phase may take.",
        2, 1, 10, "weeks");

    public static readonly Tunable<int> ContentLeftListeningPathwayMaxMasteryWeeks = Int(
        "listening.pathway_max_mastery_weeks", AreaContentLeftListening, "Pathway: longest mastery phase",
        "Most weeks the pathway's mastery phase may take.",
        4, 1, 16, "weeks");

    public static readonly Tunable<int> ContentLeftListeningPathwayMinDailyMinutes = Int(
        "listening.pathway_min_daily_minutes", AreaContentLeftListening, "Pathway: shortest daily session",
        "Fewest minutes of Listening practice a pathway schedules per day, even for a learner with very little weekly time.",
        20, 5, 240, "minutes");
}
