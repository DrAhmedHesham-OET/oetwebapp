using OetLearner.Api.Data;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>
/// Read-only monitoring of Paper-Based OCR, the reviewer subscriptions and candidate Sami (owner directive
/// 2026-10-17). It measures; it never changes the approved Writing scoring, the reviewer logic, the grading priority
/// or the OCR confidence gate, and it never blocks, caps or reorders a call. Everything is derived from the durable
/// AiUsageRecord / AiReviewerRun / WritingPaper* rows, so it survives restarts and agrees with the cost report.
/// </summary>
public interface IAiMonitoringService
{
    /// <param name="secondReadSample">How many newest attempts the second-read gate re-evaluation may cover (0 skips it).</param>
    Task<OcrMonitorReport> BuildOcrAsync(string window, DateTimeOffset start, DateTimeOffset end, int secondReadSample, CancellationToken ct);

    /// <param name="includeExtras">Adds the subscription allowance and the fallback table (a sidecar read), skipped by the cheap alert path.</param>
    Task<ReviewerUsageReport> BuildReviewerAsync(string window, DateTimeOffset start, DateTimeOffset end, bool includeExtras, CancellationToken ct);

    Task<SamiMonitorReport> BuildSamiAsync(string window, DateTimeOffset start, DateTimeOffset end, CancellationToken ct);

    /// <summary>Prompt-cache effectiveness per feature, route and model, plus result-cache savings (read-only; writes no usage row).</summary>
    Task<CacheEffectivenessReport> BuildCacheAsync(string window, DateTimeOffset start, DateTimeOffset end, CancellationToken ct);

    /// <summary>Rolling 5h / 7d / 30d estimate of each Sami model against the OpenCode Go Plus limits.</summary>
    Task<IReadOnlyList<SamiAllowanceLine>> SamiAllowanceAsync(DateTimeOffset now, CancellationToken ct);

    /// <summary>Cheap last-24h OCR and reviewer alerts for /v1/admin/alerts (the Sami alerts live in AdminAlertService).</summary>
    Task<IReadOnlyList<MonitoringAlert>> LiveAlertsAsync(DateTimeOffset now, CancellationToken ct);
}

public sealed partial class AiMonitoringService(
    LearnerDbContext db,
    IWritingPaperSettingsService paperSettings,
    IWritingPaperVisionReader vision,
    IAiFeatureRouteResolver routes,
    ICodexSubscriptionQuotaService codexQuota,
    IReviewerPerformanceService reviewerPerformance,
    ILogger<AiMonitoringService> logger) : IAiMonitoringService
{
    public async Task<IReadOnlyList<MonitoringAlert>> LiveAlertsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var alerts = new List<MonitoringAlert>();
        var since = now.AddHours(-24);

        // Each check fails soft on its own, so one broken source never hides the other's alerts.
        try { alerts.AddRange((await BuildOcrAsync("24h", since, now, 0, ct)).Alerts); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("OCR live alerts could not be built ({Type}).", ex.GetType().Name);
        }

        // A held handwritten letter is auto-released by the paper sweep; one that stays held means that release is stuck.
        try { alerts.AddRange(await PaperHeldAlertsAsync(now, ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Paper held-letter alert could not be built ({Type}).", ex.GetType().Name);
        }

        try { alerts.AddRange((await BuildReviewerAsync("24h", since, now, false, ct)).Alerts); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Reviewer live alerts could not be built ({Type}).", ex.GetType().Name);
        }

        return alerts;
    }

    private static double? Pct(long numerator, long denominator)
        => denominator > 0 ? Math.Round((double)numerator / denominator * 100.0, 1) : null;

    /// <summary>Nearest-rank percentile over an ascending list.</summary>
    private static T? Percentile<T>(List<T> ascending, double percentile) where T : struct
    {
        if (ascending.Count == 0) return null;
        var rank = (int)Math.Ceiling(percentile * ascending.Count) - 1;
        return ascending[Math.Clamp(rank, 0, ascending.Count - 1)];
    }
}
