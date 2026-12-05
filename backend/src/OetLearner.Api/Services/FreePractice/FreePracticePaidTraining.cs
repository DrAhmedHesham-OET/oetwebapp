using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// "Does this learner already have paid training on the website?" (owner brief, 5 Dec 2026). A learner who does is not covered by the Free
/// Practice Campaign: nothing is spent, no new window opens and no "available again" time is promised, so the account is an ordinary one
/// and its own paid access applies exactly as before. The rule only ever LOOKS at the paid enrolment records; it writes nothing and never
/// limits what the learner has paid for.
///
/// The records are the ones the website already trusts for access: a live <see cref="Subscription"/> (a purchased or admin-allocated course
/// package) and a live <see cref="SubscriptionItem"/> (a purchased add-on package such as Quick Check, Exam Prep Pro, OET Mastery or Writing / Speaking Ultimate). A
/// package that expires, is cancelled, refunded or lapses stops counting by itself, so the learner is eligible again from their next window.
/// A trial, a package still waiting for manual hand-over and a package handed over outside the website are not enrolments and never count.
/// </summary>
internal static class FreePracticePaidTraining
{
    internal const string KindCourse = "course";
    internal const string KindAddOn = "addon";

    /// <summary>
    /// Subscription statuses that are a live paid enrolment: the same set the entitlement resolver grants access for, except a Trial (a free
    /// trial is not paid). A frozen package still counts (its days are only parked); a lapsed, cancelled, expired or pending one does not.
    /// </summary>
    private static readonly SubscriptionStatus[] PaidStatuses =
        [SubscriptionStatus.Active, SubscriptionStatus.FreezeRequested, SubscriptionStatus.Frozen];

    /// <summary>The statuses an add-on package may sit under (the course package it was bought with, or the hidden standalone container).</summary>
    private static readonly SubscriptionStatus[] AddOnParentStatuses =
        [SubscriptionStatus.Active, SubscriptionStatus.Trial, SubscriptionStatus.FreezeRequested, SubscriptionStatus.Frozen];

    /// <summary>Add-on packages the owner named: Quick Check, Exam Prep Pro, OET Mastery, Writing Ultimate and Speaking Ultimate. Matched by code, never by display name.</summary>
    internal static readonly IReadOnlyList<string> CountedAddOnCodes = ["pkg_quick_check", "pkg_exam_prep_pro", "pkg_oet_mastery", "pkg_writing_ultimate", "pkg_speaking_ultimate"];

    /// <summary>One live paid package a learner holds. <see cref="EndsAt"/> is null when it has no end date (or is frozen).</summary>
    internal sealed record Holding(string UserId, string Kind, string Code, string Name, DateTimeOffset? EndsAt, bool Frozen)
    {
        /// <summary>The admin-facing reason, e.g. "active Ultimate OET Course - Medicine (until 12 Mar 2027)".</summary>
        internal string Reason => Frozen
            ? $"frozen {Name}"
            : EndsAt is { } end
                ? $"active {Name} (until {end.UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture)})"
                : $"active {Name}";
    }

    /// <summary>The one decision for a subscription package: does holding it count, and why. Pure, so the self-check runs the real rule.</summary>
    internal static (bool Counts, string Why, bool Confirm) Classify(string? productCategory, string? planCode, bool externalOnly)
    {
        var code = (planCode ?? string.Empty).Trim();
        var category = (productCategory ?? string.Empty).Trim();

        if (string.Equals(code, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Hidden container that holds add-on packs; the add-on itself is judged on its own.", false);
        }
        if (externalOnly)
        {
            return (false, "Handed over outside the website, so it is not a website enrolment.", false);
        }
        if (category.Equals("book", StringComparison.OrdinalIgnoreCase) || code.StartsWith("tutor-book", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "A book, not training. Confirm with the owner.", true);
        }
        if (category.Equals("recall_package", StringComparison.OrdinalIgnoreCase) || code.StartsWith("listening-recalls", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Recall study material, not a training course. Confirm with the owner.", true);
        }
        if (category.Equals("speaking_session", StringComparison.OrdinalIgnoreCase)
            || code.Equals("speaking-1session", StringComparison.OrdinalIgnoreCase)
            || code.Equals("speaking-2sessions", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "A single private session, not a course enrolment. Confirm with the owner.", true);
        }

        return category.ToLowerInvariant() switch
        {
            "full_course" or "full_course_bundle" => (true, "Full course family (Full, Ultimate, Classic, Nursing, TutorBook bundles).", false),
            "crash_course" or "crash_course_bundle" => (true, "Crash course (with or without assessments or TutorBook).", false),
            "writing_crash" or "writing_crash_bundle" or "speaking_crash" => (true, "Writing or Speaking Crash course.", false),
            "combo_double" or "combo_mega" => (true, "Course combo (Double or Mega Special).", false),
            "foundation" => (true, "Basic English course: a paid recorded course, so it counts. Confirm with the owner.", true),
            _ => (true, "Any other paid package counts by default. Confirm with the owner if this one should not.", true),
        };
    }

    /// <summary>The same decision for an add-on package: only the three the owner named count.</summary>
    internal static (bool Counts, string Why, bool Confirm) ClassifyAddOn(string? code, string? addonKind)
    {
        if (CountedAddOnCodes.Contains(code ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            return (true, "Named by the owner: Quick Check, Exam Prep Pro, OET Mastery, Writing Ultimate and Speaking Ultimate.", false);
        }

        return string.Equals(addonKind, "ai_package", StringComparison.OrdinalIgnoreCase)
            ? (false, "Practice credits or mocks only, not a training enrolment. Confirm with the owner.", true)
            : (false, "An assessment, session, book or extension top-up, not a training enrolment.", false);
    }

    /// <summary>The live paid packages of the given learners (every learner when <paramref name="userIds"/> is null), read from the enrolment records.</summary>
    internal static async Task<IReadOnlyList<Holding>> LoadAsync(
        LearnerDbContext db, DateTimeOffset now, IReadOnlyCollection<string>? userIds, CancellationToken ct)
        => (await ScanAsync(db, now, userIds, ct)).Holdings;

    /// <param name="Holdings">The live paid packages found.</param>
    /// <param name="UnresolvedPlans">Live course subscriptions whose plan no longer exists (they grant no access, so they are not counted; the self-check flags them).</param>
    internal sealed record Scan(IReadOnlyList<Holding> Holdings, int UnresolvedPlans);

    internal static async Task<Scan> ScanAsync(
        LearnerDbContext db, DateTimeOffset now, IReadOnlyCollection<string>? userIds, CancellationToken ct)
    {
        var holdings = new List<Holding>();
        var unresolved = 0;
        var ids = userIds?.ToArray();
        if (ids is { Length: 0 }) return new Scan(holdings, 0);

        // Course packages. The date window is judged in memory (EF InMemory does not translate `ExpiresAt == null || ExpiresAt > now` reliably).
        var subs = db.Subscriptions.AsNoTracking()
            .Where(s => s.PlanId != Subscription.StandaloneAddonPlanId && PaidStatuses.Contains(s.Status) && s.StartedAt <= now);
        if (ids is not null) subs = subs.Where(s => ids.Contains(s.UserId));
        var live = (await subs.Select(s => new { s.UserId, s.PlanId, s.Status, s.ExpiresAt }).ToListAsync(ct))
            .Where(s => s.Status == SubscriptionStatus.Frozen || s.ExpiresAt is null || s.ExpiresAt > now)
            .ToList();

        if (live.Count > 0)
        {
            var keys = live.Select(s => s.PlanId.Trim()).Distinct().ToArray();
            var plans = await db.BillingPlans.AsNoTracking().Where(p => keys.Contains(p.Id) || keys.Contains(p.Code)).ToListAsync(ct);
            var byKey = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
            foreach (var plan in plans)
            {
                byKey.TryAdd(plan.Id.Trim(), plan);
                byKey.TryAdd(plan.Code.Trim(), plan);
            }

            foreach (var sub in live)
            {
                // A package whose plan no longer exists grants no access on the website, so it is not an enrolment either.
                if (!byKey.TryGetValue(sub.PlanId.Trim(), out var plan))
                {
                    unresolved++;
                    continue;
                }
                if (!Classify(plan.ProductCategory, plan.Code, ManualDeliveryPolicy.IsExternalOnly(plan)).Counts) continue;

                var frozen = sub.Status == SubscriptionStatus.Frozen;
                holdings.Add(new Holding(sub.UserId, KindCourse, plan.Code, plan.Name, frozen ? null : sub.ExpiresAt, frozen));
            }
        }

        // Add-on packages (Quick Check, Exam Prep Pro, OET Mastery, Writing / Speaking Ultimate): a live item under a live parent, the same window the Mastery ledger rule uses.
        var codes = CountedAddOnCodes.ToArray();
        var items = from item in db.SubscriptionItems.AsNoTracking()
                    join parent in db.Subscriptions.AsNoTracking() on item.SubscriptionId equals parent.Id
                    where codes.Contains(item.ItemCode)
                          && item.Status == SubscriptionItemStatus.Active
                          && item.StartsAt <= now
                          && AddOnParentStatuses.Contains(parent.Status)
                          && parent.StartedAt <= now
                    select new { parent.UserId, parent.ExpiresAt, item.ItemCode, item.EndsAt };
        if (ids is not null) items = items.Where(i => ids.Contains(i.UserId));
        var liveItems = (await items.ToListAsync(ct))
            .Where(i => (i.ExpiresAt is null || i.ExpiresAt > now) && (i.EndsAt is null || i.EndsAt > now))
            .ToList();

        if (liveItems.Count > 0)
        {
            var names = await db.BillingAddOns.AsNoTracking()
                .Where(a => codes.Contains(a.Code))
                .Select(a => new { a.Code, a.Name })
                .ToListAsync(ct);
            var nameOf = names.ToDictionary(n => n.Code, n => n.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var item in liveItems)
            {
                holdings.Add(new Holding(
                    item.UserId, KindAddOn, item.ItemCode, nameOf.GetValueOrDefault(item.ItemCode) ?? item.ItemCode, item.EndsAt, false));
            }
        }

        return new Scan(holdings, unresolved);
    }

    /// <summary>True when the learner holds at least one live paid package.</summary>
    internal static async Task<bool> HasAsync(LearnerDbContext db, string userId, DateTimeOffset now, CancellationToken ct)
        => (await LoadAsync(db, now, [userId], ct)).Count > 0;

    /// <summary>
    /// When the learner becomes eligible again: the end of the last package they hold, or null while any package has no end date (or is frozen).
    /// Free practice then returns from their next window.
    /// </summary>
    internal static DateTimeOffset? EligibleFrom(IEnumerable<Holding> holdings)
    {
        DateTimeOffset? latest = null;
        foreach (var holding in holdings)
        {
            if (holding.EndsAt is not { } end) return null;
            if (latest is null || end > latest) latest = end;
        }

        return latest;
    }
}
