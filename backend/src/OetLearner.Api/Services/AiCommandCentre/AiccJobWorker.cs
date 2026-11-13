using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>Runs the jobs an admin requested. Job steps call paid models and take minutes, so they never run inside a web request: the screens
/// request a run and this worker (the ai-worker, where cost-bearing workers live) does it. The step handlers still refuse to spend while the
/// generation or review switch is off, so an idle switch makes a requested job fail its step honestly rather than spend.</summary>
public sealed class AiccJobWorker(IServiceScopeFactory scopes, ILogger<AiccJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopes.CreateScope();
                var jobs = scope.ServiceProvider.GetRequiredService<IAiccJobService>();
                worked = await jobs.ProcessNextRequestedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "AI Command Centre job worker cycle failed.");
            }

            if (worked) continue;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.AiccJobPollSeconds.Value), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
