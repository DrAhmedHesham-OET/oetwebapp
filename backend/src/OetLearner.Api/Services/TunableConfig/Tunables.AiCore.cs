namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI core tunables (backlog AI-01..AI-07, AI-09..AI-12, AI-16, AI-17): the gateway coordinator, base spend ceilings,
/// retry and circuit policy, operation worker, grading call shape, provider timeouts, the OpenCode lane, the shared
/// reviewer and the API credit guard. Every default equals the value the code used before the admin panel owned it.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiCore = "AI core";

    // AI-01 operation coordinator
    public static readonly Tunable<bool> AiCoordinationEnabled = Bool(
        "ai.coordination_enabled", AreaAiCore, "Coordinated AI gateway",
        "Opens a durable operation around every AI call (duplicate protection, replay window). Switching it off falls back to the direct gateway path; usage is still recorded per provider call.",
        true, configKey: "Ai:Coordination:Enabled");

    public static readonly Tunable<int> AiReplayWindowSeconds = Int(
        "ai.replay_window_seconds", AreaAiCore, "Duplicate-request window",
        "How long a COMPLETED AI operation keeps absorbing identical requests as duplicates (double-submit guard). After it, the same action counts as new work.",
        300, 0, 86400, "seconds", configKey: "Ai:Coordination:ReplayWindowSeconds");

    public static readonly Tunable<int> AiMaxReplayRounds = Int(
        "ai.max_replay_rounds", AreaAiCore, "Replay attempts per request",
        "How many replay slots one AI request may walk before it is told the work already exists. Applies to the coordinated gateway and to direct AI calls.",
        5, 1, 10, "rounds", configKey: "Ai:Coordination:MaxReplayRounds");

    // AI-02 base spend ceilings (enforced only while the admin spend switch is on; spend is always booked)
    public static readonly Tunable<double> AiScoringDailyLimitUsd = Decimal(
        "ai.scoring_daily_limit_usd", AreaAiCore, "Scoring daily ceiling",
        "Daily dollar ceiling for grading calls (Writing, Speaking, Listening scoring). Refuses calls only while the dollar-spend switch is on.",
        30.00, 0.01, 1000000, "USD");

    public static readonly Tunable<double> AiScoringMonthlyLimitUsd = Decimal(
        "ai.scoring_monthly_limit_usd", AreaAiCore, "Scoring monthly ceiling",
        "Monthly dollar ceiling for grading calls. Refuses calls only while the dollar-spend switch is on.",
        400.00, 0.01, 1000000, "USD");

    public static readonly Tunable<double> AiInteractiveDailyLimitUsd = Decimal(
        "ai.interactive_daily_limit_usd", AreaAiCore, "Interactive daily ceiling",
        "Daily dollar ceiling for interactive learner AI (coach replies, explanations). Refuses calls only while the dollar-spend switch is on.",
        1.00, 0.01, 1000000, "USD");

    public static readonly Tunable<double> AiInteractiveMonthlyLimitUsd = Decimal(
        "ai.interactive_monthly_limit_usd", AreaAiCore, "Interactive monthly ceiling",
        "Monthly dollar ceiling for interactive learner AI. Refuses calls only while the dollar-spend switch is on.",
        10.00, 0.01, 1000000, "USD");

    public static readonly Tunable<double> AiPlatformDailyCapUsd = Decimal(
        "ai.platform_daily_cap_usd", AreaAiCore, "Platform daily cap",
        "Platform-wide daily dollar cap across every non-admin AI class. Refuses calls only while the dollar-spend switch is on.",
        30.00, 0.01, 1000000, "USD");

    public static readonly Tunable<double> AiPlatformMonthlyCapUsd = Decimal(
        "ai.platform_monthly_cap_usd", AreaAiCore, "Platform monthly fallback cap",
        "Monthly platform cap used when the AI global policy has no monthly budget set. Refuses calls only while the dollar-spend switch is on.",
        50.00, 0.01, 1000000, "USD");

    // AI-03 per-call budget hold
    public static readonly Tunable<double> AiDefaultReservationEstimateUsd = Decimal(
        "ai.default_reservation_estimate_usd", AreaAiCore, "Budget hold per AI call",
        "Dollar amount held against the budget before a call's real cost is known; trued up to the real cost right after the call.",
        0.10, 0.01, 100, "USD");

    // AI-04 platform concurrency gate (re-read on every acquire: live)
    public static readonly Tunable<int> AiPlatformMaxInFlight = Int(
        "ai.platform_max_in_flight", AreaAiCore, "Platform AI concurrency",
        "Maximum simultaneous platform-key provider calls in this process. Applies live: raising it takes effect as calls finish; lowering it never aborts calls already running.",
        5, 1, 64, "calls");

    // AI-05 retry policy
    public static readonly Tunable<int> AiMaxProviderRetries = Int(
        "ai.max_provider_retries", AreaAiCore, "Provider retries per call",
        "How many times a provider call is retried after a rate limit, server error or pre-send connection failure. Also the cap for the retry back-off steps.",
        3, 1, 10, "retries");

    public static readonly Tunable<int> AiMaxSchemaRepairRetries = Int(
        "ai.max_schema_repair_retries", AreaAiCore, "Schema repair retries",
        "How many times a reply that fails its JSON schema is repaired and re-requested.",
        1, 0, 5, "retries");

    public static readonly Tunable<int> AiRetryAfterCapSeconds = Int(
        "ai.retry_after_cap_seconds", AreaAiCore, "Longest provider Retry-After honoured",
        "A provider's Retry-After longer than this is capped to it, so a request thread is never pinned for minutes.",
        30, 1, 600, "seconds");

    // AI-06 circuit breaker
    public static readonly Tunable<int> AiCircuitOpenMinutes = Int(
        "ai.circuit_open_minutes", AreaAiCore, "Circuit open time",
        "How long a provider or credential circuit stays open after it trips before a single probe call is let through.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> AiCircuitProbeAbandonedMinutes = Int(
        "ai.circuit_probe_abandoned_minutes", AreaAiCore, "Probe abandoned after",
        "A half-open probe still marked in flight after this long is treated as abandoned. Keep it longer than the longest grading hop budget (15 minutes).",
        20, 1, 1440, "minutes");

    public static readonly Tunable<int> AiCircuitFailureWindowSeconds = Int(
        "ai.circuit_failure_window_seconds", AreaAiCore, "Circuit failure window",
        "Provider failures further apart than this do not count towards the failure threshold.",
        60, 5, 3600, "seconds");

    public static readonly Tunable<int> AiCircuitFailureThreshold = Int(
        "ai.circuit_failure_threshold", AreaAiCore, "Circuit failure threshold",
        "Consecutive provider failures inside the failure window that open the circuit. The Claude Max route never opens regardless of this value.",
        5, 1, 100, "failures");

    // AI-07 operation worker and leasing (read every tick: live)
    public static readonly Tunable<int> AiOperationClaimBatchSize = Int(
        "ai.operation_claim_batch_size", AreaAiCore, "AI worker claim batch",
        "How many leased AI operations the ai-worker claims per tick.",
        10, 1, 100, "operations");

    public static readonly Tunable<int> AiOperationLeaseMinutes = Int(
        "ai.operation_lease_minutes", AreaAiCore, "AI operation lease",
        "How long a claimed AI operation stays leased to one worker before another may take it. Keep it longer than the longest provider call.",
        30, 1, 720, "minutes");

    public static readonly Tunable<int> AiOperationPollSeconds = Int(
        "ai.operation_poll_seconds", AreaAiCore, "AI worker poll interval",
        "How often the ai-worker looks for AI operations to resume.",
        2, 1, 300, "seconds");

    // AI-09 / AI-10 grading call shape
    public static readonly Tunable<int> AiGradingMaxOutputTokens = Int(
        "ai.grading_max_output_tokens", AreaAiCore, "Grading output token ceiling",
        "The max_tokens request parameter sent on Writing and Speaking grading calls (thinking tokens count against it). The default is the Claude 5 output maximum.",
        128000, 1024, 200000, "tokens");

    public static readonly Tunable<string> AiGradingEffortFallback = Choice(
        "ai.grading_effort_fallback", AreaAiCore, "Grading effort fallback",
        "The reasoning depth used for a grading call when its pipeline stage has no effort of its own (a stage's own effort, set on AI Pipelines, always wins).",
        "high", OetLearner.Api.Services.AiPipeline.AiPipelineEffort.Allowed);

    public static readonly Tunable<IReadOnlyList<string>> AiGradingFeatureCodes = Csv(
        "ai.grading_feature_codes", AreaAiCore, "Grading features with extended thinking",
        "Comma-separated AI feature codes that run grading-style extended thinking at the grading effort and the grading output ceiling.",
        "writing.grade,speaking.grade,writing.sample_score");

    // Owner in chat, 15 Dec 2026 ("Move to Claude Max"): the house-style notes may retry on Claude Max although their code names writing.
    // Owner in chat, 17 Dec 2026 (choice C16): the Writing helper tools may too, so they do not fail while there is no API credit.
    public static readonly Tunable<IReadOnlyList<string>> AiClaudeMaxRetryAlwaysFeatures = Csv(
        "ai.claude_max_retry_always_features", AreaAiCore, "Writing and Speaking features that still retry on Claude Max",
        "Comma-separated AI feature codes that retry on Claude Max when the paid API fails, although the Claude Max retry excludes Writing and Speaking. Default: the house-style notes and the Writing helper tools (coach, Ask, rewrite, paraphrase, outline, drill marking). Enter none to switch this off.",
        "writing.canon.detect.v1,writing.coach.v1,writing.coach.suggest,writing.coach.explain,writing.ask.v1,writing.rewrite.v1,writing.paraphrase.v1,writing.outline.v1,writing.drill.grade.v1");

    public static readonly Tunable<string> AiClaudeMaxRetryAlwaysEffort = Choice(
        "ai.claude_max_retry_always_effort", AreaAiCore, "Reasoning effort of those Writing and Speaking retries",
        "The reasoning depth of a retry made for a feature in the list above. It runs inside grading, so it is lower than the general Claude Max retry effort.",
        "medium", OetLearner.Api.Services.AiPipeline.AiPipelineEffort.Allowed);

    // AI-11 provider HTTP timeouts (read per call)
    public static readonly Tunable<int> AiSubscriptionSidecarTimeoutSeconds = Int(
        "ai.subscription_sidecar_timeout_seconds", AreaAiCore, "Subscription sidecar call timeout",
        "Outer timeout of one call to a keyless subscription sidecar over the OpenAI-compatible route (the Codex accounts). Each caller still sets its own, usually shorter, budget. Keep it at or above the Codex sidecar's limit (900 s).",
        900, 10, 3600, "seconds");

    public static readonly Tunable<int> AiStandardProviderTimeoutSeconds = Int(
        "ai.standard_provider_timeout_seconds", AreaAiCore, "Standard provider call timeout",
        "Timeout of one OpenAI-compatible provider call (non-OpenCode). Stay under the reverse-proxy read timeout.",
        300, 10, 3600, "seconds");

    public static readonly Tunable<int> AiUbagFacadeTimeoutSeconds = Int(
        "ai.ubag_facade_timeout_seconds", AreaAiCore, "UBAG facade call timeout",
        "Timeout of one call through the UBAG facade provider.",
        300, 10, 3600, "seconds");

    public static readonly Tunable<int> AiGeminiHttpTimeoutMinutes = Int(
        "ai.gemini_http_timeout_minutes", AreaAiCore, "Gemini native call timeout",
        "Timeout of one call on the Gemini native client.",
        5, 1, 60, "minutes");

    public static readonly Tunable<int> AiHttpClientCeilingMinutes = Int(
        "ai.http_client_ceiling_minutes", AreaAiCore, "Provider HTTP client ceiling",
        "The outer timeout of the shared AI provider HTTP clients; each call sets its own, shorter timeout inside it.",
        30, 1, 120, "minutes");

    // AI-12 OpenCode lane
    public static readonly Tunable<int> AiOpenCodeMaxInFlight = Int(
        "ai.opencode_max_in_flight", AreaAiCore, "OpenCode lane capacity",
        "Maximum simultaneous OpenCode gateway calls in this process. Applies live. One max-effort Sami turn holds a slot across several sequential gateway calls.",
        8, 1, 32, "calls", configKey: "AiOpenAiCompatible:OpenCodeMaxInFlight");

    public static readonly Tunable<int> AiOpenCodeLaneWaitSeconds = Int(
        "ai.opencode_lane_wait_seconds", AreaAiCore, "OpenCode lane queue time",
        "How long a call queues for a free OpenCode lane slot before the learner sees the busy message.",
        90, 1, 900, "seconds");

    public static readonly Tunable<int> AiOpenCodeCallTimeoutSeconds = Int(
        "ai.opencode_call_timeout_seconds", AreaAiCore, "OpenCode call timeout",
        "Timeout of one non-streamed OpenCode call (chat and responses protocols). Keep it below the gateway's edge read limit (about 120 s).",
        100, 10, 1800, "seconds");

    public static readonly Tunable<int> AiOpenCodeMinOutputTokens = Int(
        "ai.opencode_min_output_tokens", AreaAiCore, "OpenCode output token floor",
        "The least max_tokens an OpenCode call requests, so forced thinking cannot use the whole budget before the first answer token.",
        16384, 1024, 131072, "tokens");

    public static readonly Tunable<int> AiOpenCodeMaxOutputTokens = Int(
        "ai.opencode_max_output_tokens", AreaAiCore, "OpenCode output token ceiling",
        "The most max_tokens the length-retry ladder may ask an OpenCode model for.",
        65536, 1024, 262144, "tokens");

    public static readonly Tunable<IReadOnlyList<string>> AiOpenCodeLengthRetryCeilings = Csv(
        "ai.opencode_length_retry_ceilings", AreaAiCore, "OpenCode length-retry ladder",
        "Comma-separated max_tokens values tried in order when an OpenCode answer is cut off by the length limit (one retry per value, then the honest failure).",
        "32768,65536");

    // AI-16 shared reviewer (Writing + Speaking, Codex first then API)
    public static readonly Tunable<int> AiReviewerMaxConcurrency = Int(
        "ai.reviewer_max_concurrency", AreaAiCore, "Reviewer concurrency",
        "Maximum simultaneous Codex reviewer jobs across Writing and Speaking in one process. Applies live. Each Codex account is also one serial sidecar lane.",
        3, 1, 16, "jobs", configKey: "CODEX_REVIEWER_MAX_CONCURRENCY|Reviewer:Shared:MaxConcurrency");

    public static readonly Tunable<int> AiReviewerQueueWaitSeconds = Int(
        "ai.reviewer_queue_wait_seconds", AreaAiCore, "Reviewer queue wait",
        "How long a review waits for a Codex slot before the API fallback takes it.",
        45, 1, 600, "seconds", configKey: "Reviewer:Shared:MaxQueueWaitSeconds");

    public static readonly Tunable<int> AiReviewerCodexAttempts = Int(
        "ai.reviewer_codex_attempts", AreaAiCore, "Codex review attempts",
        "Attempts on the Codex route per review pass before the API fallback.",
        2, 1, 5, "attempts", configKey: "Reviewer:Shared:CodexAttempts");

    public static readonly Tunable<int> AiReviewerCodexAttemptSeconds = Int(
        "ai.reviewer_codex_attempt_seconds", AreaAiCore, "Codex attempt budget",
        "Wall-clock budget of one Codex review attempt.",
        300, 30, 1800, "seconds", configKey: "Reviewer:Shared:CodexAttemptSeconds");

    public static readonly Tunable<int> AiReviewerCodexBudgetSeconds = Int(
        "ai.reviewer_codex_budget_seconds", AreaAiCore, "Codex phase budget",
        "Total budget of the Codex phase for one review (queue wait excluded). Keep queue wait + Codex phase + API fallback inside the Speaking inline ceiling and the Writing claim lease.",
        480, 60, 3600, "seconds", configKey: "Reviewer:Shared:CodexBudgetSeconds");

    public static readonly Tunable<int> AiReviewerCodexRetryDelaySeconds = Int(
        "ai.reviewer_codex_retry_delay_seconds", AreaAiCore, "Codex retry delay",
        "Seconds to wait between transient Codex retries.",
        10, 0, 300, "seconds", configKey: "Reviewer:Shared:CodexRetryDelaySeconds");

    public static readonly Tunable<int> AiReviewerApiAttempts = Int(
        "ai.reviewer_api_attempts", AreaAiCore, "API fallback attempts",
        "Attempts on the fallback provider once Codex has used its policy.",
        1, 1, 5, "attempts", configKey: "Reviewer:Shared:ApiAttempts");

    public static readonly Tunable<int> AiReviewerApiAttemptSeconds = Int(
        "ai.reviewer_api_attempt_seconds", AreaAiCore, "API fallback attempt budget",
        "Wall-clock budget of one API fallback attempt.",
        240, 30, 1800, "seconds", configKey: "Reviewer:Shared:ApiAttemptSeconds");

    // Owner in chat, 17 Dec 2026 (choice C17): a last reviewer step when the Codex accounts and every API step fail.
    public static readonly Tunable<string> AiReviewerBackupProvider = Text(
        "ai.reviewer_backup_provider", AreaAiCore, "Backup reviewer account",
        "Claude subscription provider row the Writing and Speaking reviewer asks last, when the Codex accounts and every API step have failed. It is less independent, because the same account also marks. It uses the API fallback model and time limit. Enter none to switch this off.",
        "writing-claude-sub");

    public static readonly Tunable<string> AiReviewerApiFallbackProvider = Text(
        "ai.reviewer_api_fallback_provider", AreaAiCore, "API fallback provider",
        "Provider row (code) the reviewer falls back to after Codex. Must be an active AI provider.",
        "anthropic", configKey: "Reviewer:Shared:ApiFallbackProvider");

    public static readonly Tunable<string> AiReviewerApiFallbackModel = Text(
        "ai.reviewer_api_fallback_model", AreaAiCore, "API fallback model",
        "Model the reviewer uses on the API fallback route.",
        "claude-opus-5-5", configKey: "Reviewer:Shared:ApiFallbackModel");

    // AI-17 API credit guard
    public static readonly Tunable<string> AiCreditGuardProviderCode = Text(
        "ai.credit_guard_provider_code", AreaAiCore, "Guarded API provider",
        "Provider row (code) whose operator-entered API-credit grant the credit guard watches.",
        "anthropic", configKey: "AiPipeline:CreditGuard:ProviderCode");

    public static readonly Tunable<string> AiCreditGuardPromoteProviderCode = Text(
        "ai.credit_guard_promote_provider_code", AreaAiCore, "Provider the API hop is demoted behind",
        "Subscription hop (provider code) the guarded API hop is moved behind when credit runs low.",
        "writing-claude-sub", configKey: "AiPipeline:CreditGuard:PromoteProviderCode");

    public static readonly Tunable<double> AiCreditGuardReserveUsd = Decimal(
        "ai.credit_guard_reserve_usd", AreaAiCore, "Credit reserve",
        "Remaining API credit at or below which the paid API hop is demoted behind Claude Max for grading runs. Default $5 (owner decision A1, 10 Dec 2026).",
        5.00, 0, 1000000, "USD", configKey: "AiPipeline:CreditGuard:ReserveUsd");

    public static readonly Tunable<double> AiCreditGuardFloorUsd = Decimal(
        "ai.credit_guard_floor_usd", AreaAiCore, "Credit floor",
        "Remaining API credit at or below which the paid API hop is left out of grading runs entirely. Default $3 (owner decision A1, 10 Dec 2026).",
        3.00, 0, 1000000, "USD", configKey: "AiPipeline:CreditGuard:FloorUsd");

    public static readonly Tunable<double> AiCreditGuardAlertEarlyUsd = Decimal(
        "ai.credit_guard_alert_early_usd", AreaAiCore, "Early credit alert",
        "Remaining API credit at or below which the admins get an early-warning alert (once per grant). Notifies only: nothing is purchased and no routing changes. 0 turns it off.",
        7.00, 0, 1000000, "USD");

    public static readonly Tunable<double> AiCreditGuardAlertUrgentUsd = Decimal(
        "ai.credit_guard_alert_urgent_usd", AreaAiCore, "Urgent credit alert",
        "Remaining API credit at or below which the admins get an urgent alert (once per grant). Notifies only: nothing is purchased and no routing changes. 0 turns it off.",
        5.00, 0, 1000000, "USD");

    public static readonly Tunable<bool> AiCreditGuardUnverifiedGuard = Bool(
        "ai.credit_guard_unverified_guard", AreaAiCore, "Guard unverified credit",
        "With no active API-credit grant on record, leave the paid API hop out of grading and reviewer runs (Claude Max, then Gemini, serve) instead of assuming the API is free. Recording a grant with usable credit brings the API back first on the next run.",
        true, configKey: "AiPipeline:CreditGuard:GuardUnverifiedCredit");

    public static readonly Tunable<bool> AiCreditGuardAllFeatures = Bool(
        "ai.credit_guard_all_features", AreaAiCore, "Skip the paid API in every AI feature",
        "While the API credit is exhausted, expired or unverified, no AI feature calls the paid API. A feature with a Claude Max retry or its own fallback uses that; one without fails as it does with no credit. Off: only grading and reviewer runs skip it. Default: on.",
        true);

    public static readonly Tunable<IReadOnlyList<string>> AiRetiredProviderCodes = Csv(
        "ai.retired_provider_codes", AreaAiCore, "Retired provider accounts",
        "Provider codes that no AI pipeline stage may run, even when a saved order still lists them. Default: writing-claude-sub-2, because the owner authorises ONE Claude Max account (writing-claude-sub) only. The record, its history and the saved hop are kept; clear the value only on the owner's written word.",
        "writing-claude-sub-2");

    public static readonly Tunable<int> AiCreditGuardCacheSeconds = Int(
        "ai.credit_guard_cache_seconds", AreaAiCore, "Credit balance cache",
        "How long the computed credit-guard balance is reused before it is recomputed from the ledger.",
        60, 5, 3600, "seconds", configKey: "AiPipeline:CreditGuard:CacheSeconds");

    public static readonly Tunable<IReadOnlyList<string>> AiCreditGuardAlertLadderPct = Csv(
        "ai.credit_guard_alert_ladder_pct", AreaAiCore, "Credit alert ladder",
        "Comma-separated percentages of the credit grant spent at which an admin alert fires.",
        "50,75,90,100", configKey: "AiPipeline:CreditGuard:AlertLadderPct");

    public static readonly Tunable<int> AiCreditGuardConsoleMaxAgeHours = Int(
        "ai.credit_guard_console_max_age_hours", AreaAiCore, "Credit reading maximum age",
        "How many hours the last verified API-credit balance (the Console reading, or the grant entry when there is no reading) stays current. After that the balance is marked stale on the AI Pipelines page and the daily cost report, and the admins get one alert a day. Default 24, range 0 to 720. 0 means a reading never goes stale.",
        24, 0, 720, "hours");

    public static readonly Tunable<string> AiCreditGuardStaleAction = Choice(
        "ai.credit_guard_stale_action", AreaAiCore, "When the credit reading is stale",
        "alert: only mark it stale and alert the admins, routing is unchanged. unverified (default, owner decision DEC-011, 18 Dec 2026): also treat the balance as unverified, so the paid API hop is left out of grading, reviewer and other AI runs until a fresh Console reading is recorded.",
        "unverified", new[] { "alert", "unverified" });
}
