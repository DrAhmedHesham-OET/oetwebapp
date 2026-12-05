namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre Playground, operations and governance tunables (owner specification v2.1, 12 Nov 2026; owner directive 2026-10-23:
/// every backend knob is editable from the admin panel). One file per area; see <see cref="Tunables"/>. There is no token quota here:
/// the only money limit is the existing daily dollar limit (<c>aicc.spend.daily_cap_usd</c>).
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccPlayground = "AI Command Centre: Playground and operations";

    // ── Playground ──────────────────────────────────────────────────────────

    public static readonly Tunable<int> AiccPgMaxInputChars = Int(
        "aicc.playground.max_input_chars", AreaAiccPlayground, "Largest Playground input",
        "The most characters the Playground accepts in the task, constraints and source material together. Longer input is refused before any provider is called.",
        40000, 1000, 400000, "characters");

    public static readonly Tunable<int> AiccPgCompareMaxConfigs = Int(
        "aicc.playground.compare_max_configs", AreaAiccPlayground, "Models in one comparison",
        "The most provider and model configurations one Compare run may put side by side. Every configuration is a separate paid call plus a separate independent review call. The screen stops at this number and so does the server, which counts the generations already recorded for the same comparison id (a caller who starts a new comparison id starts a new count: the daily spend limit is the real money limit).",
        3, 2, 6, "models");

    public static readonly Tunable<string> AiccPgCompareReviewer = Text(
        "aicc.playground.compare_reviewer", AreaAiccPlayground, "Default reviewer for Compare mode",
        "The model that independently reviews each compared output, written as provider|model|effort (for example anthropic|claude-opus-5-5|high; the effort is optional). Blank (the shipped default) = the administrator must name a reviewer on each comparison. The reviewer is never told which model wrote the output and sees one output at a time. The provider must be in the allowed list on 'Providers the Command Centre may call'.",
        "");

    public static readonly Tunable<bool> AiccPgReviewerOtherProvider = Bool(
        "aicc.playground.compare_reviewer_other_provider", AreaAiccPlayground, "Compare reviewer must be from another provider",
        "On = a comparison review is refused when the reviewer belongs to the same provider as the model that wrote the output. Off (the shipped default) = a different model of the same provider is accepted but the result is labelled as not provider-diverse. The same provider and model can never review its own output.",
        false);

    public static readonly Tunable<string> AiccPgSmartSimpleProfile = Text(
        "aicc.playground.smart_simple_profile", AreaAiccPlayground, "Smart mode: cheap profile (simple tasks)",
        "The provider, model and effort Smart mode uses for a simple task, written as provider|model|effort (the effort is optional). Blank (the shipped default) = not configured; Smart mode then uses the next profile that is configured. There is no benchmark-driven routing until representative evaluation data exists: this table is the whole routing rule.",
        "");

    public static readonly Tunable<string> AiccPgSmartStandardProfile = Text(
        "aicc.playground.smart_standard_profile", AreaAiccPlayground, "Smart mode: standard profile",
        "The provider, model and effort Smart mode uses for a standard task, written as provider|model|effort. Blank = not configured; Smart mode then uses the deep profile (never a cheaper one than you set).",
        "");

    public static readonly Tunable<string> AiccPgSmartComplexProfile = Text(
        "aicc.playground.smart_complex_profile", AreaAiccPlayground, "Smart mode: deep profile (complex tasks)",
        "The provider, model and effort Smart mode uses for a complex task, written as provider|model|effort. Blank = not configured; Smart mode then uses the standard profile and says so.",
        "");

    public static readonly Tunable<int> AiccPgSmartStandardMinChars = Int(
        "aicc.playground.smart_standard_min_chars", AreaAiccPlayground, "Smart mode: standard task from this length",
        "A task, constraints and source material of at least this many characters count as at least a standard task.",
        1500, 100, 200000, "characters");

    public static readonly Tunable<int> AiccPgSmartComplexMinChars = Int(
        "aicc.playground.smart_complex_min_chars", AreaAiccPlayground, "Smart mode: complex task from this length",
        "A task, constraints and source material of at least this many characters count as a complex task. If you set it at or below the standard length it is treated as one character above it.",
        6000, 200, 400000, "characters");

    public static readonly Tunable<IReadOnlyList<string>> AiccPgSmartComplexKeywords = Csv(
        "aicc.playground.smart_complex_keywords", AreaAiccPlayground, "Smart mode: words that signal multi-step reasoning",
        "Phrases (comma separated, not case sensitive) that make Smart mode treat a task as needing deeper reasoning when the task text contains one of them. A match adds two points to the task's complexity score (three points or more is a complex task).",
        "differential,contradiction,reconcile,multi-step,clinical reasoning,adversarial,evaluate and compare");

    public static readonly Tunable<int> AiccPgSmartConstraintLines = Int(
        "aicc.playground.smart_constraint_lines", AreaAiccPlayground, "Smart mode: many constraints",
        "A task with at least this many constraint lines adds one point to its complexity score.",
        8, 1, 100, "lines");

    public static readonly Tunable<int> AiccPgApprovalValidDays = Int(
        "aicc.playground.approval_valid_days", AreaAiccPlayground, "Candidate-data approval stays valid for",
        "A Super Admin approval to use anonymised candidate material in the Playground covers exactly one input (it is bound to the input's fingerprint) and expires after this many days.",
        7, 1, 90, "days");

    // ── Operations ──────────────────────────────────────────────────────────

    public static readonly Tunable<int> AiccPgEstimateWindowCalls = Int(
        "aicc.ops.estimate_window_calls", AreaAiccPlayground, "Calls behind a batch estimate",
        "A pre-run batch estimate is the number of calls times the average cost of the most recent successful calls of the same kind (and provider or model, when you choose them) in the usage ledger. This is how many recent calls it averages. It is an estimate, never a quote.",
        50, 5, 500, "calls");

    public static readonly Tunable<IReadOnlyList<string>> AiccPgAlertLadderPct = Csv(
        "aicc.ops.alert_ladder_pct", AreaAiccPlayground, "Spend alert thresholds (percent of the daily limit)",
        "Percentages (comma separated, each from 1 to 1000) of the daily spend limit at which the Command Centre shows a spend alert. The shipped ladder is 50, 75, 90, 100. The same percentages are shown against the monthly spend limit when one is set. Alerts are shown only: they never stop a call (the limits themselves do that).",
        "50,75,90,100");

    public static readonly Tunable<int> AiccPgAlertHistoryDays = Int(
        "aicc.ops.alert_history_days", AreaAiccPlayground, "Days of spend alert history",
        "How many past UTC days the spend alert list looks back over. Past days are compared against today's daily limit.",
        14, 1, 90, "days");

    public static readonly Tunable<double> AiccPgReconcileTolerancePct = Decimal(
        "aicc.ops.reconcile_tolerance_pct", AreaAiccPlayground, "Provider reconciliation tolerance",
        "A provider statement figure that differs from the Command Centre ledger by more than this percentage is flagged and needs a written explanation. The specification's acceptance gate (AT-G3) is 5 percent.",
        5, 0.1, 100, "percent");

    public static readonly Tunable<int> AiccPgErrorViewRows = Int(
        "aicc.ops.error_view_rows", AreaAiccPlayground, "Rows in the error and trace view",
        "How many of the most recent failed jobs and the most recent failed provider calls the error view lists.",
        50, 10, 500, "rows");

    // ── Cost benchmark and monthly forecast (owner quality audit brief, 1 Dec 2026, section 09) ──

    public static readonly Tunable<int> AiccBenchMaxItems = Int(
        "aicc.bench.max_items", AreaAiccPlayground, "Cost benchmark: most items",
        "The most stored inputs (earlier letter tests or generation jobs) one cost benchmark may use. Every item runs once per repeat for each profile, and every run is paid. Default 10, from 1 to 30.",
        10, 1, 30, "items");

    public static readonly Tunable<int> AiccBenchMaxRepeats = Int(
        "aicc.bench.max_repeats", AreaAiccPlayground, "Cost benchmark: most repeats",
        "The most times one cost benchmark may run each item for each profile. Repeats measure consistency: whether the same input on the same profile gives the same result. Default 3, from 1 to 5.",
        3, 1, 5, "repeats");

    // A-02 (owner brief 5 Dec 2026): a new paid benchmark needs an approved budget, so one benchmark has its own dollar cap.
    public static readonly Tunable<double> AiccBenchMaxTotalUsd = Decimal(
        "aicc.bench.max_total_usd", AreaAiccPlayground, "Cost benchmark: approved budget per benchmark (US dollars)",
        "The most one cost benchmark may spend. A benchmark whose estimate is above it is refused before it starts, and a running one stops cleanly before the run that would pass it (the runs before it are kept). Set it to the budget the owner approved. Default 5, from 0.01 to 500.",
        5, 0.01, 500, "USD");

    public static readonly Tunable<int> AiccBenchPollSeconds = Int(
        "aicc.bench.poll_seconds", AreaAiccPlayground, "Cost benchmark: how often the worker looks for a queued benchmark",
        "Seconds between two looks of the ai-worker for a queued cost benchmark. Default 15, from 5 to 300.",
        15, 5, 300, "seconds");

    public static readonly Tunable<int> AiccBenchStaleMinutes = Int(
        "aicc.bench.stale_minutes", AreaAiccPlayground, "Cost benchmark: a run with no progress for this long has stopped",
        "A running cost benchmark that has recorded no finished run for this many minutes is marked failed (the worker was restarted mid-run). It must be longer than the slowest single run (a full assessment can take about 25 minutes). Default 90, from 30 to 720.",
        90, 30, 720, "minutes");

    public static readonly Tunable<int> AiccForecastLettersLetterOnly = Int(
        "aicc.forecast.letters_letter_only", AreaAiccPlayground, "Forecast: letter-only assessments a month",
        "How many letter-only assessments (a letter with no case notes) you expect in a month. The Operations efficiency box multiplies it by the measured mean and 95th-percentile cost of one. A forecast only: it never limits or stops anything. Default 0 (not forecast), from 0 to 100,000.",
        0, 0, 100000, "letters");

    public static readonly Tunable<int> AiccForecastLettersFull = Int(
        "aicc.forecast.letters_full", AreaAiccPlayground, "Forecast: full assessments a month",
        "How many full letter assessments (with case notes) you expect in a month. Multiplied by the measured cost of one full assessment. A forecast only. Default 0 (not forecast), from 0 to 100,000.",
        0, 0, 100000, "letters");

    public static readonly Tunable<int> AiccForecastWritingPacks = Int(
        "aicc.forecast.writing_packs", AreaAiccPlayground, "Forecast: Writing packs generated a month",
        "How many Writing Factory generation jobs (one case-notes and model-answer pack each) you expect in a month. Multiplied by the measured cost of one job. A forecast only. Default 0 (not forecast), from 0 to 100,000.",
        0, 0, 100000, "packs");

    public static readonly Tunable<int> AiccForecastSpeakingScenarios = Int(
        "aicc.forecast.speaking_scenarios", AreaAiccPlayground, "Forecast: Speaking scenarios generated a month",
        "How many Speaking Factory generation jobs (one scenario each) you expect in a month. Multiplied by the measured cost of one job. A forecast only. Default 0 (not forecast), from 0 to 100,000.",
        0, 0, 100000, "scenarios");
}
