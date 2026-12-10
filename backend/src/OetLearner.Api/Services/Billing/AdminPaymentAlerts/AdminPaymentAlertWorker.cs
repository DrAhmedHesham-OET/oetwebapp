using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing.AdminPaymentAlerts;

/// <summary>
/// Admin payment alert loop (ads funnel spec 1 Dec 2026): stale-claim sweep, event scan, then send the due alerts. Every row is
/// claimed with a guarded update and every event has a unique dedupe key, so several API processes (blue/green) can run it at
/// once without a double alert. Runs in the API process like the webinar worker.
/// </summary>
public sealed class AdminPaymentAlertWorker(IServiceScopeFactory scopes, ILogger<AdminPaymentAlertWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            await StepAsync("stale sweep", (s, ct) => s.SweepStaleAsync(ct), stoppingToken);
            await StepAsync("scan", (s, ct) => s.ScanAsync(ct), stoppingToken);
            await StepAsync("send", (s, ct) => s.SendDueAsync(50, ct), stoppingToken);
            await RetryHeldOrdersAsync(stoppingToken);
            await RetrySetupEmailsAsync(stoppingToken);

            try { await Task.Delay(TimeSpan.FromSeconds(Tunables.PaymentAlertsWorkerIntervalSeconds.Value), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Ads checkout: releases held orders whose customer finished registration but whose release failed earlier.</summary>
    private async Task RetryHeldOrdersAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            using var scope = scopes.CreateScope();
            var learnerService = scope.ServiceProvider.GetRequiredService<LearnerService>();
            await learnerService.RetryHeldOrdersAsync(20, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Admin payment alert worker step 'held order retry' failed");
        }
    }

    /// <summary>
    /// A paid ads-checkout customer whose registration e-mail was never delivered is e-mailed again (spaced and capped by the Payment
    /// alerts settings), so a mail problem never strands a paid order (docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md).
    /// </summary>
    private async Task RetrySetupEmailsAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            using var scope = scopes.CreateScope();
            var ledger = scope.ServiceProvider.GetRequiredService<LandingOrders.LandingOrderLedgerService>();
            await ledger.RetrySetupEmailsAsync(10, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Admin payment alert worker step 'registration e-mail retry' failed");
        }
    }

    /// <summary>Each step runs in its own scope so one failing step never stops the others.</summary>
    private async Task StepAsync(string name, Func<AdminPaymentAlertService, CancellationToken, Task<int>> step, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        try
        {
            using var scope = scopes.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<AdminPaymentAlertService>();
            await step(service, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Admin payment alert worker step '{Step}' failed", name);
        }
    }
}
