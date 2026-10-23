using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// Drains the access-activation outbox. Polls every ten seconds so the dispatch attempt for a freshly committed grant
/// happens well inside the 60-second target (actual e-mail delivery depends on the provider). Runs in every API slot:
/// <see cref="LearnerAccessActivationService.DeliverDueAsync"/> claims rows atomically, so two slots never deliver the
/// same activation. A failing tick is logged and retried on the next one; it never touches access.
/// </summary>
public sealed class LearnerAccessActivationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<LearnerAccessActivationWorker> logger) : BackgroundService
{
    private static TimeSpan Interval => TimeSpan.FromSeconds(Tunables.WorkerAccessActivationPollSeconds.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Lets the capture interceptor (a static singleton shared by every DbContext) leave a trace if it ever fails.
        LearnerAccessActivationInterceptor.Log = logger;

        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(3, 10)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var settled = await RunOnceAsync(stoppingToken);
                if (settled > 0)
                {
                    logger.LogInformation("LearnerAccessActivationWorker settled {Count} access activation(s).", settled);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "LearnerAccessActivationWorker tick failed.");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<LearnerAccessActivationService>();
        return await service.DeliverDueAsync(ct);
    }
}
