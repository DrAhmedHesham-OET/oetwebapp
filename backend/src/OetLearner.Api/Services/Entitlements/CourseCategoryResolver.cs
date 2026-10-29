namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// A candidate keeps the real registered profession (<c>ApplicationUser.ActiveProfessionId</c>, for example
/// <c>radiography</c>); the system resolves a COURSE CATEGORY from it for package eligibility and fulfilment
/// (owner brief 28 Oct 2026, docs/FULL-CRASH-BUNDLES-2026-10-29.md section 3). Medicine, Nursing, Pharmacy and
/// Physiotherapy resolve to themselves; EVERYTHING else (radiography, optometry, veterinary, dentistry, dietetics,
/// occupational therapy, podiatry, speech pathology, <c>other</c>, an unknown id, a blank value and the label forms
/// "Modified Allied Health" / "allied-health") resolves to <see cref="OtherAlliedHealth"/>. The profile itself is
/// never rewritten. Mirrored by <c>lib/billing/course-category.ts</c>: change both together.
/// </summary>
public static class CourseCategoryResolver
{
    public const string Medicine = "medicine";
    public const string Nursing = "nursing";
    public const string Pharmacy = "pharmacy";
    public const string Physiotherapy = "physiotherapy";
    public const string OtherAlliedHealth = "other-allied-health";

    /// <summary>Selector order, identical on every surface.</summary>
    public static readonly IReadOnlyList<string> Categories =
        [Medicine, Nursing, Pharmacy, Physiotherapy, OtherAlliedHealth];

    public static string Resolve(string? professionId)
        => (professionId ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            Medicine => Medicine,
            Nursing => Nursing,
            Pharmacy => Pharmacy,
            Physiotherapy => Physiotherapy,
            _ => OtherAlliedHealth,
        };
}
