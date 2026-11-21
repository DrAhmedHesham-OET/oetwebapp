using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>
/// The webinar background loop: Zoom registrant retries and approval follow-up, reminders and follow-ups, the email outbox,
/// automatic attendance sync and data retention. Every step claims its rows first, so several API processes (blue/green) can run
/// it at once without double sends or double Zoom calls.
/// </summary>
public sealed class WebinarWorker(IServiceScopeFactory scopes, ILogger<WebinarWorker> log) : BackgroundService
{
    private DateTimeOffset _lastRetention = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            await StepAsync("stale sweep", (s, ct) => s.SweepStaleMessagesAsync(ct), stoppingToken);
            await StepAsync("zoom provisioning", (s, ct) => s.ProvisionDueAsync(25, ct), stoppingToken);
            await StepAsync("approval follow-up", (s, ct) => s.PollPendingApprovalsAsync(25, ct), stoppingToken);
            await StepAsync("scheduled emails", (s, ct) => s.QueueScheduledEmailsAsync(ct), stoppingToken);
            await StepAsync("email outbox", (s, ct) => s.SendDueMessagesAsync(50, ct), stoppingToken);
            await StepAsync("attendance sync", (s, ct) => s.SyncDueAttendanceAsync(ct), stoppingToken);
            if (DateTimeOffset.UtcNow - _lastRetention > TimeSpan.FromHours(6))
            {
                _lastRetention = DateTimeOffset.UtcNow;
                await StepAsync("retention", (s, ct) => s.ApplyRetentionAsync(500, ct), stoppingToken);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(Tunables.WebinarWorkerIntervalSeconds.Value), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Each step runs in its own scope so one failing step never stops the others.</summary>
    private async Task StepAsync(string name, Func<WebinarService, CancellationToken, Task<int>> step, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            using var scope = scopes.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<WebinarService>();
            await step(service, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Webinar worker step '{Step}' failed", name);
        }
    }
}
