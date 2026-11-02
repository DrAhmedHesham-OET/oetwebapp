using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Caching;

namespace OetLearner.Api.Services;

public partial class LearnerService
{
    public async Task<object> GetFreezeStatusAsync(string userId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        var user = await EnsureUserAsync(userId, cancellationToken);
        var policy = await GetCurrentFreezePolicyAsync(cancellationToken);
        var currentFreeze = await GetCurrentFreezeRecordAsync(userId, cancellationToken);
        var entitlement = await GetFreezeEntitlementAsync(userId, cancellationToken);
        var eligibility = await BuildFreezeEligibilityAsync(userId, policy, currentFreeze, entitlement, null, cancellationToken);
        var historyQuery = db.AccountFreezeRecords.AsNoTracking()
            .Where(x => x.UserId == userId);
        var history = db.Database.IsSqlite()
            ? (await historyQuery.ToListAsync(cancellationToken))
                .OrderByDescending(x => x.RequestedAt)
                .Take(10)
                .ToList()
            : await historyQuery
                .OrderByDescending(x => x.RequestedAt)
                .Take(10)
                .ToListAsync(cancellationToken);

        return new
        {
            userId = user.Id,
            policy = MapFreezePolicy(policy),
            currentFreeze = currentFreeze is null ? null : MapFreezeRecord(currentFreeze),
            entitlement = entitlement is null ? null : new
            {
                entitlement.Id,
                entitlement.UserId,
                entitlement.FreezeRecordId,
                entitlement.ConsumedAt,
                entitlement.ResetAt,
                entitlement.ResetByAdminId,
                entitlement.ResetByAdminName,
                entitlement.ResetReason,
                used = entitlement.ConsumedAt is not null && entitlement.ResetAt is null
            },
            eligibility = eligibility,
            selfFreeze = BuildSelfFreezeSummary(policy, currentFreeze, history, eligibility),
            history = history.Select(MapFreezeRecord).ToList()
        };
    }

    /// <summary>
    /// What the candidate page needs about the one-time freeze in plain terms: whether it can be used, why not, the maximum
    /// length, when the running (or last) freeze started and resumes, and the exact validity saved for each entitlement.
    /// </summary>
    private static object BuildSelfFreezeSummary(
        AccountFreezePolicy policy,
        AccountFreezeRecord? currentFreeze,
        IReadOnlyList<AccountFreezeRecord> history,
        FreezeEligibilityResult eligibility)
    {
        var reasonCodes = eligibility.ReasonCodes;
        var used = reasonCodes.Contains("self_service_entitlement_used");
        string reason;
        string reasonMessage;
        if (eligibility.Eligible)
        {
            reason = "ok";
            reasonMessage = "You can pause your paid access once for up to 365 days. Remaining time will be preserved.";
        }
        else if (reasonCodes.Contains("current_freeze_exists"))
        {
            reason = "already_frozen";
            reasonMessage = "Your subscriptions are already frozen.";
        }
        else if (used)
        {
            reason = "already_used";
            reasonMessage = "Your one-time freeze has already been used, so it cannot be used again.";
        }
        else if (reasonCodes.Contains("policy_disabled") || reasonCodes.Contains("self_service_disabled"))
        {
            reason = "freeze_unavailable";
            reasonMessage = "Freezing is not available right now. Please contact support if you need help.";
        }
        else
        {
            reason = "no_active_access";
            reasonMessage = "You do not have active paid access to freeze at the moment.";
        }

        var latest = currentFreeze
            ?? history.FirstOrDefault(x => x.StartedAt is not null && x.Status is FreezeStatus.Active or FreezeStatus.Completed or FreezeStatus.ForceEnded);
        var latestIsRunning = latest is not null && latest.Status == FreezeStatus.Active;
        var preserved = latest is null
            ? new List<object>()
            : AccountFreezePauser.ReadSnapshot(latest.PausedEntitlementsJson)
                .Where(item => !item.Internal && item.State != PausedEntitlementStates.Superseded)
                .Select(item => (object)new
                {
                    kind = item.Kind,
                    label = item.Label,
                    state = item.State,
                    unlimited = item.Unlimited,
                    remainingSeconds = item.RemainingSeconds,
                    remainingDays = (int)Math.Ceiling(TimeSpan.FromTicks(item.RemainingTicks).TotalDays),
                    previousExpiresAt = item.PreviousExpiresAt,
                    restoredExpiresAt = item.RestoredExpiresAt,
                    addedDuringFreeze = item.AddedDuringFreeze
                })
                .ToList();

        return new
        {
            used,
            canFreeze = eligibility.Eligible,
            reason,
            reasonMessage,
            maxDays = Math.Min(policy.MaxDurationDays, AccountFreezePauser.MaxFreezeDays),
            requiresApproval = policy.ApprovalMode == FreezeApprovalMode.AdminApprovalRequired,
            isFrozen = latestIsRunning,
            freezeId = latest?.Id,
            freezeStatus = latest?.Status.ToString(),
            isSelfService = latest?.IsSelfService,
            startedAt = latest?.StartedAt,
            autoResumeAt = latest is null ? null : latest.AutoResumeAt ?? (latest.ActualResumeAt is null ? latest.EndedAt : null),
            actualResumeAt = latest?.ActualResumeAt,
            preserved
        };
    }

    /// <summary>
    /// "One self-service freeze per account, ever." The record itself is the proof: a purchase used to reset the stored
    /// entitlement (the old "once per subscription" rule), so the entitlement flag alone is no longer trusted.
    /// </summary>
    private async Task<bool> HasUsedSelfServiceFreezeAsync(string userId, AccountFreezeEntitlement? entitlement, CancellationToken cancellationToken)
    {
        if (entitlement is not null && entitlement.ConsumedAt is not null && entitlement.ResetAt is null)
        {
            return true;
        }

        return await db.AccountFreezeRecords.AsNoTracking()
            .AnyAsync(
                x => x.UserId == userId
                    && x.IsSelfService
                    && x.StartedAt != null
                    && (x.Status == FreezeStatus.Active || x.Status == FreezeStatus.Completed || x.Status == FreezeStatus.ForceEnded),
                cancellationToken);
    }

    public async Task<object> RequestFreezeAsync(string userId, FreezeRequestRequest request, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        var user = await EnsureUserAsync(userId, cancellationToken);

        var policy = await GetCurrentFreezePolicyAsync(cancellationToken);
        if (!policy.IsEnabled || !policy.SelfServiceEnabled)
        {
            throw ApiException.Forbidden("freeze_unavailable", "Freezes are not available for self-service right now.");
        }

        // The server clock decides when the freeze starts; a start in the past is the same as "now".
        var now = DateTimeOffset.UtcNow;
        var startAt = request.StartAt is { } requestedStart && requestedStart > now ? requestedStart : now;
        if (startAt > now && !policy.AllowScheduling)
        {
            throw ApiException.Validation("freeze_scheduling_disabled", "Future-dated freezes are not enabled under the current policy.");
        }

        // Default length is the maximum (365 days or less if the policy says so): the candidate resumes whenever they like.
        var maxDays = Math.Min(policy.MaxDurationDays, AccountFreezePauser.MaxFreezeDays);
        var endAt = request.EndAt ?? startAt.AddDays(maxDays);
        if (endAt <= startAt)
        {
            throw ApiException.Validation("freeze_date_range_invalid", "Freeze end time must be after the start time.");
        }

        var durationDays = Math.Max(1, (int)Math.Ceiling((endAt - startAt).TotalDays));
        if (durationDays < policy.MinDurationDays || durationDays > maxDays)
        {
            throw ApiException.Validation("freeze_duration_invalid", $"Freeze duration must be between {policy.MinDurationDays} and {maxDays} days.");
        }

        var currentFreeze = await GetCurrentFreezeRecordAsync(userId, cancellationToken);
        if (currentFreeze is not null && IsOpenFreezeStatus(currentFreeze.Status))
        {
            throw ApiException.Conflict("freeze_exists", "There is already an active or pending freeze for this learner.");
        }

        var entitlement = await GetFreezeEntitlementAsync(userId, cancellationToken);
        if (await HasUsedSelfServiceFreezeAsync(userId, entitlement, cancellationToken))
        {
            throw ApiException.Conflict("freeze_limit_reached", "Your one-time freeze has already been used, so it cannot be used again.");
        }

        var eligibility = await BuildFreezeEligibilityAsync(userId, policy, currentFreeze, entitlement, request, cancellationToken);
        if (!eligibility.Eligible)
        {
            throw ApiException.Forbidden("freeze_ineligible", "This learner is not eligible for a self-service freeze.");
        }

        var status = policy.ApprovalMode == FreezeApprovalMode.AdminApprovalRequired
            ? FreezeStatus.PendingApproval
            : startAt > now
                ? FreezeStatus.Scheduled
                : FreezeStatus.Active;

        var record = new AccountFreezeRecord
        {
            Id = $"FRZ-{Guid.NewGuid():N}",
            UserId = userId,
            RequestedByLearnerId = userId,
            Status = status,
            IsCurrent = true,
            IsSelfService = true,
            EntitlementConsumed = status == FreezeStatus.Active,
            EntitlementReset = request.PauseEntitlementClock ?? (policy.EntitlementPauseMode == FreezeEntitlementPauseMode.InternalClock),
            IsOverride = false,
            RequestedAt = now,
            ScheduledStartAt = startAt,
            StartedAt = status == FreezeStatus.Active ? now : null,
            // EndedAt is overwritten by the actual end; AutoResumeAt keeps the schedule for the audit trail.
            EndedAt = endAt,
            AutoResumeAt = endAt,
            DurationDays = durationDays,
            // The approved confirmation modal asks no reason, so the policy's "reason required" switch is not applied to this flow.
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? "Candidate pause request" : request.Reason.Trim(),
            InternalNotes = null,
            PolicySnapshotJson = JsonSupport.Serialize(MapFreezePolicy(policy)),
            PolicyVersionSnapshot = policy.Version,
            EligibilitySnapshotJson = JsonSupport.Serialize(eligibility),
            RejectionReason = null,
            EndReason = null,
            CancellationReason = null,
            UpdatedAt = now
        };

        db.AccountFreezeRecords.Add(record);
        var trackedEntitlement = await db.AccountFreezeEntitlements.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (trackedEntitlement is null)
        {
            db.AccountFreezeEntitlements.Add(new AccountFreezeEntitlement
            {
                Id = $"FZE-{Guid.NewGuid():N}",
                UserId = userId,
                FreezeRecordId = record.Id,
                ConsumedAt = status == FreezeStatus.Active ? now : null,
                ResetAt = null
            });
        }
        else
        {
            trackedEntitlement.FreezeRecordId = record.Id;
            trackedEntitlement.ConsumedAt = status == FreezeStatus.Active ? now : null;
            trackedEntitlement.ResetAt = null;
            trackedEntitlement.ResetByAdminId = null;
            trackedEntitlement.ResetByAdminName = null;
            trackedEntitlement.ResetReason = null;
        }

        if (record.Status is FreezeStatus.Active or FreezeStatus.Scheduled)
        {
            await QueueFreezeLifecycleJobsAsync(record, cancellationToken);
        }

        // Pausing the entitlements happens in the same save as the freeze record: the freeze either exists with every clock
        // parked, or (a lost race on the one-current-freeze index) does not exist at all.
        var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
        if (status == FreezeStatus.Active)
        {
            await pauser.PauseAsync(record, cancellationToken);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw ApiException.Conflict("freeze_limit_reached", "A self-service freeze has already been claimed for this learner.");
        }

        await RecordEventAsync(userId, "freeze_requested", new
        {
            freezeId = record.Id,
            record.Status,
            record.ScheduledStartAt,
            record.EndedAt,
            record.DurationDays
        }, cancellationToken);

        if (status == FreezeStatus.Active)
        {
            await RecordEventAsync(userId, "freeze_started", new { freezeId = record.Id, startedAt = now }, cancellationToken);
            await pauser.NotifyStartedAsync(record, cancellationToken);
        }
        else if (status == FreezeStatus.Scheduled)
        {
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerFreezeApproved,
                userId,
                nameof(AccountFreezeRecord),
                record.Id,
                record.PolicyVersionSnapshot.ToString(),
                new Dictionary<string, object?>
                {
                    ["freezeId"] = record.Id,
                    ["message"] = "Your freeze has been scheduled."
                },
                cancellationToken);
        }
        else if (status == FreezeStatus.PendingApproval)
        {
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerFreezeRequested,
                userId,
                nameof(AccountFreezeRecord),
                record.Id,
                record.PolicyVersionSnapshot.ToString(),
                new Dictionary<string, object?>
                {
                    ["freezeId"] = record.Id,
                    ["message"] = "Your freeze request is waiting for approval."
                },
                cancellationToken);
            await notifications.CreateForAdminsAsync(
                NotificationEventKey.AdminFreezeLifecycleAction,
                nameof(AccountFreezeRecord),
                record.Id,
                record.PolicyVersionSnapshot.ToString(),
                new Dictionary<string, object?>
                {
                    ["message"] = $"Learner {user.DisplayName} requested a freeze."
                },
                cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);

        return await GetFreezeStatusAsync(userId, cancellationToken);
    }

    public async Task<object> ConfirmFreezeAsync(string userId, string freezeId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        await EnsureUserAsync(userId, cancellationToken);

        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == freezeId && x.UserId == userId, cancellationToken)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze request not found.");

        if (record.Status is FreezeStatus.Cancelled or FreezeStatus.Rejected or FreezeStatus.Completed or FreezeStatus.ForceEnded)
        {
            throw ApiException.Conflict("freeze_finalized", "This freeze request can no longer be confirmed.");
        }

        if (record.Status == FreezeStatus.PendingApproval)
        {
            throw ApiException.Conflict("freeze_requires_admin_approval", "This freeze request must be approved by an administrator before it can start.");
        }

        var now = DateTimeOffset.UtcNow;
        var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
        var startedNow = false;
        if (record.Status == FreezeStatus.Scheduled && record.ScheduledStartAt is not null && record.ScheduledStartAt <= now)
        {
            record.Status = FreezeStatus.Active;
            // The pause (and the saved remaining validity) is measured from the real start, not from the scheduled time.
            record.StartedAt = now;
            await AccountFreezeEntitlements.ConsumeSelfServiceAsync(db, record, now, cancellationToken);
            await pauser.PauseAsync(record, cancellationToken);
            startedNow = true;
        }

        record.UpdatedAt = now;

        if (record.Status is FreezeStatus.Active or FreezeStatus.Scheduled)
        {
            await QueueFreezeLifecycleJobsAsync(record, cancellationToken);
        }
        await RecordEventAsync(userId, "freeze_confirmed", new { freezeId = record.Id, status = record.Status }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (startedNow)
        {
            await pauser.NotifyStartedAsync(record, cancellationToken);
        }

        return await GetFreezeStatusAsync(userId, cancellationToken);
    }

    /// <summary>
    /// "Resume My Subscriptions": the candidate ends their own freeze at any time. Every paused entitlement gets exactly
    /// the validity it had when it was frozen. Pressing it twice, or racing the automatic resume, changes nothing the second
    /// time. A freeze set up by an administrator is ended by an administrator.
    /// </summary>
    public async Task<object> ResumeFreezeAsync(string userId, string freezeId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        await EnsureUserAsync(userId, cancellationToken);

        var owned = await db.AccountFreezeRecords.AsNoTracking()
            .Where(x => x.Id == freezeId && x.UserId == userId)
            .Select(x => new { x.Status, x.IsSelfService })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze not found.");

        if (owned.Status is FreezeStatus.Scheduled or FreezeStatus.PendingApproval)
        {
            return await CancelFreezeAsync(userId, freezeId, cancellationToken);
        }

        if (owned.Status == FreezeStatus.Active && !owned.IsSelfService)
        {
            throw ApiException.Forbidden("freeze_admin_managed", "This freeze was set up by our team. Please contact support to resume your subscriptions.");
        }

        if (owned.Status == FreezeStatus.Active)
        {
            var pauser = new AccountFreezePauser(db, TimeProvider.System, notifications);
            var result = await pauser.ResumeByIdAsync(
                freezeId,
                FreezeResumeKind.Learner,
                FreezeStatus.Completed,
                adminId: null,
                adminName: null,
                reason: null,
                cancellationToken);
            if (result.Changed)
            {
                await RecordEventAsync(userId, "freeze_resumed", new { freezeId, resumedAt = result.Record?.ActualResumeAt }, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        return await GetFreezeStatusAsync(userId, cancellationToken);
    }

    public async Task<object> CancelFreezeAsync(string userId, string freezeId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        await EnsureUserAsync(userId, cancellationToken);

        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == freezeId && x.UserId == userId, cancellationToken)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze request not found.");

        if (record.Status is FreezeStatus.Active)
        {
            throw ApiException.Conflict("freeze_active", "An active freeze cannot be cancelled; end it instead.");
        }

        if (record.Status is FreezeStatus.Cancelled or FreezeStatus.Rejected or FreezeStatus.Completed or FreezeStatus.ForceEnded)
        {
            return await GetFreezeStatusAsync(userId, cancellationToken);
        }

        record.Status = FreezeStatus.Cancelled;
        record.IsCurrent = false;
        record.CancellationReason = string.IsNullOrWhiteSpace(record.CancellationReason)
            ? "Cancelled by learner"
            : record.CancellationReason;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await ReleaseSelfServiceFreezeEntitlementAsync(record, null, null, "Cancelled by learner before activation", cancellationToken);

        await RecordEventAsync(userId, "freeze_cancelled", new { freezeId = record.Id }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await GetFreezeStatusAsync(userId, cancellationToken);
    }

    private async Task QueueFreezeLifecycleJobsAsync(AccountFreezeRecord record, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new Dictionary<string, object?>
        {
            ["freezeRecordId"] = record.Id,
            ["userId"] = record.UserId,
            ["status"] = record.Status.ToString(),
            ["scheduledStartAt"] = record.ScheduledStartAt,
            ["endedAt"] = record.EndedAt
        };

        if (record.Status == FreezeStatus.Scheduled && record.ScheduledStartAt is not null)
        {
            await UpsertFreezeJobAsync(
                JobType.FreezeStart,
                $"freeze-start:{record.Id}",
                record.ScheduledStartAt.Value,
                payload,
                cancellationToken);
        }

        if (record.EndedAt is not null)
        {
            await UpsertFreezeJobAsync(
                JobType.FreezeEnd,
                $"freeze-end:{record.Id}",
                record.EndedAt.Value,
                payload,
                cancellationToken);
        }
    }

    private async Task UpsertFreezeJobAsync(
        JobType type,
        string jobId,
        DateTimeOffset availableAt,
        IReadOnlyDictionary<string, object?> payload,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var job = await db.BackgroundJobs.FirstOrDefaultAsync(x => x.Id == jobId, cancellationToken);
        if (job is null)
        {
            db.BackgroundJobs.Add(new BackgroundJobItem
            {
                Id = jobId,
                Type = type,
                State = AsyncState.Queued,
                ResourceId = payload.TryGetValue("freezeRecordId", out var resourceId) ? resourceId?.ToString() : null,
                PayloadJson = JsonSupport.Serialize(payload),
                CreatedAt = now,
                AvailableAt = availableAt,
                LastTransitionAt = now,
                StatusReasonCode = "queued",
                StatusMessage = "Freeze lifecycle job queued.",
                Retryable = true,
                RetryCount = 0,
                RetryAfterMs = null
            });
            return;
        }

        job.Type = type;
        job.State = AsyncState.Queued;
        job.ResourceId = payload.TryGetValue("freezeRecordId", out var jobResourceId) ? jobResourceId?.ToString() : job.ResourceId;
        job.PayloadJson = JsonSupport.Serialize(payload);
        job.AvailableAt = availableAt;
        job.LastTransitionAt = now;
        job.StatusReasonCode = "queued";
        job.StatusMessage = "Freeze lifecycle job queued.";
        job.Retryable = true;
        job.RetryCount = 0;
        job.RetryAfterMs = null;
    }

    private async Task EnsureLearnerMutationAllowedAsync(string userId, CancellationToken cancellationToken)
    {
        var currentFreeze = await GetCurrentFreezeRecordForGateAsync(userId, cancellationToken);
        if (currentFreeze is null)
        {
            return;
        }

        // Evaluated against the live clock on every call, so a scheduled freeze starts on time
        // even when the record itself came from the short-lived cache.
        if (IsFreezeActiveForMutation(currentFreeze))
        {
            throw ApiException.Forbidden("account_frozen", "This learner account is frozen and read-only.");
        }
    }

    private sealed record FreezeGateEntry(AccountFreezeRecord? Record);

    // The write gate runs before ~40 learner mutations: its one query per write is served from
    // the short-lived per-user cache (owner-approved 2026-10-05). ONLY this gate reads through the
    // cache; the freeze request / confirm / cancel flows keep reading the record directly because
    // they make decisions and writes from it. A freeze change made through this process evicts the
    // entry immediately; a change made by another process shows within the TTL.
    private async Task<AccountFreezeRecord?> GetCurrentFreezeRecordForGateAsync(string userId, CancellationToken cancellationToken)
    {
        if (userStateCache is null || !userStateCache.IsEnabled)
        {
            return await GetCurrentFreezeRecordAsync(userId, cancellationToken);
        }

        var subject = UserStateCacheSubjects.Learner(userId);
        if (userStateCache.TryGet(UserStateCacheKinds.FreezeGate, subject, string.Empty, out FreezeGateEntry? cached)
            && cached is not null)
        {
            return cached.Record;
        }

        var readToken = userStateCache.BeginRead(subject);
        var record = await GetCurrentFreezeRecordAsync(userId, cancellationToken);
        userStateCache.Set(UserStateCacheKinds.FreezeGate, subject, string.Empty, new FreezeGateEntry(record), readToken, notAfter: null);
        return record;
    }

    private async Task<AccountFreezePolicy> GetCurrentFreezePolicyAsync(CancellationToken cancellationToken)
    {
        var policy = await db.AccountFreezePolicies.AsNoTracking()
            .OrderByDescending(x => x.Version)
            .FirstOrDefaultAsync(cancellationToken);

        return policy ?? new AccountFreezePolicy
        {
            Id = "global",
            IsEnabled = true,
            SelfServiceEnabled = true,
            ApprovalMode = FreezeApprovalMode.AutoApprove,
            MinDurationDays = 1,
            MaxDurationDays = 365,
            AllowScheduling = true,
            AccessMode = FreezeAccessMode.ReadOnly,
            EntitlementPauseMode = FreezeEntitlementPauseMode.InternalClock,
            RequireReason = true,
            RequireInternalNotes = false,
            AllowActivePaid = true,
            AllowGracePeriod = true,
            AllowTrial = false,
            AllowComplimentary = false,
            AllowCancelled = false,
            AllowExpired = false,
            AllowReviewOnly = false,
            AllowPastDue = true,
            AllowSuspended = false,
            PolicyNotes = "Default freeze policy",
            EligibilityReasonCodesJson = "[]",
            UpdatedAt = DateTimeOffset.UtcNow,
            Version = 1
        };
    }

    private Task<AccountFreezeRecord?> GetCurrentFreezeRecordAsync(string userId, CancellationToken cancellationToken)
        => db.Database.IsSqlite()
            ? GetCurrentFreezeRecordSqliteAsync(userId, cancellationToken)
            : db.AccountFreezeRecords.AsNoTracking()
                .Where(x => x.UserId == userId && x.IsCurrent)
                .OrderByDescending(x => x.RequestedAt)
                .FirstOrDefaultAsync(cancellationToken);

    private async Task<AccountFreezeRecord?> GetCurrentFreezeRecordSqliteAsync(string userId, CancellationToken cancellationToken)
    {
        var records = await db.AccountFreezeRecords.AsNoTracking()
            .Where(x => x.UserId == userId && x.IsCurrent)
            .ToListAsync(cancellationToken);

        return records
            .OrderByDescending(x => x.RequestedAt)
            .FirstOrDefault();
    }

    private Task<AccountFreezeEntitlement?> GetFreezeEntitlementAsync(string userId, CancellationToken cancellationToken)
        => db.AccountFreezeEntitlements.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    private async Task<FreezeEligibilityResult> BuildFreezeEligibilityAsync(
        string userId,
        AccountFreezePolicy policy,
        AccountFreezeRecord? currentFreeze,
        AccountFreezeEntitlement? entitlement,
        FreezeRequestRequest? request,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var maxDays = Math.Min(policy.MaxDurationDays, AccountFreezePauser.MaxFreezeDays);
        var reasonCodes = new List<string>();

        if (!policy.IsEnabled)
        {
            reasonCodes.Add("policy_disabled");
        }

        if (!policy.SelfServiceEnabled)
        {
            reasonCodes.Add("self_service_disabled");
        }

        if (currentFreeze is not null && IsOpenFreezeStatus(currentFreeze.Status))
        {
            reasonCodes.Add("current_freeze_exists");
        }

        // One self-service freeze per account, ever.
        if (await HasUsedSelfServiceFreezeAsync(userId, entitlement, cancellationToken))
        {
            reasonCodes.Add("self_service_entitlement_used");
        }

        if (request is not null)
        {
            var startAt = request.StartAt is { } requestedStart && requestedStart > now ? requestedStart : now;
            var endAt = request.EndAt ?? startAt.AddDays(maxDays);
            if (startAt > now && !policy.AllowScheduling)
            {
                reasonCodes.Add("scheduling_disabled");
            }

            if (endAt <= startAt)
            {
                reasonCodes.Add("date_range_invalid");
            }

            var durationDays = Math.Max(1, (int)Math.Ceiling((endAt - startAt).TotalDays));
            if (durationDays < policy.MinDurationDays || durationDays > maxDays)
            {
                reasonCodes.Add("duration_invalid");
            }
        }

        // What a freeze would pause right now. Access that has already ended, a package that never started and the
        // internal sign-in clock do not count: there must be real, paid, time-limited access with time left.
        var preview = await new AccountFreezePauser(db, TimeProvider.System).PreviewAsync(userId, cancellationToken);
        var hasQualifying = false;
        var excludedCodes = new List<string>();
        foreach (var item in preview)
        {
            if (item.Internal
                || item.Kind is PausedEntitlementKinds.CompanionAccess or PausedEntitlementKinds.CreditAccount)
            {
                continue;
            }

            if (item.Kind == PausedEntitlementKinds.Subscription)
            {
                if (string.Equals(item.PlanCode, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (item.Status == SubscriptionStatus.Trial && !policy.AllowTrial)
                {
                    excludedCodes.Add("trial_excluded");
                    continue;
                }

                if (item.Status is SubscriptionStatus.Active or SubscriptionStatus.FreezeRequested && !policy.AllowActivePaid)
                {
                    excludedCodes.Add("active_paid_excluded");
                    continue;
                }

                if (item.PlanCode is { } planCode
                    && planCode.Contains("complimentary", StringComparison.OrdinalIgnoreCase)
                    && !policy.AllowComplimentary)
                {
                    excludedCodes.Add("complimentary_excluded");
                    continue;
                }
            }

            hasQualifying = true;
        }

        if (!hasQualifying)
        {
            if (excludedCodes.Count > 0)
            {
                reasonCodes.AddRange(excludedCodes.Distinct());
            }
            else
            {
                reasonCodes.Add("no_active_access");
            }
        }

        var eligible = reasonCodes.Count == 0;
        return new FreezeEligibilityResult(
            eligible,
            eligible,
            policy.AllowScheduling,
            maxDays,
            policy.MinDurationDays,
            hasQualifying ? "active" : "none",
            reasonCodes,
            policy.Version);
    }

    private static object MapFreezePolicy(AccountFreezePolicy policy) => new
    {
        policy.Id,
        policy.IsEnabled,
        policy.SelfServiceEnabled,
        approvalMode = policy.ApprovalMode.ToString(),
        policy.MinDurationDays,
        policy.MaxDurationDays,
        policy.AllowScheduling,
        accessMode = policy.AccessMode.ToString(),
        entitlementPauseMode = policy.EntitlementPauseMode.ToString(),
        policy.RequireReason,
        policy.RequireInternalNotes,
        policy.AllowActivePaid,
        policy.AllowGracePeriod,
        policy.AllowTrial,
        policy.AllowComplimentary,
        policy.AllowCancelled,
        policy.AllowExpired,
        policy.AllowReviewOnly,
        policy.AllowPastDue,
        policy.AllowSuspended,
        policy.PolicyNotes,
        policy.EligibilityReasonCodesJson,
        policy.UpdatedAt,
        policy.Version
    };

    private static object MapFreezeRecord(AccountFreezeRecord record) => AccountFreezeEntitlements.MapRecord(record);

    private sealed record FreezeEligibilityResult(
        bool Eligible,
        bool CanRequest,
        bool CanSchedule,
        int MaxDurationDays,
        int MinDurationDays,
        string SubscriptionState,
        IReadOnlyCollection<string> ReasonCodes,
        int PolicyVersion);

    private static bool IsOpenFreezeStatus(FreezeStatus status)
        => status is FreezeStatus.Active or FreezeStatus.PendingApproval or FreezeStatus.Scheduled;

    private static bool IsFreezeActiveForMutation(AccountFreezeRecord record)
        => record.Status == FreezeStatus.Active
            || (record.Status == FreezeStatus.Scheduled
                && record.ScheduledStartAt is not null
                && record.ScheduledStartAt <= DateTimeOffset.UtcNow);

    private async Task ReleaseSelfServiceFreezeEntitlementAsync(AccountFreezeRecord record, string? adminId, string? adminName, string reason, CancellationToken cancellationToken)
    {
        if (!record.IsSelfService || record.EntitlementConsumed)
        {
            return;
        }

        var entitlement = await db.AccountFreezeEntitlements.FirstOrDefaultAsync(x => x.UserId == record.UserId, cancellationToken);
        if (entitlement is null || entitlement.FreezeRecordId != record.Id)
        {
            return;
        }

        entitlement.ResetAt = DateTimeOffset.UtcNow;
        entitlement.ResetByAdminId = adminId;
        entitlement.ResetByAdminName = adminName;
        entitlement.ResetReason = reason;
        entitlement.ConsumedAt = null;
        record.EntitlementConsumed = false;
    }
}
