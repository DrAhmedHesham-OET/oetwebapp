namespace OetLearner.Api.Services.TunableConfig;

/// <summary>AI cost control and provider-failure handling (owner order 2026-10-23). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiCost = "AI cost and failures";

    // ── Background embedding jobs ───────────────────────────────────────────

    public static readonly Tunable<bool> AiBackgroundEmbeddingEnabled = Bool(
        "ai.background_embedding_enabled", AreaAiCost, "Background embedding jobs",
        "On (default): the repair and code-search jobs embed text that has no vector under the current model. Off pauses all of them; live candidate questions, Sami wording matching and admin-click rebuilds keep working.",
        true);

    public static readonly Tunable<bool> AiBackgroundBudgetEnforced = Bool(
        "ai.background_budget_enforced", AreaAiCost, "Pause background embedding at the daily budget",
        "Off (default): the daily budget below only raises an alert in the cost report. On: background embedding jobs pause for the rest of the UTC day once their estimated cost reaches the budget. Candidate questions are never affected.",
        false);

    public static readonly Tunable<double> AiBackgroundEmbeddingDailyBudgetUsd = Decimal(
        "ai.background_embedding_daily_budget_usd", AreaAiCost, "Background embedding daily budget",
        "Estimated list-price cost per UTC day that background embedding jobs may reach before the report alerts (or the jobs pause, when the switch above is on). Free-token allowance is not subtracted.",
        2, 0.1, 1000, "USD");

    public static readonly Tunable<int> AiEmbeddingQueryCacheMinutes = Int(
        "ai.embedding_query_cache_minutes", AreaAiCost, "Embedding query cache",
        "How long the vector of a learner or admin question is kept in memory so the same question is not embedded twice. 0 turns the cache off.",
        360, 0, 1440, "minutes");

    public static readonly Tunable<int> AiEmbeddingFailureBackoffMinutes = Int(
        "ai.embedding_failure_backoff_minutes", AreaAiCost, "Embedding provider: first wait after a transient error",
        "After a rate limit (429), a server error or a timeout, background embedding waits this long before trying again; the wait doubles with each further failure, with random jitter, up to the maximum below.",
        2, 1, 120, "minutes");

    public static readonly Tunable<int> AiEmbeddingFailureBackoffMaxMinutes = Int(
        "ai.embedding_failure_backoff_max_minutes", AreaAiCost, "Embedding provider: longest wait after transient errors",
        "Ceiling of the doubling wait described above.",
        30, 1, 720, "minutes");

    public static readonly Tunable<int> AiEmbeddingAuthBlockMinutes = Int(
        "ai.embedding_auth_block_minutes", AreaAiCost, "Embedding provider: wait after a credential or billing error",
        "A rejected key, a missing permission or a payment error will not heal by retrying: background embedding stops calling the provider for this long, then makes one probe call.",
        60, 5, 1440, "minutes");

    // ── Money accounting ────────────────────────────────────────────────────

    public static readonly Tunable<int> AiVoyageFreeTokensMillions = Int(
        "ai.voyage_free_tokens_millions", AreaAiCost, "Voyage free-token allowance",
        "Million tokens Voyage gives this account free (200 for the Voyage 4 models, once per account). The cost report counts usage inside it as free, not as cash. Set 0 when the allowance does not apply; check the Voyage dashboard for the real remaining balance.",
        200, 0, 100000, "million tokens");

    public static readonly Tunable<bool> AiCostReportDayCompare = Bool(
        "ai.cost_report_day_compare", AreaAiCost, "Cost report: day-over-day section",
        "Adds yesterday, the day before and the 7-day average with percentage change, per provider, and groups failures by error code.",
        true);

    public static readonly Tunable<int> AiCostSpikeMultiple = Int(
        "ai.cost_spike_multiple", AreaAiCost, "Cost report: spike alert multiple",
        "A provider raises a spike alert when its requests or estimated cost today are at least this many times its previous 7-day daily average.",
        3, 2, 50, "x");

    public static readonly Tunable<int> AiCostSpikeMinRequests = Int(
        "ai.cost_spike_min_requests", AreaAiCost, "Cost report: spike alert minimum requests",
        "A provider needs at least this many requests today before a spike alert can fire (avoids alerts on tiny numbers).",
        200, 10, 100000, "requests");

    public static readonly Tunable<int> AiBackoffJitterPercent = Int(
        "ai.backoff_jitter_percent", AreaAiCost, "Transient error retry jitter",
        "Random spread added to or taken from every wait before a retry of a transient provider error, so retries do not synchronise.",
        25, 0, 100, "percent");

    // ── Reviewer (Codex) health ─────────────────────────────────────────────

    public static readonly Tunable<int> AiReviewerCodexParkFailures = Int(
        "ai.reviewer_codex_park_failures", AreaAiCost, "Reviewer: Codex failed passes before it is parked",
        "After this many Codex review passes in a row that ended without a review, new reviews skip Codex and go straight to the API route (a quota or sign-in failure parks at once). One probe pass reopens it.",
        2, 1, 10, "passes");

    public static readonly Tunable<int> AiReviewerCodexParkMinutes = Int(
        "ai.reviewer_codex_park_minutes", AreaAiCost, "Reviewer: how long Codex stays parked",
        "How long reviews skip Codex after it is parked, before one probe pass is let through.",
        15, 1, 720, "minutes");

    public static readonly Tunable<int> AiEmbeddingBatchSize = Int(
        "ai.embedding_batch_size", AreaAiCost, "Embeddings: texts per request",
        "How many texts go in one embeddings request. Fewer, larger requests stay under the provider's per-minute request limit; the provider accepts up to 1000 texts and 120K tokens per request, and a request over the token limit is rejected and split. Tokens billed are the same either way.",
        20, 1, 128, "texts");
}
