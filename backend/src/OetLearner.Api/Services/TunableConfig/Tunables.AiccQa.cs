namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre QA Lab tunables (owner specification v2.1, sections 05, 13 and 15: reviewer performance, regression, escape tracking,
/// disagreement mining, human sampling). Owner directive 2026-10-23: every backend knob is editable from the admin panel. These control how the
/// QA Lab measures and samples; none of them is a token quota and none can switch a provider on (the review and spend switches stay in
/// <c>Tunables.AiCommandCentre.cs</c>).
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccQaLab = "AI Command Centre QA Lab";

    // ── Acceptance targets (AT-W3) ─────────────────────────────────────────

    public static readonly Tunable<int> AiccQaSensitivityTargetPct = Int(
        "aicc.qa.sensitivity_target_percent", AreaAiccQaLab, "Planted critical or high errors that must be found",
        "Share of planted critical and high errors the reviewers must find for an evaluation to count as meeting its target. The specification's AT-W3 asks for at least 18 of 20, which is 90.",
        90, 1, 100, "percent");

    public static readonly Tunable<int> AiccQaMaxFalseAlarmPct = Int(
        "aicc.qa.max_false_alarm_percent", AreaAiccQaLab, "Clean cases that may be wrongly blocked",
        "Largest share of clean cases that may end BLOCKED or carry a critical or high finding. AT-W3 allows 2 of 10, which is 20.",
        20, 0, 100, "percent");

    public static readonly Tunable<int> AiccQaMinPlantedSample = Int(
        "aicc.qa.min_planted_sample", AreaAiccQaLab, "Smallest planted-defect sample that can pass or fail",
        "An evaluation needs at least this many planted critical or high defects before it may say it meets or misses its target. With fewer, the lab shows the numbers and the words \"sample too small\" and claims nothing. AT-W3 uses 20.",
        20, 1, 1000, "defects");

    public static readonly Tunable<int> AiccQaMinCleanSample = Int(
        "aicc.qa.min_clean_sample", AreaAiccQaLab, "Smallest clean-case sample that can pass or fail",
        "An evaluation needs at least this many finished clean cases before the false-alarm rate may be judged. AT-W3 uses 10.",
        10, 1, 1000, "cases");

    // ── Evaluation runs ────────────────────────────────────────────────────

    public static readonly Tunable<int> AiccQaMaxCasesPerRun = Int(
        "aicc.qa.max_cases_per_run", AreaAiccQaLab, "Most cases in one evaluation run",
        "Every case in an evaluation run is sent to the whole review profile (up to five paid reviewers each). This stops one click queuing an unexpectedly large batch. The daily dollar limit still applies on top.",
        60, 1, 500, "cases");

    public static readonly Tunable<int> AiccQaOverviewRuns = Int(
        "aicc.qa.overview_runs", AreaAiccQaLab, "Recent evaluations shown in the trend",
        "How many of the most recent evaluation runs the QA Lab overview scores for its sensitivity trend.",
        12, 3, 50, "runs");

    // ── Human sampling policy (F24, AT-X14) ────────────────────────────────

    public static readonly Tunable<double> AiccQaSampleBasePct = Decimal(
        "aicc.qa.sample_base_percent", AreaAiccQaLab, "Base share of passed versions sent to a human",
        "Every flagged version (an open critical or high finding) always gets a human. On top of that, this share of passed versions is picked by a reproducible hash of the version id and the period, so the same picks can be re-derived. Formula: share = min(maximum, base + step x observed misses).",
        10, 0, 100, "percent");

    public static readonly Tunable<double> AiccQaSampleStepPctPerMiss = Decimal(
        "aicc.qa.sample_step_percent_per_miss", AreaAiccQaLab, "Extra share for each observed miss",
        "Each defect a human found in a sampled pass, and each confirmed post-release incident, inside the look-back period adds this many percentage points to the sampled share, up to the maximum below.",
        5, 0, 50, "percentage points");

    public static readonly Tunable<double> AiccQaSampleMaxPct = Decimal(
        "aicc.qa.sample_max_percent", AreaAiccQaLab, "Largest share of passed versions sent to a human",
        "The sampled share never rises above this, however many misses were observed. It is never lower than the base share.",
        60, 0, 100, "percent");

    public static readonly Tunable<int> AiccQaSampleLookbackDays = Int(
        "aicc.qa.sample_lookback_days", AreaAiccQaLab, "Look-back for observed misses",
        "Misses found by humans in sampled passes, and confirmed post-release incidents, count toward the sampled share for this many days.",
        180, 7, 3650, "days");

    public static readonly Tunable<int> AiccQaSampleMinPasses = Int(
        "aicc.qa.sample_min_passes", AreaAiccQaLab, "Fewest passed versions sampled per period",
        "When a period has passed versions but the hash picks fewer than this, the lowest-scoring ones are added (still reproducible) so a quiet period is never left with no human check at all. 0 = no minimum.",
        1, 0, 100, "versions");

    // ── Disagreement mining (F15) ──────────────────────────────────────────

    public static readonly Tunable<int> AiccQaDisagreementMinCount = Int(
        "aicc.qa.disagreement_min_count", AreaAiccQaLab, "Occurrences before a conflict is listed",
        "A reviewer conflict or a recurring dismissed rule appears in the disagreement report only after it happened at least this many times.",
        2, 1, 100, "times");

    public static readonly Tunable<int> AiccQaDisagreementTop = Int(
        "aicc.qa.disagreement_top", AreaAiccQaLab, "Conflicts listed in the disagreement report",
        "How many of the most frequent recurring conflicts each section of the disagreement report lists for the owner.",
        15, 3, 100, "conflicts");

    public static readonly Tunable<int> AiccQaAnalysisMaxFindings = Int(
        "aicc.qa.analysis_max_findings", AreaAiccQaLab, "Findings a report may read",
        "Safety bound for the disagreement and escape reports: at most this many findings are read for one report, newest first. The report says so when the bound was reached.",
        50000, 1000, 500000, "findings");
}
