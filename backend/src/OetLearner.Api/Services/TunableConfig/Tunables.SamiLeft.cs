namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Sami (AI Learning Companion) tunables, wave 2 (backlog CS-05 and the Companion leftovers). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaSamiLeft = "Sami";

    // ── CS-05 Anti-extraction budget (owner-approved 2026-10-23) ────────────────
    public static readonly Tunable<int> SamiLeftExtractionWindowChars = Int(
        "sami.extraction_window_chars", AreaSamiLeft, "Protected-source quote budget per learner",
        "Most characters of any one protected source (a rulebook, a course document) Sami may quote word for word to one learner within the quote budget window. It stops a learner rebuilding a whole rulebook one question at a time. Raising it weakens that protection.",
        4800, 400, 100000, "characters");

    public static readonly Tunable<int> SamiLeftExtractionWindowHours = Int(
        "sami.extraction_window_hours", AreaSamiLeft, "Protected-source quote budget window",
        "How long the protected-source quote budget lasts before it starts again from zero (counted from the first quote). The count is kept in memory, so a restart also resets it.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> SamiLeftVerbatimCharsPerTurn = Int(
        "sami.verbatim_chars_per_turn", AreaSamiLeft, "Quoted characters per source per turn",
        "Most characters of one source Sami may reproduce word for word in a single answer. Sami teaches the rule in its own words; it does not reprint the rulebook.",
        1200, 200, 20000, "characters");

    public static readonly Tunable<int> SamiLeftVerbatimChunksPerTurn = Int(
        "sami.verbatim_chunks_per_turn", AreaSamiLeft, "Passages per source per turn",
        "Most passages (chunks) drawn from one source in a single answer.",
        3, 1, 20, "passages");

    // ── Context, hand-offs and notifications ────────────────────────────────────
    public static readonly Tunable<int> SamiLeftLiveAttemptMaxAgeHours = Int(
        "sami.live_attempt_max_age_hours", AreaSamiLeft, "Unfinished attempt counts as in progress for",
        "An unfinished practice or exam attempt younger than this puts Sami into exam mode (it will not help during a live exam). Older unfinished attempts are treated as abandoned.",
        8, 1, 72, "hours");

    public static readonly Tunable<int> SamiLeftSupportCaseWindowDays = Int(
        "sami.support_case_window_days", AreaSamiLeft, "Support hand-off case lifetime",
        "How many days a support case that Sami hands to the team stays open before it expires.",
        14, 1, 365, "days");

    public static readonly Tunable<int> SamiLeftProgressNotifyMaxLearners = Int(
        "sami.progress_notify_max_learners", AreaSamiLeft, "Progress notifications per pass",
        "Most opted-in learners one progress-notification pass looks at (learners with consent are processed in a fixed order, so a very large audience needs a higher value).",
        300, 1, 100000, "learners");

    public static readonly Tunable<int> SamiLeftContextMaxSelectionChars = Int(
        "sami.context_max_selection_chars", AreaSamiLeft, "Selected text sent to Sami",
        "Longest piece of text a learner has highlighted on a page that is passed to Sami as context.",
        2000, 200, 20000, "characters");

    public static readonly Tunable<int> SamiLeftContextMaxAnchorChars = Int(
        "sami.context_max_anchor_chars", AreaSamiLeft, "Selection anchor length",
        "Longest text label that locates the highlighted selection on the page.",
        200, 20, 2000, "characters");

    public static readonly Tunable<int> SamiLeftMemoryPromptEntries = Int(
        "sami.memory_prompt_entries", AreaSamiLeft, "Confirmed memories in each prompt",
        "Most recent confirmed memory entries (learning and journey facts) given to Sami with every turn. More gives Sami more to go on but makes every turn larger.",
        24, 1, 200, "entries");

    // ── Turn resolver word limits ───────────────────────────────────────────────
    public static readonly Tunable<int> SamiLeftResolverMaxDeterministicWords = Int(
        "sami.resolver_max_deterministic_words", AreaSamiLeft, "Fixed-answer message length",
        "Longest message (in words) that may be answered by a fixed, no-model answer. Longer messages go to the model.",
        30, 5, 200, "words");

    public static readonly Tunable<int> SamiLeftResolverMaxLoggedWords = Int(
        "sami.resolver_max_logged_words", AreaSamiLeft, "Location-question message length",
        "Longest message (in words) treated as a short 'where do I find it' navigation question and recorded for wording review.",
        25, 5, 200, "words");

    public static readonly Tunable<int> SamiLeftResolverMaxHybridWords = Int(
        "sami.resolver_max_hybrid_words", AreaSamiLeft, "Semantic-match message length",
        "Longest message (in words) that goes to the embedding and classifier stages. Longer messages are coaching or multi-part requests the model answers itself.",
        18, 3, 100, "words");

    // ── Wording cache and live assets ───────────────────────────────────────────
    public static readonly Tunable<int> SamiLeftWordingMaxChars = Int(
        "sami.wording_max_chars", AreaSamiLeft, "Learned wording length",
        "Longest learner message (in characters) that can be stored as a learned wording for navigation matching.",
        300, 50, 2000, "characters");

    public static readonly Tunable<int> SamiLeftLiveAssetsMaxCount = Int(
        "sami.live_assets_max_count", AreaSamiLeft, "Live-run assets kept",
        "Most test files (PDF and audio for the Sami live response run) held in memory at once.",
        60, 1, 1000, "assets");

    public static readonly Tunable<int> SamiLeftLiveAssetsMaxTotalMb = Int(
        "sami.live_assets_max_total_mb", AreaSamiLeft, "Live-run assets total size",
        "Largest total size of the test files held in memory (the store is emptied by a restart).",
        160, 1, 2048, "MB");

    public static readonly Tunable<int> SamiLeftLiveAssetsMaxAssetMb = Int(
        "sami.live_assets_max_asset_mb", AreaSamiLeft, "Live-run asset size",
        "Largest single test file accepted into the live-run store.",
        20, 1, 256, "MB");

    // ── Index shape (changing these changes how NEW documents are indexed) ──────
    public static readonly Tunable<int> SamiLeftChunkMaxChars = Int(
        "sami.chunk_max_chars", AreaSamiLeft, "Index passage: longest",
        "Longest page kept whole when a document is indexed for Sami; longer pages are split. WARNING: documents already indexed keep their old passages; the new size applies only to documents indexed or re-indexed afterwards. Keep it at or below the quote limit per source per turn.",
        1100, 400, 4000, "characters");

    public static readonly Tunable<int> SamiLeftChunkMinChars = Int(
        "sami.chunk_min_chars", AreaSamiLeft, "Index passage: shortest",
        "Pages shorter than this are merged into the next page when a document is indexed. WARNING: applies only to documents indexed or re-indexed afterwards.",
        200, 50, 1000, "characters");

    public static readonly Tunable<int> SamiLeftVocabularyTermsPerChunk = Int(
        "sami.vocab_terms_per_chunk", AreaSamiLeft, "Vocabulary terms per index passage",
        "How many vocabulary terms are grouped into one indexed passage. WARNING: changing it re-slices the vocabulary index at its next rebuild, which re-embeds the changed passages.",
        12, 3, 50, "terms");
}
