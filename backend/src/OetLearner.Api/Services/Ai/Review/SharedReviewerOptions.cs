using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai.Review;

/// <summary>
/// Central policy for the shared secondary-reviewer capacity used by BOTH Writing and Speaking.
/// Every value is an admin tunable (Admin &gt; Settings &gt; All backend tunables, area "AI core", keys
/// <c>ai.reviewer_*</c>; owner directive 2026-10-23) read at the point of use, so a change applies live. The former
/// <c>Reviewer:Shared</c> configuration section and the <c>CODEX_REVIEWER_MAX_CONCURRENCY</c> environment override
/// are no longer read.
/// </summary>
public sealed class SharedReviewerOptions
{
    /// <summary>Maximum simultaneous Codex reviewer jobs across Writing AND Speaking (per process).
    /// Owner directive 2026-10-10: three Codex accounts = three serial sidecar lanes, so the gate matches
    /// them. The hard bound is still each sidecar's own lane (one CLI run per account).</summary>
    public int MaxConcurrency => Tunables.AiReviewerMaxConcurrency.Value;

    /// <summary>How long a job may wait for a Codex slot before the API fallback takes it. Never blocks until a quota reset.</summary>
    public int MaxQueueWaitSeconds => Tunables.AiReviewerQueueWaitSeconds.Value;

    /// <summary>Attempts on the Codex route before the API fallback (per review pass).</summary>
    public int CodexAttempts => Tunables.AiReviewerCodexAttempts.Value;

    /// <summary>Wall-clock budget of one Codex attempt.</summary>
    public int CodexAttemptSeconds => Tunables.AiReviewerCodexAttemptSeconds.Value;

    /// <summary>Total budget of the Codex phase for one review (queue wait excluded). Kept so the
    /// worst case (queue wait + Codex phase + API fallback) stays inside the Speaking inline
    /// assessment ceiling and the Writing letter claim lease.</summary>
    public int CodexBudgetSeconds => Tunables.AiReviewerCodexBudgetSeconds.Value;

    /// <summary>Seconds to wait between transient Codex retries.</summary>
    public int CodexRetryDelaySeconds => Tunables.AiReviewerCodexRetryDelaySeconds.Value;

    /// <summary>Attempts on the fallback provider once Codex has exhausted its policy.</summary>
    public int ApiAttempts => Tunables.AiReviewerApiAttempts.Value;

    /// <summary>Wall-clock budget of one fallback attempt.</summary>
    public int ApiAttemptSeconds => Tunables.AiReviewerApiAttemptSeconds.Value;

    /// <summary>Fallback provider route pinned for the same review prompt. Reuse: the repo's existing Anthropic API row.</summary>
    public string ApiFallbackProvider => Tunables.AiReviewerApiFallbackProvider.Value;

    /// <summary>Model for the fallback route.</summary>
    public string ApiFallbackModel => Tunables.AiReviewerApiFallbackModel.Value;

    /// <summary>The shared instance both reviewers use. Its values come from the admin tunables, never from configuration.</summary>
    public static SharedReviewerOptions Current { get; } = new();
}
