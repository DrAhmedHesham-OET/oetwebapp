using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public partial class AdminService
{
    public async Task<object> GetFreezeOverviewAsync(CancellationToken ct)
    {
        var policy = await GetCurrentFreezePolicyAsync(ct);
        var activeCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.Active, ct);
        var pendingCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.PendingApproval, ct);
        var scheduledCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.Scheduled, ct);
        var cancelledCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.Cancelled, ct);
        var rejectedCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.Rejected, ct);
        var endedCount = await db.AccountFreezeRecords.CountAsync(x => x.Status == FreezeStatus.Completed || x.Status == FreezeStatus.ForceEnded, ct);
        var records = await db.AccountFreezeRecords.AsNoTracking()
            .OrderByDescending(x => x.RequestedAt)
            .Take(100)
            .ToListAsync(ct);

        return new
        {
            generatedAt = timeProvider.GetUtcNow(),
            policy = MapFreezePolicy(policy),
            counts = new
            {
                active = activeCount,
                pending = pendingCount,
                scheduled = scheduledCount,
                cancelled = cancelledCount,
                rejected = rejectedCount,
                ended = endedCount
            },
            records = records.Select(AccountFreezeEntitlements.MapRecord).ToList()
        };
    }

    public async Task<object> UpdateFreezePolicyAsync(string adminId, string adminName, FreezePolicyRequest request, CancellationToken ct)
    {
        var currentPolicy = await GetCurrentFreezePolicyAsync(ct);
        var trackedPolicy = await db.AccountFreezePolicies.FirstOrDefaultAsync(x => x.Id == currentPolicy.Id, ct);
        var now = timeProvider.GetUtcNow();

        if (!Enum.TryParse<FreezeApprovalMode>(request.ApprovalMode, true, out var approvalMode))
        {
            throw ApiException.Validation("freeze_policy_invalid", "Unsupported freeze approval mode.");
        }

        if (!Enum.TryParse<FreezeAccessMode>(request.AccessMode, true, out var accessMode))
        {
            throw ApiException.Validation("freeze_policy_invalid", "Unsupported freeze access mode.");
        }

        if (!Enum.TryParse<FreezeEntitlementPauseMode>(request.EntitlementPauseMode, true, out var entitlementPauseMode))
        {
            throw ApiException.Validation("freeze_policy_invalid", "Unsupported freeze entitlement pause mode.");
        }

        if (request.MinDurationDays <= 0 || request.MaxDurationDays < request.MinDurationDays || request.MaxDurationDays > 365)
        {
            throw ApiException.Validation("freeze_policy_invalid", "Freeze duration limits must stay within 1 to 365 days.");
        }

        var nextPolicy = trackedPolicy ?? new AccountFreezePolicy { Id = currentPolicy.Id };
        nextPolicy.IsEnabled = request.IsEnabled;
        nextPolicy.SelfServiceEnabled = request.SelfServiceEnabled;
        nextPolicy.ApprovalMode = approvalMode;
        nextPolicy.MinDurationDays = request.MinDurationDays;
        nextPolicy.MaxDurationDays = request.MaxDurationDays;
        nextPolicy.AllowScheduling = request.AllowScheduling;
        nextPolicy.AccessMode = accessMode;
        nextPolicy.EntitlementPauseMode = entitlementPauseMode;
        nextPolicy.RequireReason = request.RequireReason;
        nextPolicy.RequireInternalNotes = request.RequireInternalNotes;
        nextPolicy.AllowActivePaid = request.AllowActivePaid;
        nextPolicy.AllowGracePeriod = request.AllowGracePeriod;
        nextPolicy.AllowTrial = request.AllowTrial;
        nextPolicy.AllowComplimentary = request.AllowComplimentary;
        nextPolicy.AllowCancelled = request.AllowCancelled;
        nextPolicy.AllowExpired = request.AllowExpired;
        nextPolicy.AllowReviewOnly = request.AllowReviewOnly;
        nextPolicy.AllowPastDue = request.AllowPastDue;
        nextPolicy.AllowSuspended = request.AllowSuspended;
        nextPolicy.PolicyNotes = request.PolicyNotes ?? string.Empty;
        nextPolicy.EligibilityReasonCodesJson = NormalizeEligibilityReasonCodesJson(request.EligibilityReasonCodesJson);
        nextPolicy.UpdatedByAdminId = adminId;
        nextPolicy.UpdatedByAdminName = adminName;
        nextPolicy.UpdatedAt = now;
        nextPolicy.Version = currentPolicy.Version + 1;

        if (trackedPolicy is null)
        {
            db.AccountFreezePolicies.Add(nextPolicy);
        }
        else
        {
            db.AccountFreezePolicies.Update(nextPolicy);
        }
        await db.SaveChangesAsync(ct);

        await LogAuditAsync(
            adminId,
            adminName,
            "Updated Freeze Policy",
            nameof(AccountFreezePolicy),
            nextPolicy.Id,
            $"Freeze policy updated to version {nextPolicy.Version}.",
            ct);

        await NotifyAdminsAsync(
            NotificationEventKey.AdminFreezePolicyChanged,
            nameof(AccountFreezePolicy),
            nextPolicy.Id,
            nextPolicy.Version.ToString(),
            $"Freeze policy updated to version {nextPolicy.Version}.",
            ct);

        return await GetFreezeOverviewAsync(ct);
    }

    public async Task<object> CreateManualFreezeAsync(string adminId, string adminName, FreezeManualCreateRequest request, CancellationToken ct)
    {
        var target = await ResolveUserTargetAsync(request.UserId, ct);
        var policy = await GetCurrentFreezePolicyAsync(ct);
        EnsureInternalNotesPolicy(policy, request.InternalNotes);
        var currentFreeze = await db.AccountFreezeRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == request.UserId && x.IsCurrent, ct);

        if (currentFreeze is not null && currentFreeze.Status is FreezeStatus.Active or FreezeStatus.PendingApproval or FreezeStatus.Scheduled)
        {
            throw ApiException.Conflict("freeze_exists", "This learner already has a current freeze record.");
        }

        var startAt = request.StartAt ?? timeProvider.GetUtcNow();
        if (request.StartAt is not null && startAt > timeProvider.GetUtcNow() && !policy.AllowScheduling && !request.OverrideEligibility.GetValueOrDefault())
        {
            throw ApiException.Validation("freeze_scheduling_disabled", "Future-dated freezes are not enabled under the current policy.");
        }

        var endAt = request.EndAt ?? startAt.AddDays(policy.MinDurationDays);
        if (endAt <= startAt)
        {
            throw ApiException.Validation("freeze_date_range_invalid", "Freeze end time must be after the start time.");
        }

        var durationDays = Math.Max(1, (int)Math.Ceiling((endAt - startAt).TotalDays));
        if (durationDays < policy.MinDurationDays || durationDays > policy.MaxDurationDays || durationDays > 365)
        {
            throw ApiException.Validation("freeze_duration_invalid", $"Freeze duration must be between {policy.MinDurationDays} and {Math.Min(policy.MaxDurationDays, 365)} days.");
        }

        var eligibility = await BuildFreezeEligibilityAsync(
            request.UserId,
            policy,
            currentFreeze,
            new FreezeRequestRequest(startAt, endAt, request.Reason, request.PauseEntitlementClock),
            ct);

        if (!request.OverrideEligibility.GetValueOrDefault() && !eligibility.Eligible)
        {
            throw ApiException.Forbidden("freeze_ineligible", "This learner is not eligible for a freeze under the current policy.");
        }

        var now = timeProvider.GetUtcNow();
        var status = startAt > now ? FreezeStatus.Scheduled : FreezeStatus.Active;
        var record = new AccountFreezeRecord
        {
            Id = $"FRZ-{Guid.NewGuid():N}",
            UserId = request.UserId,
            RequestedByAdminId = adminId,
            RequestedByAdminName = adminName,
            ApprovedByAdminId = adminId,
            ApprovedByAdminName = adminName,
            Status = status,
            IsCurrent = true,
            IsSelfService = false,
            EntitlementConsumed = false,
            EntitlementReset = request.PauseEntitlementClock ?? (policy.EntitlementPauseMode == FreezeEntitlementPauseMode.InternalClock),
            IsOverride = request.OverrideEligibility.GetValueOrDefault(),
            RequestedAt = now,
            ScheduledStartAt = startAt,
            StartedAt = status == FreezeStatus.Active ? now : null,
            // EndedAt is overwritten by the actual end; AutoResumeAt keeps the schedule for the audit trail.
            EndedAt = endAt,
            AutoResumeAt = endAt,
            DurationDays = durationDays,
            Reason = request.Reason?.Trim() ?? string.Empty,
            InternalNotes = request.InternalNotes?.Trim(),
            PolicySnapshotJson = JsonSupport.Serialize(MapFreezePolicy(policy)),
            PolicyVersionSnapshot = policy.Version,
            EligibilitySnapshotJson = JsonSupport.Serialize(eligibility),
            UpdatedAt = now
        };

        db.AccountFreezeRecords.Add(record);
        await QueueFreezeLifecycleJobsAsync(record, ct);
        // An admin freeze really pauses every time-limited entitlement too (same engine as the candidate's own freeze).
        var pauser = new AccountFreezePauser(db, timeProvider, notifications);
        if (status == FreezeStatus.Active)
        {
            await pauser.PauseAsync(record, ct);
        }

        await db.SaveChangesAsync(ct);

        await LogAuditAsync(
            adminId,
            adminName,
            "Created Freeze",
            nameof(AccountFreezeRecord),
            record.Id,
            $"Created freeze for {target.Name} ({request.UserId}).",
            ct);

        if (status == FreezeStatus.Active)
        {
            await pauser.NotifyStartedAsync(record, ct);
        }
        else
        {
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerFreezeApproved,
                request.UserId,
                nameof(AccountFreezeRecord),
                record.Id,
                record.PolicyVersionSnapshot.ToString(),
                new Dictionary<string, object?>
                {
                    ["freezeId"] = record.Id,
                    ["message"] = "Your freeze has been approved."
                },
                ct);
        }

        await notifications.CreateForAdminsAsync(
            NotificationEventKey.AdminFreezeLifecycleAction,
            nameof(AccountFreezeRecord),
            record.Id,
            record.PolicyVersionSnapshot.ToString(),
            new Dictionary<string, object?>
            {
                ["message"] = $"Admin freeze created for {target.Name}.",
                ["userId"] = target.Id
            },
            ct);

        return await GetFreezeOverviewAsync(ct);
    }

    public async Task<object> ApproveFreezeAsync(string adminId, string adminName, string freezeId, FreezeActionRequest request, CancellationToken ct)
    {
        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == freezeId, ct)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze record not found.");

        if (record.Status is not FreezeStatus.PendingApproval)
        {
            throw ApiException.Conflict("freeze_not_pending", "Only pending freeze requests can be approved.");
        }

        var policy = await GetCurrentFreezePolicyAsync(ct);
        EnsureInternalNotesPolicy(policy, request.InternalNotes);
        var now = timeProvider.GetUtcNow();
        record.ApprovedByAdminId = adminId;
        record.ApprovedByAdminName = adminName;
        record.Status = record.ScheduledStartAt is not null && record.ScheduledStartAt > now
            ? FreezeStatus.Scheduled
            : FreezeStatus.Active;
        record.StartedAt ??= record.Status == FreezeStatus.Active ? now : null;
        record.IsCurrent = true;
        record.UpdatedAt = now;
        if (!string.IsNullOrWhiteSpace(request.InternalNotes))
        {
            record.InternalNotes = request.InternalNotes.Trim();
        }
        var approvePauser = new AccountFreezePauser(db, timeProvider, notifications);
        if (record.Status == FreezeStatus.Active)
        {
            await AccountFreezeEntitlements.ConsumeSelfServiceAsync(db, record, now, ct);
            // The chosen length runs from the moment the freeze really starts (approval), not from the request.
            record.StartedAt = now;
            record.AutoResumeAt = now.AddDays(Math.Min(Math.Max(1, record.DurationDays), AccountFreezePauser.MaxFreezeDays));
            record.EndedAt = record.AutoResumeAt;
            await approvePauser.PauseAsync(record, ct);
        }

        await QueueFreezeLifecycleJobsAsync(record, ct);
        await db.SaveChangesAsync(ct);

        await LogAuditAsync(adminId, adminName, "Approved Freeze", nameof(AccountFreezeRecord), record.Id, $"Approved freeze for user {record.UserId}.", ct);

        if (record.Status == FreezeStatus.Active)
        {
            await approvePauser.NotifyStartedAsync(record, ct);
        }
        else
        {
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerFreezeApproved,
                record.UserId,
                nameof(AccountFreezeRecord),
                record.Id,
                record.PolicyVersionSnapshot.ToString(),
                new Dictionary<string, object?>
                {
                    ["freezeId"] = record.Id,
                    ["message"] = "Your freeze has been approved."
                },
                ct);
        }

        await notifications.CreateForAdminsAsync(
            NotificationEventKey.AdminFreezeLifecycleAction,
            nameof(AccountFreezeRecord),
            record.Id,
            record.PolicyVersionSnapshot.ToString(),
            new Dictionary<string, object?>
            {
                ["message"] = $"Freeze approved for user {record.UserId}.",
                ["userId"] = record.UserId
            },
            ct);

        return await GetFreezeOverviewAsync(ct);
    }

    public async Task<object> RejectFreezeAsync(string adminId, string adminName, string freezeId, FreezeActionRequest request, CancellationToken ct)
    {
        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == freezeId, ct)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze record not found.");

        if (record.Status is not FreezeStatus.PendingApproval)
        {
            throw ApiException.Conflict("freeze_not_pending", "Only pending freeze requests can be rejected.");
        }

        var policy = await GetCurrentFreezePolicyAsync(ct);
        EnsureInternalNotesPolicy(policy, request.InternalNotes);
        record.RejectedByAdminId = adminId;
        record.RejectedByAdminName = adminName;
        record.RejectionReason = request.Reason?.Trim();
        record.Status = FreezeStatus.Rejected;
        record.IsCurrent = false;
        record.UpdatedAt = timeProvider.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(request.InternalNotes))
        {
            record.InternalNotes = request.InternalNotes.Trim();
        }
        await ReleaseSelfServiceFreezeEntitlementAsync(record, adminId, adminName, "Rejected by administrator before activation", ct);

        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Rejected Freeze", nameof(AccountFreezeRecord), record.Id, $"Rejected freeze for user {record.UserId}.", ct);

        await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerFreezeRejected,
            record.UserId,
            nameof(AccountFreezeRecord),
            record.Id,
            record.PolicyVersionSnapshot.ToString(),
            new Dictionary<string, object?>
            {
                ["freezeId"] = record.Id,
                ["message"] = "Your freeze request was rejected."
            },
            ct);

        await notifications.CreateForAdminsAsync(
            NotificationEventKey.AdminFreezeLifecycleAction,
            nameof(AccountFreezeRecord),
            record.Id,
            record.PolicyVersionSnapshot.ToString(),
            new Dictionary<string, object?>
            {
                ["message"] = $"Freeze rejected for user {record.UserId}.",
                ["userId"] = record.UserId
            },
            ct);

        return await GetFreezeOverviewAsync(ct);
    }

    public async Task<object> EndFreezeAsync(string adminId, string adminName, string freezeId, FreezeActionRequest request, CancellationToken ct)
    {
        return await EndFreezeCoreAsync(adminId, adminName, freezeId, request, FreezeStatus.Completed, ct);
    }

    public async Task<object> ForceEndFreezeAsync(string adminId, string adminName, string freezeId, FreezeActionRequest request, CancellationToken ct)
    {
        return await EndFreezeCoreAsync(adminId, adminName, freezeId, request, FreezeStatus.ForceEnded, ct);
    }

    private async Task<object> EndFreezeCoreAsync(string adminId, string adminName, string freezeId, FreezeActionRequest request, FreezeStatus finalStatus, CancellationToken ct)
    {
        var record = await db.AccountFreezeRecords.FirstOrDefaultAsync(x => x.Id == freezeId, ct)
            ?? throw ApiException.NotFound("freeze_not_found", "Freeze record not found.");

        if (record.Status is FreezeStatus.Cancelled or FreezeStatus.Rejected or FreezeStatus.Completed or FreezeStatus.ForceEnded)
        {
            return await GetFreezeOverviewAsync(ct);
        }

        var policy = await GetCurrentFreezePolicyAsync(ct);
        EnsureInternalNotesPolicy(policy, request.InternalNotes);
        var wasActive = record.Status == FreezeStatus.Active;
        if (!string.IsNullOrWhiteSpace(request.InternalNotes))
        {
            record.InternalNotes = request.InternalNotes.Trim();
        }
        await ReleaseSelfServiceFreezeEntitlementAsync(record, adminId, adminName, "Ended by administrator before activation", ct);

        // Ending a running freeze restores every paused entitlement to "now + its saved remaining validity" in one
        // transaction (the same engine as the candidate's own Resume), and keeps the originally scheduled automatic
        // resume on the record. A second end click or a racing automatic resume is a no-op.
        var pauser = new AccountFreezePauser(db, timeProvider, notifications);
        var result = await pauser.ResumeByIdAsync(
            record.Id,
            FreezeResumeKind.Admin,
            finalStatus,
            adminId,
            adminName,
            request.Reason?.Trim(),
            ct);
        if (!result.Changed)
        {
            return await GetFreezeOverviewAsync(ct);
        }

        await LogAuditAsync(adminId, adminName, finalStatus == FreezeStatus.ForceEnded ? "Force End Freeze" : "End Freeze", nameof(AccountFreezeRecord), record.Id, $"Ended freeze for user {record.UserId}.", ct);

        if (!wasActive)
        {
            // A freeze that never started: the candidate is simply told the request was closed.
            await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerFreezeEnded,
                record.UserId,
                nameof(AccountFreezeRecord),
                record.Id,
                "closed",
                new Dictionary<string, object?>
                {
                    ["freezeId"] = record.Id,
                    ["message"] = "Your freeze request was closed by our team. Your subscriptions were not changed."
                },
                ct);
        }

        await notifications.CreateForAdminsAsync(
            NotificationEventKey.AdminFreezeLifecycleAction,
            nameof(AccountFreezeRecord),
            record.Id,
            record.PolicyVersionSnapshot.ToString(),
            new Dictionary<string, object?>
            {
                ["message"] = finalStatus == FreezeStatus.ForceEnded
                    ? $"Freeze force-ended for user {record.UserId}."
                    : $"Freeze ended for user {record.UserId}.",
                ["userId"] = record.UserId
            },
            ct);

        return await GetFreezeOverviewAsync(ct);
    }

    /// <summary>
    /// "Export freeze &amp; entitlement audit (CSV)": one row per freeze per paused entitlement (a freeze that paused nothing
    /// still gets one row). Owner handover 2 Nov 2026, Part D: user, freeze id, who started it, start, scheduled automatic
    /// resume, actual resume, what was paused, the exact validity left at the freeze and the expiry it was restored to.
    /// </summary>
    public async Task<string> ExportFreezeAuditCsvAsync(CancellationToken ct)
    {
        var records = db.Database.IsSqlite()
            ? (await db.AccountFreezeRecords.AsNoTracking().ToListAsync(ct)).OrderByDescending(x => x.RequestedAt).Take(5000).ToList()
            : await db.AccountFreezeRecords.AsNoTracking().OrderByDescending(x => x.RequestedAt).Take(5000).ToListAsync(ct);

        var userIds = records.Select(x => x.UserId).Distinct().ToList();
        var users = new Dictionary<string, (string Name, string Email)>();
        if (userIds.Count > 0)
        {
            var people = await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName, u.Email })
                .ToListAsync(ct);
            foreach (var person in people)
            {
                users[person.Id] = (person.DisplayName ?? string.Empty, person.Email ?? string.Empty);
            }
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine(string.Join(",", new[]
        {
            "freeze_id", "user_id", "candidate_name", "candidate_email", "started_by", "freeze_status",
            "freeze_started_at_utc", "scheduled_auto_resume_utc", "actual_resume_utc", "resume_type",
            "entitlement_type", "entitlement", "entitlement_state",
            "remaining_at_freeze_days", "remaining_at_freeze_seconds",
            "expiry_before_freeze_utc", "restored_expiry_utc", "added_during_freeze", "note"
        }));

        static string Iso(DateTimeOffset? value)
            => value is { } v ? v.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

        // Spreadsheet-safe: quote every field and defuse a leading formula character.
        static string Cell(string? value)
        {
            var text = value ?? string.Empty;
            if (text.Length > 0 && (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
            {
                text = "'" + text;
            }

            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        foreach (var record in records)
        {
            users.TryGetValue(record.UserId, out var candidate);
            var startedBy = record.IsSelfService
                ? "Candidate"
                : $"Administrator {record.RequestedByAdminName ?? record.RequestedByAdminId ?? string.Empty}".Trim();
            var resumeType = record.ActualResumeAt is null
                ? string.Empty
                : !string.IsNullOrWhiteSpace(record.EndedByAdminId)
                    ? "Administrator"
                    : (record.EndReason ?? string.Empty).StartsWith("Automatic", StringComparison.OrdinalIgnoreCase)
                        ? "Automatic"
                        : "Candidate";
            var scheduled = record.AutoResumeAt ?? (record.ActualResumeAt is null ? record.EndedAt : null);
            var items = AccountFreezePauser.ReadSnapshot(record.PausedEntitlementsJson);

            string[] Head() => new[]
            {
                record.Id, record.UserId, candidate.Name ?? string.Empty, candidate.Email ?? string.Empty, startedBy,
                record.Status.ToString(), Iso(record.StartedAt), Iso(scheduled), Iso(record.ActualResumeAt), resumeType
            };

            if (items.Count == 0)
            {
                builder.AppendLine(string.Join(",", Head().Concat(new[]
                {
                    string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                    string.Empty, string.Empty, "Nothing was paused"
                }).Select(Cell)));
                continue;
            }

            foreach (var item in items)
            {
                builder.AppendLine(string.Join(",", Head().Concat(new[]
                {
                    item.Kind,
                    item.Label,
                    item.State,
                    item.Unlimited ? "no expiry" : Math.Round(TimeSpan.FromTicks(item.RemainingTicks).TotalDays, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                    item.Unlimited ? string.Empty : item.RemainingSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Iso(item.PreviousExpiresAt),
                    Iso(item.RestoredExpiresAt),
                    item.AddedDuringFreeze ? "yes" : "no",
                    item.SkipReason ?? string.Empty
                }).Select(Cell)));
            }
        }

        return builder.ToString();
    }

    private async Task QueueFreezeLifecycleJobsAsync(AccountFreezeRecord record, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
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
            await UpsertFreezeJobAsync(JobType.FreezeStart, $"freeze-start:{record.Id}", record.ScheduledStartAt.Value, payload, ct);
        }

        if (record.EndedAt is not null)
        {
            await UpsertFreezeJobAsync(JobType.FreezeEnd, $"freeze-end:{record.Id}", record.EndedAt.Value, payload, ct);
        }
    }

    private async Task UpsertFreezeJobAsync(JobType type, string jobId, DateTimeOffset availableAt, IReadOnlyDictionary<string, object?> payload, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var job = await db.BackgroundJobs.FirstOrDefaultAsync(x => x.Id == jobId, ct);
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
        }
        else
        {
            job.Type = type;
            job.State = AsyncState.Queued;
            job.ResourceId = payload.TryGetValue("freezeRecordId", out var resourceId) ? resourceId?.ToString() : job.ResourceId;
            job.PayloadJson = JsonSupport.Serialize(payload);
            job.AvailableAt = availableAt;
            job.LastTransitionAt = now;
            job.StatusReasonCode = "queued";
            job.StatusMessage = "Freeze lifecycle job queued.";
            job.Retryable = true;
            job.RetryCount = 0;
            job.RetryAfterMs = null;
        }

    }

    private async Task<AccountFreezePolicy> GetCurrentFreezePolicyAsync(CancellationToken ct)
    {
        var policy = await db.AccountFreezePolicies.AsNoTracking()
            .OrderByDescending(x => x.Version)
            .FirstOrDefaultAsync(ct);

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
            UpdatedAt = timeProvider.GetUtcNow(),
            Version = 1
        };
    }

    private async Task<FreezeEligibilityResult> BuildFreezeEligibilityAsync(
        string userId,
        AccountFreezePolicy policy,
        AccountFreezeRecord? currentFreeze,
        FreezeRequestRequest? request,
        CancellationToken ct)
    {
        var subscription = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (subscription is null)
        {
            return new FreezeEligibilityResult(
                false,
                policy.AllowScheduling,
                policy.MaxDurationDays,
                policy.MinDurationDays,
                "unknown",
                ["subscription_missing"],
                policy.Version);
        }

        var currentPlan = await db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(x => x.Code == subscription.PlanId, ct);
        var reasonCodes = new List<string>();
        var now = timeProvider.GetUtcNow();

        if (!policy.IsEnabled)
        {
            reasonCodes.Add("policy_disabled");
        }

        if (currentFreeze is not null && currentFreeze.Status is FreezeStatus.Active or FreezeStatus.PendingApproval or FreezeStatus.Scheduled)
        {
            reasonCodes.Add("current_freeze_exists");
        }

        if (request is not null && policy.RequireReason && string.IsNullOrWhiteSpace(request.Reason))
        {
            reasonCodes.Add("reason_required");
        }

        if (request is not null)
        {
            var startAt = request.StartAt ?? now;
            var endAt = request.EndAt ?? startAt.AddDays(policy.MinDurationDays);
            if (request.StartAt is not null && startAt > now && !policy.AllowScheduling)
            {
                reasonCodes.Add("scheduling_disabled");
            }

            if (endAt <= startAt)
            {
                reasonCodes.Add("date_range_invalid");
            }

            var durationDays = Math.Max(1, (int)Math.Ceiling((endAt - startAt).TotalDays));
            if (durationDays < policy.MinDurationDays || durationDays > policy.MaxDurationDays || durationDays > 365)
            {
                reasonCodes.Add("duration_invalid");
            }
        }

        if (subscription.Status == SubscriptionStatus.Active && !policy.AllowActivePaid)
        {
            reasonCodes.Add("active_paid_excluded");
        }
        else if (subscription.Status == SubscriptionStatus.PastDue && !policy.AllowPastDue && !policy.AllowGracePeriod)
        {
            reasonCodes.Add("past_due_excluded");
        }
        else if (subscription.Status == SubscriptionStatus.Trial && !policy.AllowTrial)
        {
            reasonCodes.Add("trial_excluded");
        }
        else if (subscription.Status == SubscriptionStatus.Cancelled && !policy.AllowCancelled)
        {
            reasonCodes.Add("cancelled_excluded");
        }
        else if (subscription.Status == SubscriptionStatus.Expired && !policy.AllowExpired)
        {
            reasonCodes.Add("expired_excluded");
        }
        else if (subscription.Status == SubscriptionStatus.Suspended && !policy.AllowSuspended)
        {
            reasonCodes.Add("suspended_excluded");
        }

        if (!string.IsNullOrWhiteSpace(currentPlan?.Code) && currentPlan.Code.Contains("complimentary", StringComparison.OrdinalIgnoreCase) && !policy.AllowComplimentary)
        {
            reasonCodes.Add("complimentary_excluded");
        }

        return new FreezeEligibilityResult(
            reasonCodes.Count == 0,
            policy.AllowScheduling,
            policy.MaxDurationDays,
            policy.MinDurationDays,
            subscription.Status.ToString().ToLowerInvariant(),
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
        policy.UpdatedByAdminId,
        policy.UpdatedByAdminName,
        policy.UpdatedAt,
        policy.Version
    };

    private sealed record FreezeEligibilityResult(
        bool Eligible,
        bool CanSchedule,
        int MaxDurationDays,
        int MinDurationDays,
        string SubscriptionState,
        IReadOnlyCollection<string> ReasonCodes,
        int PolicyVersion);

    private static string NormalizeEligibilityReasonCodesJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "[]";
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
            {
                throw ApiException.Validation("freeze_policy_invalid", "Eligibility reason codes must be a JSON array of strings.");
            }

            return document.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            throw ApiException.Validation("freeze_policy_invalid", "Eligibility reason codes must be valid JSON.");
        }
    }

    private static void EnsureInternalNotesPolicy(AccountFreezePolicy policy, string? internalNotes)
    {
        if (policy.RequireInternalNotes && string.IsNullOrWhiteSpace(internalNotes))
        {
            throw ApiException.Validation("freeze_internal_notes_required", "Internal notes are required for admin freeze actions under the current policy.");
        }
    }

    private async Task ReleaseSelfServiceFreezeEntitlementAsync(AccountFreezeRecord record, string? adminId, string? adminName, string reason, CancellationToken ct)
    {
        if (!record.IsSelfService || record.EntitlementConsumed)
        {
            return;
        }

        var entitlement = await db.AccountFreezeEntitlements.FirstOrDefaultAsync(x => x.UserId == record.UserId, ct);
        if (entitlement is null || entitlement.FreezeRecordId != record.Id)
        {
            return;
        }

        entitlement.ResetAt = timeProvider.GetUtcNow();
        entitlement.ResetByAdminId = adminId;
        entitlement.ResetByAdminName = adminName;
        entitlement.ResetReason = reason;
        entitlement.ConsumedAt = null;
        record.EntitlementConsumed = false;
    }
}
