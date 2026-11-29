using System.Linq.Expressions;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// The Full Course and Crash Course bundles (owner brief 28 Oct 2026, docs/FULL-CRASH-BUNDLES-2026-10-29.md): the
/// plan-code arithmetic every backend rule shares, so fulfilment, upgrade pricing, content access, TutorBook and Sami
/// cannot drift apart.
///
/// <para>
/// Upgrade chains (same family and course category; the price difference is charged in full):
/// Full 140 (<c>full-practice-*</c>, tier 1) to 165 (<c>full-tutorbook-*</c>, tier 2) to 220 (<c>ultimate-*</c>,
/// tier 3); Crash 75 (<c>crash-essential</c>) to 100 (<c>crash-letters</c>) to 125 (<c>crash-complete</c>). The Ultimate
/// plans are not new bundles (<see cref="UltimateCoursePolicy"/> owns them) but they sit at the top of the Full chain.
/// </para>
///
/// <para>
/// Pure and dependency-free. Plan <c>Id</c>s of the form <c>plan_</c> + code are accepted anywhere a code is.
/// </para>
/// </summary>
public static class CourseBundlePolicy
{
    public const string FamilyFull = "full";
    public const string FamilyCrash = "crash";

    private const string FullPracticePrefix = "full-practice-";
    private const string FullTutorBookPrefix = "full-tutorbook-";
    private const int UltimateTier = 3;

    private static readonly string[] CrashCodesByTier = ["crash-essential", "crash-letters", "crash-complete"];

    // Plan-code suffix -> course category (the allied umbrella is "allied-health" in a code, "other-allied-health" as a category).
    private static readonly IReadOnlyDictionary<string, string> CategoryBySuffix =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["medicine"] = CourseCategoryResolver.Medicine,
            ["nursing"] = CourseCategoryResolver.Nursing,
            ["pharmacy"] = CourseCategoryResolver.Pharmacy,
            ["physiotherapy"] = CourseCategoryResolver.Physiotherapy,
            ["allied-health"] = CourseCategoryResolver.OtherAlliedHealth,
        };

    // Final Master brief (30 Oct 2026): the Classic course a learner already holds is credited when they move up to the Full OET
    // Course + Website Practice (GBP 105 to 140) or Classic Nursing to the Nursing Premium Bundle (GBP 65 to 105). Not part of
    // the Full chain (Classic carries no website practice or balances), so it is a separate, explicit pairing.
    private static readonly IReadOnlyDictionary<string, string> ClassicUpgradeSources =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["full-practice-medicine"] = "full-condensed-medicine",
            ["full-practice-pharmacy"] = "full-pharmacy",
            ["full-practice-physiotherapy"] = "full-physiotherapy",
            ["full-practice-allied-health"] = "full-allied-health",
            ["full-nursing-premium"] = "full-nursing",
        };

    /// <summary>The Classic plan code whose holder pays only the difference to <paramref name="planCodeOrId"/>, or null when the plan is not a Classic upgrade target.</summary>
    public static string? ClassicUpgradeSourceCode(string? planCodeOrId)
        => ClassicUpgradeSources.TryGetValue(Normalize(planCodeOrId), out var source) ? source : null;

    /// <summary>Every (Classic code, upgrade target code) pair, for the catalogue's upgrade list.</summary>
    public static IEnumerable<(string FromCode, string ToCode)> ClassicUpgradePairs()
        => ClassicUpgradeSources.Select(pair => (pair.Value, pair.Key));

    private readonly record struct Position(string Family, int Tier, string? Category);

    private static string Normalize(string? planCodeOrId)
    {
        var value = (planCodeOrId ?? string.Empty).Trim().ToLowerInvariant();
        return value.StartsWith("plan_", StringComparison.Ordinal) ? value[5..] : value;
    }

    private static Position? Parse(string? planCodeOrId)
    {
        var code = Normalize(planCodeOrId);
        var crashIndex = Array.IndexOf(CrashCodesByTier, code);
        if (crashIndex >= 0) return new Position(FamilyCrash, crashIndex + 1, null);

        string prefix;
        int tier;
        if (code.StartsWith(FullPracticePrefix, StringComparison.Ordinal)) { prefix = FullPracticePrefix; tier = 1; }
        else if (code.StartsWith(FullTutorBookPrefix, StringComparison.Ordinal)) { prefix = FullTutorBookPrefix; tier = 2; }
        else if (code.StartsWith(UltimateCoursePolicy.CodePrefix, StringComparison.Ordinal)) { prefix = UltimateCoursePolicy.CodePrefix; tier = UltimateTier; }
        else return null;

        return CategoryBySuffix.TryGetValue(code[prefix.Length..], out var category)
            ? new Position(FamilyFull, tier, category)
            : null;
    }

    /// <summary>True for the six NEW bundle families (Full Course + Practice / + TutorBook per category, the three Crash
    /// tiers). Ultimate is deliberately not one: its practice is unlimited by plan code and carries no lots.</summary>
    public static bool IsBundlePlanCode(string? planCodeOrId)
        => Parse(planCodeOrId) is { } position && !(position.Family == FamilyFull && position.Tier == UltimateTier);

    /// <summary><see cref="FamilyFull"/> (Ultimate counts as Full tier 3), <see cref="FamilyCrash"/>, or null.</summary>
    public static string? Family(string? planCodeOrId) => Parse(planCodeOrId)?.Family;

    /// <summary>1..3 within the family (Full: Practice 1, TutorBook 2, Ultimate 3; Crash: Essential 1, Letters 2, Complete 3); 0 when not in a chain.</summary>
    public static int Tier(string? planCodeOrId) => Parse(planCodeOrId)?.Tier ?? 0;

    /// <summary>Position in the upgrade chain: a higher rank within the same family and category is an upgrade.</summary>
    public static int Rank(string? planCodeOrId) => Tier(planCodeOrId);

    /// <summary>The course category the code is sold for (<see cref="CourseCategoryResolver"/> ids); null for Crash, which is sold to every category.</summary>
    public static string? Category(string? planCodeOrId) => Parse(planCodeOrId)?.Category;

    /// <summary>True when <paramref name="toPlanCode"/> is a higher tier of the same family and category as <paramref name="fromPlanCode"/> (a pay-the-difference upgrade).</summary>
    public static bool IsUpgrade(string? fromPlanCode, string? toPlanCode)
        => Parse(fromPlanCode) is { } lower
            && Parse(toPlanCode) is { } higher
            && lower.Family == higher.Family
            && lower.Category == higher.Category
            && higher.Tier > lower.Tier;

    /// <summary>
    /// The legacy plan code(s) whose course content a new bundle resolves to, so the new plan never reaches a partial
    /// library: it reads every program, module, material and rule of its sibling course. Empty for anything that is not
    /// a bundle (Ultimate keeps <see cref="UltimateCoursePolicy.IncludedPlanCodes"/>).
    /// </summary>
    public static IReadOnlyList<string> IncludedLegacyPlanCodes(string? planCodeOrId)
    {
        if (Parse(planCodeOrId) is not { } position) return [];
        if (position.Family == FamilyCrash) return ["crash-course"];
        if (position.Tier == UltimateTier) return [];

        IReadOnlyList<string> course = (position.Category, position.Tier) switch
        {
            (CourseCategoryResolver.Medicine, 1) => ["full-condensed-medicine"],
            (CourseCategoryResolver.Medicine, _) => ["full-condensed-medicine", "full-condensed-medicine-tbook"],
            (CourseCategoryResolver.Nursing, 1) => ["full-nursing"],
            (CourseCategoryResolver.Nursing, _) => ["full-nursing", "full-nursing-premium"],
            (CourseCategoryResolver.Pharmacy, _) => ["full-pharmacy"],
            (CourseCategoryResolver.Physiotherapy, _) => ["full-physiotherapy"],
            (CourseCategoryResolver.OtherAlliedHealth, _) => ["full-allied-health"],
            _ => [],
        };

        // Final v4 brief (29 Oct 2026): the Basic English Course is a free gift of Ultimate ONLY, never of the GBP 165
        // Complete OET Bundle, so no bundle resolves its content (Ultimate keeps its own rule in UltimateCoursePolicy).
        return course;
    }

    /// <summary>Every plan code whose content a plan resolves: an Ultimate plan's Full Course(s) plus the Basic English gift, or a bundle's sibling legacy course(s). Empty for any other plan.</summary>
    public static IReadOnlyList<string> IncludedPlanCodes(string? planCodeOrId)
    {
        // The G9 Nursing course holds every G8 Nursing course material and rule, plus the Basic English Course.
        if (NursingCoursePolicy.IsG9PlanCode(planCodeOrId)) return NursingCoursePolicy.G9IncludedPlanCodes;
        var ultimate = UltimateCoursePolicy.IncludedPlanCodes(planCodeOrId);
        return ultimate.Count > 0 ? ultimate : IncludedLegacyPlanCodes(planCodeOrId);
    }

    /// <summary>
    /// Brief: TutorBook access and updates are PERMANENT for <c>full-tutorbook-*</c>, <c>crash-complete</c> and
    /// <c>ultimate-*</c>. Every other plan keeps the 2026-08-31 rule (a TutorBook grant expires with its package).
    /// </summary>
    public static bool GrantsPermanentTutorBook(string? planCodeOrId)
        => Parse(planCodeOrId) is { } position
            && ((position.Family == FamilyFull && position.Tier >= 2)
                || (position.Family == FamilyCrash && position.Tier == 3));

    /// <summary>
    /// EF-translatable TutorBook access rule shared by the Tutor Book endpoints and add-on eligibility: a live TutorBook grant, or a
    /// permanent one (<see cref="GrantsPermanentTutorBook"/> codes) that outlives the course expiry. The code test mirrors that method.
    /// </summary>
    public static Expression<Func<Subscription, bool>> HoldsTutorBook(DateTimeOffset now)
        => s => s.TutorBookUnlocked
            && (((s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial)
                    && (s.ExpiresAt == null || s.ExpiresAt > now))
                || ((s.PlanId.StartsWith("full-tutorbook-") || s.PlanId == "crash-complete" || s.PlanId.StartsWith("ultimate-"))
                    && (s.Status == SubscriptionStatus.Active
                        || s.Status == SubscriptionStatus.Trial
                        || s.Status == SubscriptionStatus.FreezeRequested
                        || s.Status == SubscriptionStatus.Expired)));

    /// <summary>True when the learner's saved exam mode is Paper-Based.</summary>
    public static bool IsPaperExamMode(string? targetExamMode)
        => string.Equals(targetExamMode?.Trim(), "paper", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True only when the learner EXPLICITLY chose a computer exam mode (<c>computer</c>, or <c>home</c> = OET@Home, which is
    /// computer-based). Final Master brief (30 Oct 2026): an undefined or <c>unsure</c> mode must never be silently treated as
    /// Computer-Based, so the website Listening/Reading exams of a bundle are granted now only for these two values, withheld for
    /// <c>paper</c>, <c>unsure</c> and a missing mode, and topped up the moment the learner saves one of them
    /// (<c>EnsureBundleListeningReadingAsync</c>). Every other part of the bundle is granted immediately in every case.
    /// </summary>
    public static bool IsComputerExamMode(string? targetExamMode)
    {
        var mode = targetExamMode?.Trim();
        return string.Equals(mode, "computer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "home", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] LegacyFullCrashCodes = ["crash-course", "crash-3letters", "crash-5letters"];

    /// <summary>
    /// Every Full Crash SKU: the three current tiers (<c>crash-essential</c>, <c>crash-letters</c>, <c>crash-complete</c>) and the
    /// three retired ones (<c>crash-course</c>, <c>crash-3letters</c>, <c>crash-5letters</c>). The independent Writing / Speaking
    /// Crash products are NOT Full Crash and are not matched.
    /// </summary>
    public static bool IsFullCrashSku(string? planCodeOrId)
        => Family(planCodeOrId) == FamilyCrash || Array.IndexOf(LegacyFullCrashCodes, Normalize(planCodeOrId)) >= 0;

    /// <summary>
    /// Final Master brief (30 Oct 2026): Nursing candidates are never sold Ultimate, the GBP 140 / 165 Full bundles (the Nursing
    /// rows <c>ultimate-nursing</c>, <c>full-practice-nursing</c>, <c>full-tutorbook-nursing</c> are retired from sale) or ANY Full
    /// Crash tier. Nursing keeps its own ladder (Classic Nursing GBP 65, Nursing Premium GBP 105) and the independent Writing /
    /// Speaking Crash, skill packages and tutoring. Pure: used by the listing filters, quotes, checkout and the admin warning.
    /// </summary>
    public static bool IsBlockedForCategory(string? planCodeOrId, string? courseCategory)
    {
        if (Parse(planCodeOrId) is { Family: FamilyFull, Category: CourseCategoryResolver.Nursing }) return true;
        return string.Equals(courseCategory, CourseCategoryResolver.Nursing, StringComparison.OrdinalIgnoreCase)
            && IsFullCrashSku(planCodeOrId);
    }
}
