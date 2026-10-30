namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// Which packages include Sami (the AI Learning Companion) by what they ARE, not by whether
/// somebody remembered to list a module on them.
///
/// <para>
/// Source: the owner's <b>FINAL SAMI COMMERCIAL + ACCESS DECISIONS</b> (11 Oct 2026), which
/// supersedes the earlier "FINAL SAMI CHATBOT ACCESS RULE" and the §10.1 table of the v1.1
/// handover specification wherever they differ. Sami is included with:
/// </para>
/// <list type="bullet">
///   <item><b>Full Courses</b> — Medicine, Pharmacy, Physiotherapy, Allied Health, Nursing — and every
///   bundle that contains one (Full Course + TutorBook, Nursing + Assessment, Nursing Premium
///   Bundle). Categories <c>full_course</c>, <c>full_course_bundle</c>.</item>
///   <item><b>Full Crash Courses</b> — the Full Crash Course and its "+ N Writing Assessments"
///   variants, including any equivalent variant configured later. Categories
///   <c>crash_course</c>, <c>crash_course_bundle</c>.</item>
///   <item><b>The two special packages</b> — Mega Special and Double Special — which the owner
///   named explicitly even though they contain no Full Course. Categories <c>combo_mega</c>,
///   <c>combo_double</c>.</item>
/// </list>
///
/// <para>
/// Everything else is <b>excluded by default</b>: the Writing Crash Course and its letter bundles,
/// Speaking-only courses and private Speaking sessions, Writing / assessment-only packages, Tutor Book
/// standalone, Listening Recalls, Reading-only and Listening-only packages, Basic English standalone,
/// Recalls-only products, mini packages and any other specialised or single-subtest product. A
/// package that is unclear gets no automatic Sami until the owner approves it. An operator can still
/// grant any plan from the admin screen (per-plan override) or any learner (per-user enable).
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
        // Named by the owner even though neither contains a Full Course.
        "combo_mega",
        "combo_double",
    };

    // Same fallback CourseFamilyPolicy uses when a plan has no category: plan codes, never names.
    // "writing-crash" / "speaking-crash" deliberately do not start with either prefix.
    private static readonly string[] EligibleCodePrefixes =
    [
        "full-",
        "crash-",
        "mega-special",
        "double-special",
    ];

    /// <summary>
    /// The owner's Sami price increase in GBP for a plan (11 Oct 2026): +5 for Full / core / Full
    /// Crash Course packages, +3 for the Mega and Double Special packages, 0 for everything else.
    /// A package that does not include Sami never has an increase.
    /// </summary>
    public static decimal PriceUpliftGbp(string? productCategory, string? planCode)
    {
        if (!IsEligible(productCategory, planCode)) return 0m;
        var category = productCategory?.Trim() ?? string.Empty;
        var code = (planCode ?? string.Empty).Trim();
        var special = category.Length > 0
            ? category.Equals("combo_mega", StringComparison.OrdinalIgnoreCase)
              || category.Equals("combo_double", StringComparison.OrdinalIgnoreCase)
            : code.StartsWith("mega-special", StringComparison.OrdinalIgnoreCase)
              || code.StartsWith("double-special", StringComparison.OrdinalIgnoreCase);
        return special ? 3m : 5m;
    }

    /// <summary>
    /// True when a plan with this category / code includes Sami. The plan code is only consulted
    /// when the category is blank, so a category set to something else is never overridden by
    /// a coincidental code prefix.
    /// </summary>
    public static bool IsEligible(string? productCategory, string? planCode)
    {
        // Final Master (owner 30 Oct 2026): SAMI is included in the Classic Full Courses, the Full OET Course (140), the Complete OET
        // Bundle (165), Ultimate, all three Full Crash tiers, both Nursing Full Courses and the Mega / Double special packages, so
        // the new bundle plan codes follow the same category / code-prefix rule as every other Full / Crash plan. A per-plan "off"
        // override still wins in CompanionAccessResolver.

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
