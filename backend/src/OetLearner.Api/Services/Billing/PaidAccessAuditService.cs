using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

public sealed record PaidAccessIssue(string Code, string Detail, bool Repairable, string? ModuleKey = null);

public sealed record PaidAccessAuditItem(
    string SubscriptionId,
    string UserId,
    string LearnerEmail,
    string PlanCode,
    string FulfilmentStatus,
    string PaymentEvidence,
    DateTimeOffset ActivatedAt,
    IReadOnlyList<PaidAccessIssue> Issues);

public sealed record PaidAccessAuditResponse(
    DateTimeOffset GeneratedAt,
    int VerifiedPaidActive,
    int AdminGrantedActive,
    int Affected,
    int Repairable,
    IReadOnlyList<PaidAccessAuditItem> Items);

public sealed record PaidAccessReconcileResponse(
    DateTimeOffset RanAt,
    int LearnersRepaired,
    int SwitchesCleared,
    int LeftForReview,
    IReadOnlyList<string> RepairedUserIds);

/// <summary>
/// Existing-buyer audit for the one-fulfilment-grants-the-whole-package rule. READ-ONLY by itself: it lists, for every
/// ACTIVE package with verified payment evidence (a completed gateway payment or an approved/paid proof) that was
/// fulfilled or auto-activated, what keeps the learner from the package's content. Admin-granted packages (no payment
/// evidence) are only counted: an admin may have restricted them on purpose.
///
/// <para>The reconcile step repairs only what is provably a leftover: a per-user "off" switch for a module the package
/// grants that was written BEFORE the package became usable (it cannot have been a deliberate restriction of this
/// purchase). A switch written afterwards is reported for a person to decide. Audited, idempotent, no AI call.</para>
/// </summary>
public sealed class PaidAccessAuditService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlements,
    TimeProvider timeProvider)
{
    public const string Reconciled = "access.reconciled_paid_package";

    public async Task<PaidAccessAuditResponse> AuditAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var (items, verifiedPaid, adminGranted) = await BuildAsync(now, ct);
        return new PaidAccessAuditResponse(
            now,
            verifiedPaid,
            adminGranted,
            items.Count,
            items.Count(i => i.Issues.Any(issue => issue.Repairable)),
            items);
    }

    public async Task<PaidAccessReconcileResponse> ReconcileAsync(
        string adminId,
        string adminName,
        IReadOnlyCollection<string>? onlyUserIds,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var (items, _, _) = await BuildAsync(now, ct);
        var only = onlyUserIds is { Count: > 0 }
            ? new HashSet<string>(onlyUserIds, StringComparer.Ordinal)
            : null;

        var repaired = new List<string>();
        var cleared = 0;
        var leftForReview = 0;
        foreach (var item in items.Where(i => only is null || only.Contains(i.UserId)))
        {
            var repairable = item.Issues.Where(i => i.Repairable && i.Code == "module_switched_off").ToList();
            leftForReview += item.Issues.Count(i => !i.Repairable);
            if (repairable.Count == 0)
            {
                continue;
            }

            var keys = repairable.Select(i => i.ModuleKey ?? string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rows = await db.UserModuleOverrides
                .Where(o => o.UserId == item.UserId && !o.Enabled && o.UpdatedAt <= item.ActivatedAt)
                .ToListAsync(ct);
            var stale = rows.Where(o => keys.Contains(o.ModuleKey)).ToList();
            if (stale.Count == 0)
            {
                continue;
            }

            db.UserModuleOverrides.RemoveRange(stale);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = adminId,
                ActorName = adminName,
                Action = Reconciled,
                ResourceType = "Subscription",
                ResourceId = item.SubscriptionId,
                Details = $"Paid {item.PlanCode} package: removed the per-user 'off' switch for {string.Join(", ", stale.Select(o => o.ModuleKey).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))} (written before the package became usable). Learner {item.UserId}.",
            });
            cleared += stale.Count;
            repaired.Add(item.UserId);
        }

        if (cleared > 0)
        {
            await db.SaveChangesAsync(ct);
            foreach (var userId in repaired)
            {
                entitlements.Invalidate(userId);
            }
        }

        return new PaidAccessReconcileResponse(now, repaired.Count, cleared, leftForReview, repaired);
    }

    private async Task<(List<PaidAccessAuditItem> Items, int VerifiedPaid, int AdminGranted)> BuildAsync(
        DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.Subscriptions.AsNoTracking()
            .Where(s => s.Status == SubscriptionStatus.Active
                && s.StartedAt <= now
                && (s.ExpiresAt == null || s.ExpiresAt > now)
                && s.PlanId != Subscription.StandaloneAddonPlanId
                && (s.FulfilmentStatus == FulfilmentStatuses.Fulfilled || s.FulfilmentStatus == FulfilmentStatuses.Auto))
            .ToListAsync(ct);
        if (active.Count == 0)
        {
            return (new List<PaidAccessAuditItem>(), 0, 0);
        }

        var subscriptionIds = active.Select(s => s.Id).ToList();
        var gatewayPaid = await (
            from quote in db.BillingQuotes.AsNoTracking()
            join payment in db.PaymentTransactions.AsNoTracking() on quote.Id equals payment.QuoteId
            where quote.SubscriptionId != null && subscriptionIds.Contains(quote.SubscriptionId) && payment.Status == "completed"
            select new { SubscriptionId = quote.SubscriptionId!, At = payment.UpdatedAt }).ToListAsync(ct);
        var proofPaid = await db.ManualPaymentRequests.AsNoTracking()
            .Where(p => p.AccessGrantedSubscriptionId != null
                && subscriptionIds.Contains(p.AccessGrantedSubscriptionId)
                && (p.Status == "paid" || p.Status == "approved"))
            .Select(p => new { SubscriptionId = p.AccessGrantedSubscriptionId!, At = p.ReviewedAt ?? p.UpdatedAt })
            .ToListAsync(ct);

        var evidence = new Dictionary<string, (string Source, DateTimeOffset At)>(StringComparer.Ordinal);
        foreach (var row in gatewayPaid)
        {
            Merge(evidence, row.SubscriptionId, "gateway", row.At);
        }
        foreach (var row in proofPaid)
        {
            Merge(evidence, row.SubscriptionId, "proof", row.At);
        }

        var paid = active.Where(s => evidence.ContainsKey(s.Id)).ToList();
        var adminGranted = active.Count - paid.Count;
        if (paid.Count == 0)
        {
            return (new List<PaidAccessAuditItem>(), 0, adminGranted);
        }

        var planKeys = paid.Select(s => s.PlanId).Distinct().ToList();
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => planKeys.Contains(p.Code) || planKeys.Contains(p.Id))
            .ToListAsync(ct);
        var planMap = new Dictionary<string, BillingPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in plans)
        {
            planMap.TryAdd(plan.Code, plan);
            planMap.TryAdd(plan.Id, plan);
        }

        var versionIds = paid.Select(s => s.PlanVersionId).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct().ToList();
        var existingVersionIds = versionIds.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.BillingPlanVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).Select(v => v.Id).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

        var userIds = paid.Select(s => s.UserId).Distinct().ToList();
        var denials = (await db.UserModuleOverrides.AsNoTracking()
                .Where(o => !o.Enabled && userIds.Contains(o.UserId))
                .ToListAsync(ct))
            .GroupBy(o => o.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var items = new List<PaidAccessAuditItem>();
        foreach (var sub in paid)
        {
            var issues = new List<PaidAccessIssue>();
            var plan = planMap.GetValueOrDefault(sub.PlanId);
            var (source, evidenceAt) = evidence[sub.Id];
            var activatedAt = sub.StartedAt > evidenceAt ? sub.StartedAt : evidenceAt;

            if (plan is null)
            {
                issues.Add(new PaidAccessIssue("plan_missing", "The purchased plan no longer exists, so the learner resolves to the free tier.", false));
            }
            else if (!string.IsNullOrWhiteSpace(sub.PlanVersionId) && !existingVersionIds.Contains(sub.PlanVersionId))
            {
                issues.Add(new PaidAccessIssue("plan_version_missing", "The purchased plan version is missing, so the learner resolves to the free tier.", false));
            }
            else if (!ManualDeliveryPolicy.IsExternalOnly(plan) && denials.TryGetValue(sub.UserId, out var userDenials))
            {
                var granted = UserModuleSwitches.GrantedBy([plan.DashboardModulesJson]);
                foreach (var denial in userDenials.Where(d => granted.Contains(d.ModuleKey)).OrderBy(d => d.ModuleKey, StringComparer.OrdinalIgnoreCase))
                {
                    var beforeActivation = denial.UpdatedAt <= activatedAt;
                    issues.Add(new PaidAccessIssue(
                        "module_switched_off",
                        beforeActivation
                            ? $"{denial.ModuleKey}: a per-user 'off' switch written before this package became usable hides it."
                            : $"{denial.ModuleKey}: a per-user 'off' switch written after this package became usable hides it (review: it may be deliberate).",
                        beforeActivation,
                        denial.ModuleKey));
                }
            }

            if (issues.Count > 0)
            {
                items.Add(new PaidAccessAuditItem(
                    sub.Id, sub.UserId, string.Empty, sub.PlanId, sub.FulfilmentStatus, source, activatedAt, issues));
            }
        }

        // Masked address only: the audit is read on a screen that may be shared.
        var flaggedUserIds = items.Select(i => i.UserId).Distinct().ToList();
        var emails = await db.Users.AsNoTracking()
            .Where(u => flaggedUserIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToDictionaryAsync(u => u.Id, u => u.Email, StringComparer.Ordinal, ct);
        var masked = items
            .Select(i => i with { LearnerEmail = MaskEmail(emails.GetValueOrDefault(i.UserId)) })
            .OrderBy(i => i.ActivatedAt)
            .ToList();
        return (masked, paid.Count, adminGranted);
    }

    private static void Merge(
        Dictionary<string, (string Source, DateTimeOffset At)> evidence,
        string subscriptionId,
        string source,
        DateTimeOffset at)
    {
        if (!evidence.TryGetValue(subscriptionId, out var existing) || at > existing.At)
        {
            evidence[subscriptionId] = (source, at);
        }
    }

    internal static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return string.Empty;
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
