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
        await SyncFailedAssessmentsAsync(ct);
        await ReleaseLegacyCandidateGatesAsync(ct);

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

        await ContinueDecidedWordReviewsAsync(ct);
        await RemindOwnerAsync(ct);
        await ReadAgainRequestedAsync(ct);
        await AlertHeldLettersAsync(ct);
    }

    /// <summary>
    /// A letter still waiting at the retired candidate check (status needs_confirmation, or held after the candidate's rounds ran out) goes
    /// back to the pipeline with a clean state, so nobody is stranded at a screen that no longer exists (owner directive 13 Nov 2026).
    /// </summary>
    private async Task ReleaseLegacyCandidateGatesAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var processing = scope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
        var released = await processing.ReleaseLegacyCandidateGatesAsync(Tunables.WritingPaperSweepBatchSize.Value, ct);
        if (released > 0) Logger.LogInformation("Released {Count} paper letter(s) from the retired candidate transcript check.", released);
    }

    /// <summary>The safety net behind the owner's last click: a word-review task whose words are all decided but whose letter has not continued yet (a crash, a retry) continues here.</summary>
    private async Task ContinueDecidedWordReviewsAsync(CancellationToken ct)
    {
        List<Guid> ready;
        using (var scope = ScopeFactory.CreateScope())
        {
            var processing = scope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
            ready = (await processing.DecidedWordReviewIdsAsync(Tunables.WritingPaperSweepBatchSize.Value, ct)).ToList();
        }

        foreach (var id in ready)
        {
            using var rowScope = ScopeFactory.CreateScope();
            var processing = rowScope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
            try
            {
                await processing.ResumeAfterWordReviewAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Continuing paper attempt {AttemptId} after the word review failed in the sweep.", id);
            }
        }
    }

    private async Task RemindOwnerAsync(CancellationToken ct)
    {
        try
        {
            using var scope = ScopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IWritingPaperWordReviewService>().RemindOverdueAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "The paper word-review reminder sweep failed.");
        }
    }

    /// <summary>
    /// Fail-closed release (owner order 10 Nov 2026): a handwritten letter whose result has not been released this long after it
    /// went to assessment (a reviewer outage, a photo check that cannot run, feedback held by the feedback check) gets ONE alert
    /// to the admins. The letter keeps retrying on its own; the alert only makes sure a person knows.
    /// </summary>
    private async Task AlertHeldLettersAsync(CancellationToken ct)
    {
        if (!Tunables.WritingPaperFailClosed.Value) return;
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = Clock.GetUtcNow();
        var cutoff = now.AddMinutes(-Tunables.WritingPaperHoldAlertMinutes.Value);
        var since = now.AddDays(-14);
        var stuck = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.InputSource == "paper-ocr" && s.Status != WritingSubmissionStatuses.Graded
                && s.SubmittedAt < cutoff && s.SubmittedAt > since)
            .OrderBy(s => s.SubmittedAt)
            .Select(s => new { s.Id, s.Status, s.SubmittedAt, s.FailureCode })
            .Take(50)
            .ToListAsync(ct);
        if (stuck.Count == 0) return;

        var ids = stuck.Select(s => (Guid?)s.Id).ToList();
        var attempts = await db.WritingPaperAttempts
            .Where(a => a.SubmissionId != null && ids.Contains(a.SubmissionId))
            .ToListAsync(ct);
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        foreach (var attempt in attempts)
        {
            var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
            if (flags.HoldAlertedAt is not null) continue;
            var row = stuck.First(s => s.Id == attempt.SubmissionId);
            flags.HoldAlertedAt = now;
            attempt.OcrFlagsJson = System.Text.Json.JsonSerializer.Serialize(flags);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"aud-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = "system",
                ActorName = "paper-release-watch",
                Action = "writing.paper.release_held_alert",
                ResourceType = "WritingPaperAttempt",
                ResourceId = attempt.Id.ToString("N"),
                Details = System.Text.Json.JsonSerializer.Serialize(new { submissionId = row.Id, row.Status, row.SubmittedAt, row.FailureCode }),
            });
            await db.SaveChangesAsync(ct);
            try
            {
                await notifications.CreateForAdminsAsync(
                    NotificationEventKey.AdminWritingPaperHeldAlert,
                    "writing_paper_attempt",
                    attempt.Id.ToString("N"),
                    "held",
                    new Dictionary<string, object?>
                    {
                        ["message"] = $"A handwritten letter has had no released result for {(int)(now - row.SubmittedAt).TotalMinutes} minutes (status {row.Status}{(row.FailureCode is null ? string.Empty : $", {row.FailureCode}")}). It keeps retrying on its own and is never published unchecked. Open Admin > Writing > Paper-Based.",
                        ["attemptId"] = attempt.Id.ToString(),
                    },
                    ct);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Could not alert admins about held paper attempt {AttemptId}.", attempt.Id);
            }
        }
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

    /// <summary>
    /// Keeps every attempt's status true to its letter (15 Dec 2026 incident): a failed linked submission moves its attempt out of
    /// "Assessing", one that runs again moves it back, and the credit reserved by an attempt that ended with no letter is handed back.
    /// Both are idempotent and bounded; neither ever touches a graded letter.
    /// </summary>
    private async Task SyncFailedAssessmentsAsync(CancellationToken ct)
    {
        try
        {
            using var scope = ScopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var batch = Tunables.WritingPaperSweepBatchSize.Value;
            var changed = await WritingPaperAssessmentSync.SyncBatchAsync(db, Clock.GetUtcNow(), batch, ct);
            if (changed > 0) Logger.LogInformation("Paper status sync updated {Count} attempt(s) from their letters.", changed);

            var released = await WritingPaperFunding.ReleaseOrphanedAsync(
                db, scope.ServiceProvider.GetService<OetLearner.Api.Services.Ai.IAiCreditReservationService>(), Logger, batch, ct);
            if (released > 0) Logger.LogInformation("Released {Count} unused paper assessment-credit hold(s).", released);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "The paper status and credit-hold sync failed.");
        }
    }

    /// <summary>Attempts nobody ever read again (the lazy expiry on read never ran) are closed here.</summary>
    private async Task ExpireStaleAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var reservations = scope.ServiceProvider.GetService<OetLearner.Api.Services.Ai.IAiCreditReservationService>();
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
        if (!changed) return;
        await db.SaveChangesAsync(ct);
        // These attempts never reached an upload: the credit reserved at start goes back to the learner (nothing else is granted).
        foreach (var attempt in candidates.Where(a => a.Status == WritingPaperStatuses.Abandoned && a.UpdatedAt == now))
        {
            await WritingPaperFunding.ReleaseUnusedAsync(db, reservations, attempt, Logger, ct);
        }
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
            // The verified examples keep their short word and fingerprint; only their link to a stored photograph ends.
            if (!stillUsed)
            {
                var sha = page.Sha256;
                var entries = await db.WritingPaperVerifiedWords.Where(w => w.PageSha256 == sha && w.RetentionStatus == "retained").ToListAsync(ct);
                foreach (var entry in entries) entry.RetentionStatus = "image_deleted";
            }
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
