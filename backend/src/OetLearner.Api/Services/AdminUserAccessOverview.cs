using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>
/// ACC-01 (owner brief 13 Nov 2026): the complete, read-only list of everything a learner holds, for the admin
/// Access > Plan panel. The existing access response (<c>GET /v1/admin/users/{id}/access</c>) is an EDITING model: it
/// hides cancelled rows, omits the hidden standalone add-on container, lists add-ons as bare codes with no name, expiry
/// or source, and cannot show scholarships or promotional Sami grants. An admin checking a learner needs one card per
/// individually held thing, so this builds that list straight from the same tables, with one stable key per card
/// (an add-on item is never also a package card, a standalone container is never a card, and a row is never repeated).
/// Writes nothing and calls no provider.
/// </summary>
public static class AdminUserAccessOverview
{
    public static class Kinds
    {
        public const string Package = "package";
        public const string AddOn = "addon";
        public const string Scholarship = "scholarship";
        public const string Companion = "companion";
    }

    /// <summary>active = grants access now; pending = awaiting activation or not started yet; paused = frozen / paused /
    /// suspended / past due; expired = past its end; revoked = cancelled or removed.</summary>
    public static class States
    {
        public const string Active = "active";
        public const string Pending = "pending";
        public const string Paused = "paused";
        public const string Expired = "expired";
        public const string Revoked = "revoked";
    }

    /// <summary>Where a row came from. <c>other</c> means nothing on record says (legacy or imported rows).</summary>
    public static class Sources
    {
        public const string Purchase = "purchase";
        public const string AdminGrant = "admin_grant";
        public const string Other = "other";
    }

    public static async Task<AdminAccessOverviewDto> BuildAsync(
        LearnerDbContext db, TimeProvider timeProvider, string userId, CancellationToken ct)
    {
        var userExists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, ct);
        if (!userExists)
        {
            throw ApiException.NotFound("user_not_found", "User not found.");
        }

        var now = timeProvider.GetUtcNow();

        // Draft is a pre-payment checkout scaffold, never a thing the learner holds (same rule as every other listing).
        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && s.Status != SubscriptionStatus.Draft)
            .ToListAsync(ct);
        var subscriptionIds = subscriptions.Select(s => s.Id).ToList();

        var planCodes = subscriptions
            .Select(s => s.PlanId)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct()
            .ToList();
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => planCodes.Contains(p.Code) || planCodes.Contains(p.Id))
            .Select(p => new { p.Id, p.Code, p.Name })
            .ToListAsync(ct);
        var planNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in plans)
        {
            planNames.TryAdd(plan.Code, plan.Name);
            planNames.TryAdd(plan.Id, plan.Name);
        }

        // Source evidence for a package. A completed plan quote or an approved proof means it was bought; an admin
        // grant leaves an audit row keyed on the subscription id. Purchase wins when both exist (an admin releasing a
        // paid order that was awaiting manual delivery is still a purchase).
        var purchasedSubscriptionIds = new HashSet<string>(StringComparer.Ordinal);
        var adminGrantedSubscriptionIds = new HashSet<string>(StringComparer.Ordinal);
        if (subscriptionIds.Count > 0)
        {
            var quoted = await db.BillingQuotes.AsNoTracking()
                .Where(q => q.UserId == userId
                    && q.Status == BillingQuoteStatus.Completed
                    && q.PlanCode != null
                    && q.SubscriptionId != null
                    && subscriptionIds.Contains(q.SubscriptionId!))
                .Select(q => q.SubscriptionId!)
                .ToListAsync(ct);
            purchasedSubscriptionIds.UnionWith(quoted);

            // A further package of a multi-package order has no quote of its own: its id names the order it came from.
            var extraOrderQuoteIds = subscriptionIds
                .Select(id => (SubscriptionId: id, QuoteId: OetLearner.Api.Services.Billing.CartPlanOrder.QuoteIdOfExtra(id)))
                .Where(pair => pair.QuoteId is not null)
                .ToList();
            if (extraOrderQuoteIds.Count > 0)
            {
                var quoteIds = extraOrderQuoteIds.Select(pair => pair.QuoteId!).ToList();
                var completedOrders = await db.BillingQuotes.AsNoTracking()
                    .Where(q => q.UserId == userId && q.Status == BillingQuoteStatus.Completed && quoteIds.Contains(q.Id))
                    .Select(q => q.Id)
                    .ToListAsync(ct);
                purchasedSubscriptionIds.UnionWith(
                    extraOrderQuoteIds.Where(pair => completedOrders.Contains(pair.QuoteId!)).Select(pair => pair.SubscriptionId));
            }

            var proofs = await db.ManualPaymentRequests.AsNoTracking()
                .Where(r => r.UserId == userId
                    && r.AccessGrantedSubscriptionId != null
                    && subscriptionIds.Contains(r.AccessGrantedSubscriptionId!))
                .Select(r => r.AccessGrantedSubscriptionId!)
                .ToListAsync(ct);
            purchasedSubscriptionIds.UnionWith(proofs);

            var granted = await db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceType == "UserAccess"
                    && a.ResourceId != null
                    && subscriptionIds.Contains(a.ResourceId!)
                    && (a.Action == "Package Granted" || a.Action == "Package Re-granted"))
                .Select(a => a.ResourceId!)
                .Distinct()
                .ToListAsync(ct);
            adminGrantedSubscriptionIds.UnionWith(granted);
        }

        var items = new List<AdminAccessOverviewItemDto>();
        var packageNameBySubscription = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var sub in subscriptions)
        {
            if (string.Equals(sub.PlanId, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase))
            {
                // Hidden container for add-ons that have no course package: its items are the cards, never the container.
                continue;
            }

            var name = planNames.TryGetValue(sub.PlanId, out var planName) && !string.IsNullOrWhiteSpace(planName)
                ? planName
                : sub.PlanId;
            packageNameBySubscription[sub.Id] = name;

            items.Add(new AdminAccessOverviewItemDto(
                Key: $"sub:{sub.Id}",
                Kind: Kinds.Package,
                Name: name,
                Code: sub.PlanId,
                SubscriptionId: sub.Id,
                State: PackageState(sub, now),
                Status: sub.Status.ToString(),
                StartsAt: sub.StartedAt,
                EndsAt: sub.ExpiresAt,
                Source: purchasedSubscriptionIds.Contains(sub.Id)
                    ? Sources.Purchase
                    : adminGrantedSubscriptionIds.Contains(sub.Id) ? Sources.AdminGrant : Sources.Other,
                ParentName: null,
                Quantity: 1,
                FulfilmentStatus: sub.FulfilmentStatus,
                Note: null));
        }

        if (subscriptionIds.Count > 0)
        {
            var rows = await db.SubscriptionItems.AsNoTracking()
                .Where(i => subscriptionIds.Contains(i.SubscriptionId))
                .ToListAsync(ct);
            var addOnCodes = rows.Select(i => i.ItemCode).Distinct().ToList();
            var addOnNameRows = await db.BillingAddOns.AsNoTracking()
                .Where(a => addOnCodes.Contains(a.Code))
                .Select(a => new { a.Code, a.Name })
                .ToListAsync(ct);
            var addOnNames = addOnNameRows
                .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);

            foreach (var item in rows)
            {
                var name = addOnNames.TryGetValue(item.ItemCode, out var addOnName) && !string.IsNullOrWhiteSpace(addOnName)
                    ? addOnName
                    : item.ItemCode;
                packageNameBySubscription.TryGetValue(item.SubscriptionId, out var parentName);
                items.Add(new AdminAccessOverviewItemDto(
                    Key: $"item:{item.Id}",
                    Kind: Kinds.AddOn,
                    Name: name,
                    Code: item.ItemCode,
                    SubscriptionId: item.SubscriptionId,
                    State: ItemState(item, now),
                    Status: item.Status.ToString(),
                    StartsAt: item.StartsAt,
                    EndsAt: item.EndsAt,
                    // Fulfilment of a purchase always records its quote; an admin grant never does.
                    Source: !string.IsNullOrWhiteSpace(item.QuoteId) || !string.IsNullOrWhiteSpace(item.CheckoutSessionId)
                        ? Sources.Purchase
                        : Sources.AdminGrant,
                    ParentName: parentName,
                    Quantity: Math.Max(1, item.Quantity),
                    FulfilmentStatus: null,
                    Note: null));
            }
        }

        var scholarships = await db.Scholarships.AsNoTracking()
            .Where(s => s.UserId == userId)
            .ToListAsync(ct);
        foreach (var scholarship in scholarships)
        {
            items.Add(new AdminAccessOverviewItemDto(
                Key: $"scholarship:{scholarship.Id}",
                Kind: Kinds.Scholarship,
                Name: $"Scholarship ({scholarship.AccessTier})",
                Code: scholarship.AccessTier,
                SubscriptionId: null,
                State: ScholarshipState(scholarship, now),
                Status: scholarship.Status,
                StartsAt: scholarship.GrantedAt,
                EndsAt: scholarship.ExpiresAt,
                Source: Sources.AdminGrant,
                ParentName: null,
                Quantity: 1,
                FulfilmentStatus: null,
                Note: scholarship.Reason));
        }

        // Only an ENABLE is something the learner holds; a manual disable is a restriction and stays on the Sami card.
        var companionGrants = await db.CompanionUserAccesses.AsNoTracking()
            .Where(c => c.UserId == userId && c.Enabled)
            .ToListAsync(ct);
        foreach (var grant in companionGrants)
        {
            var expired = grant.ExpiresAt is { } end && end <= now;
            items.Add(new AdminAccessOverviewItemDto(
                Key: $"companion:{grant.ModuleKey}",
                Kind: Kinds.Companion,
                Name: string.Equals(grant.ModuleKey, "AiCompanion", StringComparison.OrdinalIgnoreCase)
                    ? "Sami AI Companion"
                    : grant.ModuleKey,
                Code: grant.ModuleKey,
                SubscriptionId: null,
                State: expired ? States.Expired : States.Active,
                Status: expired ? "Expired" : "Active",
                StartsAt: null,
                EndsAt: grant.ExpiresAt,
                Source: Sources.AdminGrant,
                ParentName: null,
                Quantity: 1,
                FulfilmentStatus: null,
                Note: string.Equals(grant.Source, CompanionAccessSources.Promotional, StringComparison.OrdinalIgnoreCase)
                    ? "Promotional grant"
                    : null));
        }

        return new AdminAccessOverviewDto(now, items);
    }

    private static string PackageState(Subscription sub, DateTimeOffset now)
    {
        switch (sub.Status)
        {
            case SubscriptionStatus.Cancelled:
                return States.Revoked;
            case SubscriptionStatus.Expired:
                return States.Expired;
            case SubscriptionStatus.Pending:
                return States.Pending;
            case SubscriptionStatus.Frozen:
            case SubscriptionStatus.Paused:
            case SubscriptionStatus.Suspended:
            case SubscriptionStatus.PastDue:
                return States.Paused;
        }

        // Active, Trial, FreezeRequested: the shared "StartedAt <= now < ExpiresAt" window decides.
        if (sub.ExpiresAt is { } end && end <= now) return States.Expired;
        if (sub.StartedAt > now) return States.Pending;
        return States.Active;
    }

    private static string ItemState(SubscriptionItem item, DateTimeOffset now)
    {
        if (item.Status == SubscriptionItemStatus.Cancelled) return States.Revoked;
        if (item.Status == SubscriptionItemStatus.Expired) return States.Expired;
        if (item.EndsAt is { } end && end <= now) return States.Expired;
        if (item.StartsAt > now) return States.Pending;
        return States.Active;
    }

    private static string ScholarshipState(Scholarship scholarship, DateTimeOffset now)
    {
        if (scholarship.RevokedAt is not null
            || string.Equals(scholarship.Status, "revoked", StringComparison.OrdinalIgnoreCase))
        {
            return States.Revoked;
        }
        if (string.Equals(scholarship.Status, "expired", StringComparison.OrdinalIgnoreCase)
            || (scholarship.ExpiresAt is { } end && end <= now))
        {
            return States.Expired;
        }
        if (string.Equals(scholarship.Status, "pending", StringComparison.OrdinalIgnoreCase)
            || scholarship.GrantedAt > now)
        {
            return States.Pending;
        }
        return States.Active;
    }
}

/// <summary>Response of <c>GET /v1/admin/users/{userId}/access/overview</c>.</summary>
public sealed record AdminAccessOverviewDto(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<AdminAccessOverviewItemDto> Items);

/// <summary>One thing the learner holds. <see cref="Key"/> is unique per card; <see cref="SubscriptionId"/> is the package
/// row (packages) or the package/container an add-on hangs off.</summary>
public sealed record AdminAccessOverviewItemDto(
    string Key,
    string Kind,
    string Name,
    string Code,
    string? SubscriptionId,
    string State,
    string Status,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt,
    string Source,
    string? ParentName,
    int Quantity,
    string? FulfilmentStatus,
    string? Note);
