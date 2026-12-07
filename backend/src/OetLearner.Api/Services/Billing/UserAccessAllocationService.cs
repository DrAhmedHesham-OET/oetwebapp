using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AccessActivation;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Admin per-user access allocation for the manual "Add User" feature: grant/remove
/// packages (multiple subscriptions per user), grant add-ons, and declaratively set the
/// per-user scope (module overrides, Materials-folder + Recall-set allow-lists, explicit video
/// allocations with automatic inclusion of newly published videos, and the master login-expiry
/// gate). Grants reuse <see cref="SubscriptionBundleInitializer"/> and
/// <see cref="IAddonGrantProcessor"/> so entitlements/AI credits stay consistent and idempotent.
/// </summary>
public sealed class UserAccessAllocationService(
    LearnerDbContext db,
    IAddonGrantProcessor addonGrantProcessor,
    TimeProvider timeProvider,
    IAiPackageCreditService? aiPackageCreditService = null,
    ExamFormatChangeService? examFormatChange = null)
{
    /// <summary>Statuses that actually grant access — mirrors the set
    /// <c>EffectiveEntitlementResolver.TryResolveEffectivePackage</c> resolves. Frozen is
    /// deliberately absent: a frozen package resolves to no entitlements.</summary>
    private static readonly SubscriptionStatus[] AccessGrantingStatuses =
    {
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
    };

    /// <summary>Statuses that still own the plan slot: access-granting plus Frozen, which
    /// is paused-but-owned. Re-granting one of these adjusts it in place rather than
    /// creating a duplicate row.</summary>
    private static readonly SubscriptionStatus[] AllocatedStatuses =
    {
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
        SubscriptionStatus.Frozen,
    };

    public async Task<UserAccessDto> GetAccessAsync(string userId, CancellationToken ct)
    {
        if (aiPackageCreditService is not null)
        {
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }

        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("user_not_found", "User not found.");

        // Draft is an internal checkout-lifecycle state, never a course allocation:
        // one row is scaffolded when a quote is created and only becomes
        // Pending/Active once a payment actually completes. Every other
        // subscription listing already excludes it — learner
        // (BillingSubscriptionEndpoints.QueryUserSubscriptions), the admin billing
        // list (AdminService.GetBillingSubscriptionsAsync), the admin user summary
        // card (AdminService.BuildLearnerSubscriptionAsync) and the fulfilment queue.
        // This one did not, so abandoned checkouts surfaced in admin User Management
        // as "Status: Draft · Starts <date> · No expiry" rows that read as owned
        // courses (owner P0 report, 15 Sep 2026). Auto-pending rows are deliberately
        // still shown here: an admin needs to see what is awaiting fulfilment.
        var subs = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && s.Status != SubscriptionStatus.Cancelled
                && s.Status != SubscriptionStatus.Draft)
            .OrderByDescending(s => s.ChangedAt)
            .ToListAsync(ct);
        var visibleSubs = subs.Where(s => !IsStandaloneAddonPlan(s.PlanId)).ToList();

        var planCodes = visibleSubs.Select(s => s.PlanId).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        var matchingPlans = await db.BillingPlans.AsNoTracking()
            .Where(p => planCodes.Contains(p.Code) || planCodes.Contains(p.Id))
            .ToListAsync(ct);
        var planMap = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in matchingPlans)
        {
            planMap.TryAdd(p.Code, p);
            planMap.TryAdd(p.Id, p);
        }

        var primarySubscription = ResolvePrimaryFor(learner, visibleSubs, planMap);

        var subIds = subs.Select(s => s.Id).ToList();
        var now = timeProvider.GetUtcNow();
        var addOns = await db.SubscriptionItems.AsNoTracking()
            .Where(i => subIds.Contains(i.SubscriptionId)
                && i.Status == SubscriptionItemStatus.Active
                && i.StartsAt <= now
                && (i.EndsAt == null || i.EndsAt > now))
            .Select(i => new UserAccessAddonDto(i.ItemCode, i.SubscriptionId))
            .ToListAsync(ct);

        var moduleOverrides = await db.UserModuleOverrides.AsNoTracking()
            .Where(o => o.UserId == userId)
            .Select(o => new UserAccessModuleDto(o.ModuleKey, o.Enabled))
            .ToListAsync(ct);

        var folderIds = await db.UserMaterialFolderAccesses.AsNoTracking()
            .Where(x => x.UserId == userId).Select(x => x.FolderId).ToListAsync(ct);

        var videoIds = await db.UserVideoAccesses.AsNoTracking()
            .Where(x => x.UserId == userId).Select(x => x.VideoId).ToListAsync(ct);

        var recallSetCodes = await db.UserRecallSetAccesses.AsNoTracking()
            .Where(x => x.UserId == userId).Select(x => x.RecallSetCode).ToListAsync(ct);

        var subscriptionDtos = visibleSubs.Select(s => {
            var planObj = planMap.TryGetValue(s.PlanId, out var p) ? p : null;
            var planName = planObj?.Name ?? s.PlanId;
            var isPrimary = primarySubscription?.Id == s.Id;
            return new UserAccessSubscriptionDto(
                s.Id,
                s.PlanId,
                planName,
                s.Status.ToString(),
                s.ExpiresAt,
                isPrimary,
                s.StartedAt,
                s.FulfilmentStatus);
        }).ToList();

        return new UserAccessDto(
            subscriptionDtos,
            addOns,
            moduleOverrides,
            folderIds,
            recallSetCodes,
            learner.AccessExpiresAt,
            videoIds,
            PackageModulesFor(visibleSubs, planMap, now).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>
    /// What the learner's current packages grant before any per-user switch (the editor shows this as the starting
    /// state of the four module boxes, so an unchecked box means "the package does not include it", never merely
    /// "no override stored"). Same eligibility as <c>EffectiveEntitlementResolver.TryResolveEffectivePackage</c>.
    /// </summary>
    private static IReadOnlySet<string> PackageModulesFor(
        IEnumerable<Subscription> subscriptions,
        IReadOnlyDictionary<string, BillingPlan> planMap,
        DateTimeOffset now)
        => UserModuleSwitches.GrantedBy(subscriptions
            .Where(s => AccessGrantingStatuses.Contains(s.Status)
                && SubscriptionStateMachine.IsWithinAccessWindow(s, now)
                && !IsStandaloneAddonPlan(s.PlanId))
            .Select(s => planMap.TryGetValue(s.PlanId, out var plan) ? plan : null)
            .Where(plan => plan is not null && !ManualDeliveryPolicy.IsExternalOnly(plan))
            .Select(plan => plan!.DashboardModulesJson));

    public async Task<UserAccessDto> GrantPackageAsync(
        string adminId, string adminName, string userId, AdminUserAccessPackageRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.PlanCode))
        {
            throw ApiException.Validation("plan_required", "A billing plan code is required.");
        }

        var learner = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("user_not_found", "User not found.");

        var planCode = request.PlanCode.Trim();
        var plan = await db.BillingPlans.FirstOrDefaultAsync(p => p.Code == planCode || p.Id == planCode, ct)
            ?? throw ApiException.Validation("plan_not_found", $"Billing plan '{planCode}' was not found.");

        var now = timeProvider.GetUtcNow();
        var startsAt = request.StartsAt ?? now;

        await EnsureProfessionMatchAsync(adminId, adminName, learner, plan, request.OverrideProfessionMismatch, ct);

        // Final Master brief (30 Oct 2026) + owner QA 31 Oct: an admin grant of a Full / Complete / Crash bundle states the exam mode
        // explicitly (Computer receives the website Listening and Reading exams, Paper does not).
        bool? computerBasedOverride = null;
        if (!string.IsNullOrWhiteSpace(request.ExamMode))
        {
            var requestedMode = request.ExamMode.Trim().ToLowerInvariant();
            if (requestedMode is not ("computer" or "paper"))
            {
                throw ApiException.Validation("exam_mode_invalid", "Exam mode must be 'computer' or 'paper'.");
            }
            computerBasedOverride = requestedMode == "computer";
        }

        // Admin control of exam format (5 Dec 2026): an explicit Exam Format on a booking or grant is saved as the learner's format the
        // moment the grant is saved, and Paper-Based is refused for a profession other than Medicine and Nursing on a re-grant too.
        var formatChosen = computerBasedOverride;
        if (formatChosen == false && !OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaperEligible(learner.ActiveProfessionId))
        {
            throw OetLearner.Api.Services.Entitlements.ExamFormatPolicy.PaperNotAvailable();
        }

        // Idempotent: if a subscription for this plan already exists — live, or
        // Pending awaiting manual fulfilment (Pending owns its plan slot exactly like
        // an Active one; see SubscriptionStateMachine.CurrentOwnershipStatuses) —
        // adjust it in place rather than creating a duplicate row. Without the Pending
        // check here, granting this exact package to a learner whose purchase is
        // still sitting in the Pending Fulfilment queue created a second, parallel
        // subscription: the original stayed stuck (silently orphaned, still cluttering
        // that queue) while the new row got its own, differently-keyed entitlement
        // grant — the two admin views would disagree about whether the order was done.
        var existing = await db.Subscriptions.FirstOrDefaultAsync(
            s => s.UserId == userId && s.PlanId == plan.Code
                && (AllocatedStatuses.Contains(s.Status) || s.Status == SubscriptionStatus.Pending), ct);

        if (existing is not null)
        {
            var wasPendingFulfilment = existing.Status == SubscriptionStatus.Pending;

            var regrantStatusBefore = existing.Status;
            var regrantStartBefore = existing.StartedAt;
            var regrantEndBefore = existing.ExpiresAt;
            if (request.StartsAt.HasValue) existing.StartedAt = startsAt;
            if (request.ExpiresAt.HasValue) existing.ExpiresAt = request.ExpiresAt;
            // One-time plans have no billing renewal — keep NextRenewalAt pinned to
            // the real access end across re-grants (mirrors the create path below).
            if (!plan.IsRenewable || plan.DurationMonths <= 0)
            {
                existing.NextRenewalAt = existing.ExpiresAt ?? existing.NextRenewalAt;
            }
            existing.ChangedAt = now;

            if (wasPendingFulfilment)
            {
                // This grant IS the hand-over for an order that was awaiting manual
                // fulfilment — activate it and clear it from the Pending Fulfilment
                // queue so Billing Ops and User Management never disagree about
                // whether this order is done.
                SubscriptionStateMachine.Transition(existing, SubscriptionStatus.Active, "admin_manual_grant_fulfilment");
                existing.FulfilmentStatus = FulfilmentStatuses.Fulfilled;
            }

            if (request.MakePrimary)
            {
                learner.CurrentPlanId = plan.Code;
                learner.PrimaryPlanCode = plan.Code;
            }

            // Re-granting a package the learner already uses with different dates is an access change (a pending order
            // released by this grant is announced by the activation interceptor instead).
            if (!wasPendingFulfilment && WasUsableByLearner(regrantStatusBefore))
            {
                var regrantChanges = await DescribeDateChangesAsync(
                    plan.Code, regrantStartBefore, regrantEndBefore, existing.StartedAt, existing.ExpiresAt, false, ct);
                await AccessChangeRecorder.StageAsync(db, userId, LearnerAccessActivationTriggers.DatesChanged, regrantChanges, timeProvider, ct);
            }

            if (wasPendingFulfilment && !ManualDeliveryPolicy.IsExternalOnly(plan))
            {
                // Releasing a pending order grants the whole package, like every other fulfilment path: an old per-user
                // "off" switch must not hide a module it includes. Audited, idempotent.
                await UserModuleSwitches.ClearStaleDenialsAsync(
                    db, userId, plan.DashboardModulesJson, "Admin package grant", adminId, adminName, now, ct);
            }

            await db.SaveChangesAsync(ct);
            await TryGrantCourseGiftCreditsAsync(userId, plan, existing, startsAt, computerBasedOverride, ct);
            await ApplyChosenExamFormatAsync(adminId, adminName, userId, formatChosen, plan.Code, ct);
            if (aiPackageCreditService is not null)
            {
                await aiPackageCreditService.UpdateGrantWindowAsync(
                    userId,
                    existing.Id,
                    existing.StartedAt,
                    existing.ExpiresAt,
                    ct);
            }
            await SyncAccessExpiryAsync(learner, ct);
            await AuditAsync(adminId, adminName, "Package Re-granted", existing.Id,
                $"Adjusted package {plan.Code} for {userId}", ct);
            // A package granted to an account that is frozen right now is paused at once (its validity starts at the resume).
            await new OetLearner.Api.Services.AccountFreezePauser(db, timeProvider).ReconcileActiveFreezeAsync(userId, ct);
            return await GetAccessAsync(userId, ct);
        }

        // Product rule 5 Dec 2026: a NEW package for a profession other than Medicine or Nursing is Computer-Based only. The grant
        // defaults to Computer-Based (the admin is not asked to choose) and an explicit Paper-Based choice is refused. Re-granting a
        // package the learner already holds (the branch above) is an adjustment of an existing subscription and is left as it was.
        if (!OetLearner.Api.Services.Entitlements.ExamFormatPolicy.IsPaperEligible(learner.ActiveProfessionId))
        {
            if (computerBasedOverride == false)
            {
                throw ApiException.Validation(
                    "paper_not_available_for_profession",
                    "Paper-Based is only available for Medicine and Nursing. Grant this package as Computer-Based.",
                    [new ApiFieldError("examMode", "paper_not_available_for_profession", "Choose Computer-Based.")]);
            }

            computerBasedOverride = true;
        }

        if (computerBasedOverride is null && PlanNeedsExamMode(plan) && !await HasSavedExamModeAsync(userId, ct))
        {
            throw ApiException.Validation(
                "exam_mode_required",
                $"{plan.Name} grants website Listening and Reading exams only to Computer-Based candidates. Choose Computer-Based or Paper-Based for this grant.");
        }

        var subscription = new Subscription
        {
            Id = $"sub-{Guid.NewGuid():N}",
            UserId = userId,
            PlanId = plan.Code,
            PlanVersionId = null,
            Status = SubscriptionStatus.Active,
            StartedAt = startsAt,
            ChangedAt = now,
            NextRenewalAt = startsAt.AddMonths(Math.Max(1, plan.DurationMonths)),
            PriceAmount = plan.Price,
            Currency = plan.Currency,
            Interval = plan.Interval,
        };
        // Bundled entitlements + access-duration expiry anchored on the start date
        // (plan.AccessDurationDays, 180 by default); then honour a custom expiry.
        SubscriptionBundleInitializer.ApplyBundle(subscription, plan, startsAt);
        if (request.ExpiresAt.HasValue) subscription.ExpiresAt = request.ExpiresAt;
        // A one-time package has no billing renewal: mirror the real access end into
        // NextRenewalAt instead of an invented start+months date, so "Next renewal"
        // surfaces and lifecycle notifications never contradict the actual expiry.
        // Genuinely renewable plans keep their billing-cycle date.
        if (!plan.IsRenewable || plan.DurationMonths <= 0)
        {
            subscription.NextRenewalAt = subscription.ExpiresAt ?? subscription.NextRenewalAt;
        }
        // A second grant must never move Primary unless the admin asks for it. For a learner whose Primary is only IMPLICIT
        // (no stored plan, or one that matches none of their packages) the "most recently changed" package would silently
        // become Primary the moment this one is added, so pin the current Primary explicitly first.
        if (!request.MakePrimary)
        {
            var ownedSubscriptions = await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId
                    && s.PlanId != Subscription.StandaloneAddonPlanId
                    && AccessGrantingStatuses.Contains(s.Status))
                .ToListAsync(ct);
            if (ownedSubscriptions.Count > 0)
            {
                var ownedPlanCodes = ownedSubscriptions.Select(s => s.PlanId).Distinct().ToList();
                var ownedPlans = await db.BillingPlans.AsNoTracking()
                    .Where(p => ownedPlanCodes.Contains(p.Code) || ownedPlanCodes.Contains(p.Id))
                    .ToListAsync(ct);
                var ownedPlanMap = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
                foreach (var ownedPlan in ownedPlans)
                {
                    ownedPlanMap.TryAdd(ownedPlan.Code, ownedPlan);
                    ownedPlanMap.TryAdd(ownedPlan.Id, ownedPlan);
                }

                var currentPrimary = ResolvePrimaryFor(learner, ownedSubscriptions, ownedPlanMap);
                if (currentPrimary is not null)
                {
                    // Durable: PrimaryPlanCode is never overwritten by the dashboard (CurrentPlanId is).
                    learner.PrimaryPlanCode = currentPrimary.PlanId;
                    learner.CurrentPlanId = currentPrimary.PlanId;
                }
            }
        }

        db.Subscriptions.Add(subscription);

        if (request.MakePrimary || string.IsNullOrWhiteSpace(learner.CurrentPlanId))
        {
            learner.CurrentPlanId = plan.Code;
        }

        // Primary: the admin's explicit choice, or the first package the learner ever gets. A second grant never moves it.
        if (request.MakePrimary || string.IsNullOrWhiteSpace(learner.PrimaryPlanCode))
        {
            learner.PrimaryPlanCode = plan.Code;
        }

        if (request.GrantIncludedCredits && plan.IncludedCredits > 0)
        {
            var wallet = await db.Wallets.FirstOrDefaultAsync(w => w.UserId == userId, ct);
            if (wallet is null)
            {
                wallet = new Wallet
                {
                    Id = $"wallet-{Guid.NewGuid():N}",
                    UserId = userId,
                    CreditBalance = 0,
                    LedgerSummaryJson = "[]",
                    LastUpdatedAt = now,
                };
                db.Wallets.Add(wallet);
            }
            wallet.CreditBalance += plan.IncludedCredits;
            wallet.LastUpdatedAt = now;
            db.WalletTransactions.Add(new WalletTransaction
            {
                Id = Guid.NewGuid(),
                WalletId = wallet.Id,
                TransactionType = "admin_grant",
                Amount = plan.IncludedCredits,
                BalanceAfter = wallet.CreditBalance,
                ReferenceType = "subscription",
                ReferenceId = subscription.Id,
                Description = $"Admin allocated {plan.Code}: granted {plan.IncludedCredits} credits",
                CreatedBy = adminId,
                CreatedAt = now,
            });
        }

        if (!ManualDeliveryPolicy.IsExternalOnly(plan))
        {
            // One grant gives the whole package, like automatic activation / proof approval / Mark as Fulfilled: an old
            // per-user "off" switch must not hide a module the package includes. Audited, idempotent.
            await UserModuleSwitches.ClearStaleDenialsAsync(
                db, userId, plan.DashboardModulesJson, "Admin package grant", adminId, adminName, now, ct);
        }

        await db.SaveChangesAsync(ct);
        await TryGrantCourseGiftCreditsAsync(userId, plan, subscription, startsAt, computerBasedOverride, ct);
        await ApplyChosenExamFormatAsync(adminId, adminName, userId, formatChosen, plan.Code, ct);

        await SyncAccessExpiryAsync(learner, ct);
        await AuditAsync(adminId, adminName, "Package Granted", subscription.Id,
            $"Granted package {plan.Code} to {userId} (starts {startsAt:u}, expires {(subscription.ExpiresAt is { } e ? e.ToString("u") : "never")}"
            + (computerBasedOverride is { } computer ? $", exam mode {(computer ? "computer" : "paper")}" : "") + ")"
            + (string.IsNullOrWhiteSpace(request.Reason) ? "" : $"; reason: {request.Reason}"), ct);
        // A package granted to an account that is frozen right now is paused at once (its validity starts at the resume).
        await new OetLearner.Api.Services.AccountFreezePauser(db, timeProvider).ReconcileActiveFreezeAsync(userId, ct);
        return await GetAccessAsync(userId, ct);
    }

    public async Task<UserAccessDto> RemovePackageAsync(
        string adminId, string adminName, string userId, string subscriptionId, CancellationToken ct)
    {
        var (learner, sub) = await LoadPackageAsync(userId, subscriptionId, ct);

        // Reverse package-scoped admin credits before changing the subscription. This
        // keeps removal atomic when a shared wallet no longer has enough balance to
        // safely reverse the exact package grant.
        var reversedCredits = await ReverseAdminGrantedCreditsAsync(adminId, sub, ct);
        await ReverseLinkedAddOnsAsync(userId, sub, ct);
        if (aiPackageCreditService is not null)
        {
            foreach (var sourceReference in AiPackageCreditSources.PlanKeys(sub.Id, sub.PlanId))
            {
                await aiPackageCreditService.ReverseGrantsAsync(userId, sourceReference, ct);
            }
        }

        // Expired/Cancelled already grant nothing, and the state machine keeps Expired
        // terminal — removing one of those again is a no-op rather than a 409.
        var statusChanged = false;
        var statusBeforeRemoval = sub.Status;
        if (sub.Status is not (SubscriptionStatus.Expired or SubscriptionStatus.Cancelled))
        {
            SubscriptionStateMachine.Transition(sub, SubscriptionStatus.Cancelled, "admin_remove_package");
            statusChanged = true;
        }

        // Removing a package the learner could actually use is a real access change: tell them (one notice, same transaction).
        if (statusChanged && WasUsableByLearner(statusBeforeRemoval))
        {
            var removedPlanName = await PlanNameAsync(sub.PlanId, ct);
            await AccessChangeRecorder.StageAsync(
                db,
                userId,
                LearnerAccessActivationTriggers.PackageRemoved,
                new[] { new AccessChangeEntry("removed", removedPlanName, $"Removed: {removedPlanName} is no longer active on your account") },
                timeProvider,
                ct);
        }

        await RepointPrimaryAwayFromAsync(learner, sub, ct);
        await db.SaveChangesAsync(ct);
        if (aiPackageCreditService is not null)
        {
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }
        await SyncAccessExpiryAsync(learner, ct);
        if (statusChanged || reversedCredits > 0)
        {
            await AuditAsync(adminId, adminName, "Package Removed", sub.Id,
                $"Cancelled package {sub.PlanId} for {userId}; reversed {reversedCredits} included credits", ct);
        }
        return await GetAccessAsync(userId, ct);
    }

    public async Task<UserAccessDto> SetPrimaryPackageAsync(
        string adminId, string adminName, string userId, string subscriptionId, CancellationToken ct)
    {
        var (learner, sub) = await LoadPackageAsync(userId, subscriptionId, ct);
        if (!AccessGrantingStatuses.Contains(sub.Status))
        {
            throw ApiException.Conflict(
                "package_not_current",
                "Only an active package can be selected as the learner's primary package.");
        }

        var previousPlanId = learner.PrimaryPlanCode ?? learner.CurrentPlanId;
        learner.CurrentPlanId = sub.PlanId;
        learner.PrimaryPlanCode = sub.PlanId;
        await db.SaveChangesAsync(ct);
        await AuditAsync(adminId, adminName, "Primary Package Changed", sub.Id,
            $"Changed primary package for {userId} from {previousPlanId ?? "none"} to {sub.PlanId}", ct);
        return await GetAccessAsync(userId, ct);
    }

    /// <summary>Reversibly park a package: Suspended grants nothing (the resolver ignores
    /// it) but the row, its bundled counters and its expiry survive for
    /// <see cref="RestorePackageAsync"/>.</summary>
    public async Task<UserAccessDto> SuspendPackageAsync(
        string adminId, string adminName, string userId, string subscriptionId, CancellationToken ct)
    {
        var (learner, sub) = await LoadPackageAsync(userId, subscriptionId, ct);

        var statusBeforeSuspend = sub.Status;
        SubscriptionStateMachine.Transition(sub, SubscriptionStatus.Suspended, "admin_suspend_package");

        if (WasUsableByLearner(statusBeforeSuspend))
        {
            var pausedPlanName = await PlanNameAsync(sub.PlanId, ct);
            await AccessChangeRecorder.StageAsync(
                db,
                userId,
                LearnerAccessActivationTriggers.PackageSuspended,
                new[] { new AccessChangeEntry("removed", pausedPlanName, $"Paused: {pausedPlanName} is temporarily unavailable on your account") },
                timeProvider,
                ct);
        }

        await RepointPrimaryAwayFromAsync(learner, sub, ct);
        await db.SaveChangesAsync(ct);
        if (aiPackageCreditService is not null)
        {
            // Suspended grants nothing: park this package's AI lots (balances
            // preserved for restore) and reconcile orphaned allowances.
            await aiPackageCreditService.ParkSubscriptionLotsAsync(userId, sub.Id, ct);
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }
        await SyncAccessExpiryAsync(learner, ct);
        await AuditAsync(adminId, adminName, "Package Suspended", sub.Id,
            $"Suspended package {sub.PlanId} for {userId}", ct);
        return await GetAccessAsync(userId, ct);
    }

    /// <summary>Undo a suspend or a remove — both land the package back on Active with its
    /// original expiry. An Expired package cannot be restored; re-grant it instead.</summary>
    public async Task<UserAccessDto> RestorePackageAsync(
        string adminId, string adminName, string userId, string subscriptionId, CancellationToken ct)
    {
        var (learner, sub) = await LoadPackageAsync(userId, subscriptionId, ct);

        SubscriptionStateMachine.Transition(sub, SubscriptionStatus.Active, "admin_restore_package");

        if (string.IsNullOrWhiteSpace(learner.CurrentPlanId)) learner.CurrentPlanId = sub.PlanId;

        await db.SaveChangesAsync(ct);
        if (aiPackageCreditService is not null)
        {
            // Revive this package's parked lots whose validity is still open,
            // then reconcile. Reversed/consumed lots are never revived.
            await aiPackageCreditService.UnparkSubscriptionLotsAsync(userId, sub.Id, ct);
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }
        await SyncAccessExpiryAsync(learner, ct);
        await AuditAsync(adminId, adminName, "Package Restored", sub.Id,
            $"Restored package {sub.PlanId} for {userId}", ct);
        return await GetAccessAsync(userId, ct);
    }
    /// <summary>Absolute replacement of a saved package's effective access dates (PDF
    /// date-override): provided Start/End values replace the previous ones (not additive),
    /// the End cannot precede the Start, and a past End expires the package immediately.
    /// Only the selected package is touched — unrelated packages and separately purchased
    /// AI packages are never modified. Course-gifted AI credit lots sourced from this exact
    /// subscription have their valid-until moved in lock-step via
    /// <see cref="IAiPackageCreditService.UpdateGrantExpiryAsync"/>.</summary>
    public async Task<UserAccessDto> UpdatePackageDatesAsync(
        string adminId, string adminName, string userId, string subscriptionId,
        AdminUserAccessPackageDatesRequest request, CancellationToken ct)
    {
        if (request.StartsAt is null && request.ExpiresAt is null && !request.ClearExpiresAt)
        {
            throw ApiException.Validation(
                "dates_required",
                "Provide a start date, an expiry date, or tick 'no expiry'.");
        }

        var (learner, sub) = await LoadPackageAsync(userId, subscriptionId, ct);

        var startsAt = request.StartsAt ?? sub.StartedAt;
        var expiresAt = request.ClearExpiresAt ? null : request.ExpiresAt ?? sub.ExpiresAt;
        // End-before-start is nonsensical for a live window — but a deliberately past
        // end date is the explicit "expire this package now" override, so it is allowed
        // to precede the start (the package simply expires immediately).
        if (expiresAt is { } end && end > timeProvider.GetUtcNow() && end < startsAt)
        {
            throw ApiException.Validation(
                "expiry_before_start",
                "The end date cannot be before the start date.");
        }

        var previousStart = sub.StartedAt;
        var previousEnd = sub.ExpiresAt;
        var statusBeforeDates = sub.Status;
        sub.StartedAt = startsAt;
        sub.ExpiresAt = expiresAt;
        sub.ChangedAt = timeProvider.GetUtcNow();

        // A past end date expires the package immediately — same gate as natural expiry.
        // Access-granting statuses (Active / Trial / FreezeRequested) all allow -> Expired.
        if (expiresAt is { } pastEnd && pastEnd <= timeProvider.GetUtcNow()
            && AccessGrantingStatuses.Contains(sub.Status))
        {
            SubscriptionStateMachine.Transition(sub, SubscriptionStatus.Expired, "admin_date_override_expired");
            await RepointPrimaryAwayFromAsync(learner, sub, ct);
        }
        else if (sub.Status == SubscriptionStatus.Expired
            && (expiresAt is null || expiresAt > timeProvider.GetUtcNow()))
        {
            SubscriptionStateMachine.Transition(sub, SubscriptionStatus.Active, "admin_date_override_extended");
        }

        // A revived (Expired -> Active) package is announced by the activation interceptor as "restored"; any other
        // change to the dates of a package the learner can use is announced here.
        var revived = statusBeforeDates == SubscriptionStatus.Expired && sub.Status == SubscriptionStatus.Active;
        if (!revived && WasUsableByLearner(statusBeforeDates))
        {
            var dateChanges = await DescribeDateChangesAsync(
                sub.PlanId,
                previousStart,
                previousEnd,
                sub.StartedAt,
                sub.ExpiresAt,
                sub.Status == SubscriptionStatus.Expired,
                ct);
            await AccessChangeRecorder.StageAsync(db, userId, LearnerAccessActivationTriggers.DatesChanged, dateChanges, timeProvider, ct);
        }

        await db.SaveChangesAsync(ct);
        await SyncAccessExpiryAsync(learner, ct);

        // Keep the course-gifted AI credit lots granted from this subscription aligned:
        // a later end extends the linked (unused) credits, a past end expires them, and
        // clearing the expiry lifts their deadline. Used history is never touched.
        if (aiPackageCreditService is not null)
        {
            await aiPackageCreditService.UpdateGrantWindowAsync(userId, sub.Id, sub.StartedAt, sub.ExpiresAt, ct);
            // The date override may have expired or revived this package: park or
            // unpark ALL of its lots (including attached add-on lots, which the
            // window sync above does not cover) so effective entitlement follows
            // the new window immediately, then reconcile orphaned allowances.
            var now = timeProvider.GetUtcNow();
            var eligible = AccessGrantingStatuses.Contains(sub.Status)
                && sub.StartedAt <= now
                && (sub.ExpiresAt is null || sub.ExpiresAt > now);
            if (eligible)
            {
                await aiPackageCreditService.UnparkSubscriptionLotsAsync(userId, sub.Id, ct);
            }
            else
            {
                await aiPackageCreditService.ParkSubscriptionLotsAsync(userId, sub.Id, ct);
            }
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }

        await AuditAsync(adminId, adminName, "Package Dates Updated", sub.Id,
            $"Set package {sub.PlanId} for {userId}: start {startsAt:u}, end "
            + (expiresAt is { } e ? $"{e:u}" : "no expiry"), ct);
        return await GetAccessAsync(userId, ct);
    }

    public async Task<UserAccessDto> GrantAddonAsync(
        string adminId, string adminName, string userId, AdminUserAccessAddonRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.AddonCode))
        {
            throw ApiException.Validation("addon_required", "An add-on code is required.");
        }

        var addonCode = request.AddonCode.Trim();
        var addon = await db.BillingAddOns.AsNoTracking().FirstOrDefaultAsync(a => a.Code == addonCode, ct)
            ?? throw ApiException.Validation("addon_not_found", $"Add-on '{addonCode}' was not found.");
        if (OetLearner.Api.Services.MockExams.MockExamCommerce.IsMockExamProduct(addon.AddonKind))
        {
            // Mock Exam Centre units live in their own ledger; this path would grant nothing.
            throw ApiException.Validation("mock_exam_use_centre_grant",
                "Grant Mock Exam units from Admin > Mock Examination Centre > Candidates & grants, so they reach the Mock Exam ledger.");
        }

        // Resolve target subscription: explicit id, else a live course package,
        // else a hidden standalone container for AI / skill / mock packs that
        // do not require a parent (Quick Check, Reading Starter, Full Mocks, …).
        string targetSubId;
        var now = timeProvider.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(request.SubscriptionId))
        {
            targetSubId = request.SubscriptionId.Trim();
            var target = await db.Subscriptions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == targetSubId && s.UserId == userId, ct);
            if (target is null) throw ApiException.Validation("subscription_not_found", "Target subscription not found for this user.");
            if (!AccessGrantingStatuses.Contains(target.Status)
                || !SubscriptionStateMachine.IsWithinAccessWindow(target, now))
            {
                throw ApiException.Conflict("subscription_not_current", "Add-ons can only be attached to a current active package.");
            }
        }
        else
        {
            var primary = await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId
                    && AccessGrantingStatuses.Contains(s.Status)
                    && s.StartedAt <= now
                    && (s.ExpiresAt == null || s.ExpiresAt > now)
                    && s.PlanId != Subscription.StandaloneAddonPlanId)
                .OrderByDescending(s => s.ChangedAt)
                .FirstOrDefaultAsync(ct);
            if (primary is not null)
            {
                targetSubId = primary.Id;
            }
            else if (!addon.RequiresEligibleParent)
            {
                targetSubId = await EnsureStandaloneAddonSubscriptionAsync(userId, ct);
            }
            else
            {
                throw ApiException.Validation(
                    "addon_needs_package",
                    "This add-on needs an existing course package. Add a Full Course first.");
            }
        }

        var quantity = Math.Max(1, request.Quantity);
        // Each admin request is one idempotent grant event. The quantity is applied
        // atomically so counters, AI lots, and the subscription item stay aligned.
        var eventId = $"admin:{Guid.NewGuid():N}";
        var result = await addonGrantProcessor.ApplyAsync(
            eventId,
            targetSubId,
            addonCode,
            ct,
            quantity,
            AiPackageCreditSources.Addon(targetSubId, addon.Code));
        if (!result.Applied && !result.DuplicateSkipped)
        {
            throw ApiException.Validation(
                "addon_grant_failed",
                $"Unable to grant add-on '{addonCode}': {result.Reason ?? "unknown"}.");
        }

        await EnsureAddonSubscriptionItemAsync(targetSubId, addonCode, quantity, ct);
        if (IsTutorBookAddOn(addon))
        {
            await SetTutorBookUnlockedAsync(targetSubId, true, ct);
        }

        await AuditAsync(adminId, adminName, "Add-on Granted", targetSubId,
            $"Granted add-on {addonCode} x{quantity} to {userId} ({(result.Applied ? quantity : 0)} new)", ct);
        return await GetAccessAsync(userId, ct);
    }

    public async Task<UserAccessDto> RemoveAddonAsync(
        string adminId, string adminName, string userId, string addonCode, string? subscriptionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(addonCode))
        {
            throw ApiException.Validation("addon_required", "An add-on code is required.");
        }

        var code = addonCode.Trim();
        var now = timeProvider.GetUtcNow();
        var userSubIds = await db.Subscriptions.AsNoTracking()
            .Where(sub => sub.UserId == userId)
            .Select(sub => sub.Id)
            .ToListAsync(ct);
        var itemsQuery = db.SubscriptionItems.Where(item =>
            userSubIds.Contains(item.SubscriptionId)
            && item.ItemCode == code
            && item.Status == SubscriptionItemStatus.Active);
        if (!string.IsNullOrWhiteSpace(subscriptionId))
        {
            var targetId = subscriptionId.Trim();
            itemsQuery = itemsQuery.Where(item => item.SubscriptionId == targetId);
        }

        var items = await itemsQuery.ToListAsync(ct);

        foreach (var item in items)
        {
            item.Status = SubscriptionItemStatus.Cancelled;
            item.EndsAt = now;
            item.UpdatedAt = now;
            await addonGrantProcessor.ReverseAsync(
                $"admin-remove:{item.Id}",
                item.SubscriptionId,
                code,
                ct,
                Math.Max(1, item.Quantity),
                AiPackageCreditSources.Addon(item.SubscriptionId, code));
        }

        if (items.Count > 0)
        {
            // Removing an add-on the learner could use is a real access change: one notice, same transaction.
            var removedAddonName = await AddonNameAsync(code, ct);
            await AccessChangeRecorder.StageAsync(
                db,
                userId,
                LearnerAccessActivationTriggers.AddonRemoved,
                new[] { new AccessChangeEntry("removed", removedAddonName, $"Removed: {removedAddonName}") },
                timeProvider,
                ct);
            await db.SaveChangesAsync(ct);
        }

        if (aiPackageCreditService is not null)
        {
            await aiPackageCreditService.RecalculateObjectiveAllowancesAsync(userId, ct);
        }

        if (items.Count > 0)
        {
            var addon = await db.BillingAddOns.AsNoTracking().FirstOrDefaultAsync(a => a.Code == code, ct);
            if (addon is not null && IsTutorBookAddOn(addon))
            {
                foreach (var parentSubscriptionId in items.Select(item => item.SubscriptionId).Distinct())
                {
                    if (!await HasActiveTutorBookSourceAsync(userId, parentSubscriptionId, ct))
                    {
                        await SetTutorBookUnlockedAsync(parentSubscriptionId, false, ct);
                    }
                }
            }

            await AuditAsync(adminId, adminName, "Add-on Removed", userId,
                $"Removed add-on {code} x{items.Count} from {userId}", ct);
        }

        return await GetAccessAsync(userId, ct);
    }

    public async Task<UserAccessDto> PutScopeAsync(
        string adminId, string adminName, string userId, AdminUserAccessScopeRequest request, CancellationToken ct)
    {
        var learner = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("user_not_found", "User not found.");

        var now = timeProvider.GetUtcNow();
        // What this ONE admin save changes for the learner; sent as one consolidated "Your Access Has Been Updated" notice.
        var accessChanges = new List<AccessChangeEntry>();

        if (request.Modules is not null)
        {
            var existing = await db.UserModuleOverrides.Where(o => o.UserId == userId).ToListAsync(ct);

            // A switch is stored only when it DIFFERS from what the learner's packages grant: an unchanged box is
            // "no override", never a stored on/off. Saving the editor (or a Quick Grant preset) therefore cannot turn a
            // package's own modules off by accident, which used to leave paid learners with empty libraries.
            var userSubscriptions = await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId)
                .ToListAsync(ct);
            var planKeys = userSubscriptions.Select(s => s.PlanId).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
            var packagePlans = await db.BillingPlans.AsNoTracking()
                .Where(p => planKeys.Contains(p.Code) || planKeys.Contains(p.Id))
                .ToListAsync(ct);
            var packagePlanMap = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in packagePlans)
            {
                packagePlanMap.TryAdd(p.Code, p);
                packagePlanMap.TryAdd(p.Id, p);
            }
            var packageModules = PackageModulesFor(userSubscriptions, packagePlanMap, now);
            var requestedSwitches = request.Modules
                .Where(m => !string.IsNullOrWhiteSpace(m.ModuleKey))
                .GroupBy(m => m.ModuleKey.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => (ModuleKey: g.Key, g.Last().Enabled))
                .Where(m => m.Enabled != packageModules.Contains(m.ModuleKey))
                .ToList();

            accessChanges.AddRange(DescribeModuleChanges(
                existing
                    .GroupBy(o => o.ModuleKey, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Last().Enabled, StringComparer.OrdinalIgnoreCase),
                requestedSwitches.ToDictionary(m => m.ModuleKey, m => m.Enabled, StringComparer.OrdinalIgnoreCase)));
            db.UserModuleOverrides.RemoveRange(existing);
            foreach (var m in requestedSwitches)
            {
                db.UserModuleOverrides.Add(new UserModuleOverride
                {
                    Id = $"umo_{Guid.NewGuid():N}",
                    UserId = userId,
                    ModuleKey = m.ModuleKey,
                    Enabled = m.Enabled,
                    UpdatedAt = now,
                });
            }
        }

        if (request.MaterialFolderIds is not null)
        {
            var existing = await db.UserMaterialFolderAccesses.Where(x => x.UserId == userId).ToListAsync(ct);
            accessChanges.AddRange(await DescribeScopeChangeAsync(
                "Course materials",
                existing.Select(x => x.FolderId).ToHashSet(StringComparer.Ordinal),
                request.MaterialFolderIds.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).ToHashSet(StringComparer.Ordinal),
                async ids =>
                {
                    var idList = ids.ToList();
                    var names = await db.MaterialFolders.AsNoTracking()
                        .Where(f => idList.Contains(f.Id))
                        .ToDictionaryAsync(f => f.Id, f => f.Name, StringComparer.Ordinal, ct);
                    return idList.Select(id => names.TryGetValue(id, out var name) ? name : id).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                }));
            db.UserMaterialFolderAccesses.RemoveRange(existing);
            foreach (var folderId in request.MaterialFolderIds.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct())
            {
                db.UserMaterialFolderAccesses.Add(new UserMaterialFolderAccess
                {
                    Id = $"ufa_{Guid.NewGuid():N}",
                    UserId = userId,
                    FolderId = folderId.Trim(),
                    CreatedAt = now,
                });
            }
        }

        if (request.VideoIds is not null)
        {
            var existing = await db.UserVideoAccesses.Where(x => x.UserId == userId).ToListAsync(ct);
            accessChanges.AddRange(await DescribeScopeChangeAsync(
                "Videos",
                existing.Select(x => x.VideoId).ToHashSet(StringComparer.Ordinal),
                request.VideoIds.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToHashSet(StringComparer.Ordinal),
                async ids =>
                {
                    var idList = ids.ToList();
                    var titles = await db.LibraryVideos.AsNoTracking()
                        .Where(v => idList.Contains(v.Id))
                        .ToDictionaryAsync(v => v.Id, v => v.Title, StringComparer.Ordinal, ct);
                    return idList.Select(id => titles.TryGetValue(id, out var title) ? title : id).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                }));
            // The first video-scope timestamp is the boundary for automatic inclusion of
            // newly published videos. Preserve it when the explicit selection is edited so
            // an unrelated admin save cannot hide videos that were added since the first grant.
            var videoScopeCreatedAt = existing.Count > 0
                ? existing.Min(x => x.CreatedAt)
                : now;
            db.UserVideoAccesses.RemoveRange(existing);
            foreach (var videoId in request.VideoIds.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct())
            {
                db.UserVideoAccesses.Add(new UserVideoAccess
                {
                    Id = $"uva_{Guid.NewGuid():N}",
                    UserId = userId,
                    VideoId = videoId.Trim(),
                    CreatedAt = videoScopeCreatedAt,
                });
            }
        }

        if (request.RecallSetCodes is not null)
        {
            var existing = await db.UserRecallSetAccesses.Where(x => x.UserId == userId).ToListAsync(ct);
            accessChanges.AddRange(await DescribeScopeChangeAsync(
                "Recalls",
                existing.Select(x => x.RecallSetCode.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal),
                request.RecallSetCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal),
                async codes =>
                {
                    var codeList = codes.ToList();
                    var names = await db.RecallSetTags.AsNoTracking()
                        .Where(t => codeList.Contains(t.Code))
                        .ToDictionaryAsync(t => t.Code, t => t.DisplayName, StringComparer.Ordinal, ct);
                    return codeList.Select(code => names.TryGetValue(code, out var name) ? name : code).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                }));
            db.UserRecallSetAccesses.RemoveRange(existing);
            foreach (var code in request.RecallSetCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct())
            {
                db.UserRecallSetAccesses.Add(new UserRecallSetAccess
                {
                    Id = $"ursa_{Guid.NewGuid():N}",
                    UserId = userId,
                    RecallSetCode = code.Trim().ToLowerInvariant(),
                    CreatedAt = now,
                });
            }
        }

        // The learner's overall access end date, when the admin deliberately changes it.
        if (request.ClearAccessExpiry)
        {
            if (learner.AccessExpiresAt is not null)
            {
                accessChanges.Add(new AccessChangeEntry("updated", "Access dates", "Your overall access no longer ends on a set date"));
            }
        }
        else if (request.AccessExpiresAt.HasValue && request.AccessExpiresAt != learner.AccessExpiresAt)
        {
            accessChanges.Add(new AccessChangeEntry(
                "updated",
                "Access dates",
                $"Your overall access now ends on {request.AccessExpiresAt.Value.UtcDateTime:d MMMM yyyy}"));
        }

        if (request.ClearAccessExpiry)
        {
            learner.AccessExpiresAt = null;
            learner.AccessExpiresAtIsAdminCap = false;
        }
        else if (request.AccessExpiresAt.HasValue)
        {
            learner.AccessExpiresAt = request.AccessExpiresAt;
            // Deliberately set: a genuine global access cap. Package mutations may
            // tighten it (min semantics) but never extend it until an admin clears
            // or re-sets it here.
            learner.AccessExpiresAtIsAdminCap = true;
        }

        // Same transaction as the scope change itself; one row for the whole save.
        await AccessChangeRecorder.StageAsync(db, userId, LearnerAccessActivationTriggers.ContentChanged, accessChanges, timeProvider, ct);

        await db.SaveChangesAsync(ct);

        // If the master expiry is now in the past, kill live sessions immediately
        // (mirrors suspend) so the learner is bounced to the renew popup at next request.
        if (learner.AccessExpiresAt is { } exp && exp <= now && !string.IsNullOrWhiteSpace(learner.AuthAccountId))
        {
            var activeTokens = await db.RefreshTokenRecords
                .Where(t => t.ApplicationUserAccountId == learner.AuthAccountId && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var token in activeTokens) token.RevokedAt = now;
            if (activeTokens.Count > 0) await db.SaveChangesAsync(ct);
        }

        await AuditAsync(adminId, adminName, "Access Scope Updated", userId,
            $"Updated per-user module/content scope + expiry for {userId}", ct);
        return await GetAccessAsync(userId, ct);
    }

    // ── "Your Access Has Been Updated": describing what one admin action changed ─────────────────

    private static string ModuleDisplayName(string moduleKey)
    {
        var words = moduleKey.Replace('-', ' ').Replace('_', ' ').Trim();
        return words.Length == 0 ? moduleKey : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Module switches: only a switch that actually turns a module on, off, or back to the package default counts.</summary>
    private static List<AccessChangeEntry> DescribeModuleChanges(
        IReadOnlyDictionary<string, bool> before,
        IReadOnlyDictionary<string, bool> after)
    {
        var changes = new List<AccessChangeEntry>();
        foreach (var key in before.Keys.Concat(after.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            bool? was = before.TryGetValue(key, out var previous) ? previous : null;
            bool? now = after.TryGetValue(key, out var next) ? next : null;
            var name = ModuleDisplayName(key);
            if (now == true && was != true)
            {
                changes.Add(new AccessChangeEntry("added", "Modules", $"Added: {name} module turned on"));
            }
            else if (now == false && was != false)
            {
                changes.Add(new AccessChangeEntry("removed", "Modules", $"Removed: {name} module turned off"));
            }
            else if (now is null && was == false)
            {
                changes.Add(new AccessChangeEntry("added", "Modules", $"Restored: {name} module is back to your package default"));
            }
        }

        return changes;
    }

    /// <summary>
    /// Content allow-lists (Recalls sets, material folders, videos). An EMPTY list means "everything your package includes",
    /// so the first list narrows access and clearing the list restores it; otherwise the difference is what was added or
    /// removed. An unchanged save, and an automatically included new video, change nothing and so say nothing.
    /// </summary>
    private async Task<List<AccessChangeEntry>> DescribeScopeChangeAsync(
        string area,
        ISet<string> before,
        ISet<string> after,
        Func<IReadOnlyCollection<string>, Task<List<string>>> resolveNames)
    {
        var changes = new List<AccessChangeEntry>();
        if (before.SetEquals(after))
        {
            return changes;
        }

        if (before.Count == 0)
        {
            changes.Add(new AccessChangeEntry(
                "updated",
                area,
                $"{area} access is now limited to: {AccessChangeRecorder.NameList(await resolveNames(after.ToList()))}"));
            return changes;
        }

        if (after.Count == 0)
        {
            changes.Add(new AccessChangeEntry("updated", area, $"{area}: access restored to everything included in your package"));
            return changes;
        }

        var added = after.Except(before).ToList();
        var removed = before.Except(after).ToList();
        if (added.Count > 0)
        {
            changes.Add(new AccessChangeEntry("added", area, $"Added: {area} - {AccessChangeRecorder.NameList(await resolveNames(added))}"));
        }

        if (removed.Count > 0)
        {
            changes.Add(new AccessChangeEntry("removed", area, $"Removed: {area} - {AccessChangeRecorder.NameList(await resolveNames(removed))}"));
        }

        return changes;
    }

    /// <summary>A package the learner could actually use (or had paused): only its removal or change is worth announcing.</summary>
    private static bool WasUsableByLearner(SubscriptionStatus status)
        => status is SubscriptionStatus.Active or SubscriptionStatus.Trial or SubscriptionStatus.FreezeRequested
            or SubscriptionStatus.Frozen or SubscriptionStatus.PastDue or SubscriptionStatus.Paused;

    private async Task<List<AccessChangeEntry>> DescribeDateChangesAsync(
        string planId,
        DateTimeOffset previousStart,
        DateTimeOffset? previousEnd,
        DateTimeOffset newStart,
        DateTimeOffset? newEnd,
        bool nowExpired,
        CancellationToken ct)
    {
        var changes = new List<AccessChangeEntry>();
        var planName = await PlanNameAsync(planId, ct);
        if (nowExpired)
        {
            changes.Add(new AccessChangeEntry("removed", planName, $"Removed: access to {planName} has ended"));
            return changes;
        }

        if (newEnd != previousEnd)
        {
            changes.Add(new AccessChangeEntry(
                "updated",
                planName,
                newEnd is { } end
                    ? $"Updated: {planName} is now valid until {end.UtcDateTime:d MMMM yyyy}"
                    : $"Updated: {planName} no longer has an end date"));
        }

        if (newStart != previousStart)
        {
            changes.Add(new AccessChangeEntry("updated", planName, $"Updated: {planName} now starts on {newStart.UtcDateTime:d MMMM yyyy}"));
        }

        return changes;
    }

    private async Task<string> PlanNameAsync(string planId, CancellationToken ct)
        => await db.BillingPlans.AsNoTracking()
               .Where(p => p.Code == planId || p.Id == planId)
               .Select(p => p.Name)
               .FirstOrDefaultAsync(ct)
           ?? planId;

    private async Task<string> AddonNameAsync(string addonCode, CancellationToken ct)
        => await db.BillingAddOns.AsNoTracking()
               .Where(a => a.Code == addonCode)
               .Select(a => a.Name)
               .FirstOrDefaultAsync(ct)
           ?? addonCode;

    private async Task<string> EnsureStandaloneAddonSubscriptionAsync(string userId, CancellationToken ct)
    {
        var subscription = await StandaloneAddonSubscriptions.EnsureAsync(
            db, userId, timeProvider.GetUtcNow(), ct);
        return subscription.Id;
    }

    private static bool IsStandaloneAddonPlan(string? planId)
        => string.Equals(planId, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase);

    private async Task EnsureAddonSubscriptionItemAsync(string subscriptionId, string addonCode, int quantity, CancellationToken ct)
    {
        quantity = Math.Max(1, quantity);
        var existing = await db.SubscriptionItems.FirstOrDefaultAsync(
            item => item.SubscriptionId == subscriptionId
                    && item.ItemCode == addonCode
                    && item.Status == SubscriptionItemStatus.Active,
            ct);
        if (existing is not null)
        {
            existing.Quantity += quantity;
            existing.UpdatedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return;
        }

        var addOn = await db.BillingAddOns.AsNoTracking().FirstAsync(a => a.Code == addonCode, ct);
        var now = timeProvider.GetUtcNow();
        db.SubscriptionItems.Add(new SubscriptionItem
        {
            Id = $"subitem-{Guid.NewGuid():N}",
            SubscriptionId = subscriptionId,
            ItemCode = addonCode,
            ItemType = addOn.IsRecurring ? "recurring_addon" : "addon",
            Quantity = quantity,
            Status = SubscriptionItemStatus.Active,
            StartsAt = now,
            EndsAt = addOn.DurationDays > 0 ? now.AddDays(addOn.DurationDays) : null,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task ReverseLinkedAddOnsAsync(string userId, Subscription subscription, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var items = await db.SubscriptionItems
            .Where(item => item.SubscriptionId == subscription.Id && item.Status == SubscriptionItemStatus.Active)
            .ToListAsync(ct);
        if (items.Count == 0)
        {
            return;
        }

        foreach (var item in items)
        {
            item.Status = SubscriptionItemStatus.Cancelled;
            item.EndsAt = now;
            item.UpdatedAt = now;
            await addonGrantProcessor.ReverseAsync(
                $"admin-remove:{item.Id}",
                item.SubscriptionId,
                item.ItemCode,
                ct,
                Math.Max(1, item.Quantity),
                AiPackageCreditSources.Addon(item.SubscriptionId, item.ItemCode));
        }

        await db.SaveChangesAsync(ct);
    }

    private static bool IsTutorBookAddOn(BillingAddOn addon)
        => string.Equals(addon.AddonKind, "tutor_book", StringComparison.OrdinalIgnoreCase)
           || string.Equals(addon.Code, "tutor-book-addon", StringComparison.OrdinalIgnoreCase)
           || string.Equals(addon.Code, "tutor-book", StringComparison.OrdinalIgnoreCase);

    private async Task SetTutorBookUnlockedAsync(string subscriptionId, bool unlocked, CancellationToken ct)
    {
        var subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == subscriptionId, ct);
        if (subscription is null)
        {
            return;
        }

        subscription.TutorBookUnlocked = unlocked;
        subscription.ChangedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> HasActiveTutorBookSourceAsync(string userId, string subscriptionId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var hasAddon = await (
            from item in db.SubscriptionItems.AsNoTracking()
            join addOn in db.BillingAddOns.AsNoTracking()
                on item.ItemCode equals addOn.Code
            where item.SubscriptionId == subscriptionId
                  && item.Status == SubscriptionItemStatus.Active
                  && item.StartsAt <= now
                  && (item.EndsAt == null || item.EndsAt > now)
                  && (addOn.AddonKind == "tutor_book"
                      || addOn.Code == "tutor-book-addon"
                      || addOn.Code == "tutor-book")
            select item.Id).AnyAsync(ct);
        if (hasAddon)
        {
            return true;
        }

        var subscription = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == subscriptionId && s.UserId == userId, ct);
        if (subscription is null || !AccessGrantingStatuses.Contains(subscription.Status))
        {
            return false;
        }

        var plan = await db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == subscription.PlanId || p.Id == subscription.PlanId, ct);
        return plan?.BundledTutorBook == true;
    }

    /// <summary>Bundles whose website Listening / Reading exams depend on the candidate's exam mode. Ultimate is unlimited by plan code and carries no balances.</summary>
    private static bool PlanNeedsExamMode(BillingPlan plan)
        => plan.WebsiteListeningExams + plan.WebsiteReadingExams > 0
           && !OetLearner.Api.Services.Entitlements.UltimateCoursePolicy.IsUltimatePlanCode(plan.Code);

    private async Task<bool> HasSavedExamModeAsync(string userId, CancellationToken ct)
    {
        var saved = await db.Goals.AsNoTracking()
            .Where(goal => goal.UserId == userId)
            .Select(goal => goal.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        return OetLearner.Api.Services.Entitlements.CourseBundlePolicy.IsComputerExamMode(saved)
            || OetLearner.Api.Services.Entitlements.CourseBundlePolicy.IsPaperExamMode(saved);
    }

    /// <summary>Saves the Exam Format the admin explicitly picked on a booking or grant as the learner's format (audited, in place). No pick = nothing changes.</summary>
    private Task ApplyChosenExamFormatAsync(
        string adminId, string adminName, string userId, bool? computerBasedChosen, string planCode, CancellationToken ct)
        => computerBasedChosen is { } computer && examFormatChange is not null
            ? examFormatChange.ApplyForGrantAsync(
                adminId,
                adminName,
                userId,
                computer ? OetLearner.Api.Services.Entitlements.ExamFormatPolicy.Computer : OetLearner.Api.Services.Entitlements.ExamFormatPolicy.Paper,
                planCode,
                ct)
            : Task.CompletedTask;

    private async Task TryGrantCourseGiftCreditsAsync(
        string userId,
        BillingPlan plan,
        Subscription subscription,
        DateTimeOffset startsAt,
        bool? computerBasedOverride,
        CancellationToken ct)
    {
        // Full Course / Crash bundles (owner brief 28 Oct 2026): the same website-practice helper every payment path calls,
        // filed under the admin-package source so the date-window sync below reaches its lot. Keyed on the package, so
        // re-granting the same package never grants twice.
        await CourseBundleFulfilment.ApplyAsync(
            db,
            aiPackageCreditService,
            subscription,
            AiPackageCreditSources.AdminPackage(subscription.Id, plan.Code),
            adminGrant: true,
            ct,
            computerBasedOverride);

        if (aiPackageCreditService is null || plan.BundledAiCredits <= 0)
        {
            return;
        }

        await aiPackageCreditService.GrantCourseGiftCreditsAsync(
            userId,
            plan.Code,
            plan.Name,
            plan.BundledAiCredits,
            AiPackageCreditSources.AdminPackage(subscription.Id, plan.Code),
            subscription.ExpiresAt ?? startsAt.AddDays(plan.AccessDurationDays > 0 ? plan.AccessDurationDays : 180),
            ct,
            AiPackageCreditSources.AdminPackage(subscription.Id, plan.Code),
            startsAt);
    }

    private async Task<(LearnerUser Learner, Subscription Subscription)> LoadPackageAsync(
        string userId, string subscriptionId, CancellationToken ct)
    {
        var learner = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("user_not_found", "User not found.");
        var sub = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == subscriptionId && s.UserId == userId, ct)
            ?? throw ApiException.NotFound("subscription_not_found", "Subscription not found for this user.");
        return (learner, sub);
    }

    /// <summary>If <paramref name="sub"/> was the primary plan, repoint CurrentPlanId at the
    /// newest other package that still grants access.</summary>
    private async Task RepointPrimaryAwayFromAsync(LearnerUser learner, Subscription sub, CancellationToken ct)
    {
        var wasCurrent = string.Equals(learner.CurrentPlanId, sub.PlanId, StringComparison.OrdinalIgnoreCase);
        var wasPrimary = string.Equals(learner.PrimaryPlanCode, sub.PlanId, StringComparison.OrdinalIgnoreCase);
        if (!wasCurrent && !wasPrimary) return;

        var replacement = await db.Subscriptions
            .Where(s => s.UserId == learner.Id && s.Id != sub.Id && AccessGrantingStatuses.Contains(s.Status))
            .OrderByDescending(s => s.ChangedAt)
            .ThenByDescending(s => s.StartedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(ct);
        if (wasCurrent) learner.CurrentPlanId = replacement?.PlanId;
        if (wasPrimary) learner.PrimaryPlanCode = replacement?.PlanId;
    }

    private async Task<int> ReverseAdminGrantedCreditsAsync(string adminId, Subscription subscription, CancellationToken ct)
    {
        var sourceCredits = await db.WalletTransactions.AsNoTracking()
            .Where(tx => tx.ReferenceType == "subscription"
                && tx.ReferenceId == subscription.Id
                && tx.Amount > 0
                && tx.TransactionType == "admin_grant")
            .SumAsync(tx => (int?)tx.Amount, ct) ?? 0;
        if (sourceCredits <= 0) return 0;

        var idempotencyKey = $"admin_package_revoke:{subscription.Id}";
        var alreadyReversed = await db.WalletTransactions.AsNoTracking()
            .Where(tx => tx.IdempotencyKey == idempotencyKey && tx.Amount < 0)
            .SumAsync(tx => (int?)-tx.Amount, ct) ?? 0;
        var remaining = sourceCredits - alreadyReversed;
        if (remaining <= 0) return 0;

        var wallet = await db.Wallets.FirstOrDefaultAsync(w => w.UserId == subscription.UserId, ct)
            ?? throw ApiException.Conflict(
                "package_credit_reconciliation_required",
                "The package has included credits but the learner wallet could not be found.");
        if (wallet.CreditBalance < remaining)
        {
            throw ApiException.Conflict(
                "package_credit_reconciliation_required",
                $"Cannot remove this package until {remaining - wallet.CreditBalance} consumed included credits are reconciled.");
        }

        wallet.CreditBalance -= remaining;
        wallet.LastUpdatedAt = timeProvider.GetUtcNow();
        db.WalletTransactions.Add(new WalletTransaction
        {
            Id = Guid.NewGuid(),
            WalletId = wallet.Id,
            TransactionType = "package_revoke",
            Amount = -remaining,
            BalanceAfter = wallet.CreditBalance,
            ReferenceType = "subscription",
            ReferenceId = subscription.Id,
            IdempotencyKey = idempotencyKey,
            Description = $"Revoked included credits for removed package {subscription.PlanId}",
            CreatedBy = adminId,
            CreatedAt = wallet.LastUpdatedAt,
        });
        return remaining;
    }

    /// <summary>
    /// The learner's Primary package: the durable <see cref="LearnerUser.PrimaryPlanCode"/> when it still names a package
    /// that grants access, else the legacy <see cref="LearnerUser.CurrentPlanId"/> hint, else the most recently changed.
    /// </summary>
    private static Subscription? ResolvePrimaryFor(
        LearnerUser learner,
        IReadOnlyList<Subscription> subscriptions,
        IReadOnlyDictionary<string, BillingPlan> planMap)
    {
        if (!string.IsNullOrWhiteSpace(learner.PrimaryPlanCode)
            && subscriptions.Any(s => AccessGrantingStatuses.Contains(s.Status) && PlanMatches(s, learner.PrimaryPlanCode, planMap)))
        {
            return ResolvePrimarySubscription(subscriptions, learner.PrimaryPlanCode, planMap);
        }

        return ResolvePrimarySubscription(subscriptions, learner.CurrentPlanId, planMap);
    }

    private static Subscription? ResolvePrimarySubscription(
        IReadOnlyList<Subscription> subscriptions,
        string? currentPlanId,
        IReadOnlyDictionary<string, BillingPlan> planMap)
    {
        var eligible = subscriptions
            .Where(s => AccessGrantingStatuses.Contains(s.Status))
            .ToList();

        var selected = eligible
            .Where(s => PlanMatches(s, currentPlanId, planMap))
            .OrderByDescending(s => s.ChangedAt)
            .ThenByDescending(s => s.StartedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefault();

        return selected ?? eligible
            .OrderByDescending(s => s.ChangedAt)
            .ThenByDescending(s => s.StartedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefault();
    }

    private static bool PlanMatches(
        Subscription subscription,
        string? currentPlanId,
        IReadOnlyDictionary<string, BillingPlan> planMap)
    {
        if (string.IsNullOrWhiteSpace(currentPlanId)) return false;
        if (string.Equals(subscription.PlanId, currentPlanId, StringComparison.OrdinalIgnoreCase)) return true;
        return planMap.TryGetValue(subscription.PlanId, out var plan)
            && (string.Equals(plan.Code, currentPlanId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(plan.Id, currentPlanId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Mirror the master login gate (<see cref="LearnerUser.AccessExpiresAt"/>) onto the
    /// furthest expiry across the learner's access-granting packages. A package that never
    /// expires clears the gate. With no access-granting package left the admin-set value is
    /// left alone — the packages themselves already grant nothing.
    /// When an administrator deliberately set the gate (<see cref="LearnerUser.AccessExpiresAtIsAdminCap"/>),
    /// it is a genuine global cap: package mutations may only tighten it
    /// (<c>EffectiveEnd = min(PackageEnd, MasterAccessExpiry)</c>), never extend it.</summary>
    private async Task SyncAccessExpiryAsync(LearnerUser learner, CancellationToken ct)
    {
        var expiries = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == learner.Id
                && AccessGrantingStatuses.Contains(s.Status)
                && s.PlanId != Subscription.StandaloneAddonPlanId)
            .Select(s => s.ExpiresAt)
            .ToListAsync(ct);
        if (expiries.Count == 0) return;

        var computed = expiries.Any(e => e is null) ? null : expiries.Max();
        if (learner.AccessExpiresAtIsAdminCap)
        {
            // Cap sticks: tighten only when the packages now end earlier than the cap.
            // An earlier cap keeps capping newer/extended packages until lifted.
            if (computed is { } tightened
                && (learner.AccessExpiresAt is null || tightened < learner.AccessExpiresAt))
            {
                learner.AccessExpiresAt = tightened;
            }
        }
        else
        {
            learner.AccessExpiresAt = computed;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>A profession-specific plan may only be attached to a learner registered under
    /// that profession — an admin can force it through with
    /// <c>OverrideProfessionMismatch</c>. Both the block and the override are audited.</summary>
    private async Task EnsureProfessionMatchAsync(
        string adminId, string adminName, LearnerUser learner, BillingPlan plan, bool overrideMismatch, CancellationToken ct)
    {
        // Final Master brief (30 Oct 2026): a Nursing learner is not sold Ultimate, the GBP 140 / 165 bundles or any Full Crash tier,
        // so an admin grant of one is refused like any profession mismatch unless the admin ticks the audited override.
        var notOfferedForNursing = OetLearner.Api.Services.Entitlements.CourseBundlePolicy.IsBlockedForCategory(
            plan.Code, OetLearner.Api.Services.Entitlements.CourseCategoryResolver.Resolve(learner.ActiveProfessionId));
        if (!notOfferedForNursing
            && (string.IsNullOrWhiteSpace(plan.Profession)
                || string.Equals(plan.Profession, "all", StringComparison.OrdinalIgnoreCase)
                || OetLearner.Api.Services.Entitlements.AlliedUmbrellaPolicy.LearnerMatchesPlan(plan.Profession, learner.ActiveProfessionId)))
        {
            return;
        }

        var learnerProfession = string.IsNullOrWhiteSpace(learner.ActiveProfessionId) ? "none" : learner.ActiveProfessionId;
        if (overrideMismatch)
        {
            await AuditAsync(adminId, adminName, "Package Profession Mismatch Overridden", learner.Id,
                $"Attached {plan.Profession} package {plan.Code} to {learnerProfession} learner {learner.Id}", ct);
            return;
        }

        await AuditAsync(adminId, adminName, "Package Grant Blocked", learner.Id,
            $"Refused {plan.Profession} package {plan.Code} for {learnerProfession} learner {learner.Id}", ct);
        throw ApiException.Validation("profession_mismatch",
            notOfferedForNursing
                ? $"{plan.Name} is not offered to Nursing candidates (Ultimate, the GBP 140 / 165 bundles and every Full Crash tier are not sold for Nursing). "
                    + "Tick 'override profession check' to grant it anyway."
                : $"This package is for {plan.Profession}, but the learner is registered as {learnerProfession}. "
                    + "Tick 'override profession check' to grant it anyway.");
    }

    private async Task AuditAsync(string adminId, string adminName, string action, string resourceId, string details, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = timeProvider.GetUtcNow(),
            ActorId = adminId,
            ActorName = adminName,
            Action = action,
            ResourceType = "UserAccess",
            ResourceId = resourceId,
            Details = details,
        });
        await db.SaveChangesAsync(ct);
    }
}

// ── Response DTOs ──

public record UserAccessDto(
    IReadOnlyList<UserAccessSubscriptionDto> Subscriptions,
    IReadOnlyList<UserAccessAddonDto> AddOns,
    IReadOnlyList<UserAccessModuleDto> ModuleOverrides,
    IReadOnlyList<string> MaterialFolderIds,
    IReadOnlyList<string> RecallSetCodes,
    DateTimeOffset? AccessExpiresAt,
    IReadOnlyList<string> VideoIds,
    IReadOnlyList<string>? PackageModules = null);

public record UserAccessSubscriptionDto(
    string Id,
    string PlanCode,
    string PlanName,
    string Status,
    DateTimeOffset? ExpiresAt,
    bool IsPrimary,
    DateTimeOffset StartedAt,
    string FulfilmentStatus);

public record UserAccessAddonDto(string Code, string SubscriptionId);

public record UserAccessModuleDto(string ModuleKey, bool Enabled);
