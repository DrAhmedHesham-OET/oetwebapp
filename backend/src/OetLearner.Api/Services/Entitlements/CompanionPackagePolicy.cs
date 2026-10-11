namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// Which packages include the AI Learning Companion (Sami) by what they ARE, not by
/// whether somebody remembered to list a module on them.
///
/// <para>
/// Owner directive (Sami candidate retest): every Full Course automatically provides
/// Sami; a learner never buys a separate Sami tier. Until now that held only for the
/// eight Full Course plans whose catalog entry literally listed the
/// <see cref="ModuleKeys.AiCompanion"/> module. A Full Course created or edited in the
/// admin without that entry — or a legacy plan with an empty module list, which the
/// module check deliberately never fails open for this module — silently denied Sami
/// to someone who had bought a Full Course.
/// </para>
///
/// <para>
/// This is the same notion of "Full Course" the rest of the platform uses for video
/// isolation (<see cref="CourseFamilyPolicy"/>), narrowed to the two categories that are
/// actually courses: the Double/Mega special bundles share that video family but are
/// not Full Courses. Crash courses and everything else are NOT included here — they stay
/// off unless the catalog manifest, a per-plan override or a per-user grant says so,
/// which keeps "owning a course is not unlimited AI" intact.
/// </para>
///
/// <para>
/// It only ever ADDS a grant. A per-plan override of "off" and a per-user disable still
/// win in <see cref="Companion.CompanionAccessResolver"/>.
/// </para>
/// </summary>
public static class CompanionPackagePolicy
{
    // Catalog ProductCategory values (Data/Seeds/oet-2026-catalog.json) that are Full Courses.
    private static readonly HashSet<string> FullCourseCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "full_course",
        "full_course_bundle",
    };

    /// <summary>
    /// True when a plan with this category / code is a Full Course. The plan code is only
    /// consulted when the category is blank (the same fallback <see cref="CourseFamilyPolicy"/>
    /// uses), so a category set to something else is never overridden by a "full-" code.
    /// </summary>
    public static bool IsEligible(string? productCategory, string? planCode)
    {
        var category = productCategory?.Trim() ?? string.Empty;
        if (category.Length > 0) return FullCourseCategories.Contains(category);

        var code = (planCode ?? string.Empty).Trim();
        return code.StartsWith("full-", StringComparison.OrdinalIgnoreCase);
    }
}
