namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre Reading and Listening foundation tunables (owner specification v2.1, sections 08 and 09; owner directive 2026-10-23).
/// These only tune the generic checks and the PLANNED solver roles. They invent no exam rule: difficulty, style and blueprint rules stay
/// PENDING SOURCE until the owner supplies and approves them.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccFoundations = "AI Command Centre: Reading and Listening foundations";

    public static readonly Tunable<int> AiccFdSolverMaxInputChars = Int(
        "aicc.foundations.solver_max_input_chars", AreaAiccFoundations, "Longest solver input (characters)",
        "A blind solver or question-only solver call sends one exam part at a time. If one part would be longer than this, that part is not sent (the solver role then counts as failed, never silently skipped).",
        120_000, 10_000, 400_000, "characters");

    public static readonly Tunable<double> AiccFdQuestionOnlyMinConfidence = Decimal(
        "aicc.foundations.question_only_min_confidence", AreaAiccFoundations, "Confidence at which a correct question-only answer is flagged",
        "A question-only solver sees the question and options but not the source. If it picks the key and reports at least this confidence (0 to 1) on a basis other than a plain guess, the item is flagged as possibly answerable from its wording alone.",
        0.7, 0.3, 1, "0 to 1");

    public static readonly Tunable<int> AiccFdTimestampToleranceMs = Int(
        "aicc.foundations.timestamp_tolerance_ms", AreaAiccFoundations, "Audio timestamp tolerance (milliseconds)",
        "How far two audio segments of the same speaker may overlap, and how far an evidence timestamp may sit outside its segment, before the generic audio check reports an error.",
        50, 0, 2000, "ms");

    public static readonly Tunable<int> AiccFdLeakLongestMarginPercent = Int(
        "aicc.foundations.leak_longest_margin_percent", AreaAiccFoundations, "Longest-option margin that is flagged (percent)",
        "The question-only leakage check flags an item when its correct option is longer than every other option by at least this percentage of the next longest option.",
        25, 5, 200, "percent");

    public static readonly Tunable<int> AiccFdLeakPositionRun = Int(
        "aicc.foundations.leak_position_run", AreaAiccFoundations, "Same answer position in a row that is flagged",
        "The leakage check flags an exam when the correct answer sits in the same option position in this many consecutive multiple-choice items.",
        4, 2, 12, "items");
}
