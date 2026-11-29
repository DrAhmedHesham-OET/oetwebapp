namespace OetLearner.Api.Domain;

/// <summary>
/// Video Library visibility scope vocabulary (spec §2). Persisted verbatim in
/// LibraryVideo.VisibilityScope. SHARED = Listening/Reading (visible to every valid
/// Full + Crash learner, all professions). FULL_* = one isolated Full Course profession
/// (Writing/Speaking). CRASH = Crash / Fast-Track only. FULL_NURSING_G9 = the G9 Nursing
/// batch only, for any subtest except Basic English (docs/NURSING-COURSE-G9-2026-11-29.md).
/// </summary>
public static class VideoVisibilityScopes
{
    public const string Shared = "SHARED";
    public const string FullMedicine = "FULL_MEDICINE";
    public const string FullNursing = "FULL_NURSING";
    public const string FullNursingG9 = "FULL_NURSING_G9";
    public const string FullPharmacy = "FULL_PHARMACY";
    public const string Crash = "CRASH";

    /// <summary>All valid scope values.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Shared, FullMedicine, FullNursing, FullNursingG9, FullPharmacy, Crash,
    };

    /// <summary>The targets an admin MUST choose from for a Writing/Speaking video
    /// (SHARED is intentionally excluded — spec §7.4 / OQ-2).</summary>
    public static readonly IReadOnlySet<string> WritingSpeakingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        FullMedicine, FullNursing, FullNursingG9, FullPharmacy, Crash,
    };

    /// <summary>Basic English (and an unset or unknown subtest) is always SHARED.</summary>
    public static bool IsForcedSharedSubtest(string? subtest)
    {
        var s = subtest?.Trim().ToLowerInvariant();
        return s is not ("listening" or "reading" or "writing" or "speaking");
    }

    /// <summary>Listening/Reading are SHARED unless an admin makes one a G9-only video.</summary>
    public static bool IsSharedByDefaultSubtest(string? subtest)
    {
        var s = subtest?.Trim().ToLowerInvariant();
        return s is "listening" or "reading";
    }

    public static bool IsNursingG9(string? scope)
        => string.Equals(scope?.Trim(), FullNursingG9, StringComparison.OrdinalIgnoreCase);

    /// <summary>Writing/Speaking require an explicit isolated target before publish.</summary>
    public static bool RequiresExplicitTarget(string? subtest)
    {
        var s = subtest?.Trim().ToLowerInvariant();
        return s is "writing" or "speaking";
    }
}
