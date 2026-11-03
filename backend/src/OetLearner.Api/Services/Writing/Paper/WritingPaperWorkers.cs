using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing.Crons;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Every minute: picks up paper attempts whose processing never started, stalled, or is due a retry after a transient
/// provider problem, and closes attempts whose upload window (and late-upload grace) ended without a submission. It is
/// the safety net behind the detached processing started at submit; each attempt runs in its own scope.
/// Cost-bearing (it calls the OCR providers), so it is registered with <c>AiCostBearingHostedServiceRegistration</c>.
/// </summary>
public sealed class WritingPaperProcessingCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingPaperProcessingCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(Tunables.WritingPaperSweepSeconds.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        await ExpireStaleAsync(ct);

        List<Guid> due;
        using (var scope = ScopeFactory.CreateScope())
        {
            var processing = scope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
            due = (await processing.DueAttemptIdsAsync(Tunables.WritingPaperSweepBatchSize.Value, ct)).ToList();
        }

        foreach (var id in due)
        {
            // One scope (one DbContext) per attempt: a failed save of one attempt can never leak into the next.
            using var rowScope = ScopeFactory.CreateScope();
            var processing = rowScope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
            try
            {
                await processing.ProcessAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Paper processing sweep failed for attempt {AttemptId}.", id);
            }
        }

        if (due.Count > 0)
        {
            Logger.LogInformation("Paper processing sweep handled {Count} attempt(s).", due.Count);
        }

        await ReadAgainRequestedAsync(ct);
    }

    /// <summary>Finished letters an admin asked to read again and regrade. Their current result stays until the new one replaces it.</summary>
    private async Task ReadAgainRequestedAsync(CancellationToken ct)
    {
        List<Guid> due;
        using (var scope = ScopeFactory.CreateScope())
        {
            var admin = scope.ServiceProvider.GetRequiredService<IWritingPaperAdminService>();
            due = (await admin.DueRereadIdsAsync(Tunables.WritingPaperSweepBatchSize.Value, ct)).ToList();
        }

        foreach (var id in due)
        {
            using var rowScope = ScopeFactory.CreateScope();
            var admin = rowScope.ServiceProvider.GetRequiredService<IWritingPaperAdminService>();
            try
            {
                await admin.RereadAndRegradeAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Reading paper attempt {AttemptId} again failed in the sweep.", id);
            }
        }
    }

    /// <summary>Attempts nobody ever read again (the lazy expiry on read never ran) are closed here.</summary>
    private async Task ExpireStaleAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var settings = await scope.ServiceProvider.GetRequiredService<IWritingPaperSettingsService>().GetAsync(ct);
        var now = Clock.GetUtcNow();
        var cutoff = now.AddHours(-Tunables.WritingPaperExpireLookbackHours.Value);
        var candidates = await db.WritingPaperAttempts
            .Where(a => a.Status == WritingPaperStatuses.InProgress && a.ReadingStartedAt < cutoff)
            .OrderBy(a => a.ReadingStartedAt)
            .Take(Tunables.WritingPaperExpireBatchSize.Value)
            .ToListAsync(ct);
        var changed = false;
        foreach (var attempt in candidates)
        {
            if (WritingPaperService.ComputeClock(attempt, now, settings.LateGraceMinutes).Phase != "closed") continue;
            if (attempt.UploadCompletedAt is not null) continue;
            attempt.Status = WritingPaperStatuses.Abandoned;
            attempt.StatusReason = "The upload time for this attempt ended before it was submitted. No assessment credit was used.";
            attempt.WritingEndedAt ??= attempt.ReadingStartedAt.AddSeconds(attempt.ReadingSeconds + attempt.WritingSeconds);
            attempt.UpdatedAt = now;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Deletes the stored original page files once they are older than the admin retention window
/// (<see cref="WritingPaperSettings.RetentionDays"/>, shown to candidates on the upload screen). The page rows stay for
/// the audit trail; every deletion batch writes an <see cref="AuditEvent"/>. Sweeps every six hours in small batches.
/// </summary>
public sealed class WritingPaperRetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<WritingPaperRetentionWorker> logger) : BackgroundService
{
    // Admin tunables (area Writing): the interval is read on every loop and the batch on every sweep, so changes apply live.
    private static TimeSpan SweepInterval => TimeSpan.FromHours(Tunables.WritingPaperRetentionSweepHours.Value);
    private static int BatchSize => Tunables.WritingPaperRetentionBatchSize.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftWritingPaperStartDelaySeconds.Value), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Paper page retention sweep failed.");
            }

            try
            {
                await Task.Delay(SweepInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async Task<int> SweepOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var settings = await scope.ServiceProvider.GetRequiredService<IWritingPaperSettingsService>().GetAsync(ct);

        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(7, settings.RetentionDays));
        var due = await db.WritingPaperPages
            .Where(p => !p.FileDeleted && p.UploadedAt < cutoff)
            .OrderBy(p => p.UploadedAt)
            .Take(BatchSize)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var deleted = 0;
        foreach (var page in due)
        {
            // The same bytes may back several rows (content-addressed key): delete the file only when no kept row uses it.
            var stillUsed = await db.WritingPaperPages.AnyAsync(
                p => p.StorageKey == page.StorageKey && !p.FileDeleted && p.UploadedAt >= cutoff, ct);
            if (!stillUsed)
            {
                try
                {
                    await storage.DeleteAsync(page.StorageKey, ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not delete retained paper page file for page {PageId}.", page.Id);
                    continue;
                }
            }
            page.FileDeleted = true;
            deleted++;
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = "system",
            ActorName = "retention-worker",
            Action = "writing.paper.pages_retention_deleted",
            ResourceType = "WritingPaperPage",
            ResourceId = null,
            Details = System.Text.Json.JsonSerializer.Serialize(new { count = deleted, retentionDays = settings.RetentionDays }),
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Paper page retention removed {Count} original file(s).", deleted);
        return deleted;
    }
}
