using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.VideoLibrary;

/// <summary>
/// Every 5 minutes (leader replica only):
///   1. Reconcile stale non-terminal encode states — videos stuck in
///      Uploading/Queued/Processing/Encoding for &gt;10 minutes are re-read
///      from Bunny (belt and suspenders for missed webhooks).
///   2. Sweep expired attestation challenges older than 1 hour.
/// Skips silently while Bunny is unconfigured (dormant feature).
/// </summary>
public sealed class BunnyEncodeStatusWorker(
    IServiceScopeFactory scopeFactory,
    IVideoWorkerLeaderLock leaderLock,
    ILogger<BunnyEncodeStatusWorker> logger) : BackgroundService
{
    private static TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WorkerBunnyStatusSweepMinutes.Value);
    private static TimeSpan StaleAfter => TimeSpan.FromMinutes(Tunables.WorkerBunnyStaleAfterMinutes.Value);
    private static TimeSpan ChallengeRetention => TimeSpan.FromMinutes(Tunables.WorkerVideoChallengeRetentionMinutes.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await leaderLock.IsLeaderAsync(stoppingToken))
                {
                    await RunOnceAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "BunnyEncodeStatusWorker sweep failed; retrying next cycle.");
            }

            try
            {
                // Re-read each cycle so an admin change of the sweep interval applies without a restart.
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Single sweep, exposed for deterministic tests.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var bunny = scope.ServiceProvider.GetRequiredService<IBunnyStreamClient>();
        var now = DateTimeOffset.UtcNow;

        // 1. Reconcile stale non-terminal encode states.
        var staleBefore = now - StaleAfter;
        var stale = await db.LibraryVideos
            .Where(v => v.BunnyVideoId != null
                && (v.EncodeStatus == VideoEncodeStatus.Uploading
                    || v.EncodeStatus == VideoEncodeStatus.Queued
                    || v.EncodeStatus == VideoEncodeStatus.Processing
                    || v.EncodeStatus == VideoEncodeStatus.Encoding)
                && v.UpdatedAt < staleBefore)
            .OrderBy(v => v.UpdatedAt)
            .Take(Tunables.WorkerBunnyReconcileBatch.Value)
            .ToListAsync(ct);

        foreach (var video in stale)
        {
            try
            {
                var info = await bunny.GetVideoAsync(video.BunnyVideoId!, ct);
                var before = video.EncodeStatus;
                VideoLibraryAdminService.ApplyBunnyInfo(video, info);
                video.UpdatedAt = now;
                if (video.EncodeStatus != before)
                {
                    logger.LogInformation(
                        "Reconciled encode status of video {VideoId}: {Before} → {After} (progress {Progress}%).",
                        video.Id, before, video.EncodeStatus, video.EncodeProgress);
                }
            }
            catch (BunnyNotConfiguredException)
            {
                // Dormant — nothing to reconcile until an admin configures Bunny.
                return;
            }
            catch (ApiException ex) when (ex.StatusCode == 404)
            {
                // The Bunny video is gone (deleted out-of-band or bad id). Park the
                // record as Failed so the worker stops retrying it every cycle.
                var before = video.EncodeStatus;
                video.EncodeStatus = VideoEncodeStatus.Failed;
                video.UpdatedAt = now;
                logger.LogWarning(
                    "Bunny video {BunnyVideoId} for library video {VideoId} returned 404; marking {Before} → Failed.",
                    video.BunnyVideoId, video.Id, before);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not reconcile Bunny status for video {VideoId}.", video.Id);
            }
        }
        if (stale.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        // 2. Sweep expired attestation challenges older than 1 hour.
        var challengeCutoff = now - ChallengeRetention;
        if (db.Database.IsRelational())
        {
            var removed = await db.VideoAttestationChallenges
                .Where(c => c.ExpiresAt < challengeCutoff)
                .ExecuteDeleteAsync(ct);
            if (removed > 0)
            {
                logger.LogDebug("Swept {Count} expired video attestation challenges.", removed);
            }
        }
        else
        {
            var expired = await db.VideoAttestationChallenges
                .Where(c => c.ExpiresAt < challengeCutoff)
                .ToListAsync(ct);
            if (expired.Count > 0)
            {
                db.VideoAttestationChallenges.RemoveRange(expired);
                await db.SaveChangesAsync(ct);
            }
        }

        // 3. Import + publish Ready Basic English Course videos still sitting only on Bunny.
        try
        {
            var ingest = scope.ServiceProvider.GetRequiredService<BunnyCollectionAdminService>();
            await ingest.IngestReadyBasicEnglishAsync("system", ct);
        }
        catch (BunnyNotConfiguredException)
        {
            // Dormant — nothing to ingest until Bunny is configured.
        }
    }
}
