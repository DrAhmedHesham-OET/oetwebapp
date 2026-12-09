using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <param name="Version">0 = no policy saved yet (the built-in strict default applies, and the trial cannot be activated until the owner saves one).</param>
public sealed record FreeTrialPolicyState(int Version, FreeTrialPolicy Policy, string Preset, DateTimeOffset? SavedAt, bool Saved);

/// <summary>Reads and writes the saved eligibility policy versions.</summary>
internal static class FreeTrialPolicyStore
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static FreeTrialPolicy Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new FreeTrialPolicy();
        try
        {
            return JsonSerializer.Deserialize<FreeTrialPolicy>(json, Json) ?? new FreeTrialPolicy();
        }
        catch (JsonException)
        {
            // An unreadable stored policy falls back to the strict default: never wider than the owner's earlier instruction.
            return new FreeTrialPolicy();
        }
    }

    internal static async Task<FreeTrialPolicyState> GetCurrentAsync(LearnerDbContext db, CancellationToken ct)
    {
        var row = await db.FreeTrialPolicyVersions.AsNoTracking().OrderByDescending(v => v.Version).FirstOrDefaultAsync(ct);
        return row is null
            ? new FreeTrialPolicyState(0, new FreeTrialPolicy(), FreeTrialPolicyPresets.Strict, null, false)
            : new FreeTrialPolicyState(row.Version, Parse(row.PolicyJson), row.Preset, row.CreatedAt, true);
    }

    /// <summary>The moment the trial was last switched on (the default boundary between existing and new accounts), or null.</summary>
    internal static DateTimeOffset? ActivatedAt()
        => DateTimeOffset.TryParse(Tunables.FreeTrialActivatedAt.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    internal static string EmailKey(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
}

/// <summary>
/// Loads the facts the policy judges from the real records: the learner's account, their live and ended paid packages and add-ons, completed
/// payments, the historic weekly free-practice ledger and enrolments, and old free-sample claims. Read-only, and never from a cached count.
/// </summary>
internal static class FreeTrialFactsLoader
{
    private static readonly SubscriptionStatus[] LiveStatuses = [SubscriptionStatus.Active, SubscriptionStatus.FreezeRequested, SubscriptionStatus.Frozen];
    private static readonly SubscriptionStatus[] LiveParentStatuses = [SubscriptionStatus.Active, SubscriptionStatus.Trial, SubscriptionStatus.FreezeRequested, SubscriptionStatus.Frozen];

    /// <param name="userIds">The accounts to load, or null for every learner account.</param>
    internal static async Task<Dictionary<string, FreeTrialFacts>> LoadAsync(
        LearnerDbContext db, DateTimeOffset now, IReadOnlyCollection<string>? userIds, CancellationToken ct)
    {
        var ids = userIds?.ToArray();
        var result = new Dictionary<string, FreeTrialFacts>(StringComparer.Ordinal);
        if (ids is { Length: 0 }) return result;

        var users = db.Users.AsNoTracking().Where(u => u.Role == ApplicationUserRoles.Learner);
        if (ids is not null) users = users.Where(u => ids.Contains(u.Id));
        var userRows = await users.Select(u => new { u.Id, u.CreatedAt, u.Email }).ToListAsync(ct);
        if (userRows.Count == 0) return result;
        var scope = ids ?? userRows.Select(u => u.Id).ToArray();
        var filtered = ids is not null;

        var active = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var past = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Add(Dictionary<string, HashSet<string>> map, string userId, string code)
        {
            if (!map.TryGetValue(userId, out var set)) map[userId] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(code.Trim());
        }

        // Course packages (any status but a trial or an unpaid pending order). The date window is judged in memory.
        var subs = db.Subscriptions.AsNoTracking()
            .Where(s => s.PlanId != Subscription.StandaloneAddonPlanId && s.Status != SubscriptionStatus.Pending && s.Status != SubscriptionStatus.Trial);
        if (filtered) subs = subs.Where(s => scope.Contains(s.UserId));
        var subRows = await subs.Select(s => new { s.UserId, s.PlanId, s.Status, s.StartedAt, s.ExpiresAt }).ToListAsync(ct);
        if (subRows.Count > 0)
        {
            var keys = subRows.Select(s => s.PlanId.Trim()).Distinct().ToArray();
            var plans = await db.BillingPlans.AsNoTracking().Where(p => keys.Contains(p.Id) || keys.Contains(p.Code)).Select(p => new { p.Id, p.Code }).ToListAsync(ct);
            var codeOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var plan in plans)
            {
                codeOf.TryAdd(plan.Id.Trim(), plan.Code.Trim());
                codeOf.TryAdd(plan.Code.Trim(), plan.Code.Trim());
            }
            foreach (var sub in subRows)
            {
                var code = codeOf.TryGetValue(sub.PlanId.Trim(), out var c) ? c : sub.PlanId.Trim();
                var live = LiveStatuses.Contains(sub.Status) && sub.StartedAt <= now
                           && (sub.Status == SubscriptionStatus.Frozen || sub.ExpiresAt is null || sub.ExpiresAt > now);
                Add(live ? active : past, sub.UserId, code);
            }
        }

        // Add-on packages (also those an admin granted through the hidden container).
        var items = from item in db.SubscriptionItems.AsNoTracking()
                    join parent in db.Subscriptions.AsNoTracking() on item.SubscriptionId equals parent.Id
                    where parent.Status != SubscriptionStatus.Pending
                    select new { parent.UserId, ParentStatus = parent.Status, ParentStart = parent.StartedAt, ParentEnd = parent.ExpiresAt, item.ItemCode, ItemStatus = item.Status, item.StartsAt, item.EndsAt };
        if (filtered) items = items.Where(i => scope.Contains(i.UserId));
        foreach (var item in await items.ToListAsync(ct))
        {
            var live = item.ItemStatus == SubscriptionItemStatus.Active && item.StartsAt <= now && (item.EndsAt is null || item.EndsAt > now)
                       && LiveParentStatuses.Contains(item.ParentStatus) && item.ParentStart <= now && (item.ParentEnd is null || item.ParentEnd > now);
            Add(live ? active : past, item.UserId, item.ItemCode);
        }

        var payments = db.PaymentTransactions.AsNoTracking().Where(p => p.Status == "completed" && p.Amount > 0);
        if (filtered) payments = payments.Where(p => scope.Contains(p.LearnerUserId));
        var paid = (await payments.Select(p => p.LearnerUserId).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var usages = db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed);
        if (filtered) usages = usages.Where(u => scope.Contains(u.UserId));
        var weeklyUsed = (await usages.Select(u => u.UserId).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var enrolments = db.FreePracticeEnrolments.AsNoTracking();
        var enrolled = filtered
            ? await enrolments.Where(e => scope.Contains(e.UserId)).Select(e => e.UserId).Distinct().ToListAsync(ct)
            : await enrolments.Select(e => e.UserId).Distinct().ToListAsync(ct);
        var weeklyEnrolled = enrolled.ToHashSet(StringComparer.Ordinal);

        var claims = db.FreeSampleClaims.AsNoTracking();
        var sampled = filtered
            ? await claims.Where(c => scope.Contains(c.UserId)).Select(c => c.UserId).Distinct().ToListAsync(ct)
            : await claims.Select(c => c.UserId).Distinct().ToListAsync(ct);
        var sampleUsers = sampled.ToHashSet(StringComparer.Ordinal);

        foreach (var user in userRows)
        {
            var hasCodes = active.ContainsKey(user.Id) || past.ContainsKey(user.Id);
            result[user.Id] = new FreeTrialFacts(
                user.Id, user.CreatedAt, user.Email ?? string.Empty,
                active.TryGetValue(user.Id, out var a) ? a : (IReadOnlyCollection<string>)[],
                past.TryGetValue(user.Id, out var p) ? p : (IReadOnlyCollection<string>)[],
                paid.Contains(user.Id) && !hasCodes,
                weeklyUsed.Contains(user.Id), weeklyEnrolled.Contains(user.Id), sampleUsers.Contains(user.Id));
        }

        return result;
    }
}

/// <summary>The eligibility counts shown before a policy is saved or a bulk action is applied. Counts of learners only; no names.</summary>
public sealed record FreeTrialPreviewCounts(
    int TotalLearners,
    int AlreadyGranted,
    int Eligible,
    int EligibleExisting,
    int EligibleNew,
    int EligibleUnverifiedEmail,
    int Excluded,
    int DeniedByOverride,
    int AllowedByOverride,
    int DeniedByProtection,
    int LivePaid,
    int PastPaidOnly,
    int NeverPaid,
    int WeeklyUsed,
    int WeeklyEnrolledNeverUsed,
    int SampleOnly,
    IReadOnlyDictionary<string, int> ReasonCounts);

internal static class FreeTrialPreviewer
{
    /// <summary>Evaluates every learner account under <paramref name="policy"/> exactly as a real claim would, without writing anything.</summary>
    internal static async Task<FreeTrialPreviewCounts> CountAsync(LearnerDbContext db, FreeTrialPolicy policy, DateTimeOffset now, CancellationToken ct)
    {
        var facts = await FreeTrialFactsLoader.LoadAsync(db, now, null, ct);
        var boundary = FreeTrialPolicyRules.NewAccountsBoundary(policy, FreeTrialPolicyStore.ActivatedAt());

        var accounts = await db.FreeTrialAccounts.AsNoTracking()
            .Select(a => new { a.UserId, a.Status, a.Allocated, a.ReasonCodes }).ToListAsync(ct);
        var accountOf = accounts.ToDictionary(a => a.UserId, StringComparer.Ordinal);

        var overrides = await db.FreeTrialOverrides.AsNoTracking().Select(o => new { o.EmailKey, o.UserId, o.Action }).ToListAsync(ct);
        var overrideByEmail = overrides.ToDictionary(o => o.EmailKey, o => o.Action, StringComparer.Ordinal);
        var overrideByUser = overrides.Where(o => o.UserId != null).GroupBy(o => o.UserId!).ToDictionary(g => g.Key, g => g.Any(o => o.Action == FreeTrialOverride.Deny) ? FreeTrialOverride.Deny : g.First().Action, StringComparer.Ordinal);

        var verified = (await (from u in db.Users.AsNoTracking()
                               join a in db.ApplicationUserAccounts.AsNoTracking() on u.AuthAccountId equals a.Id
                               where a.EmailVerifiedAt != null
                               select u.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        int granted = 0, eligible = 0, eligibleExisting = 0, eligibleNew = 0, eligibleUnverified = 0, excluded = 0;
        int overrideDeny = 0, overrideAllow = 0, protectedDenied = 0;
        int livePaid = 0, pastPaidOnly = 0, neverPaid = 0, weeklyUsed = 0, weeklyNeverUsed = 0, sampleOnly = 0;
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var f in facts.Values)
        {
            var hasActive = f.ActivePaidCodes.Count > 0;
            var hasPast = f.PastPaidCodes.Count > 0 || f.UnattributedPayment;
            if (hasActive) livePaid++;
            else if (hasPast) pastPaidOnly++;
            else neverPaid++;
            if (f.WeeklyUsed) weeklyUsed++;
            else if (f.WeeklyEnrolled) weeklyNeverUsed++;
            if (f.SampleUser && !f.WeeklyUsed && !hasActive && !hasPast) sampleOnly++;

            accountOf.TryGetValue(f.UserId, out var account);
            if (account is { Allocated: > 0 }) { granted++; continue; }
            // A refusal that is not about the commercial or date rules (a confirmed device match, the same mailbox, a linked account) is a protection.
            if (account is { Status: FreeTrialStatuses.Denied } && account.ReasonCodes?.Contains(FreeTrialReasons.OverrideDeny, StringComparison.Ordinal) != true) { protectedDenied++; continue; }

            var key = FreeTrialPolicyStore.EmailKey(f.Email);
            var action = overrideByUser.TryGetValue(f.UserId, out var byUser) ? byUser : overrideByEmail.GetValueOrDefault(key);
            if (action == FreeTrialOverride.Deny) { overrideDeny++; continue; }

            var isNew = boundary is { } b && f.RegisteredAt >= b;
            FreeTrialEligibility verdict;
            if (action == FreeTrialOverride.Allow)
            {
                overrideAllow++;
                verdict = new FreeTrialEligibility(true, []);
            }
            else
            {
                verdict = FreeTrialPolicyRules.Evaluate(policy, f, now, boundary);
            }

            if (verdict.Eligible)
            {
                eligible++;
                if (isNew) eligibleNew++; else eligibleExisting++;
                if (!verified.Contains(f.UserId)) eligibleUnverified++;
            }
            else
            {
                excluded++;
                foreach (var reason in verdict.Reasons) reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
            }
        }

        return new FreeTrialPreviewCounts(
            facts.Count, granted, eligible, eligibleExisting, eligibleNew, eligibleUnverified, excluded, overrideDeny, overrideAllow, protectedDenied,
            livePaid, pastPaidOnly, neverPaid, weeklyUsed, weeklyNeverUsed, sampleOnly, reasons);
    }
}
