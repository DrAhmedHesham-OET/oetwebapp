using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Resolves whether a buyer is allowed to purchase a given add-on, per the
/// OET 2026 portfolio's "three independent eligibility flags" rule:
///
/// <list type="bullet">
///   <item>Writing letter assessment add-ons require a parent enrolment with <c>WritingAddonsEnabled=true</c>.</item>
///   <item>Speaking session add-ons require a parent with <c>SpeakingAddonsEnabled=true</c>.</item>
///   <item>The subscriber Tutor Book add-on (£25 now, £32 later; price set in Admin) requires an active parent course on the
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

public sealed record AddonEligibilityDiagnosisRow(
    string SubscriptionId,
    string Status,
    string PlanId,
    string? PlanCode,
    string? Family,
    DateTimeOffset StartedAt,
    DateTimeOffset? ExpiresAt,
    bool CountsAsEnrolment,
    string? ExcludedBecause,
    bool UnlocksWriting,
    bool UnlocksSpeaking,
    bool UnlocksTutorBook);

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
            // A course that already includes the Tutor Book does not block the add-on while the admin switch is on (the approved
            // matrix lists Ultimate, Full and Crash Complete for it). A separately bought Tutor Book or an active add-on below always does.
            var alreadyOwnsPlatformTutorBook = !Tunables.BillingTutorBookAddonOnBundles.Value
                && await db.Subscriptions.AsNoTracking()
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

        var candidateRows = await LoadParentEnrolmentsAsync(userId, now, ct);

        // Phase 6a — the Extend Access add-on carries no eligibilityFlag; it is
        // eligible against any active subscription whose plan permits extension
        // (ExtensionAllowed == true, e.g. tutor-book is false). Guarded on kind so
        // every existing add-on continues to match purely on its flag.
        var isAccessExtension = string.Equals(addOn.AddonKind, "access_extension", StringComparison.OrdinalIgnoreCase);

        // Owner handover 2 Nov 2026 (Part B): one qualifying enrolment unlocks the add-on whether or not the base package already
        // bundles the same service. The approved matrix (AddonEligibilityPolicy) decides for the governed families; the stored
        // per-plan flag only decides for plans outside it.
        var matches = candidateRows
            .Where(row => isAccessExtension
                ? row.Plan.ExtensionAllowed
                : QualifiesFor(row.Plan, flag))
            .OrderByDescending(row => row.ExpiresAt ?? DateTimeOffset.MaxValue)
            .ThenBy(row => row.Id, StringComparer.Ordinal)
            .ToList();

        if (matches.Count == 0)
        {
            // Find the cheapest plan that would unlock this add-on.
            var redirectSku = await ResolveCheapestEligiblePlanCodeAsync(flag, ct);
            return Fail(addOn.Code, addOn.Name, addOn.AddonKind, addOn.EligibilityFlag, reason: "no_eligible_parent", redirect: redirectSku);
        }

        var parents = matches
            .Select(row => new EligibleParentEnrolment(row.Id, row.Plan.Code, row.Plan.Name, row.ExpiresAt))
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

    /// <summary>
    /// True when <paramref name="plan"/> unlocks the add-on family named by <paramref name="flag"/>: the approved matrix when it
    /// governs the plan, otherwise the stored per-plan flags. Shared by the quote, the catalogue, the entitlement snapshot and
    /// the admin matrix so every surface answers the same way.
    /// </summary>
    public static bool QualifiesFor(BillingPlan plan, string? flag)
        => AddonEligibilityPolicy.Qualifies(
            plan.Code,
            flag,
            plan.WritingAddonsEnabled,
            plan.SpeakingAddonsEnabled,
            plan.TutorBookDiscountEnabled,
            IsTutorBookParentPlanCode);

    // An enrolment that the learner currently holds and can hang an add-on on. Frozen is included: a frozen
    // enrolment is still the learner's qualifying course, and the add-on keeps its own validity clock.
    private static readonly SubscriptionStatus[] ParentStatuses =
    [
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
        SubscriptionStatus.Frozen,
    ];

    private sealed record ParentEnrolment(string Id, DateTimeOffset? ExpiresAt, BillingPlan Plan);

    private sealed record SubscriptionRef(
        string Id,
        string PlanId,
        string? PlanVersionId,
        SubscriptionStatus Status,
        DateTimeOffset StartedAt,
        DateTimeOffset? ExpiresAt);

    private static IEnumerable<string> KeyVariants(string? value)
    {
        var raw = (value ?? string.Empty).Trim();
        if (raw.Length == 0) yield break;
        var lower = raw.ToLowerInvariant();
        var bare = lower.StartsWith("plan_", StringComparison.Ordinal) ? lower[5..] : lower;
        yield return raw;
        yield return lower;
        yield return bare;
        yield return "plan_" + bare;
    }

    /// <summary>
    /// Joins each subscription to its billing plan. A subscription points at its plan by code, by <c>plan_</c> id or (for
    /// some admin grants and older purchases) only by plan version id, so all three are resolved. Subscriptions whose plan
    /// cannot be found are simply absent from the result.
    /// </summary>
    private async Task<Dictionary<string, BillingPlan>> BindPlansAsync(IReadOnlyList<SubscriptionRef> subs, CancellationToken ct)
    {
        var bound = new Dictionary<string, BillingPlan>(StringComparer.Ordinal);
        if (subs.Count == 0) return bound;

        var versionIds = subs
            .Where(s => !string.IsNullOrWhiteSpace(s.PlanVersionId))
            .Select(s => s.PlanVersionId!)
            .Distinct()
            .ToList();
        var versionToPlan = versionIds.Count == 0
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : await db.BillingPlanVersions.AsNoTracking()
                .Where(v => versionIds.Contains(v.Id))
                .Select(v => new { v.Id, v.PlanId })
                .ToDictionaryAsync(v => v.Id, v => v.PlanId, StringComparer.Ordinal, ct);

        var keys = subs
            .SelectMany(s => KeyVariants(s.PlanId))
            .Concat(versionToPlan.Values.SelectMany(KeyVariants))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => keys.Contains(p.Code) || keys.Contains(p.Id))
            .ToListAsync(ct);
        if (plans.Count == 0) return bound;

        BillingPlan? Find(string? key)
        {
            foreach (var variant in KeyVariants(key))
            {
                var hit = plans.FirstOrDefault(p => p.Code == variant || p.Id == variant);
                if (hit is not null) return hit;
            }

            return null;
        }

        foreach (var sub in subs)
        {
            var plan = Find(sub.PlanId)
                ?? (sub.PlanVersionId is not null && versionToPlan.TryGetValue(sub.PlanVersionId, out var versionPlanId)
                    ? Find(versionPlanId)
                    : null);
            if (plan is not null) bound[sub.Id] = plan;
        }

        return bound;
    }

    /// <summary>The learner's live enrolments (status, start and expiry all current), each joined to its billing plan.</summary>
    private async Task<List<ParentEnrolment>> LoadParentEnrolmentsAsync(string userId, DateTimeOffset now, CancellationToken ct)
    {
        var subs = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && s.PlanId != Subscription.StandaloneAddonPlanId
                && ParentStatuses.Contains(s.Status)
                && s.StartedAt <= now
                && (s.ExpiresAt == null || s.ExpiresAt > now))
            .Select(s => new SubscriptionRef(s.Id, s.PlanId, s.PlanVersionId, s.Status, s.StartedAt, s.ExpiresAt))
            .ToListAsync(ct);

        var bound = await BindPlansAsync(subs, ct);
        return subs
            .Where(s => bound.ContainsKey(s.Id))
            .Select(s => new ParentEnrolment(s.Id, s.ExpiresAt, bound[s.Id]))
            .ToList();
    }

    /// <summary>
    /// Admin diagnosis (on-demand, read-only): every subscription the learner has, whether it counts as a qualifying
    /// enrolment right now, why not, and which of the three add-on families its plan unlocks. This is how a rejected add-on
    /// purchase is traced to its cause without guessing from a screenshot.
    /// </summary>
    public async Task<IReadOnlyList<AddonEligibilityDiagnosisRow>> DiagnoseAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var subs = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.StartedAt)
            .Select(s => new SubscriptionRef(s.Id, s.PlanId, s.PlanVersionId, s.Status, s.StartedAt, s.ExpiresAt))
            .ToListAsync(ct);
        var bound = await BindPlansAsync(subs, ct);

        return subs.Select(s =>
        {
            bound.TryGetValue(s.Id, out var plan);
            string? excluded = null;
            if (s.PlanId == Subscription.StandaloneAddonPlanId) excluded = "standalone add-on container (never a parent enrolment)";
            else if (!ParentStatuses.Contains(s.Status)) excluded = $"status is {s.Status}";
            else if (s.StartedAt > now) excluded = "start date is in the future";
            else if (s.ExpiresAt is not null && s.ExpiresAt <= now) excluded = "access has expired";
            else if (plan is null) excluded = "no billing plan matches this subscription's plan id or plan version";

            return new AddonEligibilityDiagnosisRow(
                s.Id,
                s.Status.ToString(),
                s.PlanId,
                plan?.Code,
                plan is null ? null : AddonEligibilityPolicy.GovernedFamily(plan.Code),
                s.StartedAt,
                s.ExpiresAt,
                excluded is null,
                excluded,
                plan is not null && QualifiesFor(plan, AddonEligibilityPolicy.WritingFlag),
                plan is not null && QualifiesFor(plan, AddonEligibilityPolicy.SpeakingFlag),
                plan is not null && QualifiesFor(plan, AddonEligibilityPolicy.TutorBookFlag));
        }).ToList();
    }

    private async Task<string?> ResolveCheapestEligiblePlanCodeAsync(string flag, CancellationToken ct)
    {
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active && p.IsVisible && !p.IsDraft)
            .ToListAsync(ct);

        return plans
            .Where(p => QualifiesFor(p, flag))
            .OrderBy(p => p.Price)
            .ThenBy(p => p.DisplayOrder)
            .Select(p => p.Code)
            .FirstOrDefault();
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
