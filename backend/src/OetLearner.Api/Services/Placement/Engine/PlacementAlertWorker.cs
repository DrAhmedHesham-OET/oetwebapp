using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Turns the placement launch alert rules (closure specification section 18.3) into messages an admin
/// actually receives, instead of a list that only shows when somebody opens the admin alert center.
/// Every five minutes it evaluates <see cref="PlacementOpsService"/>; each CRITICAL rule is logged as an
/// error (so the error tracker sees it) and sent to the admins as an in-app notification and an
/// immediate email (<see cref="NotificationEventKey.AdminPlacementAlert"/>), at most once per rule per
/// six-hour window (the notification dedupe key carries the window). Warnings stay in the alert center and the log, except
/// the spend lines an admin set (<c>placement_spend_*</c>, alert only, never blocking), which are sent the same way.
/// It reads and notifies only: no AI provider is called, nothing about a candidate's attempt changes,
/// and a failed pass is logged and retried at the next interval.
/// </summary>
public sealed class PlacementAlertWorker : BackgroundService
{
    // Admin-panel tunables (owner directive 2026-10-23), read on every loop iteration so a change applies live.
    private static TimeSpan InitialDelay => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementAlertInitialMinutes.Value);
    private static TimeSpan PassInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementAlertPassMinutes.Value);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PlacementAlertWorker> _logger;

    public PlacementAlertWorker(IServiceScopeFactory scopeFactory, ILogger<PlacementAlertWorker> logger)
    {
        _scopeFactory = scopeFactory;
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
                await PassOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Placement alert pass failed.");
            }

            try
            {
                await Task.Delay(PassInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PassOnceAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var ops = scope.ServiceProvider.GetRequiredService<PlacementOpsService>();
        var alerts = await ops.GetAlertsAsync(ct);
        if (alerts.Count == 0)
        {
            return;
        }

        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        // One message per rule per six-hour window: a rule that stays tripped reminds the admins four
        // times a day instead of every pass (the dedupe key carries this bucket).
        var utcNow = DateTimeOffset.UtcNow;
        var bucket = utcNow.UtcDateTime.ToString("yyyy-MM-dd") + "T" + (utcNow.UtcDateTime.Hour / 6).ToString(System.Globalization.CultureInfo.InvariantCulture);

        foreach (var alert in alerts)
        {
            // A spend line is one an admin set on purpose (Admin > Settings > All backend tunables > Placement), so crossing it is
            // sent to the admins like a critical rule, once per window. It stays "warning" because nothing is broken and nothing
            // is stopped: spend alerts never block a rating.
            var critical = string.Equals(alert.Severity, "critical", StringComparison.Ordinal);
            var spendLine = alert.Code.StartsWith("placement_spend_", StringComparison.Ordinal);
            if (!critical && !spendLine)
            {
                _logger.LogWarning("PLACEMENT_ALERT {Code} ({Severity}): {Detail}", alert.Code, alert.Severity, alert.Detail);
                continue;
            }

            if (critical)
            {
                _logger.LogError("PLACEMENT_ALERT {Code} (critical): {Detail}", alert.Code, alert.Detail);
            }
            else
            {
                _logger.LogWarning("PLACEMENT_ALERT {Code} ({Severity}): {Detail}", alert.Code, alert.Severity, alert.Detail);
            }
            try
            {
                await notifications.CreateForAdminsAsync(
                    NotificationEventKey.AdminPlacementAlert,
                    "placement_alert",
                    alert.Code,
                    bucket,
                    new Dictionary<string, object?> { ["message"] = alert.Title + ": " + alert.Detail },
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The alert is already in the log and the alert center; a notification fault must not
                // hide the other rules of this pass.
                _logger.LogWarning(ex, "Could not notify the admins of placement alert {Code}.", alert.Code);
            }
        }
    }
}
