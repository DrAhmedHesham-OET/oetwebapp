namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>
/// Background hosted service that triggers codebase indexing.
/// - Runs full index on startup (after 30 second delay)
/// - Re-indexes every 6 hours
/// - Can be triggered manually via admin endpoint
/// - Respects cancellation on shutdown
/// </summary>
public sealed class CodebaseIndexerHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CodebaseIndexerHostedService> _logger;

    // Admin-editable (Admin > Settings > All backend tunables); read at each use so a change applies on the next cycle.
    private static TimeSpan StartupDelay => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiIndexStartupDelaySeconds.Value);
    private static TimeSpan ReindexInterval => TimeSpan.FromHours(OetLearner.Api.Services.TunableConfig.Tunables.AiIndexReindexHours.Value);

    /// <summary>
    /// Raised when a manual re-index is requested. The hosted service
    /// listens on this to trigger early re-indexing.
    /// </summary>
    private static readonly SemaphoreSlim ManualTrigger = new(0, 1);

    public CodebaseIndexerHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<CodebaseIndexerHostedService> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Trigger a manual re-index. Safe to call from admin endpoints.
    /// </summary>
    public static void TriggerReindex()
    {
        // Release the semaphore if it's not already signaled
        if (ManualTrigger.CurrentCount == 0)
        {
            try { ManualTrigger.Release(); } catch (SemaphoreFullException) { }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CodebaseIndexerHostedService started. Waiting {Delay} before first indexing run.", StartupDelay);

        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Admin tunable ai.background_embedding_enabled pauses every background embedding job.
                if (OetLearner.Api.Services.TunableConfig.Tunables.AiBackgroundEmbeddingEnabled.Value)
                {
                    await RunIndexingAsync(stoppingToken);
                }
                else
                {
                    _logger.LogInformation("Codebase indexing is paused (Admin > Settings > All backend tunables > Background embedding).");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in codebase indexing cycle.");
            }

            // Wait for either the re-index interval or a manual trigger
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var delayTask = Task.Delay(ReindexInterval, cts.Token);
                var triggerTask = ManualTrigger.WaitAsync(cts.Token);

                await Task.WhenAny(delayTask, triggerTask);
                cts.Cancel(); // Cancel whichever didn't complete
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("CodebaseIndexerHostedService stopping.");
    }

    private async Task RunIndexingAsync(CancellationToken ct)
    {
        _logger.LogInformation("Starting codebase indexing cycle.");

        await using var scope = _scopeFactory.CreateAsyncScope();

        // One process embeds the code index (two API slots and the ai-worker all host this service), and not past the
        // admin's optional daily budget.
        var db = scope.ServiceProvider.GetRequiredService<OetLearner.Api.Data.LearnerDbContext>();
        await using var leader = await EmbeddingMaintenanceLock.TryAcquireAsync(db, EmbeddingMaintenanceLock.CodebaseCycle, _logger, ct);
        if (leader is null)
        {
            _logger.LogInformation("Codebase indexing skipped: another process holds the embedding maintenance lock.");
            return;
        }

        if (await BackgroundEmbeddingBudget.IsPausedAsync(db, ct))
        {
            _logger.LogInformation("Codebase indexing paused: the background embedding daily budget has been reached.");
            return;
        }

        var indexer = scope.ServiceProvider.GetRequiredService<ICodebaseIndexer>();

        await indexer.IndexFullAsync(ct);

        _logger.LogInformation("Codebase indexing cycle completed.");
    }
}
