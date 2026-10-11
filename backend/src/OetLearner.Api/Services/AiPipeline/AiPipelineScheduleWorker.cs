namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// Applies owner-authored scheduled order changes (for example "from 25 Oct 2026 the Claude Max pool is first")
/// the moment they fall due, with no manual step. Every process (API slots and the worker) runs one; each due change
/// is claimed atomically in <see cref="IAiPipelineStore.ApplyDueSchedulesAsync"/>, so exactly one process applies it
/// and the saved order only ever changes through <c>AiPipelineStore</c>, as a normal new version with its own audit row.
///
/// The admin pipelines page also applies due changes when it is opened, and a failure here is only logged: scheduling
/// can delay a switch by one tick but can never fail a grade or the page.
/// </summary>
public sealed class AiPipelineScheduleWorker(IServiceScopeFactory scopes, ILogger<AiPipelineScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<IAiPipelineStore>();
                await store.ApplyDueSchedulesAsync(null, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("AI pipeline schedule check failed ({Type}); the next tick tries again.", ex.GetType().Name);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
