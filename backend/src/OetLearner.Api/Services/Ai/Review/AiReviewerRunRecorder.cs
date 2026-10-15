using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Ai.Review;

/// <summary>One reviewer pass to persist. Monitoring only: never read by a candidate path.</summary>
public sealed record AiReviewerRunRecord(
    string AssessmentType,
    string? SubmissionId,
    string? AssessmentId,
    string? ReviewerProvider,
    bool UsedApiFallback,
    string? FallbackReason,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    int DurationMs,
    decimal? ScoreBefore,
    decimal? ScoreAfter,
    bool Succeeded,
    string? Status,
    string? ErrorClass);

public interface IAiReviewerRunRecorder
{
    /// <summary>Persists one reviewer pass. Best effort: a failure here is logged and swallowed.</summary>
    Task RecordAsync(AiReviewerRunRecord record, CancellationToken ct);
}

/// <summary>
/// Writes durable reviewer performance rows (owner directive 2026-10-15) for the dashboard and the daily report.
/// Uses its own DI scope so it can never commit or disturb the caller's unit of work, and swallows every failure:
/// reviewer monitoring must never block, delay or change a candidate result, and the fixed 15-minute candidate
/// release is untouched by it.
/// </summary>
public sealed class AiReviewerRunRecorder(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<AiReviewerRunRecorder> logger) : IAiReviewerRunRecorder
{
    public async Task RecordAsync(AiReviewerRunRecord record, CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            db.AiReviewerRuns.Add(new AiReviewerRun
            {
                Id = Guid.NewGuid().ToString("N"),
                AssessmentType = record.AssessmentType,
                SubmissionId = Trim(record.SubmissionId, 64),
                AssessmentId = Trim(record.AssessmentId, 64),
                ReviewerProvider = Trim(record.ReviewerProvider, 64),
                UsedApiFallback = record.UsedApiFallback,
                FallbackReason = Trim(record.FallbackReason, 64),
                StartedAt = record.StartedAt,
                CompletedAt = record.CompletedAt,
                DurationMs = Math.Max(0, record.DurationMs),
                ScoreBefore = record.ScoreBefore,
                ScoreAfter = record.ScoreAfter,
                Succeeded = record.Succeeded,
                Status = Trim(record.Status, 32),
                ErrorClass = Trim(record.ErrorClass, 128),
            });
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // A cancelled run is not recorded: the caller is shutting down.
        }
        catch (Exception ex)
        {
            logger.LogWarning("Reviewer run could not be recorded ({Type}); monitoring only.", ex.GetType().Name);
        }
    }

    private static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
