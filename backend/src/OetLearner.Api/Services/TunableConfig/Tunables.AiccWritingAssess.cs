namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre, "Assess a candidate letter": letter detection, the model check of an unclear profession or letter type, and the free page
/// completeness checks (owner brief 5 Dec 2026, W-04 and W-05). Same admin area as the other Writing Factory tunables.
/// </summary>
public static partial class Tunables
{
    public static readonly Tunable<IReadOnlyList<string>> AiccWrAssessProfessions = Csv(
        "aicc.wr.assess_professions", AreaAiccWriting, "Professions a letter may be assessed for",
        "Profession names (comma separated) the Assess a candidate letter page offers and may detect from the text. Default: every profession the platform rulebooks support. A profession whose rule pack is not released is still refused when the assessment starts. This list is separate from 'Professions the Writing Factory may generate for'.",
        "Medicine,Nursing,Dentistry,Pharmacy,Physiotherapy,Veterinary,Optometry,Radiography,OccupationalTherapy,SpeechPathology,Podiatry,Dietetics,OtherAlliedHealth");

    public static readonly Tunable<bool> AiccWrDetectModelFallback = Bool(
        "aicc.wr.detect_model_fallback", AreaAiccWriting, "Ask a model when the profession or letter type is unclear",
        "On (the default): when the profession or letter type is on Auto and the free text check is not sure, one low-cost model call (operation detect_context, through the spend guard and the ledger) reads the task, the sign-off and the start of the letter. If it agrees, the assessment goes ahead; if it disagrees or is unsure, the assessment is refused and you are asked to choose. Off: an unclear profession or letter type is refused at once. Add detect_context to 'Operations that use the light model' to send the call to the light model.",
        true);

    public static readonly Tunable<int> AiccWrDetectModelBodyChars = Int(
        "aicc.wr.detect_model_body_chars", AreaAiccWriting, "Letter text sent to the detection model check",
        "How many characters of the letter body the model check of an unclear profession or letter type reads (the task and the sign-off are always sent). Default 2000, range 500 to 8000.",
        2000, 500, 8000, "characters");

    public static readonly Tunable<int> AiccWrDetectSignOffMaxWords = Int(
        "aicc.wr.detect_signoff_max_words", AreaAiccWriting, "Longest line read as an unsigned letter's sign-off",
        "When a letter has no closing line (Yours sincerely ...), its last lines are read as the writer's sign-off only when each has at most this many words and does not end with a full stop, so a last sentence such as 'please contact the GP.' is never taken as the writer's role. Default 8, range 2 to 20.",
        8, 2, 20, "words");

    public static readonly Tunable<double> AiccWrCompletenessGapMultiple = Decimal(
        "aicc.wr.completeness_gap_multiple", AreaAiccWriting, "Page check: gap that suggests skipped lines",
        "A handwritten page is flagged 'possible skipped lines' when the space from one line to the next is more than this many times the page's usual line spacing. Free: it reads the line positions the handwriting reader returns. Default 3, range 1.5 to 10.",
        3, 1.5, 10, "times");

    public static readonly Tunable<double> AiccWrCompletenessWideLineShare = Decimal(
        "aicc.wr.completeness_wide_line_share", AreaAiccWriting, "Page check: width of a line that looks cut short",
        "A handwritten line wider than this share of the page (0.3 to 1) that was read as only a word or two is flagged 'possible truncated line'. Default 0.6.",
        0.6, 0.3, 1, "share");

    public static readonly Tunable<int> AiccWrCompletenessWideLineMinWords = Int(
        "aicc.wr.completeness_wide_line_min_words", AreaAiccWriting, "Page check: fewest words on a wide line",
        "A wide handwritten line (see the line above) with fewer words than this is flagged 'possible truncated line'. Default 3, range 1 to 10.",
        3, 1, 10, "words");
}
