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
    // Physiotherapy is an independent library (9 Dec 2026 brief, docs/PHYSIOTHERAPY-VIDEO-LIBRARY-2026-12-09.md): its own
    // native items carry this scope, and Medicine items copied into it are listed in LibraryMemberships.
    public const string FullPhysiotherapy = "FULL_PHYSIOTHERAPY";
    // The eight Modified Allied Health professions are independent libraries too (15 Dec 2026 closeout, section 04). Same model as
    // Physiotherapy: native items carry the scope, Medicine items shared with them are rows in LibraryMemberships. The scope is
    // FULL_ + the profession id upper-cased with hyphens as underscores (AlliedUmbrellaPolicy ids).
    public const string FullDentistry = "FULL_DENTISTRY";
    public const string FullDietetics = "FULL_DIETETICS";
    public const string FullOccupationalTherapy = "FULL_OCCUPATIONAL_THERAPY";
    public const string FullOptometry = "FULL_OPTOMETRY";
    public const string FullPodiatry = "FULL_PODIATRY";
    public const string FullRadiography = "FULL_RADIOGRAPHY";
    public const string FullSpeechPathology = "FULL_SPEECH_PATHOLOGY";
    public const string FullVeterinary = "FULL_VETERINARY";
    public const string Crash = "CRASH";

    /// <summary>Library scope of each Modified Allied Health profession, keyed by the canonical profession id.</summary>
    public static readonly IReadOnlyDictionary<string, string> AlliedLibraryScopes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["dentistry"] = FullDentistry,
            ["dietetics"] = FullDietetics,
            ["occupational-therapy"] = FullOccupationalTherapy,
            ["optometry"] = FullOptometry,
            ["podiatry"] = FullPodiatry,
            ["radiography"] = FullRadiography,
            ["speech-pathology"] = FullSpeechPathology,
            ["veterinary"] = FullVeterinary,
        };

    /// <summary>All valid scope values.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Shared, FullMedicine, FullNursing, FullNursingG9, FullPharmacy, FullPhysiotherapy, Crash,
        FullDentistry, FullDietetics, FullOccupationalTherapy, FullOptometry, FullPodiatry, FullRadiography,
        FullSpeechPathology, FullVeterinary,
    };

    /// <summary>The targets an admin MUST choose from for a Writing/Speaking video
    /// (SHARED is intentionally excluded — spec §7.4 / OQ-2).</summary>
    public static readonly IReadOnlySet<string> WritingSpeakingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        FullMedicine, FullNursing, FullNursingG9, FullPharmacy, FullPhysiotherapy, Crash,
        FullDentistry, FullDietetics, FullOccupationalTherapy, FullOptometry, FullPodiatry, FullRadiography,
        FullSpeechPathology, FullVeterinary,
    };

    /// <summary>Scopes whose items are decided by membership: an item of another library may be added to one of these
    /// (LibraryMemberships) without changing its own scope or id.</summary>
    public static readonly IReadOnlySet<string> LibraryScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        FullPhysiotherapy,
        FullDentistry, FullDietetics, FullOccupationalTherapy, FullOptometry, FullPodiatry, FullRadiography,
        FullSpeechPathology, FullVeterinary,
    };

    /// <summary>The core professions whose own scope can also HOLD shared items (16 Dec 2026, "All Professions" = all twelve): Medicine,
    /// Nursing and Pharmacy. They are not independent libraries (their videos stay plan-scoped, and a Medicine crash package never reads
    /// FULL_MEDICINE), so a native video of theirs is not locked to them; only items an admin shares in are membership rows.</summary>
    public static readonly IReadOnlySet<string> CoreMembershipScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        FullMedicine, FullNursing, FullPharmacy,
    };

    /// <summary>Every scope a LibraryMemberships row may target: the nine independent libraries plus Medicine, Nursing and Pharmacy.</summary>
    public static readonly IReadOnlySet<string> MembershipScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        FullPhysiotherapy,
        FullDentistry, FullDietetics, FullOccupationalTherapy, FullOptometry, FullPodiatry, FullRadiography,
        FullSpeechPathology, FullVeterinary,
        FullMedicine, FullNursing, FullPharmacy,
    };

    /// <summary>True for any independent library scope (Physiotherapy or one of the eight Modified Allied Health libraries).</summary>
    public static bool IsLibraryScope(string? scope)
        => !string.IsNullOrWhiteSpace(scope) && LibraryScopes.Contains(scope.Trim());

    /// <summary>The profession id a library scope belongs to ("physiotherapy", "dentistry" ...), or null for any other scope.</summary>
    public static string? LibraryProfessionId(string? scope)
    {
        var s = scope?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (string.Equals(s, FullPhysiotherapy, StringComparison.OrdinalIgnoreCase)) return "physiotherapy";
        foreach (var (professionId, alliedScope) in AlliedLibraryScopes)
        {
            if (string.Equals(s, alliedScope, StringComparison.OrdinalIgnoreCase)) return professionId;
        }
        return null;
    }

    public static bool IsPhysiotherapy(string? scope)
        => string.Equals(scope?.Trim(), FullPhysiotherapy, StringComparison.OrdinalIgnoreCase);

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
