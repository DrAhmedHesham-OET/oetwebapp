using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Placement data retention. Waits five minutes after boot, then every twelve hours asks
/// <c>PlacementProductiveService.RunRetentionSweepAsync</c> to expire old recordings and prune
/// stale sessions that never produced a result. Each sweep runs in its own scope; a failed sweep is
/// logged and retried at the next interval, and never stops the host. It calls no AI provider.
/// </summary>
public sealed class PlacementRetentionWorker : BackgroundService
{
    // Admin-panel tunables (owner directive 2026-10-23), read on every loop iteration so a change applies live.
    private static TimeSpan InitialDelay => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRetentionInitialMinutes.Value);
    private static TimeSpan SweepInterval => TimeSpan.FromHours(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRetentionSweepHours.Value);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PlacementRetentionWorker> _logger;

    public PlacementRetentionWorker(IServiceScopeFactory scopeFactory, ILogger<PlacementRetentionWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Placement retention sweep failed.");
            }

            try
            {
                await Task.Delay(SweepInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task SweepOnceAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var productive = scope.ServiceProvider.GetRequiredService<PlacementProductiveService>();

        // The retention period is an admin setting (Admin > Runtime settings > Placement), 90 days
        // until an admin sets another value; reading it here keeps a policy change out of the
        // assessment logic.
        var settings = await scope.ServiceProvider.GetRequiredService<IRuntimeSettingsProvider>().GetAsync(ct);
        var retentionDays = settings.Placement.RetentionDays;

        var outcome = await productive.RunRetentionSweepAsync(retentionDays, ct);

        // One line per sweep, even when nothing was pruned, so the log proves the sweep ran and
        // which retention period it applied.
        _logger.LogInformation(
            "Placement retention sweep finished: {Total} session(s) seen, {Pruned} removed, {Cleared} had recordings cleared, retention {Days} days.",
            outcome.TotalBefore,
            outcome.Pruned,
            outcome.RecordingsCleared,
            retentionDays);
    }
}
