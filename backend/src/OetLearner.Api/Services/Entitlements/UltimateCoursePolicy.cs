namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// The Ultimate OET Course (owner developer brief, 15 Oct 2026, Appendix A adds Pharmacy): one flagship package
/// in five profession SKUs (<c>ultimate-medicine</c>, <c>ultimate-nursing</c>, <c>ultimate-pharmacy</c>,
/// <c>ultimate-physiotherapy</c>, <c>ultimate-allied-health</c>), GBP 220 once, 12 calendar months.
///
/// <para>
/// It is a normal <c>full_course</c> plan (Full Course content, profession scope, Sami by package, TutorBook,
/// 5 personal Writing reviews (3 before the owner brief of 28 Oct 2026; existing subscribers keep theirs) and 1 private
/// Speaking session as finite subscription counters). What makes it
/// "Ultimate" is that Listening, Reading, Writing and Speaking practice carry NO credit deduction while the
/// subscription is live. That is decided here, from the plan code of an active subscription, so there is no
/// concealed numeric quota and nothing to top up: the same unlimited answer feeds the debit, the check, the
/// dashboard card and the Writing priority lane.
/// </para>
///
/// <para>
/// Mirrored by <c>lib/catalog-website-packages.ts</c> (<c>isUltimatePackageCode</c>). Change both together.
/// </para>
/// </summary>
public static class UltimateCoursePolicy
{
    /// <summary>Every Ultimate plan code starts with this prefix; plan Ids are <c>plan_</c> + the code.</summary>
    public const string CodePrefix = "ultimate-";

    /// <summary>Calendar months of access from purchase (the 180-day automatic-access ceiling does not apply).</summary>
    public const int AccessMonths = 12;

    /// <summary>Access days stored on the plan row (informational; the expiry is AccessMonths calendar months).</summary>
    public const int AccessDays = 365;

    /// <summary>The five profession SKUs the brief and its Appendix A approve.</summary>
    public static readonly IReadOnlyList<string> PlanCodes =
    [
        "ultimate-medicine",
        "ultimate-nursing",
        "ultimate-physiotherapy",
        "ultimate-allied-health",
        // Appendix A (15 Oct 2026): Pharmacy joins the family; Full Pharmacy OET Course content.
        "ultimate-pharmacy",
    ];

    /// <summary>
    /// The existing Full Course plan code(s) an Ultimate plan includes in full (owner order 2026-10-16: each
    /// Ultimate grants complete access to its corresponding Full Course, all videos, sessions and materials).
    /// Physiotherapy and Modified Allied Health map to their own Full Course; both of those, like their
    /// Full Courses, read the shared Medicine video library by profession scope. Nursing and Medicine include every
    /// Full Course tier of that profession. Empty for anything that is not an Ultimate plan.
    /// </summary>
    public static IReadOnlyList<string> IncludedFullCourseCodes(string? planCodeOrId)
    {
        if (!IsUltimatePlanCode(planCodeOrId)) return [];
        var value = planCodeOrId!.Trim().ToLowerInvariant();
        if (value.StartsWith("plan_", StringComparison.Ordinal)) value = value[5..];
        return value switch
        {
            "ultimate-medicine" => ["full-condensed-medicine", "full-condensed-medicine-tbook"],
            "ultimate-nursing" => ["full-nursing", "full-nursing-assessment", "full-nursing-premium"],
            "ultimate-pharmacy" => ["full-pharmacy"],
            "ultimate-physiotherapy" => ["full-physiotherapy"],
            "ultimate-allied-health" => ["full-allied-health"],
            _ => [],
        };
    }

    /// <summary>
    /// Plan code of the existing standalone Basic English Course. Its programs, lessons, materials and videos are
    /// what every Ultimate plan hands over as a free gift (owner order 2026-10-21).
    /// </summary>
    public const string BasicEnglishPlanCode = "basic-english";

    /// <summary>Candidate-facing title of the Basic English gift line (mirrored by <c>lib/catalog-website-packages.ts</c>).</summary>
    public const string BasicEnglishGiftTitle = "Full Basic English Course — FREE GIFT";

    /// <summary>Candidate-facing explanation under the gift title (mirrored by <c>lib/catalog-website-packages.ts</c>).</summary>
    public const string BasicEnglishGiftDescription =
        "Build a strong foundation in English grammar, sentence structure, vocabulary and essential language skills before progressing through your OET preparation. Included for every candidate, regardless of their current English level.";

    /// <summary>
    /// Every plan code whose package rules, Materials audiences and content a live Ultimate subscription resolves:
    /// its profession's Full Course(s) plus the Basic English Course gift. Empty for anything that is not an Ultimate plan.
    /// </summary>
    public static IReadOnlyList<string> IncludedPlanCodes(string? planCodeOrId)
    {
        var fullCourses = IncludedFullCourseCodes(planCodeOrId);
        if (fullCourses.Count == 0) return [];
        return [.. fullCourses, BasicEnglishPlanCode];
    }

    /// <summary>
    /// The Basic English Course is a gift of every Ultimate plan, by plan code: it never depends on a stored bundle
    /// flag, a placement result or an English-level check, so it also reaches subscriptions created before the gift
    /// existed and ones pinned to an older plan version.
    /// </summary>
    /// <remarks>Final v4 brief (29 Oct 2026): Ultimate ONLY. The GBP 165 Complete OET Bundle (<c>full-tutorbook-*</c>) does not
    /// gift it; a subscription that already carries <c>BasicEnglishUnlocked</c> from the earlier addendum keeps that stored flag
    /// (flag-driven materials and video visibility), but plan-level module and course-content mapping no longer include it.</remarks>
    public static bool GrantsBasicEnglish(string? planCodeOrId)
        => IsUltimatePlanCode(planCodeOrId);

    /// <summary>
    /// Personal Writing Letter Assessments an Ultimate plan carries (owner brief 28 Oct 2026: 5, was 3). A floor by plan code,
    /// like the Basic English gift, so a purchase pinned to an older plan version still gets all five.
    /// </summary>
    public const int PersonalLetters = 5;

    /// <summary>True for an Ultimate plan code or its <c>plan_</c> row Id (case-insensitive, trimmed).</summary>
    public static bool IsUltimatePlanCode(string? planCodeOrId)
    {
        if (string.IsNullOrWhiteSpace(planCodeOrId)) return false;
        var value = planCodeOrId.Trim();
        if (value.StartsWith("plan_", StringComparison.OrdinalIgnoreCase)) value = value[5..];
        return value.StartsWith(CodePrefix, StringComparison.OrdinalIgnoreCase);
    }
}
