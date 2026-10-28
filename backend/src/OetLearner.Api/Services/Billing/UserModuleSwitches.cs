using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// The per-user module switches (Recalls, Materials Library, Videos, Mocks) are EXCEPTIONS to what a learner's
/// package grants, never part of normal provisioning. This is the one place that says what the package grants and
/// which switches are exceptions, so the admin editor, the fulfilment paths and the existing-buyer audit agree.
///
/// <para>A stored "off" switch beats the package (<see cref="EffectiveEntitlementSnapshot.IsModuleEnabled"/>), so a
/// stale one silently leaves a paid learner with empty libraries until an admin ticks the box. Two things used to
/// create them: the access editor and the Quick Grant presets always saved all four switches (an unchecked box that
/// only meant "no override" became a stored "off"), and nothing cleared an old one when a package was later bought
/// and fulfilled.</para>
/// </summary>
public static class UserModuleSwitches
{
    /// <summary>The audit action written when stale "off" switches are cleared at fulfilment or by the reconcile tool.</summary>
    public const string ClearedAuditAction = "access.stale_module_denials_cleared";

    /// <summary>
    /// The modules a package list grants before any per-user switch. A plan that never configured a module list is a
    /// legacy plan: it grants Materials and Videos (the fail-open rule of <c>IsModuleEnabled</c>), never Recalls or Mocks.
    /// </summary>
    public static IReadOnlySet<string> GrantedBy(IEnumerable<string?> dashboardModulesJson)
    {
        var granted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var any = false;
        foreach (var json in dashboardModulesJson)
        {
            any = true;
            foreach (var module in EffectiveEntitlementResolver.ParseDashboardModules(json ?? string.Empty))
            {
                granted.Add(module);
            }
        }

        if (any && granted.Count == 0)
        {
            granted.Add(ModuleKeys.MaterialsLibrary);
            granted.Add(ModuleKeys.VideoLibrary);
        }

        return granted;
    }

    /// <summary>
    /// Removes the learner's stored "off" switches for modules the package just activated grants, and writes one audit
    /// event naming them. Called inside the activation's own transaction, before its save, by every path that makes a
    /// purchase usable (automatic activation, proof approval, Mark Fulfilled): one fulfilment action grants the whole
    /// package. Switches that grant MORE than the package (stored "on") and every switch for a module the package does
    /// not grant are left alone. Idempotent.
    /// </summary>
    public static async Task<int> ClearStaleDenialsAsync(
        LearnerDbContext db,
        string userId,
        string? purchasedDashboardModulesJson,
        string reason,
        string? actorId,
        string? actorName,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return 0;
        }

        var granted = GrantedBy([purchasedDashboardModulesJson]);
        var denials = await db.UserModuleOverrides
            .Where(o => o.UserId == userId && !o.Enabled)
            .ToListAsync(ct);
        var stale = denials
            .Where(o => granted.Contains(o.ModuleKey) && db.Entry(o).State != EntityState.Deleted)
            .ToList();
        if (stale.Count == 0)
        {
            return 0;
        }

        db.UserModuleOverrides.RemoveRange(stale);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = actorId ?? "system",
            ActorName = actorName ?? "System",
            Action = ClearedAuditAction,
            ResourceType = "User",
            ResourceId = userId,
            Details = $"{reason}: removed the per-user 'off' switch for {string.Join(", ", stale.Select(o => o.ModuleKey).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))}; the purchased package grants them.",
        });
        return stale.Count;
    }
}
