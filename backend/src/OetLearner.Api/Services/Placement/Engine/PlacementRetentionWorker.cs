namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Placement data retention. Waits five minutes after boot, then every twelve hours asks
/// <c>PlacementProductiveService.RunRetentionSweepAsync</c> to expire old recordings and prune
/// stale sessions that never produced a result. Each sweep runs in its own scope; a failed sweep is
/// logged and retried at the next interval, and never stops the host. It calls no AI provider.
/// </summary>
public sealed class PlacementRetentionWorker : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(12);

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
        var outcome = await productive.RunRetentionSweepAsync(ct);
        if (outcome.Pruned > 0)
        {
            _logger.LogInformation(
                "Placement retention swept {Total} session(s) and pruned {Pruned}.",
                outcome.TotalBefore,
                outcome.Pruned);
        }
    }
}
