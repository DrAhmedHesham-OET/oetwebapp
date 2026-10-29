namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// "Modified Allied Health Profession" is the commercial umbrella (<c>other-allied-health</c> plans) for every OET
/// profession other than Medicine, Nursing, Pharmacy and Physiotherapy (owner clarification 2026-10-16). A learner
/// buys the umbrella package but keeps their ACTUAL profession on the account (<c>ActiveProfessionId</c>): Writing,
/// Speaking, Materials, Sami and the tutor all route by that actual profession, never by the package and never to
/// Medicine. This policy is the one place that knows the discipline vocabulary, so checkout, the readiness audit and
/// the Private Speaking tracks cannot drift apart.
/// </summary>
public static class AlliedUmbrellaPolicy
{
    /// <summary>The plan profession value of every Modified Allied Health package.</summary>
    public const string UmbrellaPlanProfession = "other-allied-health";

    public sealed record Discipline(string Id, string Label, string Track, string[] Keys);

    /// <summary>Canonical ids follow the account / role-play card vocabulary (hyphenated). Keys are normalised spellings
    /// (lower case, letters and digits only) accepted from Writing, Speaking, Materials and signup data.</summary>
    public static readonly IReadOnlyList<Discipline> Disciplines =
    [
        new("dentistry", "Dentistry", "Dentistry", ["dentistry", "dental"]),
        new("dietetics", "Dietetics", "Dietetics", ["dietetics", "dietitian"]),
        new("occupational-therapy", "Occupational Therapy", "Occupational Therapy", ["occupationaltherapy", "ot"]),
        new("optometry", "Optometry", "Optometry", ["optometry"]),
        new("podiatry", "Podiatry", "Podiatry", ["podiatry"]),
        new("radiography", "Radiography", "Radiography", ["radiography", "radiographer"]),
        new("speech-pathology", "Speech Pathology", "Speech Pathology", ["speechpathology", "speechlanguagepathology"]),
        new("veterinary", "Veterinary Science", "Veterinary Science", ["veterinary", "veterinaryscience"]),
    ];

    public static string Normalize(string? value)
        => new((value ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>The allied discipline a stored profession key (any spelling) names, or null.</summary>
    public static Discipline? Find(string? key)
    {
        var n = Normalize(key);
        return n.Length == 0 ? null : Disciplines.FirstOrDefault(d => d.Keys.Contains(n));
    }

    /// <summary>True for the umbrella plan profession (<c>other-allied-health</c>, any spelling, including the "Modified Allied Health" label).</summary>
    public static bool IsUmbrellaPlanProfession(string? planProfession)
    {
        var n = Normalize(planProfession);
        return n is "otheralliedhealth" or "alliedhealth" or "modifiedalliedhealth";
    }

    /// <summary>
    /// Whether a learner may buy / be granted a plan. Exact profession match as before, plus: an umbrella plan accepts every
    /// learner whose course category resolves to the umbrella (<see cref="CourseCategoryResolver"/>): every allied discipline,
    /// <c>other</c>, an unlisted id and a blank profession (owner brief 28 Oct 2026, the Radiography defect). Medicine,
    /// Nursing, Pharmacy and Physiotherapy plans stay exact. The learner's stored profession is never rewritten.
    /// </summary>
    public static bool LearnerMatchesPlan(string? planProfession, string? learnerProfession)
    {
        if (string.Equals(planProfession?.Trim(), learnerProfession?.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        if (!IsUmbrellaPlanProfession(planProfession)) return false;
        return CourseCategoryResolver.Resolve(learnerProfession) == CourseCategoryResolver.OtherAlliedHealth;
    }
}
