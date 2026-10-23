using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>
/// Sends the Daily AI Cost & Usage Report automatically at the configured Cairo time (default 23:59) to the
/// configured recipients (owner directive 2026-10-15, amended 2026-10-16). Idempotent per covered Cairo
/// calendar day: a restart, a second instance or a repeated tick never double-sends. Failed recipient
/// deliveries are retried on subsequent ticks. Disabled entirely by the admin settings switch. Cairo daylight
/// saving time is respected by <see cref="CairoTime"/> (DST-aware, minute-level).
/// </summary>
public sealed class AiCostReportWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<AiCostReportWorker> logger) : BackgroundService
{
    private static TimeSpan Tick => TimeSpan.FromSeconds(Tunables.WorkerAiCostReportTickSeconds.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Jittered start so several instances do not tick at the same second.
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(10, 45)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Daily AI cost report tick failed.");
            }

            try { await Task.Delay(Tick, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>True when a report was actually generated or a failed delivery was retried on this tick.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var reports = scope.ServiceProvider.GetRequiredService<IAiCostReportService>();

        var settings = await reports.GetSettingsAsync(ct);
        if (!settings.Enabled) return false;

        var now = clock.GetUtcNow();
        var doneSomething = false;

        // Retry any failed recipient deliveries from recent scheduled runs first.
        var retryCutoff = now.AddDays(-Tunables.WorkerAiCostReportRetryDays.Value);
        var failedRuns = await db.AiCostReportRuns.AsNoTracking()
            .Where(r => r.Trigger == AiCostReportTriggers.Scheduled && r.GeneratedAt >= retryCutoff)
            .OrderByDescending(r => r.GeneratedAt)
            .ToListAsync(ct);

        foreach (var run in failedRuns)
        {
            // A recipient is retried only while the run has no Sent row for them (a later success adds a Sent row but
            // never clears the old Failed one, which used to re-email them every minute), and at most every 15 minutes.
            var attempts = await db.AiCostReportDeliveries.AsNoTracking()
                .Where(d => d.ReportRunId == run.Id)
                .Select(d => new { d.Recipient, d.Status, d.AttemptedAt })
                .ToListAsync(ct);
            var failedRecipients = attempts
                .GroupBy(d => d.Recipient, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.All(d => d.Status != AiCostReportDeliveryStatuses.Sent)
                            && g.Max(d => d.AttemptedAt) <= now.AddMinutes(-Tunables.WorkerAiCostReportRetryGapMinutes.Value))
                .Select(g => g.Key)
                .ToList();

            if (failedRecipients.Count == 0) continue;

            try
            {
                await reports.SendAsync(run.Id, failedRecipients, ct);
                doneSomething = true;
                logger.LogInformation(
                    "Retried {Count} failed daily AI cost report delivery recipient(s) for {Period}.",
                    failedRecipients.Count, run.PeriodLabel);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Retry of daily AI cost report deliveries failed for {Period}.", run.PeriodLabel);
            }
        }

        // Schedule window: only fire once the configured Cairo wall time of the current calendar day has passed.
        var today = CairoTime.DayOf(now);
        var scheduledAt = CairoTime.WallTimeUtc(today, settings.SendHourCairo, settings.SendMinuteCairo);
        if (now < scheduledAt) return doneSomething;

        var periodStart = CairoTime.DayBoundsUtc(today).StartUtc;

        var existingRun = await db.AiCostReportRuns.AsNoTracking()
            .Where(r => r.Trigger == AiCostReportTriggers.Scheduled && r.PeriodStart == periodStart)
            .OrderByDescending(r => r.GeneratedAt)
            .FirstOrDefaultAsync(ct);

        if (existingRun is null)
        {
            var recipients = reports.RecipientsOf(settings);
            try
            {
                await reports.GenerateAndSendAsync(AiCostReportTriggers.Scheduled, null, recipients, ct);
                doneSomething = true;
                logger.LogInformation(
                    "Daily AI cost report generated and sent for {Day} to {Recipients} recipient(s).", today, recipients.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Daily AI cost report generation/sending failed for {Day}.", today);
            }
            return doneSomething;
        }

        return doneSomething;
    }
}