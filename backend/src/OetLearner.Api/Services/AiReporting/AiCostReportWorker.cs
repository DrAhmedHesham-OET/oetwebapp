using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>
/// Sends the Daily AI Cost &amp; Usage Report automatically at the configured Cairo hour (default 09:00) to the
/// configured recipients (owner directive 2026-10-15). Idempotent per covered Cairo calendar day, so a restart or
/// a second instance never double-sends. Disabled entirely by the admin settings switch.
/// </summary>
public sealed class AiCostReportWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<AiCostReportWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(5);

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

    /// <summary>True when a report was actually generated and sent on this tick.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var reports = scope.ServiceProvider.GetRequiredService<IAiCostReportService>();

        var settings = await reports.GetSettingsAsync(ct);
        if (!settings.Enabled) return false;

        var now = clock.GetUtcNow();
        if (CairoTime.HourOf(now) < settings.SendHourCairo) return false;

        // Always the previous COMPLETED Cairo calendar day.
        var targetDay = CairoTime.DayOf(now).AddDays(-1);
        var (periodStart, _) = CairoTime.DayBoundsUtc(targetDay);

        var alreadySent = await db.AiCostReportRuns.AsNoTracking()
            .AnyAsync(r => r.Trigger == AiCostReportTriggers.Scheduled && r.PeriodStart == periodStart, ct);
        if (alreadySent) return false;

        var recipients = reports.RecipientsOf(settings);
        await reports.GenerateAndSendAsync(AiCostReportTriggers.Scheduled, null, recipients, ct);
        logger.LogInformation(
            "Daily AI cost report generated and sent for {Day} to {Recipients} recipient(s).", targetDay, recipients.Count);
        return true;
    }
}
