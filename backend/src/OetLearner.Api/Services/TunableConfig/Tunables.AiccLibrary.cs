namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre content-library tunables (owner specification v2.1, 12 Nov 2026, sections 10 and 13: export fidelity F04,
/// duplicate guard F08, coverage map F16, clinical currency F17, mock assembler F20, Tutor Book builder F23). Owner directive
/// 2026-10-23: every backend knob is editable from the admin panel. Behaviour-changing switches ship in their safe position.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccLibrary = "AI Command Centre library";

    // ── Duplicate / originality guard (F08) ─────────────────────────────────

    public static readonly Tunable<double> AiccLibDuplicateThreshold = Decimal(
        "aicc.library.duplicate_threshold", AreaAiccLibrary, "Near-duplicate similarity",
        "Two assets of the same skill count as near-duplicates when this share of their 5-word phrases is the same (0.1 = a tenth, 1 = identical). Lower catches more reworded copies but also more false alarms. A Super Admin can always record a written override for a flagged version.",
        0.55, 0.1, 1, "similarity");

    public static readonly Tunable<int> AiccLibDuplicateShingleWords = Int(
        "aicc.library.duplicate_shingle_words", AreaAiccLibrary, "Phrase length for duplicate checks",
        "Duplicate checks compare runs of this many consecutive words. Shorter runs are more forgiving of rewording; longer runs only catch near-verbatim copies.",
        5, 2, 12, "words");

    public static readonly Tunable<int> AiccLibDuplicateMaxCandidates = Int(
        "aicc.library.duplicate_max_candidates", AreaAiccLibrary, "Most assets compared in one duplicate check",
        "A duplicate check compares the version against at most this many other assets of the same skill and says so when the bank is larger. The publication gate runs the same check while the version is being published, so keep this modest: every compared asset's text is loaded.",
        1000, 50, 20000, "assets");

    public static readonly Tunable<bool> AiccLibDuplicateGateEnabled = Bool(
        "aicc.library.duplicate_gate_enabled", AreaAiccLibrary, "Refuse publication of near-duplicates",
        "On (the shipped default) = a version that is a near-duplicate of an already published asset cannot be published until a Super Admin records a written override. Off = the duplicate check is advisory only.",
        true);

    // ── Export fidelity (F04) ───────────────────────────────────────────────

    public static readonly Tunable<bool> AiccLibFidelityGateEnabled = Bool(
        "aicc.library.fidelity_gate_enabled", AreaAiccLibrary, "Require a passing export check before publication",
        "On = a version can be published only after its PDF, editable document, JSON and Markdown exports were checked against the approved text and all matched (run the check on the Library tab). Off (the shipped default) = the check is available but not required.",
        false);

    // ── Coverage map (F16) ──────────────────────────────────────────────────

    public static readonly Tunable<IReadOnlyList<string>> AiccLibCoverageSkills = Csv(
        "aicc.library.coverage_skills", AreaAiccLibrary, "Skills in the coverage grid",
        "Comma-separated skills the coverage map expects content for: writing, speaking, reading, listening.",
        "writing,speaking,reading,listening");

    public static readonly Tunable<IReadOnlyList<string>> AiccLibCoverageProfessions = Csv(
        "aicc.library.coverage_professions", AreaAiccLibrary, "Professions in the coverage grid",
        "Comma-separated professions the coverage map expects content for, for example Medicine, Nursing, Pharmacy. Matching ignores case, spaces and hyphens.",
        "Medicine,Nursing,Pharmacy,Physiotherapy,Dentistry");

    public static readonly Tunable<IReadOnlyList<string>> AiccLibCoverageDifficulties = Csv(
        "aicc.library.coverage_difficulties", AreaAiccLibrary, "Difficulties in the coverage grid",
        "Comma-separated difficulty labels exactly as your assets use them, for example easy, medium, hard.",
        "easy,medium,hard");

    public static readonly Tunable<IReadOnlyList<string>> AiccLibCoverageTopics = Csv(
        "aicc.library.coverage_topics", AreaAiccLibrary, "Specialties or topics in the coverage grid",
        "Optional comma-separated specialties or topics. Empty (the shipped default) = the grid is profession by skill by difficulty and topics are only listed. When set, every topic becomes one more grid dimension.",
        "");

    public static readonly Tunable<int> AiccLibCoverageMinPerCell = Int(
        "aicc.library.coverage_min_per_cell", AreaAiccLibrary, "Approved assets wanted per grid cell",
        "A grid cell is complete when it holds at least this many approved or published assets. Drafts and unreviewed assets never count.",
        1, 1, 50, "assets");

    public static readonly Tunable<int> AiccLibCoverageMaxGapsListed = Int(
        "aicc.library.coverage_max_gaps_listed", AreaAiccLibrary, "Most missing cells listed with a generation request",
        "The coverage map lists at most this many missing cells with a prefilled generation request; the count of all missing cells is always shown.",
        200, 10, 2000, "cells");

    // ── Clinical currency (F17) ─────────────────────────────────────────────

    public static readonly Tunable<int> AiccLibCurrencyDefaultReviewDays = Int(
        "aicc.library.currency_default_review_days", AreaAiccLibrary, "Default guideline review period",
        "A guideline or drug tag added without a review-until date is due for a qualified reviewer this many days after it was added.",
        365, 30, 1825, "days");

    public static readonly Tunable<int> AiccLibCurrencyWarnDays = Int(
        "aicc.library.currency_warn_days", AreaAiccLibrary, "Warn before a guideline review is due",
        "The currency scan lists tags whose review date falls within this many days as due soon. 0 = no early warning.",
        30, 0, 365, "days");

    // ── Mock assembler (F20) ────────────────────────────────────────────────

    public static readonly Tunable<int> AiccLibAssemblerMaxItems = Int(
        "aicc.library.assembler_max_items", AreaAiccLibrary, "Most items in one assembled mock",
        "The mock assembler proposes at most this many items per plan.",
        40, 1, 200, "items");

    public static readonly Tunable<int> AiccLibAssemblerRecentDays = Int(
        "aicc.library.assembler_recent_days", AreaAiccLibrary, "Treat an item as recently used for",
        "An item that went into an approved mock within this many days is put behind every item that did not. 0 = recent use is ignored and only the total use count decides.",
        30, 0, 365, "days");

    // ── Library search, bulk actions, Tutor Book ────────────────────────────

    public static readonly Tunable<int> AiccLibSearchMaxPage = Int(
        "aicc.library.search_max_page", AreaAiccLibrary, "Most rows per library search page",
        "The universal library search returns at most this many assets per page.",
        100, 10, 200, "rows");

    public static readonly Tunable<int> AiccLibBulkMaxItems = Int(
        "aicc.library.bulk_max_items", AreaAiccLibrary, "Most items in one bulk action",
        "A bulk archive or bulk export handles at most this many items per request and reports each item's result.",
        25, 1, 200, "items");

    public static readonly Tunable<int> AiccLibTutorBookMaxAssets = Int(
        "aicc.library.tutor_book_max_assets", AreaAiccLibrary, "Most assets in one Tutor Book",
        "A Tutor Book build accepts at most this many asset versions.",
        60, 1, 300, "assets");

    public static readonly Tunable<int> AiccLibTutorBookMaxContentChars = Int(
        "aicc.library.tutor_book_max_content_chars", AreaAiccLibrary, "Most content in one Tutor Book",
        "A Tutor Book check or build refuses a selection whose approved content totals more than this many characters, before any of it is loaded, so one request cannot exhaust memory. About 6,000 characters make a page, so the default allows a book of well over a thousand pages.",
        8000000, 100000, 60000000, "characters");

    public static readonly Tunable<bool> AiccLibTutorBookAllowOverridden = Bool(
        "aicc.library.tutor_book_allow_overridden", AreaAiccLibrary, "Allow overridden approvals in a Tutor Book",
        "Off (the shipped default) = a version that was approved through a Super Admin override of a review problem can never go into a Tutor Book, because its answer key is not VERIFIED. On = it may, and the book's build record names it.",
        false);
}
