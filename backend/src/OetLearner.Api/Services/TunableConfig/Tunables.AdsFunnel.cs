namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Ads sales funnel tunables (owner spec v1.2, 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md): the email-code checkout, the
/// secure resume links and the ads landing page currency. The code length (6 digits) is fixed by the spec, not a knob.
/// </summary>
public static partial class Tunables
{
    private const string AreaAdsFunnel = "Ads funnel";

    public static readonly Tunable<bool> AdsPageEnabled = Bool(
        "ads.page_enabled", AreaAdsFunnel, "Ads landing page on",
        "When off, the public ads landing page data and the email-code checkout answer 'not available'. Orders already placed are unaffected.",
        true);

    public static readonly Tunable<int> AdsCodeLifetimeMinutes = Int(
        "ads.code_lifetime_minutes", AreaAdsFunnel, "Checkout code lifetime",
        "How long a 6-digit checkout email code stays valid.",
        10, 3, 60, "minutes");

    public static readonly Tunable<int> AdsCodeMaxAttempts = Int(
        "ads.code_max_attempts", AreaAdsFunnel, "Checkout code attempts",
        "Wrong code entries allowed for one code before the visitor must ask for a new one.",
        5, 1, 20, "attempts");

    public static readonly Tunable<int> AdsCodeResendCooldownSeconds = Int(
        "ads.code_resend_cooldown_seconds", AreaAdsFunnel, "Checkout code resend wait",
        "Minimum wait between two code emails to the same email address (across every open checkout attempt for it).",
        60, 10, 600, "seconds");

    public static readonly Tunable<int> AdsCodeMaxSends = Int(
        "ads.code_max_sends", AreaAdsFunnel, "Checkout code sends per attempt",
        "Most code emails one checkout attempt can send (the first one included). After that the visitor starts again.",
        5, 1, 20, "emails");

    public static readonly Tunable<int> AdsMinFormSeconds = Int(
        "ads.min_form_seconds", AreaAdsFunnel, "Bot check: minimum form time",
        "A checkout form sent back faster than this after the page loaded is treated as a bot.",
        3, 0, 60, "seconds");

    public static readonly Tunable<int> AdsResumeLinkDays = Int(
        "ads.resume_link_days", AreaAdsFunnel, "Secure email link lifetime",
        "How long the signed link in ads-checkout emails can open a session for an account whose registration is not finished yet.",
        7, 1, 30, "days");

    public static readonly Tunable<IReadOnlyList<string>> AdsSupportedCountryCurrencies = Csv(
        "ads.supported_country_currencies", AreaAdsFunnel, "Ads page countries and currencies",
        "COUNTRY:CURRENCY pairs (ISO codes, upper case) whose local currency the ads page may show. A currency must also be in 'FX supported currencies' or it falls back to USD. Every other country sees USD.",
        "EG:EGP,SA:SAR,AE:AED,GB:GBP,US:USD,KW:KWD,QA:QAR,OM:OMR,BH:BHD");

    public static readonly Tunable<string> AdsTimeZoneCountryHints = Text(
        "ads.timezone_country_hints", AreaAdsFunnel, "Ads page time-zone hints",
        "Comma-separated Area/City=COUNTRY pairs used to guess the visitor's country from the browser time zone when no geo header is present.",
        "Africa/Cairo=EG,Asia/Riyadh=SA,Asia/Dubai=AE,Europe/London=GB,America/New_York=US,America/Chicago=US,America/Denver=US,America/Los_Angeles=US,America/Phoenix=US,America/Anchorage=US,Asia/Kuwait=KW,Asia/Qatar=QA,Asia/Muscat=OM,Asia/Bahrain=BH");

    public static readonly Tunable<string> AdsPageOrigin = Text(
        "ads.page_origin", AreaAdsFunnel, "Ads page web address",
        "The exact origin the ads landing page is served from (default https://go.oetwithdrhesham.co.uk). It is always trusted by the API's browser (CORS) and cookie origin checks, in addition to the allowed web origins. Blank = not added. CORS applies after the next restart.",
        "https://go.oetwithdrhesham.co.uk", restartRequired: true);
}
