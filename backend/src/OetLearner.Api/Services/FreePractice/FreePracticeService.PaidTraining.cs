using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.FreePractice;

// Paid-training exclusion (owner requirement of 5 Dec 2026): a learner who already holds paid training on the website is not covered by the
// campaign. They keep the credits an open window already holds, get no new window after it, and become eligible again by themselves when
// their package expires or lapses. The rule only reads the paid enrolment records; it never writes to them or limits paid access.
public sealed partial class FreePracticeService
{
    /// <summary>
    /// The weighted rule with the paid-training rule on top. The common case (a window that is open and can pay) needs no enrolment lookup,
    /// because paid training keeps what an open window holds; every other answer is checked once against the paid enrolment records.
    /// </summary>
    private static async Task<FreePracticeRules.ConsumeResult> ConsumeUnlessPaidTrainingAsync(
        LearnerDbContext db, string userId, FreePracticeWindowState? state, FreePracticePolicy? windowPolicy, FreePracticePolicy current,
        DateTimeOffset now, string skill, string mode, TimeZoneInfo zone, CancellationToken ct)
    {
        var result = FreePracticeRules.Consume(state, windowPolicy, current, now, skill, mode, zone);
        if (result.Kind == FreePracticeConsumeKind.Granted && FreePracticeRules.WindowIsOpen(state, windowPolicy, now, zone)) return result;

        return await FreePracticePaidTraining.HasAsync(db, userId, now, ct)
            ? FreePracticeRules.Consume(state, windowPolicy, current, now, skill, mode, zone, paidTraining: true)
            : result;
    }

    /// <summary>True while the learner's own window of this campaign is still running (a paid-training learner keeps what it holds until it ends).</summary>
    internal static async Task<bool> HasOpenWindowAsync(
        LearnerDbContext db, string campaignId, string userId, string? timeZone, DateTimeOffset now, CancellationToken ct)
    {
        var window = await db.FreePracticeWindows.AsNoTracking()
            .FirstOrDefaultAsync(w => w.CampaignId == campaignId && w.UserId == userId, ct);
        if (window is null) return false;

        var policies = await LoadPoliciesAsync(db, campaignId, ct);
        var zone = FreePracticeZones.Find(LearnerTimeZone.Canonical(timeZone) ?? LearnerTimeZone.DefaultZone);
        return FreePracticeRules.WindowIsOpen(ToState(window), WindowPolicyFor(window, policies), now, zone);
    }

    private const string PaidTrainingRule =
        "A learner who holds a live paid package is not covered: no free credits, no new window and no return time. They keep the credits an "
        + "open window already holds. A trial, a package waiting for hand-over, and an expired, cancelled, refunded or lapsed package do not count, "
        + "so the learner is eligible again from their next window. Their paid access is never changed.";

    public async Task<FreePracticePaidTrainingReport> GetPaidTrainingAsync(string? search, int skip, int take, CancellationToken ct)
    {
        skip = Math.Max(0, skip);
        take = take <= 0 ? 50 : Math.Min(take, 200);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();

        var holdings = await FreePracticePaidTraining.LoadAsync(db, now, null, ct);
        var byUser = holdings.GroupBy(h => h.UserId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        // Only a learner account is ever covered by the campaign, so only a learner is ever excluded by this rule.
        var ids = byUser.Keys.ToList();
        var learners = db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Role == ApplicationUserRoles.Learner);
        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var lowered = term.ToLowerInvariant();
            learners = learners.Where(u => u.Id == term || u.Email.ToLower().Contains(lowered));
        }

        var total = await learners.CountAsync(ct);
        var page = await learners.OrderBy(u => u.Email).Skip(skip).Take(take).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var rows = page
            .Select(u => new FreePracticePaidLearnerView(
                u.Id, u.Email,
                byUser[u.Id].OrderBy(h => h.EndsAt ?? DateTimeOffset.MaxValue).Select(h => h.Reason).ToList(),
                FreePracticePaidTraining.EligibleFrom(byUser[u.Id])))
            .ToList();

        // The catalogue: every plan and add-on, whether holding it counts, and who holds one now.
        var holders = holdings
            .GroupBy(h => h.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(h => h.UserId).Distinct(StringComparer.Ordinal).Count(), StringComparer.OrdinalIgnoreCase);
        var packages = new List<FreePracticePaidPackageView>();
        foreach (var plan in await db.BillingPlans.AsNoTracking().OrderBy(p => p.DisplayOrder).ThenBy(p => p.Name).ToListAsync(ct))
        {
            var (counts, why, confirm) = FreePracticePaidTraining.Classify(plan.ProductCategory, plan.Code, ManualDeliveryPolicy.IsExternalOnly(plan));
            packages.Add(new FreePracticePaidPackageView(
                plan.Code, plan.Name, FreePracticePaidTraining.KindCourse, plan.ProductCategory, counts, why, confirm,
                plan.IsVisible, plan.Status.ToString(), counts ? holders.GetValueOrDefault(plan.Code) : null));
        }

        foreach (var addOn in await db.BillingAddOns.AsNoTracking().OrderBy(a => a.DisplayOrder).ThenBy(a => a.Name).ToListAsync(ct))
        {
            var (counts, why, confirm) = FreePracticePaidTraining.ClassifyAddOn(addOn.Code, addOn.AddonKind);
            packages.Add(new FreePracticePaidPackageView(
                addOn.Code, addOn.Name, FreePracticePaidTraining.KindAddOn, addOn.AddonKind, counts, why, confirm,
                addOn.Status == BillingAddOnStatus.Active, addOn.Status.ToString(), counts ? holders.GetValueOrDefault(addOn.Code) : null));
        }

        return new FreePracticePaidTrainingReport(packages, rows, total, skip, take, PaidTrainingRule, now);
    }
}
