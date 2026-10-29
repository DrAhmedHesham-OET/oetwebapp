using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Resolves whether a buyer is allowed to purchase a given add-on, per the
/// OET 2026 portfolio's "three independent eligibility flags" rule:
///
/// <list type="bullet">
///   <item>Writing letter assessment add-ons require a parent enrolment with <c>WritingAddonsEnabled=true</c>.</item>
///   <item>Speaking session add-ons require a parent with <c>SpeakingAddonsEnabled=true</c>.</item>
///   <item>The £32 Tutor Book add-on requires an active parent course on the
///   guidance-list allowlist with <c>TutorBookDiscountEnabled=true</c>, and no
///   prior Tutor Book purchase (block double-charge).</item>
/// </list>
///
/// <para>Returns the candidate parent enrolment(s) so the checkout UI can
/// either auto-apply (single candidate) or surface a selector
/// (multiple candidates). When no candidate exists, returns the cheapest
/// eligible plan code so the UI can render a one-click upsell CTA.</para>
/// </summary>
public interface IAddonEligibilityService
{
    Task<AddonEligibilityResult> ResolveAsync(string userId, string addOnCode, CancellationToken ct);
}

public sealed record EligibleParentEnrolment(
    string SubscriptionId,
    string PlanCode,
    string PlanName,
    DateTimeOffset? ExpiresAt);

public sealed record AddonEligibilityResult(
    bool Eligible,
    string AddOnCode,
    string AddOnName,
    string? AddonKind,
    string? RequiredFlag,
    IReadOnlyList<EligibleParentEnrolment> EligibleParents,
    string? Reason,
    string? RedirectSku);

public sealed class AddonEligibilityService(LearnerDbContext db) : IAddonEligibilityService
{
    private static readonly HashSet<string> TutorBookParentPlanCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "full-condensed-medicine",
        "full-nursing",
        "full-nursing-assessment",
        "full-nursing-premium",
        "full-pharmacy",
        "crash-course",
        "crash-3letters",
        "crash-5letters",
        "writing-crash",
        "writing-crash-2",
        "writing-crash-3",
        "writing-crash-5",
        "writing-crash-7",
        "writing-crash-10",
        "speaking-crash",
        "double-special",
        "mega-special",
    };

    public static bool IsTutorBookParentPlanCode(string? planCode) =>
        !string.IsNullOrWhiteSpace(planCode) && TutorBookParentPlanCodes.Contains(planCode);

    public async Task<AddonEligibilityResult> ResolveAsync(string userId, string addOnCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Fail(addOnCode, name: "?", kind: null, flag: null, reason: "user_missing", redirect: null);
        }

        var addOn = await db.BillingAddOns.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == addOnCode || a.Id == addOnCode, ct);
        if (addOn is null)
        {
            return Fail(addOnCode, name: "?", kind: null, flag: null, reason: "addon_not_found", redirect: null);
        }

        var now = DateTimeOffset.UtcNow;

        // Add-ons that do not require an eligible parent skip the check.
        if (!addOn.RequiresEligibleParent)
        {
            return new AddonEligibilityResult(
                Eligible: true,
                AddOnCode: addOn.Code,
                AddOnName: addOn.Name,
                AddonKind: addOn.AddonKind,
                RequiredFlag: null,
                EligibleParents: Array.Empty<EligibleParentEnrolment>(),
                Reason: null,
                RedirectSku: null);
        }

        // Tutor Book add-on has an additional "no double-charge" guard.
        var isTutorBookAddon = string.Equals(addOn.AddonKind, "tutor_book", StringComparison.OrdinalIgnoreCase);
        if (isTutorBookAddon)
        {
            var alreadyOwnsPlatformTutorBook = await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId && s.StartedAt <= now)
                .Where(CourseBundlePolicy.HoldsTutorBook(now))
                .AnyAsync(ct);
            var alreadyPurchasedTutorBook = await db.Subscriptions.AsNoTracking()
                .Where(s => s.UserId == userId)
                .AnyAsync(s =>
                    (db.BillingPlans.Any(plan =>
                            plan.Code == "tutor-book"
                            && (plan.Code == s.PlanId || plan.Id == s.PlanId))
                        && s.Status != SubscriptionStatus.Cancelled
                        && s.Status != SubscriptionStatus.Expired)
                    || db.SubscriptionItems.Any(item =>
                        item.SubscriptionId == s.Id
                        && item.ItemCode == "tutor-book-addon"
                        && item.Status == SubscriptionItemStatus.Active
                        && item.StartsAt <= now
                        && (item.EndsAt == null || item.EndsAt > now)
                        && (s.Status == SubscriptionStatus.Active
                            || s.Status == SubscriptionStatus.Trial
                            || s.Status == SubscriptionStatus.FreezeRequested)), ct);
            if (alreadyOwnsPlatformTutorBook || alreadyPurchasedTutorBook)
            {
                return Fail(
                    addOn.Code, addOn.Name, addOn.AddonKind, addOn.EligibilityFlag,
                    reason: "addon_already_owned",
                    redirect: null);
            }
        }

        var flag = addOn.EligibilityFlag?.Trim().ToLowerInvariant() ?? string.Empty;

        // Query the user's active subscriptions joined to their plan to read the three flag columns.
        var candidateRows = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && (s.Status == SubscriptionStatus.Active
                    || s.Status == SubscriptionStatus.Trial
                    || s.Status == SubscriptionStatus.FreezeRequested)
                && s.StartedAt <= now
                && (s.ExpiresAt == null || s.ExpiresAt > now))
            .SelectMany(
                s => db.BillingPlans.AsNoTracking()
                    .Where(p => p.Code == s.PlanId || p.Id == s.PlanId),
                (s, p) => new
                {
                    s.Id,
                    s.ExpiresAt,
                    PlanCode = p.Code,
                    PlanName = p.Name,
                    p.WritingAddonsEnabled,
                    p.SpeakingAddonsEnabled,
                    p.TutorBookDiscountEnabled,
                    p.ExtensionAllowed
                })
            .ToListAsync(ct);

        // Phase 6a — the Extend Access add-on carries no eligibilityFlag; it is
        // eligible against any active subscription whose plan permits extension
        // (ExtensionAllowed == true, e.g. tutor-book is false). Guarded on kind so
        // every existing add-on continues to match purely on its flag.
        var isAccessExtension = string.Equals(addOn.AddonKind, "access_extension", StringComparison.OrdinalIgnoreCase);

        var matches = candidateRows.Where(row => isAccessExtension
            ? row.ExtensionAllowed
            : (!isTutorBookAddon || IsTutorBookParentPlanCode(row.PlanCode))
              && FlagMatches(row.WritingAddonsEnabled, row.SpeakingAddonsEnabled, row.TutorBookDiscountEnabled, flag)).ToList();

        if (matches.Count == 0)
        {
            // Find the cheapest plan that would unlock this add-on.
            var redirectSku = await ResolveCheapestEligiblePlanCodeAsync(flag, ct);
            return Fail(addOn.Code, addOn.Name, addOn.AddonKind, addOn.EligibilityFlag, reason: "no_eligible_parent", redirect: redirectSku);
        }

        var parents = matches
            .Select(row => new EligibleParentEnrolment(row.Id, row.PlanCode, row.PlanName, row.ExpiresAt))
            .ToList();

        return new AddonEligibilityResult(
            Eligible: true,
            AddOnCode: addOn.Code,
            AddOnName: addOn.Name,
            AddonKind: addOn.AddonKind,
            RequiredFlag: flag,
            EligibleParents: parents,
            Reason: null,
            RedirectSku: null);
    }

    private static bool FlagMatches(bool writingAddons, bool speakingAddons, bool tutorBookDiscount, string flag) => flag switch
    {
        "writing_addons" => writingAddons,
        "speaking_addons" => speakingAddons,
        "tutor_book_discount" => tutorBookDiscount,
        _ => false
    };

    private async Task<string?> ResolveCheapestEligiblePlanCodeAsync(string flag, CancellationToken ct)
    {
        var query = db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft);

        query = flag switch
        {
            "writing_addons" => query.Where(p => p.WritingAddonsEnabled),
            "speaking_addons" => query.Where(p => p.SpeakingAddonsEnabled),
            "tutor_book_discount" => query.Where(p => p.TutorBookDiscountEnabled
                && TutorBookParentPlanCodes.Contains(p.Code)),
            _ => query.Where(p => false)
        };

        var cheapest = await query
            .OrderBy(p => p.Price)
            .ThenBy(p => p.DisplayOrder)
            .Select(p => p.Code)
            .FirstOrDefaultAsync(ct);

        return cheapest;
    }

    private static AddonEligibilityResult Fail(string code, string name, string? kind, string? flag, string reason, string? redirect)
        => new(
            Eligible: false,
            AddOnCode: code,
            AddOnName: name,
            AddonKind: kind,
            RequiredFlag: string.IsNullOrWhiteSpace(flag) ? null : flag,
            EligibleParents: Array.Empty<EligibleParentEnrolment>(),
            Reason: reason,
            RedirectSku: redirect);
}
