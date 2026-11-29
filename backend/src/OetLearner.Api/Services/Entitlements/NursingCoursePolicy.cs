using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// The two versions of the Nursing course (owner brief "New Nursing Course - G9", docs/NURSING-COURSE-G9-2026-11-29.md).
///
/// <para>G8 is the current course. G9 is the admin-assigned batch: the shared Listening and Reading videos, every
/// existing Nursing course material, the Basic English Course and Recalls, but its OWN Writing and Speaking videos
/// (<see cref="VideoVisibilityScopes.FullNursingG9"/>) and materials folder.</para>
///
/// <para>A learner is on G9 when they hold the <see cref="G9PlanCode"/> package, or any package that opens the Nursing
/// library and was bought after an admin made G9 the default (<see cref="Subscription.CourseVersion"/>). Nobody is
/// ever moved: the version is written once, when a subscription is first bought or granted.</para>
/// </summary>
public static class NursingCoursePolicy
{
    public const string G9PlanCode = "full-nursing-g9";
    public const string G8 = "g8";
    public const string G9 = "g9";

    /// <summary>What the G9 package itself includes beside its own audiences: every G8 Nursing course material and
    /// rule, and the Basic English Course.</summary>
    public static readonly IReadOnlyList<string> G9IncludedPlanCodes = ["full-nursing", "basic-english"];

    public static bool IsG9PlanCode(string? planCodeOrId)
    {
        var value = planCodeOrId?.Trim() ?? string.Empty;
        if (value.StartsWith("plan_", StringComparison.OrdinalIgnoreCase)) value = value[5..];
        return string.Equals(value, G9PlanCode, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Swaps the G8 Nursing video scope for the G9 one when the package, or its purchase, is G9.</summary>
    public static string ApplyVersion(string scope, string? planCode, string? courseVersion)
        => scope == VideoVisibilityScopes.FullNursing
            && (IsG9PlanCode(planCode) || string.Equals(courseVersion, G9, StringComparison.OrdinalIgnoreCase))
                ? VideoVisibilityScopes.FullNursingG9
                : scope;

    /// <summary>The version a purchase made now receives (admin switch, G8 until the owner approves G9).</summary>
    public static string VersionForNewPurchase()
        => string.Equals(Tunables.NursingDefaultCourseVersion.Value, G9, StringComparison.OrdinalIgnoreCase) ? G9 : G8;
}

/// <summary>
/// Writes <see cref="Subscription.CourseVersion"/> once, at the moment a package is bought or granted: a row created
/// outside Draft, or a Draft leaving Draft (payment). It sits under SaveChanges so no checkout, approval or admin
/// path can forget it. A row that already has a version, or that existed before this column, is never touched.
/// </summary>
public sealed class NursingCourseVersionInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Stamp(DbContext? context)
    {
        if (context is null) return;

        foreach (var entry in context.ChangeTracker.Entries<Subscription>())
        {
            var bought = entry.Entity.Status != SubscriptionStatus.Draft
                && (entry.State == EntityState.Added
                    || (entry.State == EntityState.Modified
                        && entry.Property(s => s.Status).OriginalValue == SubscriptionStatus.Draft));
            if (!bought) continue;
            // The G9 package stamps G9, so a later change of plan keeps the batch the candidate is studying.
            entry.Entity.CourseVersion ??= NursingCoursePolicy.IsG9PlanCode(entry.Entity.PlanId)
                ? NursingCoursePolicy.G9
                : NursingCoursePolicy.VersionForNewPurchase();
        }
    }
}
