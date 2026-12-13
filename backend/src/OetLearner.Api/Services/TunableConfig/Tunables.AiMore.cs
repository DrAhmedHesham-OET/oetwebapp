using OetLearner.Api.Services.AiPipeline;

namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI extras tunables (backlog AI-13 .. AI-34, owner directive 2026-10-23): streaming, probes, the subscription pool,
/// the rate card, Sami plan figures, monitoring thresholds, TypeSafe / Jev, the assistant and its codebase index.
/// One file per area; see <see cref="Tunables"/>. Every default equals the value the code used before.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiMore = "AI extras";
    private const string AreaAiTypeSafe = "TypeSafe / Jev";

    // ── AI-13 streaming ─────────────────────────────────────────────────────

    public static readonly Tunable<bool> AiStreamEnabled = Bool(
        "ai.stream.enabled", AreaAiMore, "Live streaming of provider answers",
        "Master switch for streaming chat completions from providers that were probed as streaming (OpenCode, Z.AI and other OpenAI-style rows). Off = every answer is requested in one piece, which long reasoning turns can time out on.",
        true, configKey: "AiOpenAiCompatible:OpenCodeStreaming");

    public static readonly Tunable<int> AiStreamDeadlineMinutes = Int(
        "ai.stream.deadline_minutes", AreaAiMore, "Streaming deadline",
        "How long one streamed answer may keep arriving before it is cut off.",
        10, 1, 60, "minutes");

    // ── AI-14 / AI-15 / AI-18 probes and the internal-host allow-list ───────

    public static readonly Tunable<IReadOnlyList<string>> AiProbeInternalHosts = Csv(
        "ai.probe.internal_hosts", AreaAiMore, "Internal AI hosts allowed over plain HTTP",
        "Exact host names (comma separated, for example oet-agent-gateway) that may serve AI provider traffic over plain HTTP on the private network. Exact match only: no suffixes, no IP addresses. Empty = none. Allow-listing a host also makes any existing provider row that points at it callable.",
        "", configKey: "OET_INTERNAL_AI_HOSTS");

    public static readonly Tunable<int> AiProbeConnectionTestSeconds = Int(
        "ai.probe.connection_test_seconds", AreaAiMore, "Provider connection test timeout",
        "Time the basic Test connection call on the AI providers page may take.",
        15, 1, 300, "seconds");

    public static readonly Tunable<int> AiProbeModelTestSeconds = Int(
        "ai.probe.model_test_seconds", AreaAiMore, "Deep model test timeout",
        "Time an end-to-end model test may take. Browser-backed models legitimately need up to about 270 seconds.",
        300, 10, 1800, "seconds");

    public static readonly Tunable<int> AiProbeCapabilitySeconds = Int(
        "ai.probe.capability_seconds", AreaAiMore, "Capability probe timeout",
        "Time each call of the live capability probe (tools, images, JSON mode, streaming ...) may take.",
        45, 5, 600, "seconds");

    public static readonly Tunable<int> AiProbeSidecarModelSeconds = Int(
        "ai.probe.sidecar_model_seconds", AreaAiMore, "Claude Max model check timeout",
        "Time the Test a model on this account check may wait (it can queue behind a running grade). Keep it below the ~120 second edge limit.",
        100, 10, 600, "seconds");

    public static readonly Tunable<int> AiProbeSidecarCredentialSeconds = Int(
        "ai.probe.sidecar_credential_seconds", AreaAiMore, "Codex token check timeout",
        "Time an access-token check on a Codex account may wait (it can queue behind a running grade). Keep it below the ~120 second edge limit.",
        100, 10, 600, "seconds");

    public static readonly Tunable<int> AiProbeCreditCacheMinutes = Int(
        "ai.probe.credit_cache_minutes", AreaAiMore, "Anthropic credit probe cache",
        "How long the last Anthropic credit-availability answer is reused before a new tiny probe call is made.",
        360, 1, 10080, "minutes", configKey: "AiPipeline:CreditProbe:CacheMinutes");

    // ── AI-19 subscription-account pool ─────────────────────────────────────

    public static readonly Tunable<bool> AiPoolSpreadConcurrent = Bool(
        "ai.pool.spread_concurrent", AreaAiMore, "Spread simultaneous work across accounts",
        "On (default): runs that arrive together go to the least busy healthy account of the same class and take turns, so several accounts work at once. Off: every run starts on the account with the most quota left.",
        true);

    public static readonly Tunable<double> AiPoolSwitchPercent = Decimal(
        "ai.pool.switch_percent", AreaAiMore, "Subscription switch threshold (built-in)",
        "Quota use of an account's 5-hour or weekly window at which work moves to another account of the same class. The audited override on the AI Pipelines page wins when it is set.",
        95, 50, 100, "%", configKey: "SubscriptionPool:SwitchPercent");

    public static readonly Tunable<int> AiPoolCooldownFloorMinutes = Int(
        "ai.pool.cooldown_floor_minutes", AreaAiMore, "Subscription cooldown floor",
        "Minimum time an account stays parked after a quota or auth failure when the sidecar gives no reset time.",
        5, 1, 1440, "minutes", configKey: "SubscriptionPool:CooldownFloorMinutes");

    public static readonly Tunable<int> AiPoolRefreshSeconds = Int(
        "ai.pool.refresh_seconds", AreaAiMore, "Subscription usage refresh",
        "How often the pool re-reads each account's usage from its sidecar.",
        45, 5, 3600, "seconds", configKey: "SubscriptionPool:RefreshSeconds");

    public static readonly Tunable<int> AiPoolProbeSeconds = Int(
        "ai.pool.probe_seconds", AreaAiMore, "Subscription usage probe timeout",
        "Time one account's sidecar usage read may take before the account counts as unreachable for this sample.",
        5, 1, 120, "seconds");

    // ── AI-20 pipeline schedule worker ──────────────────────────────────────

    public static readonly Tunable<int> AiScheduleCheckSeconds = Int(
        "ai.schedule.check_seconds", AreaAiMore, "Scheduled order-change check interval",
        "How often each process looks for an owner-scheduled pipeline order change that has fallen due.",
        30, 5, 3600, "seconds");

    // ── AI-21 model rate card (per 1,000 tokens) ────────────────────────────

    /// <summary>The per-1k input, output, cache write and cache read USD price of every model on the rate card, keyed by model id.</summary>
    public static readonly IReadOnlyDictionary<string, (Tunable<double> Input, Tunable<double> Output, Tunable<double> CacheWrite, Tunable<double> CacheRead)> AiRateCardPrices = BuildAiRateCardPrices();

    // The credit guard prices every past Claude call at today's card, so a price change here also moves its remaining-balance estimate.
    private const string AiRateCardNote = " Reporting only: the AI Pipelines dashboard, the credit ledger and the credit guard price calls with it; it never limits a call. A change re-prices past calls too, so it also moves the remaining promotional-credit balance the credit guard estimates, and can make it demote or drop the paid API step sooner or later.";

    private static Dictionary<string, (Tunable<double> Input, Tunable<double> Output, Tunable<double> CacheWrite, Tunable<double> CacheRead)> BuildAiRateCardPrices()
    {
        var prices = new Dictionary<string, (Tunable<double> Input, Tunable<double> Output, Tunable<double> CacheWrite, Tunable<double> CacheRead)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (model, rate) in AiModelRateCard.Defaults)
        {
            var slug = model.ToLowerInvariant().Replace('-', '_').Replace('.', '_');
            prices[model] = (
                Decimal($"ai.rate.{slug}.input_per_1k", AreaAiMore, $"{model}: input price",
                    "List price in USD per 1,000 input tokens." + AiRateCardNote,
                    (double)rate.InputPer1k, 0, 1, "USD per 1k tokens"),
                Decimal($"ai.rate.{slug}.output_per_1k", AreaAiMore, $"{model}: output price",
                    "List price in USD per 1,000 output tokens." + AiRateCardNote,
                    (double)rate.OutputPer1k, 0, 1, "USD per 1k tokens"),
                Decimal($"ai.rate.{slug}.cache_write_per_1k", AreaAiMore, $"{model}: cache write price",
                    "List price in USD per 1,000 input tokens written to the prompt cache (the 5-minute rate, the only cache lifetime the platform requests)." + AiRateCardNote,
                    (double)rate.CacheWritePer1k, 0, 1, "USD per 1k tokens"),
                Decimal($"ai.rate.{slug}.cache_read_per_1k", AreaAiMore, $"{model}: cache read price",
                    "List price in USD per 1,000 input tokens read back from the prompt cache." + AiRateCardNote,
                    (double)rate.CacheReadPer1k, 0, 1, "USD per 1k tokens"));
        }

        return prices;
    }

    // ── AI-22 cost breakdown and live-voice cost assumptions ────────────────

    public static readonly Tunable<double> AiRateLiveVoiceOpenAiPerMinuteUsd = Decimal(
        "ai.rate.live_voice_openai_per_minute_usd", AreaAiMore, "Live voice cost assumption: OpenAI",
        "Starting estimate of the cost of one minute of OpenAI live voice, used by the cost breakdown until a real figure is entered. Not provider billing.",
        0.12, 0, 10, "USD per minute");

    public static readonly Tunable<double> AiRateLiveVoiceGeminiPerMinuteUsd = Decimal(
        "ai.rate.live_voice_gemini_per_minute_usd", AreaAiMore, "Live voice cost assumption: Gemini",
        "Starting estimate of the cost of one minute of Gemini live voice, used by the cost breakdown until a real figure is entered. Not provider billing.",
        0.04, 0, 10, "USD per minute");

    public static readonly Tunable<int> AiRateCostRunGapMinutes = Int(
        "ai.rate.cost_run_gap_minutes", AreaAiMore, "Cost breakdown run gap",
        "Calls more than this far apart are shown as separate runs in the cost breakdown.",
        45, 1, 1440, "minutes");

    public static readonly Tunable<int> AiRateLiveSessionMaxMinutes = Int(
        "ai.rate.live_session_max_minutes", AreaAiMore, "Live voice session length cap (cost view)",
        "Longest live voice session the cost breakdown will count for one session.",
        25, 1, 240, "minutes");

    public static readonly Tunable<int> AiRateCostRunRows = Int(
        "ai.rate.cost_run_rows", AreaAiMore, "Cost breakdown rows read",
        "Most usage rows the cost breakdown reads when it builds the runs table.",
        4000, 100, 50000, "rows");

    public static readonly Tunable<int> AiRateCostRunsShown = Int(
        "ai.rate.cost_runs_shown", AreaAiMore, "Cost breakdown runs shown",
        "Most recent runs listed in the cost breakdown.",
        25, 1, 200, "runs");

    public static readonly Tunable<int> AiRateCostCacheSeconds = Int(
        "ai.rate.cost_cache_seconds", AreaAiMore, "Cost breakdown cache",
        "How long a built cost breakdown is reused before it is rebuilt.",
        60, 1, 3600, "seconds");

    public static readonly Tunable<int> AiRateOverviewCacheSeconds = Int(
        "ai.rate.overview_cache_seconds", AreaAiMore, "AI Pipelines overview cache",
        "How long the AI Pipelines overview numbers are reused before they are rebuilt.",
        60, 1, 3600, "seconds");

    // ── AI-23 Sami OpenCode plan (estimate for the allowance alerts) ────────

    public static readonly Tunable<string> AiSamiPlanName = Text(
        "ai.sami_plan.name", AreaAiMore, "Sami OpenCode plan name",
        "Plan name shown in the Sami allowance monitor and alerts.",
        "OpenCode Go Plus");

    public static readonly Tunable<double> AiSamiDeepseekMonthlyUsd = Decimal(
        "ai.sami_plan.deepseek_monthly_usd", AreaAiMore, "Sami plan: DeepSeek V4.1 Flash monthly limit",
        "Monthly dollar limit of the plan for this model, used to estimate the allowance (alert only, never blocks a call).",
        160, 1, 100000, "USD per month");

    public static readonly Tunable<double> AiSamiGlmMonthlyUsd = Decimal(
        "ai.sami_plan.glm_monthly_usd", AreaAiMore, "Sami plan: GLM-5.3-Flash monthly limit",
        "Monthly dollar limit of the plan for this model, used to estimate the allowance (alert only, never blocks a call).",
        180, 1, 100000, "USD per month");

    public static readonly Tunable<double> AiSamiRolling5hShare = Decimal(
        "ai.sami_plan.rolling_5h_share", AreaAiMore, "Sami plan: 5-hour share of the monthly limit",
        "Fraction of the monthly dollar limit that the plan allows in any 5-hour window (0.2 = 20%).",
        0.2, 0.01, 1);

    public static readonly Tunable<double> AiSamiWeeklyShare = Decimal(
        "ai.sami_plan.weekly_share", AreaAiMore, "Sami plan: weekly share of the monthly limit",
        "Fraction of the monthly dollar limit that the plan allows in any 7-day window (0.5 = 50%).",
        0.5, 0.01, 1);

    // ── AI-24 monitoring thresholds (alert only; nothing here blocks or reorders a call) ─────────

    public static readonly Tunable<int> AiMonitorMinSamples = Int(
        "ai.monitor.min_samples", AreaAiMore, "Monitor: minimum calls before a rate alert",
        "A failure-rate alert (OCR, Sami, reviewer comparison) needs at least this many calls in the window.",
        10, 1, 1000, "calls");

    public static readonly Tunable<double> AiMonitorOcrFailureWarnPct = Decimal(
        "ai.monitor.ocr_failure_warn_pct", AreaAiMore, "Monitor: OCR failure rate (warning)",
        "OCR reads failing at or above this share raise a warning.",
        20, 1, 100, "%");

    public static readonly Tunable<double> AiMonitorOcrFailureCriticalPct = Decimal(
        "ai.monitor.ocr_failure_critical_pct", AreaAiMore, "Monitor: OCR failure rate (critical)",
        "OCR reads failing at or above this share raise a critical alert.",
        40, 1, 100, "%");

    public static readonly Tunable<double> AiMonitorOcrProviderFailPct = Decimal(
        "ai.monitor.ocr_provider_fail_pct", AreaAiMore, "Monitor: single OCR provider failing",
        "One OCR provider failing at or above this share raises a warning for that provider.",
        30, 1, 100, "%");

    public static readonly Tunable<int> AiMonitorHeldWarnMinutes = Int(
        "ai.monitor.held_warn_minutes", AreaAiMore, "Monitor: handwritten letter held too long (warning)",
        "A Paper-Based letter still held after this long raises a warning (the processing sweep should release it).",
        30, 1, 1440, "minutes");

    public static readonly Tunable<int> AiMonitorHeldCriticalMinutes = Int(
        "ai.monitor.held_critical_minutes", AreaAiMore, "Monitor: handwritten letter held too long (critical)",
        "A Paper-Based letter still held after this long raises a critical alert.",
        120, 1, 10080, "minutes");

    public static readonly Tunable<int> AiMonitorBaselineDays = Int(
        "ai.monitor.baseline_days", AreaAiMore, "Monitor: comparison baseline",
        "Cost and token surges are compared with this many days before the window.",
        7, 1, 90, "days");

    public static readonly Tunable<double> AiMonitorCostSpikeMultiple = Decimal(
        "ai.monitor.cost_spike_multiple", AreaAiMore, "Monitor: surge multiple",
        "OCR cost per submission, or reviewer tokens per review, at this many times the baseline raises a surge warning.",
        2, 1, 20, "x");

    public static readonly Tunable<int> AiMonitorAbnormalTokens = Int(
        "ai.monitor.abnormal_tokens", AreaAiMore, "Monitor: abnormal review size",
        "A single review using at least this many tokens is flagged abnormal.",
        250000, 1000, 10000000, "tokens");

    public static readonly Tunable<int> AiMonitorAbnormalMinTokens = Int(
        "ai.monitor.abnormal_min_tokens", AreaAiMore, "Monitor: abnormal review floor",
        "A review is only flagged by the median rule at or above this many tokens.",
        50000, 1000, 10000000, "tokens");

    public static readonly Tunable<double> AiMonitorAbnormalMedianMultiple = Decimal(
        "ai.monitor.abnormal_median_multiple", AreaAiMore, "Monitor: abnormal review median multiple",
        "A review at this many times the median of its type (above the floor) is flagged abnormal.",
        2.5, 1, 20, "x");

    public static readonly Tunable<double> AiMonitorAllowanceWarnPct = Decimal(
        "ai.monitor.allowance_warn_pct", AreaAiMore, "Monitor: subscription allowance (warning)",
        "Reviewer subscription or Sami allowance use at or above this share raises a warning.",
        75, 1, 100, "%");

    public static readonly Tunable<double> AiMonitorAllowanceCriticalPct = Decimal(
        "ai.monitor.allowance_critical_pct", AreaAiMore, "Monitor: subscription allowance (critical)",
        "Reviewer subscription or Sami allowance use at or above this share raises a critical alert.",
        90, 1, 100, "%");

    public static readonly Tunable<int> AiMonitorSamiFailoverMinutes = Int(
        "ai.monitor.sami_failover_minutes", AreaAiMore, "Monitor: Sami failover window",
        "A failed primary Sami call counts as a failover when the fallback model answers the same candidate within this time.",
        2, 1, 60, "minutes");

    public static readonly Tunable<double> AiMonitorSamiFailWarnPct = Decimal(
        "ai.monitor.sami_fail_warn_pct", AreaAiMore, "Monitor: Sami failed requests (warning)",
        "Sami model calls failing at or above this share raise a warning.",
        10, 1, 100, "%");

    public static readonly Tunable<double> AiMonitorSamiFailCriticalPct = Decimal(
        "ai.monitor.sami_fail_critical_pct", AreaAiMore, "Monitor: Sami failed requests (critical)",
        "Sami model calls failing at or above this share raise a critical alert.",
        25, 1, 100, "%");

    public static readonly Tunable<double> AiMonitorSamiFallbackWarnPct = Decimal(
        "ai.monitor.sami_fallback_warn_pct", AreaAiMore, "Monitor: Sami leaning on its fallback",
        "Primary Sami calls answered by the fallback model at or above this share raise a warning.",
        25, 1, 100, "%");

    public static readonly Tunable<int> AiMonitorSamiFallbackMinCalls = Int(
        "ai.monitor.sami_fallback_min_calls", AreaAiMore, "Monitor: Sami fallback minimum calls",
        "The fallback-rate alert needs at least this many primary Sami calls in the window.",
        20, 1, 10000, "calls");

    public static readonly Tunable<int> AiMonitorSamiSpikeMinCalls = Int(
        "ai.monitor.sami_spike_min_calls", AreaAiMore, "Monitor: Sami usage spike floor",
        "The usage-spike alert needs at least this many Sami calls in the last hour.",
        300, 1, 100000, "calls");

    public static readonly Tunable<double> AiMonitorSamiSpikeMultiple = Decimal(
        "ai.monitor.sami_spike_multiple", AreaAiMore, "Monitor: Sami usage spike multiple",
        "Sami calls in the last hour above this many times the hourly average of the previous 23 hours raise a spike warning.",
        3, 1, 50, "x");

    // ── AI-25 TypeSafe / Jev (every switch defaults OFF; the key and URL stay in configuration) ─────

    public static readonly Tunable<bool> AiTypeSafeEnabled = Bool(
        "ai.typesafe.enabled", AreaAiTypeSafe, "Jev master switch",
        "Master kill-switch for every Jev judgment call. Off by default: turn on only after calibration. Each surface below also has its own switch.",
        false, configKey: "TypeSafe:Enabled");

    public static readonly Tunable<string> AiTypeSafeModel = Text(
        "ai.typesafe.model", AreaAiTypeSafe, "Jev pinned model",
        "Pinned Jev model id (never the moving jev-latest alias): thresholds are tuned against a fixed version. Change deliberately and re-run the calibration.",
        "jev-1.13.0", configKey: "TypeSafe:Model");

    public static readonly Tunable<int> AiTypeSafeTimeoutSeconds = Int(
        "ai.typesafe.timeout_seconds", AreaAiTypeSafe, "Jev per-attempt timeout",
        "Time one Jev call may take. Jev calls guard and route work, so a slow answer is worthless.",
        10, 1, 120, "seconds", configKey: "TypeSafe:TimeoutSeconds");

    public static readonly Tunable<int> AiTypeSafeMaxRetries = Int(
        "ai.typesafe.max_retries", AreaAiTypeSafe, "Jev retries",
        "Extra attempts after the first, on rate-limit or overload answers only.",
        2, 0, 10, "retries", configKey: "TypeSafe:MaxRetries");

    public static readonly Tunable<double> AiTypeSafeProbabilityTolerance = Decimal(
        "ai.typesafe.probability_tolerance", AreaAiTypeSafe, "Jev probability sum tolerance",
        "How far an answer's option probabilities may sum from 1 (rounding drift) before the answer is rejected as not normalized. A sum inside this is scaled to exactly 1. Default 0.02; 0 = exact (0.001).",
        0.02, 0, 0.2, "sum");

    public static readonly Tunable<double> AiTypeSafeCostPerInputTokenUsd = Decimal(
        "ai.typesafe.cost_per_input_token_usd", AreaAiTypeSafe, "Jev price per input token",
        "USD per input token (output is free). Only meters the budget hold on usage rows.",
        0.000000042, 0, 0.001, "USD per token", configKey: "TypeSafe:CostPerInputTokenUsd");

    public static readonly Tunable<bool> AiTypeSafeWritingGuardEnabled = Bool(
        "ai.typesafe.writing_guard_enabled", AreaAiTypeSafe, "Jev: Writing submission guard",
        "Pre-grade guard (injection, rule evasion, abuse, gibberish). Flags or blocks; never auto-passes anything.",
        false, configKey: "TypeSafe:WritingGuardEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingGuardEnforced = Bool(
        "ai.typesafe.writing_guard_enforced", AreaAiTypeSafe, "Jev: Writing guard skips the paid grade",
        "Off (default): a guard Block is only recorded and flagged to a tutor, and the letter is still graded. On restores the old behaviour of skipping the paid grade; owner approval required.",
        false, configKey: "TypeSafe:WritingGuardEnforced");

    public static readonly Tunable<bool> AiTypeSafeWritingRouteEnabled = Bool(
        "ai.typesafe.writing_route_enabled", AreaAiTypeSafe, "Jev: Writing request routing",
        "Confidence-gated routing of Writing requests to the right task and feature code.",
        false, configKey: "TypeSafe:WritingRouteEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingVerifyEnabled = Bool(
        "ai.typesafe.writing_verify_enabled", AreaAiTypeSafe, "Jev: Writing citation verify",
        "Checks each AI finding against the letter; contradicted or low-confidence findings record a flag on the letter for optional tutor sampling; the result never waits.",
        false, configKey: "TypeSafe:WritingVerifyEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingCriteriaEnabled = Bool(
        "ai.typesafe.writing_criteria_enabled", AreaAiTypeSafe, "Jev: Writing criteria advisory",
        "Advisory per-criterion Jev scores stored beside the grade. Display only; no scoring path reads them.",
        false, configKey: "TypeSafe:WritingCriteriaEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingOutcomeEnabled = Bool(
        "ai.typesafe.writing_outcome_enabled", AreaAiTypeSafe, "Jev: Writing pass/fail cross-check",
        "Advisory pass/fail cross-check beside the grader's verdict; a flip only records a flag for optional tutor sampling.",
        false, configKey: "TypeSafe:WritingOutcomeEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingFindingsEnabled = Bool(
        "ai.typesafe.writing_findings_enabled", AreaAiTypeSafe, "Jev: Writing finding classification",
        "Classifies each AI finding by criterion and whether the candidate used a valid alternative.",
        false, configKey: "TypeSafe:WritingFindingsEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingCoachNeedEnabled = Bool(
        "ai.typesafe.writing_coach_need_enabled", AreaAiTypeSafe, "Jev: Writing helper need-routing",
        "Decides whether the Writing coach call is needed at all.",
        false, configKey: "TypeSafe:WritingCoachNeedEnabled");

    public static readonly Tunable<bool> AiTypeSafeWritingModelReviewEnabled = Bool(
        "ai.typesafe.writing_model_review_enabled", AreaAiTypeSafe, "Jev: Writing Model Answer review",
        "Jev replacement for the paid Model Answer semantic validator (owner-approved 2026-10-03).",
        false, configKey: "TypeSafe:WritingModelReviewEnabled");

    public static readonly Tunable<bool> AiTypeSafeCompanionRerankEnabled = Bool(
        "ai.typesafe.companion_rerank_enabled", AreaAiTypeSafe, "Jev: Sami retrieval rerank",
        "Reorders Sami's evidence by relevance. Ordering only; never a filter of record.",
        false, configKey: "TypeSafe:CompanionRerankEnabled");

    public static readonly Tunable<bool> AiTypeSafeConversationAdvisoryEnabled = Bool(
        "ai.typesafe.conversation_advisory_enabled", AreaAiTypeSafe, "Jev: AI-patient turn advisory",
        "Advisory judgment of each AI-patient turn. Informational only.",
        false, configKey: "TypeSafe:ConversationAdvisoryEnabled");

    public static readonly Tunable<bool> AiTypeSafeConversationCrosscheckEnabled = Bool(
        "ai.typesafe.conversation_crosscheck_enabled", AreaAiTypeSafe, "Jev: conversation evaluation cross-check",
        "Cross-checks the conversation evaluation. Advisory.",
        false, configKey: "TypeSafe:ConversationCrosscheckEnabled");

    public static readonly Tunable<bool> AiTypeSafeSpeakingReadinessEnabled = Bool(
        "ai.typesafe.speaking_readiness_enabled", AreaAiTypeSafe, "Jev: Speaking readiness",
        "Pre-grade readiness flags. Negative flag only; never skips the grade.",
        false, configKey: "TypeSafe:SpeakingReadinessEnabled");

    public static readonly Tunable<bool> AiTypeSafeSpeakingCrosscheckEnabled = Bool(
        "ai.typesafe.speaking_crosscheck_enabled", AreaAiTypeSafe, "Jev: Speaking cross-check",
        "Post-grade criterion cross-check. Never changes a number.",
        false, configKey: "TypeSafe:SpeakingCrosscheckEnabled");

    public static readonly Tunable<bool> AiTypeSafePronunciationWordsEnabled = Bool(
        "ai.typesafe.pronunciation_words_enabled", AreaAiTypeSafe, "Jev: pronunciation word check",
        "Word-level pronunciation judgment.",
        false, configKey: "TypeSafe:PronunciationWordsEnabled");

    public static readonly Tunable<bool> AiTypeSafeListeningGapVerdictEnabled = Bool(
        "ai.typesafe.listening_gap_verdict_enabled", AreaAiTypeSafe, "Jev: Listening Part A gap verdict",
        "Advisory verdict per Part A gap.",
        false, configKey: "TypeSafe:ListeningGapVerdictEnabled");

    public static readonly Tunable<bool> AiTypeSafeMockWeaknessEnabled = Bool(
        "ai.typesafe.mock_weakness_enabled", AreaAiTypeSafe, "Jev: mock weakness ranking",
        "Ranks the weaknesses shown in a mock report.",
        false, configKey: "TypeSafe:MockWeaknessEnabled");

    public static readonly Tunable<bool> AiTypeSafeAnswerKeyTriageEnabled = Bool(
        "ai.typesafe.answer_key_triage_enabled", AreaAiTypeSafe, "Jev: answer-key dispute triage",
        "Triages answer-key disputes for the admin queue.",
        false, configKey: "TypeSafe:AnswerKeyTriageEnabled");

    public static readonly Tunable<bool> AiTypeSafeExtractionVerifyEnabled = Bool(
        "ai.typesafe.extraction_verify_enabled", AreaAiTypeSafe, "Jev: extraction verification",
        "Verifies admin extraction drafts.",
        false, configKey: "TypeSafe:ExtractionVerifyEnabled");

    public static readonly Tunable<bool> AiTypeSafeResponseVerifyEnabled = Bool(
        "ai.typesafe.response_verify_enabled", AreaAiTypeSafe, "Jev: Reading / Listening explanation review",
        "Reviews generated explanations before they are kept.",
        false, configKey: "TypeSafe:ResponseVerifyEnabled");

    public static readonly Tunable<bool> AiTypeSafeDevelopmentTriageEnabled = Bool(
        "ai.typesafe.development_triage_enabled", AreaAiTypeSafe, "Jev: owner console triage",
        "Triages owner messages in the agent console.",
        false, configKey: "TypeSafe:DevelopmentTriageEnabled");

    public static readonly Tunable<double> AiTypeSafeOutcomeConfidenceThreshold = Decimal(
        "ai.typesafe.outcome_confidence_threshold", AreaAiTypeSafe, "Jev threshold: outcome confidence",
        "A pass/fail answer must be at least this confident either way before a flip counts.",
        0.70, 0, 1, configKey: "TypeSafe:OutcomeConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeCrosscheckDivergenceThreshold = Decimal(
        "ai.typesafe.crosscheck_divergence_threshold", AreaAiTypeSafe, "Jev threshold: cross-check divergence",
        "Distance (0 to 1 of the criterion scale) between the grader and Jev that counts as divergence.",
        0.34, 0, 1, configKey: "TypeSafe:CrosscheckDivergenceThreshold");

    public static readonly Tunable<double> AiTypeSafeCrosscheckConfidenceThreshold = Decimal(
        "ai.typesafe.crosscheck_confidence_threshold", AreaAiTypeSafe, "Jev threshold: cross-check confidence",
        "Minimum Jev confidence for a score or choice to be used at all; lower is treated as no signal.",
        0.60, 0, 1, configKey: "TypeSafe:CrosscheckConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeReadinessFlagThreshold = Decimal(
        "ai.typesafe.readiness_flag_threshold", AreaAiTypeSafe, "Jev threshold: Speaking readiness flag",
        "Any readiness signal at or above this flags the submission for tutor attention.",
        0.80, 0, 1, configKey: "TypeSafe:ReadinessFlagThreshold");

    public static readonly Tunable<double> AiTypeSafeCoachSkipConfidenceThreshold = Decimal(
        "ai.typesafe.coach_skip_confidence_threshold", AreaAiTypeSafe, "Jev threshold: skip the coach call",
        "A nothing-needed answer must reach this confidence before the coach call may be skipped.",
        0.85, 0, 1, configKey: "TypeSafe:CoachSkipConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeResponseConfidenceThreshold = Decimal(
        "ai.typesafe.response_confidence_threshold", AreaAiTypeSafe, "Jev threshold: explanation review",
        "Confidence needed for an explanation-review verdict to count.",
        0.80, 0, 1, configKey: "TypeSafe:ResponseConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeDevelopmentConfidenceThreshold = Decimal(
        "ai.typesafe.development_confidence_threshold", AreaAiTypeSafe, "Jev threshold: owner console triage",
        "Confidence needed for a triage verdict to count.",
        0.80, 0, 1, configKey: "TypeSafe:DevelopmentConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeGuardBlockThreshold = Decimal(
        "ai.typesafe.guard_block_threshold", AreaAiTypeSafe, "Jev threshold: guard block",
        "Any single guard signal at or above this blocks the submission from the paid grade (flagged to a human).",
        0.80, 0, 1, configKey: "TypeSafe:GuardBlockThreshold");

    public static readonly Tunable<double> AiTypeSafeGuardReviewThreshold = Decimal(
        "ai.typesafe.guard_review_threshold", AreaAiTypeSafe, "Jev threshold: guard review",
        "At or above this (below the block threshold) the submission proceeds but is logged for calibration.",
        0.50, 0, 1, configKey: "TypeSafe:GuardReviewThreshold");

    public static readonly Tunable<double> AiTypeSafeRouteConfidenceThreshold = Decimal(
        "ai.typesafe.route_confidence_threshold", AreaAiTypeSafe, "Jev threshold: routing confidence",
        "The router must reach this confidence before it may override the caller's explicit request.",
        0.70, 0, 1, configKey: "TypeSafe:RouteConfidenceThreshold");

    public static readonly Tunable<double> AiTypeSafeVerifyConfidenceThreshold = Decimal(
        "ai.typesafe.verify_confidence_threshold", AreaAiTypeSafe, "Jev threshold: citation verify",
        "A supported verdict below this confidence counts as unproven and records a flag for optional tutor sampling.",
        0.60, 0, 1, configKey: "TypeSafe:VerifyConfidenceThreshold");

    public static readonly Tunable<int> AiTypeSafeVerifyMaxFindingsPerCall = Int(
        "ai.typesafe.verify_max_findings_per_call", AreaAiTypeSafe, "Jev: findings verified per call",
        "Most findings verified in one call; the rest are left unverified rather than verified blind.",
        12, 1, 100, "findings", configKey: "TypeSafe:VerifyMaxFindingsPerCall");

    public static readonly Tunable<int> AiTypeSafeBreakerFailureThreshold = Int(
        "ai.typesafe.breaker_failure_threshold", AreaAiTypeSafe, "Jev circuit breaker: failures",
        "Consecutive failed sends before Jev calls short-circuit platform-wide. Callers carry on without the judgment.",
        5, 1, 100, "failures", configKey: "TypeSafe:BreakerFailureThreshold");

    public static readonly Tunable<int> AiTypeSafeBreakerCooldownSeconds = Int(
        "ai.typesafe.breaker_cooldown_seconds", AreaAiTypeSafe, "Jev circuit breaker: cooldown",
        "How long Jev calls stay short-circuited after the breaker trips.",
        30, 1, 3600, "seconds", configKey: "TypeSafe:BreakerCooldownSeconds");

    // ── AI-27 / AI-28 deployment flags (default OFF) ────────────────────────

    public static readonly Tunable<bool> AiMockAllowProductionProviders = Bool(
        "ai.mock.allow_production_providers", AreaAiMore, "Allow mock providers in production (emergency only)",
        "Lets the realtime speech-to-text checks accept the mock provider in production. Off by default and only for an approved emergency. The startup safety check still reads the deployment setting Features:AllowProductionMockProviders.",
        false, configKey: "Features:AllowProductionMockProviders");

    public static readonly Tunable<bool> AiAntigravityRoutesEnabled = Bool(
        "ai.antigravity.routes_enabled", AreaAiMore, "Antigravity gateway route takeover",
        "Rollout gate that lets the seeder point features at the Antigravity agent gateway. Keep off until the gateway key, the service token and a smoke test are ready. Read when the gateway routes are seeded, so it applies after the next restart.",
        false, restartRequired: true, configKey: "ANTIGRAVITY_GATEWAY_ROUTES_ENABLED");

    // ── AI-29 / AI-30 assistant ─────────────────────────────────────────────

    public static readonly Tunable<string> AiAssistantAdminDefaultModel = Text(
        "ai.assistant.admin_default_model", AreaAiMore, "Admin assistant default model",
        "Model used by the admin assistant when no feature route or pin overrides it.",
        "glm-5");

    public static readonly Tunable<string> AiAssistantExpertDefaultModel = Text(
        "ai.assistant.expert_default_model", AreaAiMore, "Tutor assistant default model",
        "Model used by the tutor assistant when no feature route or pin overrides it.",
        "glm-5");

    public static readonly Tunable<string> AiAssistantLearnerDefaultModel = Text(
        "ai.assistant.learner_default_model", AreaAiMore, "Candidate assistant built-in default model",
        "Built-in default shown for the candidate assistant role when no feature route is saved.",
        "glm-5");

    public static readonly Tunable<double> AiAssistantTemperature = Decimal(
        "ai.assistant.temperature", AreaAiMore, "Assistant answer temperature",
        "Sampling temperature for every assistant turn (Sami, tutor and admin). Lower is steadier, higher is more varied.",
        0.7, 0, 2);

    public static readonly Tunable<IReadOnlyList<string>> AiAssistantLearnerExtraModels = Csv(
        "ai.assistant.learner_extra_models", AreaAiMore, "Extra models a candidate may pick",
        "Comma separated model ids offered to candidates in addition to the default and the UBAG list. A Claude id here is still never served to a candidate. Widening this list widens candidate entitlement.",
        "claude-haiku-5-5");

    public static readonly Tunable<int> AiAssistantMaxImagesPerTurn = Int(
        "ai.assistant.max_images_per_turn", AreaAiMore, "Assistant: images per message",
        "Most images a user may attach to one assistant message.",
        3, 1, 10, "images");

    public static readonly Tunable<int> AiAssistantMaxImageMb = Int(
        "ai.assistant.max_image_mb", AreaAiMore, "Assistant: image size",
        "Largest single image attachment.",
        5, 1, 20, "MB");

    public static readonly Tunable<int> AiAssistantMaxDocumentChars = Int(
        "ai.assistant.max_document_chars", AreaAiMore, "Assistant: document text size",
        "Most characters of document text accepted with one assistant message.",
        60000, 1000, 500000, "characters");

    public static readonly Tunable<int> AiAssistantMaxAudioMb = Int(
        "ai.assistant.max_audio_mb", AreaAiMore, "Assistant: voice note size",
        "Largest voice note accepted with one assistant message.",
        20, 1, 100, "MB");

    // ── AI-31 / AI-33 codebase index ────────────────────────────────────────

    public static readonly Tunable<int> AiIndexStartupDelaySeconds = Int(
        "ai.index.startup_delay_seconds", AreaAiMore, "Codebase index: first run delay",
        "Wait after startup before the first codebase indexing pass.",
        30, 0, 3600, "seconds");

    public static readonly Tunable<int> AiIndexReindexHours = Int(
        "ai.index.reindex_hours", AreaAiMore, "Codebase index: re-index interval",
        "How often the codebase is re-indexed (a manual re-index is always available).",
        6, 1, 168, "hours");

    public static readonly Tunable<int> AiIndexFileBatchSize = Int(
        "ai.index.file_batch_size", AreaAiMore, "Codebase index: files per batch",
        "Files read and embedded together in one batch.",
        10, 1, 200, "files");

    public static readonly Tunable<int> AiIndexMaxFileKb = Int(
        "ai.index.max_file_kb", AreaAiMore, "Codebase index: largest file",
        "Files larger than this are skipped.",
        100, 10, 5000, "KB");

    public static readonly Tunable<IReadOnlyList<string>> AiIndexSkippedDirectories = Csv(
        "ai.index.skipped_directories", AreaAiMore, "Codebase index: skipped folders",
        "Folder names (comma separated) that are never indexed, wherever they appear in the path.",
        "node_modules,.git,dist,coverage,.next,bin,obj,.vs,.idea,wwwroot,Migrations");

    // ── AI-34 route benchmark runner ────────────────────────────────────────

    public static readonly Tunable<int> AiBenchCaseTimeoutSeconds = Int(
        "ai.bench.case_timeout_seconds", AreaAiMore, "Route benchmark: case timeout",
        "Time one benchmark case may take before it is recorded as failed.",
        110, 10, 900, "seconds");

    public static readonly Tunable<double> AiBenchTemperature = Decimal(
        "ai.bench.temperature", AreaAiMore, "Route benchmark: temperature",
        "Sampling temperature of the benchmark corpus calls.",
        0.2, 0, 2);
}
