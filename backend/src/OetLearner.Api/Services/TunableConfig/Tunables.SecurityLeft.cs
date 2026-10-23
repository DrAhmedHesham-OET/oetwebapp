namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Start-up web, proxy, seed and console settings (backlog SEC-10, SEC-11, SEC-14, OT-04, OT-05). Since
/// <see cref="TunableBootstrap.Preload"/> loads the admin values before the host is built, a restart-required tunable is valid
/// for a setting that is only read while the application starts.
/// <para>
/// Safety pattern: every tunable here that production already sets from environment variables or appsettings starts
/// "inherit" / blank. Blank or "inherit" keeps the deployment value EXACTLY as before; only an admin value replaces it. The
/// configuration read stays in the code as the documented built-in default. A tri-state switch is "inherit" (use the
/// deployment value), "on" or "off".
/// </para>
/// </summary>
public static partial class Tunables
{
    private const string AreaSecurityLeft = "Security and startup";

    // Declared first: the switches below use it, and field initialisers of one file run in textual order.
    private static readonly IReadOnlyList<string> TriStateChoices = ["inherit", "on", "off"];

    /// <summary>The deployment-value-first reading of a tri-state switch: null for "inherit", otherwise the admin's on/off.</summary>
    public static bool? TriState(Tunable<string> tunable) => tunable.Value.Trim().ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => null,
    };

    // ── SEC-11 web, CORS, proxy (all read while the host starts: restart required) ──────────────────────────────────

    public static readonly Tunable<string> SecurityLeftCorsAllowedOrigins = Text(
        "security.cors_allowed_origins", AreaSecurityLeft, "Allowed web origins (CORS)",
        "Comma-separated exact origins (for example https://app.example.com) that browsers may call the API from. Blank keeps the deployment value (Cors:AllowedOriginsCsv). A value here REPLACES it, so list every web origin: a missing one blocks that site from the API. The browser policy is built when the API starts, so it applies after the next restart (the cookie CSRF origin check reads it live).",
        "", restartRequired: true);

    public static readonly Tunable<string> SecurityLeftEnableSwagger = Choice(
        "security.enable_swagger", AreaSecurityLeft, "API documentation page (Swagger)",
        "inherit keeps the deployment value (Features:EnableSwagger, off in production); on publishes the interactive API documentation; off hides it. Development always shows it. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftTrustForwardHeaders = Choice(
        "security.proxy_trust_forward_headers", AreaSecurityLeft, "Trust proxy forwarding headers",
        "inherit keeps the deployment value (Proxy:TrustForwardHeaders; on outside Development). Off ignores X-Forwarded-For/Proto/Host, which makes every caller look like the proxy. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftEnforceHttps = Choice(
        "security.proxy_enforce_https", AreaSecurityLeft, "Redirect plain HTTP to HTTPS",
        "inherit keeps the deployment value (Proxy:EnforceHttps; on outside Development). Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<int> SecurityLeftProxyForwardLimit = Int(
        "security.proxy_forward_limit", AreaSecurityLeft, "Proxy hops in front of the API",
        "How many right-hand X-Forwarded-For entries are trusted. It must equal the real number of proxies (production: 2) or a caller can forge their IP. 0 keeps the deployment value (Proxy:ForwardLimit, default 2). Applies after the next restart.",
        0, 0, 10, "hops", restartRequired: true);

    public static readonly Tunable<IReadOnlyList<string>> SecurityLeftProxyKnownNetworks = Csv(
        "security.proxy_known_networks", AreaSecurityLeft, "Trusted proxy networks (CIDR)",
        "Comma-separated CIDR ranges (for example 127.0.0.1/8,172.16.0.0/12) whose forwarding headers are trusted. Blank, or a list with no valid range, keeps the deployment value (Proxy:KnownNetworks; built-in loopback + Docker ranges). Applies after the next restart.",
        "", restartRequired: true);

    // ── SEC-11 sign-in token clock skew (token validation is configured at start) ─────────────────────────────────

    public static readonly Tunable<int> SecurityLeftJwtClockSkewSeconds = Int(
        "security.jwt_clock_skew_seconds", AreaSecurityLeft, "Access token clock tolerance",
        "How far apart server clocks may be before a signed-in session token counts as expired or not yet valid. Smaller is stricter about revoked or expired tokens; larger forgives clock drift. Applies after the next restart.",
        60, 0, 300, "seconds", restartRequired: true);

    // ── SEC-14 Sentry (only has an effect when a Sentry DSN is configured) ─────────────────────────────────────────

    public static readonly Tunable<string> SecurityLeftSentryProfilesSampleRate = Text(
        "security.sentry_profiles_sample_rate", AreaSecurityLeft, "Sentry profiling share",
        "Share of traced requests that are also profiled, from 0 (off) to 1 (all). Blank keeps the deployment value (Sentry:ProfilesSampleRate, default 0). Applies after the next restart.",
        "", restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSentryRelease = Text(
        "security.sentry_release", AreaSecurityLeft, "Sentry release label",
        "Release label attached to Sentry events. Blank keeps the deployment value (Sentry:Release). Applies after the next restart.",
        "", restartRequired: true);

    // ── OT-05 bootstrap and seed flags (read while the host starts) ───────────────────────────────────────────────

    public static readonly Tunable<string> SecurityLeftBootstrapAutoMigrate = Choice(
        "security.bootstrap_auto_migrate", AreaSecurityLeft, "Apply database migrations at start",
        "inherit keeps the deployment value (Bootstrap:AutoMigrate). On applies pending database migrations while the API starts; off leaves them to the deploy pipeline (a start-up that finds pending migrations is then refused). Change only on purpose; applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftBootstrapSeedDemoData = Choice(
        "security.bootstrap_seed_demo_data", AreaSecurityLeft, "Seed demo data at start",
        "inherit keeps the deployment value (Bootstrap:SeedDemoData). Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftBootstrapSkipSchemaChanges = Choice(
        "security.bootstrap_skip_schema_changes", AreaSecurityLeft, "Skip schema changes at start",
        "inherit keeps the deployment value (Bootstrap:SkipSchemaChanges). On skips create, migrate and reference-data seeding: use only when pointing a process at a database that must not be mutated. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSeedOet2026Catalog = Choice(
        "security.seed_oet2026_catalog", AreaSecurityLeft, "Seed the OET 2026 catalog at start",
        "inherit keeps the deployment value (Content:Oet2026Catalog:Enabled, off by default). On upserts the OET 2026 plans, add-ons and packages from the shipped manifest at start. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSeedOet2026ContentPackages = Choice(
        "security.seed_oet2026_content_packages", AreaSecurityLeft, "Catalog seeder also writes content packages",
        "inherit keeps the deployment value (Content:Oet2026Catalog:CreateContentPackages, on by default). Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSeedListeningSamples = Choice(
        "security.seed_listening_samples", AreaSecurityLeft, "Seed Listening sample papers at start",
        "inherit keeps the deployment value (Seed:ListeningSamples:Enabled, off by default). Needs the sample asset folder on the host. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSeedListeningStarter = Choice(
        "security.seed_listening_starter", AreaSecurityLeft, "Seed Listening starter content at start",
        "inherit keeps the deployment value (Seed:ListeningStarter:Enabled, off by default). Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    public static readonly Tunable<string> SecurityLeftSeedMockSamples = Choice(
        "security.seed_mock_samples", AreaSecurityLeft, "Seed sample mock bundles at start",
        "inherit keeps the deployment value (MockSampleSeeder:Enabled, off by default). Development content only. Applies after the next restart.",
        "inherit", TriStateChoices, restartRequired: true);

    // ── SEC-10 owner console ─────────────────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> SecurityLeftOwnerHubPerMin = Int(
        "security.rl_owner_hub_per_min", AreaSecurityLeft, "Rate limit: owner console hub requests per account",
        "Requests (including every long poll) one owner account may make to the console hub per minute. Applies to new windows.",
        600, 30, 100000, "requests/min");

    public static readonly Tunable<string> SecurityLeftOwnerConsoleSwitch = Choice(
        "security.owner_agent_console", AreaSecurityLeft, "Owner console master switch (turn off only)",
        "inherit keeps the deployment value (OwnerAgent:Enabled). off switches the console off for every request after the next restart. There is deliberately no 'on': turning the console ON stays a deployment decision, never an admin-page setting.",
        "inherit", ["inherit", "off"], restartRequired: true);
}
