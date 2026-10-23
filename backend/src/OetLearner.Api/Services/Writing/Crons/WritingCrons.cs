using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Crons;

/// <summary>Daily 02:00 UTC: generate next-day plan for every active learner.
/// Idempotent on (LearnerId, Date).</summary>
public sealed class WritingDailyPlanCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingDailyPlanCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingLeftCronIntervalMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        var now = Clock.GetUtcNow();
        if (now.Hour != Tunables.WritingDailyPlanHourUtc.Value) return;
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var planner = scope.ServiceProvider.GetRequiredService<IWritingDailyPlanServiceV2>();
        var cutoff = now.AddDays(-Tunables.WritingDailyPlanActiveDays.Value);
        var activeUserIds = await db.LearnerWritingProfiles.AsNoTracking()
            .Where(p => p.UpdatedAt >= cutoff)
            .Select(p => p.UserId)
            .ToListAsync(ct);
        foreach (var userId in activeUserIds)
        {
            try { await planner.GetTodayAsync(userId, ct); }
            catch (Exception ex) { Logger.LogWarning(ex, "Daily plan ensure failed for user {UserId}", userId); }
        }
    }
}

/// <summary>Daily 03:00 UTC: compute readiness per active learner.</summary>
public sealed class WritingReadinessCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingReadinessCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingLeftCronIntervalMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        var now = Clock.GetUtcNow();
        if (now.Hour != Tunables.WritingReadinessHourUtc.Value) return;
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<IWritingReadinessService>();
        var cutoff = now.AddDays(-Tunables.WritingReadinessLookbackDays.Value);
        var userIds = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.SubmittedAt >= cutoff)
            .Select(s => s.UserId)
            .Distinct()
            .ToListAsync(ct);
        foreach (var userId in userIds)
        {
            try { await service.ComputeForUserAsync(userId, ct); }
            catch (Exception ex) { Logger.LogWarning(ex, "Readiness compute failed for user {UserId}", userId); }
        }
    }
}

/// <summary>Every minute: give stale claims back to the queue, then grade up to
/// <see cref="WritingGradeRecovery.SweepBatchSize"/> due rows — batched rows,
/// express rows whose detached grade never started, and automatic re-queues
/// whose back-off has passed (WAI-03 auto-resume).</summary>
public sealed class WritingBatchGradingCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingBatchGradingCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromSeconds(Tunables.WritingGradingSweepSeconds.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();
        var reclaimed = await WritingGradeRecovery.ReclaimStaleGradingAsync(db, now, ct);
        if (reclaimed > 0) Logger.LogWarning("Reclaimed {Count} stale Writing grading claim(s).", reclaimed);

        // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): instead of one fixed snapshot of the
        // oldest due rows, the next letter is picked afresh before each grade (serial execution unchanged), so a Mastery
        // letter that becomes due while an earlier letter grades is served right after it. The due predicate is the
        // unchanged legacy one (priority never makes a row due earlier); bounded aging keeps standard letters moving.
        var chain = scope.ServiceProvider
            .GetService<Microsoft.Extensions.Options.IOptions<WritingGradeChainOptions>>()?.Value
            ?? new WritingGradeChainOptions();
        var aging = TimeSpan.FromMinutes(Math.Max(0, chain.PriorityAgingMinutes));

        var tried = new List<Guid>();
        for (var picked = 0; picked < WritingGradeRecovery.SweepBatchSize; picked++)
        {
            var due = await WritingGradeRecovery.DueQueuedIdsAsync(db, clock.GetUtcNow(), 1, ct, aging, tried);
            if (due.Count == 0) break;
            var id = due[0];
            tried.Add(id);

            // One scope (one DbContext) per letter: a failed save of one letter can never leak tracked entities into the next.
            using var rowScope = ScopeFactory.CreateScope();
            var pipeline = rowScope.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>();
            try { await pipeline.EvaluateAsync(id, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Logger.LogWarning(ex, "Batch grading failed for submission {Id}", id); }
        }

        if (reclaimed > 0 || tried.Count > 0)
        {
            Logger.LogInformation("Writing grading sweep: reclaimed {Reclaimed}, graded {Due}.", reclaimed, tried.Count);
        }
    }
}

/// <summary>Daily 04:00 UTC: pre-compute analytics aggregates per learner.
/// Stores nothing extra — calls ComputeAsync to warm any caches the analytics
/// service builds inside the same scope.</summary>
public sealed class WritingAnalyticsAggregationCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingAnalyticsAggregationCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingLeftCronIntervalMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        var now = Clock.GetUtcNow();
        if (now.Hour != Tunables.WritingAnalyticsHourUtc.Value) return;
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var analytics = scope.ServiceProvider.GetRequiredService<IWritingAnalyticsServiceV2>();
        var cutoff = now.AddDays(-Tunables.WritingAnalyticsLookbackDays.Value);
        var userIds = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.SubmittedAt >= cutoff)
            .Select(s => s.UserId)
            .Distinct()
            .ToListAsync(ct);
        foreach (var userId in userIds)
        {
            try { _ = await analytics.ComputeAsync(userId, ct); }
            catch (Exception ex) { Logger.LogWarning(ex, "Analytics aggregation failed for user {UserId}", userId); }
        }
    }
}

/// <summary>Hourly: alert tutors if queue depth or oldest-wait exceed
/// configured thresholds. Auto-pause logic is enforced server-side; this
/// service just logs (and could fan-out via INotificationService when wired).</summary>
public sealed class WritingTutorQueueAlertCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingTutorQueueAlertCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingTutorQueueAlertMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var tutorService = scope.ServiceProvider.GetRequiredService<IWritingTutorReviewService>();
        var status = await tutorService.GetQueueStatusAsync(ct);
        if (status.Paused)
        {
            Logger.LogWarning("Writing tutor queue auto-paused: {Reason} depth={Depth} oldest={Oldest}h",
                status.Reason, status.CurrentDepth, status.OldestWaitHours);
        }
    }
}

/// <summary>Daily 04:30 UTC draft retention: consumed (<c>submitted</c>) rows and
/// empty legacy rows go 30 days after their last save; an active draft with
/// text — work the learner can still resume — is kept for 180 days.</summary>
public sealed class WritingDraftCleanupCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingDraftCleanupCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingLeftCronIntervalMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        var now = Clock.GetUtcNow();
        if (now.Hour != Tunables.WritingDraftCleanupHourUtc.Value || now.Minute > 35) return;
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var deleted = await PurgeExpiredAsync(db, now, ct);
        if (deleted > 0)
        {
            Logger.LogInformation("WritingDraftCleanupCron deleted {Count} expired drafts.", deleted);
        }
    }

    internal static async Task<int> PurgeExpiredAsync(LearnerDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var shortCutoff = now.AddDays(-Tunables.WritingDraftKeepShortDays.Value);
        var longCutoff = now.AddDays(-Tunables.WritingDraftKeepLongDays.Value);
        var expired = await db.WritingDraftsV2
            .Where(d => d.LastSavedAt < longCutoff
                || (d.LastSavedAt < shortCutoff
                    && (d.Status == WritingDraftStatuses.Submitted || (d.Phase == null && d.Content.Trim() == ""))))
            .ToListAsync(ct);
        if (expired.Count == 0) return 0;
        db.WritingDraftsV2.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
}

/// <summary>Hourly: scan recently-modified Writing content for invalid
/// state transitions. Logs offenders so admins can act.</summary>
public sealed class WritingContentAuditCron(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<WritingContentAuditCron> logger) : WritingCronBase(scopeFactory, clock, settingsProvider, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(Tunables.WritingContentAuditMinutes.Value);

    protected override async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var since = Clock.GetUtcNow().AddMinutes(-Tunables.WritingContentAuditMinutes.Value);
        var scenarioCount = await db.WritingScenarios.AsNoTracking().CountAsync(s => s.CreatedAt >= since, ct);
        var canonCount = await db.WritingCanonRules.AsNoTracking().CountAsync(r => r.UpdatedAt >= since, ct);
        if (scenarioCount + canonCount > 0)
        {
            Logger.LogInformation("Writing content audit tick: scenarios={Scenarios} canon={Canon}",
                scenarioCount, canonCount);
        }
    }
}
