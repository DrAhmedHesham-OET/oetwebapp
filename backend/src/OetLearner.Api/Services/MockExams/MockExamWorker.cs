using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// The Mock Exam Centre loop: sittings are brought forward (timers, automatic submission, scores, publication), Zoom
/// meetings are created, reminders, notices and overdue alerts are queued, untaken Speaking expires, and the outbox is
/// delivered. Every step claims its rows first, so several API processes (blue/green) can run it at once.
/// </summary>
public sealed class MockExamWorker(IServiceScopeFactory scopes, ILogger<MockExamWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            await StepAsync("sync sittings", (s, _, ct) => s.SyncOpenSittingsAsync(ct), stoppingToken);
            await StepAsync("expire untaken speaking", (s, _, ct) => s.ExpireUntakenSpeakingAsync(ct), stoppingToken);
            await StepAsync("zoom", (s, _, ct) => s.ProvisionZoomAsync(ct), stoppingToken);
            await StepAsync("reminders", (s, _, ct) => s.QueueRemindersAsync(ct), stoppingToken);
            await StepAsync("assessment notices", (s, _, ct) => s.NotifyNewAssessmentsAsync(ct), stoppingToken);
            await StepAsync("overdue", (s, _, ct) => s.EscalateOverdueAsync(ct), stoppingToken);
            await StepAsync("outbox", (s, sp, ct) => s.DeliverMessagesAsync(sp.GetRequiredService<IEmailSender>(), ct), stoppingToken);

            try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(Tunables.MockExamsWorkerIntervalSeconds.Value, 10, 600)), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task StepAsync(string name, Func<MockExamService, IServiceProvider, CancellationToken, Task<int>> step, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<MockExamService>();
            await step(service, scope.ServiceProvider, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Mock Exam Centre worker step '{Step}' failed", name);
        }
    }
}
