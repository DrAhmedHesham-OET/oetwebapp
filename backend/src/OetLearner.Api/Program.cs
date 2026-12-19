using System.Text;
using System.Threading.RateLimiting;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Endpoints;
using OetLearner.Api.Hubs;
using OetLearner.Api.Middleware;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Caching;
using OetLearner.Api.Services.Otp;
using OetLearner.Api.Services.LiveClasses;
using OetLearner.Api.Services.OwnerAgent;
using OetLearner.Api.Services.Placement.Engine;
using OetLearner.Api.Observability;

var builder = WebApplication.CreateBuilder(args);
// Admin-configurable tunables read at startup (limits, rate limiters, HTTP timeouts) need the admin value before the host is built.
OetLearner.Api.Services.TunableConfig.TunableBootstrap.Preload(builder.Configuration, builder.Environment.IsDevelopment());
var oetRunModeIsWorker = OetLearner.Api.Services.Ai.AiRunMode.IsWorker(builder.Configuration);
// Remote-worker boundary (OET-RWP/1): PostgreSQL-only (FOR UPDATE SKIP LOCKED + database clock). Decided once, here, from the
// same connection string the DbContext uses; on SQLite/InMemory none of it is registered and no route is mapped.
var remoteJobsPostgres = OetLearner.Api.Data.DatabaseConfiguration.IsPostgres(builder.Configuration, builder.Environment.IsDevelopment());
var enableAiCostBearingWorkers = OetLearner.Api.Services.Ai.AiRunMode.EnableCostBearingHostedWorkers(
    builder.Configuration, builder.Environment);
// H10: wire Sentry early so host-level startup exceptions are captured. No-op unless Sentry:Dsn is set.
builder.AddSentryIfConfigured();
const string HybridDevelopmentAuthScheme = "DevelopmentOrJwt";
var authOptions = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
var authTokenOptions = builder.Configuration.GetSection(AuthTokenOptions.SectionName).Get<AuthTokenOptions>() ?? new AuthTokenOptions();
var brevoOptions = builder.Configuration.GetSection(BrevoOptions.SectionName).Get<BrevoOptions>() ?? new BrevoOptions();
var smtpOptions = builder.Configuration.GetSection(SmtpOptions.SectionName).Get<SmtpOptions>() ?? new SmtpOptions();
var bootstrapOptions = builder.Configuration.GetSection("Bootstrap").Get<BootstrapOptions>() ?? new BootstrapOptions();
var storageOptions = builder.Configuration.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
var platformOptions = builder.Configuration.GetSection("Platform").Get<PlatformOptions>() ?? new PlatformOptions();
var billingOptions = builder.Configuration.GetSection("Billing").Get<BillingOptions>() ?? new BillingOptions();
var externalAuthOptions = builder.Configuration.GetSection(ExternalAuthOptions.SectionName).Get<ExternalAuthOptions>() ?? new ExternalAuthOptions();
var aiProviderOptions = builder.Configuration.GetSection(AiProviderOptions.SectionName).Get<AiProviderOptions>() ?? new AiProviderOptions();
var useDevelopmentAuth = authOptions.UseDevelopmentAuth && builder.Environment.IsDevelopment();
var enableSwagger = builder.Environment.IsDevelopment() || (OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftEnableSwagger) ?? builder.Configuration.GetValue<bool>("Features:EnableSwagger"));
var trustForwardHeaders = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftTrustForwardHeaders) ?? builder.Configuration.GetValue<bool?>("Proxy:TrustForwardHeaders") ?? !builder.Environment.IsDevelopment();
var enforceHttps = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftEnforceHttps) ?? builder.Configuration.GetValue<bool?>("Proxy:EnforceHttps") ?? !builder.Environment.IsDevelopment();
var externalAuthEnabled = externalAuthOptions.Google.Enabled || externalAuthOptions.Facebook.Enabled || externalAuthOptions.LinkedIn.Enabled;
var corsFromAdmin = OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftCorsAllowedOrigins.Value;
var corsOrigins = ((string.IsNullOrWhiteSpace(corsFromAdmin) ? null : corsFromAdmin)
                   ?? builder.Configuration["Cors:AllowedOriginsCsv"]
                   ?? (builder.Environment.IsDevelopment()
                       ? "http://localhost:3000,https://localhost:3000,http://127.0.0.1:3000,https://127.0.0.1:3000,http://localhost:3001,https://localhost:3001,http://127.0.0.1:3001,https://127.0.0.1:3001,http://localhost:3002,https://localhost:3002,http://127.0.0.1:3002,https://127.0.0.1:3002,http://localhost:3007,https://localhost:3007,http://127.0.0.1:3007,https://127.0.0.1:3007"
                       : string.Empty))
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
// Ads sales funnel (1 Dec 2026): the ads landing page origin is always an allowed browser origin (admin tunable ads.page_origin).
var adsPageOrigin = OetLearner.Api.Services.TunableConfig.Tunables.AdsPageOrigin.Value?.Trim().TrimEnd('/');
if (!string.IsNullOrWhiteSpace(adsPageOrigin) && !corsOrigins.Contains(adsPageOrigin, StringComparer.OrdinalIgnoreCase))
{
    corsOrigins = [.. corsOrigins, adsPageOrigin];
}

if (!useDevelopmentAuth)
{
    if (string.IsNullOrWhiteSpace(authTokenOptions.Issuer)
        || string.IsNullOrWhiteSpace(authTokenOptions.Audience)
        || string.IsNullOrWhiteSpace(authTokenOptions.AccessTokenSigningKey)
        || authTokenOptions.AccessTokenSigningKey.Length < AuthTokenOptions.MinimumSigningKeyLength
        || string.IsNullOrWhiteSpace(authTokenOptions.RefreshTokenSigningKey)
        || authTokenOptions.RefreshTokenSigningKey.Length < AuthTokenOptions.MinimumSigningKeyLength
        || authTokenOptions.AccessTokenLifetime <= TimeSpan.Zero
        || authTokenOptions.RefreshTokenLifetime <= TimeSpan.Zero
        || authTokenOptions.OtpLifetime <= TimeSpan.Zero
        || string.IsNullOrWhiteSpace(authTokenOptions.AuthenticatorIssuer))
    {
        throw new InvalidOperationException(
            "Configure AuthTokens:Issuer/AuthTokens:Audience/AuthTokens:AccessTokenSigningKey/AuthTokens:RefreshTokenSigningKey " +
            "(32+ chars), AuthTokens:AccessTokenLifetime/AuthTokens:RefreshTokenLifetime/AuthTokens:OtpLifetime, and AuthTokens:AuthenticatorIssuer for first-party auth.");
    }
}

if (!builder.Environment.IsDevelopment())
{
    ProductionProviderSafetyValidator.Validate(builder.Configuration, builder.Environment.IsDevelopment());

    if (brevoOptions.Enabled)
    {
        // Brevo ApiKey/from/template values are runtime-rotatable. They are
        // validated by BrevoEmailSender after IRuntimeSettingsProvider merges
        // DB overrides with env/appsettings fallbacks.
    }
    else if (!smtpOptions.Enabled
        || string.IsNullOrWhiteSpace(smtpOptions.Host)
        || smtpOptions.Port <= 0
        || !smtpOptions.EnableSsl
        || string.IsNullOrWhiteSpace(smtpOptions.FromEmail))
    {
        throw new InvalidOperationException(
            "Configure either Brevo:Enabled=true with Brevo API settings, or Smtp:Enabled=true, Smtp:Host, Smtp:Port, Smtp:EnableSsl=true, Smtp:Username, Smtp:Password, and Smtp:FromEmail outside the Development environment. For Brevo SMTP relay, use smtp-relay.brevo.com, the Brevo login, and the Brevo SMTP key.");
    }

    if (!Uri.TryCreate(platformOptions.PublicApiBaseUrl, UriKind.Absolute, out _))
    {
        throw new InvalidOperationException("Platform:PublicApiBaseUrl must be configured as an absolute URL outside the Development environment.");
    }

    if (externalAuthEnabled && !Uri.TryCreate(platformOptions.PublicWebBaseUrl, UriKind.Absolute, out _))
    {
        throw new InvalidOperationException("Platform:PublicWebBaseUrl must be configured as an absolute URL when external authentication is enabled.");
    }

    if (!Uri.TryCreate(billingOptions.CheckoutBaseUrl, UriKind.Absolute, out _))
    {
        throw new InvalidOperationException("Billing:CheckoutBaseUrl must be configured as an absolute URL outside the Development environment.");
    }

    if (billingOptions.AllowSandboxFallbacks)
    {
        throw new InvalidOperationException("Billing:AllowSandboxFallbacks must be false outside the Development environment.");
    }

    // Stripe secret/webhook/success/cancel values are runtime-rotatable. They
    // are validated by StripeGateway after IRuntimeSettingsProvider merges DB
    // overrides with env/appsettings fallbacks.
}

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = storageOptions.MaxUploadBytes > 0 ? storageOptions.MaxUploadBytes : 25L * 1024 * 1024;
});

// Per-process, short-lived (15 s) cache of per-user state read on every request (JWT account
// liveness, entitlement snapshot, freeze state). Owner-approved 2026-10-05. The interceptor
// evicts a user's entries after every committed EF save that changes what they derive from, so
// in-process writes are visible immediately; other processes and bulk SQL are bounded by the TTL.
// Kill switches: Performance:UserStateCache:Enabled=false (restart) or the `user_state_cache`
// feature flag set to disabled (runtime, ~30 s). See docs/ops/user-state-cache.md.
builder.Services.Configure<UserStateCacheOptions>(builder.Configuration.GetSection(UserStateCacheOptions.SectionName));
builder.Services.AddSingleton<UserStateCache>();
builder.Services.AddSingleton<UserStateInvalidationInterceptor>();
builder.Services.AddHostedService<UserStateCacheSwitchWorker>();

// Admin-configurable backend tunables (owner directive 2026-10-23): one in-memory snapshot per process, refreshed every 20 s.
builder.Services.AddSingleton<OetLearner.Api.Services.TunableConfig.ITunableStore, OetLearner.Api.Services.TunableConfig.TunableStore>();
builder.Services.AddHostedService<OetLearner.Api.Services.TunableConfig.TunableRefreshWorker>();

builder.Services.AddDbContext<LearnerDbContext>((serviceProvider, options) =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var environment = serviceProvider.GetRequiredService<IWebHostEnvironment>();
    var resolvedConnectionString = DatabaseConfiguration.ResolveConnectionString(configuration, environment.IsDevelopment());
    DatabaseConfiguration.ConfigureDbContext(options, resolvedConnectionString);
    options.AddInterceptors(serviceProvider.GetRequiredService<UserStateInvalidationInterceptor>());
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddProblemDetails();
var dataProtectionKeyPath = Path.IsPathRooted(storageOptions.LocalRootPath)
    ? Path.Combine(storageOptions.LocalRootPath, ".data-protection")
    : Path.Combine(builder.Environment.ContentRootPath, storageOptions.LocalRootPath, ".data-protection");
Directory.CreateDirectory(dataProtectionKeyPath);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyPath))
    .SetApplicationName("OET Prep");
if (enableSwagger)
{
    builder.Services.AddSwaggerGen();
    builder.Services.AddOpenApi();
}

builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
builder.Services.Configure<AuthTokenOptions>(builder.Configuration.GetSection(AuthTokenOptions.SectionName));
builder.Services.Configure<BrevoOptions>(builder.Configuration.GetSection(BrevoOptions.SectionName));
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.SectionName));
builder.Services.Configure<BootstrapOptions>(builder.Configuration.GetSection("Bootstrap"));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.Configure<PlatformOptions>(builder.Configuration.GetSection("Platform"));
builder.Services.Configure<BillingOptions>(builder.Configuration.GetSection("Billing"));
builder.Services.Configure<ExternalAuthOptions>(builder.Configuration.GetSection(ExternalAuthOptions.SectionName));
builder.Services.Configure<AiProviderOptions>(builder.Configuration.GetSection(AiProviderOptions.SectionName));
builder.Services.Configure<WebPushOptions>(builder.Configuration.GetSection(WebPushOptions.SectionName));
builder.Services.Configure<NotificationProofHarnessOptions>(builder.Configuration.GetSection(NotificationProofHarnessOptions.SectionName));
builder.Services.Configure<PasswordPolicyOptions>(builder.Configuration.GetSection("PasswordPolicy"));
builder.Services.Configure<OetLearner.Api.Configuration.DeviceAttestationOptions>(builder.Configuration.GetSection(OetLearner.Api.Configuration.DeviceAttestationOptions.SectionName));
builder.Services.Configure<SpeakingComplianceOptions>(builder.Configuration.GetSection("Speaking:Compliance"));
builder.Services.Configure<SpeakingGradingOptions>(builder.Configuration.GetSection(SpeakingGradingOptions.SectionName));
builder.Services.Configure<SpeakingLiveAdmissionOptions>(builder.Configuration.GetSection(SpeakingLiveAdmissionOptions.SectionName));
builder.Services.Configure<SpeakingAudioAssessmentOptions>(builder.Configuration.GetSection(SpeakingAudioAssessmentOptions.SectionName));
builder.Services.Configure<OetLearner.Api.Configuration.LiveKitOptions>(builder.Configuration.GetSection(OetLearner.Api.Configuration.LiveKitOptions.SectionName));
builder.Services.Configure<OetLearner.Api.Configuration.LiveVoiceOptions>(builder.Configuration.GetSection(OetLearner.Api.Configuration.LiveVoiceOptions.SectionName));
builder.Services.Configure<OetLearner.Api.Configuration.FeatureFlagOptions>(builder.Configuration.GetSection(OetLearner.Api.Configuration.FeatureFlagOptions.SectionName));
// TypeSafe SystemOne (Jev) judgment calls — direct, non-gateway; see
// Services/Ai/TypeSafe/. Enabled=false by default; the key exists only in
// the VPS env (TypeSafe__ApiKey), never in a tracked file or client bundle.
builder.Services.Configure<OetLearner.Api.Configuration.TypeSafeOptions>(builder.Configuration.GetSection(OetLearner.Api.Configuration.TypeSafeOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
// No backplane (AddStackExchangeRedis/AddAzureSignalR) is configured — every
// Clients.Group(...)/Clients.User(...) send only reaches connections held by THIS
// process. That's safe only because scripts/deploy/rollout-release.sh and
// auto-deploy-ghcr.sh always cut over to a single active blue/green upstream
// (api-bluegreen.conf.template selects exactly one of learner-api-blue/-green at a
// time — blue and green are never both live simultaneously). If that ever changes to
// true rolling/canary traffic-splitting, or a replica count >1 is added behind a real
// load balancer, group/user sends would silently stop reaching some connections with
// no exception or log — add a Redis backplane before making that change.
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize =
        OetLearner.Api.Services.Conversation.ConversationRealtimeTransportLimits.MaximumReceiveMessageBytes;
    // Keep under Nginx Proxy Manager's default 60s proxy_read_timeout to prevent 504s
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    // Default of 1 means a CancelTurn invocation queues behind an in-flight
    // StartTurn on the same connection (StartTurn streams manually via
    // Clients.Caller.SendAsync rather than returning IAsyncEnumerable, so it
    // isn't exempt as a "streaming hub method"). Raise to 2 so Cancel can run
    // concurrently with the turn it's meant to interrupt.
    options.MaximumParallelInvocationsPerClient = 2;
});
builder.Services.AddSingleton<IWebPushDispatcher, WebPushDispatcher>();
builder.Services.AddHttpClient<IMobilePushDispatcher, MobilePushDispatcher>();

// Placement test: native General English Placement Assessment engine
// The engine (formerly the private GEPA service) now runs inside this API:
// item bank, adaptive routing, scoring, recordings and result reports. There is
// no separate service, base URL or service token any more (GEPA_ENGINE_BASE_URL
// and GEPA_SERVICE_TOKEN are ignored if still set).
builder.Services.AddPlacementEngine();
builder.Services.AddScoped<OetLearner.Api.Services.Placement.PlacementGateway>();
    // IAM-01 / OWASP Password Storage Cheat Sheet: PBKDF2-HMAC-SHA512 at >= 220,000
    // iterations, via Pbkdf2Sha512PasswordHasher (Identity v3 blob format, PRF-tagged —
    // existing stock-hasher hashes keep verifying and migrate to the SHA-512 profile on
    // the next successful sign-in through AuthService's SuccessRehashNeeded handling).
    // PasswordHasherPolicy is the single source of truth; CI pins the profile
    // (PasswordHasherPolicyTests).
    builder.Services.AddSingleton<IPasswordHasher<ApplicationUserAccount>>(
        OetLearner.Api.Security.PasswordHasherPolicy.CreateHasher<ApplicationUserAccount>());
builder.Services.AddSingleton<AuthTokenService>();
builder.Services.AddHttpClient<IExternalIdentityProviderClient, ExternalIdentityProviderClient>();
builder.Services.AddSingleton<ExternalAuthTicketService>();
if (brevoOptions.Enabled)
{
    builder.Services.AddHttpClient<BrevoEmailSender>((serviceProvider, client) =>
    {
        var configuredBrevoOptions = serviceProvider.GetRequiredService<IOptions<BrevoOptions>>().Value;
        client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(configuredBrevoOptions.BaseUrl) ? "https://api.brevo.com/v3" : configuredBrevoOptions.BaseUrl);
    })
    // NO automatic retries here. Brevo accepts a send and can still deliver it
    // after our client times out — retrying then produces the SAME email two or
    // three times in the student's inbox (the duplicate-OTP bug). A failed send
    // is recoverable instead: EmailOtpService persists SentAt == null and the
    // next request completes that send, so at most one email ever leaves.
    ;
    builder.Services.AddTransient<IEmailSender, BrevoEmailSender>();
    builder.Services.AddHttpClient<IBrevoTransactionalMailbox, BrevoTransactionalMailbox>((serviceProvider, client) =>
    {
        var configuredBrevoOptions = serviceProvider.GetRequiredService<IOptions<BrevoOptions>>().Value;
        client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(configuredBrevoOptions.BaseUrl) ? "https://api.brevo.com/v3" : configuredBrevoOptions.BaseUrl);
        client.Timeout = TimeSpan.FromSeconds(20);
    });
}
else
{
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
    builder.Services.AddSingleton<IBrevoTransactionalMailbox, DisabledBrevoTransactionalMailbox>();
}
builder.Services.AddScoped<EmailDeliveryMailboxService>();
builder.Services.AddScoped<EmailOtpService>();
builder.Services.AddHttpClient<IFirebaseSmsOtpClient, FirebaseSmsOtpClient>(client =>
{
    client.BaseAddress = new Uri("https://identitytoolkit.googleapis.com/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<IOtpDeliveryOrchestrator, OtpDeliveryOrchestrator>();
builder.Services.AddHttpContextAccessor();
// Security spec §4.4: machine-generated security telemetry (auth lifecycle,
// session/device/playback/risk events). Uses its own DB scope per write —
// see SecurityEventLogger's class doc for why.
builder.Services.AddScoped<ISecurityEventLogger, SecurityEventLogger>();
builder.Services.AddScoped<ISessionRevocationService, SessionRevocationService>();
builder.Services.AddScoped<ISignInRiskService, SignInRiskService>();
builder.Services.AddScoped<ITrustedDeviceService, TrustedDeviceService>();
// Spec §3.3 — optional IPinfo Core/Plus/Max privacy/network intelligence.
// The service stays fail-open until an encrypted token is configured at runtime.
builder.Services.AddHttpClient(IpinfoIpIntelligenceService.HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://api.ipinfo.io/");
    client.Timeout = TimeSpan.FromSeconds(3);
});
// Owner brief 10 Dec 2026: ProxyCheck.io (free tier) is the provider for the one-time Free Trial. Its key travels in the query string, so
// the named client has every logger removed (no request URL ever reaches a log line). The routing service picks off/ipinfo/proxycheck per call.
builder.Services.AddHttpClient(ProxycheckIpIntelligenceService.HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://proxycheck.io/");
    client.Timeout = TimeSpan.FromSeconds(4);
}).RemoveAllLoggers();
builder.Services.AddHttpClient(TurnstileVerifier.HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://challenges.cloudflare.com/");
    client.Timeout = TimeSpan.FromSeconds(8);
}).RemoveAllLoggers();
builder.Services.AddScoped<ITurnstileVerifier, TurnstileVerifier>();
builder.Services.AddScoped<IpinfoIpIntelligenceService>();
builder.Services.AddScoped<ProxycheckIpIntelligenceService>();
builder.Services.AddScoped<IIpIntelligenceService, RoutingIpIntelligenceService>();
// Spec §4.2 learner verified-email gate (toggle-backed, see EmailVerifiedGate.cs).
builder.Services.AddScoped<IAuthorizationHandler, EmailVerifiedRequirementHandler>();
// Owner Agent Console: unlock-related 403s get a { code, message } body; everything
// else (incl. the email-verified gate) is handled by the existing result handler.
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler>(
    _ => new OwnerAgentAuthorizationResultHandler(new EmailVerifiedAuthorizationResultHandler()));
builder.Services.AddScoped<AuthService>();
// Owner Agent Console (agent-console/CONTRACT.md §5): env-only OwnerAgent options,
// owner/unlock authorization handler, unlock + step-up tickets, hash-chained audit,
// sidecar typed HttpClient. No hosted services.
builder.Services.AddOwnerAgentConsole(builder.Configuration);
// Admin tunable: the console can only be switched OFF from the admin page (never on); inherit keeps OwnerAgent:Enabled.
builder.Services.PostConfigure<OwnerAgentOptions>(o =>
{
    if (string.Equals(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftOwnerConsoleSwitch.Value, "off", StringComparison.OrdinalIgnoreCase)) o.Enabled = false;
});
// HIBP breach-check client. User-Agent is required by the HIBP API; anything
// identifying your app is acceptable. Timeout is short because breach-check
// failure is fail-open (we do not want HIBP hiccups to block sign-ups).
builder.Services.AddHttpClient(PasswordPolicyService.HibpHttpClientName, client =>
{
    var pwOptions = builder.Configuration.GetSection("PasswordPolicy").Get<PasswordPolicyOptions>() ?? new PasswordPolicyOptions();
    client.BaseAddress = new Uri(pwOptions.BreachApiBaseUrl);
    client.Timeout = pwOptions.BreachApiTimeout;
    client.DefaultRequestHeaders.Add("User-Agent", "OetLearner-PasswordPolicy");
    client.DefaultRequestHeaders.Add("Add-Padding", "true");
});
builder.Services.AddScoped<PasswordPolicyService>();
builder.Services.AddScoped<ExternalAuthService>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Candidates.AppleIdentityClient>();
builder.Services.AddScoped<OetLearner.Api.Services.Candidates.AppleSignInStore>();
builder.Services.AddSingleton<OetLearner.Api.Services.Candidates.CandidatePresenceTracker>();
builder.Services.AddScoped<OetLearner.Api.Services.Candidates.CandidateDirectoryService>();
builder.Services.AddScoped<OetLearner.Api.Services.Candidates.CandidateProfileService>();
builder.Services.AddSingleton<CookieBackedAuthCsrfGuard>();

if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("Frontend", policy =>
        {
            policy
                .WithOrigins(corsOrigins)
                .AllowAnyHeader()
                .WithMethods("GET", "POST", "PATCH", "PUT", "DELETE", "OPTIONS")
                // GET /v1/papers returns a bare array and carries its continuation here; a
                // cross-origin browser can only read these if they are exposed.
                // The Command Centre export downloads also carry their file name and the fingerprint of the exact exported text.
                .WithExposedHeaders("X-Has-More", "X-Next-Cursor", "Content-Disposition", "X-Aicc-Fingerprint", "X-Aicc-Build-Id")
                .AllowCredentials();
        });
    });
}

// Security spec §3.3 hardening: trusting X-Forwarded-For unconditionally lets any
// internet client spoof their IP, which corrupts every IP-based session/risk record.
// Only the reverse proxy hop(s) actually in front of this API on the VPS are trusted;
// everything else falls through to the raw connection's RemoteIpAddress. Configurable
// via "Proxy:KnownNetworks" (CIDR strings) so this can be adjusted without code changes
// if the deploy topology changes; defaults cover loopback + the docker bridge subnets
// used by the blue/green stack on the same host.
var knownNetworksAdmin = OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftProxyKnownNetworks.Value.Where(c => System.Net.IPNetwork.TryParse(c, out _)).ToArray();
var knownNetworksConfig = knownNetworksAdmin.Length > 0
    ? knownNetworksAdmin
    : builder.Configuration.GetSection("Proxy:KnownNetworks").Get<string[]>()
      ?? new[] { "127.0.0.1/8", "::1/128", "172.16.0.0/12", "10.0.0.0/8" };
// ForwardLimit caps how many right-hand hops may be popped, and is the only
// thing stopping a caller-supplied left-hand entry from being adopted — the
// KnownIPNetworks check cannot help there, because a forged public IP is never
// "known" and the walk would stop only AFTER taking it. It therefore has to
// match the real hop count exactly, and that count differs per environment:
// production is NPM -> oet-web nginx -> web container (2 appended hops, since
// the Next.js proxy forwards headers with fetch() and appends nothing), while
// staging has no nginx router and so has one hop fewer. Configurable via
// "Proxy:ForwardLimit" so the topology can change without a code edit.
var forwardLimitAdmin = OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftProxyForwardLimit.Value;
var forwardLimitConfig = forwardLimitAdmin > 0 ? forwardLimitAdmin : builder.Configuration.GetValue<int?>("Proxy:ForwardLimit") ?? 2;
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    options.ForwardLimit = forwardLimitConfig > 0 ? forwardLimitConfig : 2;
    foreach (var cidr in knownNetworksConfig)
    {
        if (System.Net.IPNetwork.TryParse(cidr, out var network))
        {
            options.KnownIPNetworks.Add(network);
        }
    }
});

builder.Services.AddRateLimiter(options =>
{
    // Per-user request ceilings (fixed 1-minute window). Raised well above the
    // old prod values (100 read / 30 write) so admins can run legitimate bulk
    // content operations (e.g. uploading the full Materials library) without
    // being throttled. Auth brute-force is protected separately by the dedicated
    // "AuthBruteforce" limiter, so this does not weaken login protection.
    // Permit counts below are admin-editable tunables (Admin > Settings > All backend tunables, area "Security"); each is read inside
    // the partition factory so a change applies to every new window without a restart. Development keeps its generous test headroom.
    var rlDev = builder.Environment.IsDevelopment();
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        // A refused request leaves no other trace (the endpoint never ran), so it is logged here: this is how an upload the
        // per-user live-voice limiter turned away shows up when "attempted" is counted against "stored". The endpoint's name, not the
        // raw path, which can carry identifiers.
        context.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("RateLimiter").LogWarning(
            "Request rejected by a rate limiter: {Method} {Endpoint}.",
            context.HttpContext.Request.Method, context.HttpContext.GetEndpoint()?.DisplayName ?? "(unknown endpoint)");
        context.HttpContext.Response.ContentType = "application/problem+json";
        await context.HttpContext.Response.WriteAsync(
            JsonSupport.Serialize(new { code = "rate_limited", message = "Too many requests. Please try again later.", retryable = true }),
            ct);
    };
    options.AddPolicy("PerUser", httpContext =>
    {
        var userId = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous"
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlPerUserPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    options.AddPolicy("PerUserWrite", httpContext =>
    {
        var userId = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous"
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"write-{userId}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlPerUserWritePerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    // Caps SignalR hub negotiate/connect frequency per account. Unlike ordinary API
    // requests, MapHub has no other rate limiting at all — a compromised or buggy
    // client stuck in a reconnect loop could otherwise hammer the negotiate endpoint
    // unthrottled. 30/min comfortably covers legitimate reconnect storms (flaky
    // network, several tabs/devices reconnecting after a deploy cutover).
    options.AddPolicy("HubConnect", httpContext =>
    {
        var userId = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous"
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        // Long polling consumes one HTTP request for each streamed batch, not just
        // connection establishment. Keep negotiations capped while giving assistant
        // transport its own bounded bucket, separate from the other hubs.
        if (httpContext.Request.Path.StartsWithSegments("/v1/ai-assistant/hub")
            && !httpContext.Request.Path.Value!.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase))
            return RateLimitPartition.GetFixedWindowLimiter($"assistant-transport-{userId}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAssistantTransportPerMin.Value,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
        return RateLimitPartition.GetFixedWindowLimiter($"hub-connect-{userId}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlHubConnectPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    // Owner Agent Console hub: long-polling-only, so every poll counts against the
    // limiter; it gets its own per-account bucket (see OwnerAgentPolicies.HubRateLimit).
    options.AddOwnerAgentHubRateLimit();
    options.AddPolicy("AiCredentialValidate", httpContext =>
    {
        // Tight limit: this endpoint pings external providers and costs us
        // reputation + rate-limit budget if abused. See §8 of the policy.
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ai-validate-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiValidatePerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });
    // W3 cost-bearing AI limits. The blanket PerUser 5000/min stays on
    // non-AI routes; these named policies are applied per endpoint.
    options.AddPolicy("AiScoring", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ai-scoring-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiScoringPerWindow.Value,
            Window = TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiScoringWindowSeconds.Value),
            // Queue a small number of waiters instead of hard-rejecting with 429. A hanging
            // or retried grading submit must WAIT for a slot, not surface "Too many requests"
            // to the candidate (production 30 Sep 2026: a candidate's retry after a stalled
            // grade hit this limiter and showed a raw 429). Still bounded — PermitLimit 2/min
            // plus a short queue keeps the anti-abuse ceiling intact.
            QueueLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiScoringQueue.Value,
            QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst,
        });
    });
    options.AddPolicy("AiInteractive", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ai-interactive-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiInteractivePerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });
    options.AddPolicy("AiInteractiveDay", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ai-interactive-day-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiInteractivePerDay.Value,
            Window = TimeSpan.FromDays(1),
            QueueLimit = 0,
        });
    });
    options.AddPolicy("AiLiveSpeaking", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetConcurrencyLimiter($"ai-live-speaking-{key}", _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiLiveSpeakingConcurrent.Value,
            QueueLimit = 0,
        });
    });
    options.AddPolicy("AiAdminGeneration", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetConcurrencyLimiter($"ai-admin-gen-{key}", _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiAdminGenConcurrent.Value,
            QueueLimit = 0,
        });
    });
    options.AddPolicy("AiAdminGenerationDay", httpContext =>
    {
        var key = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"ai-admin-gen-day-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAiAdminGenPerDay.Value,
            Window = TimeSpan.FromDays(1),
            QueueLimit = 0,
        });
    });
    // Tighter policy for anonymous auth endpoints to mitigate credential stuffing,
    // OTP bombing, and account-enumeration probes. Partitioned by IP because callers
    // are unauthenticated; users behind NAT share a bucket. Raised generously (10 -> 100)
    // after real users on shared/NAT'd networks (e.g. hospital or clinic WiFi) were
    // getting false-positive 429s during normal sign-in/OTP-verify flows.
    // Dev/test gets headroom so the E2E matrix doesn't false-positive.
    options.AddPolicy("AuthBruteforce", httpContext =>
    {
        var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"auth-brute-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 500 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAuthBrutePerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    // /v1/auth/refresh is hit by legitimate already-authenticated sessions on
    // every hard navigation (the SPA does not persist access tokens to
    // localStorage for security). Sharing the AuthBruteforce bucket with
    // sign-in/register starves real users behind NAT and trips 429s during
    // multi-tab use. Single-use refresh-token rotation already provides the
    // anti-replay guarantee, so a higher limit here is safe.
    options.AddPolicy("AuthRefresh", httpContext =>
    {
        var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"auth-refresh-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 500 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAuthRefreshPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    options.AddPolicy("DevicePairingRedeem", httpContext =>
    {
        var key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"device-pair-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 100 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlDevicePairingPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    options.AddPolicy("PaymentVelocity", httpContext =>
    {
        var userId = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous"
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"payment-velocity-{userId}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 200 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlPaymentVelocityPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    // Email-or-phone OTP throttle. Handlers set context.Items["otp_email"] and,
    // when Firebase SMS is used, context.Items["otp_phone"]. Existing email
    // handlers set Items inside the handler; ASP.NET evaluates the limiter
    // against that request context.
    options.AddPolicy("AuthOtpSend", httpContext =>
    {
        var key = (httpContext.Items["otp_email"] as string)
            ?? (httpContext.Items["otp_phone"] as string)
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"auth-otp-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 100 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlAuthOtpSendPerHour.Value,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0
        });
    });

    // Writing Module V2 rate-limit policies (spec §27.21)
    // The free vs paid distinction is driven by the `subscription_tier` JWT
    // claim (see the "writing-submissions" policy below): paid learners get the
    // higher budget, everyone else the free budget. Endpoints attach one policy;
    // the limiter itself picks the bucket per-request from the claim.
    static string ResolveWritingUserKey(HttpContext httpContext)
        => httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous"
            : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Writing submissions (and human-graded mocks) share one daily budget that
    // scales with the learner's plan: paid subscribers get a much higher cap than
    // free users. The plan is read from the `subscription_tier` JWT claim
    // (AuthTokenService) so the limiter needs no DB hit; an absent/empty/"free"
    // tier falls through to the free bucket (safe default). Previously the
    // endpoints were pinned to a free-only policy with NO paid bump ever wired up,
    // so paying users were wrongly throttled to the free daily cap and hit
    // "Too many requests" after only a handful of submissions.
    options.AddPolicy("writing-submissions", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        var tier = httpContext.User.FindFirst("subscription_tier")?.Value?.ToLowerInvariant();
        var isPaid = tier is "paid" or "premium" or "pro" or "sponsor" or "trial";
        var permit = isPaid
            ? (rlDev ? 3000 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingSubmissionsPaidPerDay.Value)
            : (rlDev ? 500 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingSubmissionsFreePerDay.Value);
        return RateLimitPartition.GetSlidingWindowLimiter(
            $"writing-sub-{(isPaid ? "paid" : "free")}-{key}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permit,
                Window = TimeSpan.FromDays(1),
                SegmentsPerWindow = 24,
                QueueLimit = 0,
            });
    });

    // Coach: 1 hint per 30 seconds per session. Partition key includes the
    // sessionId pulled from the request body header (handler sets it on
    // HttpContext.Items["writing_coach_session"] before the limiter runs).
    options.AddPolicy("writing-coach", httpContext =>
    {
        var userKey = ResolveWritingUserKey(httpContext);
        var sessionKey = (httpContext.Items["writing_coach_session"] as string) ?? userKey;
        return RateLimitPartition.GetFixedWindowLimiter($"writing-coach-{userKey}-{sessionKey}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 200 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingCoachPer30s.Value,
            Window = TimeSpan.FromSeconds(30),
            QueueLimit = 0,
        });
    });

    options.AddPolicy("writing-drills", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter($"writing-drills-{key}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 500 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingDrillsPerMin.Value,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });

    options.AddPolicy("writing-ocr-free", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        return RateLimitPartition.GetSlidingWindowLimiter($"writing-ocr-free-{key}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 200 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingOcrFreePerDay.Value,
            Window = TimeSpan.FromDays(1),
            SegmentsPerWindow = 24,
            QueueLimit = 0,
        });
    });

    // Paper-Based Writing page uploads (learner + anonymous phone handoff): the partition is the learner, or the IP for the
    // token-only phone page. A letter is at most a handful of pages, with retakes; 60 per 10 minutes is generous for a
    // real candidate and refuses a scripted flood.
    options.AddPolicy("writing-paper-upload", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        return RateLimitPartition.GetSlidingWindowLimiter($"writing-paper-upload-{key}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 500 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingPaperUploadPer10Min.Value,
            Window = TimeSpan.FromMinutes(10),
            SegmentsPerWindow = 10,
            QueueLimit = 0,
        });
    });

    // The phone page polls its state and re-fetches thumbnails: a roomier bucket than uploads.
    options.AddPolicy("writing-paper-handoff-read", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        return RateLimitPartition.GetSlidingWindowLimiter($"writing-paper-handoff-read-{key}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 3000 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingPaperHandoffReadPer10Min.Value,
            Window = TimeSpan.FromMinutes(10),
            SegmentsPerWindow = 10,
            QueueLimit = 0,
        });
    });

    options.AddPolicy("writing-ocr-paid", httpContext =>
    {
        var key = ResolveWritingUserKey(httpContext);
        return RateLimitPartition.GetSlidingWindowLimiter($"writing-ocr-paid-{key}", _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rlDev ? 1000 : OetLearner.Api.Services.TunableConfig.Tunables.SecurityRlWritingOcrPaidPerDay.Value,
            Window = TimeSpan.FromDays(1),
            SegmentsPerWindow = 24,
            QueueLimit = 0,
        });
    });
});

var defaultAuthScheme = useDevelopmentAuth ? HybridDevelopmentAuthScheme : JwtBearerDefaults.AuthenticationScheme;

void ConfigureJwtBearer(JwtBearerOptions options)
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = authTokenOptions.Issuer,
        ValidAudience = authTokenOptions.Audience,
        NameClaimType = ClaimTypes.NameIdentifier,
        RoleClaimType = ClaimTypes.Role,
        // L1 (security): default ClockSkew is 5 minutes. Our access tokens are
        // short-lived (~15m) and the fleet is NTP-synced, so tighten to 60s
        // to reduce the window in which a revoked/expired token is still
        // accepted.
        ClockSkew = TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftJwtClockSkewSeconds.Value),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authTokenOptions.AccessTokenSigningKey!))
    };

    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            // Remote-worker node tokens (orw1_...), fleet-service credentials (ofs1_...), and recording-client credentials (orc1_...)
            // are NOT JWTs (they carry no dot). Skip JwtBearer parsing so their own handlers validate them without log noise.
            var authHeader = context.Request.Headers.Authorization.ToString();
            if (OetLearner.Api.Services.RemoteJobs.RemoteTokenFormat.LooksLikeRemoteToken(authHeader)
                || OetLearner.Api.Domain.RecordingTokenFormat.LooksLikeRecordingClientToken(authHeader))
            {
                context.NoResult();
                return Task.CompletedTask;
            }

            var accessToken = context.Request.Query["access_token"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(accessToken)
                && (context.HttpContext.Request.Path.StartsWithSegments("/v1/notifications/hub")
                    || context.HttpContext.Request.Path.StartsWithSegments("/v1/conversations/hub")
                    || context.HttpContext.Request.Path.StartsWithSegments("/v1/mocks/live-room/hub")
                    || context.HttpContext.Request.Path.StartsWithSegments("/hubs/writing-submissions")
                    || context.HttpContext.Request.Path.StartsWithSegments("/hubs/writing-today")
                    || context.HttpContext.Request.Path.StartsWithSegments("/hubs/writing-coach")
                    || context.HttpContext.Request.Path.StartsWithSegments("/ws/writing/coach")))
            {
                context.Token = accessToken;
            }

            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var authAccountId = principal?.FindFirst(AuthTokenService.AuthAccountIdClaimType)?.Value;
            if (string.IsNullOrWhiteSpace(authAccountId))
            {
                context.Fail("auth_account_id_required");
                return;
            }

            await using var scope = context.HttpContext.RequestServices.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
            var securityEventLogger = scope.ServiceProvider.GetRequiredService<ISecurityEventLogger>();

            // Revoked refresh-token families must reject their access tokens
            // too. This is required for explicit admin role/session removal,
            // independently of the optional single-active-session setting.
            // The check is keyed on the refresh-token FAMILY (survives
            // rotation), not "sid" (changes every refresh).
            var sessionFamilyClaim = principal?.FindFirst(AuthTokenService.SessionFamilyClaimType)?.Value;
            var sessionFamilyId = Guid.TryParse(sessionFamilyClaim, out var parsedFamilyId)
                ? parsedFamilyId
                : (Guid?)null;

            // Recording sessions bypass UserStateCache so revoke is immediate and expiry hits at the exact timestamp (no skew grace).
            var isRecordingClaim = string.Equals(
                principal?.FindFirst(OetLearner.Api.Domain.RecordingSessionClaims.IsRecording)?.Value,
                "true",
                StringComparison.Ordinal);
            var recordingSessionClaim = principal?.FindFirst(OetLearner.Api.Domain.RecordingSessionClaims.RecordingSessionId)?.Value;
            var recordingSessionId = Guid.TryParse(recordingSessionClaim, out var parsedRecId)
                ? parsedRecId
                : (Guid?)null;
            if (isRecordingClaim || recordingSessionId.HasValue)
            {
                if (!isRecordingClaim || !recordingSessionId.HasValue || !sessionFamilyId.HasValue)
                {
                    context.Fail("recording_session_invalid");
                    return;
                }

                var recRow = await db.RecordingSessions.AsNoTracking()
                    .Where(s => s.Id == recordingSessionId.Value)
                    .Select(s => new { s.TargetAuthAccountId, s.SessionFamilyId, s.RevokedAt, s.EndedAt, s.ExpiresAt })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                if (recRow is null
                    || !string.Equals(recRow.TargetAuthAccountId, authAccountId, StringComparison.Ordinal)
                    || recRow.SessionFamilyId != sessionFamilyId.Value
                    || recRow.RevokedAt is not null
                    || recRow.EndedAt is not null)
                {
                    await securityEventLogger.TryLogAsync(
                        authAccountId,
                        SecurityEventKinds.AuthTokenRejected,
                        sessionFamilyId: sessionFamilyId,
                        details: new { reason = "recording_session_revoked", recordingSessionId },
                        cancellationToken: context.HttpContext.RequestAborted);
                    context.Fail("recording_session_revoked");
                    return;
                }

                if (recRow.ExpiresAt <= now)
                {
                    await securityEventLogger.TryLogAsync(
                        authAccountId,
                        SecurityEventKinds.AuthTokenRejected,
                        sessionFamilyId: sessionFamilyId,
                        details: new { reason = "recording_session_expired", recordingSessionId },
                        cancellationToken: context.HttpContext.RequestAborted);
                    context.Fail("recording_session_expired");
                    return;
                }
            }

            // Owner-approved (2026-10-05): a per-process 15 s cache of this liveness row, so a
            // busy learner stops paying one database round trip per request. Only an ACCEPTED
            // state is ever stored (a denial is always re-read), the learner access expiry is
            // compared against the live clock on every request and also caps the entry, and
            // every in-process change to the account / learner / expert / refresh-token rows
            // evicts it (UserStateInvalidationInterceptor). Revocation made by ANOTHER process
            // is visible after at most the TTL. See docs/ops/user-state-cache.md.
            var userStateCache = scope.ServiceProvider.GetRequiredService<UserStateCache>();
            var cacheSubject = UserStateCacheSubjects.AuthAccount(authAccountId);
            var cacheVariant = sessionFamilyId?.ToString("N") ?? "-";
            var cacheReadToken = default(UserStateReadToken);
            JwtAccountState? accountState = null;
            var cacheable = false;
            if (!isRecordingClaim
                && userStateCache.TryGet(UserStateCacheKinds.JwtAccount, cacheSubject, cacheVariant, out JwtAccountState? cachedState)
                && cachedState is not null)
            {
                accountState = cachedState;
            }
            else
            {
                cacheable = !isRecordingClaim && userStateCache.IsEnabled;
                cacheReadToken = userStateCache.BeginRead(cacheSubject);
                var loadedState = await db.ApplicationUserAccounts
                    .AsNoTracking()
                    .Where(account => account.Id == authAccountId)
                    .Select(account => new
                    {
                        account.DeletedAt,
                        account.Role,
                        LearnerIsActive = account.Role != ApplicationUserRoles.Learner
                            || db.Users.Any(learner =>
                                learner.AuthAccountId == account.Id
                                && learner.AccountStatus.ToLower() == "active"),
                        LearnerAccessExpiresAt = account.Role == ApplicationUserRoles.Learner
                            ? db.Users
                                .Where(learner => learner.AuthAccountId == account.Id)
                                .Select(learner => learner.AccessExpiresAt)
                                .SingleOrDefault()
                            : null,
                        ExpertIsActive = account.Role != ApplicationUserRoles.Expert
                            || db.ExpertUsers.Any(expert =>
                                expert.AuthAccountId == account.Id
                                && expert.IsActive),
                        SessionFamilyAlive = sessionFamilyId == null || db.RefreshTokenRecords.Any(token =>
                            token.FamilyId == sessionFamilyId.Value
                            && token.RevokedAt == null
                            && token.ExpiresAt > now)
                    })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                accountState = loadedState is null
                    ? null
                    : new JwtAccountState(
                        loadedState.DeletedAt,
                        loadedState.Role,
                        loadedState.LearnerIsActive,
                        loadedState.LearnerAccessExpiresAt,
                        loadedState.ExpertIsActive,
                        loadedState.SessionFamilyAlive);
            }

            // Called only on the two paths where the token is accepted.
            void RememberAcceptedState(JwtAccountState accepted)
            {
                if (cacheable)
                {
                    userStateCache.Set(
                        UserStateCacheKinds.JwtAccount,
                        cacheSubject,
                        cacheVariant,
                        accepted,
                        cacheReadToken,
                        accepted.LearnerAccessExpiresAt);
                }
            }

            if (accountState is null)
            {
                await securityEventLogger.TryLogAsync(
                    authAccountId,
                    SecurityEventKinds.AuthTokenRejected,
                    sessionFamilyId: sessionFamilyId,
                    details: new { reason = "account_not_found" },
                    cancellationToken: context.HttpContext.RequestAborted);
                context.Fail("account_not_found");
                return;
            }

            if (accountState.DeletedAt is not null)
            {
                await securityEventLogger.TryLogAsync(
                    authAccountId,
                    SecurityEventKinds.AuthTokenRejected,
                    sessionFamilyId: sessionFamilyId,
                    details: new { reason = "account_deleted" },
                    cancellationToken: context.HttpContext.RequestAborted);
                context.Fail("account_deleted");
                return;
            }

            if (sessionFamilyId is not null && !accountState.SessionFamilyAlive)
            {
                await securityEventLogger.TryLogAsync(
                    authAccountId,
                    SecurityEventKinds.AuthTokenRejected,
                    sessionFamilyId: sessionFamilyId,
                    details: new { reason = "session_revoked" },
                    cancellationToken: context.HttpContext.RequestAborted);
                context.Fail("session_revoked");
                return;
            }

            if (string.Equals(accountState.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal))
            {
                if (!accountState.LearnerIsActive)
                {
                    await securityEventLogger.TryLogAsync(
                        authAccountId,
                        SecurityEventKinds.AuthTokenRejected,
                        sessionFamilyId: sessionFamilyId,
                        details: new { reason = "account_suspended" },
                        cancellationToken: context.HttpContext.RequestAborted);
                    context.Fail("account_suspended");
                    return;
                }

                if (accountState.LearnerAccessExpiresAt is { } accessExpiry && accessExpiry <= now)
                {
                    await securityEventLogger.TryLogAsync(
                        authAccountId,
                        SecurityEventKinds.AuthTokenRejected,
                        sessionFamilyId: sessionFamilyId,
                        details: new { reason = "subscription_expired" },
                        cancellationToken: context.HttpContext.RequestAborted);
                    context.Fail("subscription_expired");
                    return;
                }

                RememberAcceptedState(accountState);
                return;
            }

            if (string.Equals(accountState.Role, ApplicationUserRoles.Expert, StringComparison.Ordinal)
                && !accountState.ExpertIsActive)
            {
                await securityEventLogger.TryLogAsync(
                    authAccountId,
                    SecurityEventKinds.AuthTokenRejected,
                    sessionFamilyId: sessionFamilyId,
                    details: new { reason = "account_suspended" },
                    cancellationToken: context.HttpContext.RequestAborted);
                context.Fail("account_suspended");
                return;
            }

            RememberAcceptedState(accountState);
        }
    };
}

var authBuilder = builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = defaultAuthScheme;
    options.DefaultChallengeScheme = defaultAuthScheme;
});

if (useDevelopmentAuth)
{
    authBuilder.AddPolicyScheme(HybridDevelopmentAuthScheme, HybridDevelopmentAuthScheme, options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var authorizationHeader = context.Request.Headers.Authorization.ToString();
            return !string.IsNullOrWhiteSpace(authorizationHeader)
                   && authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? JwtBearerDefaults.AuthenticationScheme
                : DevelopmentAuthHandler.SchemeName;
        };
    });
    authBuilder.AddScheme<AuthenticationSchemeOptions, DevelopmentAuthHandler>(DevelopmentAuthHandler.SchemeName, _ => { });
    authBuilder.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, ConfigureJwtBearer);
}
else
{
    authBuilder.AddJwtBearer(ConfigureJwtBearer);
}

// Remote-worker boundary: two dedicated bearer schemes (per-node token, fleet-service credential), selected EXPLICITLY by the
// RemoteWorkerOnly / FleetServiceOnly policies. Registered only where the routes exist (PostgreSQL, not the ai-worker).
if (remoteJobsPostgres && !oetRunModeIsWorker)
{
    authBuilder.AddScheme<AuthenticationSchemeOptions, RemoteWorkerAuthenticationHandler>(
        OetLearner.Api.Services.RemoteJobs.RemoteWorkerAuth.NodeScheme, _ => { });
    authBuilder.AddScheme<AuthenticationSchemeOptions, FleetServiceAuthenticationHandler>(
        OetLearner.Api.Services.RemoteJobs.RemoteWorkerAuth.FleetScheme, _ => { });
}

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("LearnerOnly", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Learner)
        // Spec §4.2: inert until Security.RequireVerifiedEmailForLearners is
        // flipped on in Runtime Settings — see EmailVerifiedGate.cs.
        .AddRequirements(new EmailVerifiedRequirement()));
    options.AddPolicy("ExpertOnly", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Expert)
        .RequireClaim(AuthTokenService.IsEmailVerifiedClaimType, bool.TrueString.ToLowerInvariant()));
    options.AddPolicy("AdminOnly", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Admin)
        .RequireClaim(AuthTokenService.IsEmailVerifiedClaimType, bool.TrueString.ToLowerInvariant()));
    options.AddPolicy("SponsorOnly", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Sponsor)
        .RequireClaim(AuthTokenService.IsEmailVerifiedClaimType, bool.TrueString.ToLowerInvariant()));
    options.AddPolicy("TeachingStaffOnly", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Expert, ApplicationUserRoles.Admin)
        .RequireClaim(AuthTokenService.IsEmailVerifiedClaimType, bool.TrueString.ToLowerInvariant()));
    options.AddPolicy("RulebookReader", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Learner, ApplicationUserRoles.Expert, ApplicationUserRoles.Admin));
    options.AddPolicy("AiCaller", policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(ApplicationUserRoles.Learner, ApplicationUserRoles.Expert, ApplicationUserRoles.Admin));

    // Granular admin permission policies
    options.AddPolicy("AdminContentRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:read", "system_admin")));
    options.AddPolicy("AdminContentWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:write", "system_admin")));
    options.AddPolicy("AdminContentPublish", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:publish", "system_admin")));
    options.AddPolicy("AdminContentEditorReview", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:editor_review", "content:publish", "system_admin")));
    options.AddPolicy("AdminContentPublisherApproval", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:publisher_approval", "content:publish", "system_admin")));
    options.AddPolicy("AdminContentPublishRequestsRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "content:editor_review", "content:publisher_approval", "content:publish", "system_admin")));
    options.AddPolicy("AdminAssessmentGovernanceRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:governance_read", "system_admin")));
    options.AddPolicy("AdminAssessmentGovernanceWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:governance_write", "system_admin")));
    options.AddPolicy("AdminAssessmentGovernanceApprove", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:governance_approve", "system_admin")));
    options.AddPolicy("AdminAssessmentGovernanceExecute", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:governance_execute", "system_admin")));
    options.AddPolicy("AdminAssessmentResultsRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:results_read", "system_admin")));
    options.AddPolicy("AdminAssessmentResultsWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "assessment:results_write", "system_admin")));
    options.AddPolicy("AdminBillingRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:read", "system_admin")));
    options.AddPolicy("AdminBillingWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:write", "system_admin")));

    // Billing-hardening I-7: granular billing-write policies.
    // PAY-20 (audit §4.7): refunds must NOT be reachable through the legacy
    // billing:write superset — only the dedicated granular permission or the
    // system_admin superuser (which AdminPermissions.All grants the granular
    // permission anyway; naming it here keeps the intent explicit).
    options.AddPolicy("AdminBillingRefundWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:refund_write", "system_admin")));
    // PAY-20 (audit §4.7): money-moving decisions must NOT be reachable through
    // the legacy billing:write superset — only the dedicated granular permission
    // (granted to BillingAdmin) or system_admin.
    options.AddPolicy("AdminBillingMarkPaidWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:mark_paid_write", "system_admin")));
    // Marketing Analytics: viewing and the aggregated (agency) exports are separate from the internal order-level level.
    options.AddPolicy("AdminMarketingAnalyticsRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "marketing:analytics_read", "system_admin")));
    options.AddPolicy("AdminMarketingAnalyticsExport", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "marketing:analytics_export", "system_admin")));
    options.AddPolicy("AdminMarketingAnalyticsInternal", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:read", "system_admin")));
    options.AddPolicy("AdminBillingCatalogWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:catalog_write", "billing:write", "system_admin")));
    options.AddPolicy("AdminBillingSubscriptionWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:subscription_write", "billing:write", "system_admin")));
    options.AddPolicy("AdminFreezeRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:read", "users:read", "system_admin")));
    options.AddPolicy("AdminFreezeWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "billing:write", "users:write", "system_admin")));
    options.AddPolicy("AdminUsersRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "users:read", "system_admin")));
    // Candidate export (owner brief 6 Nov 2026): operational and marketing are separate, and support staff hold neither.
    options.AddPolicy("AdminCandidateExport", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "users:export", "users:export_marketing", "system_admin")));
    options.AddPolicy("AdminCandidateExportOperational", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "users:export", "system_admin")));
    options.AddPolicy("AdminUsersWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "users:write", "system_admin")));
    options.AddPolicy("AdminReviewOps", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "review_ops", "system_admin")));
    options.AddPolicy("AdminQualityAnalytics", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "quality_analytics", "system_admin")));
    options.AddPolicy("AdminAiConfig", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "ai_config", "system_admin")));
    options.AddPolicy("AdminFeatureFlags", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "feature_flags", "system_admin")));
    options.AddPolicy("AdminNotifications", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "notifications", "system_admin")));
    // Webinars: managing events vs. seeing registrants' personal data are separate permissions.
    options.AddPolicy("AdminWebinarsRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "webinars:manage", "webinars:registrants", "system_admin")));
    options.AddPolicy("AdminWebinarsManage", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "webinars:manage", "system_admin")));
    options.AddPolicy("AdminWebinarsRegistrants", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "webinars:registrants", "system_admin")));
    // Mock Exam Centre (owner brief 7 Dec 2026): operations vs. the assessment queues.
    options.AddPolicy("AdminMockExamsRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "mock_exams:manage", "mock_exams:assess", "system_admin")));
    options.AddPolicy("AdminMockExamsManage", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "mock_exams:manage", "system_admin")));
    options.AddPolicy("AdminMockExamsAssess", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "mock_exams:assess", "system_admin")));
    options.AddPolicy("AdminAuditLogs", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "audit_logs", "system_admin")));
    options.AddPolicy("AdminManagePermissions", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "manage_permissions", "system_admin")));
    options.AddPolicy("AdminSecurityRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "security:read", "system_admin")));
    options.AddPolicy("AdminSecurityWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "security:write", "system_admin")));
    options.AddPolicy("AdminRecordingSessions", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "security:recording", "system_admin")));
    options.AddPolicy("AdminCustomerSupportRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "support:ticket_read", "system_admin")));
    options.AddPolicy("AdminCustomerSupportWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "support:ticket_write", "system_admin")));
    options.AddPolicy("AdminSystemAdmin", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "system_admin")));
    // AI Command Centre (spec 12 Nov 2026, section 12 matrix): Reviewer = run reviews and comment; Content Editor = also generate/edit
    // drafts, draft rulebooks, assign voices; approve / publish / activate / licence records are AdminSystemAdmin (Super Admin) only.
    options.AddPolicy("AdminAiccReview", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "aicc:review", "aicc:edit", "system_admin")));
    options.AddPolicy("AdminAiccEdit", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "aicc:edit", "system_admin")));
    options.AddPolicy("AdminLearnerRead", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "learner:read", "system_admin")));
    options.AddPolicy("AdminLearnerWrite", policy => policy
        .RequireAuthenticatedUser().RequireRole("admin")
        .RequireAssertion(ctx => HasAdminPermission(ctx, "learner:write", "system_admin")));
    // Owner Agent Console: "OwnerAgentOwner" (owner, no unlock) and "OwnerAgent"
    // (owner + X-Owner-Agent-Unlock). Owner = admin + email_verified + system_admin +
    // auth_account_id in the env-only OwnerAgent:OwnerAccountIds allow-list.
    options.AddOwnerAgentPolicies();
    // Remote workers: RemoteWorkerOnly (node token) and FleetServiceOnly (fleet-service credential), each on its own scheme.
    options.AddRemoteWorkerPolicies();
});

builder.Services.AddScoped<LearnerService>();
// Records refused discount-code attempts through its own scope (never part of the quote's transaction or change tracker).
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.ICouponAttemptAudit, OetLearner.Api.Services.Billing.CouponAttemptAudit>();
builder.Services.AddScoped<MockService>();
builder.Services.AddScoped<MockBookingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.MockBookingZoomProvisioner>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.MockBookingNotificationService>();
builder.Services.AddScoped<MockBookingRecordingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.Results.IMockSectionResultAdapter,
    OetLearner.Api.Services.Mocks.Results.ReadingMockSectionResultAdapter>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.Results.IMockSectionResultAdapter,
    OetLearner.Api.Services.Mocks.Results.ListeningMockSectionResultAdapter>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.Results.IMockSectionResultAdapter,
    OetLearner.Api.Services.Mocks.Results.LegacyMockSectionResultAdapter>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.Results.MockSectionResultResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.Results.IMockReportAggregationService,
    OetLearner.Api.Services.Mocks.Results.MockReportAggregationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.MockReadinessTrendService>();
builder.Services.AddScoped<OetLearner.Api.Services.Readiness.ReadinessComputationService>();
// One Daily Learning Streak and one performance picture (Dashboard, Progress, Readiness, Study Plan, Sami all read these).
builder.Services.AddScoped<OetLearner.Api.Services.Performance.ILearnerStreakService, OetLearner.Api.Services.Performance.LearnerStreakService>();
builder.Services.AddScoped<OetLearner.Api.Services.Performance.ILearnerPerformanceService, OetLearner.Api.Services.Performance.LearnerPerformanceService>();
builder.Services.AddScoped<OetLearner.Api.Services.Performance.IPracticeOffersService, OetLearner.Api.Services.Performance.PracticeOffersService>();
// Wave 2 service registrations — added by W2-A on behalf of W2-D/E/F.
// W2-A's own services:
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.MockBundleReviewStageService>();
builder.Services.AddScoped<OetLearner.Api.Services.Mocks.MockPassPredictionService>();
// W2-D — Speaking transcription pipeline (ASR adapter).
// Recorded Speaking grading requires the real Whisper adapter. If it is not
// configured, the provider returns an explicit unavailable error and the
// evaluation remains retryable instead of fabricating a transcript.
builder.Services.AddHttpClient("SpeakingWhisperClient");
// TypeSafe SystemOne (Jev) judgment transport. Per-call timeout is applied
// inside TypeSafeJudgmentClient from TypeSafe:TimeoutSeconds (a slow judgment
// is worthless — guard/route calls are latency-sensitive).
builder.Services.AddHttpClient(OetLearner.Api.Services.Ai.TypeSafe.TypeSafeJudgmentClient.HttpClientName);
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.TypeSafe.ITypeSafeJudgmentClient, OetLearner.Api.Services.Ai.TypeSafe.TypeSafeJudgmentClient>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.TypeSafe.ITypeSafeJudgmentService, OetLearner.Api.Services.Ai.TypeSafe.TypeSafeJudgmentService>();
// Phase-1 Writing pilot (guard / route / verify / advisory criteria) — every
// surface behind its own TypeSafe:Writing*Enabled flag, all default OFF.
builder.Services.AddScoped<OetLearner.Api.Services.Ai.TypeSafe.IJevWritingPilot, OetLearner.Api.Services.Ai.TypeSafe.JevWritingPilot>();
// Phase-2 companion retrieval rerank (TypeSafe:CompanionRerankEnabled, OFF).
builder.Services.AddScoped<OetLearner.Api.Services.Ai.TypeSafe.IJevCompanionReranker, OetLearner.Api.Services.Ai.TypeSafe.JevCompanionReranker>();
// Phase-2 conversation advisory (TypeSafe:ConversationAdvisoryEnabled, OFF).
builder.Services.AddScoped<OetLearner.Api.Services.Ai.TypeSafe.IJevConversationAdvisor, OetLearner.Api.Services.Ai.TypeSafe.JevConversationAdvisor>();
// Phase-2 hardening: on startup (only when TypeSafe:Enabled) probe GET
// /v1/models and warn if the pinned model id is not served to this account.
builder.Services.AddHostedService<OetLearner.Api.Services.Ai.TypeSafe.TypeSafeModelPinProbe>();
// Writing AI subscription sidecars (internal HTTP facades over the Claude/Codex
// CLIs). Short timeout — the selector treats an unreachable sidecar as a
// failover signal, so this client must fail fast, not hang.
builder.Services.AddHttpClient("WritingAiSidecar", client => { client.Timeout = TimeSpan.FromSeconds(10); });
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.OpenAiWhisperSpeakingProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingTranscriptionProviderUnavailable>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingTranscriptionProvider>(sp =>
{
    var whisper = sp.GetRequiredService<OetLearner.Api.Services.Speaking.OpenAiWhisperSpeakingProvider>();
    return whisper.IsConfigured
        ? whisper
        : sp.GetRequiredService<OetLearner.Api.Services.Speaking.SpeakingTranscriptionProviderUnavailable>();
});
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingTranscriptionPipeline>();
// Recorder fallback upload for the shared session engine (no live-voice provider).
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSessionRecordingService>();
// RULE_40 tone assessor — consumed by SpeakingTranscriptionEndpoints below.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingToneAssessor,
    OetLearner.Api.Services.Speaking.SpeakingToneAssessor>();
// W2-F — Speaking expert review voice-note service.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingReviewVoiceNoteService>();
// Phase 2 (B.3) — typed Speaking session lifecycle service.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSessionService>();
builder.Services.AddScoped<OetLearner.Api.Services.IFreeTierContentResolver,
    OetLearner.Api.Services.FreeTierContentResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11EvidenceCaptureService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11PersonaService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11AudioCaptureService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11AudioAssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11ReleaseGate>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11AssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11TurnTelemetryService>();
// WS6 — Speaking result-visibility config (§10).
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingResultVisibilityService,
    OetLearner.Api.Services.Speaking.SpeakingResultVisibilityService>();
// Phase 7 (B.8) — Speaking compliance / consent / GDPR erasure service.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingComplianceService>();
// Phase 2 (B.3) — AI-side speaking assessment scorer.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingAiAssessmentService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Speaking.ISpeakingAudioTranscoder, OetLearner.Api.Services.Speaking.FfmpegSpeakingAudioTranscoder>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingAudioEvidenceService, OetLearner.Api.Services.Speaking.SpeakingAudioEvidenceService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingCanonicalAssessmentService,
    OetLearner.Api.Services.Speaking.SpeakingCanonicalAssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingPatientTurnService,
    OetLearner.Api.Services.Speaking.SpeakingPatientTurnService>();
// Native full-duplex AI Speaking voice. Provider keys remain server-side;
// provider failures are surfaced rather than downgraded to text or mocks.
builder.Services.AddHttpClient("LiveVoiceProvider", c =>
{
    c.Timeout = TimeSpan.FromSeconds(20);
});
// Health state is registered everywhere (the ai-worker's hard-stop sweep hangs up provider
// sessions through LiveVoiceService); the probe loop only runs where learners start sessions.
OetLearner.Api.Services.Speaking.LiveVoiceProviderProbe.Register(builder.Services, oetRunModeIsWorker);
builder.Services.AddSingleton<OetLearner.Api.Services.Speaking.LiveVoiceAdvisoryQueue>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.LiveVoiceContentReadinessService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.IOpenAiFundingPool, OetLearner.Api.Services.Speaking.OpenAiFundingPool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IOpenAiPoolRegistry, OetLearner.Api.Services.AiPipeline.OpenAiPoolRegistry>();
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IOpenAiPoolAlerts, OetLearner.Api.Services.AiPipeline.OpenAiPoolAlerts>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.LiveVoiceService>();
// Admin-only preview of the four live-patient voices (owner listening check before approving them).
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.LiveVoicePreviewService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ILiveVoiceProviderSessionCloser>(
    sp => sp.GetRequiredService<OetLearner.Api.Services.Speaking.LiveVoiceService>());
// $0 full-corpus Speaking compatibility harness (admin, rolled back, canned grader).
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingCorpusCompatibilityService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Speaking.LiveVoiceAdvisoryWorker>();
// Live AI Speaking admission control (owner decision 5 Oct 2026): DB-backed FIFO gate in front of the
// credit hold and the clock at exam finish-intro and practice finish-warmup.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingLiveAdmissionService>();
// Read-only admin load snapshot (job queue depth, DB connections by application name, admission counts).
builder.Services.AddScoped<OetLearner.Api.Services.Admin.AdminOpsSnapshotService>();
// Speaking module rebuild (2026-06-11) — two-card exam orchestrator.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingExamService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.MockSpeakingLiveTutorService>();
// Phase 6 (P6) — LiveKit gateway. Production never receives synthetic room
// identifiers or fake tokens. The stub is limited to development/testing;
// an unconfigured production instance fails closed with a provider-unavailable
// response instead of presenting a room that cannot carry media.
{
    var liveKitSection = builder.Configuration.GetSection(OetLearner.Api.Configuration.LiveKitOptions.SectionName);
    var liveKitOptions = liveKitSection.Get<OetLearner.Api.Configuration.LiveKitOptions>()
        ?? new OetLearner.Api.Configuration.LiveKitOptions();
    if (liveKitOptions.IsEnabled)
    {
        builder.Services.AddHttpClient("LiveKitCloud", c => { c.Timeout = TimeSpan.FromSeconds(15); });
        builder.Services.AddSingleton<OetLearner.Api.Services.Speaking.ILiveKitGateway,
            OetLearner.Api.Services.Speaking.LiveKitCloudGateway>();
    }
    else if (builder.Environment.IsDevelopment()
        || string.Equals(builder.Environment.EnvironmentName, "Testing", StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddSingleton<OetLearner.Api.Services.Speaking.ILiveKitGateway,
            OetLearner.Api.Services.Speaking.LiveKitGatewayStub>();
    }
    else
    {
        builder.Services.AddSingleton<OetLearner.Api.Services.Speaking.ILiveKitGateway,
            OetLearner.Api.Services.Speaking.LiveKitProviderUnavailable>();
    }
}
// Phase 3 (B.4) — live-tutor room orchestration service.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingLiveRoomService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Speaking.LiveTutorRoomLifecycleWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Speaking.LiveKitRecordingReadinessWorker>();
// Phase 4 — tutor-side scoring + review-queue services.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.TutorAssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingSimulationV11TutorOverrideService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.TutorReviewQueueService>();
// Double-marking + senior moderation (§15.4 / §15.5).
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingModerationService>();
// Phase 5 — drill bank service.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingDrillService>();
// Phase 6 — analytics + course pathway + interlocutor training services.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingAnalyticsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingCoursePathwayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.InterlocutorTrainingService>();
// DI hotfix (2026-05-06): these services are consumed directly by minimal-API
// endpoint handlers but were not registered, causing ASP.NET to fall back to
// inferring them as Body parameters and aborting host startup with
// "Body was inferred but the method does not allow inferred body parameters".
builder.Services.AddScoped<RemediationPlanService>();
builder.Services.AddScoped<AdminWalletTierService>();
builder.Services.AddScoped<NativeIapService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.MediaAssetAccessService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.MaterialAccessService>();
// Course Materials downloads (owner brief 23 Nov 2026): signed links, server-built folder ZIPs and their clean-up, and the admin audit.
builder.Services.AddSingleton<OetLearner.Api.Services.Content.MaterialDownloadTicketService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Content.MaterialArchiveService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Content.MaterialArchiveCleanupWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.MaterialDownloadAuditService>();
builder.Services.AddScoped<IMockEntitlementService, MockEntitlementService>();
builder.Services.AddScoped<MockItemAnalysisService>();
builder.Services.AddScoped<OetLearner.Api.Services.Recalls.RecallsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Recalls.RecallSpellingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Recalls.RecallProgressService>();
builder.Services.AddScoped<OetLearner.Api.Services.Recalls.RecallCanonicalAuditService>();
builder.Services.AddScoped<OetLearner.Api.Services.Recalls.RecallIncrementService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.RefundService>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebooks.RulebookAdminService>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebooks.IWritingRulebookCoverageValidator,
    OetLearner.Api.Services.Rulebooks.WritingRulebookCoverageValidator>();
builder.Services.AddScoped<SpeakingTutorCalibrationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.SpeakingGraderCalibrationService>();
builder.Services.AddScoped<IIeltsMockEngine, IeltsMockEngine>();
builder.Services.AddScoped<OetLearner.Api.Services.Entitlements.IEffectiveEntitlementResolver, OetLearner.Api.Services.Entitlements.EffectiveEntitlementResolver>();
// 15 service interfaces consumed by endpoint handlers but missing from DI;
// without these, minimal-API falls back to inferring them as Body params and
// crashes the host on startup with "Body was inferred but the method does not
// allow inferred body parameters".
builder.Services.AddScoped<OetLearner.Api.Services.IAIEscalationStatsService, OetLearner.Api.Services.AIEscalationStatsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.IContentEntitlementService, OetLearner.Api.Services.Content.ContentEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.IContentStalenessService, OetLearner.Api.Services.ContentStalenessService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningAnalyticsService, OetLearner.Api.Services.Listening.ListeningAnalyticsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningAuthoringService, OetLearner.Api.Services.Listening.ListeningAuthoringService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningBackfillService, OetLearner.Api.Services.Listening.ListeningBackfillService>();
// Listening post-submission remediation (owner spec 21 Oct 2026): script text repair (OCR for scanned PDFs) and the
// admin integrity report / grading self-check / re-mark. The two workers register through AiCostBearingHostedServiceRegistration.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptRepairService, OetLearner.Api.Services.Listening.ListeningScriptRepairService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningIntegrityService, OetLearner.Api.Services.Listening.ListeningIntegrityService>();
// Listening script recovery (owner brief 21 Oct 2026): scripts that were never supplied are transcribed from the paper's own audio.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IGeminiAudioTranscriber, OetLearner.Api.Services.Listening.GeminiAudioTranscriber>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptTranscriptionService, OetLearner.Api.Services.Listening.ListeningScriptTranscriptionService>();
// ... and the maintenance that keeps them right: audited exact corrections, the per-part script PDFs, the integrity snapshot.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptMaintenanceService, OetLearner.Api.Services.Listening.ListeningScriptMaintenanceService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptPdfService, OetLearner.Api.Services.Listening.ListeningScriptPdfService>();
// ... the Jahshan script downloads under Materials (Atlas 10-15, one shared set for every profession) and the read-only check
// of whether a recording continues after the last words of its stored script.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptMaterialsService, OetLearner.Api.Services.Listening.ListeningScriptMaterialsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptTailCheck, OetLearner.Api.Services.Listening.ListeningScriptTailCheck>();
// ... and the measured check of every supplied script against its own audio (the platform's Whisper recogniser as the second reader).
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningWhisperClient, OetLearner.Api.Services.Listening.ListeningWhisperClient>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningWhisperSectionReader, OetLearner.Api.Services.Listening.ListeningWhisperSectionReader>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningScriptAudioAuditService, OetLearner.Api.Services.Listening.ListeningScriptAudioAuditService>();
// Listening Part A AI-assisted data entry: Mistral OCR (PDF→Markdown) + Claude
// (structures into the canonical note-completion manifest). Drafts are staged
// for human review and approved through ListeningAuthoringService.ImportManifestAsync.
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IMistralOcrClient, OetLearner.Api.Services.Ai.MistralOcrClient>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IOcrService, OetLearner.Api.Services.Ai.OcrService>();
// Singleton-safe usage recorder for direct (non-gateway) AI calls — OCR, STT,
// and the Listening Part A Claude call. Scopes internally per record.
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IDirectAiCallRecorder, OetLearner.Api.Services.Ai.DirectAiCallRecorder>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPartAExtractionService, OetLearner.Api.Services.Listening.ListeningPartAExtractionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPartBCExtractionService, OetLearner.Api.Services.Listening.ListeningPartBCExtractionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPartBCSourceRecoveryService, OetLearner.Api.Services.Listening.ListeningPartBCSourceRecoveryService>();
// Listening Part A AI marking (Claude Sonnet 4.6) — additive, non-blocking per-gap
// verdicts on top of the deterministic grade. The hosted poller is opt-in via
// `Listening:PartAAiScoring:Enabled` so it never runs in tests/CI and only marks
// when an anthropic provider + key are configured.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPartAAiScoringService, OetLearner.Api.Services.Listening.ListeningPartAAiScoringService>();
// W4: ListeningPartAAiScoringWorker is registered only on ai-worker (or API drain-on).
// Listening TTS synthesis. The DI seam picks between provider implementations
// based on appsettings `Listening:TtsProvider`. Supported values:
//   "stub"        — emits silence, in-process, no creds (default in dev/CI).
//   "elevenlabs"  — real ElevenLabs synthesis (pcm_16000). Set in production.
// The full synthesis pipeline (segment concat, SHA-256, IFileStorage write,
// audit log) is provider-agnostic and lives in ListeningTtsService.
// The provider is chosen per call by the admin tunable `listening.tts_provider` (Admin > Settings > All backend tunables),
// so it can be switched live; both implementations are registered and the dispatcher picks one.
// Content-hash cache for paid speech audio (lookup row in AiResultCaches, audio under the tts-cache storage root).
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.ITtsContentCache, OetLearner.Api.Services.Ai.TtsContentCache>();
builder.Services.AddSingleton<OetLearner.Api.Services.Listening.StubListeningTtsSynthesisProvider>();
builder.Services.AddSingleton<OetLearner.Api.Services.Listening.ElevenLabsListeningTtsSynthesisProvider>();
builder.Services.AddSingleton<
    OetLearner.Api.Services.Listening.IListeningTtsSynthesisProvider,
    OetLearner.Api.Services.Listening.ConfigurableListeningTtsSynthesisProvider>();
builder.Services.AddScoped<
    OetLearner.Api.Services.Listening.IListeningTtsService,
    OetLearner.Api.Services.Listening.ListeningTtsService>();
// TTS background job worker — W4: registered on ai-worker / API drain-on only.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningCurriculumService, OetLearner.Api.Services.Listening.ListeningCurriculumService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPathwayService, OetLearner.Api.Services.Listening.ListeningPathwayService>();
// Listening V2 — strategy + FSM + version-pinned grading + pathway + classes
builder.Services.AddSingleton<OetLearner.Api.Services.Listening.ListeningModePolicyResolver>();
builder.Services.AddSingleton<OetLearner.Api.Services.Listening.ListeningConfirmTokenService>();
// WS4 — admin sequence builder. Consumed by ListeningSessionService for
// per-state window resolution (null sequence ⇒ derived canonical fallback).
builder.Services.AddScoped<OetLearner.Api.Services.Listening.ListeningSequenceService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.ListeningSessionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.ListeningGradingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Assessment.IAssessmentScoreConversionService,
    OetLearner.Api.Services.Assessment.AssessmentScoreConversionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Assessment.IAssessmentMarkingPolicyService,
    OetLearner.Api.Services.Assessment.AssessmentMarkingPolicyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.ListeningPathwayProgressService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.TeacherClassService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningExpertService, OetLearner.Api.Services.Listening.ListeningExpertService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPolicyService, OetLearner.Api.Services.Listening.ListeningPolicyService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Listening.ListeningV2BackfillService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingAnalyticsService, OetLearner.Api.Services.Reading.ReadingAnalyticsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingExtractionAi, OetLearner.Api.Services.Reading.GroundedReadingExtractionAi>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingExtractionService, OetLearner.Api.Services.Reading.ReadingExtractionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingPathwayService, OetLearner.Api.Services.Reading.ReadingPathwayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingReviewService, OetLearner.Api.Services.Reading.ReadingReviewService>();
builder.Services.AddScoped<OetLearner.Api.Services.IWritingPdfService, OetLearner.Api.Services.WritingPdfService>();
builder.Services.AddScoped<OetLearner.Api.Services.ISpeakingPdfService, OetLearner.Api.Services.SpeakingPdfService>();
builder.Services.AddSingleton<OetLearner.Api.Services.IInvoicePdfService, OetLearner.Api.Services.InvoicePdfService>();
builder.Services.AddSingleton<OetLearner.Api.Services.IDocumentationPdfService, OetLearner.Api.Services.DocumentationPdfService>();
// WS9 (SPK-007) — scanned/text PDF import → structured Speaking draft.
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingContentImportService,
    OetLearner.Api.Services.Speaking.SpeakingContentImportService>();
builder.Services.AddScoped<ISpeakingEvaluationPipeline, SpeakingEvaluationPipeline>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingEvaluationPipeline, OetLearner.Api.Services.Writing.WritingEvaluationPipeline>();
builder.Services.AddHostedService<OetLearner.Api.Services.Speaking.SpeakingAudioRetentionWorker>();
// Speaking module rebuild (2026-06-11) — server-authoritative exam auto-advance.
// W4: hosted on ai-worker (API drain-on) so in-process timers are not duplicated.
builder.Services.AddScoped<ExpertService>();
builder.Services.AddScoped<ExpertOnboardingService>();
builder.Services.AddScoped<ExpertMessagingService>();
builder.Services.AddScoped<ExpertCompensationService>();
builder.Services.AddScoped<AdminAlertService>();
builder.Services.AddScoped<LearnerActionsService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<AdminSecurityService>();
builder.Services.AddScoped<OetLearner.Api.Services.Security.RecordingSessionService>();
builder.Services.AddScoped<CustomerSupportCaseService>();
builder.Services.AddScoped<AnswerKeyReportService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ExamFormatChangeService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.UserAccessAllocationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.PaidAccessAuditService>();
builder.Services.AddScoped<ILaunchReadinessService, LaunchReadinessService>();
builder.Services.AddScoped<SponsorService>();
builder.Services.AddScoped<ISponsorSeatPackService, SponsorSeatPackService>();
builder.Services.AddScoped<ContentHierarchyService>();
builder.Services.AddScoped<ContentDeduplicationService>();
builder.Services.AddScoped<ContentAccessService>();
builder.Services.AddScoped<ContentImportService>();
builder.Services.AddScoped<ContentSearchService>();
builder.Services.AddScoped<MediaNormalizationService>();
// Video Library (Bunny Stream) — replaces the retired VideoLessonService.
// Playback sessions are attested-native-client only; catalog is universal.
builder.Services.AddHttpClient(
    OetLearner.Api.Services.VideoLibrary.BunnyStreamClient.HttpClientName,
    c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.IBunnyStreamClient,
    OetLearner.Api.Services.VideoLibrary.BunnyStreamClient>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.IVideoEntitlementService,
    OetLearner.Api.Services.VideoLibrary.VideoEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.IVideoAttestationService,
    OetLearner.Api.Services.VideoLibrary.VideoAttestationService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.IVideoPlaybackSessionService,
    OetLearner.Api.Services.VideoLibrary.VideoPlaybackSessionService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.VideoProtectionEventService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.VideoLibraryLearnerService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.VideoLibraryAdminService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.LibraryAdminService>();
builder.Services.AddScoped<OetLearner.Api.Services.VideoLibrary.BunnyCollectionAdminService>();
// Device attestation (Play Integrity / App Attest) — advisory risk signal only.
builder.Services.AddHttpClient<OetLearner.Api.Services.DeviceIntegrity.PlayIntegrityVerifier>(
    c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<OetLearner.Api.Services.DeviceIntegrity.IDeviceIntegrityVerifier>(
    sp => sp.GetRequiredService<OetLearner.Api.Services.DeviceIntegrity.PlayIntegrityVerifier>());
builder.Services.AddScoped<OetLearner.Api.Services.DeviceIntegrity.IDeviceIntegrityVerifier,
    OetLearner.Api.Services.DeviceIntegrity.AppAttestVerifier>();
builder.Services.AddScoped<OetLearner.Api.Services.DeviceIntegrity.IDeviceIntegrityVerifierSelector,
    OetLearner.Api.Services.DeviceIntegrity.DeviceIntegrityVerifierSelector>();
builder.Services.AddScoped<OetLearner.Api.Services.DeviceIntegrity.IDeviceIntegrityService,
    OetLearner.Api.Services.DeviceIntegrity.DeviceIntegrityService>();
// Leader lock — only one replica runs the encode reconciliation + challenge
// sweep. Postgres advisory lock in prod; always-leader otherwise.
builder.Services.AddSingleton<OetLearner.Api.Services.VideoLibrary.IVideoWorkerLeaderLock>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var cs = OetLearner.Api.Data.DatabaseConfiguration.ResolveConnectionString(cfg, env.IsDevelopment());
    var isPostgres = !cs.StartsWith("InMemory:", StringComparison.OrdinalIgnoreCase)
        && cs.Contains("Host=", StringComparison.OrdinalIgnoreCase);
    return isPostgres
        ? new OetLearner.Api.Services.VideoLibrary.PostgresVideoWorkerLeaderLock(
            cs, sp.GetRequiredService<ILogger<OetLearner.Api.Services.VideoLibrary.PostgresVideoWorkerLeaderLock>>())
        : new OetLearner.Api.Services.VideoLibrary.AlwaysVideoWorkerLeaderLock();
});
builder.Services.AddHostedService<OetLearner.Api.Services.VideoLibrary.BunnyEncodeStatusWorker>();
builder.Services.AddScoped<StrategyGuideService>();
// AI Learning Companion (docs/ai-learning-companion/). Kill switches read the
// existing FeatureFlags table so /admin/flags can disable retrieval, actions or
// credit consumption independently, without a deploy. All fail closed.
// IEmbeddingService had no registration anywhere in the container — CodebaseIndexer
// and CodebaseRetriever are constructed by hand, so nothing ever asked for it. The
// companion retriever and indexer DO resolve it through DI, so without this the
// container fails validation and the API does not start at all. Registered here
// rather than made optional because EmbeddingService already degrades on its own:
// with no embedding provider configured it returns a deterministic local vector.
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Indexing.IEmbeddingService,
    OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionFeatureFlags,
    OetLearner.Api.Services.Companion.CompanionFeatureFlags>();
// The one companion access gate (SAMI §9): plan module + per-plan override +
// per-user override with provenance. Scoped because it reads through the scoped
// LearnerDbContext, like every other companion service here.
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionFreeTrialService,
    OetLearner.Api.Services.Companion.CompanionFreeTrialService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionAccessResolver,
    OetLearner.Api.Services.Companion.CompanionAccessResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionContextResolver,
    OetLearner.Api.Services.Companion.CompanionContextResolver>();
// Singleton: the rolling extraction window must outlive the request scope,
// otherwise the cap resets every turn and stops being a cross-turn control.
builder.Services.AddSingleton<OetLearner.Api.Services.Companion.ICompanionExtractionBudget,
    OetLearner.Api.Services.Companion.CompanionExtractionBudget>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionRetriever,
    OetLearner.Api.Services.Companion.CompanionRetriever>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionPromptComposer,
    OetLearner.Api.Services.Companion.CompanionPromptComposer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionRulebookIndexer,
    OetLearner.Api.Services.Companion.CompanionRulebookIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionSpeakingTaxonomyIndexer,
    OetLearner.Api.Services.Companion.CompanionSpeakingTaxonomyIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionSpeakingCriteriaIndexer,
    OetLearner.Api.Services.Companion.CompanionSpeakingCriteriaIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionVoiceService,
    OetLearner.Api.Services.Companion.CompanionVoiceService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionKnowledgeGovernance,
    OetLearner.Api.Services.Companion.CompanionKnowledgeGovernance>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionOfficialFactsIndexer,
    OetLearner.Api.Services.Companion.CompanionOfficialFactsIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionDocumentIndexer,
    OetLearner.Api.Services.Companion.CompanionDocumentIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionPaperIndexer,
    OetLearner.Api.Services.Companion.CompanionPaperIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionCorpusBuilder,
    OetLearner.Api.Services.Companion.CompanionCorpusBuilder>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionPlatformMapIndexer,
    OetLearner.Api.Services.Companion.CompanionPlatformMapIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionSupportKnowledgeIndexer,
    OetLearner.Api.Services.Companion.CompanionSupportKnowledgeIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionVocabularyIndexer,
    OetLearner.Api.Services.Companion.CompanionVocabularyIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionDestinationRegistry,
    OetLearner.Api.Services.Companion.CompanionDestinationRegistry>();
// SAMI Candidate Query Bank (13 Oct 2026): canonical intent registry. The matcher and
// resolver run before the model on every learner turn; the mapping store holds the
// admin corrections; the route manifest is the deployed web build's own page list.
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiMappingOverrides,
    OetLearner.Api.Services.Companion.SamiMappingStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiRouteManifest,
    OetLearner.Api.Services.Companion.SamiRouteManifestClient>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiIntentMatcher,
    OetLearner.Api.Services.Companion.SamiIntentMatcher>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiTurnResolver,
    OetLearner.Api.Services.Companion.SamiTurnResolver>();
// Hybrid matching (13 Oct 2026): fixed vocabulary -> remembered wording -> multilingual
// embedding -> Sami model classifier -> registry verification. The index is a singleton
// (it opens its own scopes); the wording cache and classifier are per-request.
builder.Services.AddSingleton<OetLearner.Api.Services.Companion.ISamiSemanticIndex,
    OetLearner.Api.Services.Companion.SamiSemanticIndex>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiWordingCache,
    OetLearner.Api.Services.Companion.SamiWordingCache>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ISamiIntentClassifier,
    OetLearner.Api.Services.Companion.SamiIntentClassifier>();
builder.Services.AddHostedService<OetLearner.Api.Services.Companion.SamiSemanticIndexHostedService>();
// Re-embeds companion knowledge chunks whose vector is not a verified semantic one (the
// legacy embedding call was refused and silently replaced by hash vectors).
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionVectorRepair,
    OetLearner.Api.Services.Companion.CompanionVectorRepair>();
// Same repair for the other embedding stores: the codebase index, Writing scenario exemplars and
// live-class recording chunks (owner instruction, 14 Oct 2026).
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Indexing.IStoredEmbeddingRepair,
    OetLearner.Api.Services.AiAssistant.Indexing.StoredEmbeddingRepair>();
builder.Services.AddHttpClient("SamiRouteManifest");
// Bootstraps the knowledge corpus on first boot with the flag on, so grounding
// does not depend on someone remembering to call the reindex endpoint. No-ops
// once any chunk exists; never blocks startup.
builder.Services.AddHostedService<OetLearner.Api.Services.Companion.CompanionCorpusBootstrapHostedService>();
builder.Services.AddScoped<OetLearner.Api.Services.Admin.UserHardDeleteService>();
builder.Services.AddScoped<NotificationService>();
// Candidate access confirmation (brief of 20 Oct 2026): the interceptor records the outbox row in the grant's own
// transaction; this worker delivers the bell entry + one transactional e-mail after the commit.
builder.Services.AddScoped<OetLearner.Api.Services.AccessActivation.AccessConfirmationLinkResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.AccessActivation.LearnerAccessActivationService>();
builder.Services.AddHostedService<OetLearner.Api.Services.AccessActivation.LearnerAccessActivationWorker>();
builder.Services.AddScoped<INotificationCampaignService, NotificationCampaignService>();
builder.Services.AddScoped<PeerReviewService>();
builder.Services.Configure<OetLearner.Api.Configuration.SoketiOptions>(builder.Configuration.GetSection("Soketi"));
builder.Services.AddHttpClient("Soketi");
builder.Services.AddSingleton<OetLearner.Api.Services.DevicePairing.IDevicePairingCodeService, OetLearner.Api.Services.DevicePairing.InMemoryDevicePairingCodeService>();
builder.Services.AddScoped<AnalyticsIngestionService>();
builder.Services.AddSingleton<PlatformLinkService>();
builder.Services.AddHttpClient<StripeGateway>();
builder.Services.AddHttpClient<PayPalGateway>();
// Phase 2 international gateways (UK + Gulf + Egypt). HTTP clients are typed so each gateway gets its own pool.
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.PayTabsGateway>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.PaymobGateway>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.CheckoutComGateway>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.EasyKashGateway>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.WhopGateway>(client =>
{
    client.DefaultRequestVersion = System.Net.HttpVersion.Version11;
    client.DefaultVersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower;
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
});
// Signed, short-lived tokens for the hosted-checkout return page (a guest payer's browser has no learner session).
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.IPaymentReturnTokenService, OetLearner.Api.Services.Billing.PaymentReturnTokenService>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.Gateways.FawaterakGateway>(client =>
{
    client.DefaultRequestVersion = System.Net.HttpVersion.Version11;
    client.DefaultVersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower;
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
});
builder.Services.AddScoped<PaymentGatewayService>();
builder.Services.AddScoped<IPaymentGatewayProvider>(sp => sp.GetRequiredService<PaymentGatewayService>());
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IPaymentGatewayCatalog, OetLearner.Api.Services.Billing.PaymentGatewayCatalog>();
// Phase 1-10 international expansion services.
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IGatewayRegistry, OetLearner.Api.Services.Billing.GatewayRegistry>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IRegionTaxResolver, OetLearner.Api.Services.Billing.TaxResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IRegionDetector, OetLearner.Api.Services.Billing.RegionDetector>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IManualPaymentService, OetLearner.Api.Services.Billing.ManualPaymentService>();
// Order items / method label / shareable message for a proof row, read from the locked checkout quote (brief 13 Nov 2026, PAY-02).
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IManualPaymentPresenter, OetLearner.Api.Services.Billing.ManualPaymentPresenter>();
// An admin-approved offline payment (InstaPay / Vodafone Cash / Egyptian bank / UK transfer) runs the same completion as
// an online payment. LearnerService owns that completion; ManualPaymentService resolves this lazily at approval time
// (LearnerService already depends on IManualPaymentService, so a constructor dependency would be a cycle).
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ICheckoutSelfCheck, OetLearner.Api.Services.Billing.CheckoutSelfCheck>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IOfflineOrderFulfilment>(
    sp => sp.GetRequiredService<OetLearner.Api.Services.LearnerService>());
// Scoped, not Singleton: captures LearnerDbContext. Its cache lives in the singleton IMemoryCache, so it survives the scope.
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IPlanContentAvailabilityService, OetLearner.Api.Services.Billing.PlanContentAvailabilityService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IDunningCampaignService, OetLearner.Api.Services.Billing.DunningCampaignService>();
// DunningCampaignService also implements IDunningService (resolved by the BillingDunningRetry background job); register that interface too so the job doesn't throw "No service registered".
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IDunningService, OetLearner.Api.Services.Billing.DunningCampaignService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAbandonedCartRecoveryService, OetLearner.Api.Services.Billing.AbandonedCartRecoveryService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.DunningWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.SubscriptionExpiryWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAffiliateService, OetLearner.Api.Services.Billing.AffiliateService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingNotificationDispatcher, OetLearner.Api.Services.Billing.BillingNotificationDispatcher>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingNotificationChannel, OetLearner.Api.Services.Billing.EmailBillingChannel>();
builder.Services.Configure<OetLearner.Api.Configuration.TwilioOptions>(builder.Configuration.GetSection("Twilio"));
builder.Services.Configure<OetLearner.Api.Configuration.WhatsAppOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.TwilioSmsChannel>();
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.WhatsAppChannel>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingNotificationChannel>(sp => sp.GetRequiredService<OetLearner.Api.Services.Billing.TwilioSmsChannel>());
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingNotificationChannel>(sp => sp.GetRequiredService<OetLearner.Api.Services.Billing.WhatsAppChannel>());
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ICouponVariantApplicator, OetLearner.Api.Services.Billing.CouponVariantApplicator>();
// AI churn / usage forecast / analytics / FX / experiments.
builder.Services.Configure<OetLearner.Api.Configuration.FxOptions>(builder.Configuration.GetSection("Fx"));
builder.Services.AddHttpClient<OetLearner.Api.Services.Billing.FxRateService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IFxRateService>(sp => sp.GetRequiredService<OetLearner.Api.Services.Billing.FxRateService>());
// Ads funnel (spec 1 Dec 2026): EGP payable amount of inside-Egypt manual methods + display-currency prices, and admin payment alerts.
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IPayableAmountService, OetLearner.Api.Services.Billing.PayableAmountService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.AdminPaymentAlerts.AdminPaymentAlertComposer>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.AdminPaymentAlerts.AdminPaymentAlertService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.LandingOrders.LandingOrderLedgerService>();
builder.Services.AddHttpClient(OetLearner.Api.Services.Billing.AdminPaymentAlerts.AdminPaymentAlertService.WhatsAppHttpClientName);
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.AdminPaymentAlerts.AdminPaymentAlertWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IPricingExperimentService, OetLearner.Api.Services.Billing.PricingExperimentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IChurnPredictionService, OetLearner.Api.Services.Billing.ChurnPredictionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IUsageForecastService, OetLearner.Api.Services.Billing.UsageForecastService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAiUsageAnalyticsService, OetLearner.Api.Services.Billing.AiUsageAnalyticsService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.ChurnPredictionWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.UsageForecastWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.FxRateRefreshWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IRetentionActionDispatcher, OetLearner.Api.Services.Billing.RetentionActionDispatcher>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.RetentionDispatchWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.ExperimentConversionWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingMetricsService, OetLearner.Api.Services.Billing.BillingMetricsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingContributionService, OetLearner.Api.Services.Billing.BillingContributionService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.BillingMetricsRollupWorker>();
// Registered as a singleton as well as a hosted service so the admin
// "reconcile this payment now" endpoint can drive the same recovery path the
// daily sweep uses, instead of a second copy of that logic.
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.BillingReconciliationWorker>();
// Records refunds made in the Whop dashboard (a refund row only; never touches a payment or access).
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.WhopRefundSweepWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OetLearner.Api.Services.Billing.BillingReconciliationWorker>());
// Completes pending Fawaterak payments Fawaterak itself reports as paid (same checks as the status poll); alerts on the ones it cannot.
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.FawaterakPendingSweepWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Marketing.MarketingAnalyticsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Marketing.MarketingSecretStore>();
// Singleton as well as hosted so the admin "send now" button runs the same pass as the timer.
builder.Services.AddSingleton<OetLearner.Api.Services.Marketing.MarketingEventSender>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OetLearner.Api.Services.Marketing.MarketingEventSender>());
// Admin > Email Campaigns (owner handover V4.0, 8 Nov 2026). The sender is a separate worker from the OTP / notification mail path.
builder.Services.AddScoped<OetLearner.Api.Services.EmailCampaigns.EmailCampaignLinks>();
builder.Services.AddScoped<OetLearner.Api.Services.EmailCampaigns.EmailCampaignAudience>();
builder.Services.AddScoped<OetLearner.Api.Services.EmailCampaigns.EmailCampaignService>();
builder.Services.AddScoped<OetLearner.Api.Services.EmailCampaigns.EmailCampaignDnsCheck>();
builder.Services.AddHostedService<OetLearner.Api.Services.EmailCampaigns.EmailCampaignSendWorker>();
// Webinars Management System (owner brief 21 Nov 2026, docs/WEBINARS.md).
builder.Services.AddScoped<OetLearner.Api.Services.Webinars.WebinarService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Webinars.WebinarWorker>();
// Mock Examination Centre (owner brief v1.0, 7 Dec 2026; docs/MOCK-EXAM-CENTRE-2026-12-07.md).
builder.Services.AddScoped<OetLearner.Api.Services.MockExams.MockExamService>();
builder.Services.AddHostedService<OetLearner.Api.Services.MockExams.MockExamWorker>();
// Ads sales funnel (owner spec v1.2, docs/ADS-FUNNEL-2026-12-01.md): email-code checkout, resume links, activation gate, landing page.
builder.Services.AddScoped<OetLearner.Api.Services.AdsFunnel.IAdsResumeLinkService, OetLearner.Api.Services.AdsFunnel.AdsResumeLinkService>();
builder.Services.AddScoped<OetLearner.Api.Services.AdsFunnel.IAdsFunnelNotifier, OetLearner.Api.Services.AdsFunnel.AdsFunnelNotifier>();
builder.Services.AddScoped<OetLearner.Api.Services.AdsFunnel.AdsCheckoutService>();
builder.Services.AddScoped<OetLearner.Api.Services.AdsFunnel.AdsAccountSetupService>();
builder.Services.AddScoped<OetLearner.Api.Services.AdsFunnel.AdsLandingService>();
builder.Services.AddScoped<WalletService>();
builder.Services.AddScoped<EngagementService>();

// Billing V2 — Stripe catalog, cart, checkout, subscription
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.IStripeService, OetLearner.Api.Services.Billing.StripeService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IBillingCatalogService, OetLearner.Api.Services.Billing.BillingCatalogService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IFulfillmentService, OetLearner.Api.Services.Billing.FulfillmentService>();
// Cart / checkout / subscription / promo-code commerce services. These back the
// /v1/cart, /v1/checkout, /v1/subscriptions/me and /v1/promo-codes endpoints;
// without these registrations route-building infers the service params as a
// request body and the app fails to boot.
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ICartService, OetLearner.Api.Services.Billing.CartService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ICheckoutService, OetLearner.Api.Services.Billing.CheckoutService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.ISubscriptionService, OetLearner.Api.Services.Billing.SubscriptionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IPromoCodeService, OetLearner.Api.Services.Billing.PromoCodeService>();
builder.Services.AddHostedService<BackgroundJobProcessor>();

// Phase 1 new services
builder.Services.AddScoped<GamificationService>();
builder.Services.AddSingleton<ISpacedRepetitionScheduler, Sm2Scheduler>();
builder.Services.AddScoped<SpacedRepetitionService>();

// Study planner engine (May 2026 overhaul)
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IStudyPlanEntitlementResolver,
    OetLearner.Api.Services.Planner.StudyPlanEntitlementResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.StudyPlanTemplateSelector>();
// F-076 (G04) — the final-24-hours mode: countdown to a CONFIRMED exam date plus a
// last-minute drill pack from the learner's own evidenced errors.
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IFinalDayService, OetLearner.Api.Services.Planner.FinalDayService>();
// One factual summary (saved goal, plan state, verified four-subtest progress) for the dashboard, the Study Plan page and Sami.
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IStudyPlanSummaryService, OetLearner.Api.Services.Planner.StudyPlanSummaryService>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.ContentPicker>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.ReviewItemInjector>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IStudyPlanGenerator,
    OetLearner.Api.Services.Planner.StudyPlanGenerator>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.StudyPlanTemplateSeeder>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.SamiPlanTemplateSeeder>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IStudyPlanAvailabilityShaper,
    OetLearner.Api.Services.Planner.StudyPlanAvailabilityShaper>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.IPlanPersonalizer,
    OetLearner.Api.Services.Planner.RuleBasedPlanPersonalizer>();
builder.Services.AddHostedService<OetLearner.Api.Services.Planner.StudyPlanReminderWorker>();
// Streak-at-risk evening reminder (owner mobile plan 14 Dec 2026; notify.streak_reminder_* tunables).
builder.Services.AddHostedService<OetLearner.Api.Services.Performance.StreakReminderWorker>();
builder.Services.AddScoped<VocabularyService>();
// 2026-05-27 audit fix — Grammar + Remediation backend APIs (previously missing).
builder.Services.AddScoped<OetLearner.Api.Services.Grammar.IGrammarRulebookService, OetLearner.Api.Services.Grammar.GrammarRulebookService>();
builder.Services.AddScoped<OetLearner.Api.Services.Remediation.IRemediationApiService, OetLearner.Api.Services.Remediation.RemediationApiService>();
builder.Services.AddScoped<VocabularyDraftService>();
builder.Services.AddScoped<VocabularyGlossService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Vocabulary.IVocabularyAudioQueue,
    OetLearner.Api.Services.Vocabulary.VocabularyAudioQueue>();
// Leader lock — only one replica runs the bulk audio operations (startup resume +
// reconciliation sweep). Postgres advisory lock in prod; always-leader otherwise.
builder.Services.AddSingleton<OetLearner.Api.Services.Vocabulary.IAudioWorkerLeaderLock>(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var cs = OetLearner.Api.Data.DatabaseConfiguration.ResolveConnectionString(cfg, env.IsDevelopment());
    var isPostgres = !cs.StartsWith("InMemory:", StringComparison.OrdinalIgnoreCase)
        && cs.Contains("Host=", StringComparison.OrdinalIgnoreCase);
    return isPostgres
        ? new OetLearner.Api.Services.Vocabulary.PostgresAudioWorkerLeaderLock(
            cs, sp.GetRequiredService<ILogger<OetLearner.Api.Services.Vocabulary.PostgresAudioWorkerLeaderLock>>())
        : new OetLearner.Api.Services.Vocabulary.AlwaysLeaderLock();
});
builder.Services.AddHostedService<OetLearner.Api.Services.Vocabulary.VocabularyAudioWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.VoiceDesign.IVoiceDesignRegenerationService,
    OetLearner.Api.Services.VoiceDesign.VoiceDesignRegenerationService>();
builder.Services.AddScoped<AdaptiveDifficultyService>();

// Phase 2 new services
builder.Services.AddScoped<PredictionService>();
builder.Services.AddScoped<ScoringService>();
builder.Services.AddScoped<ContentGenerationService>();
builder.Services.AddScoped<ConversationService>();

// Multi-Exam Scoring (Feature 11)
// Services/Scoring/* and Services/ExamSession/* are committed but not wired;
// wiring or deleting them is an owner decision (multi-exam is not live).
builder.Services.AddScoped<OetLearner.Api.Services.IPteScoring, OetLearner.Api.Services.PteScoring>();

// Conversation subsystem
builder.Services.Configure<OetLearner.Api.Configuration.ConversationOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Configuration.ConversationOptions.SectionName));
foreach (var name in new[]
{
    "ConversationAzureClient", "ConversationWhisperClient", "ConversationDeepgramClient",
    "ConversationElevenLabsClient",
})
{
    builder.Services.AddHttpClient(name, c => { c.Timeout = TimeSpan.FromMinutes(2); });
}
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.MockConversationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.AzureConversationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.WhisperConversationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.DeepgramConversationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationRealtimeAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.MockConversationRealtimeAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationRealtimeAsrProvider,
    OetLearner.Api.Services.Conversation.Asr.ElevenLabsConversationRealtimeAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Asr.IConversationAsrProviderSelector,
    OetLearner.Api.Services.Conversation.Asr.ConversationAsrProviderSelector>();

// RW-012 — admin-managed PDF / OCR provider selector. Concrete
// IPaperExtractionProvider implementations register against this hook;
// the selector resolves the active row at call time so admins can rotate
// providers via /admin/ai-providers without a redeploy.
builder.Services.AddScoped<OetLearner.Api.Services.Content.IPaperExtractionProviderSelector,
    OetLearner.Api.Services.Content.PaperExtractionProviderSelector>();

builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Tts.IConversationTtsProvider,
    OetLearner.Api.Services.Conversation.Tts.ElevenLabsConversationTtsProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.Tts.IConversationTtsProviderSelector,
    OetLearner.Api.Services.Conversation.Tts.ConversationTtsProviderSelector>();

builder.Services.AddScoped<OetLearner.Api.Services.Conversation.IConversationAudioService,
    OetLearner.Api.Services.Conversation.ConversationAudioService>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.IConversationTranscriptExportService,
    OetLearner.Api.Services.Conversation.ConversationTranscriptExportService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Conversation.IConversationOptionsProvider,
    OetLearner.Api.Services.Conversation.ConversationOptionsProvider>();
builder.Services.AddSingleton<OetLearner.Api.Services.Settings.IRuntimeSettingsProvider,
    OetLearner.Api.Services.Settings.RuntimeSettingsProvider>();
builder.Services.AddSingleton<OetLearner.Api.Services.Conversation.ConversationRealtimeTurnStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.IConversationEntitlementService,
    OetLearner.Api.Services.Conversation.ConversationEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.Conversation.IConversationAiOrchestrator,
    OetLearner.Api.Services.Conversation.ConversationAiOrchestrator>();
builder.Services.AddHostedService<OetLearner.Api.Services.Conversation.ConversationAudioRetentionWorker>();
builder.Services.AddScoped<PronunciationService>();
builder.Services.AddScoped<WritingCoachService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingLearnerPathwayService,
    OetLearner.Api.Services.Writing.WritingLearnerPathwayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingLessonService,
    OetLearner.Api.Services.Writing.WritingLessonService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingDrillService,
    OetLearner.Api.Services.Writing.WritingDrillService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCaseNoteDrillService,
    OetLearner.Api.Services.Writing.WritingCaseNoteDrillService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingWeaknessAnalyticsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingDualAssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Expert.IExpertAssignmentNotifier,
    OetLearner.Api.Services.Expert.ExpertAssignmentNotifier>();
builder.Services.AddScoped<OetLearner.Api.Services.Expert.IExpertAutoAssignmentService,
    OetLearner.Api.Services.Expert.ExpertAutoAssignmentService>();
builder.Services.Configure<OetLearner.Api.Configuration.ExpertAutoAssignmentOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Configuration.ExpertAutoAssignmentOptions.SectionName));
builder.Services.AddScoped<MarketplaceService>();

// Pronunciation subsystem (Phase 2+)
builder.Services.Configure<OetLearner.Api.Configuration.PronunciationOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Configuration.PronunciationOptions.SectionName));
builder.Services.AddHttpClient("PronunciationAzureClient", c =>
{
    c.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddHttpClient("PronunciationWhisperClient", c =>
{
    c.Timeout = TimeSpan.FromMinutes(3);
});
builder.Services.AddHttpClient("GeminiNativeClient", c =>
{
    c.Timeout = TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiGeminiHttpTimeoutMinutes.Value);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAsrProvider,
    OetLearner.Api.Services.Pronunciation.MockPronunciationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAsrProvider,
    OetLearner.Api.Services.Pronunciation.AzurePronunciationAsrProvider>();
// Phase 6c: register the concrete Azure provider too so the phoneme adapter
// below can take it directly (same scope; same HttpClient handler pool).
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.AzurePronunciationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAsrProvider,
    OetLearner.Api.Services.Pronunciation.WhisperPronunciationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAsrProvider,
    OetLearner.Api.Services.Pronunciation.GeminiPronunciationAsrProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAsrProviderSelector,
    OetLearner.Api.Services.Pronunciation.PronunciationAsrProviderSelector>();
// Phase 6c: registry-first credential resolver (singleton, 30s cache) +
// Azure phoneme adapter. The v1.1 simulation assessor uses this adapter only
// after its explicit owner-approved provider gate passes; legacy pronunciation
// grading continues through the existing ASR selector.
builder.Services.AddSingleton<OetLearner.Api.Services.Pronunciation.IPronunciationCredentialResolver,
    OetLearner.Api.Services.Pronunciation.PronunciationCredentialResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationPhonemeProvider,
    OetLearner.Api.Services.Pronunciation.AzurePronunciationPhonemeProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationFeedbackService,
    OetLearner.Api.Services.Pronunciation.PronunciationFeedbackService>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationSchedulerService,
    OetLearner.Api.Services.Pronunciation.PronunciationSchedulerService>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationEntitlementService,
    OetLearner.Api.Services.Pronunciation.PronunciationEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.Pronunciation.IPronunciationAdminDraftService,
    OetLearner.Api.Services.Pronunciation.PronunciationAdminDraftService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Pronunciation.PronunciationAudioRetentionWorker>();

// Retention sweeper for auth-layer rows (expired OTPs, revoked refresh tokens)
// that would otherwise bloat their tables and indexes forever.
builder.Services.AddHostedService<OetLearner.Api.Services.Auth.AuthDataRetentionWorker>();

// Retention sweeper for append-only event tables (analytics, audit, payment
// webhooks, notification delivery attempts). Windows are configured via the
// "DataRetention" section; defaults are conservative (see DataRetentionOptions).
builder.Services.Configure<OetLearner.Api.Configuration.DataRetentionOptions>(
    builder.Configuration.GetSection("DataRetention"));
builder.Services.AddHostedService<OetLearner.Api.Services.DataRetentionWorker>();

// Billing-hardening I-9: tiered PII retention. Nulls the payload column on
// PaymentWebhookEvents at the PaymentWebhookPiiNullOutAge cutoff (default
// 90 days) while keeping the event metadata for forensic chain-of-custody.
// The companion DataRetentionWorker deletes the row entirely at the longer
// PaymentWebhookEvents cutoff (default 180 days).
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.WebhookPiiRetentionWorker>();

// Mocks Wave 5: dispatches the 24-h / 2-h / 30-min pre-booking reminder
// notifications for upcoming MockBookings. Idempotent via the
// NotificationService dedupe-key contract; ticks every 5 min.
builder.Services.AddHostedService<OetLearner.Api.Services.Mocks.MockBookingReminderWorker>();

// Partition-maintenance worker: keeps next-month range partitions pre-created
// for candidate time-ordered tables (AnalyticsEvents, AuditEvents, AiUsageRecords).
// No-op on SQLite and no-op on a Postgres DB whose tables are not yet partitioned.
builder.Services.AddHostedService<OetLearner.Api.Services.PartitionMaintenanceWorker>();

// OET rulebook engine + grounded AI gateway. These services are the single
// source of truth for rule enforcement and for every AI call: no code path
// invokes a model without a rulebook-grounded prompt built here.
//
// IRulebookLoader resolves to DbBackedRulebookLoader (Scoped — depends on
// LearnerDbContext) so admin-published DB overrides take precedence over the
// embedded JSON. The plain RulebookLoader is registered as a Singleton fallback
// that the DB-backed loader composes for JSON content (Tables, StateMachines,
// AssessmentCriteria, and (kind, profession) pairs without a Published row).
// All current IRulebookLoader consumers (WritingRuleEngine, SpeakingRuleEngine,
// AiGatewayService, RulebookEndpoints, VocabularyDraft/Gloss, GrammarDraft,
// PronunciationAdminDraft, BuiltInTools) are Scoped, so the lifetime change
// from Singleton → Scoped is safe.
builder.Services.AddSingleton<OetLearner.Api.Services.Rulebook.RulebookLoader>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IRulebookLoader,
    OetLearner.Api.Services.Rulebook.DbBackedRulebookLoader>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.WritingRuleEngine>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.SpeakingRuleEngine>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiUsageRecorder,
    OetLearner.Api.Services.Rulebook.AiUsageRecorder>();
builder.Services.AddHttpClient("AiOpenAiCompatible", client =>
{
    client.Timeout = TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiHttpClientCeilingMinutes.Value);
    if (!string.IsNullOrWhiteSpace(aiProviderOptions.BaseUrl))
    {
        client.BaseAddress = new Uri(aiProviderOptions.BaseUrl.TrimEnd('/') + "/");
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.MockAiProvider>();
// Config-based OpenAI-compatible provider reads AI__* env vars directly.
// Production deployments populate these from .env.production and the same
// key is mirrored into the AiProviders row at boot (see DatabaseBootstrapper).
// The gateway prefers the first non-mock provider registered — this one
// precedes the registry-backed provider so env-var config works even before
// the DB row is populated on first boot.
//
// Dev / test fallback: when neither AI__BaseUrl nor AI__ApiKey is configured,
// skip registering this provider so the gateway can fall back to the mock
// instead of attempting an unauthenticated HTTP call. This keeps unit + e2e
// suites runnable without provisioning AI credentials, while production
// behaviour is unchanged whenever AI__* env vars are populated.
if (!string.IsNullOrWhiteSpace(aiProviderOptions.BaseUrl)
    && !string.IsNullOrWhiteSpace(aiProviderOptions.ApiKey))
{
    builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
        OetLearner.Api.Services.Rulebook.OpenAiCompatibleProvider>();
}
builder.Services.AddMemoryCache();
builder.Services.AddScoped<OetLearner.Api.Services.AiManagement.IAiQuotaService,
    OetLearner.Api.Services.AiManagement.AiQuotaService>();
builder.Services.AddHttpClient("AiCredentialValidator");
builder.Services.AddScoped<OetLearner.Api.Services.AiManagement.IAiCredentialVault,
    OetLearner.Api.Services.AiManagement.AiCredentialVault>();
builder.Services.AddScoped<OetLearner.Api.Services.AiManagement.IAiCredentialResolver,
    OetLearner.Api.Services.AiManagement.AiCredentialResolver>();
builder.Services.AddHttpClient("AiRegistryClient", c => c.Timeout = TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiHttpClientCeilingMinutes.Value))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiProviderRegistry,
    OetLearner.Api.Services.Rulebook.AiProviderRegistry>();
// Multi-account pool registry — siblings of AiProviderRegistry, used by
// Copilot-style providers (Phase 2 of GitHub Copilot integration). The
// registry guarantees atomic pick + counter increment via
// ExecuteUpdateAsync; see AiProviderAccountRegistry XML doc.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiProviderAccountRegistry,
    OetLearner.Api.Services.Rulebook.AiProviderAccountRegistry>();
// Phase 7: per-feature routing override resolver. Consulted by the
// gateway between explicit pins and the registry-default fallback.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiFeatureRouteResolver,
    OetLearner.Api.Services.Rulebook.AiFeatureRouteResolver>();
// W2 of the AI cost/reliability remediation — versioned feature policy
// registry (fail-closed pre-provider gate in Production) + effective-dated
// pricing resolver + observe-mode execution coordinator. See
// Services/Rulebook/AiFeaturePolicyRegistry.cs / Services/Ai/AiPricingResolver.cs /
// Services/Ai/AiExecutionCoordinator.cs.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiFeaturePolicyRegistry,
    OetLearner.Api.Services.Rulebook.AiFeaturePolicyRegistry>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiPricingResolver,
    OetLearner.Api.Services.Ai.AiPricingResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiOperationStore,
    OetLearner.Api.Services.Ai.AiOperationStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiExecutionCoordinator,
    OetLearner.Api.Services.Ai.AiExecutionCoordinator>();
// W3 of the AI cost/reliability remediation — atomic, concurrency-safe
// platform budget reservation (owner directive 2026-08-28 AI/Cloud API plan,
// points 4/5). See Services/Ai/AiBudgetService.cs. Wired into both the
// gateway path (AiGatewayService.CompleteAsync) and the direct-call path
// (DirectAiCallRecorder). Singleton — its implementation only depends on
// IServiceScopeFactory (opens its own short-lived scope per DB call, exactly
// like AiOperationStore/DirectAiCallRecorder), and IDirectAiCallRecorder
// itself is registered Singleton below, so this must not be Scoped (a
// singleton cannot capture a scoped dependency).
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiBudgetService,
    OetLearner.Api.Services.Ai.AiBudgetService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.AiPlatformConcurrencyGate>();
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiBudgetOverrideService,
    OetLearner.Api.Services.Ai.AiBudgetOverrideService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiBudgetAlertService,
    OetLearner.Api.Services.Ai.AiBudgetAlertService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiCircuitBreakerStore,
    OetLearner.Api.Services.Ai.AiCircuitBreakerStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAiCreditReservationService,
    OetLearner.Api.Services.Billing.AiCreditReservationService>();
// W3 — reusable, cross-learner explanation cache (owner directive 2026-08-28
// AI/Cloud API plan, point 8). See Services/Ai/AiExplanationCacheService.cs.
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiExplanationCacheService,
    OetLearner.Api.Services.Ai.AiExplanationCacheService>();
    builder.Services.AddSingleton<OetLearner.Api.Services.Ai.IAiResultCacheService,
        OetLearner.Api.Services.Ai.AiResultCacheService>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiProviderRouteApprovalService,
    OetLearner.Api.Services.Ai.AiProviderRouteApprovalService>();
// AI Pipeline Control Center: owner-saved provider order per stage (uncached read per run) and the live voice snapshot refresher.
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IAiPipelineStore,
    OetLearner.Api.Services.AiPipeline.AiPipelineStore>();
// AI Command Centre (owner specification v2.1, 12 Nov 2026): additive admin-only control plane; no worker, no boot task.
OetLearner.Api.Services.AiCommandCentre.AiccServiceCollectionExtensions.AddAiCommandCentre(builder.Services);
// Command Centre modules: QA Lab, Playground and Operations, Library and exports, Knowledge with the Reading/Listening foundations, Writing Factory and Speaking Factory.
// Each adds only scoped, admin-only services (plus validators, publish adapters and review roles); the API and the ai-worker both register them.
OetLearner.Api.Services.AiCommandCentre.Qa.AiccQaServiceCollectionExtensions.AddAiccQa(builder.Services);
OetLearner.Api.Services.AiCommandCentre.Playground.AiccPlaygroundServiceCollectionExtensions.AddAiccPlayground(builder.Services);
OetLearner.Api.Services.AiCommandCentre.Library.AiccLibraryServiceCollectionExtensions.AddAiccLibrary(builder.Services);
OetLearner.Api.Services.AiCommandCentre.Knowledge.AiccKnowledgeServiceCollectionExtensions.AddAiccKnowledge(builder.Services);
OetLearner.Api.Services.AiCommandCentre.Writing.AiccWrServiceCollectionExtensions.AddAiccWriting(builder.Services);
OetLearner.Api.Services.AiCommandCentre.Speaking.AiccSpeakingServiceCollectionExtensions.AddAiccSpeaking(builder.Services);
OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdServiceCollectionExtensions.AddAiccReading(builder.Services);
// Promotional-credit protection (owner directive 2026-10-09): demotes/drops the paid API grading hop
// while the operator-entered credit grant runs low, with the AI-budget alert ladder on the balance.
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IAiCreditGuard,
    OetLearner.Api.Services.AiPipeline.AiCreditGuard>();
// Anthropic credit probe (owner directive 2026-10-15): a best-effort availability/exhaustion check with the
// configured key, because Anthropic publishes no credit-balance API. Admin page / daily report only.
builder.Services.Configure<OetLearner.Api.Services.AiPipeline.AnthropicCreditProbeOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Services.AiPipeline.AnthropicCreditProbeOptions.SectionName));
builder.Services.AddHttpClient(OetLearner.Api.Services.AiPipeline.AnthropicCreditProbeOptions.DefaultHttpClientName,
    client => { client.Timeout = TimeSpan.FromSeconds(30); });
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IAnthropicCreditProbe,
    OetLearner.Api.Services.AiPipeline.AnthropicCreditProbe>();
builder.Services.AddHostedService<OetLearner.Api.Services.AiPipeline.LiveVoiceRoutingRefresher>();
builder.Services.AddHostedService<OetLearner.Api.Services.AiPipeline.OpenAiPoolAlertWorker>();
// Owner-authored scheduled order changes (e.g. "Claude Max first from 25 Oct 2026"): applied automatically when due.
builder.Services.AddHostedService<OetLearner.Api.Services.AiPipeline.AiPipelineScheduleWorker>();
// Route-approval benchmark: executes the learner-route corpus through the real registry-backed
// dispatch path and records the run (DECISION_LOG D-004/D-005).
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiRouteBenchmarkRunner,
    OetLearner.Api.Services.Ai.AiRouteBenchmarkRunner>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiLedgerReconciliationService,
    OetLearner.Api.Services.Ai.AiLedgerReconciliationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiRawResponseStore,
    OetLearner.Api.Services.Ai.AiRawResponseStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Speaking.ISpeakingDuplicateMarker,
    OetLearner.Api.Services.Speaking.SpeakingDuplicateMarker>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IVocabularyMergeReportService,
    OetLearner.Api.Services.Reading.VocabularyMergeReportService>();
// Phase 4: admin connectivity probe. Bypasses gateway grounding +
// quota on purpose — see AiProviderConnectionTester XML doc.
builder.Services.AddHttpClient(nameof(OetLearner.Api.Services.Rulebook.AiProviderConnectionTester))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiProviderConnectionTester,
    OetLearner.Api.Services.Rulebook.AiProviderConnectionTester>();

// Live per-model capability probe. Its own named client and short per-request timeout so a
// misbehaving vendor can never consume the production call budget, and so a hung endpoint is a
// 45-second probe failure rather than a wedged request. Admin-triggered only — see the interface's
// XML doc for why this is deliberately not a hosted job.
builder.Services.AddHttpClient(OetLearner.Api.Services.Rulebook.AiProviderCapabilityProbe.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiProviderCapabilityProbe,
    OetLearner.Api.Services.Rulebook.AiProviderCapabilityProbe>();
// Admin-click prompt-cache probe: reuses the capability probe's named client above. See its XML doc.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiProviderPromptCacheProbe,
    OetLearner.Api.Services.Rulebook.AiProviderPromptCacheProbe>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.RegistryBackedProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.AnthropicProvider>();
// OpenCode Go models served on the OpenAI /responses protocol (chosen per model by the live check).
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.OpenCodeResponsesProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.GeminiNativeProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.CloudflareWorkersAiProvider>();
// GitHub Copilot / Models adapter — uses the official `Azure.AI.Inference`
// typed SDK (ChatCompletionsClient + AzureKeyCredential) against the
// chat-completions endpoint at the registered base URL (default
// https://models.github.ai/inference). DB-backed credentials live in the
// AiProviders row keyed by Code="copilot"; Phase 2 will extend this to
// a multi-account pool with auto-failover. The SDK owns its own pipeline
// (retry / timeout / transport) so no IHttpClientFactory entry is needed.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiModelProvider,
    OetLearner.Api.Services.Rulebook.CopilotAiModelProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.AiManagement.IAiCreditService,
    OetLearner.Api.Services.AiManagement.AiCreditService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAiPackageCreditService,
    OetLearner.Api.Services.Billing.AiPackageCreditService>();
builder.Services.AddScoped<OetLearner.Api.Services.ILearnerAttemptHistoryService,
    OetLearner.Api.Services.LearnerAttemptHistoryService>();
// W4: AiCreditRenewalWorker + AiAccountQuotaResetWorker register via AiCostBearingHostedServiceRegistration.

// Content Upload subsystem (Slice 2). IFileStorage sits in front of disk
// access. Wave 4: provider is runtime-selected via Storage:Provider.
builder.Services.AddSingleton<OetLearner.Api.Services.Content.IHtmlSanitizer,
    OetLearner.Api.Services.Content.HtmlSanitizerService>();

// Storage provider selector — "s3" activates S3CompatibleFileStorage.
var storageProvider = storageOptions?.Provider ?? "local";
if (storageProvider.Equals("s3", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<OetLearner.Api.Services.Content.IFileStorage,
        OetLearner.Api.Services.Content.S3CompatibleFileStorage>();
}
else
{
    builder.Services.AddSingleton<OetLearner.Api.Services.Content.IFileStorage,
        OetLearner.Api.Services.Content.LocalFileStorage>();
}
builder.Services.AddSingleton<OetLearner.Api.Services.Content.IUploadContentValidator,
    OetLearner.Api.Services.Content.MagicByteValidator>();
// Upload antivirus scanner. Effective provider is runtime-admin configurable
// with env/appsettings fallback. In production we REFUSE to boot unless the
// effective provider is a real scanner — see the fail-fast check below.
builder.Services.Configure<UploadScannerOptions>(builder.Configuration.GetSection("UploadScanner"));
builder.Services.AddSingleton<OetLearner.Api.Services.Content.IUploadScanner,
    OetLearner.Api.Services.Content.ClamAvUploadScanner>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.IChunkedUploadService,
    OetLearner.Api.Services.Content.ChunkedUploadService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.IContentPaperService,
    OetLearner.Api.Services.Content.ContentPaperService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Content.IContentConventionParser,
    OetLearner.Api.Services.Content.ContentConventionParser>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.IContentBulkImportService,
    OetLearner.Api.Services.Content.ContentBulkImportService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.RealContentFolderImporter>();
builder.Services.Configure<PdfExtractionOptions>(
    builder.Configuration.GetSection(PdfExtractionOptions.SectionName));
builder.Services.AddHttpClient("AzureDocIntel");
builder.Services.AddSingleton<OetLearner.Api.Services.Content.PdfPigPdfTextExtractor>();
builder.Services.AddSingleton<OetLearner.Api.Services.Content.IPdfTextExtractor,
    OetLearner.Api.Services.Content.AutoPdfTextExtractor>();
// P0 answer-key guard (owner Final Fix Pack, 17 Oct 2026): withholds model-answer pages from candidate case-note PDFs.
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.IWritingCaseNotePdfService,
    OetLearner.Api.Services.Writing.WritingCaseNotePdfService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCaseNoteReadingService,
    OetLearner.Api.Services.Writing.WritingCaseNoteReadingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAnswerLeakAuditService,
    OetLearner.Api.Services.Writing.WritingAnswerLeakAuditService>();
builder.Services.AddScoped<OetLearner.Api.Services.Content.IContentTextExtractionService,
    OetLearner.Api.Services.Content.ContentTextExtractionService>();
// ContentTextExtractionWorker registers through AiCostBearingHostedServiceRegistration
// (so only the ai-worker runs it in production); the extractor and service above stay
// registered everywhere because import, recovery and companion indexing call them inline.

// NOTE: The Writing sample seeder (WritingSampleSeeder) and the Writing V2
// content seeder (WritingV2ContentSeeder) were removed permanently — the
// platform now runs on real, admin-authored Writing content only. Auto-seeding
// re-created admin-deleted tasks on every deploy, so it has been retired.

// OET 2026 catalog seeder — startup load of 20+ BillingPlans + 7 BillingAddOns +
// matching ContentPackages from Data/Seeds/oet-2026-catalog.json. Disabled by
// default; enable with Content:Oet2026Catalog:Enabled=true. Idempotent UPSERT
// on Code.
builder.Services.Configure<Oet2026CatalogSeedOptions>(
    builder.Configuration.GetSection(Oet2026CatalogSeedOptions.SectionName));
// Admin tunables (area "Security and startup"): "inherit" keeps the deployment value, on/off replaces it.
builder.Services.PostConfigure<Oet2026CatalogSeedOptions>(o =>
{
    o.Enabled = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftSeedOet2026Catalog) ?? o.Enabled;
    o.CreateContentPackages = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftSeedOet2026ContentPackages) ?? o.CreateContentPackages;
});
// Register as singleton + hosted service so the admin reseed endpoint can
// resolve the same instance.
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.Oet2026CatalogSeeder>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OetLearner.Api.Services.Billing.Oet2026CatalogSeeder>());

// Wave B4 — sync canonical Stripe seed catalogue (stripe-product-catalog.v1.json)
// into BillingProducts + BillingPrices on every boot. Idempotent UPSERT on
// metadata.code; the canonical JSON also drives the StripeProductSeeder CLI so
// the local DB and the live Stripe account stay aligned.
builder.Services.AddSingleton<OetLearner.Api.Services.Billing.BillingCatalogSyncStartupTask>();
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<OetLearner.Api.Services.Billing.BillingCatalogSyncStartupTask>());

// Canonical profession taxonomy (SignupProfessionCatalog). The startup task mirrors it into the
// legacy Professions reference table on every boot — admin CRUD only mirrored its own writes, so
// seeder-born professions such as other-allied-health never propagated and the discipline filters
// that join on the reference id fell through for those learners.
builder.Services.AddScoped<OetLearner.Api.Services.Professions.IProfessionCatalogService,
    OetLearner.Api.Services.Professions.ProfessionCatalogService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Professions.ProfessionTaxonomySyncStartupTask>();

// Add-on eligibility service — enforces three-flag rule + Tutor Book
// double-charge guard. Called from /v1/billing/quote/addon and the
// checkout session creator.
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAddonEligibilityService,
    OetLearner.Api.Services.Billing.AddonEligibilityService>();

// Add-on grant processor — applies / reverses entitlement grants after
// successful payment / refund webhook. Idempotent on (subscription_id,
// addon_version_id, payment_event_id).
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAddonGrantProcessor,
    OetLearner.Api.Services.Billing.AddonGrantProcessor>();

// Tutor Book watermarking — stamps PDF with buyer + HMAC fingerprint so
// leaks are traceable.
builder.Services.AddSingleton<OetLearner.Api.Services.TutorBook.ITutorBookWatermarkService,
    OetLearner.Api.Services.TutorBook.TutorBookWatermarkService>();
// Reading Authoring subsystem (Slices R1–R7).
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingStructureService,
    OetLearner.Api.Services.Reading.ReadingStructureService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingPolicyService,
    OetLearner.Api.Services.Reading.ReadingPolicyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingGradingService,
    OetLearner.Api.Services.Reading.ReadingGradingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingAttemptService,
    OetLearner.Api.Services.Reading.ReadingAttemptService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingTutorService,
    OetLearner.Api.Services.Reading.ReadingTutorService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingRevisionExportService,
    OetLearner.Api.Services.Reading.ReadingRevisionExportService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingCorrectionDryRunService,
    OetLearner.Api.Services.Reading.ReadingCorrectionDryRunService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingCorrectionApplyService,
    OetLearner.Api.Services.Reading.ReadingCorrectionApplyService>();
// Reading Pathway subsystem (Reading Module Pathway Plan).
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingLearnerPathwayService, OetLearner.Api.Services.Reading.ReadingLearnerPathwayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.ISkillScoringService, OetLearner.Api.Services.Reading.SkillScoringService>();
// Listening Pathway subsystem (OET_LISTENING_MODULE_PATHWAY.md §5–§6 / A6+A7).
// IListeningPathwayGenerator is a pure-function service so registering it as
// a singleton avoids per-request allocation; the others touch DbContext.
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningLearnerPathwayService, OetLearner.Api.Services.Listening.ListeningLearnerPathwayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningSkillScoringService, OetLearner.Api.Services.Listening.ListeningSkillScoringService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningLearnerGradingService, OetLearner.Api.Services.Listening.ListeningLearnerGradingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningLessonService, OetLearner.Api.Services.Listening.ListeningLessonService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningStrategyService, OetLearner.Api.Services.Listening.ListeningStrategyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningMockService, OetLearner.Api.Services.Listening.ListeningMockService>();
// Listening dictation drill subsystem (Phase 4 of OET_LISTENING_MODULE_PATHWAY.md §14).
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IDictationService, OetLearner.Api.Services.Listening.DictationService>();
// Listening pronunciation library — SM-2 spaced repetition (Phase 4 of §15).
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IPronunciationService, OetLearner.Api.Services.Listening.PronunciationService>();
// Phase 3 daily plan + adaptive practice selection (§8, §10).
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningDailyPlanService, OetLearner.Api.Services.Listening.ListeningDailyPlanService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningPracticeSelectionService, OetLearner.Api.Services.Listening.ListeningPracticeSelectionService>();
builder.Services.AddSingleton<OetLearner.Api.Services.Listening.IListeningPathwayGenerator, OetLearner.Api.Services.Listening.ListeningPathwayGenerator>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IDailyPlanService, OetLearner.Api.Services.Reading.DailyPlanService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IPracticeSelectionService, OetLearner.Api.Services.Reading.PracticeSelectionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingVocabularyService, OetLearner.Api.Services.Reading.ReadingVocabularyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingExplanationService, OetLearner.Api.Services.Reading.ReadingExplanationService>();
// Reading review (owner brief 21 Oct 2026): authoring-time "Source Evidence & Reasoning" for every question. The worker is
// registered through AiCostBearingHostedServiceRegistration (every generation is a paid provider call).
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingReasoningService, OetLearner.Api.Services.Reading.ReadingReasoningService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IReadingPassageQnaService, OetLearner.Api.Services.Reading.ReadingPassageQnaService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IStreakService, OetLearner.Api.Services.Reading.StreakService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IXpService, OetLearner.Api.Services.Reading.XpService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.ILessonService, OetLearner.Api.Services.Reading.LessonService>();
builder.Services.AddScoped<OetLearner.Api.Services.Reading.IStrategyService, OetLearner.Api.Services.Reading.StrategyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.ListeningLearnerService>();
builder.Services.AddScoped<OetLearner.Api.Services.Assessment.AssessmentTechnicalHoldService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningExplanationService,
    OetLearner.Api.Services.Listening.ListeningExplanationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningQuestionQnaService,
    OetLearner.Api.Services.Listening.ListeningQuestionQnaService>();
builder.Services.AddScoped<OetLearner.Api.Services.Listening.IListeningStructureService,
    OetLearner.Api.Services.Listening.ListeningStructureService>();
// Listening sample ingester (Slice E of docs/LISTENING-INGESTION-PRD.md).
// Disabled by default — operator opts in via Seed:ListeningSamples:Enabled=true.
builder.Services.Configure<OetLearner.Api.Services.Listening.ListeningSampleSeederOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Services.Listening.ListeningSampleSeederOptions.SectionName));
builder.Services.Configure<OetLearner.Api.Services.Listening.ListeningStarterContentSeederOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Services.Listening.ListeningStarterContentSeederOptions.SectionName));
builder.Services.PostConfigure<OetLearner.Api.Services.Listening.ListeningSampleSeederOptions>(o =>
    o.Enabled = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftSeedListeningSamples) ?? o.Enabled);
builder.Services.PostConfigure<OetLearner.Api.Services.Listening.ListeningStarterContentSeederOptions>(o =>
    o.Enabled = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftSeedListeningStarter) ?? o.Enabled);
builder.Services.AddScoped<
    OetLearner.Api.Services.Listening.IListeningStarterContentSeeder,
    OetLearner.Api.Services.Listening.ListeningStarterContentSeeder>();
builder.Services.AddScoped<
    OetLearner.Api.Services.Listening.IListeningSampleSeeder,
    OetLearner.Api.Services.Listening.ListeningSampleSeeder>();

// Mock sample seeder (Development only). On startup, ingests three fully-
// assembled draft MockBundle rows from `Project Real Content/` so the admin
// (and learner) can immediately preview the new mock wizard + flow.
// Idempotent (slug-keyed); non-fatal on failure.
builder.Services.Configure<OetLearner.Api.Services.Seeding.MockSampleSeederOptions>(
    builder.Configuration.GetSection(OetLearner.Api.Services.Seeding.MockSampleSeederOptions.SectionName));
builder.Services.PostConfigure<OetLearner.Api.Services.Seeding.MockSampleSeederOptions>(o =>
    o.Enabled = OetLearner.Api.Services.TunableConfig.Tunables.TriState(OetLearner.Api.Services.TunableConfig.Tunables.SecurityLeftSeedMockSamples) ?? o.Enabled);
builder.Services.AddScoped<OetLearner.Api.Services.Seeding.MockSampleSeeder>();
builder.Services.AddHostedService<OetLearner.Api.Services.Reading.ReadingAttemptExpireWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Listening.ListeningAttemptExpireWorker>();
builder.Services.AddHostedService<OetLearner.Api.Services.Content.AdminUploadCleanupWorker>();
// AI gateway composition (W2 of the AI cost/reliability remediation)
// The concrete AiGatewayService is registered ONCE and exposed as
// IAiGatewayCoreExecutor. IAiGatewayService — the interface ~40 call sites
// already inject — resolves to CoordinatedAiGatewayService, which opens a
// durable AiOperation, delegates to the core executor, and reconciles the
// outcome. AiExecutionCoordinator injects IAiGatewayCoreExecutor and NEVER
// IAiGatewayService, so there is no cycle; AiGatewayRequest.OperationId is the
// second, structural recursion fence. AiGatewayCompositionTests asserts both.
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.AiGatewayService>();
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiGatewayCoreExecutor>(
    sp => sp.GetRequiredService<OetLearner.Api.Services.Rulebook.AiGatewayService>());
builder.Services.AddScoped<OetLearner.Api.Services.Rulebook.IAiGatewayService,
    OetLearner.Api.Services.Ai.CoordinatedAiGatewayService>();

// Writing Module V2 prompt templates (OET_WRITING_MODULE_PATHWAY.md §12+§13)
// Singleton registry so the 10 templates (coach, rewrite, scenario.generate,
// exemplar.embed, appeal, canon.detect, drill.grade, outline, paraphrase, ask)
// resolve consistently across every Writing V2 service. The registrar runs
// inline below so prompt-template misconfig fails fast at boot, not at the
// first learner-visible request — every expected feature code is probed via
// WritingPromptTemplateRegistrar.AssertAllExpectedTemplatesRegistered.
builder.Services.AddSingleton<OetLearner.Api.Services.Rulebook.IWritingPromptTemplateRegistry>(_ =>
{
    var registry = new OetLearner.Api.Services.Rulebook.WritingPromptTemplateRegistry();
    OetLearner.Api.Services.Rulebook.WritingPromptTemplateRegistrar.RegisterWritingV2Templates(registry);
    return registry;
});

// Phase 5 — AI Tool Calling
// All AI-tool services are Scoped so the registry, invoker, and executors
// share the per-request LearnerDbContext. The grant cache remains process-
// wide because IMemoryCache is a Singleton — InvalidateFeature() therefore
// fans out to every subsequent request regardless of which scope mutates
// it. (Phase 6c hardening — making the registry Singleton crashed DI
// validation because it captured Scoped IEnumerable<IAiToolExecutor>.)
builder.Services.Configure<OetLearner.Api.Services.AiTools.AiToolOptions>(
    builder.Configuration.GetSection("AiTool"));
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolRegistry,
    OetLearner.Api.Services.AiTools.AiToolRegistry>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolInvoker,
    OetLearner.Api.Services.AiTools.AiToolInvoker>();

// Developer-assistant tool executors (admin chatbot: read/search/list the
// codebase, SELECT-only DB reads, guarded write/commit/run/deploy-preview).
// Deny-by-default still holds: each resolves only for features holding an
// AiFeatureToolGrant row (AiToolCatalogSeederHostedService grants the
// ai_assistant.admin set at startup; learner features stay on the
// LearnerSafeToolCodes allowlist in AiToolRegistry).
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Safety.ISafetyGuard,
    OetLearner.Api.Services.AiAssistant.Safety.SafetyGuard>();
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.Safety.ISecretScanner,
    OetLearner.Api.Services.AiAssistant.Safety.SecretScanner>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Safety.IBackupService,
    OetLearner.Api.Services.AiAssistant.Safety.BackupService>();
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.Safety.ICircuitBreaker,
    OetLearner.Api.Services.AiAssistant.Safety.CircuitBreaker>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Indexing.ICodeChunker,
    OetLearner.Api.Services.AiAssistant.Indexing.CodeChunker>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Indexing.ICodebaseIndexer,
    OetLearner.Api.Services.AiAssistant.Indexing.CodebaseIndexer>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.Indexing.ICodebaseRetriever,
    OetLearner.Api.Services.AiAssistant.Indexing.CodebaseRetriever>();
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.Tools.IWebSearchProvider,
    OetLearner.Api.Services.AiAssistant.Tools.StubWebSearchProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.ReadFileTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.SearchCodebaseTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.RetrieveCodebaseTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.ListDirectoryTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.QueryDatabaseTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.WriteFileTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.RunCommandTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.GitTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.DeployTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiAssistant.Tools.WebSearchTool>();
builder.Services.AddHostedService<OetLearner.Api.Services.AiAssistant.Indexing.CodebaseIndexerHostedService>();

// 7-tool catalog (Phase 5 v1). Deny-by-default — admins grant per feature.
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.LookupRulebookRuleTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.LookupVocabularyTermTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.GetUserRecentAttemptsTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.SearchRecallSetTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.SaveUserNoteTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.BookmarkRecallTermTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.FetchDictionaryDefinitionTool>();

// Companion action layer (S1.5). Still deny-by-default: these resolve only for
// features that hold an AiFeatureToolGrant row, and only for feature codes on
// AiToolRegistry.LearnerSafeToolCodes.
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionFindDestinationTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionOpenDestinationTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionContinueLastActivityTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionShowAllowanceTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionAddPlanItemTool>();

// Study-plan proposal store (DB-backed via CompanionPendingProposals, kind study_plan).
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.Tools.CompanionStudyPlanProposalStore>();

builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionGetStudyPlanTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionPreviewStudyPlanTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionCreateStudyPlanTool>();

// SAMI Wave 1: memory spine, Error DNA, journeys, availability, next-best-action
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionMemoryService,
    OetLearner.Api.Services.Companion.CompanionMemoryService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.IErrorDnaService,
    OetLearner.Api.Services.Companion.ErrorDnaService>();
// F-004 effective-dated exam-version resolver (approved rows only; never guesses).
builder.Services.AddScoped<OetLearner.Api.Services.IExamVersionResolver,
    OetLearner.Api.Services.ExamVersionResolver>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionJourneyService,
    OetLearner.Api.Services.Companion.CompanionJourneyService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionAvailabilityService,
    OetLearner.Api.Services.Companion.CompanionAvailabilityService>();
// F-117 / G05: learner Google Calendar, busy times only; shrinks (never adds) study capacity.
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionCalendarService,
    OetLearner.Api.Services.Companion.CompanionCalendarService>();
builder.Services.AddScoped<OetLearner.Api.Services.Planner.INextBestActionService,
    OetLearner.Api.Services.Planner.NextBestActionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Billing.IAiCreditCostService,
    OetLearner.Api.Services.Billing.AiCreditCostService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Billing.AiGradingCreditCostRefreshWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionHandoffService,
    OetLearner.Api.Services.Companion.CompanionHandoffService>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionOpsService,
    OetLearner.Api.Services.Companion.CompanionOpsService>();
// Error-DNA feeder: published writing findings become the learner's evidenced recurring errors.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingErrorDnaFeeder,
    OetLearner.Api.Services.Writing.WritingErrorDnaFeeder>();
// Score-import proposal store (DB-backed, per user+thread): preview → confirm later turn.
// Scoped: proposals persist in CompanionPendingProposals so a restart or reconnect
// cannot silently lose the confirmation task (completion plan P03).
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.Tools.CompanionScoreProposalStore>();
// One save path for confirmed scores, shared by the chat confirm tool and the learner
// panel endpoints so the two can never diverge on memory kinds, provenance or the
// official-result comparison.
builder.Services.AddScoped<OetLearner.Api.Services.Companion.CompanionScoreConfirmationService>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionDiagnosticStatusTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionSetReminderTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionReportAnswerTool>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionEvidenceProjection,
    OetLearner.Api.Services.Companion.CompanionEvidenceProjection>();
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionProgressNotificationService,
    OetLearner.Api.Services.Companion.CompanionProgressNotificationService>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionRecordScoresTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionConfirmScoresTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionSetAvailabilityTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionSetPreferenceTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionStartJourneyTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionNextBestActionTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionTrainMistakesTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionWhyScoreChangeTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionWeeklyReportTool>();
// F-045/F-070 Learning Fingerprint — read-only analysis of the learner's OWN graded
// Reading answers: confidence vs accuracy, answer changing, pace against their own
// median, distractor pattern, and the knowledge-vs-confidence/pace separation.
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionLearningFingerprintTool>();
// F-088 — pronunciation evidence, read from the DEDICATED pronunciation service's own
// acoustic measurements (never derived from a transcript), plus the route into it.
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionPronunciationEvidenceTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionRequestHandoffTool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionUpgradeTool>();
// Live package catalogue for Sami: names, section headings, prices, validity and inclusions read from the
// billing rows and the admin overlay at call time (read-only), never from model memory.
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionCatalogTool>();
// The canonical, admin-editable brand profile (D-016): the approved facts about OET with Dr Ahmed Hesham that Sami
// promotes from. Read-only, live on the next call, never model memory.
builder.Services.AddScoped<OetLearner.Api.Services.Companion.ICompanionBrandProfileService,
    OetLearner.Api.Services.Companion.CompanionBrandProfileService>();
builder.Services.AddScoped<OetLearner.Api.Services.AiTools.IAiToolExecutor,
    OetLearner.Api.Services.AiTools.Tools.CompanionBrandProfileTool>();
// SAMI live response run (13 Oct 2026): admin-only, on-demand, confirmed run of the 200 canonical
// questions against the production candidate chatbot (calls the paid provider; never CI, never scheduled).
builder.Services.AddSingleton<OetLearner.Api.Services.Companion.ISamiLiveRunService,
    OetLearner.Api.Services.Companion.SamiLiveRunService>();
// Live-run assets (synthetic and uploaded files) and the clean-state reset for the TEST learner.
builder.Services.AddSingleton<OetLearner.Api.Services.Companion.SamiLiveAssetStore>();
builder.Services.AddSingleton<OetLearner.Api.Services.Companion.ISamiTestLearnerState,
    OetLearner.Api.Services.Companion.SamiTestLearnerState>();

// External-network tool HTTP client — strict timeout, no auto-redirect, no
// proxy passthrough. The tool itself enforces host allowlist + max-bytes.
builder.Services.AddHttpClient(
    OetLearner.Api.Services.AiTools.Tools.FetchDictionaryDefinitionTool.HttpClientName,
    c =>
    {
        c.Timeout = TimeSpan.FromSeconds(5);
        c.DefaultRequestHeaders.Clear();
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
    });

// Catalog seeder — one-shot at startup, idempotent. Mirrors the
// WritingSampleSeeder pattern: hosted service that opens its own scope.
builder.Services.AddHostedService<OetLearner.Api.Services.AiTools.AiToolCatalogSeederHostedService>();

// AI Assistant orchestrator (Phase A–H). Multi-role conversational agent.
builder.Services.Configure<OetLearner.Api.Services.AiAssistant.AiAssistantOptions>(
    builder.Configuration.GetSection("AiAssistant"));
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.SystemPrompts.ISystemPromptProvider,
    OetLearner.Api.Services.AiAssistant.SystemPrompts.SystemPromptProvider>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.IAiAssistantOrchestrator,
    OetLearner.Api.Services.AiAssistant.AiAssistantOrchestrator>();
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.IAiAssistantGateway,
    OetLearner.Api.Services.AiAssistant.AiAssistantGateway>();
// Server-owned assistant turns: a turn survives the socket that started it (owner directive,
// Sami candidate retest — chat persistence/reconnection). Singleton because it only holds
// the hub context and scope factory; every turn resolves its own scope.
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.IAssistantTurnHost,
    OetLearner.Api.Services.AiAssistant.AssistantTurnHost>();
// PDFs read on the server with typed outcomes (encrypted / corrupt / scanned / too large).
builder.Services.AddScoped<OetLearner.Api.Services.AiAssistant.IAssistantDocumentService,
    OetLearner.Api.Services.AiAssistant.AssistantDocumentService>();
// Admin-only, on-demand provider/model comparison for Sami (runs only when an admin starts it).
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.IAssistantComparisonRunner,
    OetLearner.Api.Services.AiAssistant.AssistantComparisonRunner>();
// Admin-only, on-demand OpenCode Go live check (discovers the key's models, measures protocol, reasoning
// efforts, streaming, tools and one real Sami turn per model; runs only when an admin starts it).
builder.Services.AddSingleton<OetLearner.Api.Services.AiAssistant.IOpenCodeGoLiveCheck,
    OetLearner.Api.Services.AiAssistant.OpenCodeGoLiveCheck>();

// Phase 6b — backfill voice provider rows (TTS/ASR/Phoneme) into the
// AiProviders registry so admins see them in /admin/ai-providers.
// Strictly additive: never overwrites existing rows; selectors still
// read credentials from existing options sources.
builder.Services.AddHostedService<OetLearner.Api.Services.Voice.AiVoiceProviderSeeder>();
// Registered AFTER the voice seeder so an env-derived whisper-asr row (if any)
// wins creation; this seeder only backfills missing canonical rows keyless so
// admins can paste a key in /admin/ai-providers and the integration just works.
builder.Services.AddHostedService<OetLearner.Api.Services.Ai.CoreAiProviderSeeder>();
// Admin Documentation Center — idempotently seeds the 15 evidence-grade
// specialist reports + Master Dossier, straight to Published (owner directive
// 2026-09-23: nothing ships in Draft/Pending).
builder.Services.AddHostedService<OetLearner.Api.Services.Seeding.DocumentationCenterSeeder>();
builder.Services.AddHostedService<OetLearner.Api.Services.AiAssistant.AiAssistantFeatureRouteSeeder>();
builder.Services.AddHostedService<OetLearner.Api.Services.Seeding.AntigravityGatewaySeedHostedService>();
// UBAG OpenAI facade provider row (Code="ubag", OpenAiCompatible dialect).
// Strictly additive: seeds the row keyless/inactive when UBAG_OET_PAT is
// absent; routing stays fully admin-owned via /admin/ai-providers/ubag.
builder.Services.AddHostedService<OetLearner.Api.Services.Seeding.UbagProviderSeedHostedService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Seeding.UbagModelSyncHostedService>();
builder.Services.AddScoped<OetLearner.Api.Services.Grammar.IGrammarDraftService,
    OetLearner.Api.Services.Grammar.GrammarDraftService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingDraftService,
    OetLearner.Api.Services.Writing.WritingDraftService>();
builder.Services.AddScoped<OetLearner.Api.Services.Grammar.IGrammarPublishGateService,
    OetLearner.Api.Services.Grammar.GrammarPublishGateService>();
builder.Services.AddScoped<OetLearner.Api.Services.Grammar.IGrammarEntitlementService,
    OetLearner.Api.Services.Grammar.GrammarEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingOptionsProvider,
    OetLearner.Api.Services.Writing.WritingOptionsProvider>();
builder.Services.AddScoped<IWritingEntitlementService,
    OetLearner.Api.Services.Writing.WritingEntitlementService>();
builder.Services.AddScoped<OetLearner.Api.Services.Ai.IAiCreditReservationService,
    OetLearner.Api.Services.Ai.AiCreditReservationService>();
// Free Mocks — per-learner free AI-graded Writing/Speaking sample (designation + once-only claim).
builder.Services.AddScoped<OetLearner.Api.Services.FreeSamples.IFreeSampleService,
    OetLearner.Api.Services.FreeSamples.FreeSampleService>();
// Free Practice Campaign (10 Nov 2026) — the one gatekeeper of the promotional allowance. Scoped: it memoises per request.
builder.Services.AddScoped<OetLearner.Api.Services.FreePractice.IFreePracticeService,
    OetLearner.Api.Services.FreePractice.FreePracticeService>();
// One-time 600-credit Free Practice Trial (8 Dec 2026): the wallet, its admin service and the settlement sweep.
builder.Services.AddScoped<OetLearner.Api.Services.FreePractice.IFreeTrialService,
    OetLearner.Api.Services.FreePractice.FreeTrialService>();
builder.Services.AddScoped<OetLearner.Api.Services.FreePractice.FreeTrialAdminService>();
builder.Services.AddHostedService<OetLearner.Api.Services.FreePractice.FreeTrialSweepWorker>();

// Writing Module V2 services and crons (OET_WRITING_MODULE_PATHWAY.md §WS5)
// Config root bound from appsettings.json:Writing.* — feature flags,
// daily caps, cron toggles, OCR provider keys.
builder.Services.Configure<OetLearner.Api.Services.Writing.Configuration.WritingV2Options>(
    builder.Configuration.GetSection(OetLearner.Api.Services.Writing.Configuration.WritingV2Options.SectionName));
// Event bus is singleton — opens scopes per dispatch so handlers see fresh DbContext.
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.Events.IWritingEventBus,
    OetLearner.Api.Services.Writing.Events.WritingEventBus>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Events.IWritingEventHandler<OetLearner.Api.Services.Writing.Events.WritingGradeReady>,
    OetLearner.Api.Services.Writing.Events.WritingGradeReadyHubEventHandler>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Events.IWritingEventHandler<OetLearner.Api.Services.Writing.Events.WritingGradeReady>,
    OetLearner.Api.Services.Writing.Paper.WritingPaperRegradeNoticeHandler>();
// Canon engine — scoped so it can consume scoped IAiGatewayService;
// internal compiled-Regex cache lives across requests via a static cache in the implementation.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCanonEngine,
    OetLearner.Api.Services.Writing.WritingCanonEngine>();
// Pure pathway generator — no DB, no DI dependencies; safe as singleton.
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.IWritingPathwayGenerator,
    OetLearner.Api.Services.Writing.WritingPathwayGenerator>();
// Scoped services (one per HTTP request) — every method takes UserId first.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingOnboardingService,
    OetLearner.Api.Services.Writing.WritingOnboardingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingPathwayServiceV2,
    OetLearner.Api.Services.Writing.WritingPathwayServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingDailyPlanServiceV2,
    OetLearner.Api.Services.Writing.WritingDailyPlanServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingPracticeSelectionService,
    OetLearner.Api.Services.Writing.WritingPracticeSelectionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingScenarioService,
    OetLearner.Api.Services.Writing.WritingScenarioService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCanonService,
    OetLearner.Api.Services.Writing.WritingCanonService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingLessonServiceV2,
    OetLearner.Api.Services.Writing.WritingLessonServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingMockService,
    OetLearner.Api.Services.Writing.WritingMockService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingReadinessService,
    OetLearner.Api.Services.Writing.WritingReadinessService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCoachServiceV2,
    OetLearner.Api.Services.Writing.WritingCoachServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingOcrService,
    OetLearner.Api.Services.Writing.WritingOcrService>();
// Paper-Based Writing Assessment (owner brief 16 Oct 2026; docs/WRITING-PAPER-BASED.md).
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.Paper.WritingPaperHandoffTokens>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperSettingsService,
    OetLearner.Api.Services.Writing.Paper.WritingPaperSettingsService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperVisionReader,
    OetLearner.Api.Services.Writing.Paper.WritingPaperVisionReader>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperService,
    OetLearner.Api.Services.Writing.Paper.WritingPaperService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperProcessingService,
    OetLearner.Api.Services.Writing.Paper.WritingPaperProcessingService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperAdminService,
    OetLearner.Api.Services.Writing.Paper.WritingPaperAdminService>();
// Paper-Based word review and the verified handwriting memory (owner directive 13 Nov 2026; docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md).
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.WritingPaperVerifiedWordStore>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.WritingPaperWordReviewNotifier>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Paper.IWritingPaperWordReviewService,
    OetLearner.Api.Services.Writing.Paper.WritingPaperWordReviewService>();
builder.Services.AddHostedService<OetLearner.Api.Services.Writing.Paper.WritingPaperRetentionWorker>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingModerationService,
    OetLearner.Api.Services.Writing.WritingModerationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAnnotationService,
    OetLearner.Api.Services.Writing.WritingAnnotationService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingHeuristicPreAssessmentService,
    OetLearner.Api.Services.Writing.WritingHeuristicPreAssessmentService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAdminAnalyticsService,
    OetLearner.Api.Services.Writing.WritingAdminAnalyticsService>();
// OET Writing exam-faithful closure: unified task authoring + JSON import/export,
// the ContentPaper→Scenario publish bridge, and learner attempt-event ingestion.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTaskAuthoringService,
    OetLearner.Api.Services.Writing.WritingTaskAuthoringService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTaskCaseNotesService,
    OetLearner.Api.Services.Writing.WritingTaskCaseNotesService>();
// Addendum Rev8: the independent semantic Model Answer validator shares the
// generator's rule pack and runs in every store path (generate/import/revalidate).
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingModelAnswerSemanticValidator,
    OetLearner.Api.Services.Writing.WritingModelAnswerSemanticValidator>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTaskModelAnswerService,
    OetLearner.Api.Services.Writing.WritingTaskModelAnswerService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingModelAnswerSignOffService,
    OetLearner.Api.Services.Writing.WritingModelAnswerSignOffService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTaskProjectionService,
    OetLearner.Api.Services.Writing.WritingTaskProjectionService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCataloguePreflightService,
    OetLearner.Api.Services.Writing.WritingCataloguePreflightService>();
// Addendum Rev8 §16-§17: 100% published-task load-integrity scan (Nursing P0 gate).
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTaskLoadIntegrityService,
    OetLearner.Api.Services.Writing.WritingTaskLoadIntegrityService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAttemptEventService,
    OetLearner.Api.Services.Writing.WritingAttemptEventService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingTutorReviewService,
    OetLearner.Api.Services.Writing.WritingTutorReviewService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingMarkingVoiceNoteService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAnalyticsServiceV2,
    OetLearner.Api.Services.Writing.WritingAnalyticsServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingMistakeService,
    OetLearner.Api.Services.Writing.WritingMistakeService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingContentAuditService,
    OetLearner.Api.Services.Writing.WritingContentAuditService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingShowcaseService,
    OetLearner.Api.Services.Writing.WritingShowcaseService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingRewriteService,
    OetLearner.Api.Services.Writing.WritingRewriteService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingParaphraseService,
    OetLearner.Api.Services.Writing.WritingParaphraseService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAskService,
    OetLearner.Api.Services.Writing.WritingAskService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingOutlineService,
    OetLearner.Api.Services.Writing.WritingOutlineService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingScenarioGeneratorService,
    OetLearner.Api.Services.Writing.WritingScenarioGeneratorService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingDraftServiceV2,
    OetLearner.Api.Services.Writing.WritingDraftServiceV2>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingMyWorkService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCaseNoteHighlightService,
    OetLearner.Api.Services.Writing.WritingCaseNoteHighlightService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAssessmentPreflightService,
    OetLearner.Api.Services.Writing.WritingAssessmentPreflightService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingAssessmentV11ResultService,
    OetLearner.Api.Services.Writing.WritingAssessmentV11ResultService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingAssessmentV11RuleEngine>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingCalibrationReleaseService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingModelAnswerService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingSubmissionEvaluationPipeline,
    OetLearner.Api.Services.Writing.WritingSubmissionEvaluationPipeline>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingReReviewService,
    OetLearner.Api.Services.Writing.WritingReReviewService>();
// WAI-03: Max-first grade chain budgets + auto re-queue, and the deploy-restart
// requeue (API slots and the ai-worker both grade, so both register it).
// Budgets are admin tunables (area Writing), read live inside WritingGradeChainOptions; no configuration section is bound.
builder.Services.AddOptions<OetLearner.Api.Services.Writing.WritingGradeChainOptions>();
builder.Services.AddHostedService<OetLearner.Api.Services.Writing.WritingGradeShutdownRequeue>();
// Secondary Writing reviewer (writing.grade.review, GPT-6.1 Sol on the writing-codex-sub route). Scoped like the
// pipeline that takes it as an optional last constructor parameter; limits bind from Writing:Review with in-class
// defaults. FeatureFlags writing_ai_reviewer / writing_ai_reviewer_shadow switch it (see WritingGradeReviewer).
builder.Services.AddOptions<OetLearner.Api.Services.Writing.Review.WritingReviewOptions>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.Review.IWritingGradeReviewer,
    OetLearner.Api.Services.Writing.Review.WritingGradeReviewer>();
// Durable reviewer performance rows for the dashboard and the daily report (owner directive 2026-10-15).
// Best effort and off the candidate critical path: it uses its own DI scope and swallows every failure.
builder.Services.AddSingleton<OetLearner.Api.Services.Ai.Review.IAiReviewerRunRecorder,
    OetLearner.Api.Services.Ai.Review.AiReviewerRunRecorder>();
// Reviewer performance + the automated Daily AI Cost & Usage Report (owner directive 2026-10-15). The report
// separates API USD costs from subscription usage, never invents a subscription percentage and never presents an
// estimate as a provider-verified invoice.
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.IReviewerPerformanceService,
    OetLearner.Api.Services.AiPipeline.ReviewerPerformanceService>();
builder.Services.AddScoped<OetLearner.Api.Services.AiReporting.IAiCostReportService,
    OetLearner.Api.Services.AiReporting.AiCostReportService>();
// Read-only OCR / reviewer-token / candidate-Sami monitoring (owner directive 2026-10-17): measures, never gates.
builder.Services.AddScoped<OetLearner.Api.Services.AiReporting.IAiMonitoringService,
    OetLearner.Api.Services.AiReporting.AiMonitoringService>();
builder.Services.AddHostedService<OetLearner.Api.Services.AiReporting.AiCostReportWorker>();
// Shared secondary-reviewer capacity for Writing AND Speaking: one bounded FIFO gate + one automatic API fallback, both
// static singletons so the Writing (DI) reviewer and the static Speaking reviewer use the same limits. Every limit is an
// admin tunable (ai.reviewer_*, Admin > Settings > All backend tunables) read live; nothing is configured at startup.
// WAI-05: QA-only per-learner grade fault switch (FeatureFlags rows; off by default).
builder.Services.AddScoped<OetLearner.Api.Services.Writing.WritingQaFault>();
// Writing AI subscription routing (owner directive 2026-09-29): quota gauge +
// Claude-20x→Codex selector behind the six writing feature codes.
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.IWritingSubscriptionQuotaService,
    OetLearner.Api.Services.Writing.WritingSubscriptionQuotaService>();
// AI Pipeline Control Center phase 2 (owner directive 2026-10-09): codex sidecar gauge + usage/cost overview.
builder.Services.AddSingleton<OetLearner.Api.Services.Writing.ICodexSubscriptionQuotaService,
    OetLearner.Api.Services.Writing.CodexSubscriptionQuotaService>();
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.IAiPipelineOverviewService,
    OetLearner.Api.Services.AiPipeline.AiPipelineOverviewService>();
// Writing/Speaking cost breakdown by processing stage (owner directive 2026-10-10): read-only aggregation.
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.ICostBreakdownService,
    OetLearner.Api.Services.AiPipeline.AiCostBreakdownService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingSubscriptionSelector,
    OetLearner.Api.Services.Writing.WritingSubscriptionSelector>();
// Subscription-account rotation (owner directive 2026-10-10): one container per account; the pool
// permutes the hops of one engine group per run by remaining quota and never writes the saved order.
builder.Services.Configure<OetLearner.Api.Services.AiPipeline.SubscriptionAccountPoolOptions>(
    builder.Configuration.GetSection("SubscriptionPool"));
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.ISubscriptionAccountPool,
    OetLearner.Api.Services.AiPipeline.SubscriptionAccountPool>();
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.ISubscriptionAccountStateProvider,
    OetLearner.Api.Services.AiPipeline.SubscriptionAccountStateProvider>();
// Codex access tokens (owner directive 2026-10-21): the admin-pasted per-account token, its encrypted store and the
// on-demand sidecar check. Neither touches the saved order, the rotation pool or the Max record.
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.ICodexAccessTokenStore,
    OetLearner.Api.Services.AiPipeline.CodexAccessTokenStore>();
builder.Services.AddSingleton<OetLearner.Api.Services.AiPipeline.ICodexSidecarCredentialChecker,
    OetLearner.Api.Services.AiPipeline.CodexSidecarCredentialChecker>();
// Claude Max model probe (owner directive 2026-10-21): one tiny real call on one model id at one effort, so the
// owner can prove a model (for example claude-haiku-5-5) is really served by that account's subscription.
// Admin click only; it writes nothing and never runs on a schedule or in CI.
builder.Services.AddScoped<OetLearner.Api.Services.AiPipeline.IClaudeSidecarModelProbe,
    OetLearner.Api.Services.AiPipeline.ClaudeSidecarModelProbe>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingSubmissionService,
    OetLearner.Api.Services.Writing.WritingSubmissionService>();
// Result-visibility config + learner-facing gated feedback (spec §15.2/§15.3, WS-B4 Section D/E).
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingResultVisibilityService,
    OetLearner.Api.Services.Writing.WritingResultVisibilityService>();
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingResultFeedbackService,
    OetLearner.Api.Services.Writing.WritingResultFeedbackService>();
// Buddy System (spec §23.5) — opt-in matching + chat + weekly check-ins.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingBuddyService,
    OetLearner.Api.Services.Writing.WritingBuddyService>();
// 50-letter calibration harness (spec §33) — pre-release AI agreement gate.
builder.Services.AddScoped<OetLearner.Api.Services.Writing.IWritingCalibrationService,
    OetLearner.Api.Services.Writing.WritingCalibrationService>();
// HttpClient used by OCR to call Google Cloud Vision REST endpoint.
builder.Services.AddHttpClient("writing-ocr-gcv");
// 8 hosted crons — gated by Writing:CronsEnabled (default true) inside
// WritingCronBase. W4 registers them only on ai-worker / API drain-on.

// Private Speaking Sessions
builder.Services.Configure<ZoomOptions>(builder.Configuration.GetSection("Zoom"));
builder.Services.AddHttpClient("ZoomApi");
builder.Services.AddHttpClient("ZoomAuth");
builder.Services.AddHttpClient("GoogleCalendar");
builder.Services.AddSingleton<ZoomMeetingService>();
builder.Services.AddScoped<PrivateSpeakingCalendarService>();
builder.Services.AddScoped<PrivateSpeakingService>();
builder.Services.AddScoped<LiveClassService>();
builder.Services.AddScoped<OetLearner.Api.Services.LiveClasses.LiveClassRecordingService>();
builder.Services.AddScoped<OetLearner.Api.Services.LiveClasses.LiveClassRecordingProcessingService>();

// Wave A1 — Zoom tutor stack: tutor profile + availability + earnings,
// and learner-facing class feedback. See OET_ZOOM_INTEGRATION_PLAN.md §7-§9.
builder.Services.AddScoped<OetLearner.Api.Services.Classes.ITutorService,
    OetLearner.Api.Services.Classes.TutorService>();
builder.Services.AddScoped<OetLearner.Api.Services.Classes.IClassFeedbackService,
    OetLearner.Api.Services.Classes.ClassFeedbackService>();
builder.Services.AddScoped<OetLearner.Api.Services.Classes.IClassNotificationService, OetLearner.Api.Services.Classes.ClassNotificationService>();

OetLearner.Api.Services.Ai.AiCostBearingHostedServiceRegistration.Add(
    builder.Services,
    builder.Configuration,
    enableAiCostBearingWorkers,
    oetRunModeIsWorker);

// Remote-worker boundary (OET-RWP/1): options always bound; services, producers, appliers, the reaper and the hosted workers
// only on PostgreSQL. Everything is OFF until the remote_jobs_* feature flags are enabled (see docs/ops/REMOTE-WORKER.md).
OetLearner.Api.Services.RemoteJobs.RemoteJobsServiceCollectionExtensions.AddRemoteJobs(
    builder.Services,
    builder.Configuration,
    remoteJobsPostgres,
    oetRunModeIsWorker);

if (builder.Environment.IsDevelopment() && File.Exists(QaMailbox.FixturePath))
{
    builder.Services.AddSingleton<IEmailSender, QaMailbox>();
    builder.Services.AddSingleton<IOtpDeliveryOrchestrator, QaMailbox>();
}

var app = builder.Build();

// Dev-only one-off: emit the full EF model CREATE script and exit.
// Usage: dotnet run -- --emit-create-script <outputPath>
// Used to rebuild a fresh local dev database from the current model when the
// migration chain has accumulated drift (tables present in the model snapshot
// but never created by any migration). Never runs in normal startup paths and
// is a no-op unless the explicit CLI flag is supplied.
if (args.Contains("--emit-create-script"))
{
    var idx = Array.IndexOf(args, "--emit-create-script");
    var outPath = (idx >= 0 && idx + 1 < args.Length) ? args[idx + 1] : "model-create-script.sql";
    using var emitScope = app.Services.CreateScope();
    var emitDb = emitScope.ServiceProvider.GetRequiredService<LearnerDbContext>();
    var script = emitDb.Database.GenerateCreateScript();
    File.WriteAllText(outPath, script);
    Console.WriteLine($"[emit-create-script] Wrote model create script to {outPath} ({script.Length} chars).");
    return;
}

// Runtime settings are read by production startup guards below. Startup
// migrations require the explicit Bootstrap:AutoMigrate=true opt-in (set in
// production compose) and act as a self-healing safety net on top of the
// GitHub Actions migration gate: any deploy path that brings up a new API
// container applies pending migrations before serving traffic.
await using (var migrationScope = app.Services.CreateAsyncScope())
{
    var db = migrationScope.ServiceProvider.GetRequiredService<LearnerDbContext>();
    // The in-memory provider builds its schema from the model, and SQLite
    // desktop/test runtimes use the compatibility bootstrapper because the
    // production migration chain contains PostgreSQL-specific DDL.
    if (db.Database.IsNpgsql())
    {
        if (DatabaseMigrationExecutionPolicy.ShouldApplyAtStartup(
                app.Environment.EnvironmentName,
                isPostgreSql: true,
                autoMigrate: bootstrapOptions.AutoMigrate == true))
        {
            await db.Database.MigrateAsync();
        }

        if (app.Environment.IsDevelopment())
        {
            // Development-only self-heal for the RuntimeSettings override
            // columns. Production receives these columns through the Actions
            // migration gate before the API image is started.
            try
            {
                await db.Database.ExecuteSqlRawAsync(OetLearner.Api.Services.Settings.RuntimeSettingsSchemaSelfHeal.Sql);
            }
            catch (Exception ex)
            {
                app.Logger.LogWarning(ex, "RuntimeSettings schema self-heal skipped (non-fatal).");
            }
        }
    }
}

// Production safety gate: forbid UploadScanner:Provider=noop in production.
// Rationale: a no-op scanner accepts every byte; if production accidentally
// boots with it (misconfiguration, missing env var, container swap), learner
// content uploads can carry malware into storage. Better to refuse to start
// and make the operator look at the config than to silently become a vector.
// Dev/test explicitly opt in via the default UploadScanner:Provider=noop.
{
    var runtimeSettings = app.Services.GetRequiredService<OetLearner.Api.Services.Settings.IRuntimeSettingsProvider>();
    var scannerSettings = (await runtimeSettings.GetAsync()).UploadScanner;
    var scannerProvider = scannerSettings.Provider;
    if (app.Environment.IsProduction()
        && !string.Equals(scannerProvider, "clamav", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            $"UploadScanner provider is '{scannerProvider}' in Production. Configure UploadScanner:Provider=clamav "
            + "(or set it through /admin/settings) and set UploadScanner:Host / UploadScanner:Port. See "
            + "Configuration/UploadScannerOptions.cs for the full option surface.");
    }
    if (app.Environment.IsProduction())
    {
        if (!scannerSettings.FailClosedOnError)
        {
            throw new InvalidOperationException("UploadScanner:FailClosedOnError must be true in Production.");
        }

        var scannerOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.UploadScannerOptions>>().Value;
        var endpointReason = OetLearner.Api.Services.Content.UploadScannerEndpointGuard.GetUnsafeEndpointReason(
            scannerSettings.Host,
            scannerSettings.Port,
            scannerOptions.Host,
            scannerOptions.Port,
            requireDeploymentEndpoint: true);
        if (endpointReason is not null)
        {
            throw new InvalidOperationException($"UploadScanner endpoint is unsafe in Production: {endpointReason}");
        }
    }
}

// Storage persistence guard
// If running inside a container (DOTNET_RUNNING_IN_CONTAINER=true) and the
// storage root is the default relative "App_Data/storage", files will be lost
// on container rebuild. Fail-fast in Production; warn loudly in Development.
{
    var isContainer = string.Equals(
        Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true",
        StringComparison.OrdinalIgnoreCase);

    if (isContainer && !Path.IsPathRooted(storageOptions.LocalRootPath))
    {
        var msg = $"Storage:LocalRootPath is '{storageOptions.LocalRootPath}' (relative) inside a container. "
                + "Files stored here will be LOST on container rebuild. "
                + "Set Storage__LocalRootPath to an absolute path backed by a Docker volume "
                + "(e.g. /var/opt/oet-learner/storage).";

        if (app.Environment.IsProduction())
        {
            throw new InvalidOperationException(msg);
        }

        app.Logger.LogCritical("⚠️  STORAGE DATA LOSS RISK: {Message}", msg);
    }
}

if (trustForwardHeaders)
{
    app.UseForwardedHeaders();
}

// Correlation ID middleware
app.Use(async (context, next) =>
{
    var correlationId = context.Request.Headers["X-Correlation-Id"].FirstOrDefault()
                        ?? Guid.NewGuid().ToString("N");
    context.Items["CorrelationId"] = correlationId;
    context.Response.Headers["X-Correlation-Id"] = correlationId;

    // No UserId here: this runs before UseAuthentication, so context.User is always empty.
    using (app.Logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
    {
        await next();
    }
});

// Security headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(self), microphone=(self), geolocation=()";
    await next();
});

// Admin tunables that used to be startup-only (owner directive 2026-10-23). (1) Sponsor portal launch gate: disabled answers 404
// before authentication, as when the routes were not mapped. (2) Request body ceiling: Kestrel's startup limit (Storage:MaxUploadBytes)
// stays as the fallback; the admin value `storage.max_upload_mb` overrides it per request, so it applies without a restart.
app.Use(async (context, next) =>
{
    if (!OetLearner.Api.Services.TunableConfig.Tunables.SecuritySponsorPortalEnabled.Value
        && context.Request.Path.StartsWithSegments("/v1/sponsor"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var bodyLimit = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (bodyLimit is { IsReadOnly: false })
    {
        bodyLimit.MaxRequestBodySize = OetLearner.Api.Services.TunableConfig.Tunables.StorageMaxUploadMb.Value * 1024L * 1024L;
    }

    await next();
});

app.UseExceptionHandler(handler =>
{
    handler.Run(async context =>
    {
        var feature = context.Features.Get<IExceptionHandlerFeature>();
        var exception = feature?.Error;
        context.Response.ContentType = "application/problem+json";

        var correlationId = context.Items.TryGetValue("CorrelationId", out var cid) ? cid as string : null;

        if (exception is ApiException apiException)
        {
            context.Response.StatusCode = apiException.StatusCode;
            var apiPayload = new
            {
                code = apiException.ErrorCode,
                message = apiException.Message,
                fieldErrors = apiException.FieldErrors.Select(x => new
                {
                    field = x.Field,
                    code = x.Code,
                    message = x.Message
                }),
                retryable = apiException.Retryable,
                supportHint = apiException.SupportHint,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(apiPayload));
            return;
        }

        if (exception is MfaChallengeRequiredException mfaChallengeRequiredException)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var mfaPayload = new
            {
                code = "mfa_challenge_required",
                message = mfaChallengeRequiredException.Message,
                email = mfaChallengeRequiredException.Email,
                challengeToken = mfaChallengeRequiredException.ChallengeToken,
                retryable = false,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(mfaPayload));
            return;
        }

        if (exception is DeviceVerificationRequiredException deviceVerificationRequiredException)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var countdown = deviceVerificationRequiredException.SecondsRemaining is int s ? FormatDeviceCountdown(s) : null;
            var devicePayload = new
            {
                code = "device_verification_required",
                message = deviceVerificationRequiredException.Message,
                email = deviceVerificationRequiredException.Email,
                challengeToken = deviceVerificationRequiredException.ChallengeToken,
                mode = deviceVerificationRequiredException.Mode,
                registeredDevices = deviceVerificationRequiredException.RegisteredDevices?.Select(d => new
                {
                    id = d.Id,
                    maskedDeviceId = d.MaskedDeviceId,
                    deviceName = d.DeviceName,
                    platform = d.Platform,
                    trustedAt = d.TrustedAt,
                    lastSeenAt = d.LastSeenAt,
                }),
                activeDeviceCount = deviceVerificationRequiredException.ActiveDeviceCount,
                maxDevices = deviceVerificationRequiredException.MaxDevices,
                cooldownUntil = deviceVerificationRequiredException.CooldownUntil,
                secondsRemaining = deviceVerificationRequiredException.SecondsRemaining,
                changeWindowDays = deviceVerificationRequiredException.ChangeWindowDays,
                changeMaxPerWindow = deviceVerificationRequiredException.ChangeMaxPerWindow,
                countdown,
                retryable = false,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(devicePayload));
            return;
        }

        if (exception is OetLearner.Api.Services.DeviceChangeCooldownException deviceCooldownException)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var countdown = FormatDeviceCountdown(deviceCooldownException.SecondsRemaining);
            var cooldownPayload = new
            {
                code = "device_change_cooldown",
                message = deviceCooldownException.Message,
                cooldownUntil = deviceCooldownException.CooldownUntil,
                secondsRemaining = deviceCooldownException.SecondsRemaining,
                changeWindowDays = deviceCooldownException.ChangeWindowDays,
                changeMaxPerWindow = deviceCooldownException.ChangeMaxPerWindow,
                activeDeviceCount = deviceCooldownException.ActiveDeviceCount,
                maxDevices = deviceCooldownException.MaxDevices,
                countdown,
                retryable = false,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(cooldownPayload));
            return;
        }

        // W2 AI control plane (incident INC-2026-CLAUDE-01)
        // These are deliberate, truthful refusals from the AI coordinator —
        // never server faults. Without an explicit branch they fell through to
        // the generic 500 below, which both lied to the caller and alerted as a
        // crash. Mapping lives in Services/Ai/AiControlPlaneProblemMapper.cs so
        // it can be unit tested; only sanitized machine reasons are echoed.
        if (OetLearner.Api.Services.Ai.AiControlPlaneProblemMapper.TryMap(exception) is { } aiProblem)
        {
            context.Response.StatusCode = aiProblem.StatusCode;
            if (aiProblem.RetryAfterSeconds is int retryAfterSeconds)
            {
                context.Response.Headers.RetryAfter =
                    retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            app.Logger.LogWarning(
                "AI control plane refused {Method} {Path} as {Code} ({Status}). CorrelationId: {CorrelationId}",
                context.Request.Method,
                context.Request.Path,
                aiProblem.Code,
                aiProblem.StatusCode,
                correlationId ?? "missing");

            var aiPayload = new
            {
                code = aiProblem.Code,
                message = aiProblem.Message,
                retryable = aiProblem.Retryable,
                retryAfterSeconds = aiProblem.RetryAfterSeconds,
                operationId = aiProblem.OperationId,
                operationState = aiProblem.State,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(aiPayload));
            return;
        }

        if (exception is BadHttpRequestException badHttpRequestException)
        {
            var statusCode = badHttpRequestException.StatusCode is >= 400 and < 500
                ? badHttpRequestException.StatusCode
                : StatusCodes.Status400BadRequest;
            context.Response.StatusCode = statusCode;
            var badRequestPayload = new
            {
                code = "invalid_request",
                message = app.Environment.IsDevelopment()
                    ? badHttpRequestException.Message
                    : "Something in this request was not valid. Refresh the page and try again.",
                retryable = false,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(badRequestPayload));
            return;
        }

        // Optimistic-concurrency conflict (xmin mismatch on Subscription,
        // Invoice, SubscriptionItem, Evaluation, or any other entity mapped
        // with a concurrency token). Surface as 409 so the UI / caller can
        // reload state and retry. DO NOT auto-retry here — that is the
        // caller's decision (e.g. AdminService.WithSubscriptionConcurrencyRetryAsync).
        if (exception is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException concurrencyException)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            app.Logger.LogWarning(
                concurrencyException,
                "Concurrency conflict on {Method} {Path}. CorrelationId: {CorrelationId}",
                context.Request.Method,
                context.Request.Path,
                correlationId ?? "missing");
            // Tag in Sentry as a filterable group so we can alert on
            // concurrency_conflict rate without pulling in a full metrics stack.
            // No-op when Sentry:Dsn is unset.
            Sentry.SentrySdk.CaptureException(concurrencyException, scope =>
            {
                scope.Level = Sentry.SentryLevel.Warning;
                scope.SetTag("conflict_kind", "concurrency");
                scope.SetTag("http_status", "409");
                scope.SetTag("route", context.Request.Path.Value ?? "unknown");
            });
            var conflictPayload = new
            {
                code = "concurrency_conflict",
                message = "The resource was modified by another request. Reload and try again.",
                retryable = true,
                correlationId
            };
            await context.Response.WriteAsync(JsonSupport.Serialize(conflictPayload));
            return;
        }

        app.Logger.LogError(
            exception,
            "Unhandled exception while processing {Method} {Path}. CorrelationId: {CorrelationId}",
            context.Request.Method,
            context.Request.Path,
            correlationId ?? "missing");

        // H10: forward unhandled exceptions to Sentry. No-op when Sentry:Dsn is empty
        // because SentrySdk is not initialised. PII is scrubbed by SentryBootstrap.ScrubPii.
        if (exception is not null)
        {
            Sentry.SentrySdk.CaptureException(exception);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        var payload = new
        {
            code = "internal_server_error",
            message = app.Environment.IsDevelopment()
                ? exception?.Message ?? "An unexpected server error occurred."
                : "An unexpected server error occurred.",
            retryable = false,
            supportHint = "If this persists, contact support with the correlation ID.",
            correlationId
        };
        await context.Response.WriteAsync(JsonSupport.Serialize(payload));
    });
});

static string FormatDeviceCountdown(int secondsRemaining)
{
    if (secondsRemaining <= 0) return "0s";
    var ts = TimeSpan.FromSeconds(secondsRemaining);
    if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}h {ts.Minutes}m {ts.Seconds}s";
    if (ts.TotalMinutes >= 1) return $"{(int)ts.TotalMinutes}m {ts.Seconds}s";
    return $"{ts.Seconds}s";
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

if (enforceHttps)
{
    app.UseHttpsRedirection();
}

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi().AllowAnonymous(); // dev-only API description
    }
}

if (corsOrigins.Length > 0)
{
    app.UseCors("Frontend");
}

if (remoteJobsPostgres && !oetRunModeIsWorker)
{
    // X-Remote-Protocol / -Min and Cache-Control: no-store on EVERY response of the remote planes (401/429/5xx included).
    OetLearner.Api.Services.RemoteJobs.RemoteWorkerMiddlewareExtensions.UseRemoteWorkerProtocolHeaders(app);
}

app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<OetLearner.Api.Security.RecordingSessionGuardMiddleware>();
app.UseAuthorization();
// Forced-update enforcement: reject out-of-date desktop/mobile shells with 426.
// Inert until an admin enables it; header-gated so the website is never affected.
app.UseClientVersionGate();
// Enable native WebSocket upgrades for the Writing Coach panel fallback
// (/ws/writing/coach/{sessionId}). SignalR has its own internal websocket
// handling; this only affects raw WS endpoints mapped via app.Map.
app.UseWebSockets();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok", service = "OET Learner API", timestamp = DateTimeOffset.UtcNow, check = "live" }))
    .AllowAnonymous();
app.MapGet("/health/ready", async (
    LearnerDbContext db,
    IOptions<StorageOptions> storageOptions,
    IOptions<FeatureFlagOptions> featureFlags,
    IOptions<LiveVoiceOptions> liveVoiceOptions,
    IOptions<LiveKitOptions> liveKitOptions,
    OetLearner.Api.Services.Speaking.LiveVoiceProviderProbeState liveVoiceProbe,
    IHostEnvironment hostEnvironment,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    try
    {
        var checks = new Dictionary<string, string>();
        var healthy = true;

        // Database connectivity
        var dbOk = db.Database.IsInMemory() || await db.Database.CanConnectAsync(ct);
        checks["database"] = dbOk ? "ok" : "unavailable";
        if (!dbOk) healthy = false;

        if (dbOk && !db.Database.IsInMemory())
        {
            if (db.Database.IsSqlite())
            {
                // SQLite schemas are created via EnsureCreatedAsync (see
                // DatabaseBootstrapper), which never writes __EFMigrationsHistory,
                // so GetPendingMigrationsAsync would report every migration as
                // pending forever and wedge the bundled desktop backend at 503.
                checks["migrations"] = "ok";
            }
            else
            {
                var pendingMigrations = (await db.Database.GetPendingMigrationsAsync(ct)).Take(1).ToArray();
                checks["migrations"] = pendingMigrations.Length == 0 ? "ok" : "pending";
                if (pendingMigrations.Length > 0) healthy = false;
            }
        }

        // Stuck jobs detection (processing for > 10 minutes)
        if (dbOk && !db.Database.IsInMemory())
        {
            var stuckThreshold = DateTimeOffset.UtcNow.AddMinutes(-10);
            int stuckJobs;

            try
            {
                stuckJobs = await db.BackgroundJobs
                    .AsNoTracking()
                    .CountAsync(j => j.State == AsyncState.Processing && j.LastTransitionAt < stuckThreshold, ct);
            }
            catch (InvalidOperationException) when (db.Database.IsSqlite())
            {
                var backgroundJobSnapshots = await db.BackgroundJobs
                    .AsNoTracking()
                    .Select(j => new { j.State, j.LastTransitionAt })
                    .ToListAsync(ct);

                stuckJobs = backgroundJobSnapshots.Count(j => j.State == AsyncState.Processing && j.LastTransitionAt < stuckThreshold);
            }

            checks["stuck_jobs"] = stuckJobs > 0 ? $"warning:{stuckJobs}" : "ok";
        }

        // Storage path writable
        var storagePath = storageOptions.Value.LocalRootPath;
        if (!string.IsNullOrEmpty(storagePath))
        {
            try
            {
                var resolvedPath = Path.GetFullPath(storagePath);
                Directory.CreateDirectory(resolvedPath);
                var testFile = Path.Combine(resolvedPath, ".health-check");
                await File.WriteAllTextAsync(testFile, "ok", ct);
                File.Delete(testFile);
                checks["storage"] = "ok";
            }
            catch
            {
                checks["storage"] = "unavailable";
                healthy = false;
            }
        }

        // Speaking launch gate. Development and test stacks intentionally use
        // the fail-closed adapters without live provider credentials, but a
        // production Speaking rollout is not ready until both supported live
        // voice engines have passed the account probe and LiveKit recording is
        // configured. The learner never receives a text or mock fallback.
        if (hostEnvironment.IsProduction() && featureFlags.Value.SpeakingV2)
        {
            foreach (var provider in new[] { LiveVoiceProviders.OpenAi, LiveVoiceProviders.Gemini })
            {
                var key = $"live_voice_{provider}";
                if (!liveVoiceOptions.Value.IsConfigured(provider))
                {
                    checks[key] = "not_configured";
                    healthy = false;
                }
                else if (!liveVoiceProbe.IsVerified(provider))
                {
                    checks[key] = "unverified";
                    healthy = false;
                }
                else
                {
                    checks[key] = "ok";
                }
            }

            var liveKitReady = liveKitOptions.Value.IsEnabled && liveKitOptions.Value.EgressEnabled;
            checks["livekit_recording"] = liveKitReady ? "ok" : "not_configured";
            if (!liveKitReady) healthy = false;
        }

        var result = new { status = healthy ? "ok" : "failed", service = "OET Learner API", checks, timestamp = DateTimeOffset.UtcNow, check = "ready" };
        return healthy
            ? Results.Ok(result)
            : Results.Json(result, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex)
    {
        loggerFactory.CreateLogger("Health.Ready").LogWarning(ex, "Readiness health check failed.");
        return Results.Json(new
        {
            status = "failed",
            service = "OET Learner API",
            checks = new { readiness = "unavailable" },
            timestamp = DateTimeOffset.UtcNow,
            check = "ready"
        }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();
app.MapGet("/health", async (LearnerDbContext db, CancellationToken ct) =>
{
    var database = db.Database.IsInMemory() || await db.Database.CanConnectAsync(ct);
    return database
        ? Results.Ok(new { status = "ok", service = "OET Learner API", database = "ok", timestamp = DateTimeOffset.UtcNow })
        : Results.Json(new { status = "failed", service = "OET Learner API", database = "unavailable", timestamp = DateTimeOffset.UtcNow }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

if (!oetRunModeIsWorker)
{
app.MapAuthEndpoints();
app.MapDeviceAttestationEndpoints();
app.MapProfessionCatalogEndpoints();
app.MapPublicSupportEndpoints();
app.MapAnalyticsEndpoints();
app.MapNotificationEndpoints();
app.MapDesktopNudgeEndpoints();
app.MapLearnerEndpoints();
app.MapStudyPlanTemplateAdminEndpoints();
app.MapBillingRegionEndpoints();
app.MapBillingExpansionEndpoints();
app.MapTutorBookDeliveryAdminEndpoints();
app.MapBillingExpansionV2Endpoints();
app.MapBillingExpansionV3Endpoints();
app.MapStripeAccountAdminEndpoints();
app.MapOet2026CatalogEndpoints();
app.MapCatalogBundlesEndpoints();
app.MapBillingCatalogEndpoints();
app.MapUltimateReadinessAdminEndpoints();
app.MapBillingCartEndpoints();
app.MapBillingCheckoutEndpoints();
app.MapBillingSubscriptionEndpoints();
app.MapLearnerAccessActivationEndpoints();
app.MapBillingPromoCodeEndpoints();
        app.MapAiPackageCreditEndpoints();
        app.MapLearnerAttemptHistoryEndpoints();
app.MapStripeWebhookEndpoints();
app.MapBrevoWebhookEndpoints();
// Video Library — learner catalog + attested playback, admin CRUD, Bunny webhook.
app.MapVideoLibraryEndpoints();
app.MapVideoProtectionEndpoints();
app.MapVideoLibraryAdminEndpoints();
app.MapLibraryAdminEndpoints();
app.MapVideoLibraryWebhookEndpoints();
// Wave B4 — finance/ops admin surface (revenue/MRR/churn/LTV/refunds + product
// & coupon CRUD + Stripe Tax registrations). Each route requires a specific
// granular billing permission (read/refund_write/catalog_write).
app.MapAdminBillingEndpoints();
app.MapAdminMarketingAnalyticsEndpoints();
app.MapCandidateEndpoints();
app.MapMarketingTrackingEndpoints();
app.MapEmailCampaignEndpoints();
app.MapWebinarEndpoints();
app.MapMockExamEndpoints();
app.MapAdsFunnelEndpoints();
app.MapTutorBookEndpoints();
app.MapAffiliatePortalEndpoints();
app.MapAiAnalyticsEndpoints();
app.MapMockReadinessEndpoints();
app.MapReadinessEndpoints();
app.MapAdminReadinessEndpoints();
app.MapMockBookingEndpoints();
app.MapMockSpeakingGatewayEndpoints();
app.MapLearnerActionsEndpoints();
app.MapExpertEndpoints();
app.MapExpertMessagingEndpoints();
app.MapExpertCompensationEndpoints();
app.MapAdminEndpoints();
app.MapVoiceDesignAdminEndpoints();
app.MapAdminAlertEndpoints();
app.MapAdminSearchEndpoints();
app.MapAdminSecurityEndpoints();
app.MapRecordingSessionEndpoints();
app.MapCustomerSupportAdminEndpoints();
app.MapAnswerKeyReportAdminEndpoints();
app.MapAdminCampaignEndpoints();
app.MapAdminFreePracticeEndpoints();
app.MapFreePracticeLearnerEndpoints();
app.MapFreeTrialEndpoints();
app.MapAdminLaunchReadinessEndpoints();
app.MapAiUsageAdminEndpoints();
app.MapEmbeddingUsageAdminEndpoints();
app.MapAiPipelineAdminEndpoints();
app.MapOpenAiPoolAdminEndpoints();
app.MapAiCostReportAdminEndpoints();
app.MapAiOperationsAdminEndpoints();
app.MapAdminOpsSnapshotEndpoints();
app.MapAiToolsAdminEndpoints();
app.MapTypeSafeAdminEndpoints();
app.MapUserStateCacheAdminEndpoints();
app.MapCompanionKnowledgeAdminEndpoints();

// Admin control surface for the codebase index behind the admin assistant's search tools:
// status (including WHY source is unavailable) and an on-demand re-index. Both were previously
// unreachable - ICodebaseIndexer.TriggerReindex/GetStatusAsync had zero callers.
app.MapAiCodebaseAdminEndpoints();
app.MapCompanionAccessAdminEndpoints();
app.MapCompanionBrandProfileAdminEndpoints();
// SAMI query bank: canonical intent / resource registry admin (inspect, correct, self-check).
app.MapSamiQueryBankAdminEndpoints();
// SAMI live response run: start / status / cancel / results (AdminAiConfig; never automatic).
app.MapSamiLiveRunEndpoints();
// SAMI §13.2 operator dashboards (F-127 quality, F-128 content gap, F-129 teaching gap):
// read-only aggregates over existing telemetry, no new storage.
app.MapCompanionAdminDashboardEndpoints();
app.MapCompanionLearnerEndpoints();
app.MapCompanionCalendarEndpoints();
app.MapAiMeEndpoints();
OetLearner.Api.Endpoints.AiAssistantEndpoints.MapAiAssistantEndpoints(app);
app.MapAiAssistantProviderTelemetryEndpoints();
app.MapAiAssistantProviderComparisonEndpoints();
// Owner Agent Console relay (/v1/owner-agent/*) — owner-only, unlock-gated, kill-switched.
app.MapOwnerAgentEndpoints();
app.MapOwnerQa();
app.MapOwnerOpenCodeGatewayEndpoints();
app.MapContentPapersAdminEndpoints();
app.MapExpertAdminEndpoints();
app.MapContentStalenessEndpoints();
app.MapMockAdminEndpoints();
app.MapMockEntitlementEndpoints();
// Wave 2 endpoint groups — added by W2-A on behalf of W2-D/E/F.
// W2-A's own endpoints:
app.MapMockBundleReviewStageEndpoints();
app.MapMockAnalyticsEndpoints();
// W2-D — Speaking ASR transcription endpoints.
app.MapSpeakingTranscriptionEndpoints();
// W2-F — Speaking expert review voice-note endpoints.
app.MapSpeakingReviewVoiceNoteEndpoints();
app.MapContentPapersLearnerEndpoints();
app.MapReadingAuthoringAdminEndpoints();
app.MapReadingAnalyticsAdminEndpoints();
app.MapWritingAnalyticsAdminEndpoints();
app.MapWritingPathwayEndpoints();
app.MapWritingAssessmentGovernanceEndpoints();
// Writing Module V2 — onboarding, diagnostic, pathway V2, submissions,
// drafts V2, scenarios, exemplars, drills V2, lessons V2, mocks, coach,
// stats, canon library, mistakes, tutor review, OCR, showcase, AI tools,
// admin content, tutor portal + native WebSocket coach fallback (~60+
// routes across 20 endpoint files). See WritingRouteBuilderExtensions.cs.
app.MapWritingV2Endpoints();
app.MapListeningAuthoringAdminEndpoints();
app.MapListeningIntegrityAdminEndpoints();
app.MapListeningAdminAnalyticsEndpoints();
app.MapAssessmentReliabilityEndpoints();
app.MapReadingLearnerEndpoints();
app.MapReadingReasoningAdminEndpoints();
app.MapReadingTutorAdminEndpoints();
app.MapReadingPathwayEndpoints();
app.MapListeningPathwayEndpoints();
app.MapListeningAudioEndpoints();
app.MapListeningLearnerEndpoints();
app.MapListeningV2Endpoints();
app.MapListeningExpertEndpoints();
app.MapListeningPolicyAdminEndpoints();
app.MapReadingPolicyAdminEndpoints();
app.MapContentHierarchyEndpoints();
app.MapRecallsEndpoints();
app.MapScoringPolicyEndpoints();
app.MapAssessmentGovernanceEndpoints();
app.MapRulebookReferencePdfEndpoints();
app.MapResultTemplatesEndpoints();
app.MapSpeakingSharedResourcesEndpoints();
app.MapMaterialsAdminEndpoints();
app.MapMaterialsLearnerEndpoints();
app.MapRealContentFolderImportEndpoints();

// Phase 1 new endpoints
app.MapGamificationEndpoints();
app.MapReviewItemEndpoints();
app.MapVocabularyEndpoints();
// 2026-05-27 audit fix — Grammar + Remediation endpoints (closed missing-API gap).
app.MapGrammarEndpoints();
app.MapRemediationEndpoints();
app.MapRecallSetTagsEndpoints();
app.MapAdaptiveEndpoints();

// Phase 2 new endpoints
app.MapPredictionEndpoints();

// Phase 3 new endpoints
app.MapLearningContentEndpoints();
app.MapCommunityEndpoints();
app.MapPlacementEndpoints();
app.MapPeerReviewEndpoints();
app.MapSocialEndpoints();

// Phase 2 new endpoints
app.MapConversationEndpoints();
app.MapPronunciationEndpoints();
app.MapWritingCoachEndpoints();
app.MapWritingPdfEndpoints();
app.MapSpeakingPdfEndpoints();
app.MapDocumentationCenterAdminEndpoints();
app.MapMarketplaceEndpoints();

// Sponsor Dashboard
// Always mapped; the launch gate is the admin tunable `security.sponsor_portal_enabled`, enforced by the early middleware above
// (disabled = 404 before authentication, exactly like the old "route not mapped" behaviour), so it needs no restart.
app.MapSponsorEndpoints();

// Private Speaking Sessions
app.MapPrivateSpeakingEndpoints();
app.MapSpeakingAliasEndpoints();
app.MapLiveClassEndpoints();
app.MapTutorEndpoints();
app.MapCompanionTutorBriefEndpoints();
app.MapSpeakingCalibrationEndpoints();
app.MapSpeakingGraderCalibrationEndpoints();
app.MapSpeakingReviewAuditEndpoints();
app.MapSpeakingAudioProbeEndpoints();

// OET Speaking module (Phase 1+ role-play cards, sessions, compliance)
app.MapAdminSpeakingContentEndpoints();
app.MapSpeakingSimulationV11GovernanceEndpoints();
app.MapLearnerSpeakingRolePlayCardEndpoints();
app.MapSpeakingComplianceEndpoints();
// Phase 2 — typed Speaking session lifecycle (prep → active → finished).
app.MapSpeakingSessionEndpoints();
app.MapSpeakingExamEndpoints();
app.MapLiveVoiceEndpoints();
app.MapSpeakingSimulationV11Endpoints();
app.MapSpeakingSimulationV11TutorEndpoints();
// WS6 — Speaking result-visibility (learner read + admin upsert, §10).
app.MapSpeakingResultVisibilityEndpoints();
// Free Mocks — learner discovery + admin designation of the free Writing/Speaking sample.
app.MapFreeSampleEndpoints();
// Phase 3 — live-tutor rooms + LiveKit webhook ingestion.
app.MapSpeakingLiveRoomEndpoints();
app.MapLiveKitWebhookEndpoint();
// Phase 4 — tutor-side speaking review surface.
app.MapTutorSpeakingEndpoints();
// Double-marking + senior moderation surface (§15.4 / §15.5).
app.MapSpeakingModerationEndpoints();
// Phase 5 — speaking drill bank (learner + admin).
app.MapSpeakingDrillEndpoints();
// Phase 6 — speaking analytics dashboards, interlocutor training modules,
// and the 16-stage learner course pathway.
app.MapSpeakingAnalyticsEndpoints();
app.MapInterlocutorTrainingEndpoints();
app.MapSpeakingCoursePathwayEndpoints();

// Rulebook + Writing linter + Speaking auditor + Grounded AI gateway
app.MapRulebookEndpoints();
app.MapRulebookAdminEndpoints();

// Media Management
app.MapMediaEndpoints();

// Device Pairing (H13 scaffold)
app.MapDevicePairingEndpoints();

// "HubConnect" caps negotiate/connect frequency per account — SignalR hubs have no
// other rate limiting, so nothing else throttles a reconnect-loop client.
app.MapHub<NotificationHub>("/v1/notifications/hub").RequireAuthorization().RequireRateLimiting("HubConnect");
app.MapHub<ConversationHub>("/v1/conversations/hub").RequireAuthorization().RequireRateLimiting("HubConnect");
app.MapHub<OetLearner.Api.Hubs.AiAssistantHub>("/v1/ai-assistant/hub").RequireAuthorization().RequireRateLimiting("HubConnect");
app.MapHub<OetLearner.Api.Services.Mocks.MockLiveRoomHub>("/v1/mocks/live-room/hub").RequireAuthorization().RequireRateLimiting("HubConnect");
app.MapHub<OetLearner.Api.Hubs.SpeakingLiveRoomHub>("/v1/speaking/live-rooms/hub").RequireAuthorization().RequireRateLimiting("HubConnect");
// Writing Module V2 hubs — submission grade events, coach hint streaming,
// today/plan + pathway recalculate broadcasts. See Hubs/Writing*Hub.cs.
app.MapHub<OetLearner.Api.Hubs.WritingSubmissionHub>("/hubs/writing-submissions").RequireAuthorization("LearnerOnly").RequireRateLimiting("HubConnect");
app.MapHub<OetLearner.Api.Hubs.WritingCoachHub>("/hubs/writing-coach").RequireAuthorization("LearnerOnly").RequireRateLimiting("HubConnect");
app.MapHub<OetLearner.Api.Hubs.WritingTodayHub>("/hubs/writing-today").RequireAuthorization("LearnerOnly").RequireRateLimiting("HubConnect");
// Owner Agent Console event relay. Long polling only: the Next /api/backend proxy cannot
// upgrade WebSockets, and the unlock ticket travels in the X-Owner-Agent-Unlock header,
// which browsers cannot attach to WebSocket/EventSource requests. Deliberately NOT on
// the access_token query-string list in OnMessageReceived. Its own rate-limit bucket:
// every long poll is a request (see OwnerAgentPolicies.HubRateLimit).
app.MapHub<OetLearner.Api.Hubs.OwnerAgentHub>("/v1/owner-agent/hub", options =>
    {
        options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
        options.CloseOnAuthenticationExpiration = true;
    })
    .RequireAuthorization(OwnerAgentPolicies.Unlocked)
    .RequireRateLimiting(OwnerAgentPolicies.HubRateLimit);

// Remote-worker boundary (OET-RWP/1)
// Job plane (per-node token), service plane (fleet credential) and owner break-glass. Mapped only on PostgreSQL and never on the
// ai-worker, so a SQLite host has no route and the claim/CAS SQL has nowhere to run.
if (remoteJobsPostgres)
{
    app.MapRemoteWorkerEndpoints();
    app.MapRemoteFleetEndpoints();
    app.MapRemoteWorkerAdminEndpoints();
}
}

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
    var storage = scope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Services.Content.IFileStorage>();
    await DatabaseBootstrapper.InitializeAsync(db, app.Environment, bootstrapOptions, storageOptions, storage, logger: app.Logger);

// Sync AI provider keys from the environment (AI__ApiKey/AI__BaseUrl/AI__DefaultModel, and the
    // dedicated ZAI__ApiKey/ZAI__BaseUrl/ZAI__DefaultModel for the z-ai row) into AiProviders so the
    // registry-backed provider resolves them at runtime. Create-only: an existing row is never
    // rewritten from the environment, and that is now logged rather than silent. Encrypts with Data
    // Protection. Idempotent.
    var dp = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>();
    var aiOpts = scope.ServiceProvider
        .GetRequiredService<Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.AiProviderOptions>>()
        .Value;
    await DatabaseBootstrapper.SynchroniseAiProviderFromEnvAsync(db, dp, aiOpts, app.Logger);

    // RecallSetTags are not seeded at boot: admin manages the recalls catalog manually.

    // Writing Module V2 *content* seeding (demo scenarios, mocks, lessons,
    // drills, exemplars, common mistakes, sample papers) has been removed
    // permanently — it resurrected admin-deleted tasks on every deploy. The
    // platform now runs on real, admin-authored Writing content only.
    //
    // The AI-grading canon rulebook is NOT learner-facing content and creates
    // no tasks, so its idempotent materialisation is preserved here so writing
    // scoring keeps the same R* rules the lint engine uses.
    var writingCanonLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger("BackendRulebookCanonBridge");
    try
    {
        await OetLearner.Api.Services.Writing.BackendRulebookCanonBridge
            .SeedFromRulebooksAsync(db, writingCanonLogger, CancellationToken.None);
    }
    catch (Exception ex)
    {
        writingCanonLogger.LogWarning(ex, "BackendRulebookCanonBridge failed at boot; continuing.");
    }
}

// Speaking drill catalogue seed (Speaking module G.5). Seeds 24 canonical
// drills (2 per SpeakingDrillKind) + their published ContentItems. The seeder
// existed but was never wired into startup, so no canonical SpeakingDrillItem
// rows were ever seeded (prod or tests). Idempotent (probes the "sdi-seed-"
// id prefix); non-fatal on failure so it never blocks startup.
using (var speakingDrillScope = app.Services.CreateScope())
{
    var speakingDrillLogger = speakingDrillScope.ServiceProvider
        .GetRequiredService<ILogger<Program>>();
    try
    {
        var speakingDrillDb = speakingDrillScope.ServiceProvider
            .GetRequiredService<OetLearner.Api.Data.LearnerDbContext>();
        await OetLearner.Api.Services.Seeding.SpeakingDrillSeed.SeedAsync(speakingDrillDb, CancellationToken.None);
    }
    catch (Exception ex)
    {
        speakingDrillLogger.LogWarning(ex, "Speaking drill seeder failed (non-fatal)");
    }
}

// Speaking card types + role-play cards seed (Speaking module rules pass,
// 2026-06-29). Seeds the 6 hidden communication-function card types (one-off
// bootstrap, admin-editable thereafter) THEN the original sample role-play
// cards, each mapped to a card type. Ordered so the card-type FK target exists
// before the cards reference it. Both are idempotent; non-fatal on failure.
using (var speakingContentScope = app.Services.CreateScope())
{
    var speakingContentLogger = speakingContentScope.ServiceProvider
        .GetRequiredService<ILogger<Program>>();
    try
    {
        var speakingContentDb = speakingContentScope.ServiceProvider
            .GetRequiredService<OetLearner.Api.Data.LearnerDbContext>();
        await OetLearner.Api.Services.Seeding.SpeakingCardTypeSeed.SeedAsync(speakingContentDb, CancellationToken.None);
        await OetLearner.Api.Services.Seeding.SpeakingRolePlayCardSeed.SeedAsync(speakingContentDb, CancellationToken.None);
        await OetLearner.Api.Services.Seeding.SpeakingRolePlayCardSeed.ClassifyUnclassifiedAsync(speakingContentDb, CancellationToken.None);
    }
    catch (Exception ex)
    {
        speakingContentLogger.LogWarning(ex, "Speaking card type / role-play card seeder failed (non-fatal)");
    }
}

// Listening sample ingester (Slice E of docs/LISTENING-INGESTION-PRD.md).
// Reads `Project Real Content/Listening (..)/Listening Sample {1,2,3}/` and
// registers each as a Draft ContentPaper with all 4 required asset roles
// (Audio + QuestionPaper + AudioScript + AnswerKey). Idempotent (SHA-256 +
// slug). Disabled by default; non-fatal on failure so a missing asset folder
// never breaks startup.
using (var seedScope = app.Services.CreateScope())
{
    var listeningSeeder = seedScope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Services.Listening.IListeningSampleSeeder>();
    try
    {
        await listeningSeeder.SeedAsync(CancellationToken.None);
    }
    catch (Exception ex)
    {
        seedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "Listening sample seeder failed (non-fatal)");
    }
}

// Listening starter content seeder — Wave 5b of the OET Listening gap-fill
// plan. Reads hand-authored 42-question JSON fixtures from
// `Data/SeedData/listening/` and upserts them via the authoring service.
// Idempotent; disabled by default via `Seed:ListeningStarter:Enabled`.
using (var seedScope = app.Services.CreateScope())
{
    var starterSeeder = seedScope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Services.Listening.IListeningStarterContentSeeder>();
    try
    {
        await starterSeeder.SeedAsync(CancellationToken.None);
    }
    catch (Exception ex)
    {
        seedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "Listening starter content seeder failed (non-fatal)");
    }
}

// Mock sample seeder — Development-only preview data. Reads
// `Project Real Content/` and creates three Draft MockBundles so the admin
// wizard and learner mock surface have something to point at out of the box.
// Idempotent (skips if `sample-mock-{n}` already exists); non-fatal.
if (app.Environment.IsDevelopment())
{
    using var seedScope = app.Services.CreateScope();
    var mockSeeder = seedScope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Services.Seeding.MockSampleSeeder>();
    try
    {
        await mockSeeder.SeedAsync(CancellationToken.None);
    }
    catch (Exception ex)
    {
        seedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "Mock sample seeder failed (non-fatal)");
    }
}

// Study plan template seeder — runs in all environments. Idempotent: if the
// StudyPlanTemplates table already has rows the seeder no-ops, so admins can
// edit/delete the starter set without re-introduction on restart. Non-fatal.
{
    using var seedScope = app.Services.CreateScope();
    var templateSeeder = seedScope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Services.Planner.StudyPlanTemplateSeeder>();
    try
    {
        await templateSeeder.SeedIfEmptyAsync(CancellationToken.None);
        await seedScope.ServiceProvider
            .GetRequiredService<OetLearner.Api.Services.Planner.SamiPlanTemplateSeeder>()
            .SeedIfMissingAsync(CancellationToken.None);
        await seedScope.ServiceProvider
            .GetRequiredService<OetLearner.Api.Services.Billing.IAiCreditCostService>()
            .SeedDefaultsAsync(CancellationToken.None);
    }
    catch (Exception ex)
    {
        seedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "Study plan template seeder failed (non-fatal)");
    }
}

// Writing AI subscription provider seeder — runs in all environments.
// Idempotent: inserts the two subscription sidecar rows (writing-claude-sub /
// writing-codex-sub) when absent, keeps the Max row active (MAX-ALWAYS-ON) and
// moves a Codex row off the old gpt-6-sol default. Non-fatal.
{
    using var seedScope = app.Services.CreateScope();
    var writingAiSeedDb = seedScope.ServiceProvider
        .GetRequiredService<OetLearner.Api.Data.LearnerDbContext>();
    try
    {
        await OetLearner.Api.Services.Seeding.WritingSubscriptionProviderSeeder
            .SeedAsync(writingAiSeedDb, CancellationToken.None);
    }
    catch (Exception ex)
    {
        seedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "Writing AI provider seeder failed (non-fatal)");
    }
}

// AI Pipeline Control Center: creates any MISSING stage row from the built-in default (insert-only, so a saved owner
// decision is never overwritten). The live voice row starts from the environment order in force today. Non-fatal.
{
    using var pipelineSeedScope = app.Services.CreateScope();
    try
    {
        var liveOrder = pipelineSeedScope.ServiceProvider
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.LiveVoiceOptions>>()
            .Value.LegacyProviderOrder();
        await pipelineSeedScope.ServiceProvider
            .GetRequiredService<OetLearner.Api.Services.AiPipeline.IAiPipelineStore>()
            .EnsureSeededAsync(liveOrder, CancellationToken.None);
    }
    catch (Exception ex)
    {
        pipelineSeedScope.ServiceProvider.GetRequiredService<ILogger<Program>>()
            .LogWarning(ex, "AI pipeline stage seeding failed (non-fatal)");
    }
}

app.Run();

static bool HasAdminPermission(AuthorizationHandlerContext ctx, params string[] anyOf)
{
    var perms = ctx.User.FindFirstValue(AuthTokenService.AdminPermissionsClaimType);
    return OetLearner.Api.Security.AdminPermissionEvaluator.HasAny(perms, anyOf);
}

public partial class Program;
