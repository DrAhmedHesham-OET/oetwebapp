namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// Which packages include Sami (the AI Learning Companion) by what they ARE, not by whether
/// somebody remembered to list a module on them.
///
/// <para>
/// Source: <c>SAMI Final Production Handover &amp; Acceptance Specification v1.1 FINAL</c>,
/// §10.1 "Final pricing decision". The chatbot is included with:
/// </para>
/// <list type="bullet">
///   <item><b>Full / core courses</b> — Full Medicine, Pharmacy, Physiotherapy, Allied Health,
///   Nursing; Nursing Premium Bundle; Full Nursing + Assessment; <b>Full Crash Course variants</b>.
///   Categories <c>full_course</c>, <c>full_course_bundle</c>, <c>crash_course</c>,
///   <c>crash_course_bundle</c>.</item>
///   <item><b>Specialised / lighter packages</b> — Writing Crash Course variants (3/5/7/10 letters),
///   <b>any Speaking Course</b>, <b>Mega Special Packages</b>. Categories <c>writing_crash</c>,
///   <c>writing_crash_bundle</c>, <c>speaking_crash</c>, <c>combo_mega</c>.</item>
/// </list>
///
/// <para>
/// Everything else is <b>excluded by default</b> ("Recalls-only or other non-mentioned mini
/// products ... no automatic inclusion unless separately approved"): Recalls, TutorBook, Basic
/// English, the standalone private Speaking sessions, the Double Special bundle, the <c>pkg_*</c>
/// AI packages, mock packs and add-ons. An operator can still grant any plan from the admin screen
/// (per-plan override) or any learner (per-user enable).
/// </para>
///
/// <para>
/// It only ever ADDS a grant. A per-plan "off" override and a per-user disable still win in
/// <see cref="Companion.CompanionAccessResolver"/>, and disabling Sami never touches course access.
/// </para>
/// </summary>
public static class CompanionPackagePolicy
{
    // Catalog ProductCategory values (Data/Seeds/oet-2026-catalog.json) the specification includes.
    private static readonly HashSet<string> EligibleCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Full / core courses
        "full_course",
        "full_course_bundle",
        "crash_course",
        "crash_course_bundle",
        // Specialised / lighter packages
        "writing_crash",
        "writing_crash_bundle",
        "speaking_crash",
        "combo_mega",
    };

    // Same fallback CourseFamilyPolicy uses when a plan has no category: plan codes, never names.
    private static readonly string[] EligibleCodePrefixes =
    [
        "full-",
        "crash-",
        "writing-crash",
        "speaking-crash",
        "mega-special",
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
