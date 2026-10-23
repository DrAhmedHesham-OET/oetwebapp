using OetLearner.Api.Data;
using OetLearner.Api.Services.Readiness;

namespace OetLearner.Api.Services.Performance;

/// <summary>
/// Called the moment a graded assessment lands (Listening, Reading, Writing, Speaking). The learner's Dashboard, Progress,
/// Readiness, Study Plan summary and Sami read the live evidence, so they already show the new result; what can lag is the
/// stored readiness snapshot (admin pages, onboarding bootstrap), which this marks stale so the next read rebuilds it instead
/// of waiting for the normal 24 hour cache lifetime. A grade is never failed over this housekeeping.
/// </summary>
public static class LearnerEvidenceFreshness
{
    public static async Task ExpireAsync(LearnerDbContext db, string? userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        try
        {
            await ReadinessComputationService.ExpireAsync(db, userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A stale mirror is corrected on its next read; the result the learner earned must never depend on this call.
        }
    }
}
