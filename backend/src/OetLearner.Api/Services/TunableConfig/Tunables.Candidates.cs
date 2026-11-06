namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Registration, first-time Welcome, presence and candidate export tunables (owner brief 6 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaCandidates = "Registration & candidates";

    public static readonly Tunable<bool> RegistrationCandidateSignup = Bool(
        "registration.candidate_signup", AreaCandidates, "One-page candidate signup",
        "On: new candidates see the one-page signup and, after Google or Apple, the One Last Step page. Off: the previous three-step signup returns. No account or data is changed either way.",
        true);

    public static readonly Tunable<bool> RegistrationWelcome = Bool(
        "registration.welcome", AreaCandidates, "First-time Welcome",
        "On: accounts created through the one-page signup answer the profession and exam-booking question once. Off: new accounts go straight to the dashboard. Existing members never see it.",
        true);

    public static readonly Tunable<string> RegistrationDefaultPhoneCountry = Text(
        "registration.default_phone_country", AreaCandidates, "Fallback phone country",
        "Two-letter country code used for the mobile field when the candidate's country cannot be worked out. The candidate can always change it. Built-in default: gb (+44).",
        "gb");

    public static readonly Tunable<bool> PresenceEnabled = Bool(
        "presence.enabled", AreaCandidates, "Online Now tracking",
        "On: visible Web App tabs send a light signal so Admin can show Online Now. Off: no signal is kept and Admin shows Unavailable, never a false zero.",
        true);

    public static readonly Tunable<int> PresenceHeartbeatSeconds = Int(
        "presence.heartbeat_seconds", AreaCandidates, "Presence signal interval",
        "How often a visible Web App tab reports in. Default 50 seconds.",
        50, 30, 120, "seconds");

    public static readonly Tunable<int> PresenceOnlineWindowSeconds = Int(
        "presence.online_window_seconds", AreaCandidates, "Online Now window",
        "A candidate counts as online for this long after the last signal, so a closed tab drops out on its own. Default 150 seconds (2.5 minutes).",
        150, 90, 300, "seconds");

    public static readonly Tunable<int> PresenceActiveWindowMinutes = Int(
        "presence.active_window_minutes", AreaCandidates, "Active recently window",
        "A candidate counts as active recently after a tap, click or key press within this time. Default 5 minutes.",
        5, 1, 30, "minutes");

    public static readonly Tunable<bool> CandidateExportEnabled = Bool(
        "candidates.export_enabled", AreaCandidates, "Candidate export",
        "Off hides nothing in the database but refuses every candidate export until it is switched back on.",
        true);

    public static readonly Tunable<bool> CandidateExportRequireMfa = Bool(
        "candidates.export_require_mfa", AreaCandidates, "Require MFA for staff exports",
        "On: an admin who is not a system admin must have an authenticator enabled before exporting candidates. System admins are not affected.",
        true);

    public static readonly Tunable<int> CandidateExportMaxRows = Int(
        "candidates.export_max_rows", AreaCandidates, "Export size limit",
        "An export with more rows than this is refused with a clear message. It is never cut silently. Default 200000.",
        200000, 1000, 2000000, "rows");
}
