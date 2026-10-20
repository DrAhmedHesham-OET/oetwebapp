using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>One row of "My Active Courses &amp; Packages".</summary>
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
    bool CreditsInLedger);

public sealed record LearnerActiveAccessResponse(int Count, IReadOnlyList<LearnerActiveAccessItem> Items);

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
    string TemplateId);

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
    /// Everything the learner can use right now: started, within expiry, entitlement released, access-granting status.
    /// Primary is a highlight, never a filter. Pending, upcoming, frozen, suspended and expired items are not listed.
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
        var plans = await LoadPlansAsync(courses.Select(s => s.PlanId).Distinct().ToList(), ct);

        var primary = courses.FirstOrDefault(s => !string.IsNullOrWhiteSpace(learner?.PrimaryPlanCode)
                && string.Equals(s.PlanId, learner!.PrimaryPlanCode, StringComparison.OrdinalIgnoreCase))
            ?? courses.FirstOrDefault(s => string.Equals(s.PlanId, learner?.CurrentPlanId, StringComparison.OrdinalIgnoreCase))
            ?? courses.FirstOrDefault();

        var result = new List<LearnerActiveAccessItem>();
        foreach (var subscription in courses.OrderByDescending(s => s.Id == primary?.Id).ThenByDescending(s => s.StartedAt))
        {
            plans.TryGetValue(subscription.PlanId, out var plan);
            var (category, path, label) = ClassifyPlan(plan?.ProductCategory, plan?.Code ?? subscription.PlanId);
            result.Add(new LearnerActiveAccessItem(
                subscription.Id,
                LearnerAccessActivationKinds.Subscription,
                plan?.Name ?? subscription.PlanId,
                category,
                CategoryLabel(category),
                "active",
                subscription.Id == primary?.Id,
                subscription.StartedAt,
                subscription.ExpiresAt,
                label,
                path,
                false));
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
                    category == "assessment"));
            }
        }

        return new LearnerActiveAccessResponse(result.Count, result);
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
        var latestAttempt = attempts
            .GroupBy(a => a.NotificationEventId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AttemptedAt).First(), StringComparer.Ordinal);

        var items = rows.Select(r =>
        {
            NotificationDeliveryAttempt? attempt = null;
            if (r.EmailEventId is not null)
            {
                latestAttempt.TryGetValue(r.EmailEventId, out attempt);
            }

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
                attempt?.ErrorMessage ?? attempt?.ErrorCode,
                attempt?.AttemptedAt,
                LearnerAccessEmailTemplate.TemplateId);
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
