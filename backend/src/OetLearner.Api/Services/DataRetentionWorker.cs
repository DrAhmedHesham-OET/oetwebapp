using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services;

/// <summary>
/// Background sweeper for high-volume, append-only event tables
/// (<c>AnalyticsEvents</c>, <c>AuditEvents</c>, <c>PaymentWebhookEvents</c>,
/// <c>NotificationDeliveryAttempts</c>). Each table has an independent
/// retention window resolved from <see cref="IRuntimeSettingsProvider"/>
/// (admin DB overrides merged over the <c>DataRetention</c> env/appsettings
/// defaults) so retention windows can be tuned from the admin panel without a
/// redeploy.
///
/// Deletion is batched (default: 5 000 rows per table per sweep) so a large
/// backlog drains gradually without holding long locks. A retention value of
/// <see cref="TimeSpan.Zero"/> or negative disables the sweep for that table
/// — useful for environments that externalise audit storage.
/// </summary>
public sealed class DataRetentionWorker(
    IServiceScopeFactory scopeFactory,
    IRuntimeSettingsProvider runtimeSettings,
    ILogger<DataRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small delay at startup so migrations finish before we hit tables.
        try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftDataRetentionStartDelaySeconds.Value), stoppingToken); }
        catch (TaskCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            // Re-read the merged settings each loop so an admin change to the
            // retention windows or sweep cadence takes effect on the next tick.
            var interval = TimeSpan.FromHours(24);
            try
            {
                var settings = (await runtimeSettings.GetAsync(stoppingToken)).DataRetention;
                await SweepOnceAsync(settings, stoppingToken);
                interval = settings.SweepInterval > TimeSpan.Zero ? settings.SweepInterval : TimeSpan.FromHours(24);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Data-retention sweep failed");
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (TaskCanceledException) { /* shutdown */ }
        }
    }

    private async Task SweepOnceAsync(DataRetentionSettings settings, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var now = DateTimeOffset.UtcNow;
        var batch = Math.Max(1, settings.BatchSize);

        var analytics = 0;
        if (settings.AnalyticsEvents > TimeSpan.Zero)
        {
            var cutoff = now - settings.AnalyticsEvents;
            analytics = await db.AnalyticsEvents
                .Where(e => e.OccurredAt < cutoff)
                .OrderBy(e => e.OccurredAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        var audit = 0;
        if (settings.AuditEvents > TimeSpan.Zero)
        {
            var cutoff = now - settings.AuditEvents;
            audit = await db.AuditEvents
                .Where(e => e.OccurredAt < cutoff)
                .OrderBy(e => e.OccurredAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        var webhooks = 0;
        if (settings.PaymentWebhookEvents > TimeSpan.Zero)
        {
            var cutoff = now - settings.PaymentWebhookEvents;
            webhooks = await db.PaymentWebhookEvents
                .Where(e => e.ReceivedAt < cutoff)
                .OrderBy(e => e.ReceivedAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        var deliveries = 0;
        if (settings.NotificationDeliveryAttempts > TimeSpan.Zero)
        {
            var cutoff = now - settings.NotificationDeliveryAttempts;
            deliveries = await db.NotificationDeliveryAttempts
                .Where(a => a.AttemptedAt < cutoff)
                .OrderBy(a => a.AttemptedAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        // Inbox windows are admin tunables (Admin > Settings > All backend tunables); 0 disables the step.
        var inboxItems = 0;
        var inboxRetention = TimeSpan.FromDays(Tunables.NotifyInboxRetentionDays.Value);
        if (inboxRetention > TimeSpan.Zero)
        {
            var cutoff = now - inboxRetention;
            inboxItems = await db.NotificationInboxItems
                .Where(i => i.CreatedAt < cutoff)
                .OrderBy(i => i.CreatedAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        var staleUnread = 0;
        var staleUnreadAge = TimeSpan.FromDays(Tunables.NotifyInboxStaleUnreadDays.Value);
        if (staleUnreadAge > TimeSpan.Zero)
        {
            var cutoff = now - staleUnreadAge;
            var stale = await db.NotificationInboxItems
                .Where(i => !i.IsRead && i.CreatedAt < cutoff)
                .OrderBy(i => i.CreatedAt)
                .Take(batch)
                .ToListAsync(ct);
            foreach (var item in stale)
            {
                item.IsRead = true;
            }
            staleUnread = await db.SaveChangesAsync(ct) > 0 ? stale.Count : 0;
        }

        var securityEvents = 0;
        if (settings.SecurityEvents > TimeSpan.Zero)
        {
            var cutoff = now - settings.SecurityEvents;
            securityEvents = await db.SecurityEvents
                .Where(e => e.OccurredAt < cutoff)
                .OrderBy(e => e.OccurredAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }

        var rawResponses = 0;
        {
            var store = scope.ServiceProvider.GetService<OetLearner.Api.Services.Ai.IAiRawResponseStore>();
            if (store is not null)
                rawResponses = await store.PurgeExpiredAsync(batch, ct);
        }

        // An expired result-cache row still owns its unique CacheKey, so expired rows go (never rows without an expiry). A failure here must not hide the rest of the sweep.
        var resultCaches = 0;
        try
        {
            resultCaches = await db.AiResultCaches
                .Where(e => e.ExpiresAt < now)
                .OrderBy(e => e.ExpiresAt)
                .Take(batch)
                .ExecuteDeleteAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Data-retention could not sweep expired AI result-cache rows");
        }

        if (analytics + audit + webhooks + deliveries + securityEvents + rawResponses + inboxItems + staleUnread + resultCaches > 0)
        {
            logger.LogInformation(
                "Data-retention swept: analytics={A} audit={U} webhooks={W} deliveries={D} securityEvents={S} rawResponses={R} inboxItems={I} staleUnread={M} resultCaches={C}",
                analytics, audit, webhooks, deliveries, securityEvents, rawResponses, inboxItems, staleUnread, resultCaches);
        }
    }
}
