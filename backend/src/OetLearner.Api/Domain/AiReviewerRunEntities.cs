using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>Assessment types a reviewer run belongs to.</summary>
public static class AiReviewerRunTypes
{
    public const string Writing = "writing";
    public const string Speaking = "speaking";
}

/// <summary>
/// One reviewer pass over one submission/assessment, persisted so the dashboard and the daily report can show
/// reviewer performance that the in-process counters (<c>ReviewerQueueMetrics</c>) cannot: unique submissions,
/// avg and P95 processing time, score before/after the reviewer, the average adjustment and the frequency of
/// significant score changes (owner directive 2026-10-15).
///
/// <para>
/// The in-process counters reset on every restart and cannot be grouped by submission, so this table is the
/// durable source for reviewer reporting. It is monitoring data only: writing a row must never block, change or
/// delay a candidate result, and the fixed 15-minute candidate release is untouched by it.
/// </para>
/// </summary>
[Index(nameof(AssessmentType), nameof(CompletedAt))]
[Index(nameof(SubmissionId))]
public class AiReviewerRun
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary><see cref="AiReviewerRunTypes"/>: <c>writing</c> or <c>speaking</c>.</summary>
    [MaxLength(32)]
    public string AssessmentType { get; set; } = default!;

    /// <summary>The submission this review belongs to (unique-submission counts group on this).</summary>
    [MaxLength(64)]
    public string? SubmissionId { get; set; }

    /// <summary>The assessment row id, when the reviewer knows it.</summary>
    [MaxLength(64)]
    public string? AssessmentId { get; set; }

    /// <summary>The provider that actually answered the last pass (e.g. writing-codex-sub, anthropic, z-ai).</summary>
    [MaxLength(64)]
    public string? ReviewerProvider { get; set; }

    /// <summary>True when the review ran on the paid API fallback instead of the preferred Codex subscription.</summary>
    public bool UsedApiFallback { get; set; }

    /// <summary>The exact fallback reason when one was recorded (e.g. codex_quota, codex_timeout).</summary>
    [MaxLength(64)]
    public string? FallbackReason { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset CompletedAt { get; set; }

    public int DurationMs { get; set; }

    /// <summary>The overall score before the reviewer ran (null when the reviewer did not reach a decision).</summary>
    public decimal? ScoreBefore { get; set; }

    /// <summary>The overall score after the reviewer's adjustment (null when unchanged or not reached).</summary>
    public decimal? ScoreAfter { get; set; }

    /// <summary>False when the review failed or was skipped; the grade then keeps its pre-review value.</summary>
    public bool Succeeded { get; set; }

    /// <summary>How the review ended: reviewed | shadowed | skipped | failed.</summary>
    [MaxLength(32)]
    public string? Status { get; set; }

    /// <summary>Type-only error class on failure; never a message (which can carry connection details).</summary>
    [MaxLength(128)]
    public string? ErrorClass { get; set; }
}
