namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Keeps the placement assessment honest when nobody is looking. A Speaking or Writing submission is
/// stored first and rated in the background; if that background work is lost (the process restarted, the
/// task died) the rating is otherwise only restarted when the candidate happens to poll. Every two
/// minutes this worker restarts the rating of any submitted task that has none, retries the held ones when
/// they are due, and marks a task that outlived the whole retry window as a technical outcome the candidate can retry
/// at no cost (it never queues a response for a person). It also re-assesses, once, every response the retired review
/// step left queued. It calls no AI provider itself (the restarted rating goes through the normal rating
/// path). Each pass runs in its own scope; a failed pass is logged and retried, never stops the host.
/// </summary>
public sealed class PlacementRatingSweepWorker : BackgroundService
{
    // Admin-panel tunables (owner directive 2026-10-23), read on every loop iteration so a change applies live.
    private static TimeSpan InitialDelay => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRatingSweepInitialMinutes.Value);
    private static TimeSpan SweepInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRatingSweepMinutes.Value);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PlacementRatingSweepWorker> _logger;

    public PlacementRatingSweepWorker(IServiceScopeFactory scopeFactory, ILogger<PlacementRatingSweepWorker> logger)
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
                _logger.LogError(ex, "Placement rating sweep failed.");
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
        var outcome = await productive.SweepPendingRatingsAsync(ct);
        if (outcome.Restarted > 0 || outcome.RetriesExhausted > 0)
        {
            _logger.LogInformation(
                "Placement rating sweep: {Sessions} session(s) scanned, {Pending} task(s) waiting, {Restarted} restarted, {Exhausted} waiting for the candidate's own retry.",
                outcome.SessionsScanned,
                outcome.PendingTasks,
                outcome.Restarted,
                outcome.RetriesExhausted);
        }
    }
}
