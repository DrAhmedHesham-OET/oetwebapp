namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// Settles one-time trial attempts that are over (a finished or timed-out Listening/Reading test, a Writing or Speaking attempt whose result
/// never arrived within <c>free_trial.settle_abandoned_hours</c>) and deletes protection events past their retention. Every change runs under
/// the same per-account lock as the learner's own starts, so running in several processes is safe. Runs every five minutes; it calls no provider.
/// </summary>
public sealed class FreeTrialSweepWorker(IServiceScopeFactory scopeFactory, ILogger<FreeTrialSweepWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var trial = scope.ServiceProvider.GetRequiredService<IFreeTrialService>();
                var changed = await trial.SweepAsync(stoppingToken);
                if (changed > 0) logger.LogInformation("Free trial sweep settled or cleaned {Count} rows.", changed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Free trial sweep failed; it runs again in five minutes.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
