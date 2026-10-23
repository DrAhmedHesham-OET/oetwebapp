namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Keeps each blue/green slot's view of the audio variants current: an admin approves a clip on one slot, and
/// the other slot reads the shared index within minutes. Waits 20 seconds after boot, then every 5 minutes.
/// It only reads the index from the platform file storage; a failed pass is logged and retried at the next
/// interval and never stops the host.
/// </summary>
public sealed class PlacementAudioCatalogWorker : BackgroundService
{
    // Admin-panel tunables (owner directive 2026-10-23), read on every loop iteration so a change applies live.
    private static TimeSpan InitialDelay => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.PlacementAudioCatalogInitialSeconds.Value);
    private static TimeSpan RefreshInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementAudioCatalogRefreshMinutes.Value);

    private readonly PlacementAudioCatalog _catalog;
    private readonly ILogger<PlacementAudioCatalogWorker> _logger;

    public PlacementAudioCatalogWorker(PlacementAudioCatalog catalog, ILogger<PlacementAudioCatalogWorker> logger)
    {
        _catalog = catalog;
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
                await _catalog.RefreshAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Placement audio index could not be read; the shipped recordings keep serving.");
            }

            try
            {
                await Task.Delay(RefreshInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
