namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// The approved add-on eligibility matrix (owner handover, 2 Nov 2026, Part B), as one pure rule that the quote, the
/// checkout, the catalogue, the entitlement snapshot, the admin matrix and the self-check all share.
///
/// <para>A qualifying enrolment is decided by the purchased package FAMILY, read from the plan code, never from the price paid,
/// the profession, or whether the base package already bundles the same service. Families the matrix governs:
/// <list type="bullet">
/// <item>Ultimate OET Course (<c>ultimate-*</c>, every profession)</item>
/// <item>Full Course in every tier and profession (<c>full-*</c>: Classic, Nursing, Nursing Premium, +Practice, +TutorBook)</item>
/// <item>Full Crash in every tier (<c>crash-essential</c>, <c>crash-letters</c>, <c>crash-complete</c> and the retired <c>crash-course</c>, <c>crash-3letters</c>, <c>crash-5letters</c>)</item>
/// <item>Double Special and Mega Special</item>
/// <item>Writing Crash, with or without assessments (<c>writing-crash*</c>)</item>
/// </list>
/// Human-tutor Writing assessments (3/5/7/10) and the enrolled-student Tutor Book add-on (price set in Admin) are open to all of them; private
/// human-tutor Speaking (1 or 2 sessions) is open to all of them except Writing Crash.</para>
///
/// <para>A plan outside these families (a standalone skill package, a custom admin-created plan) returns <c>null</c>: the stored
/// per-plan flag decides, exactly as before, so an unrelated package is never silently granted or restricted.</para>
/// </summary>
public static class AddonEligibilityPolicy
{
    public const string WritingFlag = "writing_addons";
    public const string SpeakingFlag = "speaking_addons";
    public const string TutorBookFlag = "tutor_book_discount";

    public const string FamilyUltimate = "ultimate";
    public const string FamilyFull = "full";
    public const string FamilyFullCrash = "full_crash";
    public const string FamilyCombo = "combo";
    public const string FamilyWritingCrash = "writing_crash";

    /// <summary>The three add-on eligibility flags, in the order the matrix report prints them.</summary>
    public static readonly string[] Flags = [WritingFlag, SpeakingFlag, TutorBookFlag];

    private static string Normalize(string? planCodeOrId)
    {
        var value = (planCodeOrId ?? string.Empty).Trim().ToLowerInvariant();
        return value.StartsWith("plan_", StringComparison.Ordinal) ? value[5..] : value;
    }

    /// <summary>The matrix family a plan code belongs to, or null when the matrix does not govern it.</summary>
    public static string? GovernedFamily(string? planCodeOrId)
    {
        var code = Normalize(planCodeOrId);
        if (code.Length == 0) return null;
        if (UltimateCoursePolicy.IsUltimatePlanCode(code)) return FamilyUltimate;
        if (code.StartsWith("full-", StringComparison.Ordinal)) return FamilyFull;
        if (CourseBundlePolicy.IsFullCrashSku(code)) return FamilyFullCrash;
        if (code is "double-special" or "mega-special") return FamilyCombo;
        if (code.StartsWith("writing-crash", StringComparison.Ordinal)) return FamilyWritingCrash;
        return null;
    }

    /// <summary>
    /// True or false when the approved matrix decides whether <paramref name="planCodeOrId"/> unlocks the add-on family named
    /// by <paramref name="flag"/>; null when the plan or the flag is outside the matrix (the stored flag then decides).
    /// </summary>
    public static bool? Decide(string? planCodeOrId, string? flag)
    {
        var family = GovernedFamily(planCodeOrId);
        if (family is null) return null;
        return (flag ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            WritingFlag => true,
            SpeakingFlag => family != FamilyWritingCrash,
            TutorBookFlag => true,
            _ => null,
        };
    }

    /// <summary>
    /// The one eligibility test every caller uses: the approved matrix when it governs the plan, otherwise the stored per-plan
    /// flag (and, for the Tutor Book, the guidance-list allow-list that predates the matrix).
    /// </summary>
    public static bool Qualifies(
        string? planCodeOrId,
        string? flag,
        bool writingFlag,
        bool speakingFlag,
        bool tutorBookFlag,
        Func<string?, bool> isLegacyTutorBookParent)
    {
        var decided = Decide(planCodeOrId, flag);
        if (decided.HasValue) return decided.Value;
        return (flag ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            WritingFlag => writingFlag,
            SpeakingFlag => speakingFlag,
            TutorBookFlag => tutorBookFlag && isLegacyTutorBookParent(planCodeOrId),
            _ => false,
        };
    }
}
