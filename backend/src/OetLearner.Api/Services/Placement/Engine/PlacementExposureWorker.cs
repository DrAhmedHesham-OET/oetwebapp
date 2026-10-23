namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Keeps the item-exposure ledger honest across deploys and across the two blue/green slots (closure
/// specification sections 11 and 12: exposure controls, low-overlap retest forms). Selection already
/// serves the least exposed item first; this worker rebuilds the ledger from the persisted attempts of the
/// last <see cref="WindowDays"/> days, so the ordering signal survives a restart and the admin page can show
/// which items are served to a large share of attempts. Waits 45 seconds after boot, then every 15 minutes.
/// It reads attempts only: it writes nothing and calls no AI provider. A failed pass is logged and retried
/// at the next interval and never stops the host.
/// </summary>
public sealed class PlacementExposureWorker : BackgroundService
{
    /// <summary>Attempts started in this many days count towards exposure.</summary>
    public static int WindowDays => OetLearner.Api.Services.TunableConfig.Tunables.PlacementExposureWindowDays.Value;

    // Admin-panel tunables (owner directive 2026-10-23), read on every loop iteration so a change applies live.
    private static TimeSpan InitialDelay => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.PlacementExposureInitialSeconds.Value);
    private static TimeSpan RefreshInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementExposureRefreshMinutes.Value);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PlacementSeedBankProvider _banks;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlacementExposureWorker> _logger;

    public PlacementExposureWorker(
        IServiceScopeFactory scopeFactory,
        PlacementSeedBankProvider banks,
        TimeProvider clock,
        ILogger<PlacementExposureWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _banks = banks;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Item id → number of attempts (started on or after <paramref name="cutoff"/>) that met it,
    /// plus how many attempts were counted. An item counts once per attempt.</summary>
    public static (Dictionary<string, int> Counts, int Sessions) CountExposure(
        IEnumerable<PlacementSessionState> sessions,
        DateTimeOffset cutoff)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var counted = 0;
        foreach (var session in sessions)
        {
            if (!DateTimeOffset.TryParse(session.CreatedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var created) || created < cutoff)
            {
                continue;
            }
            counted++;
            foreach (var module in new[] { PlacementModules.LanguageSystems, PlacementModules.Reading, PlacementModules.Listening })
            {
                var state = session.ObjectiveState(module);
                if (state == null) continue;
                foreach (var itemId in state.UsedItemIds)
                {
                    counts[itemId] = counts.TryGetValue(itemId, out var seen) ? seen + 1 : 1;
                }
            }
        }
        return (counts, counted);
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
                await RefreshOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Placement exposure refresh failed.");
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

    private async Task RefreshOnceAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IPlacementSessionStore>();

        var now = _clock.GetUtcNow();
        var cutoff = now.AddDays(-WindowDays);
        var sessions = await store.ListUpdatedSinceAsync(cutoff, ct);
        var (counts, counted) = CountExposure(sessions, cutoff);

        _banks.Bank.SetExposureBaseline(counts, counted, now);
        _logger.LogInformation(
            "Placement exposure refreshed: {Sessions} attempt(s) in the last {Days} days, {Items} item(s) served at least once.",
            counted,
            WindowDays,
            counts.Count);
    }
}
