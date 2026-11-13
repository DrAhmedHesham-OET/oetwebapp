using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// When a verified plan purchase may END a package the learner already holds. Owner brief 13 Nov 2026 ("Unrestricted cart"):
/// "allocate and activate every purchased entitlement without overwriting existing access" - an independent package (Writing
/// Crash, Speaking, Listening Recalls, a second course ...) never cancels another. Only a genuine pay-the-difference upgrade
/// replaces the lower tier it upgrades: a higher tier of the same Full / Crash family and category, or the Full bundle that
/// upgrades a Classic course (<see cref="CourseBundlePolicy"/>). One rule for the three places that used to cancel everything
/// (checkout completion, manual approval, Mark as Fulfilled).
/// </summary>
public static class PlanReplacement
{
    public static bool Replaces(string? newPlanCodeOrId, string? heldPlanCodeOrId)
    {
        if (string.IsNullOrWhiteSpace(newPlanCodeOrId) || string.IsNullOrWhiteSpace(heldPlanCodeOrId))
        {
            return false;
        }

        if (CourseBundlePolicy.IsUpgrade(heldPlanCodeOrId, newPlanCodeOrId))
        {
            return true;
        }

        var classicFrom = CourseBundlePolicy.ClassicUpgradeSourceCode(newPlanCodeOrId);
        var held = heldPlanCodeOrId.Trim();
        if (held.StartsWith("plan_", StringComparison.OrdinalIgnoreCase)) held = held[5..];
        return classicFrom is not null && string.Equals(classicFrom, held, StringComparison.OrdinalIgnoreCase);
    }
}
