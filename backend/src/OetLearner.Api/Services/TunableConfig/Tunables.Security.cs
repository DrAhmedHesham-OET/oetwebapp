namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Security, rate-limit and sign-in tunables (backlog SEC-*). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaSecurity = "Security";

    // ── Rate limits (SEC-01..SEC-04). Read inside the limiter's partition factory, so a change applies to every new
    //    window (a caller's current window finishes on the value it started with); no restart needed. ──────────────────

    public static readonly Tunable<int> SecurityRlPerUserPerMin = Int(
        "security.rl_per_user_per_min", AreaSecurity, "Rate limit: ordinary requests per user",
        "Requests one signed-in user (or one IP when anonymous) may make per minute on ordinary routes. Applies to new windows.",
        5000, 10, 1000000, "requests/min");

    public static readonly Tunable<int> SecurityRlPerUserWritePerMin = Int(
        "security.rl_per_user_write_per_min", AreaSecurity, "Rate limit: write requests per user",
        "Write requests (POST/PUT/DELETE on write-limited routes) one user may make per minute. Applies to new windows.",
        5000, 10, 1000000, "requests/min");

    public static readonly Tunable<int> SecurityRlHubConnectPerMin = Int(
        "security.rl_hub_connect_per_min", AreaSecurity, "Rate limit: live-connection setups per user",
        "How often one account may open or renegotiate a real-time (SignalR) connection per minute. Applies to new windows.",
        30, 1, 10000, "per min");

    public static readonly Tunable<int> SecurityRlAssistantTransportPerMin = Int(
        "security.rl_assistant_transport_per_min", AreaSecurity, "Rate limit: assistant transport polls per user",
        "Long-poll transport requests of the AI assistant hub one account may make per minute. Applies to new windows.",
        600, 10, 100000, "per min");

    public static readonly Tunable<int> SecurityRlAiValidatePerMin = Int(
        "security.rl_ai_validate_per_min", AreaSecurity, "Rate limit: AI credential checks per user",
        "Provider key validation pings one user may trigger per minute. Applies to new windows.",
        20, 1, 1000, "per min");

    public static readonly Tunable<int> SecurityRlAiScoringPerWindow = Int(
        "security.rl_ai_scoring_per_window", AreaSecurity, "Rate limit: AI grading submits per user",
        "Grading submissions (Writing/Speaking) one user may start per window. Extra requests wait in the queue below before being refused. Applies to new windows.",
        2, 1, 1000, "per window");

    public static readonly Tunable<int> SecurityRlAiScoringWindowSeconds = Int(
        "security.rl_ai_scoring_window_seconds", AreaSecurity, "Rate limit: AI grading window length",
        "Length of the window the grading submit limit above is counted over. Applies to new windows.",
        60, 1, 86400, "seconds");

    public static readonly Tunable<int> SecurityRlAiScoringQueue = Int(
        "security.rl_ai_scoring_queue", AreaSecurity, "Rate limit: AI grading submits allowed to wait",
        "How many extra grading submits per user wait for a free slot instead of getting a 'too many requests' answer. 0 refuses immediately.",
        3, 0, 50, "requests");

    public static readonly Tunable<int> SecurityRlAiInteractivePerMin = Int(
        "security.rl_ai_interactive_per_min", AreaSecurity, "Rate limit: interactive AI calls per user per minute",
        "Chat-style AI requests (hints, explanations, assistant) one user may make per minute. Applies to new windows.",
        6, 1, 1000, "per min");

    public static readonly Tunable<int> SecurityRlAiInteractivePerDay = Int(
        "security.rl_ai_interactive_per_day", AreaSecurity, "Rate limit: interactive AI calls per user per day",
        "Chat-style AI requests one user may make per day (request rate limit, not a token quota). Applies to new windows.",
        50, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlAiLiveSpeakingConcurrent = Int(
        "security.rl_ai_live_speaking_concurrent", AreaSecurity, "Rate limit: live Speaking sessions at once per user",
        "How many live AI Speaking requests one user may have running at the same time.",
        1, 1, 20, "at once");

    public static readonly Tunable<int> SecurityRlAiAdminGenConcurrent = Int(
        "security.rl_ai_admin_gen_concurrent", AreaSecurity, "Rate limit: admin AI generations at once",
        "How many admin AI content generations one admin may have running at the same time.",
        2, 1, 20, "at once");

    public static readonly Tunable<int> SecurityRlAiAdminGenPerDay = Int(
        "security.rl_ai_admin_gen_per_day", AreaSecurity, "Rate limit: admin AI generations per day",
        "Admin AI content generations one admin may start per day. Applies to new windows.",
        30, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlAuthBrutePerMin = Int(
        "security.rl_auth_brute_per_min", AreaSecurity, "Rate limit: sign-in/register attempts per IP",
        "Anonymous sign-in, register and password-reset requests one IP address may make per minute. Users behind one NAT share this. Applies to new windows.",
        100, 5, 100000, "per min");

    public static readonly Tunable<int> SecurityRlAuthRefreshPerMin = Int(
        "security.rl_auth_refresh_per_min", AreaSecurity, "Rate limit: session refreshes per IP",
        "Session refresh requests one IP address may make per minute. Applies to new windows.",
        300, 5, 100000, "per min");

    public static readonly Tunable<int> SecurityRlDevicePairingPerMin = Int(
        "security.rl_device_pairing_per_min", AreaSecurity, "Rate limit: device pairing code redeems per IP",
        "Device pairing code redemptions one IP address may attempt per minute. Applies to new windows.",
        50, 1, 10000, "per min");

    public static readonly Tunable<int> SecurityRlPaymentVelocityPerMin = Int(
        "security.rl_payment_velocity_per_min", AreaSecurity, "Rate limit: payment requests per user",
        "Checkout and payment requests one user may make per minute. Applies to new windows.",
        60, 1, 10000, "per min");

    public static readonly Tunable<int> SecurityRlAuthOtpSendPerHour = Int(
        "security.rl_auth_otp_send_per_hour", AreaSecurity, "Rate limit: verification codes sent per address",
        "Verification codes (email or SMS) one address or phone may be sent per hour. Applies to new windows.",
        50, 1, 10000, "per hour");

    public static readonly Tunable<int> SecurityRlWritingSubmissionsFreePerDay = Int(
        "security.rl_writing_submissions_free_per_day", AreaSecurity, "Rate limit: Writing submissions per day (free accounts)",
        "Writing submissions a free-tier learner may make per rolling day. Applies to new windows.",
        20, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlWritingSubmissionsPaidPerDay = Int(
        "security.rl_writing_submissions_paid_per_day", AreaSecurity, "Rate limit: Writing submissions per day (paid accounts)",
        "Writing submissions a paid learner may make per rolling day. Applies to new windows.",
        100, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlWritingCoachPer30s = Int(
        "security.rl_writing_coach_per_30s", AreaSecurity, "Rate limit: Writing coach hints per session",
        "Writing coach hints one session may request per 30 seconds. Applies to new windows.",
        5, 1, 1000, "per 30 s");

    public static readonly Tunable<int> SecurityRlWritingDrillsPerMin = Int(
        "security.rl_writing_drills_per_min", AreaSecurity, "Rate limit: Writing drills per user",
        "Writing drill requests one user may make per minute. Applies to new windows.",
        30, 1, 10000, "per min");

    public static readonly Tunable<int> SecurityRlWritingOcrFreePerDay = Int(
        "security.rl_writing_ocr_free_per_day", AreaSecurity, "Rate limit: handwriting reads per day (free accounts)",
        "Paper-Based handwriting reads a free-tier learner may request per rolling day. Applies to new windows.",
        20, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlWritingOcrPaidPerDay = Int(
        "security.rl_writing_ocr_paid_per_day", AreaSecurity, "Rate limit: handwriting reads per day (paid accounts)",
        "Paper-Based handwriting reads a paid learner may request per rolling day. Applies to new windows.",
        100, 1, 100000, "per day");

    public static readonly Tunable<int> SecurityRlWritingPaperUploadPer10Min = Int(
        "security.rl_writing_paper_upload_per_10min", AreaSecurity, "Rate limit: Paper-Based page uploads",
        "Handwritten page uploads one learner (or phone link IP) may make per 10 minutes. Applies to new windows.",
        60, 1, 10000, "per 10 min");

    public static readonly Tunable<int> SecurityRlWritingPaperHandoffReadPer10Min = Int(
        "security.rl_writing_paper_handoff_read_per_10min", AreaSecurity, "Rate limit: phone hand-off page reads",
        "Status and thumbnail reads from the Paper-Based phone page per 10 minutes. Applies to new windows.",
        600, 10, 100000, "per 10 min");

    // ── Sign-in, OTP and MFA (SEC-05) ────────────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> SecuritySignInLockoutThreshold = Int(
        "security.signin_lockout_threshold", AreaSecurity, "Sign-in lockout: free failures",
        "Wrong-password attempts allowed before the account is soft-locked; each further failure doubles the lock.",
        5, 1, 100, "failures");

    public static readonly Tunable<int> SecuritySignInLockoutMaxMinutes = Int(
        "security.signin_lockout_max_minutes", AreaSecurity, "Sign-in lockout: longest lock",
        "Ceiling for the growing soft-lock after repeated wrong passwords.",
        60, 1, 1440, "minutes");

    public static readonly Tunable<int> SecurityMfaMaxAttempts = Int(
        "security.mfa_max_attempts", AreaSecurity, "Authenticator code attempts",
        "Wrong authenticator or recovery codes allowed per account before further attempts are refused.",
        5, 1, 50, "attempts");

    public static readonly Tunable<int> SecurityStepUpFailureWindowMinutes = Int(
        "security.stepup_failure_window_minutes", AreaSecurity, "Step-up failure window",
        "How far back failed authenticator step-up codes are counted towards the attempt limit.",
        15, 1, 240, "minutes");

    public static readonly Tunable<int> SecurityStepUpReplayLookbackMinutes = Int(
        "security.stepup_replay_lookback_minutes", AreaSecurity, "Step-up replay guard look-back",
        "How long an accepted authenticator code is remembered so it cannot be used twice. Keep at least 2 minutes.",
        10, 2, 240, "minutes");

    public static readonly Tunable<int> SecurityOtpMaxAttempts = Int(
        "security.otp_max_attempts", AreaSecurity, "Verification code attempts",
        "Wrong guesses allowed on one emailed/SMS verification code before it is invalidated and a new one is needed.",
        5, 1, 20, "attempts");

    public static readonly Tunable<int> SecurityOtpResendCooldownSeconds = Int(
        "security.otp_resend_cooldown_seconds", AreaSecurity, "Verification code resend wait",
        "Minimum wait before another verification code can be sent to the same account (also the 'retry after' shown to the candidate).",
        60, 10, 3600, "seconds");

    public static readonly Tunable<int> SecurityDeviceBindingCookieDays = Int(
        "security.device_binding_cookie_days", AreaSecurity, "Device cookie lifetime",
        "How long the browser device-binding cookie lasts before the device is treated as new again.",
        365, 1, 730, "days");

    // ── Pairing and attestation (SEC-06, SEC-09) ─────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> SecurityDevicePairingCodeSeconds = Int(
        "security.device_pairing_code_seconds", AreaSecurity, "Device pairing code lifetime",
        "How long a device pairing code can be redeemed after it is shown.",
        90, 30, 900, "seconds");

    public static readonly Tunable<int> SecurityDevicePairingHandoffSeconds = Int(
        "security.device_pairing_handoff_seconds", AreaSecurity, "Device pairing hand-off lifetime",
        "How long the hand-off token returned by a redeemed pairing code stays valid.",
        60, 15, 900, "seconds");

    public static readonly Tunable<int> SecurityDeviceIntegrityChallengeSeconds = Int(
        "security.device_integrity_challenge_seconds", AreaSecurity, "Device integrity challenge lifetime",
        "How long a Play Integrity / App Attest challenge nonce stays valid.",
        90, 30, 900, "seconds");

    public static readonly Tunable<bool> SecurityDeviceAttestationEnabled = Bool(
        "security.device_attestation_enabled", AreaSecurity, "Device attestation: master switch",
        "Turns server-side Play Integrity / App Attest verification on. Off means every verdict is 'unknown'. A risk signal only, never an access gate.",
        false, configKey: "DeviceAttestation:Enabled");

    public static readonly Tunable<bool> SecurityDeviceAttestationAndroid = Bool(
        "security.device_attestation_android", AreaSecurity, "Device attestation: Android (Play Integrity)",
        "Verify Android Play Integrity tokens. Also needs the master switch and the Google project settings.",
        false, configKey: "DeviceAttestation:AndroidEnabled");

    public static readonly Tunable<bool> SecurityDeviceAttestationIos = Bool(
        "security.device_attestation_ios", AreaSecurity, "Device attestation: iOS (App Attest)",
        "Verify iOS App Attest assertions. Also needs the master switch and the Apple team settings.",
        false, configKey: "DeviceAttestation:IosEnabled");

    public static readonly Tunable<bool> SecurityDeviceAttestationRequireCritical = Bool(
        "security.device_attestation_require_critical", AreaSecurity, "Device attestation: critical flows consult the verdict",
        "When on, critical flows (exam submission, device trust) are expected to consult the integrity verdict.",
        false, configKey: "DeviceAttestation:RequireForCriticalFlows");

    public static readonly Tunable<bool> SecurityDeviceAttestationTreatAsBlocking = Bool(
        "security.device_attestation_treat_as_blocking", AreaSecurity, "Device attestation: untrusted verdict may block",
        "Lets a downstream risk policy treat a non-trusted verdict as blocking. It never changes sign-in or authorization.",
        false, configKey: "DeviceAttestation:TreatAsBlocking");

    public static readonly Tunable<bool> SecurityDeviceAttestationFailClosed = Bool(
        "security.device_attestation_fail_closed", AreaSecurity, "Device attestation: provider error counts as blocking",
        "When on, a Google/Apple outage yields a blocking 'unknown' verdict instead of an advisory one. Off is the safe default.",
        false, configKey: "DeviceAttestation:FailClosedOnProviderError");

    // ── Sign-in risk, trusted devices, IP intelligence (SEC-07, SEC-08, SEC-15) ───────────────────────────────────────

    public static readonly Tunable<int> SecuritySignInImpossibleTravelHours = Int(
        "security.signin_impossible_travel_hours", AreaSecurity, "Sign-in risk: impossible-travel window",
        "A sign-in from a different country than the last one within this many hours is rated High risk.",
        2, 1, 72, "hours");

    public static readonly Tunable<int> SecuritySignInDeviceChurnWindowDays = Int(
        "security.signin_device_churn_window_days", AreaSecurity, "Sign-in risk: device churn window",
        "Window over which different devices signing in to one account are counted.",
        7, 1, 90, "days");

    public static readonly Tunable<int> SecuritySignInDeviceChurnThreshold = Int(
        "security.signin_device_churn_threshold", AreaSecurity, "Sign-in risk: device churn threshold",
        "This many different devices inside the window rates a sign-in Medium risk.",
        5, 2, 50, "devices");

    public static readonly Tunable<int> SecurityIpIntelligenceCacheMinutes = Int(
        "security.ip_intelligence_cache_minutes", AreaSecurity, "IP intelligence cache",
        "How long an IP address lookup result (VPN/proxy/datacenter) is reused before the provider is asked again.",
        60, 1, 1440, "minutes");

    // ── Cloudflare Turnstile (owner brief 10 Dec 2026) ─────────────────────────────────────────────────────────
    public static readonly Tunable<bool> TurnstileEnforced = Bool(
        "security.turnstile_enforced", AreaSecurity, "Turnstile enforcement",
        "On (default): once the Turnstile site key and secret key are saved, the server refuses a sign-up, sign-in or free-trial claim whose Turnstile token is missing, invalid, expired or already used. Off: no Turnstile check is made anywhere. Until both keys are saved nothing is enforced, whatever this says.",
        true);

    public static readonly Tunable<bool> TurnstileOnSignUp = Bool(
        "security.turnstile_signup", AreaSecurity, "Turnstile on sign-up",
        "Require a Turnstile token to create an account (default on).", true);

    public static readonly Tunable<bool> TurnstileSignUpFailOpen = Bool(
        "security.turnstile_signup_fail_open", AreaSecurity, "Sign-up stays open when Cloudflare cannot be reached",
        "On (default): if the Turnstile server check itself cannot be completed (Cloudflare unreachable, slow or rejecting our secret key), a new learner can still register, so a provider problem never blocks sign-ups; the failure is logged. A missing, invalid, expired or reused token is always refused. Off: sign-up is refused until the check can be made.", true);

    public static readonly Tunable<int> TurnstileVerifyAttempts = Int(
        "security.turnstile_verify_attempts", AreaSecurity, "Turnstile server-check attempts",
        "How many times the server asks Cloudflare to verify one token when Cloudflare is slow or errors (the same token and idempotency key are reused, so it is never counted as a replay). Default 2.",
        2, 1, 4, "attempts");

    public static readonly Tunable<bool> TurnstileOnSignIn = Bool(
        "security.turnstile_signin", AreaSecurity, "Turnstile on sign-in",
        "Require a Turnstile token to sign in with a password (default OFF, owner brief 10 Dec 2026, so a paid learner or an app is never locked out of ordinary sign-in; the other sign-in protections stay on). Switch it on here if a sign-in attack needs it. When on and Cloudflare itself cannot be reached, sign-in is allowed; a missing or invalid token is always refused.", false);

    public static readonly Tunable<bool> TurnstileOnTrialClaim = Bool(
        "security.turnstile_trial_claim", AreaSecurity, "Turnstile on the free-trial claim",
        "Require a Turnstile token to claim the one-time free trial (default on). No credits are granted when the check cannot be made.", true);

    public static readonly Tunable<bool> TurnstileOnAdsGuest = Bool(
        "security.turnstile_ads_guest", AreaSecurity, "Turnstile on guest registration (ads checkout)",
        "Require a Turnstile token before the ads page sends a guest the e-mail code that starts guest registration and checkout (default on). Only the code request is checked: the payment, the code entry and the return from a payment page are never interrupted.", true);

    public static readonly Tunable<IReadOnlyList<string>> TurnstileAllowedHostnames = Csv(
        "security.turnstile_allowed_hostnames", AreaSecurity, "Turnstile allowed hostnames",
        "Cloudflare reports the website that showed the widget. A token from any other website is refused. A name here also allows its sub-domains.",
        "oetwithdrhesham.co.uk");

    public static readonly Tunable<int> SecurityDefaultMaxDevices = Int(
        "security.default_max_devices", AreaSecurity, "Trusted devices per account (default)",
        "How many approved devices an account keeps by default. A per-account override set by support still wins. Candidate help text may still quote 2.",
        2, 1, 5, "devices");

    public static readonly Tunable<bool> SecurityConcurrentAdminSessions = Bool(
        "security.concurrent_admin_sessions", AreaSecurity, "Admin accounts: stay signed in in more than one place",
        "On: signing in as an admin no longer signs that admin out everywhere else, so the admin panel and another browser/device stay signed in together. Candidate and tutor accounts keep single-active-session enforcement. Default on (owner directive 2026-10-24).",
        true);

    // ── Feature switches that used to need a restart (SEC-12) ────────────────────────────────────────────────────────

    public static readonly Tunable<bool> SecuritySponsorPortalEnabled = Bool(
        "security.sponsor_portal_enabled", AreaSecurity, "Sponsor portal and admin sponsor pages",
        "Launch gate for the sponsor portal routes and the admin sponsor/enterprise pages. Off answers 'not found'.",
        false, configKey: "Features:SponsorPortalEnabled");

    public static readonly Tunable<bool> SecurityListeningExpertOverride = Bool(
        "security.listening_expert_override", AreaSecurity, "Expert Listening score override",
        "Kill-switch for the expert Listening score-override endpoint. Listening is auto-graded; off answers 'not found'.",
        false, configKey: "Features:ListeningExpertOverride");

    // ── Owner Agent Console, video playback, Sentry (SEC-10, SEC-13, SEC-14) ──────────────────────────────────────────

    public static readonly Tunable<int> SecurityOwnerAgentUnlockMinutes = Int(
        "security.owner_agent_unlock_minutes", AreaSecurity, "Owner console unlock lifetime",
        "Fixed lifetime of one Owner Agent Console unlock (password + authenticator code), counted from the unlock and never extended.",
        60, 5, 480, "minutes", configKey: "OwnerAgent:UnlockMinutes");

    public static readonly Tunable<int> SecurityVideoMaxConcurrentVideos = Int(
        "security.video_max_concurrent_videos", AreaSecurity, "Video: different videos playing at once",
        "How many different videos one learner may have active playback sessions for at the same time.",
        3, 1, 20, "videos");

    public static readonly Tunable<int> SecurityVideoSessionLiveMinutes = Int(
        "security.video_session_live_minutes", AreaSecurity, "Video: how long a quiet session still counts as playing",
        "A playback session counts toward the different-videos limit only if its player checked in within this many minutes (players check in at least every 13 minutes while open). A closed or killed app stops holding a slot after this time; closing the video releases it at once. Keep it above 15.",
        20, 15, 240, "minutes");

    public static readonly Tunable<int> SecurityVideoSessionMaxHours = Int(
        "security.video_session_max_hours", AreaSecurity, "Video: longest playback session",
        "Ceiling for one protected video playback session (shorter videos get about twice their length).",
        8, 1, 48, "hours");

    public static readonly Tunable<int> SecurityVideoAttestationChallengeSeconds = Int(
        "security.video_attestation_challenge_seconds", AreaSecurity, "Video: attestation challenge lifetime",
        "How long a video playback attestation challenge stays valid.",
        90, 30, 900, "seconds");

    public static readonly Tunable<double> SecuritySentryTracesSampleRate = Decimal(
        "security.sentry_traces_sample_rate", AreaSecurity, "Sentry: trace sampling (API)",
        "Fraction of API requests sent to Sentry as performance traces. 0 is off, 1 is every request. Only applies when a Sentry DSN is set.",
        0.0, 0.0, 1.0, "fraction", configKey: "Sentry:TracesSampleRate");
}
