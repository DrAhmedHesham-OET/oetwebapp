namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Writing Ultimate and Speaking Ultimate (owner brief 5 Dec 2026): a standalone package that makes ONE skill
/// unlimited for 6 months. The entitlement is the learner's active purchase item of the package's own code, read by
/// <see cref="AiPackageCreditService"/>. It never sets or reads the shared <c>unlimited_grading</c> flag that OET
/// Mastery and the Ultimate course use, so Writing Ultimate can never unlock Speaking (or the reverse), and neither
/// package deducts an assessment credit for its own skill. Purchase, expiry (item end date), refund (item
/// cancellation) and admin allocation all act on that item, so there is no second record to repair.
/// Both add-ons are seeded as Draft (hidden, not quotable) by migration <c>AddSkillUltimateDraftPackages</c> and go live only
/// when the owner sets their status to Active in Admin &gt; Billing after the purchase, access, expiry, refund and
/// cross-device checks pass.
/// </summary>
public static class SkillUltimatePackages
{
    public const string WritingCode = "pkg_writing_ultimate";
    public const string SpeakingCode = "pkg_speaking_ultimate";

    /// <summary>The package code that makes <paramref name="subtest"/> unlimited, or null when there is none.</summary>
    public static string? CodeFor(string? subtest) => subtest switch
    {
        "writing" => WritingCode,
        "speaking" => SpeakingCode,
        _ => null,
    };
}
