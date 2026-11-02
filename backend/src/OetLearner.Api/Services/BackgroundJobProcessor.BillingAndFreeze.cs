using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public partial class BackgroundJobProcessor
{
    /// <summary>
    /// Wave A5 — execute a single pending dunning attempt. The job payload
    /// carries the <c>DunningAttempt.Id</c> (also stored in
    /// <see cref="BackgroundJobItem.ResourceId"/> by the enqueuer).
    /// </summary>
    private static async Task ExecuteBillingDunningRetryAsync(
        IServiceProvider services, BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.ResourceId)) return;
        var dunning = services.GetRequiredService<OetLearner.Api.Services.Billing.IDunningService>();
        await dunning.ExecutePendingRetryAsync(job.ResourceId, cancellationToken);
    }

    /// <summary>
    /// Wave A5 — daily 03:00 UTC sweep that emails carts idle &gt; 24h.
    /// </summary>
    private static async Task ExecuteBillingAbandonedCartEmailAsync(
        IServiceProvider services, CancellationToken cancellationToken)
    {
        var svc = services.GetRequiredService<OetLearner.Api.Services.Billing.IAbandonedCartRecoveryService>();
        await svc.SweepAsync(cancellationToken);
    }

    /// <summary>
    /// Wave A5 — 3-day renewal reminder. Wave A4's <c>invoice.upcoming</c>
    /// webhook enqueues the job with payload
    /// <c>{ userId, subscriptionId, renewsAt, amount, currency }</c>.
    /// </summary>
    private static async Task ExecuteBillingRenewalReminderAsync(
        IServiceProvider services, BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.PayloadJson)) return;
        BillingRenewalReminderPayload? payload;
        try
        {
            payload = System.Text.Json.JsonSerializer.Deserialize<BillingRenewalReminderPayload>(job.PayloadJson);
        }
        catch
        {
            return;
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.UserId) || string.IsNullOrWhiteSpace(payload.SubscriptionId))
            return;

        var dispatcher = services.GetRequiredService<OetLearner.Api.Services.Billing.IBillingNotificationDispatcher>();
        await OetLearner.Api.Services.Billing.BillingDunningNotifications.SendRenewalReminderAsync(
            dispatcher,
            userId: payload.UserId,
            stripeSubscriptionId: payload.SubscriptionId,
            renewsAt: payload.RenewsAt,
            amount: payload.Amount ?? string.Empty,
            currency: payload.Currency ?? string.Empty,
            cancellationToken);
    }

    private sealed class BillingRenewalReminderPayload
    {
        public string? UserId { get; set; }
        public string? SubscriptionId { get; set; }
        public DateTimeOffset RenewsAt { get; set; }
        public string? Amount { get; set; }
        public string? Currency { get; set; }
    }

    private static async Task CompleteFreezeStartAsync(LearnerDbContext db, NotificationService notifications, BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.ResourceId))
        {
            return;
        }

        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == job.ResourceId, cancellationToken);
        if (record is null)
        {
            return;
        }

        // Only a freeze that is still waiting for its start can start; a retried or duplicate job finds it already running.
        if (record.Status != FreezeStatus.Scheduled)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (record.ScheduledStartAt is not null && record.ScheduledStartAt > now)
        {
            return;
        }

        await StartScheduledFreezeAsync(db, notifications, record, now, cancellationToken);
    }

    /// <summary>
    /// Scheduled -> Active: the freeze really starts now, so every time-limited entitlement is paused from this instant
    /// (the saved remaining validity is measured from the actual start, never from the scheduled time).
    /// </summary>
    private static async Task StartScheduledFreezeAsync(
        LearnerDbContext db,
        NotificationService notifications,
        AccountFreezeRecord record,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        record.Status = FreezeStatus.Active;
        record.IsCurrent = true;
        record.StartedAt = now;
        record.UpdatedAt = now;
        await AccountFreezeEntitlements.ConsumeSelfServiceAsync(db, record, now, cancellationToken);

        var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
        await pauser.PauseAsync(record, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await pauser.NotifyStartedAsync(record, cancellationToken);
    }

    private static async Task CompleteFreezeEndAsync(LearnerDbContext db, NotificationService notifications, BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.ResourceId))
        {
            return;
        }

        var record = await db.AccountFreezeRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Id == job.ResourceId, cancellationToken);
        if (record is null)
        {
            return;
        }

        if (record.Status is FreezeStatus.Completed or FreezeStatus.ForceEnded or FreezeStatus.Cancelled or FreezeStatus.Rejected)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var resumeAt = record.AutoResumeAt ?? record.EndedAt;
        if (resumeAt is not null && resumeAt > now)
        {
            return;
        }

        // Safe to retry: a freeze already resumed (by the candidate, an administrator or an earlier run) is left untouched.
        var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
        await pauser.ResumeByIdAsync(
            record.Id,
            FreezeResumeKind.Automatic,
            FreezeStatus.Completed,
            adminId: null,
            adminName: null,
            reason: null,
            cancellationToken);
    }

    /// <summary>
    /// Freeze records that are due a lifecycle transition right now: a Scheduled one
    /// whose start has passed, or an Active one whose automatic resume has passed (the
    /// schedule is AutoResumeAt; records made before it existed keep it in EndedAt).
    /// Evaluated in SQL (indexed on Status + ScheduledStartAt / EndedAt) so the common
    /// case (nothing due) loads no rows.
    /// </summary>
    internal static IQueryable<AccountFreezeRecord> DueFreezeRecords(LearnerDbContext db, DateTimeOffset now)
        => db.AccountFreezeRecords.Where(x =>
            (x.Status == FreezeStatus.Scheduled && x.ScheduledStartAt != null && x.ScheduledStartAt <= now)
            || (x.Status == FreezeStatus.Active
                && ((x.AutoResumeAt != null && x.AutoResumeAt <= now)
                    || (x.AutoResumeAt == null && x.EndedAt != null && x.EndedAt <= now))));

    private static DateTimeOffset _lastActiveFreezePauseCheckAt = DateTimeOffset.MinValue;

    private static async Task ReconcileFreezeLifecycleAsync(IServiceProvider services, LearnerDbContext db, CancellationToken cancellationToken)
    {
        var notifications = services.GetRequiredService<NotificationService>();
        var now = DateTimeOffset.UtcNow;

        // SQLite cannot translate DateTimeOffset comparisons, so it keeps the old
        // load-then-filter shape (the loop below re-checks both conditions anyway).
        var records = db.Database.IsSqlite()
            ? (await db.AccountFreezeRecords
                    .Where(x => x.Status == FreezeStatus.Scheduled || x.Status == FreezeStatus.Active)
                    .ToListAsync(cancellationToken))
                .OrderBy(x => x.ScheduledStartAt)
                .ToList()
            : await DueFreezeRecords(db, now)
                .OrderBy(x => x.ScheduledStartAt)
                .ToListAsync(cancellationToken);

        var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
        foreach (var record in records)
        {
            if (record.Status == FreezeStatus.Scheduled && record.ScheduledStartAt is not null && record.ScheduledStartAt <= now)
            {
                await StartScheduledFreezeAsync(db, notifications, record, now, cancellationToken);
            }

            if (record.Status == FreezeStatus.Active)
            {
                var resumeAt = record.AutoResumeAt ?? record.EndedAt;
                if (resumeAt is not null && resumeAt <= now)
                {
                    await pauser.ResumeByIdAsync(
                        record.Id,
                        FreezeResumeKind.Automatic,
                        FreezeStatus.Completed,
                        adminId: null,
                        adminName: null,
                        reason: null,
                        cancellationToken);
                }
            }
        }

        // Safety net for access added to a frozen account without a purchase (an administrator grant, a restored
        // package): every running freeze is topped up at a slower, admin-set cadence. Candidate purchases are paused
        // straight away at fulfilment and never wait for this.
        var checkEvery = TimeSpan.FromMinutes(TunableConfig.Tunables.WorkerFreezeActivePauseCheckMinutes.Value);
        if (now - _lastActiveFreezePauseCheckAt >= checkEvery)
        {
            _lastActiveFreezePauseCheckAt = now;
            var frozenUserIds = await db.AccountFreezeRecords.AsNoTracking()
                .Where(x => x.Status == FreezeStatus.Active && x.IsCurrent)
                .Select(x => x.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);
            foreach (var userId in frozenUserIds)
            {
                await pauser.ReconcileActiveFreezeAsync(userId, cancellationToken);
            }
        }
    }
}
