using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public partial class LearnerService
{
    /// <summary>
    /// Everything the candidate page "Settings &gt; My Subscriptions &amp; Packages" shows, in one read: every purchase with its
    /// exact name, profession, status, activation and expiry dates and the time left; the practice credits and add-ons,
    /// each with its own expiry (they are separate clocks); the purchase history; and the state of the one-time freeze.
    /// While a freeze is running the time shown for a paused item is the exact validity saved for it, not the parked
    /// column value. Dates are UTC instants; the page shows them in the candidate's saved time zone.
    /// </summary>
    public async Task<object> GetSubscriptionsOverviewAsync(string userId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        var user = await EnsureUserAsync(userId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var freeze = await GetFreezeStatusAsync(userId, cancellationToken);

        var running = await db.AccountFreezeRecords.AsNoTracking()
            .Where(r => r.UserId == userId && r.IsCurrent && r.Status == FreezeStatus.Active)
            .FirstOrDefaultAsync(cancellationToken);
        var paused = running is null
            ? new List<PausedEntitlement>()
            : AccountFreezePauser.ReadSnapshot(running.PausedEntitlementsJson)
                .Where(item => item.State == PausedEntitlementStates.Paused)
                .ToList();
        PausedEntitlement? PausedFor(string kind, string entityId)
            => paused.FirstOrDefault(item => item.Kind == kind && item.EntityId == entityId);

        // ── Course packages ─────────────────────────────────────────────────────────────────
        var subscriptions = (await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId && s.Status != SubscriptionStatus.Draft)
                .ToListAsync(cancellationToken))
            .Where(s => !(s.Status == SubscriptionStatus.Pending
                && string.Equals(s.FulfilmentStatus, FulfilmentStatuses.Auto, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var containerIds = subscriptions
            .Where(s => string.Equals(s.PlanId, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Id)
            .ToHashSet(StringComparer.Ordinal);
        var packages = subscriptions.Where(s => !containerIds.Contains(s.Id)).ToList();

        var planKeys = packages.Select(s => s.PlanId).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        var plans = planKeys.Count == 0
            ? new List<BillingPlan>()
            : await db.BillingPlans.AsNoTracking()
                .Where(p => planKeys.Contains(p.Code) || planKeys.Contains(p.Id))
                .ToListAsync(cancellationToken);
        BillingPlan? PlanFor(string key)
            => plans.FirstOrDefault(p => string.Equals(p.Code, key, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase));

        var packageRows = packages
            .OrderByDescending(s => s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Frozen || s.Status == SubscriptionStatus.Trial)
            .ThenByDescending(s => s.StartedAt)
            .Select(s =>
            {
                var plan = PlanFor(s.PlanId);
                var pausedItem = PausedFor(PausedEntitlementKinds.Subscription, s.Id);
                var frozen = s.Status == SubscriptionStatus.Frozen;
                var expired = !frozen
                    && (s.Status == SubscriptionStatus.Expired || (s.ExpiresAt is { } end && end <= now));
                var state = frozen ? "frozen"
                    : expired ? "expired"
                    : s.Status switch
                    {
                        SubscriptionStatus.Active or SubscriptionStatus.Trial or SubscriptionStatus.FreezeRequested => "active",
                        SubscriptionStatus.Pending => "pending",
                        SubscriptionStatus.Cancelled => "cancelled",
                        _ => s.Status.ToString().ToLowerInvariant()
                    };
                long? remainingSeconds = null;
                DateTimeOffset? expiresAt = s.ExpiresAt;
                if (frozen)
                {
                    // The column holds a parked value while frozen: show the validity that was saved, and no date.
                    expiresAt = null;
                    remainingSeconds = pausedItem is { Unlimited: false } ? pausedItem.RemainingSeconds : null;
                }
                else if (state == "active" && s.ExpiresAt is { } activeEnd)
                {
                    remainingSeconds = (long)Math.Max(0, (activeEnd - now).TotalSeconds);
                }

                return (object)new
                {
                    id = s.Id,
                    planCode = plan?.Code ?? s.PlanId,
                    name = plan?.Name ?? s.PlanId,
                    profession = plan?.Profession ?? "all",
                    category = plan?.ProductCategory,
                    status = state,
                    activatedAt = s.StartedAt == default ? (DateTimeOffset?)null : s.StartedAt,
                    expiresAt,
                    unlimited = s.ExpiresAt is null && state is "active" or "frozen",
                    remainingSeconds,
                    frozenSince = frozen ? s.FrozenSince : null,
                    entitlements = new
                    {
                        writingAssessmentsRemaining = s.WritingAssessmentsRemaining,
                        speakingSessionsRemaining = s.SpeakingSessionsRemaining,
                        tutorBook = s.TutorBookUnlocked,
                        basicEnglish = s.BasicEnglishUnlocked
                    }
                };
            })
            .ToList();

        // ── Add-ons (each has its own end date) ─────────────────────────────────────────────
        var allSubscriptionIds = subscriptions.Select(s => s.Id).ToList();
        var items = allSubscriptionIds.Count == 0
            ? new List<SubscriptionItem>()
            : await db.SubscriptionItems.AsNoTracking()
                .Where(i => allSubscriptionIds.Contains(i.SubscriptionId) && i.Status == SubscriptionItemStatus.Active)
                .ToListAsync(cancellationToken);
        var itemCodes = items.Select(i => i.ItemCode).Distinct().ToList();
        var addOnNames = itemCodes.Count == 0
            ? new Dictionary<string, string>()
            : (await db.BillingAddOns.AsNoTracking()
                    .Where(a => itemCodes.Contains(a.Code))
                    .Select(a => new { a.Code, a.Name })
                    .ToListAsync(cancellationToken))
                .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        var addOnRows = items
            .Where(i => i.EndsAt is null || i.EndsAt > now || PausedFor(PausedEntitlementKinds.SubscriptionItem, i.Id) is not null)
            .OrderBy(i => i.StartsAt)
            .Select(i =>
            {
                var pausedItem = PausedFor(PausedEntitlementKinds.SubscriptionItem, i.Id);
                return (object)new
                {
                    id = i.Id,
                    code = i.ItemCode,
                    name = addOnNames.TryGetValue(i.ItemCode, out var addOnName) ? addOnName : i.ItemCode,
                    quantity = i.Quantity,
                    startsAt = pausedItem is null ? i.StartsAt : (DateTimeOffset?)null,
                    endsAt = pausedItem is null ? i.EndsAt : null,
                    frozen = pausedItem is not null,
                    remainingSeconds = pausedItem is not null
                        ? (pausedItem.Unlimited ? (long?)null : pausedItem.RemainingSeconds)
                        : i.EndsAt is { } itemEnd ? (long?)Math.Max(0, (long)(itemEnd - now).TotalSeconds) : null
                };
            })
            .ToList();

        // ── Practice credits (separate clocks per lot) ──────────────────────────────────────
        var lots = await db.AiPackageCreditLots.AsNoTracking()
            .Where(l => l.UserId == userId && !l.Expired)
            .ToListAsync(cancellationToken);
        var lotCodes = lots.Select(l => l.PackageId).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();
        var lotNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (lotCodes.Count > 0)
        {
            foreach (var plan in await db.BillingPlans.AsNoTracking()
                         .Where(p => lotCodes.Contains(p.Code))
                         .Select(p => new { p.Code, p.Name })
                         .ToListAsync(cancellationToken))
            {
                lotNames.TryAdd(plan.Code, plan.Name);
            }

            foreach (var addOn in await db.BillingAddOns.AsNoTracking()
                         .Where(a => lotCodes.Contains(a.Code))
                         .Select(a => new { a.Code, a.Name })
                         .ToListAsync(cancellationToken))
            {
                lotNames.TryAdd(addOn.Code, addOn.Name);
            }
        }

        var lotRows = lots
            .Where(l => PausedFor(PausedEntitlementKinds.CreditLot, l.Id) is not null
                || l.ExpiresAt is null
                || l.ExpiresAt > now)
            .Where(l => l.SharedCredits > 0 || l.FlexibleCredits > 0 || l.WritingOnlyCredits > 0 || l.SpeakingOnlyCredits > 0
                || (l.ListeningTestsRemaining ?? 0) > 0 || (l.ReadingTestsRemaining ?? 0) > 0 || l.MockExamsRemaining > 0
                || l.UnlimitedListening || l.UnlimitedReading || l.UnlimitedGrading)
            .OrderBy(l => l.CreatedAt)
            .Select(l =>
            {
                var pausedItem = PausedFor(PausedEntitlementKinds.CreditLot, l.Id);
                return new
                {
                    id = l.Id,
                    name = !string.IsNullOrWhiteSpace(l.PackageId) && lotNames.TryGetValue(l.PackageId, out var lotName)
                        ? lotName
                        : "Practice credits",
                    sharedCredits = l.SharedCredits,
                    flexibleCredits = l.FlexibleCredits,
                    writingCredits = l.WritingOnlyCredits,
                    speakingCredits = l.SpeakingOnlyCredits,
                    listeningTests = l.UnlimitedListening ? (int?)null : l.ListeningTestsRemaining ?? 0,
                    readingTests = l.UnlimitedReading ? (int?)null : l.ReadingTestsRemaining ?? 0,
                    listeningUnlimited = l.UnlimitedListening,
                    readingUnlimited = l.UnlimitedReading,
                    mockExams = l.MockExamsRemaining,
                    startsAt = pausedItem is null ? l.ValidFrom : null,
                    expiresAt = pausedItem is null ? l.ExpiresAt : null,
                    frozen = pausedItem is not null,
                    remainingSeconds = pausedItem is not null
                        ? (pausedItem.Unlimited ? (long?)null : pausedItem.RemainingSeconds)
                        : l.ExpiresAt is { } lotEnd ? (long?)Math.Max(0, (long)(lotEnd - now).TotalSeconds) : null
                };
            })
            .ToList();

        // ── Purchase history ────────────────────────────────────────────────────────────────
        var invoiceQuery = db.Invoices.AsNoTracking().Where(i => i.UserId == userId && i.Status == "Paid");
        var invoices = db.Database.IsSqlite()
            ? (await invoiceQuery.ToListAsync(cancellationToken)).OrderByDescending(i => i.IssuedAt).Take(30).ToList()
            : await invoiceQuery.OrderByDescending(i => i.IssuedAt).Take(30).ToListAsync(cancellationToken);
        var purchases = invoices.Select(i => (object)new
        {
            id = i.Id,
            number = i.Number,
            description = i.Description,
            issuedAt = i.IssuedAt,
            amount = i.Amount,
            currency = i.Currency
        }).ToList();

        return new
        {
            serverNow = now,
            timeZone = string.IsNullOrWhiteSpace(user.Timezone) ? "UTC" : user.Timezone,
            freeze,
            packages = packageRows,
            addOns = addOnRows,
            credits = lotRows,
            purchases,
            supportPath = "/support"
        };
    }
}
