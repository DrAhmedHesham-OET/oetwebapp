namespace OetLearner.Api.Services.Entitlements;

/// <summary>
/// Product rule (change request "Exam Format and Package Availability by Profession", 5 Dec 2026): ONLY Medicine and Nursing
/// keep both exam formats (Computer-Based and Paper-Based). EVERY other profession (Pharmacy, Dentistry, Physiotherapy,
/// Modified Allied Health and any future profession) is offered Computer-Based courses and packages only.
///
/// <para>
/// This is an ALLOWLIST, never a deny-list: a profession that is not named here (including a blank or unknown one) cannot
/// choose or buy Paper-Based, so a profession added later is Computer-Based only until it is added to
/// <see cref="PaperEligibleCategories"/> on purpose. The profession is reduced to its course category first
/// (<see cref="CourseCategoryResolver.Resolve"/>), so <c>dentistry</c>, <c>radiography</c>, "Modified Allied Health" and so on all
/// resolve to the ineligible <c>other-allied-health</c>. Mirrored by <c>lib/billing/exam-format.ts</c>
/// (<c>isPaperEligibleProfession</c>), the public website (<c>assets/js/oet-bundles.js</c>) and the ads landing payload: change them together.
/// </para>
///
/// <para>
/// NO MIGRATION: the rule only ever gates a NEW choice or a NEW purchase. It never rewrites a stored goal, a subscription, an
/// entitlement or a ledger lot, so an existing Paper-Based subscriber (active or expired) keeps exactly what they have. Dr Ahmed
/// Hesham converts a candidate manually, only on request.
/// </para>
/// </summary>
public static class ExamFormatPolicy
{
    public const string Computer = "computer";
    public const string Paper = "paper";

    /// <summary>The ONLY course categories that may be offered Paper-Based. Nothing else, ever, without a product decision.</summary>
    public static readonly IReadOnlyList<string> PaperEligibleCategories =
        [CourseCategoryResolver.Medicine, CourseCategoryResolver.Nursing];

    /// <summary>True when the profession (any form <see cref="CourseCategoryResolver"/> accepts) may choose or buy Paper-Based.</summary>
    public static bool IsPaperEligible(string? professionId)
        => PaperEligibleCategories.Contains(CourseCategoryResolver.Resolve(professionId), StringComparer.Ordinal);

    /// <summary>The exam formats a profession is offered, in selector order: both for Medicine and Nursing, Computer-Based only for every other profession.</summary>
    public static IReadOnlyList<string> FormatsFor(string? professionId)
        => IsPaperEligible(professionId) ? [Computer, Paper] : [Computer];

    /// <summary>True when <paramref name="mode"/> is the Paper-Based goal value (<c>paper</c>).</summary>
    public static bool IsPaper(string? mode)
        => string.Equals(mode?.Trim(), Paper, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when a NEW Paper-Based choice must be refused: the mode is Paper and not EVERY profession signal that is present
    /// (the account's registered profession and the profession being saved with it) is Medicine or Nursing. With no signal at
    /// all the answer is "refuse" (allowlist). A mode other than Paper is never refused here.
    /// </summary>
    public static bool IsNewPaperBlocked(string? mode, params string?[] professionSignals)
    {
        if (!IsPaper(mode)) return false;
        var present = professionSignals.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return present.Count == 0 || present.Any(p => !IsPaperEligible(p));
    }

    /// <summary>The refusal for a Paper-Based choice or purchase an ineligible profession may not make (direct link, old offer, API call).</summary>
    public static ApiException PaperNotAvailable()
        => ApiException.Validation(
            "paper_not_available_for_profession",
            "Paper-Based is only available for Medicine and Nursing. Your profession is Computer-Based only.",
            [new ApiFieldError("targetExamMode", "paper_not_available_for_profession", "Choose Computer-Based.")]);
}
