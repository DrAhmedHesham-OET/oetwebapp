namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Tutor Book "Digital edition coming soon" promotion (owner brief v1.2, 8 Dec 2026, sections 04-05). The £45 price itself lives on
/// the Tutor Book package (Admin &gt; Billing &gt; Pricing); these are the page wording, the offer switch and the digital release lock.
/// </summary>
public static partial class Tunables
{
    private const string AreaTutorBook = "Tutor Book";

    public static readonly Tunable<string> TutorBookPromoHeadline = Text(
        "tutor_book.promo_headline", AreaTutorBook, "Promotion page headline",
        "The large headline under \"The Tutor Book\" on the learner Tutor Book page. Blank returns to the default \"Discover our 2026 Tutor Book\" (owner choice, 8 Dec 2026).",
        "Discover our 2026 Tutor Book");

    public static readonly Tunable<bool> TutorBookDigitalOfferEnabled = Bool(
        "tutor_book.digital_offer_enabled", AreaTutorBook, "Digital access offer open",
        "On: the Tutor Book page offers \"Buy the Tutor Book\" and a paid £45 Tutor Book order placed from it records the locked future digital access (one per learner). Off: the page shows the promotion without the buy button and no new reservation is recorded; reservations already recorded are kept.",
        true);

    public static readonly Tunable<bool> TutorBookDigitalReleased = Bool(
        "tutor_book.digital_released", AreaTutorBook, "Digital edition released (owner approval)",
        "Off until the owner releases the computer-based Tutor Book. While off, every reservation stays locked, the menu shows Tutor Book as Coming Soon and nothing digital opens. Turning it on removes the Coming Soon label only: the digital edition itself still has to be built and published.",
        false);
}
