namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// Which packages include Sami (the AI Learning Companion) by what they ARE, not by whether
/// somebody remembered to list a module on them.
///
/// <para>
/// Source: the owner's <b>FINAL SAMI CHATBOT ACCESS RULE</b> (11 Oct 2026), which supersedes the
/// §10.1 table of the v1.1 handover specification wherever the two differ. Sami is a benefit of
/// the <b>Full Course / Full OET Crash Course ecosystem</b> and of every bundle that contains one:
/// </para>
/// <list type="bullet">
///   <item><b>Full Courses</b> — Medicine, Pharmacy, Physiotherapy, Allied Health, Nursing — and every
///   bundle that contains one (Full Course + TutorBook, Nursing + Assessment, Nursing Premium
///   Bundle). Categories <c>full_course</c>, <c>full_course_bundle</c>.</item>
///   <item><b>Full Crash Courses</b> — the Full Crash Course and its "+ N Writing Assessments"
///   variants, including any equivalent variant configured later. Categories
///   <c>crash_course</c>, <c>crash_course_bundle</c>.</item>
/// </list>
///
/// <para>
/// Everything else is <b>excluded by default</b>, named by the owner: the Writing Crash Course and
/// its letter bundles, Speaking-only courses and private Speaking sessions, Writing / assessment
/// packages, Tutor Book standalone, Listening Recalls, Reading-only and Listening-only packages,
/// Basic English standalone, Recalls-only products, mini packages and any other specialised or
/// single-subtest product. The Double Special and Mega Special combos contain no Full Course, so
/// they are excluded too until the owner approves them. Rule 6 of the same message: a package
/// that is unclear gets no automatic Sami. An operator can still grant any plan from the admin
/// screen (per-plan override) or any learner (per-user enable).
/// </para>
///
/// <para>
/// It only ever ADDS a grant. A per-plan "off" override and a per-user disable still win in
/// <see cref="Companion.CompanionAccessResolver"/>, and disabling Sami never touches course access.
/// The frontend mirrors this table in <c>lib/companion-package-policy.ts</c>; change both together.
/// </para>
/// </summary>
public static class CompanionPackagePolicy
{
    // Catalog ProductCategory values (Data/Seeds/oet-2026-catalog.json) that carry Sami.
    private static readonly HashSet<string> EligibleCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "full_course",
        "full_course_bundle",
        "crash_course",
        "crash_course_bundle",
    };

    // Same fallback CourseFamilyPolicy uses when a plan has no category: plan codes, never names.
    // "writing-crash" / "speaking-crash" deliberately do not start with either prefix.
    private static readonly string[] EligibleCodePrefixes =
    [
        "full-",
        "crash-",
    ];

    /// <summary>
    /// True when a plan with this category / code includes Sami. The plan code is only consulted
    /// when the category is blank, so a category set to something else is never overridden by
    /// a coincidental code prefix.
    /// </summary>
    public static bool IsEligible(string? productCategory, string? planCode)
    {
        var category = productCategory?.Trim() ?? string.Empty;
        if (category.Length > 0) return EligibleCategories.Contains(category);

        var code = (planCode ?? string.Empty).Trim();
        foreach (var prefix in EligibleCodePrefixes)
        {
            if (code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
