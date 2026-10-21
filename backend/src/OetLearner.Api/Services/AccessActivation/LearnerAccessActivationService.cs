using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// One row of "My Active Courses &amp; Packages". The Admin-designated Primary is the first item and carries its own
/// genuine details (<see cref="Features"/>, <see cref="RemainingDays"/>); a Primary that is not usable right now is still
/// listed, with its honest <see cref="Status"/> (never a false "active"). No price or money field exists on purpose.
/// </summary>
public sealed record LearnerActiveAccessItem(
    string Id,
    string Kind,
    string Name,
    string Category,
    string CategoryLabel,
    string Status,
    bool IsPrimary,
    DateTimeOffset? StartsAt,
    DateTimeOffset? ExpiresAt,
    string ActionLabel,
    string ActionPath,
    bool CreditsInLedger,
    string StatusLabel = "Active",
    int? RemainingDays = null,
    IReadOnlyList<string>? Features = null,
    bool IncludesCompanion = false);

/// <summary><see cref="Count"/> is the number of items the learner can use right now; <see cref="Items"/> may also hold an unusable Primary.</summary>
public sealed record LearnerActiveAccessResponse(int Count, IReadOnlyList<LearnerActiveAccessItem> Items, string? PrimaryId = null);

/// <summary>One unacknowledged "Your access is now active" confirmation for the dashboard.</summary>
public sealed record LearnerAccessConfirmationItem(
    string Id,
    string ProductName,
    string Category,
    string Label,
    string ActionLabel,
    string ActionPath,
    DateTimeOffset ActivatedAt,
    IReadOnlyList<string> Changes);

public sealed record LearnerAccessConfirmationResponse(IReadOnlyList<LearnerAccessConfirmationItem> Items);

/// <summary>Admin monitoring row: event, recipient (masked), item, timestamps, delivery status and error.</summary>
public sealed record AccessActivationLedgerRow(
    string Id,
    string UserId,
    string RecipientMasked,
    string Kind,
    string Item,
    string Category,
    string Label,
    string Trigger,
    string Status,
    string? StatusReason,
    int Attempts,
    DateTimeOffset RecordedAt,
    DateTimeOffset EffectiveAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? AcknowledgedAt,
    string? EmailEventId,
    string? EmailState,
    string? EmailStatus,
    string? EmailError,
    DateTimeOffset? EmailAttemptedAt,
    string TemplateId,
    AccessEmailDelivery? EmailDelivery = null);

/// <summary>One real delivery attempt of the access e-mail, newest last: what the provider and the policy actually did.</summary>
public sealed record AccessEmailAttempt(
    string Status,
    DateTimeOffset AttemptedAt,
    DateTimeOffset? CompletedAt,
    string? ErrorCode,
    string? Error,
    string? ProviderMessageId);

/// <summary>
/// Where the access e-mail honestly stands. Stage is one of held | queued | suppressed | failed | accepted | delivered |
/// bounced | skipped | none. "Sent" is never claimed because an e-mail event was created: it needs a provider acceptance,
/// and "delivered" needs the provider's own delivery event.
/// </summary>
public sealed record AccessEmailDelivery(
    string Stage,
    string Label,
    DateTimeOffset? QueuedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? DeliveredAt,
    string? ProviderMessageId,
    string? Error,
    int AttemptCount,
    IReadOnlyList<AccessEmailAttempt> History);

public sealed record AccessActivationLedgerResponse(int Total, IReadOnlyList<AccessActivationLedgerRow> Items);

/// <summary>
/// Delivers the candidate "your access is ready" confirmation after the entitlement change has committed. The worker
/// calls <see cref="DeliverDueAsync"/>; it never runs inside the grant's transaction, so an e-mail or notification
/// failure cannot undo access.
///
/// <para>
/// For every recorded activation it re-resolves the live entitlement and the SAVED catalogue name and only continues
/// when the access is genuinely usable now (right status, started, not expired, parent released). It then hands the
/// notification pipeline one in-app record per item and ONE transactional e-mail listing everything activated together.
/// Both go through <see cref="NotificationService"/> so they appear in the bell, the push channel and the existing
/// delivery audit, with the pipeline's own retry and failure logging.
/// </para>
/// </summary>
public sealed class LearnerAccessActivationService(
    LearnerDbContext db,
    NotificationService notifications,
    IServiceScopeFactory scopeFactory,
    AccessConfirmationLinkResolver links,
    TimeProvider clock,
    ILogger<LearnerAccessActivationService> logger)
{
    /// <summary>Feature flag key. Absent means ON; an admin can disable delivery (rows wait, nothing is lost).</summary>
    public const string KillSwitchFlagKey = "access-activation-notifications";

    private const int MaxRowsPerTick = 200;
    private const int MaxAttempts = 8;
    private static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromDays(14);
    private static readonly TimeSpan ParentReleaseWindow = TimeSpan.FromDays(60);

    /// <summary>How long a held confirmation e-mail waits for the learner to verify the address before it is dropped.</summary>
    private static readonly TimeSpan HeldEmailWindow = TimeSpan.FromDays(60);

    /// <summary>How far back the repair sweep looks for an access e-mail that was suppressed by mistake.</summary>
    private static readonly TimeSpan RepairWindow = TimeSpan.FromDays(30);

    /// <summary>The repair sweep reads delivery attempts, so it runs at most this often per process.</summary>
    private static readonly TimeSpan RepairInterval = TimeSpan.FromMinutes(10);

    private static long nextRepairTicks;

    /// <summary>A resend of the same activation within this window is refused (an accidental double click is not a retry).</summary>
    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

    /// <summary>The only reason code an earlier rule wrongly treated as a block on essential access e-mail.</summary>
    private const string WronglyAppliedSuppressionReason = "brevo_unsubscribed";

    private static readonly SubscriptionStatus[] AccessGrantingStatuses =
    {
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
    };

    private enum Outcome
    {
        Ready,
        Wait,
        Skip,
    }

    private sealed record ResolvedAccess(
        string Code,
        string Name,
        string Category,
        string ActionPath,
        string ActionLabel,
        DateTimeOffset? StartsAt,
        DateTimeOffset? ExpiresAt,
        string Label,
        IReadOnlyList<string>? Changes = null);

    private sealed record Resolution(Outcome Outcome, string? Reason, DateTimeOffset? RetryAt, ResolvedAccess? Access)
    {
        public static Resolution Ready(ResolvedAccess access) => new(Outcome.Ready, null, null, access);

        public static Resolution Wait(DateTimeOffset retryAt) => new(Outcome.Wait, null, retryAt, null);

        public static Resolution Skip(string reason) => new(Outcome.Skip, reason, null, null);
    }

    // ── Worker entry point ───────────────────────────────────────────────────────────────────────

    /// <summary>Delivers every due activation. Returns the number of rows that left the Pending state.</summary>
    public async Task<int> DeliverDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        if (!await IsEnabledAsync(ct))
        {
            return 0;
        }

        // Held (unverified-address) confirmations whose address has since been verified go out first, once each.
        try
        {
            await ReleaseHeldEmailsAsync(now, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Held access e-mail release failed; retried on the next tick.");
            DetachUnsavedChanges();
        }

        // An access e-mail that an earlier (since corrected) suppression rule swallowed is re-sent once, automatically.
        try
        {
            await RepairWronglySuppressedEmailsAsync(now, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Access e-mail repair sweep failed; retried later.");
            DetachUnsavedChanges();
        }

        // A claim older than the lease belongs to a worker that died: make it deliverable again.
        var abandonedBefore = now - ClaimLease;
        await db.LearnerAccessActivations
            .Where(a => a.Status == LearnerAccessActivationStatuses.Processing && a.ClaimedAt != null && a.ClaimedAt < abandonedBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, LearnerAccessActivationStatuses.Pending)
                .SetProperty(a => a.ClaimedAt, (DateTimeOffset?)null), ct);

        // An activation that nobody could deliver for two weeks after it took effect is history, not news.
        var staleBefore = now - StaleAfter;
        await db.LearnerAccessActivations
            .Where(a => a.Status == LearnerAccessActivationStatuses.Pending && a.EffectiveAt < staleBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, LearnerAccessActivationStatuses.Skipped)
                .SetProperty(a => a.StatusReason, "stale"), ct);

        var dueIds = await db.LearnerAccessActivations
            .AsNoTracking()
            .Where(a => a.Status == LearnerAccessActivationStatuses.Pending && a.EffectiveAt <= now)
            .OrderBy(a => a.CreatedAt)
            .Select(a => a.Id)
            .Take(MaxRowsPerTick)
            .ToListAsync(ct);
        if (dueIds.Count == 0)
        {
            return 0;
        }

        // Claim: only rows that are still Pending flip to Processing, so two API slots can never both deliver one row.
        var claimed = await db.LearnerAccessActivations
            .Where(a => dueIds.Contains(a.Id) && a.Status == LearnerAccessActivationStatuses.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, LearnerAccessActivationStatuses.Processing)
                .SetProperty(a => a.ClaimedAt, (DateTimeOffset?)now)
                .SetProperty(a => a.Attempts, a => a.Attempts + 1), ct);
        if (claimed == 0)
        {
            return 0;
        }

        var rows = await db.LearnerAccessActivations
            .Where(a => dueIds.Contains(a.Id)
                && a.Status == LearnerAccessActivationStatuses.Processing
                && a.ClaimedAt == now)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);

        var settled = 0;
        foreach (var group in rows.GroupBy(r => r.UserId, StringComparer.Ordinal))
        {
            try
            {
                settled += await DeliverUserAsync(group.Key, group.ToList(), now, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Access activation delivery failed for learner {UserId}; the rows stay queued for retry.", group.Key);
                await ReleaseForRetryAsync(group.Select(r => r.Id).ToList(), now, $"{ex.GetType().Name}: {ex.Message}", ct);
            }
        }

        return settled;
    }

    private async Task<bool> IsEnabledAsync(CancellationToken ct)
    {
        var flag = await db.FeatureFlags
            .AsNoTracking()
            .Where(f => f.Key == KillSwitchFlagKey)
            .Select(f => (bool?)f.Enabled)
            .FirstOrDefaultAsync(ct);
        return flag ?? true;
    }

    /// <summary>A failed attempt goes back to Pending with a capped backoff; the 8th failure stops retrying.</summary>
    private async Task ReleaseForRetryAsync(IReadOnlyList<string> ids, DateTimeOffset now, string failure, CancellationToken ct)
    {
        // The last error is kept on the row (admin > Notices > Access shows it), so a stuck delivery explains itself.
        var reason = "retry: " + Truncate(string.Join(' ', failure.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries)), 56);
        // Drop every half-finished change of the failed attempt (rows flipped to Delivered, notification events that
        // were staged) so a later save in this tick cannot persist them. Rows of other learners are untouched
        // (still Unchanged) and stay tracked.
        DetachUnsavedChanges();

        await db.LearnerAccessActivations
            .Where(a => ids.Contains(a.Id) && a.Attempts >= MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, LearnerAccessActivationStatuses.Skipped)
                .SetProperty(a => a.StatusReason, "delivery_failed")
                .SetProperty(a => a.ClaimedAt, (DateTimeOffset?)null), ct);

        var retryAt = now.AddMinutes(5);
        await db.LearnerAccessActivations
            .Where(a => ids.Contains(a.Id) && a.Attempts < MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, LearnerAccessActivationStatuses.Pending)
                .SetProperty(a => a.StatusReason, reason)
                .SetProperty(a => a.EffectiveAt, retryAt)
                .SetProperty(a => a.ClaimedAt, (DateTimeOffset?)null), ct);
    }

    private async Task<int> DeliverUserAsync(
        string userId,
        List<LearnerAccessActivation> rows,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var ready = new List<(LearnerAccessActivation Row, ResolvedAccess Access)>();
        var settled = 0;

        foreach (var row in rows)
        {
            var resolution = learner is null || string.IsNullOrWhiteSpace(learner.AuthAccountId)
                ? Resolution.Skip("no_account")
                : await ResolveAsync(row, now, ct);

            switch (resolution.Outcome)
            {
                case Outcome.Skip:
                    row.Status = LearnerAccessActivationStatuses.Skipped;
                    row.StatusReason = resolution.Reason;
                    row.ClaimedAt = null;
                    settled++;
                    break;
                case Outcome.Wait:
                    // Not usable yet (a future start date, or a parent order still awaiting release): look again later.
                    row.Status = LearnerAccessActivationStatuses.Pending;
                    row.EffectiveAt = resolution.RetryAt ?? now.AddMinutes(2);
                    row.ClaimedAt = null;
                    // Waiting is not a failed attempt: undo the claim's increment so a long wait cannot use up the retries.
                    row.Attempts = Math.Max(0, row.Attempts - 1);
                    break;
                default:
                    ready.Add((row, resolution.Access!));
                    break;
            }
        }

        if (ready.Count == 0)
        {
            await db.SaveChangesAsync(ct);
            return settled;
        }

        var firstName = FirstNameOf(learner!.DisplayName);
        var emailItems = ready.Select(r => ToEmailItem(r.Access)).ToList();

        // One in-app record per item (the feed keeps item-level history). The dedupe key is the activation id, so a
        // retry after a partial failure returns the existing event instead of creating a second one.
        foreach (var (row, access) in ready)
        {
            var eventId = await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerAccessGranted,
                userId,
                "LearnerAccessActivation",
                row.Id,
                "v1",
                new Dictionary<string, object?>
                {
                    ["headline"] = Truncate(Headline(access), 240),
                    ["message"] = Truncate(Message(access), 1000),
                    ["actionPath"] = access.ActionPath,
                    ["productName"] = access.Name,
                    ["category"] = access.Category,
                    ["label"] = access.Label,
                },
                ct);
            row.NotificationEventId = eventId;
        }

        // The e-mail only ever goes to a VERIFIED address (owner decision, 20 Oct 2026). For an unverified one the access is
        // granted as usual and the confirmation is shown in the dashboard and the bell; the e-mail is held, a verification
        // request is sent, and ONE consolidated e-mail follows automatically once the address is verified.
        var account = await db.ApplicationUserAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == learner.AuthAccountId, ct);
        string? emailEventId = null;
        string emailState;
        if (account?.EmailVerifiedAt is not null)
        {
            // ONE transactional email for everything activated together. The key is derived from the activation ids, so
            // re-running the same set after a crash reuses the same event and can never send a duplicate.
            emailEventId = await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerAccessGrantedEmail,
                userId,
                "LearnerAccessEmail",
                EmailKey(ready.Select(r => r.Row.Id)),
                "v1",
                EmailPayload(firstName, emailItems, await ResolveBasesAsync(ct)),
                ct);
            emailState = LearnerAccessEmailStates.Sent;
        }
        else
        {
            emailState = LearnerAccessEmailStates.HeldUnverified;
            await RequestEmailVerificationAsync(account, ct);
        }

        foreach (var (row, access) in ready)
        {
            row.EmailState = emailState;
            row.ProductCode = Truncate(access.Code, 64);
            row.ProductName = Truncate(access.Name, 200);
            row.ProductCategory = access.Category;
            row.ActionPath = Truncate(access.ActionPath, 200);
            row.ActionLabel = Truncate(access.ActionLabel, 48);
            row.StartsAt = access.StartsAt;
            row.ExpiresAt = access.ExpiresAt;
            row.Label = access.Label;
            row.EmailEventId = emailEventId;
            row.Status = LearnerAccessActivationStatuses.Delivered;
            row.StatusReason = null;
            row.DeliveredAt = now;
            row.ClaimedAt = null;
            settled++;
        }

        await db.SaveChangesAsync(ct);
        return settled;
    }

    private static LearnerAccessEmailItem ToEmailItem(ResolvedAccess access)
        => new(
            access.Name,
            access.Category,
            access.Label,
            access.StartsAt?.ToString("O"),
            access.ExpiresAt?.ToString("O"),
            access.ActionLabel,
            access.ActionPath,
            access.Changes);

    /// <summary>
    /// Sends the learner the existing e-mail-verification code (the same request the sign-up banner makes). It reuses a
    /// still-valid pending code instead of sending another and respects the resend cool-down; a failure here must never
    /// block the access confirmation itself.
    /// </summary>
    private async Task RequestEmailVerificationAsync(ApplicationUserAccount? account, CancellationToken ct)
    {
        if (account is null || string.IsNullOrWhiteSpace(account.Email))
        {
            return;
        }

        try
        {
            // A fresh scope (its own DbContext): the OTP service saves and may roll back on its own, and must never touch
            // the worker's half-finished delivery state.
            await using var scope = scopeFactory.CreateAsyncScope();
            var otpService = scope.ServiceProvider.GetRequiredService<EmailOtpService>();
            await otpService.RequestEmailVerificationOtpAsync(account.Email, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send the e-mail verification request while holding an access confirmation e-mail.");
        }
    }

    /// <summary>
    /// Sends the held confirmation, once, for every learner whose address has been verified since. The consolidated e-mail
    /// is keyed by the activation ids, so it can never be duplicated (not by a second API slot, not by a retry).
    /// </summary>
    private async Task ReleaseHeldEmailsAsync(DateTimeOffset now, CancellationToken ct)
    {
        // A hold that outlived its window is dropped in one statement (never e-mailed for access from months ago).
        var heldBefore = now - HeldEmailWindow;
        await db.LearnerAccessActivations
            .Where(a => a.Status == LearnerAccessActivationStatuses.Delivered
                && a.EmailState == LearnerAccessEmailStates.HeldUnverified
                && a.DeliveredAt != null
                && a.DeliveredAt < heldBefore)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.EmailState, LearnerAccessEmailStates.Skipped), ct);

        // Only learners whose address is verified NOW: a learner who never verifies can never crowd the queue.
        var held = await db.LearnerAccessActivations
            .Where(a => a.Status == LearnerAccessActivationStatuses.Delivered
                && a.EmailState == LearnerAccessEmailStates.HeldUnverified
                && db.Users.Any(u => u.Id == a.UserId
                    && db.ApplicationUserAccounts.Any(acc => acc.Id == u.AuthAccountId && acc.EmailVerifiedAt != null)))
            .OrderBy(a => a.DeliveredAt)
            .Take(MaxRowsPerTick)
            .ToListAsync(ct);
        if (held.Count == 0)
        {
            return;
        }

        foreach (var group in held.GroupBy(r => r.UserId, StringComparer.Ordinal))
        {
            try
            {
                await ReleaseHeldForUserAsync(group.Key, group.ToList(), now, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Releasing the held access e-mail failed for learner {UserId}; it stays held and is retried.", group.Key);
                DetachUnsavedChanges();
            }
        }
    }

    private async Task ReleaseHeldForUserAsync(
        string userId,
        List<LearnerAccessActivation> rows,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var account = learner is null || string.IsNullOrWhiteSpace(learner.AuthAccountId)
            ? null
            : await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == learner.AuthAccountId, ct);

        if (account?.EmailVerifiedAt is null)
        {
            // Verified a moment ago and unverified again, or the account vanished: keep holding.
            return;
        }

        var ready = new List<(LearnerAccessActivation Row, ResolvedAccess Access)>();
        foreach (var row in rows)
        {
            var resolution = await ResolveAsync(row, now, ct);
            if (resolution.Outcome == Outcome.Ready && resolution.Access is { } access)
            {
                ready.Add((row, access));
            }
            else if (resolution.Outcome == Outcome.Skip)
            {
                // The access is no longer usable: never e-mail a confirmation for something that is not active.
                row.EmailState = LearnerAccessEmailStates.Skipped;
            }

            // Outcome.Wait (a start date moved into the future) stays held and goes out once the access really starts.
        }

        if (ready.Count > 0)
        {
            var eventId = await notifications.CreateForLearnerAsync(
                NotificationEventKey.LearnerAccessGrantedEmail,
                userId,
                "LearnerAccessEmail",
                EmailKey(ready.Select(r => r.Row.Id)),
                "v1",
                EmailPayload(
                    FirstNameOf(learner!.DisplayName),
                    ready.Select(r => ToEmailItem(r.Access)).ToList(),
                    await ResolveBasesAsync(ct)),
                ct);
            foreach (var (row, _) in ready)
            {
                row.EmailEventId = eventId;
                row.EmailState = LearnerAccessEmailStates.Sent;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Self-heal for the access e-mail incident of 21 Oct 2026: two learners received the dashboard confirmation but no
    /// e-mail, because an old marketing-unsubscribe row (a legacy global suppression, reason "brevo_unsubscribed") was
    /// treated as a block on an essential service notice. The rule is fixed; this sweep sends, once, the e-mail those
    /// learners never got. It only acts on a still-usable access, a verified address and an e-mail that was suppressed
    /// for exactly that reason, and the repair event is keyed to the activations so it can never be duplicated.
    /// </summary>
    private async Task RepairWronglySuppressedEmailsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var due = Volatile.Read(ref nextRepairTicks);
        if (now.UtcTicks < due
            || Interlocked.CompareExchange(ref nextRepairTicks, (now + RepairInterval).UtcTicks, due) != due)
        {
            return;
        }

        var since = now - RepairWindow;
        var suppressedEventIds = await db.NotificationDeliveryAttempts.AsNoTracking()
            .Where(a => a.Channel == NotificationChannel.Email
                && a.Status == NotificationDeliveryStatus.Suppressed
                && a.ErrorCode == WronglyAppliedSuppressionReason
                && a.AttemptedAt >= since)
            .Select(a => a.NotificationEventId)
            .Distinct()
            .Take(200)
            .ToListAsync(ct);
        if (suppressedEventIds.Count == 0)
        {
            return;
        }

        var rows = await db.LearnerAccessActivations
            .Where(a => a.Status == LearnerAccessActivationStatuses.Delivered
                && a.EmailState == LearnerAccessEmailStates.Sent
                && a.EmailEventId != null
                && suppressedEventIds.Contains(a.EmailEventId))
            .OrderBy(a => a.DeliveredAt)
            .Take(MaxRowsPerTick)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return;
        }

        // An event that already received a good attempt (an admin resend, a later fix) needs no repair.
        var heldEventIds = rows.Select(r => r.EmailEventId!).Distinct().ToList();
        var alreadyFine = (await db.NotificationDeliveryAttempts.AsNoTracking()
                .Where(a => heldEventIds.Contains(a.NotificationEventId)
                    && a.Channel == NotificationChannel.Email
                    && (a.Status == NotificationDeliveryStatus.Sent
                        || a.Status == NotificationDeliveryStatus.Delivered
                        || a.Status == NotificationDeliveryStatus.Opened
                        || a.Status == NotificationDeliveryStatus.Clicked))
                .Select(a => a.NotificationEventId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var group in rows
            .Where(r => !alreadyFine.Contains(r.EmailEventId!))
            .GroupBy(r => (r.UserId, EventId: r.EmailEventId!)))
        {
            try
            {
                await RepairForUserAsync(group.Key.UserId, group.ToList(), now, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Repairing the suppressed access e-mail failed for learner {UserId}.", group.Key.UserId);
                DetachUnsavedChanges();
            }
        }
    }

    private async Task RepairForUserAsync(
        string userId,
        List<LearnerAccessActivation> rows,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var account = learner is null || string.IsNullOrWhiteSpace(learner.AuthAccountId)
            ? null
            : await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == learner.AuthAccountId, ct);
        if (account?.EmailVerifiedAt is null)
        {
            return;
        }

        var ready = new List<(LearnerAccessActivation Row, ResolvedAccess Access)>();
        foreach (var row in rows)
        {
            var resolution = await ResolveAsync(row, now, ct);
            if (resolution.Outcome == Outcome.Ready && resolution.Access is { } access)
            {
                ready.Add((row, access));
            }
        }

        if (ready.Count == 0)
        {
            return;
        }

        var eventId = await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerAccessGrantedEmail,
            userId,
            "LearnerAccessEmail",
            EmailKey(ready.Select(r => r.Row.Id)) + "-repair",
            "v1",
            EmailPayload(FirstNameOf(learner!.DisplayName), ready.Select(r => ToEmailItem(r.Access)).ToList(), await ResolveBasesAsync(ct)),
            ct);
        if (eventId is null)
        {
            return;
        }

        foreach (var (row, _) in ready)
        {
            row.EmailEventId = eventId;
            row.EmailState = LearnerAccessEmailStates.Sent;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Re-sent the access e-mail for learner {UserId} that a legacy unsubscribe row had suppressed ({Count} item(s)).", userId, ready.Count);
    }

    private void DetachUnsavedChanges()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    // ── Resolution: live entitlement + saved catalogue ───────────────────────────────────────────

    private async Task<Resolution> ResolveAsync(LearnerAccessActivation row, DateTimeOffset now, CancellationToken ct)
    {
        if (row.Kind == LearnerAccessActivationKinds.Change)
        {
            // An admin change is communicated as recorded: there is no entitlement to re-verify (a removal is true by
            // definition, an addition is a content-scope grant that is live as soon as it is saved).
            var changes = JsonSupport.Deserialize(row.DetailsJson, new List<AccessChangeEntry>())
                .Select(c => c.Text)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToList();
            if (changes.Count == 0)
            {
                return Resolution.Skip("no_changes");
            }

            return Resolution.Ready(new ResolvedAccess(
                row.EntityId,
                AccessChangeRecorder.Summarise(JsonSupport.Deserialize(row.DetailsJson, new List<AccessChangeEntry>())),
                "change",
                "/dashboard",
                "Open dashboard",
                null,
                null,
                LearnerAccessActivationLabels.Updated,
                changes));
        }

        if (row.Kind == LearnerAccessActivationKinds.Subscription)
        {
            var subscription = await db.Subscriptions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == row.EntityId && s.UserId == row.UserId, ct);
            if (subscription is null)
            {
                return Resolution.Skip("entitlement_missing");
            }

            // Never say "active" about something that is not: a pending, frozen, suspended, cancelled or expired
            // entitlement is skipped, and a future start date waits for its own start.
            if (!AccessGrantingStatuses.Contains(subscription.Status))
            {
                return Resolution.Skip("not_active");
            }

            if (subscription.ExpiresAt is { } end && end <= now)
            {
                return Resolution.Skip("expired");
            }

            if (subscription.StartedAt > now)
            {
                return Resolution.Wait(subscription.StartedAt);
            }

            // Add-on-only purchases by a first-time learner scaffold a hidden parent on the catalogue's default plan:
            // that is not a product the learner bought, so it gets no "access ready" notice (the add-on item does).
            if (row.Trigger is LearnerAccessActivationTriggers.PaymentAuto or LearnerAccessActivationTriggers.PendingReleased
                && await IsAddonScaffoldAsync(subscription, ct))
            {
                return Resolution.Skip("addon_scaffold");
            }

            var plan = await FindPlanAsync(subscription.PlanId, ct);
            var (category, path, actionLabel) = ClassifyPlan(plan?.ProductCategory, plan?.Code ?? subscription.PlanId);
            return Resolution.Ready(new ResolvedAccess(
                plan?.Code ?? subscription.PlanId,
                plan?.Name ?? subscription.PlanId,
                category,
                path,
                actionLabel,
                subscription.StartedAt,
                subscription.ExpiresAt,
                row.Label));
        }

        var item = await db.SubscriptionItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == row.EntityId, ct);
        if (item is null)
        {
            return Resolution.Skip("entitlement_missing");
        }

        var parent = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == item.SubscriptionId && s.UserId == row.UserId, ct);
        if (parent is null)
        {
            return Resolution.Skip("entitlement_missing");
        }

        if (item.Status != SubscriptionItemStatus.Active)
        {
            return Resolution.Skip("not_active");
        }

        if (item.EndsAt is { } itemEnd && itemEnd <= now)
        {
            return Resolution.Skip("expired");
        }

        if (parent.Status is SubscriptionStatus.Pending or SubscriptionStatus.Draft)
        {
            // The order is paid but not yet released (Pending Verification / awaiting Mark Fulfilled): say nothing
            // until it is. A parent that never releases is eventually dropped.
            return row.CreatedAt < now - ParentReleaseWindow
                ? Resolution.Skip("never_effective")
                : Resolution.Wait(now.AddMinutes(2));
        }

        if (!AccessGrantingStatuses.Contains(parent.Status))
        {
            return Resolution.Skip("not_active");
        }

        if (parent.ExpiresAt is { } parentEnd && parentEnd <= now)
        {
            return Resolution.Skip("expired");
        }

        var start = item.StartsAt > parent.StartedAt ? item.StartsAt : parent.StartedAt;
        if (start > now)
        {
            return Resolution.Wait(start);
        }

        var addOn = await db.BillingAddOns.AsNoTracking().FirstOrDefaultAsync(a => a.Code == item.ItemCode, ct);
        var kind = addOn?.AddonKind ?? string.Empty;

        if (string.Equals(kind, "access_extension", StringComparison.OrdinalIgnoreCase))
        {
            // An extension is not a new purchase: say "extended" and show the parent's new end date.
            var parentPlan = await FindPlanAsync(parent.PlanId, ct);
            var (extCategory, extPath, extLabel) = parent.PlanId == Subscription.StandaloneAddonPlanId
                ? ("package", "/dashboard", "Open dashboard")
                : ClassifyPlan(parentPlan?.ProductCategory, parentPlan?.Code ?? parent.PlanId);
            return Resolution.Ready(new ResolvedAccess(
                item.ItemCode,
                parentPlan?.Name ?? addOn?.Name ?? item.ItemCode,
                extCategory,
                extPath,
                extLabel,
                null,
                parent.ExpiresAt,
                LearnerAccessActivationLabels.Extended));
        }

        var (itemCategory, itemPath, itemLabel) = ClassifyAddOn(kind, item.ItemCode);
        return Resolution.Ready(new ResolvedAccess(
            item.ItemCode,
            addOn?.Name ?? item.ItemCode,
            itemCategory,
            itemPath,
            itemLabel,
            start,
            item.EndsAt,
            row.Label));
    }

    private async Task<bool> IsAddonScaffoldAsync(Subscription subscription, CancellationToken ct)
    {
        var quotePlanCodes = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.SubscriptionId == subscription.Id)
            .Select(q => q.PlanCode)
            .ToListAsync(ct);
        return quotePlanCodes.Count > 0
            && !quotePlanCodes.Any(code => string.Equals(code, subscription.PlanId, StringComparison.OrdinalIgnoreCase));
    }

    private Task<BillingPlan?> FindPlanAsync(string? planCodeOrId, CancellationToken ct)
        => db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == planCodeOrId || p.Id == planCodeOrId, ct);

    // ── Product classification: honest wording and a real destination per product type ──────────

    internal static (string Category, string Path, string Label) ClassifyPlan(string? productCategory, string? planCode)
    {
        var category = (productCategory ?? string.Empty).Trim().ToLowerInvariant();
        var code = (planCode ?? string.Empty).Trim().ToLowerInvariant();

        if (category == "recall_package" || code.Contains("recall", StringComparison.Ordinal))
        {
            return ("recalls", "/recalls", "Open Recalls");
        }

        if (category == "book" || category == "book_addon")
        {
            return ("book", "/materials", "Open materials");
        }

        if (category == "speaking_session")
        {
            return ("assessment", "/private-speaking", "View assessments");
        }

        if (category is "full_course" or "full_course_bundle" or "crash_course" or "crash_course_bundle"
            or "writing_crash" or "writing_crash_bundle" or "speaking_crash" or "combo_double" or "combo_mega"
            or "foundation")
        {
            return ("course", "/videos", "Open course");
        }

        return ("package", "/dashboard", "Open dashboard");
    }

    internal static (string Category, string Path, string Label) ClassifyAddOn(string? addonKind, string? itemCode)
    {
        var kind = (addonKind ?? string.Empty).Trim().ToLowerInvariant();
        var code = (itemCode ?? string.Empty).Trim().ToLowerInvariant();

        switch (kind)
        {
            case "writing_assessments":
                return ("assessment", "/writing", "View assessments");
            case "speaking_sessions":
                return ("assessment", "/private-speaking", "View assessments");
            case "tutor_book":
                return ("book", "/materials", "Open materials");
            case "ai_package":
                // The assessment packages are credits/attempts, not course content: they open the matching practice area.
                if (code.Contains("mock", StringComparison.Ordinal))
                {
                    return ("assessment", "/mocks", "View assessments");
                }

                if (code.Contains("writing", StringComparison.Ordinal))
                {
                    return ("assessment", "/writing", "View assessments");
                }

                if (code.Contains("speaking", StringComparison.Ordinal))
                {
                    return ("assessment", "/speaking", "View assessments");
                }

                if (code.Contains("listening", StringComparison.Ordinal))
                {
                    return ("assessment", "/listening", "View assessments");
                }

                if (code.Contains("reading", StringComparison.Ordinal))
                {
                    return ("assessment", "/reading", "View assessments");
                }

                return ("assessment", "/dashboard", "View assessments");
            default:
                return ("package", "/dashboard", "Open dashboard");
        }
    }

    private static string CategoryLabel(string category)
        => category switch
        {
            "course" => "Course",
            "recalls" => "Recalls",
            "assessment" => "Assessments",
            "book" => "Book",
            _ => "Package",
        };

    // ── Wording ──────────────────────────────────────────────────────────────────────────────────

    // Newly activated access is "Access Granted" / "now active"; every modification (restored, extended, content or
    // package changes, dates) is "Your Access Has Been Updated" (owner decision, 20 Oct 2026).
    private static string Headline(ResolvedAccess access)
        => access.Label switch
        {
            LearnerAccessActivationLabels.Restored => $"Your access has been updated: {access.Name} restored",
            LearnerAccessActivationLabels.Extended => $"Your access has been updated: {access.Name} extended",
            LearnerAccessActivationLabels.Updated => $"Your access has been updated: {access.Name}",
            _ => $"Your access is now active: {access.Name}",
        };

    private static string Message(ResolvedAccess access)
    {
        if (access.Label == LearnerAccessActivationLabels.Updated)
        {
            return access.Changes is { Count: > 0 }
                ? string.Join(" ", access.Changes.Select(c => c.TrimEnd('.') + "."))
                : "Your access has been updated.";
        }

        var usable = access.Category == "assessment"
            ? "Open it from your Candidate Dashboard to start your practice and assessments."
            : "It is available in your Candidate Dashboard.";
        var validUntil = access.ExpiresAt is { } end ? $" Valid until {end.UtcDateTime:d MMMM yyyy}." : string.Empty;
        return access.Label switch
        {
            LearnerAccessActivationLabels.Restored => $"Your access to {access.Name} has been restored. {usable}{validUntil}",
            LearnerAccessActivationLabels.Extended => $"Your access to {access.Name} has been extended.{validUntil}",
            _ => $"{access.Name} has been added to your account and is ready to use. {usable}{validUntil}",
        };
    }

    private async Task<(string Dashboard, string App)> ResolveBasesAsync(CancellationToken ct)
        => (await links.ResolveBaseUrlAsync(ct), links.AppBaseUrl);

    private static Dictionary<string, object?> EmailPayload(string? firstName, IReadOnlyList<LearnerAccessEmailItem> items, (string Dashboard, string App) bases)
    {
        var allNew = items.All(i => i.Label == LearnerAccessActivationLabels.New);
        var plain = items.Count == 1
            ? $"Your access to {items[0].Name} {(allNew ? "is ready" : "has been updated")}."
            : allNew ? $"Your access to {items.Count} new items is ready." : $"Your access has been updated ({items.Count} changes).";
        return new Dictionary<string, object?>
        {
            ["firstName"] = firstName,
            ["subject"] = Truncate(LearnerAccessEmailTemplate.BuildSubject(items), 240),
            ["message"] = plain,
            ["itemsJson"] = JsonSupport.Serialize(items),
            ["templateId"] = LearnerAccessEmailTemplate.TemplateId,
            ["itemCount"] = items.Count,
            // The dashboard button uses the official website once its dashboard link is proven to work; every other link
            // (Recalls, videos, assessments ...) stays on the app host, which serves all of those routes.
            ["baseUrl"] = bases.Dashboard,
            ["appBaseUrl"] = bases.App,
        };
    }

    private static string EmailKey(IEnumerable<string> activationIds)
    {
        var joined = string.Join('|', activationIds.OrderBy(id => id, StringComparer.Ordinal));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        return $"lae-{Convert.ToHexString(hash)[..32].ToLowerInvariant()}";
    }

    private static string? FirstNameOf(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var first = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        // A display name that is really an e-mail address is not a greeting.
        return first.Contains('@', StringComparison.Ordinal) ? null : first;
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

    // ── Learner reads ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Everything the learner can use right now (started, within expiry, entitlement released, access-granting status),
    /// with the Admin-designated Primary first. Primary is a role, not a filter: it never hides another package, and a
    /// Primary that is paused, frozen, expired or still awaiting release is listed with its honest status instead of
    /// vanishing or pretending to be active. Pending, upcoming and expired items other than the Primary are not listed.
    /// </summary>
    public async Task<LearnerActiveAccessResponse> GetActiveAccessAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);

        var effective = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && AccessGrantingStatuses.Contains(s.Status)
                && s.StartedAt <= now
                && (s.ExpiresAt == null || s.ExpiresAt > now))
            .OrderByDescending(s => s.ChangedAt)
            .ToListAsync(ct);

        var courses = effective.Where(s => s.PlanId != Subscription.StandaloneAddonPlanId).ToList();

        // Every course row that was ever released to this learner, so a Primary that is no longer usable (paused, frozen,
        // expired, past due) can still be shown honestly. A draft, an order still awaiting release and a cancelled package are
        // not owned access: they are never featured, and never told to the learner as active.
        var everyCourse = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && s.PlanId != Subscription.StandaloneAddonPlanId
                && s.Status != SubscriptionStatus.Draft
                && s.Status != SubscriptionStatus.Pending
                && s.Status != SubscriptionStatus.Cancelled)
            .OrderByDescending(s => s.ChangedAt)
            .ToListAsync(ct);

        var plans = await LoadPlansAsync(everyCourse.Select(s => s.PlanId).Distinct().ToList(), ct);

        bool IsPlan(Subscription subscription, string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return false;
            }

            if (string.Equals(subscription.PlanId, code, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return plans.TryGetValue(subscription.PlanId, out var plan)
                && (string.Equals(plan.Code, code, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(plan.Id, code, StringComparison.OrdinalIgnoreCase));
        }

        // The designation is read from the server and nothing else: not the newest payment, not the list order, not the
        // study-plan id that CurrentPlanId is overwritten with. When the designated plan has a usable row that row wins,
        // otherwise its newest row is featured with whatever state it is really in.
        Subscription? primary = null;
        if (!string.IsNullOrWhiteSpace(learner?.PrimaryPlanCode))
        {
            primary = courses.FirstOrDefault(s => IsPlan(s, learner.PrimaryPlanCode))
                ?? everyCourse.FirstOrDefault(s => IsPlan(s, learner.PrimaryPlanCode));
        }

        primary ??= courses.FirstOrDefault(s => string.Equals(s.PlanId, learner?.CurrentPlanId, StringComparison.OrdinalIgnoreCase))
            ?? courses.FirstOrDefault();

        var result = new List<LearnerActiveAccessItem>();
        var usableCount = 0;

        LearnerActiveAccessItem BuildCourseItem(Subscription subscription)
        {
            plans.TryGetValue(subscription.PlanId, out var plan);
            var (category, path, label) = ClassifyPlan(plan?.ProductCategory, plan?.Code ?? subscription.PlanId);
            var (status, statusLabel, usable) = CourseStatus(subscription, now);
            var isPrimary = primary is not null && subscription.Id == primary.Id;
            return new LearnerActiveAccessItem(
                subscription.Id,
                LearnerAccessActivationKinds.Subscription,
                plan?.Name ?? subscription.PlanId,
                category,
                CategoryLabel(category),
                status,
                isPrimary,
                subscription.StartedAt,
                subscription.ExpiresAt,
                usable ? label : "View status",
                usable ? path : (status == "paused" && subscription.Status == SubscriptionStatus.Frozen ? "/freeze" : "/billing"),
                false,
                statusLabel,
                RemainingDaysOf(subscription, now, usable),
                // Inclusions are written only for access that is usable now: an expired or paused package lists nothing it cannot give.
                isPrimary && usable ? BuildFeatures(subscription, plan) : null,
                CompanionPackagePolicy.IsEligible(plan?.ProductCategory, plan?.Code ?? subscription.PlanId) && usable);
        }

        if (primary is not null)
        {
            var featured = BuildCourseItem(primary);
            result.Add(featured);
            if (featured.Status == "active")
            {
                usableCount++;
            }
        }

        foreach (var subscription in courses.OrderByDescending(s => s.StartedAt))
        {
            if (primary is not null && subscription.Id == primary.Id)
            {
                continue;
            }

            var other = BuildCourseItem(subscription);
            result.Add(other);
            if (other.Status == "active")
            {
                usableCount++;
            }
        }

        var parentIds = effective.Select(s => s.Id).ToList();
        if (parentIds.Count > 0)
        {
            var items = await db.SubscriptionItems.AsNoTracking()
                .Where(i => parentIds.Contains(i.SubscriptionId)
                    && i.Status == SubscriptionItemStatus.Active
                    && i.StartsAt <= now
                    && (i.EndsAt == null || i.EndsAt > now))
                .OrderByDescending(i => i.StartsAt)
                .ToListAsync(ct);
            var codes = items.Select(i => i.ItemCode).Distinct().ToList();
            var addOns = await db.BillingAddOns.AsNoTracking()
                .Where(a => codes.Contains(a.Code))
                .ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, ct);

            foreach (var item in items)
            {
                addOns.TryGetValue(item.ItemCode, out var addOn);
                var kind = addOn?.AddonKind ?? string.Empty;
                // An extension lengthens a course; it is not a product of its own.
                if (string.Equals(kind, "access_extension", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var (category, path, label) = ClassifyAddOn(kind, item.ItemCode);
                result.Add(new LearnerActiveAccessItem(
                    item.Id,
                    LearnerAccessActivationKinds.Item,
                    addOn?.Name ?? item.ItemCode,
                    category,
                    CategoryLabel(category),
                    "active",
                    false,
                    item.StartsAt,
                    item.EndsAt,
                    label,
                    path,
                    category == "assessment",
                    "Active",
                    item.EndsAt is { } itemEnd ? DaysUntil(itemEnd, now) : null,
                    null,
                    false));
                usableCount++;
            }
        }

        return new LearnerActiveAccessResponse(usableCount, result, primary?.Id);
    }

    /// <summary>
    /// The learner-facing state of one course row. "Active" is claimed only for access that is usable right now; every other
    /// state says what it really is, so a paused or expired Primary never wears an Active badge.
    /// </summary>
    private static (string Status, string Label, bool Usable) CourseStatus(Subscription subscription, DateTimeOffset now)
    {
        if (subscription.Status == SubscriptionStatus.Frozen)
        {
            return ("paused", "Frozen", false);
        }

        if (subscription.Status is SubscriptionStatus.Suspended or SubscriptionStatus.Paused
            || (subscription.PausedUntil is { } pausedUntil && pausedUntil > now))
        {
            return ("paused", "Paused", false);
        }

        if (subscription.Status == SubscriptionStatus.Cancelled)
        {
            return ("cancelled", "Cancelled", false);
        }

        if (subscription.Status == SubscriptionStatus.Pending)
        {
            return ("pending", "Awaiting activation", false);
        }

        if (subscription.Status == SubscriptionStatus.PastDue)
        {
            return ("past_due", "Payment due", false);
        }

        if (subscription.Status == SubscriptionStatus.Expired
            || (subscription.ExpiresAt is { } end && end <= now))
        {
            return ("expired", "Expired", false);
        }

        if (subscription.StartedAt > now)
        {
            return ("upcoming", $"Starts {subscription.StartedAt.UtcDateTime:d MMM yyyy}", false);
        }

        return AccessGrantingStatuses.Contains(subscription.Status)
            ? ("active", subscription.Status == SubscriptionStatus.Trial ? "Trial" : "Active", true)
            : ("pending", "Unavailable", false);
    }

    private static int? RemainingDaysOf(Subscription subscription, DateTimeOffset now, bool usable)
    {
        if (!usable)
        {
            return subscription.Status == SubscriptionStatus.Frozen ? subscription.PreservedRemainingDays : null;
        }

        return subscription.ExpiresAt is { } end ? DaysUntil(end, now) : null;
    }

    private static int DaysUntil(DateTimeOffset end, DateTimeOffset now)
        => Math.Max(0, (int)Math.Ceiling((end - now).TotalDays));

    /// <summary>
    /// The genuine inclusions of ONE package, taken from that package's own row and plan, never from the account-wide
    /// totals: a second purchase's Writing assessments or Tutor Book are never attributed to the Primary. Nothing is
    /// written unless this package really carries it, and no price or amount of money appears.
    /// </summary>
    internal static IReadOnlyList<string> BuildFeatures(Subscription subscription, BillingPlan? plan)
    {
        const int unlimitedFrom = 100_000;
        var features = new List<string>();

        static string Counted(int remaining, int bundled, string singular, string plural)
        {
            if (remaining >= unlimitedFrom)
            {
                return $"Unlimited {plural}";
            }

            if (bundled > remaining)
            {
                return $"{remaining} of {bundled} {plural} remaining";
            }

            return remaining == 1 ? $"1 {singular}" : $"{remaining} {plural}";
        }

        if (subscription.WritingAssessmentsRemaining > 0)
        {
            features.Add(Counted(subscription.WritingAssessmentsRemaining, plan?.BundledWritingAssessments ?? 0, "Writing Assessment", "Writing Assessments"));
        }

        if (subscription.SpeakingSessionsRemaining > 0)
        {
            features.Add(Counted(subscription.SpeakingSessionsRemaining, plan?.BundledSpeakingSessions ?? 0, "Speaking Session", "Speaking Sessions"));
        }

        var modules = plan is null
            ? Array.Empty<string>()
            : EffectiveEntitlementResolver.ParseDashboardModules(plan.DashboardModulesJson).ToArray();
        var hasModule = (string key) => modules.Any(m => string.Equals(m, key, StringComparison.OrdinalIgnoreCase));

        if (hasModule(ModuleKeys.VideoLibrary))
        {
            features.Add("Video Library");
        }

        if (hasModule(ModuleKeys.MaterialsLibrary))
        {
            features.Add("Course Materials");
        }

        if (hasModule(ModuleKeys.Recalls))
        {
            features.Add("Recalls");
        }

        foreach (var subtest in new[] { "Listening", "Reading", "Writing", "Speaking" })
        {
            if (hasModule(subtest))
            {
                features.Add($"{subtest} Practice");
            }
        }

        if (hasModule(ModuleKeys.Mocks))
        {
            features.Add("Mock exams");
        }

        var isBasicEnglishPlan = string.Equals(plan?.ProductCategory, "foundation", StringComparison.OrdinalIgnoreCase);
        if (isBasicEnglishPlan || hasModule(ModuleKeys.BasicEnglish))
        {
            features.Add(isBasicEnglishPlan ? "Basic English lessons and study resources" : "Basic English Course");
        }
        else if (subscription.BasicEnglishUnlocked || UltimateCoursePolicy.GrantsBasicEnglish(plan?.Code ?? subscription.PlanId))
        {
            features.Add("Basic English Course included");
        }

        if (subscription.TutorBookUnlocked || hasModule("TutorBook"))
        {
            features.Add("Tutor Book Included");
        }

        return features;
    }

    private async Task<Dictionary<string, BillingPlan>> LoadPlansAsync(IReadOnlyList<string> planCodes, CancellationToken ct)
    {
        var map = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
        if (planCodes.Count == 0)
        {
            return map;
        }

        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => planCodes.Contains(p.Code) || planCodes.Contains(p.Id))
            .ToListAsync(ct);
        foreach (var plan in plans)
        {
            map.TryAdd(plan.Code, plan);
            map.TryAdd(plan.Id, plan);
        }

        return map;
    }

    /// <summary>
    /// Delivered activations the learner has not yet acknowledged, re-verified as genuinely usable right now. The
    /// acknowledgement lives on the server, so it holds across devices and survives a refresh.
    /// </summary>
    public async Task<LearnerAccessConfirmationResponse> GetPendingConfirmationsAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.LearnerAccessActivations.AsNoTracking()
            .Where(a => a.UserId == userId
                && a.Status == LearnerAccessActivationStatuses.Delivered
                && a.AcknowledgedAt == null)
            .OrderByDescending(a => a.DeliveredAt)
            .Take(10)
            .ToListAsync(ct);

        var items = new List<LearnerAccessConfirmationItem>();
        foreach (var row in rows)
        {
            var resolution = await ResolveAsync(row, now, ct);
            if (resolution.Outcome != Outcome.Ready || resolution.Access is not { } access)
            {
                continue;
            }

            items.Add(new LearnerAccessConfirmationItem(
                row.Id,
                access.Name,
                access.Category,
                access.Label,
                access.ActionLabel,
                access.ActionPath,
                row.DeliveredAt ?? row.CreatedAt,
                access.Changes ?? Array.Empty<string>()));
        }

        return new LearnerAccessConfirmationResponse(items);
    }

    /// <summary>Marks confirmations as seen (all of the learner's open ones when <paramref name="ids"/> is empty).</summary>
    public async Task<int> AcknowledgeAsync(string userId, IReadOnlyCollection<string>? ids, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = db.LearnerAccessActivations
            .Where(a => a.UserId == userId && a.AcknowledgedAt == null && a.Status == LearnerAccessActivationStatuses.Delivered);
        if (ids is { Count: > 0 })
        {
            query = query.Where(a => ids.Contains(a.Id));
        }

        return await query.ExecuteUpdateAsync(s => s.SetProperty(a => a.AcknowledgedAt, (DateTimeOffset?)now), ct);
    }

    // ── Admin monitoring ─────────────────────────────────────────────────────────────────────────

    public async Task<AccessActivationLedgerResponse> ListLedgerAsync(
        string? status,
        string? userId,
        int take,
        CancellationToken ct)
    {
        var query = db.LearnerAccessActivations.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(a => a.Status == normalized);
        }

        if (!string.IsNullOrWhiteSpace(userId))
        {
            var normalizedUser = userId.Trim();
            query = query.Where(a => a.UserId == normalizedUser);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.CreatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);

        var userIds = rows.Select(r => r.UserId).Distinct().ToList();
        var emails = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToDictionaryAsync(u => u.Id, u => u.Email, StringComparer.Ordinal, ct);

        var emailEventIds = rows.Where(r => r.EmailEventId != null).Select(r => r.EmailEventId!).Distinct().ToList();
        var attempts = emailEventIds.Count == 0
            ? new List<NotificationDeliveryAttempt>()
            : await db.NotificationDeliveryAttempts.AsNoTracking()
                .Where(a => emailEventIds.Contains(a.NotificationEventId) && a.Channel == NotificationChannel.Email)
                .ToListAsync(ct);
        var attemptsByEvent = attempts
            .GroupBy(a => a.NotificationEventId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.AttemptedAt).ToList(), StringComparer.Ordinal);
        var events = emailEventIds.Count == 0
            ? new Dictionary<string, NotificationEvent>(StringComparer.Ordinal)
            : await db.NotificationEvents.AsNoTracking()
                .Where(e => emailEventIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, StringComparer.Ordinal, ct);

        var items = rows.Select(r =>
        {
            var history = r.EmailEventId is not null && attemptsByEvent.TryGetValue(r.EmailEventId, out var found)
                ? found
                : new List<NotificationDeliveryAttempt>();
            NotificationEvent? emailEvent = null;
            if (r.EmailEventId is not null)
            {
                events.TryGetValue(r.EmailEventId, out emailEvent);
            }

            var attempt = history.Count > 0 ? history[^1] : null;
            emails.TryGetValue(r.UserId, out var email);
            return new AccessActivationLedgerRow(
                r.Id,
                r.UserId,
                MaskEmail(email),
                r.Kind,
                r.ProductName ?? r.EntityId,
                r.ProductCategory ?? string.Empty,
                r.Label,
                r.Trigger,
                r.Status,
                r.StatusReason,
                r.Attempts,
                r.CreatedAt,
                r.EffectiveAt,
                r.DeliveredAt,
                r.AcknowledgedAt,
                r.EmailEventId,
                r.EmailState,
                attempt?.Status.ToString().ToLowerInvariant(),
                attempt is { Status: NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Suppressed or NotificationDeliveryStatus.Bounced }
                    ? attempt.ErrorMessage ?? attempt.ErrorCode
                    : null,
                attempt?.AttemptedAt,
                LearnerAccessEmailTemplate.TemplateId,
                BuildEmailDelivery(r, emailEvent, history));
        }).ToList();

        return new AccessActivationLedgerResponse(total, items);
    }

    /// <summary>
    /// Safe resend: only a delivered activation whose access is STILL usable, and it re-sends the e-mail only (no second
    /// bell entry, no second dashboard popup). Each resend is its own event so the delivery audit keeps every attempt.
    /// </summary>
    public async Task<(bool Sent, string? Reason)> ResendEmailAsync(string activationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var row = await db.LearnerAccessActivations.FirstOrDefaultAsync(a => a.Id == activationId, ct);
        if (row is null)
        {
            return (false, "not_found");
        }

        if (row.Status != LearnerAccessActivationStatuses.Delivered)
        {
            return (false, "not_delivered");
        }

        var resolution = await ResolveAsync(row, now, ct);
        if (resolution.Outcome != Outcome.Ready || resolution.Access is not { } access)
        {
            return (false, resolution.Reason ?? "not_usable");
        }

        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == row.UserId, ct);
        if (learner is null || string.IsNullOrWhiteSpace(learner.AuthAccountId))
        {
            return (false, "no_account");
        }

        // Never e-mail an unverified address (a held confirmation goes out by itself once the address is verified).
        var verified = await db.ApplicationUserAccounts.AsNoTracking()
            .AnyAsync(a => a.Id == learner.AuthAccountId && a.EmailVerifiedAt != null, ct);
        if (!verified)
        {
            return (false, "email_unverified");
        }

        if (row.EmailEventId is not null)
        {
            var lastEventAt = await db.NotificationEvents.AsNoTracking()
                .Where(e => e.Id == row.EmailEventId)
                .Select(e => (DateTimeOffset?)e.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (lastEventAt is { } last && now - last < ResendCooldown)
            {
                return (false, "too_soon");
            }
        }

        var eventId = await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerAccessGrantedEmail,
            row.UserId,
            "LearnerAccessEmail",
            $"{row.Id}-resend-{now:yyyyMMddHHmmss}",
            "v1",
            EmailPayload(FirstNameOf(learner.DisplayName), new[] { ToEmailItem(access) }, await ResolveBasesAsync(ct)),
            ct);
        row.EmailEventId = eventId ?? row.EmailEventId;
        row.EmailState = LearnerAccessEmailStates.Sent;
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    /// <summary>
    /// Folds the activation's e-mail state, the notification event and every real delivery attempt into ONE honest stage.
    /// The activation only records that the event was handed to the notification pipeline; whether the policy suppressed it,
    /// the provider refused it, accepted it or delivered it is read from the attempts, never assumed.
    /// </summary>
    internal static AccessEmailDelivery BuildEmailDelivery(
        LearnerAccessActivation row,
        NotificationEvent? emailEvent,
        IReadOnlyList<NotificationDeliveryAttempt> attempts)
    {
        var history = attempts
            .OrderBy(a => a.AttemptedAt)
            .Select(a => new AccessEmailAttempt(
                a.Status.ToString().ToLowerInvariant(),
                a.AttemptedAt,
                a.CompletedAt,
                a.ErrorCode,
                a.Status is NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Suppressed or NotificationDeliveryStatus.Bounced
                    ? a.ErrorMessage ?? a.ErrorCode
                    : null,
                a.MessageId))
            .ToList();

        static AccessEmailDelivery Of(string stage, string label, IReadOnlyList<AccessEmailAttempt> history) =>
            new(stage, label, null, null, null, null, null, history.Count, history);

        if (row.EmailState == LearnerAccessEmailStates.HeldUnverified)
        {
            return Of("held", "Held until the address is verified", history);
        }

        if (row.EmailState == LearnerAccessEmailStates.Skipped)
        {
            return Of("skipped", "Not sent (access no longer usable)", history);
        }

        if (row.EmailEventId is null)
        {
            return Of("none", "No e-mail", history);
        }

        var accepted = attempts
            .Where(a => a.Status is NotificationDeliveryStatus.Sent or NotificationDeliveryStatus.Delivered
                or NotificationDeliveryStatus.Opened or NotificationDeliveryStatus.Clicked or NotificationDeliveryStatus.Bounced)
            .OrderBy(a => a.AttemptedAt)
            .LastOrDefault();
        var delivered = attempts
            .Where(a => a.Status is NotificationDeliveryStatus.Delivered or NotificationDeliveryStatus.Opened or NotificationDeliveryStatus.Clicked)
            .OrderBy(a => a.CompletedAt ?? a.AttemptedAt)
            .LastOrDefault();
        var latest = attempts.OrderBy(a => a.AttemptedAt).LastOrDefault();
        var queuedAt = emailEvent?.CreatedAt;

        string stage;
        string label;
        string? error = null;
        if (delivered is not null)
        {
            (stage, label) = ("delivered", "Delivered");
        }
        else if (latest is { Status: NotificationDeliveryStatus.Bounced })
        {
            (stage, label) = ("bounced", "Bounced");
            error = latest.ErrorMessage ?? latest.ErrorCode;
        }
        else if (accepted is not null)
        {
            (stage, label) = ("accepted", "Provider accepted (delivery not yet confirmed)");
        }
        else if (latest is { Status: NotificationDeliveryStatus.Suppressed or NotificationDeliveryStatus.Unsubscribed })
        {
            (stage, label) = ("suppressed", "Suppressed");
            error = latest.ErrorMessage ?? latest.ErrorCode;
        }
        else if (latest is { Status: NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Expired })
        {
            (stage, label) = ("failed", "Failed (retrying)");
            error = latest.ErrorMessage ?? latest.ErrorCode;
        }
        else if (emailEvent is { State: AsyncState.Failed })
        {
            (stage, label) = ("failed", "Failed");
        }
        else
        {
            (stage, label) = ("queued", "Queued");
        }

        return new AccessEmailDelivery(
            stage,
            label,
            queuedAt,
            accepted?.AttemptedAt,
            delivered is null ? null : delivered.CompletedAt ?? delivered.AttemptedAt,
            (delivered ?? accepted)?.MessageId,
            error,
            attempts.Count,
            history);
    }

    private static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            return "n/a";
        }

        var at = email.IndexOf('@', StringComparison.Ordinal);
        var local = email[..at];
        var domain = email[(at + 1)..];
        var head = local.Length <= 1 ? local : local[..1];
        return $"{head}***@{domain}";
    }
}
