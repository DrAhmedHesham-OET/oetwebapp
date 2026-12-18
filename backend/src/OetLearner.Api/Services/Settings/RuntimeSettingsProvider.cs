using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Writing.Configuration;

namespace OetLearner.Api.Services.Settings;

/// <summary>
/// Default <see cref="IRuntimeSettingsProvider"/>. Mirrors the
/// <c>ConversationOptionsProvider</c> pattern: registered as a singleton,
/// reads the DB row through a short-lived service scope, merges over the
/// IOptions-bound env defaults, and caches the merged result in
/// <see cref="IMemoryCache"/> for 30 seconds.
/// </summary>
public sealed class RuntimeSettingsProvider : IRuntimeSettingsProvider
{
    private const string CacheKey = "runtime-settings:effective:v1";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IMemoryCache _cache;
    private readonly IDataProtector _protector;
    private readonly IOptions<BrevoOptions> _brevo;
    private readonly IOptions<BillingOptions> _billing;
    private readonly IOptions<ExternalAuthOptions> _oauth;
    private readonly IOptions<UploadScannerOptions> _uploadScanner;
    private readonly IOptions<WebPushOptions> _webPush;
    private readonly IOptions<ZoomOptions> _zoom;
    private readonly IOptions<SoketiOptions> _soketi;
    private readonly IOptions<DataRetentionOptions> _dataRetention;
    private readonly IOptions<ExpertAutoAssignmentOptions> _expertAutoAssignment;
    private readonly IOptions<PasswordPolicyOptions> _passwordPolicy;
    private readonly IOptions<AiAssistantOptions> _aiAssistant;
    private readonly IOptions<AiProviderOptions> _aiProvider;
    private readonly IOptions<AiToolOptions> _aiTool;
    private readonly IOptions<WritingV2Options> _writing;
    private readonly IOptions<PlatformOptions> _platform;
    private readonly IOptions<TwilioOptions> _twilio;
    private readonly IOptions<WhatsAppOptions> _whatsApp;
    private readonly IOptions<FxOptions> _fx;
    private readonly IOptions<StorageOptions> _storage;
    private readonly IOptions<PdfExtractionOptions> _pdfExtraction;
    private readonly IOptions<PronunciationOptions> _pronunciation;
    private readonly IOptions<AuthTokenOptions> _authTokens;
    private readonly IOptionsMonitor<SmtpOptions> _smtp;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<RuntimeSettingsProvider>? _logger;
    private readonly ConcurrentDictionary<long, Lazy<Task<RuntimeSettingsSnapshot>>> _snapshotLoads = new();
    private RuntimeSettingsSnapshot _currentSnapshot = null!;
    private long _snapshotGeneration;
    private int _whopSecretUnreadableLogged;

    public RuntimeSettingsProvider(
        IServiceScopeFactory scopeFactory,
        IMemoryCache cache,
        IDataProtectionProvider dp,
        IOptions<BrevoOptions> brevo,
        IOptions<BillingOptions> billing,
        IOptions<ExternalAuthOptions> oauth,
        IOptions<UploadScannerOptions> uploadScanner,
        IOptions<WebPushOptions> webPush,
        IOptions<ZoomOptions> zoom,
        IOptions<SoketiOptions> soketi,
        IOptions<DataRetentionOptions> dataRetention,
        IOptions<ExpertAutoAssignmentOptions> expertAutoAssignment,
        IOptions<PasswordPolicyOptions> passwordPolicy,
        IOptions<AiAssistantOptions> aiAssistant,
        IOptions<AiProviderOptions> aiProvider,
        IOptions<AiToolOptions> aiTool,
        IOptions<WritingV2Options> writing,
        IOptions<PlatformOptions> platform,
        IOptions<TwilioOptions> twilio,
        IOptions<WhatsAppOptions> whatsApp,
        IOptions<FxOptions> fx,
        IOptions<StorageOptions> storage,
        IOptions<PdfExtractionOptions> pdfExtraction,
        IOptions<PronunciationOptions> pronunciation,
        IOptions<AuthTokenOptions> authTokens,
        IOptionsMonitor<SmtpOptions> smtp,
        IConfiguration config,
        IHostEnvironment environment,
        ILogger<RuntimeSettingsProvider>? logger = null)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _cache = cache;
        _protector = dp.CreateProtector("RuntimeSettings.Secret.v1");
        _brevo = brevo;
        _billing = billing;
        _oauth = oauth;
        _uploadScanner = uploadScanner;
        _webPush = webPush;
        _zoom = zoom;
        _soketi = soketi;
        _dataRetention = dataRetention;
        _expertAutoAssignment = expertAutoAssignment;
        _passwordPolicy = passwordPolicy;
        _aiAssistant = aiAssistant;
        _aiProvider = aiProvider;
        _aiTool = aiTool;
        _writing = writing;
        _platform = platform;
        _twilio = twilio;
        _whatsApp = whatsApp;
        _fx = fx;
        _storage = storage;
        _pdfExtraction = pdfExtraction;
        _pronunciation = pronunciation;
        _authTokens = authTokens;
        _smtp = smtp;
        _config = config;
        _environment = environment;
        var initialRow = new RuntimeSettingsRow { Id = "default" };
        _currentSnapshot = new RuntimeSettingsSnapshot(Merge(initialRow, null), initialRow);
    }

    public RuntimeSettingsSnapshot CurrentSnapshot => Volatile.Read(ref _currentSnapshot);

    public async Task<EffectiveSettings> GetAsync(CancellationToken ct = default)
        => (await GetSnapshotAsync(ct)).Effective;

    public async Task<RuntimeSettingsSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        while (true)
        {
            var generation = Volatile.Read(ref _snapshotGeneration);
            if (TryGetCachedSnapshot(generation, out var cached))
                return cached;

            ct.ThrowIfCancellationRequested();
            var load = _snapshotLoads.GetOrAdd(
                generation,
                key => new Lazy<Task<RuntimeSettingsSnapshot>>(
                    () => LoadSnapshotAsync(key),
                    LazyThreadSafetyMode.ExecutionAndPublication));

            var snapshot = await load.Value.WaitAsync(ct);
            if (generation == Volatile.Read(ref _snapshotGeneration))
                return snapshot;
        }
    }

    public async Task<RuntimeSettingsRow> GetRawAsync(CancellationToken ct = default)
        => await LoadRowAsync(ct) ?? new RuntimeSettingsRow { Id = "default" };

    public void Invalidate()
    {
        Interlocked.Increment(ref _snapshotGeneration);
        _cache.Remove(CacheKey);
    }

    public string Protect(string plain) => _protector.Protect(plain);

    public string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try { return _protector.Unprotect(cipher); }
        catch { return null; }
    }

    private async Task<RuntimeSettingsSnapshot> LoadSnapshotAsync(long generation)
    {
        try
        {
            // A previous generation may have completed between the caller's
            // cache check and creation of this flight.
            if (TryGetCachedSnapshot(generation, out var cached))
                return cached;

            // Caller cancellation only cancels that caller's wait. A shared
            // database load must not be poisoned by one canceled request.
            var row = await LoadRowAsync(CancellationToken.None)
                ?? new RuntimeSettingsRow { Id = "default" };
            var stripeProfile = await LoadDefaultStripeProfileAsync();
            var snapshot = new RuntimeSettingsSnapshot(Merge(row, stripeProfile), row);

            // Never let a load started before Invalidate repopulate the cache
            // or overwrite the last-known view with stale data.
            if (generation == Volatile.Read(ref _snapshotGeneration))
            {
                _cache.Set(CacheKey, snapshot, CacheTtl);
                Volatile.Write(ref _currentSnapshot, snapshot);
            }

            return snapshot;
        }
        finally
        {
            // Success, failure, and cancellation all release the flight so a
            // later cache miss can retry.
            _snapshotLoads.TryRemove(generation, out _);
        }
    }

    private bool TryGetCachedSnapshot(long generation, out RuntimeSettingsSnapshot snapshot)
    {
        snapshot = null!;
        if (generation != Volatile.Read(ref _snapshotGeneration)
            || !_cache.TryGetValue<RuntimeSettingsSnapshot>(CacheKey, out var cached)
            || cached is null
            || generation != Volatile.Read(ref _snapshotGeneration))
        {
            return false;
        }

        // A delayed cache hit must not overwrite a newer snapshot that another
        // generation published while this request was preempted.
        var observed = Volatile.Read(ref _currentSnapshot);
        Interlocked.CompareExchange(ref _currentSnapshot, cached, observed);
        if (generation != Volatile.Read(ref _snapshotGeneration))
            return false;

        snapshot = cached;
        return true;
    }

    private async Task<RuntimeSettingsRow?> LoadRowAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        try
        {
            return await db.RuntimeSettings.AsNoTracking().FirstOrDefaultAsync(r => r.Id == "default", ct);
        }
        catch (DbException ex) when (!_environment.IsProduction() && IsMissingRuntimeSettingsTable(ex))
        {
            return null;
        }
        catch (DbException ex) when (IsMissingRuntimeSettingsColumn(ex))
        {
            // A newly added override column is not present on this slot yet
            // (migration lag during a rolling deploy). Degrade gracefully to
            // env/appsettings defaults for ALL settings rather than failing
            // startup — the column is backfilled once its migration applies,
            // and every secret/override already falls back to its env value.
            return null;
        }
    }

    /// <summary>Loads the admin-selected default active Stripe account (spec 2026-08
    /// §8). Its keys take precedence over the legacy single RuntimeSettings Stripe
    /// override in <see cref="Merge"/>. Missing table (migration lag during a
    /// blue/green rollover) degrades to null — the legacy key keeps working.</summary>
    private async Task<StripeAccountProfile?> LoadDefaultStripeProfileAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        try
        {
            return await db.StripeAccountProfiles.AsNoTracking()
                .Where(p => p.IsActive && p.IsDefault)
                .OrderBy(p => p.CreatedAt)
                .FirstOrDefaultAsync();
        }
        catch (DbException)
        {
            return null;
        }
    }

    /// <summary>PostgreSQL <c>undefined_column</c> (42703) — a RuntimeSettings
    /// override column the code expects is not in the table yet.</summary>
    private static bool IsMissingRuntimeSettingsColumn(DbException ex)
        => ex.Message.Contains("42703", StringComparison.Ordinal)
           || (ex.Message.Contains("column", StringComparison.OrdinalIgnoreCase)
               && ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase));

    private static bool IsMissingRuntimeSettingsTable(DbException ex)
        => ex.Message.Contains("RuntimeSettings", StringComparison.OrdinalIgnoreCase)
           && (ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase)
               || ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase));

    private EffectiveSettings Merge(RuntimeSettingsRow r, StripeAccountProfile? stripeProfile)
    {
        var brevo = _brevo.Value;
        var billing = _billing.Value;
        var stripeOptions = billing.Stripe;
        var paypal = billing.PayPal;
        var oauth = _oauth.Value;
        var smtp = _smtp.CurrentValue;
        var scanner = _uploadScanner.Value;
        var zoomOptions = _zoom.Value;

        // Multiple Stripe accounts (spec 2026-08 §8): the admin-selected default
        // active account outranks the legacy single RuntimeSettings key, which
        // outranks env/appsettings. One overlay point covers every consumer —
        // checkout, webhook verification, and admin diagnostics.
        var stripeProfileSecret = stripeProfile is null ? null : Unprotect(stripeProfile.SecretKeyEncrypted);
        var stripeProfileWebhook = stripeProfile is null ? null : Unprotect(stripeProfile.WebhookSecretEncrypted);
        var stripeProfilePublishable = NullIfEmpty(stripeProfile?.PublishableKey);

        var email = new EmailSettings(
            BrevoApiKey: Unprotect(r.BrevoApiKeyEncrypted) ?? NullIfEmpty(brevo.ApiKey),
            BrevoEmailVerificationTemplateId: r.BrevoEmailVerificationTemplateId ?? brevo.EmailVerificationTemplateId,
            BrevoPasswordResetTemplateId: r.BrevoPasswordResetTemplateId ?? brevo.PasswordResetTemplateId,
            SmtpHost: Coalesce(r.SmtpHost, smtp.Host),
            SmtpPort: r.SmtpPort ?? (smtp.Port == 0 ? null : smtp.Port),
            SmtpUsername: Coalesce(r.SmtpUsername, smtp.Username),
            SmtpPassword: Unprotect(r.SmtpPasswordEncrypted) ?? NullIfEmpty(smtp.Password),
            SmtpFromAddress: Coalesce(r.SmtpFromAddress, brevo.FromEmail, smtp.FromEmail),
            SmtpFromName: Coalesce(r.SmtpFromName, brevo.FromName, smtp.FromName),
            // Email partial-coverage gap (Wave 3) — DB-over-env
            BrevoWelcomeTemplateId: r.BrevoWelcomeTemplateId ?? brevo.WelcomeTemplateId,
            BrevoPasswordChangedTemplateId: r.BrevoPasswordChangedTemplateId ?? brevo.PasswordChangedTemplateId,
            BrevoMfaEnabledTemplateId: r.BrevoMfaEnabledTemplateId ?? brevo.MfaEnabledTemplateId,
            BrevoAdminInviteTemplateId: r.BrevoAdminInviteTemplateId ?? brevo.AdminInviteTemplateId,
            BrevoSecurityAlertTemplateId: r.BrevoSecurityAlertTemplateId ?? brevo.SecurityAlertTemplateId,
            BrevoReviewCompletedTemplateId: r.BrevoReviewCompletedTemplateId ?? brevo.ReviewCompletedTemplateId,
            BrevoWebhookSecret: Unprotect(r.BrevoWebhookSecretEncrypted) ?? NullIfEmpty(brevo.WebhookSecret),
            BrevoEnabled: r.BrevoEnabled ?? brevo.Enabled,
            SmtpEnabled: r.SmtpEnabled ?? smtp.Enabled,
            SmtpEnableSsl: r.SmtpEnableSsl ?? smtp.EnableSsl,
            AuthFromAddress: Coalesce(r.AuthFromAddress, EmailLanes.DefaultAuthFromAddress),
            AuthFromName: Coalesce(r.AuthFromName, EmailLanes.DefaultAuthFromName),
            MarketingFromAddress: Coalesce(r.MarketingFromAddress, EmailLanes.DefaultMarketingFromAddress),
            MarketingFromName: Coalesce(r.MarketingFromName, EmailLanes.DefaultMarketingFromName),
            ProductFromAddress: Coalesce(r.ProductFromAddress, EmailLanes.DefaultProductFromAddress),
            ProductFromName: Coalesce(r.ProductFromName, EmailLanes.DefaultProductFromName),
            SupportFromAddress: Coalesce(r.SupportFromAddress, EmailLanes.DefaultSupportFromAddress),
            SupportFromName: Coalesce(r.SupportFromName, EmailLanes.DefaultSupportFromName));

        var bill = new BillingSettings(
            StripeSecretKey: NullIfEmpty(stripeProfileSecret) ?? Unprotect(r.StripeSecretKeyEncrypted) ?? NullIfEmpty(stripeOptions.SecretKey),
            StripePublishableKey: stripeProfilePublishable ?? Coalesce(r.StripePublishableKey, stripeOptions.PublishableKey),
            StripeWebhookSecret: NullIfEmpty(stripeProfileWebhook) ?? Unprotect(r.StripeWebhookSecretEncrypted) ?? NullIfEmpty(stripeOptions.WebhookSecret),
            StripeSuccessUrl: Coalesce(r.StripeSuccessUrl, stripeOptions.SuccessUrl),
            StripeCancelUrl: Coalesce(r.StripeCancelUrl, stripeOptions.CancelUrl),
            PayPalClientId: Coalesce(r.PayPalClientId, paypal.ClientId),
            PayPalClientSecret: Unprotect(r.PayPalClientSecretEncrypted) ?? NullIfEmpty(paypal.ClientSecret),
            PayPalWebhookId: Unprotect(r.PayPalWebhookIdEncrypted) ?? NullIfEmpty(paypal.WebhookId),
            PayPalSuccessUrl: Coalesce(r.PayPalSuccessUrl, paypal.SuccessUrl),
            PayPalCancelUrl: Coalesce(r.PayPalCancelUrl, paypal.CancelUrl),
            PayPalAdvancedCardsEnabled: r.PayPalAdvancedCardsEnabled ?? paypal.AdvancedCardsEnabled,
            PublicAppBaseUrl: NullIfEmpty(r.BillingPublicAppBaseUrl),
            // Billing Core (non-gateway — Wave 4): DB-over-env
            CheckoutBaseUrl: Coalesce(r.BillingCheckoutBaseUrl, billing.CheckoutBaseUrl),
            WebhookMaxAgeSeconds: Math.Max(1, r.BillingWebhookMaxAgeSeconds ?? billing.WebhookMaxAgeSeconds),
            WebhookMaxAttempts: r.BillingWebhookMaxAttempts ?? billing.WebhookMaxAttempts,
            DefaultCurrency: UpperOrDefault(r.BillingDefaultCurrency, billing.DefaultCurrency, "GBP"),
            DefaultRegion: UpperOrDefault(r.BillingDefaultRegion, billing.DefaultRegion, "ROW"),
            WalletCurrency: UpperOrDefault(r.WalletCurrency, billing.Wallet.Currency, "AUD"),
            WalletTopUpTiers: ResolveWalletTiers(r.WalletTopUpTiersJson, billing.Wallet.TopUpTiers),
            PayPalUseSandbox: r.PayPalUseSandbox ?? paypal.UseSandbox,
            PayPalApiBaseUrl: Coalesce(r.PayPalApiBaseUrl, paypal.ApiBaseUrl, "https://api-m.paypal.com")!);

        // Sentry is wired from raw configuration (Sentry:Dsn) rather than an
        // IOptions binding, so fall back to IConfiguration for env defaults.
        var sentry = new SentrySettings(
            Dsn: Coalesce(r.SentryDsn, _config["Sentry:Dsn"]),
            Environment: Coalesce(r.SentryEnvironment, _config["Sentry:Environment"]),
            SampleRate: r.SentrySampleRate ?? ParseDouble(_config["Sentry:TracesSampleRate"]));

        // Backup secrets are operations-only (read by the Linux backup
        // job, not the .NET host). The DB row is the single source of
        // truth here so admins can rotate keys without re-deploying.
        var backup = new BackupSettings(
            S3Url: r.BackupS3Url,
            AwsAccessKeyId: r.BackupAwsAccessKeyId,
            AwsSecretAccessKey: Unprotect(r.BackupAwsSecretAccessKeyEncrypted),
            GpgPassphrase: Unprotect(r.BackupGpgPassphraseEncrypted),
            AlertWebhook: r.BackupAlertWebhook);

        var google = oauth.Google;
        var facebook = oauth.Facebook;
        var linkedIn = oauth.LinkedIn;
        var webPush = _webPush.Value;
        var oa = new OAuthSettings(
            GoogleClientId: Coalesce(r.GoogleClientId, google.ClientId),
            GoogleClientSecret: Unprotect(r.GoogleClientSecretEncrypted) ?? NullIfEmpty(google.ClientSecret),
            AppleClientId: r.AppleClientId,
            AppleTeamId: r.AppleTeamId,
            AppleKeyId: r.AppleKeyId,
            ApplePrivateKey: Unprotect(r.ApplePrivateKeyEncrypted),
            FacebookAppId: Coalesce(r.FacebookAppId, facebook.ClientId),
            FacebookAppSecret: Unprotect(r.FacebookAppSecretEncrypted) ?? NullIfEmpty(facebook.ClientSecret),
            // Auth external providers (Wave 4): DB-over-env
            // LinkedIn ClientId/Secret are encrypted at rest (decrypted here).
            LinkedInClientId: Unprotect(r.LinkedInClientIdEncrypted) ?? NullIfEmpty(linkedIn.ClientId),
            LinkedInClientSecret: Unprotect(r.LinkedInClientSecretEncrypted) ?? NullIfEmpty(linkedIn.ClientSecret),
            LinkedInEnabled: r.LinkedInEnabled ?? linkedIn.Enabled,
            GoogleAuthEnabled: r.GoogleAuthEnabled ?? google.Enabled,
            FacebookAuthEnabled: r.FacebookAuthEnabled ?? facebook.Enabled);

        var push = new PushSettings(
            ApnsKeyId: r.ApnsKeyId,
            ApnsTeamId: r.ApnsTeamId,
            ApnsBundleId: r.ApnsBundleId,
            ApnsAuthKey: Unprotect(r.ApnsAuthKeyEncrypted),
            FcmServiceAccountJson: Unprotect(r.FcmServiceAccountJsonEncrypted),
            FcmProjectId: r.FcmProjectId,
            VapidSubject: Coalesce(r.VapidSubject, webPush.Subject),
            VapidPublicKey: Coalesce(r.VapidPublicKey, webPush.PublicKey),
            VapidPrivateKey: Unprotect(r.VapidPrivateKeyEncrypted) ?? NullIfEmpty(webPush.PrivateKey),
            // Web push enablement (Wave 4): DB-over-env
            WebPushEnabled: r.WebPushEnabled ?? webPush.Enabled);

        var uploadScanner = new UploadScannerSettings(
            Provider: Coalesce(r.UploadScannerProvider, scanner.Provider) ?? "noop",
            Host: Coalesce(r.UploadScannerHost, scanner.Host) ?? "127.0.0.1",
            Port: r.UploadScannerPort ?? (scanner.Port <= 0 ? 3310 : scanner.Port),
            TimeoutSeconds: r.UploadScannerTimeoutSeconds ?? Math.Max(1, (int)Math.Ceiling(scanner.Timeout.TotalSeconds)),
            FailClosedOnError: r.UploadScannerFailClosedOnError ?? scanner.FailClosedOnError);

        var zoom = new ZoomSettings(
            Enabled: r.ZoomEnabled ?? zoomOptions.Enabled,
            AccountId: Coalesce(r.ZoomAccountId, zoomOptions.AccountId),
            ClientId: Coalesce(r.ZoomClientId, zoomOptions.ClientId),
            ClientSecret: ResolveStoredSecretOrFallback(r.ZoomClientSecretEncrypted, zoomOptions.ClientSecret, "zoom.clientSecret"),
            ApiBaseUrl: Coalesce(r.ZoomApiBaseUrl, zoomOptions.ApiBaseUrl, "https://api.zoom.us/v2")!,
            TokenUrl: Coalesce(r.ZoomTokenUrl, zoomOptions.TokenUrl, "https://zoom.us/oauth/token")!,
            HostUserId: Coalesce(r.ZoomHostUserId, zoomOptions.HostUserId),
            MeetingSdkKey: Coalesce(r.ZoomMeetingSdkKey, zoomOptions.MeetingSdkKey),
            MeetingSdkSecret: ResolveStoredSecretOrFallback(r.ZoomMeetingSdkSecretEncrypted, zoomOptions.MeetingSdkSecret, "zoom.meetingSdkSecret"),
            WebhookSecretToken: ResolveStoredSecretOrFallback(r.ZoomWebhookSecretTokenEncrypted, zoomOptions.WebhookSecretToken, "zoom.webhookSecretToken"),
            WebhookRetryToleranceSeconds: Math.Clamp(r.ZoomWebhookRetryToleranceSeconds ?? (zoomOptions.WebhookRetryToleranceSeconds <= 0 ? 300 : zoomOptions.WebhookRetryToleranceSeconds), 60, 3600),
            AllowSandboxFallback: r.ZoomAllowSandboxFallback ?? zoomOptions.AllowSandboxFallback);
        ValidateEffectiveZoomSettings(zoom);

        // Stripe — Tax/Portal/Radar runtime tunables. SecretKey/WebhookSecret
        // mirror the existing BillingSettings fields so callers can opt for
        // either source; new Wave A5 consumers (renewal/dunning/tax) use
        // EffectiveSettings.Stripe directly to avoid coupling to the legacy
        // BillingSettings shape.
        var stripe = new StripeSettings(
            SecretKey: bill.StripeSecretKey,
            PublishableKey: bill.StripePublishableKey,
            WebhookSecret: bill.StripeWebhookSecret,
            TaxAutomaticEnabled: r.StripeTaxAutomaticEnabled ?? true,
            TaxRegistrations: ParseCsvList(r.StripeTaxRegistrationsCsv),
            CustomerPortalConfigurationId: NullIfEmpty(r.StripeCustomerPortalConfigurationId),
            RadarHighRiskCountryAllowReview: r.StripeRadarHighRiskCountryAllowReview ?? false,
            RadarBlockEmailDomainsCsv: NullIfEmpty(r.StripeRadarBlockEmailDomainsCsv));

        var liveClasses = ResolveLiveClassSettings(r);
        var speakingWhisper = ResolveSpeakingWhisper(r);
        var speakingLiveKit = ResolveSpeakingLiveKit(r);
        var speakingAi = ResolveSpeakingAi(r);
        var speakingStorage = ResolveSpeakingStorage(r);
        var speakingCompliance = ResolveSpeakingCompliance(r);
        var speakingFeatures = ResolveSpeakingFeatures(r);
        var placement = ResolvePlacement(r);
        var checkoutCom = ResolveCheckoutCom(r, billing.CheckoutCom);
        var paymob = ResolvePaymob(r, billing.Paymob);
        var payTabs = ResolvePayTabs(r, billing.PayTabs);
        var easyKash = ResolveEasyKash(r, billing.EasyKash);
        var whop = ResolveWhop(r, billing.Whop);
        var fawaterak = ResolveFawaterak(r, billing.Fawaterak);
        var soketi = ResolveSoketi(r, _soketi.Value);
        var dataRetention = ResolveDataRetention(r, _dataRetention.Value);
        var expertAutoAssignment = ResolveExpertAutoAssignment(r, _expertAutoAssignment.Value);
        var passwordPolicy = ResolvePasswordPolicy(r, _passwordPolicy.Value);
        var aiAssistant = ResolveAiAssistant(r, _aiAssistant.Value);
        var aiGateway = ResolveAiGateway(r, _aiProvider.Value, _aiTool.Value);
        var writing = ResolveWriting(r, _writing.Value);
        var platform = ResolvePlatform(r, _platform.Value);
        var messaging = ResolveMessaging(r, _twilio.Value, _whatsApp.Value);
        var fx = ResolveFx(r, _fx.Value);
        var storage = ResolveStorage(r, _storage.Value);
        var pdfExtraction = ResolvePdfExtraction(r, _pdfExtraction.Value);
        var pronunciation = ResolvePronunciation(r, _pronunciation.Value);
        var authTokens = ResolveAuthTokens(r, _authTokens.Value);
        var bunnyStream = ResolveBunnyStream(r);
        var videoAttestation = ResolveVideoAttestation(r);
        var support = ResolveSupport(r);

        return new EffectiveSettings(
            Email: email,
            Billing: bill,
            Sentry: sentry,
            Backup: backup,
            OAuth: oa,
            Push: push,
            UploadScanner: uploadScanner,
            Zoom: zoom,
            Stripe: stripe,
            LiveClasses: liveClasses,
            SpeakingWhisper: speakingWhisper,
            SpeakingLiveKit: speakingLiveKit,
            SpeakingAi: speakingAi,
            SpeakingStorage: speakingStorage,
            SpeakingCompliance: speakingCompliance,
            SpeakingFeatures: speakingFeatures,
            Placement: placement,
            CheckoutCom: checkoutCom,
            Paymob: paymob,
            PayTabs: payTabs,
            Soketi: soketi,
            DataRetention: dataRetention,
            ExpertAutoAssignment: expertAutoAssignment,
            PasswordPolicy: passwordPolicy,
            AiAssistant: aiAssistant,
            AiGateway: aiGateway,
            Writing: writing,
            Platform: platform,
            Messaging: messaging,
            Fx: fx,
            Storage: storage,
            PdfExtraction: pdfExtraction,
            Pronunciation: pronunciation,
            AuthTokens: authTokens,
            VideoProtection: new VideoProtectionSettings(
                RevokeOnCaptureDetected: r.VideoProtectionRevokeOnCaptureDetected ?? true,
                BlockRootedDevices: r.VideoProtectionBlockRootedDevices ?? true,
                BlockEmulators: r.VideoProtectionBlockEmulators ?? true),
            Security: new SecuritySettings(
                SingleActiveSessionEnabled: r.SecuritySingleActiveSessionEnabled ?? true,
                RiskMode: string.IsNullOrWhiteSpace(r.SecurityRiskMode) ? SecurityRiskModes.Enforce : r.SecurityRiskMode,
                TrustedDeviceRequired: r.SecurityTrustedDeviceRequired ?? true,
                DeviceChangeWindowDays: r.SecurityDeviceChangeWindowDays is > 0 ? r.SecurityDeviceChangeWindowDays.Value : 7,
                DeviceChangeMaxPerWindow: r.SecurityDeviceChangeMaxPerWindow is > 0 ? r.SecurityDeviceChangeMaxPerWindow.Value : 3,
                InactiveSessionTimeoutDays: r.SecurityInactiveSessionTimeoutDays is > 0 ? r.SecurityInactiveSessionTimeoutDays.Value : 30,
                RequireVerifiedEmailForLearners: r.SecurityRequireVerifiedEmailForLearners ?? true,
                CountryAllowList: r.SecurityCountryAllowList ?? string.Empty,
                CountryAllowListMode: string.IsNullOrWhiteSpace(r.SecurityCountryAllowListMode)
                    ? SecurityCountryAllowListModes.Off
                    : r.SecurityCountryAllowListMode,
                DeviceVerificationExemptEmails: r.SecurityDeviceVerificationExemptEmails ?? string.Empty),
            UpdatedByUserId: r.UpdatedByUserId,
            UpdatedByUserName: r.UpdatedByUserName,
            UpdatedAt: r.UpdatedAt == default ? null : r.UpdatedAt)
        {
            BunnyStream = bunnyStream,
            VideoAttestation = videoAttestation,
            IpIntelligence = ResolveIpIntelligence(r),
            Turnstile = ResolveTurnstile(r),
            EasyKash = easyKash,
            Whop = whop,
            Fawaterak = fawaterak,
            Support = support,
            FirebaseOtp = ResolveFirebaseOtp(r),
        };
    }

    // Firebase OTP (SMS transport only)
    // DB-over-env: Firebase:Otp:* / FIREBASE__OTP__*. Default OFF.
    // WebApiKey is the Identity Toolkit web key (browser-safe). It is still
    // stored encrypted at rest because admins paste it as a credential.
    private FirebaseOtpSettings ResolveFirebaseOtp(RuntimeSettingsRow r)
        => new(
            Enabled: r.FirebaseOtpEnabled ?? ParseBool(_config["Firebase:Otp:Enabled"]) ?? false,
            SmsEnabled: r.FirebaseOtpSmsEnabled ?? ParseBool(_config["Firebase:Otp:SmsEnabled"]) ?? true,
            EmailLinksEnabled: r.FirebaseOtpEmailLinksEnabled ?? ParseBool(_config["Firebase:Otp:EmailLinksEnabled"]) ?? false,
            FallbackToBrevo: r.FirebaseOtpFallbackToBrevo ?? ParseBool(_config["Firebase:Otp:FallbackToBrevo"]) ?? true,
            ProjectId: Coalesce(r.FirebaseOtpProjectId, _config["Firebase:Otp:ProjectId"]),
            AuthDomain: Coalesce(r.FirebaseOtpAuthDomain, _config["Firebase:Otp:AuthDomain"]),
            WebApiKey: Unprotect(r.FirebaseOtpWebApiKeyEncrypted)
                ?? NullIfEmpty(_config["Firebase:Otp:ApiKey"]));

    // Support (public WhatsApp proof channel)
    // (DB-over-env: null DB field → Support:* config. Not a secret — the number
    // is printed in the learner UI, so it is stored and returned plain.)
    private SupportSettings ResolveSupport(RuntimeSettingsRow r)
        => new(
            WhatsAppNumber: NormalizeWhatsAppNumber(Coalesce(r.SupportWhatsAppNumber, _config["Support:WhatsAppNumber"])),
            WhatsAppProofTemplate: Coalesce(r.SupportWhatsAppProofTemplate, _config["Support:WhatsAppProofTemplate"]));

    // wa.me accepts digits only (no '+', spaces, or dashes), and admins type the
    // number free-form, so strip everything else rather than emit a dead link.
    private static string? NormalizeWhatsAppNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    // Bunny Stream + Video attestation (Video Library)
    // (DB-over-env: null DB field → BunnyStream:* / VideoAttestation:* config)
    private BunnyStreamSettings ResolveBunnyStream(RuntimeSettingsRow r)
    {
        // Default lowered 4h → 30min (2026-07-29 mitigation): a revoked/leaked
        // signed CDN URL keeps working at Bunny's edge until its own expiry
        // (revoke only flips a DB flag), so the shipped default IS the
        // worst-case exposure window. Admins can still raise it back up to the
        // existing [300, 86_400] clamp below if they have an operational reason.
        var ttl = r.BunnyStreamPlaybackTokenTtlSeconds
            ?? ParseInt(_config["BunnyStream:PlaybackTokenTtlSeconds"])
            ?? 1800;
        return new BunnyStreamSettings(
            Enabled: r.BunnyStreamEnabled ?? ParseBool(_config["BunnyStream:Enabled"]) ?? false,
            LibraryId: Coalesce(r.BunnyStreamLibraryId, _config["BunnyStream:LibraryId"]),
            ApiKey: Unprotect(r.BunnyStreamApiKeyEncrypted) ?? NullIfEmpty(_config["BunnyStream:ApiKey"]),
            CdnHostname: Coalesce(r.BunnyStreamCdnHostname, _config["BunnyStream:CdnHostname"]),
            TokenAuthKey: Unprotect(r.BunnyStreamTokenAuthKeyEncrypted) ?? NullIfEmpty(_config["BunnyStream:TokenAuthKey"]),
            WebhookSecret: Unprotect(r.BunnyStreamWebhookSecretEncrypted) ?? NullIfEmpty(_config["BunnyStream:WebhookSecret"]),
            CollectionId: Coalesce(r.BunnyStreamCollectionId, _config["BunnyStream:CollectionId"]),
            PlaybackTokenTtlSeconds: Math.Clamp(ttl, 300, 86_400));
    }

    private VideoAttestationSettings ResolveVideoAttestation(RuntimeSettingsRow r)
    {
        var json = Unprotect(r.VideoAttestationKeysEncrypted)
            ?? NullIfEmpty(_config["VideoAttestation:KeysJson"]);
        if (string.IsNullOrWhiteSpace(json)) return VideoAttestationSettings.Unconfigured;
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (parsed is null || parsed.Count == 0) return VideoAttestationSettings.Unconfigured;
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (k, v) in parsed)
            {
                if (string.IsNullOrWhiteSpace(k) || string.IsNullOrWhiteSpace(v)) continue;
                keys[k.Trim()] = v.Trim();
            }
            return keys.Count == 0 ? VideoAttestationSettings.Unconfigured : new VideoAttestationSettings(keys);
        }
        catch (JsonException)
        {
            // Malformed key map ⇒ treat as unconfigured (fail-closed: playback
            // sessions return 403 attestation_unavailable, never a weaker check).
            return VideoAttestationSettings.Unconfigured;
        }
    }

    private IpIntelligenceSettings ResolveIpIntelligence(RuntimeSettingsRow r)
    {
        var provider = Coalesce(
                r.SecurityIpIntelligenceProvider,
                _config["IpIntelligence:Provider"],
                IpIntelligenceProviders.Off)!
            .Trim()
            .ToLowerInvariant();

        if (provider is not (IpIntelligenceProviders.Off or IpIntelligenceProviders.Ipinfo or IpIntelligenceProviders.Proxycheck))
        {
            provider = IpIntelligenceProviders.Off;
        }

        return new IpIntelligenceSettings(
            Provider: provider,
            IpinfoToken: Unprotect(r.SecurityIpinfoTokenEncrypted)
                ?? NullIfEmpty(_config["IpIntelligence:IpinfoToken"]),
            ProxycheckApiKey: Unprotect(r.SecurityProxycheckApiKeyEncrypted));
    }

    private TurnstileSettings ResolveTurnstile(RuntimeSettingsRow r)
        => new(
            // The public site key of the company widget (owner brief 10 Dec 2026) is the built-in default; an admin value always wins.
            SiteKey: NullIfEmpty(r.SecurityTurnstileSiteKey) ?? TurnstileSettings.DefaultSiteKey,
            SecretKey: Unprotect(r.SecurityTurnstileSecretKeyEncrypted));

    // Payment gateways + Soketi (DB-over-env, null DB field → env value)
    private CheckoutComSettings ResolveCheckoutCom(RuntimeSettingsRow r, CheckoutComOptions env)
        => new(
            ApiBaseUrl: Coalesce(r.CheckoutComApiBaseUrl, env.ApiBaseUrl, "https://api.checkout.com")!,
            SecretKey: Unprotect(r.CheckoutComSecretKeyEncrypted) ?? NullIfEmpty(env.SecretKey),
            PublicKey: Coalesce(r.CheckoutComPublicKey, env.PublicKey),
            ProcessingChannelId: Coalesce(r.CheckoutComProcessingChannelId, env.ProcessingChannelId),
            WebhookSecret: Unprotect(r.CheckoutComWebhookSecretEncrypted) ?? NullIfEmpty(env.WebhookSecret),
            SuccessUrl: Coalesce(r.CheckoutComSuccessUrl, env.SuccessUrl),
            CancelUrl: Coalesce(r.CheckoutComCancelUrl, env.CancelUrl));

    private PaymobSettings ResolvePaymob(RuntimeSettingsRow r, PaymobOptions env)
    {
        IReadOnlyDictionary<string, int> integrationIds = env.IntegrationIds;
        if (!string.IsNullOrWhiteSpace(r.PaymobIntegrationIdsJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, int>>(r.PaymobIntegrationIdsJson!);
                if (parsed is { Count: > 0 }) integrationIds = parsed;
            }
            catch (JsonException) { /* keep env defaults on malformed JSON */ }
        }
        return new PaymobSettings(
            ApiBaseUrl: Coalesce(r.PaymobApiBaseUrl, env.ApiBaseUrl, "https://accept.paymob.com")!,
            ApiKey: Unprotect(r.PaymobApiKeyEncrypted) ?? NullIfEmpty(env.ApiKey),
            MerchantId: Coalesce(r.PaymobMerchantId, env.MerchantId),
            HmacSecret: Unprotect(r.PaymobHmacSecretEncrypted) ?? NullIfEmpty(env.HmacSecret),
            IntegrationIds: integrationIds,
            IframeId: r.PaymobIframeId ?? env.IframeId,
            SuccessUrl: Coalesce(r.PaymobSuccessUrl, env.SuccessUrl),
            CancelUrl: Coalesce(r.PaymobCancelUrl, env.CancelUrl));
    }

    private PayTabsSettings ResolvePayTabs(RuntimeSettingsRow r, PayTabsOptions env)
        => new(
            ApiBaseUrl: Coalesce(r.PayTabsApiBaseUrl, env.ApiBaseUrl, "https://secure.paytabs.com")!,
            ServerKey: Unprotect(r.PayTabsServerKeyEncrypted) ?? NullIfEmpty(env.ServerKey),
            ProfileId: Coalesce(r.PayTabsProfileId, env.ProfileId),
            WebhookSecret: Unprotect(r.PayTabsWebhookSecretEncrypted) ?? NullIfEmpty(env.WebhookSecret),
            SuccessUrl: Coalesce(r.PayTabsSuccessUrl, env.SuccessUrl),
            CancelUrl: Coalesce(r.PayTabsCancelUrl, env.CancelUrl));

    private EasyKashSettings ResolveEasyKash(RuntimeSettingsRow r, EasyKashOptions env)
    {
        // Payment-option ids: DB CSV override → env array. Non-numeric entries are dropped.
        IReadOnlyList<int> paymentOptions = env.PaymentOptions;
        if (!string.IsNullOrWhiteSpace(r.EasyKashPaymentOptionsCsv))
        {
            var parsed = r.EasyKashPaymentOptionsCsv!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => int.TryParse(s, out var n) ? n : (int?)null)
                .Where(n => n.HasValue)
                .Select(n => n!.Value)
                .ToArray();
            if (parsed.Length > 0) paymentOptions = parsed;
        }

        var currencyMode = Coalesce(r.EasyKashCurrencyMode, env.CurrencyMode, "passthrough")!.Trim().ToLowerInvariant();
        if (currencyMode is not ("passthrough" or "egp")) currencyMode = "passthrough";

        return new EasyKashSettings(
            ApiBaseUrl: Coalesce(r.EasyKashApiBaseUrl, env.ApiBaseUrl, "https://back.easykash.net")!,
            ApiKey: Unprotect(r.EasyKashApiKeyEncrypted) ?? NullIfEmpty(env.ApiKey),
            HmacSecret: Unprotect(r.EasyKashHmacSecretEncrypted) ?? NullIfEmpty(env.HmacSecret),
            PaymentOptions: paymentOptions,
            CurrencyMode: currencyMode,
            SuccessUrl: Coalesce(r.EasyKashSuccessUrl, env.SuccessUrl),
            CancelUrl: Coalesce(r.EasyKashCancelUrl, env.CancelUrl));
    }

    private WhopSettings ResolveWhop(RuntimeSettingsRow r, WhopOptions env)
    {
        var webhookSecret = Unprotect(r.WhopWebhookSecretEncrypted);
        // A saved secret that cannot be decrypted (key ring changed or lost) must not pass as "not set" unnoticed:
        // log once per process; the admin gateway list shows it as unreadable. No value is logged.
        if (webhookSecret is null && !string.IsNullOrEmpty(r.WhopWebhookSecretEncrypted)
            && Interlocked.Exchange(ref _whopSecretUnreadableLogged, 1) == 0)
        {
            _logger?.LogError("The saved Whop webhook signing secret cannot be decrypted. Re-enter it on Admin > Billing > Payments > Gateways.");
        }

        return new(
            ApiBaseUrl: Coalesce(r.WhopApiBaseUrl, env.ApiBaseUrl, "https://api.whop.com/api/v1")!,
            ApiKey: Unprotect(r.WhopApiKeyEncrypted) ?? NullIfEmpty(env.ApiKey),
            CompanyId: Coalesce(r.WhopCompanyId, env.CompanyId),
            WebhookSecret: webhookSecret ?? NullIfEmpty(env.WebhookSecret),
            SuccessUrl: Coalesce(r.WhopSuccessUrl, env.SuccessUrl),
            CancelUrl: Coalesce(r.WhopCancelUrl, env.CancelUrl));
    }

    private FawaterakSettings ResolveFawaterak(RuntimeSettingsRow r, FawaterakOptions env)
        => new(
            ApiBaseUrl: Coalesce(r.FawaterakApiBaseUrl, env.ApiBaseUrl, "https://app.fawaterk.com")!,
            HashApiKey: Unprotect(r.FawaterakHashApiKeyEncrypted) ?? NullIfEmpty(env.HashApiKey),
            ProviderKey: Coalesce(r.FawaterakProviderKey, env.ProviderKey),
            SuccessUrl: Coalesce(r.FawaterakSuccessUrl, env.SuccessUrl),
            FailUrl: Coalesce(r.FawaterakFailUrl, env.FailUrl),
            PendingUrl: Coalesce(r.FawaterakPendingUrl, env.PendingUrl),
            V3ApiBaseUrl: Coalesce(r.FawaterakV3ApiBaseUrl, null, "https://app.fawaterak.com")!,
            V3ClientId: NullIfEmpty(r.FawaterakV3ClientId),
            V3ClientSecret: Unprotect(r.FawaterakV3ClientSecretEncrypted));

    private SoketiSettings ResolveSoketi(RuntimeSettingsRow r, SoketiOptions env)
        => new(
            Host: Coalesce(r.SoketiHost, env.Host, "localhost")!,
            Port: r.SoketiPort ?? (env.Port <= 0 ? 6001 : env.Port),
            AppId: Coalesce(r.SoketiAppId, env.AppId, "oet-app")!,
            AppKey: Coalesce(r.SoketiAppKey, env.AppKey, "oet-key")!,
            AppSecret: Unprotect(r.SoketiAppSecretEncrypted) ?? NullIfEmpty(env.AppSecret),
            UseTls: r.SoketiUseTls ?? env.UseTls,
            Enabled: r.SoketiEnabled ?? env.Enabled);

    // Data retention / Expert auto-assign / Password policy
    // (DB-over-env: null DB field → env/appsettings default)
    private static DataRetentionSettings ResolveDataRetention(RuntimeSettingsRow r, DataRetentionOptions env)
        => new(
            AnalyticsEvents: DaysOrDefault(r.DataRetentionAnalyticsEventsDays, env.AnalyticsEvents),
            AuditEvents: DaysOrDefault(r.DataRetentionAuditEventsDays, env.AuditEvents),
            PaymentWebhookEvents: DaysOrDefault(r.DataRetentionPaymentWebhookEventsDays, env.PaymentWebhookEvents),
            PaymentWebhookPiiNullOutAge: DaysOrDefault(r.DataRetentionPaymentWebhookPiiNullOutAgeDays, env.PaymentWebhookPiiNullOutAge),
            NotificationDeliveryAttempts: DaysOrDefault(r.DataRetentionNotificationDeliveryAttemptsDays, env.NotificationDeliveryAttempts),
            SecurityEvents: DaysOrDefault(r.DataRetentionSecurityEventsDays, env.SecurityEvents),
            // Inbox windows resolve env-only for now (options defaults 180d/14d);
            // DB override columns would need a RuntimeSettingsRow migration.
            NotificationInboxItems: env.NotificationInboxItems,
            NotificationInboxStaleUnread: env.NotificationInboxStaleUnread,
            SweepInterval: HoursOrDefault(r.DataRetentionSweepIntervalHours, env.SweepInterval),
            BatchSize: r.DataRetentionBatchSize is > 0 ? r.DataRetentionBatchSize.Value : (env.BatchSize <= 0 ? 5000 : env.BatchSize));

    private static ExpertAutoAssignmentSettings ResolveExpertAutoAssignment(RuntimeSettingsRow r, ExpertAutoAssignmentOptions env)
        => new(
            Enabled: r.ExpertAutoAssignmentEnabled ?? env.Enabled,
            PollingIntervalSeconds: PositiveOrDefault(r.ExpertAutoAssignmentPollingIntervalSeconds, env.PollingIntervalSeconds, 30),
            SlaEscalationIntervalSeconds: PositiveOrDefault(r.ExpertAutoAssignmentSlaEscalationIntervalSeconds, env.SlaEscalationIntervalSeconds, 60),
            SlaHoursStandard: PositiveOrDefault(r.ExpertAutoAssignmentSlaHoursStandard, env.SlaHoursStandard, 48),
            SlaHoursExpress: PositiveOrDefault(r.ExpertAutoAssignmentSlaHoursExpress, env.SlaHoursExpress, 12),
            MaxActiveAssignmentsPerExpert: PositiveOrDefault(r.ExpertAutoAssignmentMaxActiveAssignmentsPerExpert, env.MaxActiveAssignmentsPerExpert, 8),
            LookbackHoursForLoad: PositiveOrDefault(r.ExpertAutoAssignmentLookbackHoursForLoad, env.LookbackHoursForLoad, 24),
            BatchSize: PositiveOrDefault(r.ExpertAutoAssignmentBatchSize, env.BatchSize, 50));

    private PasswordPolicySettings ResolvePasswordPolicy(RuntimeSettingsRow r, PasswordPolicyOptions env)
    {
        var baseUrl = Coalesce(r.PasswordPolicyBreachApiBaseUrl, env.BreachApiBaseUrl, "https://api.pwnedpasswords.com/")!;
        if (!baseUrl.EndsWith('/')) baseUrl += "/";
        var timeoutSeconds = r.PasswordPolicyBreachApiTimeoutSeconds is > 0
            ? r.PasswordPolicyBreachApiTimeoutSeconds.Value
            : (env.BreachApiTimeout > TimeSpan.Zero ? (int)Math.Ceiling(env.BreachApiTimeout.TotalSeconds) : 3);
        return new PasswordPolicySettings(
            MinimumLength: r.PasswordPolicyMinimumLength is > 0 ? r.PasswordPolicyMinimumLength.Value : (env.MinimumLength > 0 ? env.MinimumLength : 10),
            RequireMixedCase: r.PasswordPolicyRequireMixedCase ?? env.RequireMixedCase,
            RequireDigit: r.PasswordPolicyRequireDigit ?? env.RequireDigit,
            RequireSymbol: r.PasswordPolicyRequireSymbol ?? env.RequireSymbol,
            BreachCheckEnabled: r.PasswordPolicyBreachCheckEnabled ?? env.BreachCheckEnabled,
            BreachApiBaseUrl: baseUrl,
            BreachApiTimeout: TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 60)));
    }

    private static TimeSpan DaysOrDefault(int? days, TimeSpan fallback)
        => days.HasValue ? TimeSpan.FromDays(Math.Max(0, days.Value)) : fallback;

    private static TimeSpan HoursOrDefault(int? hours, TimeSpan fallback)
        => hours.HasValue ? TimeSpan.FromHours(Math.Max(0, hours.Value)) : fallback;

    private static int PositiveOrDefault(int? dbValue, int envValue, int hardDefault)
        => dbValue is > 0 ? dbValue.Value : (envValue > 0 ? envValue : hardDefault);

    private static long PositiveLongOrDefault(long? dbValue, long envValue, long hardDefault)
        => dbValue is > 0 ? dbValue.Value : (envValue > 0 ? envValue : hardDefault);

    // AI Assistant / AI gateway / Writing / Platform (Wave 2)
    // (DB-over-env: null DB field → env/appsettings default)
    private static AiAssistantSettings ResolveAiAssistant(RuntimeSettingsRow r, AiAssistantOptions env)
        => new(
            GlobalEnabled: r.AiAssistantGlobalEnabled ?? env.GlobalEnabled,
            RequireApprovalAlways: r.AiAssistantRequireApprovalAlways ?? env.RequireApprovalAlways,
            MaxIterations: PositiveOrDefault(r.AiAssistantMaxIterations, env.MaxIterations, 25),
            MaxContextMessages: PositiveOrDefault(r.AiAssistantMaxContextMessages, env.MaxContextMessages, 50),
            BackupRetentionDays: PositiveOrDefault(r.AiAssistantBackupRetentionDays, env.BackupRetentionDays, 30),
            MaxWriteFileSizeBytes: PositiveLongOrDefault(r.AiAssistantMaxWriteFileSizeBytes, env.MaxWriteFileSizeBytes, 102_400),
            CommandTimeoutSeconds: PositiveOrDefault(r.AiAssistantCommandTimeoutSeconds, env.CommandTimeoutSeconds, 60),
            CircuitBreakerMaxFailures: PositiveOrDefault(r.AiAssistantCircuitBreakerMaxFailures, env.CircuitBreakerMaxFailures, 5),
            CircuitBreakerFailureWindowSeconds: PositiveOrDefault(r.AiAssistantCircuitBreakerFailureWindowSeconds, env.CircuitBreakerFailureWindowSeconds, 60),
            CircuitBreakerMaxWrites: PositiveOrDefault(r.AiAssistantCircuitBreakerMaxWrites, env.CircuitBreakerMaxWrites, 10),
            CircuitBreakerWriteWindowSeconds: PositiveOrDefault(r.AiAssistantCircuitBreakerWriteWindowSeconds, env.CircuitBreakerWriteWindowSeconds, 60),
            EmbeddingModel: Coalesce(r.AiAssistantEmbeddingModel, env.EmbeddingModel, "text-embedding-3-small")!,
            MaxChunkTokens: PositiveOrDefault(r.AiAssistantMaxChunkTokens, env.MaxChunkTokens, 512));

    private static AiGatewaySettings ResolveAiGateway(RuntimeSettingsRow r, AiProviderOptions provider, AiToolOptions tool)
    {
        var hostsCsv = Coalesce(r.AiToolAllowedExternalHostsCsv, JoinHosts(tool.AllowedExternalHosts))
                       ?? "api.dictionaryapi.dev";
        var hosts = ParseCsvList(hostsCsv)
            .Select(static h => h.ToLowerInvariant())
            .Distinct()
            .ToArray();
        if (hosts.Length == 0) hosts = ["api.dictionaryapi.dev"];

        // ReasoningEffort: DB-over-env, then env (which may be empty for
        // non-reasoning models). Empty string is intentional, so do not Coalesce
        // it away to a hard default.
        var reasoningEffort = r.AiProviderReasoningEffort ?? provider.ReasoningEffort ?? string.Empty;

        var temperature = r.AiProviderDefaultTemperature ?? provider.DefaultTemperature;
        temperature = Math.Clamp(temperature, 0.0, 1.0);

        return new AiGatewaySettings(
            ProviderId: Coalesce(r.AiProviderProviderId, provider.ProviderId, "digitalocean-serverless")!,
            BaseUrl: Coalesce(r.AiProviderBaseUrl, provider.BaseUrl, "https://inference.do-ai.run/v1")!,
            DefaultModel: Coalesce(r.AiProviderDefaultModel, provider.DefaultModel, "glm-5")!,
            ReasoningEffort: reasoningEffort,
            DefaultMaxTokens: PositiveOrDefault(r.AiProviderDefaultMaxTokens, provider.DefaultMaxTokens, 4096),
            DefaultTemperature: temperature,
            MaxToolCallsPerCompletion: PositiveOrDefault(r.AiToolMaxToolCallsPerCompletion, tool.MaxToolCallsPerCompletion, 4),
            FeatureGrantCacheSeconds: PositiveOrDefault(r.AiToolFeatureGrantCacheSeconds, tool.FeatureGrantCacheSeconds, 30),
            AllowedExternalHostsCsv: string.Join(",", hosts),
            AllowedExternalHosts: hosts,
            ExternalNetworkPerUserDailyCalls: r.AiToolExternalNetworkPerUserDailyCalls is >= 0
                ? r.AiToolExternalNetworkPerUserDailyCalls.Value
                : (tool.ExternalNetworkPerUserDailyCalls >= 0 ? tool.ExternalNetworkPerUserDailyCalls : 200),
            ExternalNetworkTimeoutMilliseconds: PositiveOrDefault(r.AiToolExternalNetworkTimeoutMilliseconds, tool.ExternalNetworkTimeoutMilliseconds, 4000),
            ExternalNetworkMaxResponseBytes: PositiveOrDefault(r.AiToolExternalNetworkMaxResponseBytes, tool.ExternalNetworkMaxResponseBytes, 65536),
            ClaudeMaxFallbackEnabled: r.AiProviderClaudeMaxFallbackEnabled ?? true,
            ClaudeMaxFallbackModel: NullIfEmpty(r.AiProviderClaudeMaxFallbackModel) ?? AiGatewaySettings.DefaultClaudeMaxModel,
            ClaudeMaxFallbackEffort: EffortOrDefault(r.AiProviderClaudeMaxFallbackEffort),
            ClaudeMaxFallbackAccountsCsv: WithoutRetiredAccounts(NullIfEmpty(r.AiProviderClaudeMaxFallbackAccountsCsv)),
            ReadingReasoningEnabled: r.ReadingReasoningEnabled ?? true,
            ReadingReasoningProvidersCsv: WithoutRetiredAccounts(NullIfEmpty(r.ReadingReasoningProvidersCsv)),
            ReadingReasoningModel: NullIfEmpty(r.ReadingReasoningModel) ?? AiGatewaySettings.DefaultClaudeMaxModel,
            ReadingReasoningEffort: EffortOrDefault(r.ReadingReasoningEffort),
            ReadingReasoningMaxParallel: r.ReadingReasoningMaxParallel is >= 1 and <= 16 ? r.ReadingReasoningMaxParallel.Value : 4,
            ClaudeMaxFallbackMaxTokens: r.AiProviderClaudeMaxFallbackMaxTokens is >= 1_000 and <= 128_000
                ? r.AiProviderClaudeMaxFallbackMaxTokens.Value
                : AiGatewaySettings.DefaultClaudeMaxFallbackMaxTokens,
            ClaudeMaxFallbackExcludedFeaturesCsv: NullIfEmpty(r.AiProviderClaudeMaxFallbackExcludedFeaturesCsv)
                ?? AiGatewaySettings.DefaultClaudeMaxExcludedFeaturesCsv,
            ReadingReasoningMaxQuestionsPerPass: r.ReadingReasoningMaxQuestionsPerPass is >= 1 and <= 5_000
                ? r.ReadingReasoningMaxQuestionsPerPass.Value
                : 400,
            ReadingReasoningBudgetMinutes: r.ReadingReasoningBudgetMinutes is >= 1 and <= 240
                ? r.ReadingReasoningBudgetMinutes.Value
                : 40);
    }

    /// <summary>A stored effort the providers accept, else the owner's extra-high default.</summary>
    private static string EffortOrDefault(string? stored)
        => OetLearner.Api.Services.AiPipeline.AiPipelineEffort.Normalise(stored) ?? AiGatewaySettings.DefaultClaudeMaxEffort;

    private WritingSettings ResolveWriting(RuntimeSettingsRow r, WritingV2Options env)
        => new(
            CronsEnabled: r.WritingCronsEnabled ?? env.CronsEnabled,
            CoachEnabled: r.WritingCoachEnabled ?? env.CoachEnabled,
            CoachDailyCostCapPerLearnerUsd: r.WritingCoachDailyCostCapPerLearnerUsd ?? env.CoachDailyCostCapPerLearnerUsd,
            CoachMaxHintsPerSession: PositiveOrDefault(r.WritingCoachMaxHintsPerSession, env.CoachMaxHintsPerSession, 80),
            CoachMinSecondsBetweenHints: PositiveOrDefault(r.WritingCoachMinSecondsBetweenHints, env.CoachMinSecondsBetweenHints, 30),
            GcvApiKey: Unprotect(r.WritingGcvApiKeyEncrypted) ?? NullIfEmpty(env.GcvApiKey),
            OcrEnabled: r.WritingOcrEnabled ?? env.OcrEnabled,
            AppealsEnabled: r.WritingAppealsEnabled ?? env.AppealsEnabled,
            TutorReviewQueueMaxDepth: PositiveOrDefault(r.WritingTutorReviewQueueMaxDepth, env.TutorReviewQueueMaxDepth, 50),
            TutorReviewMaxWaitHours: PositiveOrDefault(r.WritingTutorReviewMaxWaitHours, env.TutorReviewMaxWaitHours, 36),
            MaxDailyPlanRegenerationsPerDay: PositiveOrDefault(r.WritingMaxDailyPlanRegenerationsPerDay, env.MaxDailyPlanRegenerationsPerDay, 1),
            GradeIdempotencyTtlHours: PositiveOrDefault(r.WritingGradeIdempotencyTtlHours, env.GradeIdempotencyTtlHours, 24));

    private static PlatformSettings ResolvePlatform(RuntimeSettingsRow r, PlatformOptions env)
        => new(
            PublicApiBaseUrl: Coalesce(r.PublicApiBaseUrl, env.PublicApiBaseUrl),
            PublicWebBaseUrl: Coalesce(r.PublicWebBaseUrl, env.PublicWebBaseUrl),
            FallbackEmailDomain: Coalesce(r.FallbackEmailDomain, env.FallbackEmailDomain, "example.invalid")!);

    // Messaging (Twilio SMS / WhatsApp — Wave 3)
    // (DB-over-env: null DB field → env default; secrets decrypted here.)
    private MessagingSettings ResolveMessaging(RuntimeSettingsRow r, TwilioOptions twilio, WhatsAppOptions whatsApp)
    {
        var twilioEnabled = r.TwilioEnabled ?? twilio.Enabled;
        var twilioAccountSid = Coalesce(r.TwilioAccountSid, twilio.AccountSid);
        var twilioAuthToken = Unprotect(r.TwilioAuthTokenEncrypted) ?? NullIfEmpty(twilio.AuthToken);

        var whatsAppEnabled = r.WhatsAppEnabled ?? whatsApp.Enabled;
        var whatsAppAccessToken = Unprotect(r.WhatsAppAccessTokenEncrypted) ?? NullIfEmpty(whatsApp.AccessToken);
        var whatsAppPhoneNumberId = Coalesce(r.WhatsAppPhoneNumberId, whatsApp.PhoneNumberId);

        return new MessagingSettings(
            TwilioEnabled: twilioEnabled,
            TwilioApiBaseUrl: Coalesce(r.TwilioApiBaseUrl, twilio.ApiBaseUrl, "https://api.twilio.com")!,
            TwilioAccountSid: twilioAccountSid,
            TwilioAuthToken: twilioAuthToken,
            TwilioFromNumber: Coalesce(r.TwilioFromNumber, twilio.FromNumber),
            TwilioMessagingServiceSid: Coalesce(r.TwilioMessagingServiceSid, twilio.MessagingServiceSid),
            WhatsAppEnabled: whatsAppEnabled,
            WhatsAppApiBaseUrl: Coalesce(r.WhatsAppApiBaseUrl, whatsApp.ApiBaseUrl, "https://graph.facebook.com/v20.0")!,
            WhatsAppAccessToken: whatsAppAccessToken,
            WhatsAppPhoneNumberId: whatsAppPhoneNumberId,
            WhatsAppFallbackTemplateName: Coalesce(r.WhatsAppFallbackTemplateName, whatsApp.FallbackTemplateName),
            IsTwilioConfigured: twilioEnabled
                && !string.IsNullOrWhiteSpace(twilioAccountSid)
                && !string.IsNullOrWhiteSpace(twilioAuthToken),
            IsWhatsAppConfigured: whatsAppEnabled
                && !string.IsNullOrWhiteSpace(whatsAppAccessToken)
                && !string.IsNullOrWhiteSpace(whatsAppPhoneNumberId));
    }

    // FX / Storage / PdfExtraction / Pronunciation / AuthTokens (Wave 4)
    // (DB-over-env: null DB field → env default; secrets decrypted here.)
    private FxSettings ResolveFx(RuntimeSettingsRow r, FxOptions env)
        => new(
            BaseCurrency: (Coalesce(r.FxBaseCurrency, env.BaseCurrency) ?? "USD").ToUpperInvariant(),
            ApiKey: Unprotect(r.FxApiKeyEncrypted) ?? NullIfEmpty(env.ApiKey),
            ApiBaseUrl: Coalesce(r.FxApiBaseUrl, env.ApiBaseUrl),
            DynamicPricingEnabled: r.FxDynamicPricingEnabled ?? env.DynamicPricingEnabled);

    private StorageSettings ResolveStorage(RuntimeSettingsRow r, StorageOptions env)
    {
        var cu = env.ContentUpload;
        return new StorageSettings(
            Provider: Coalesce(r.StorageProvider, env.Provider, "local")!,
            BucketName: Coalesce(r.StorageBucketName, env.BucketName),
            EndpointUrl: Coalesce(r.StorageEndpointUrl, env.EndpointUrl),
            AccessKeyId: Unprotect(r.StorageAccessKeyIdEncrypted) ?? NullIfEmpty(env.AccessKeyId),
            SecretAccessKey: Unprotect(r.StorageSecretAccessKeyEncrypted) ?? NullIfEmpty(env.SecretAccessKey),
            AwsRegion: Coalesce(r.StorageAwsRegion, env.AwsRegion, "us-east-1")!,
            SignedReadTtlSeconds: PositiveOrDefault(r.StorageSignedReadTtlSeconds, env.SignedReadTtlSeconds, 3600),
            MaxAudioBytes: PositiveLongOrDefault(r.StorageContentUploadMaxAudioBytes, cu.MaxAudioBytes, 150L * 1024 * 1024),
            MaxPdfBytes: PositiveLongOrDefault(r.StorageContentUploadMaxPdfBytes, cu.MaxPdfBytes, 25L * 1024 * 1024),
            MaxImageBytes: PositiveLongOrDefault(r.StorageContentUploadMaxImageBytes, cu.MaxImageBytes, 5L * 1024 * 1024),
            MaxZipBytes: PositiveLongOrDefault(r.StorageContentUploadMaxZipBytes, cu.MaxZipBytes, 500L * 1024 * 1024),
            MaxZipEntries: PositiveOrDefault(r.StorageContentUploadMaxZipEntries, cu.MaxZipEntries, 5000),
            MaxZipEntryBytes: PositiveLongOrDefault(r.StorageContentUploadMaxZipEntryBytes, cu.MaxZipEntryBytes, 150L * 1024 * 1024),
            MaxZipUncompressedBytes: PositiveLongOrDefault(r.StorageContentUploadMaxZipUncompressedBytes, cu.MaxZipUncompressedBytes, 2L * 1024 * 1024 * 1024),
            MaxZipCompressionRatio: r.StorageContentUploadMaxZipCompressionRatio is > 0
                ? r.StorageContentUploadMaxZipCompressionRatio.Value
                : (cu.MaxZipCompressionRatio > 0 ? cu.MaxZipCompressionRatio : 100.0),
            ChunkSizeBytes: PositiveLongOrDefault(r.StorageContentUploadChunkSizeBytes, cu.ChunkSizeBytes, 8L * 1024 * 1024),
            StagingTtlHours: PositiveOrDefault(r.StorageContentUploadStagingTtlHours, cu.StagingTtlHours, 24));
    }

    private PdfExtractionSettings ResolvePdfExtraction(RuntimeSettingsRow r, PdfExtractionOptions env)
        => new(
            Provider: Coalesce(r.PdfExtractionProvider, env.Provider, "auto")!,
            AzureEndpoint: Coalesce(r.PdfExtractionAzureEndpoint, env.AzureEndpoint) ?? string.Empty,
            AzureApiKey: Unprotect(r.PdfExtractionAzureApiKeyEncrypted) ?? NullIfEmpty(env.AzureApiKey),
            MinTextLengthForSuccess: Math.Max(1, r.PdfExtractionMinTextLengthForSuccess ?? (env.MinTextLengthForSuccess > 0 ? env.MinTextLengthForSuccess : 50)));

    private static PronunciationSettings ResolvePronunciation(RuntimeSettingsRow r, PronunciationOptions env)
        => new(
            Provider: Coalesce(r.PronunciationProvider, env.Provider, "auto")!,
            AzureSpeechRegion: Coalesce(r.PronunciationAzureSpeechRegion, env.AzureSpeechRegion) ?? string.Empty,
            AzureLocale: Coalesce(r.PronunciationAzureLocale, env.AzureLocale, "en-GB")!,
            WhisperBaseUrl: Coalesce(r.PronunciationWhisperBaseUrl, env.WhisperBaseUrl) ?? string.Empty,
            WhisperModel: Coalesce(r.PronunciationWhisperModel, env.WhisperModel, "whisper-1")!,
            GeminiBaseUrl: Coalesce(r.PronunciationGeminiBaseUrl, env.GeminiBaseUrl, "https://generativelanguage.googleapis.com/v1beta")!,
            GeminiModel: Coalesce(r.PronunciationGeminiModel, env.GeminiModel, "gemini-3.5-flash")!,
            MaxAudioBytes: PositiveLongOrDefault(r.PronunciationMaxAudioBytes, env.MaxAudioBytes, 15L * 1024 * 1024),
            AudioRetentionDays: PositiveOrDefault(r.PronunciationAudioRetentionDays, env.AudioRetentionDays, 45),
            // FreeTierWeeklyAttemptLimit allows -1 (disabled), so don't clamp to positive.
            FreeTierWeeklyAttemptLimit: r.PronunciationFreeTierWeeklyAttemptLimit ?? env.FreeTierWeeklyAttemptLimit,
            FreeTierWindowDays: PositiveOrDefault(r.PronunciationFreeTierWindowDays, env.FreeTierWindowDays, 7));

    private static AuthTokenSettings ResolveAuthTokens(RuntimeSettingsRow r, AuthTokenOptions env)
        => new(
            AccessTokenLifetime: TimeSpanSecondsOrDefault(r.AuthTokenAccessTokenLifetimeSeconds, env.AccessTokenLifetime),
            RefreshTokenLifetime: TimeSpanSecondsOrDefault(r.AuthTokenRefreshTokenLifetimeSeconds, env.RefreshTokenLifetime),
            OtpLifetime: TimeSpanSecondsOrDefault(r.AuthTokenOtpLifetimeSeconds, env.OtpLifetime),
            AuthenticatorIssuer: Coalesce(r.AuthTokenAuthenticatorIssuer, env.AuthenticatorIssuer));

    /// <summary>Parse the wallet-tier JSON override; fall back to env tiers on
    /// null/empty/malformed/invalid input (Amount &gt; 0, Credits/Bonus &gt;= 0).</summary>
    private static IReadOnlyList<WalletTopUpTierOption> ResolveWalletTiers(string? json, List<WalletTopUpTierOption> envTiers)
    {
        if (string.IsNullOrWhiteSpace(json)) return envTiers;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<WalletTopUpTierOption>>(json!);
            if (parsed is { Count: > 0 }
                && parsed.All(t => t.Amount > 0 && t.Credits >= 0 && t.Bonus >= 0))
            {
                return parsed;
            }
        }
        catch (JsonException) { /* keep env defaults on malformed JSON */ }
        return envTiers;
    }

    private static TimeSpan TimeSpanSecondsOrDefault(int? seconds, TimeSpan fallback)
        => seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value) : fallback;

    private static string UpperOrDefault(string? dbValue, string? envValue, string hardDefault)
        => (Coalesce(dbValue, envValue, hardDefault) ?? hardDefault).ToUpperInvariant();

    private static string? JoinHosts(string[]? hosts)
        => hosts is { Length: > 0 } ? string.Join(",", hosts) : null;

    private static LiveClassSettings ResolveLiveClassSettings(RuntimeSettingsRow r)
        => new(AiRecordingProcessingEnabled: r.LiveClassesAiRecordingProcessingEnabled ?? false);

    private SpeakingWhisperSettings ResolveSpeakingWhisper(RuntimeSettingsRow r)
    {
        var dbKey = Unprotect(r.SpeakingWhisperApiKeyEncrypted);
        var fallbackKey = NullIfEmpty(_config["Speaking:Whisper:ApiKey"]);
        var key = !string.IsNullOrWhiteSpace(dbKey) ? dbKey : fallbackKey;
        var baseUrl = Coalesce(r.SpeakingWhisperBaseUrl, _config["Speaking:Whisper:BaseUrl"], "https://api.openai.com/v1") ?? "https://api.openai.com/v1";
        var model = Coalesce(r.SpeakingWhisperModel, _config["Speaking:Whisper:Model"], "whisper-1") ?? "whisper-1";
        return new SpeakingWhisperSettings(
            ApiKey: key,
            BaseUrl: baseUrl,
            Model: model,
            IsConfigured: !string.IsNullOrWhiteSpace(key));
    }

    private SpeakingLiveKitSettings ResolveSpeakingLiveKit(RuntimeSettingsRow r)
    {
        var provider = Coalesce(r.SpeakingLiveKitProvider, _config["LiveKit:Provider"], "disabled") ?? "disabled";
        var apiKey = Unprotect(r.SpeakingLiveKitApiKeyEncrypted) ?? NullIfEmpty(_config["LiveKit:ApiKey"]);
        var apiSecret = Unprotect(r.SpeakingLiveKitApiSecretEncrypted) ?? NullIfEmpty(_config["LiveKit:ApiSecret"]);
        var wssUrl = Coalesce(r.SpeakingLiveKitWssUrl, _config["LiveKit:WssUrl"]);
        var webhookSecret = Unprotect(r.SpeakingLiveKitWebhookSigningSecretEncrypted) ?? NullIfEmpty(_config["LiveKit:WebhookSigningSecret"]);
        var egressBucket = Coalesce(r.SpeakingLiveKitEgressBucket, _config["LiveKit:EgressBucket"]);
        var maxDuration = r.SpeakingLiveKitDefaultMaxDurationSeconds ?? ParseInt(_config["LiveKit:DefaultMaxDurationSeconds"]) ?? 1800;
        var egressEnabled = r.SpeakingLiveKitEgressEnabled ?? ParseBool(_config["LiveKit:EgressEnabled"]) ?? false;
        var isEnabled = !string.Equals(provider, "disabled", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(apiKey);
        return new SpeakingLiveKitSettings(
            Provider: provider,
            ApiKey: apiKey,
            ApiSecret: apiSecret,
            WssUrl: wssUrl,
            WebhookSigningSecret: webhookSecret,
            EgressBucket: egressBucket,
            DefaultMaxDurationSeconds: Math.Clamp(maxDuration, 60, 7200),
            EgressEnabled: egressEnabled,
            IsEnabled: isEnabled);
    }

    private SpeakingAiSettings ResolveSpeakingAi(RuntimeSettingsRow r)
    {
        var anthropicKey = Unprotect(r.SpeakingAnthropicApiKeyEncrypted) ?? NullIfEmpty(_config["Anthropic:ApiKey"]);
        var elevenLabsKey = Unprotect(r.SpeakingElevenLabsApiKeyEncrypted) ?? NullIfEmpty(_config["ElevenLabs:ApiKey"]);
        return new SpeakingAiSettings(
            AnthropicApiKey: anthropicKey,
            ElevenLabsApiKey: elevenLabsKey,
            IsAnthropicConfigured: !string.IsNullOrWhiteSpace(anthropicKey),
            IsElevenLabsConfigured: !string.IsNullOrWhiteSpace(elevenLabsKey));
    }

    private SpeakingStorageSettings ResolveSpeakingStorage(RuntimeSettingsRow r)
    {
        var accessKeyId = Coalesce(r.SpeakingAwsAccessKeyId, _config["Aws:AccessKeyId"]);
        var secretKey = Unprotect(r.SpeakingAwsSecretAccessKeyEncrypted) ?? NullIfEmpty(_config["Aws:SecretAccessKey"]);
        var region = Coalesce(r.SpeakingAwsRegion, _config["Aws:Region"], "eu-west-2") ?? "eu-west-2";
        var bucket = Coalesce(r.SpeakingAwsBucket, _config["Aws:Bucket"]);
        return new SpeakingStorageSettings(
            AwsAccessKeyId: accessKeyId,
            AwsSecretAccessKey: secretKey,
            Region: region,
            Bucket: bucket,
            IsConfigured: !string.IsNullOrWhiteSpace(accessKeyId) && !string.IsNullOrWhiteSpace(secretKey) && !string.IsNullOrWhiteSpace(bucket));
    }

    private SpeakingComplianceSettings ResolveSpeakingCompliance(RuntimeSettingsRow r)
    {
        var consentVersion = SpeakingConsentVersions.Effective(Coalesce(r.SpeakingComplianceCurrentConsentVersion, _config["SpeakingCompliance:CurrentConsentVersion"], SpeakingConsentVersions.Calibration));
        var liveVideoVersion = Coalesce(r.SpeakingComplianceCurrentLiveVideoConsentVersion, _config["SpeakingCompliance:CurrentLiveVideoConsentVersion"], "live_video_with_tutor.v1") ?? "live_video_with_tutor.v1";
        var retentionDefault = r.SpeakingComplianceRetentionDaysDefault ?? ParseInt(_config["SpeakingCompliance:RetentionDaysDefault"]) ?? 90;
        var retentionTutor = r.SpeakingComplianceRetentionDaysWhenTutorReviewed ?? ParseInt(_config["SpeakingCompliance:RetentionDaysWhenTutorReviewed"]) ?? 365;
        var auditRetention = r.SpeakingComplianceAuditLogRetentionDays ?? ParseInt(_config["SpeakingCompliance:AuditLogRetentionDays"]) ?? 2555;
        return new SpeakingComplianceSettings(
            CurrentConsentVersion: consentVersion,
            CurrentLiveVideoConsentVersion: liveVideoVersion,
            RetentionDaysDefault: Math.Max(1, retentionDefault),
            RetentionDaysWhenTutorReviewed: Math.Max(1, retentionTutor),
            AuditLogRetentionDays: Math.Max(1, auditRetention));
    }

    private SpeakingFeatureSettings ResolveSpeakingFeatures(RuntimeSettingsRow r)
    {
        var v2 = r.SpeakingV2Enabled ?? ParseBool(_config["Features:SpeakingV2"]) ?? false;
        return new SpeakingFeatureSettings(SpeakingV2Enabled: v2);
    }

    /// <summary>Placement test rollout flags: DB override, then env
    /// (Features:PlacementEnabled / Features:PlacementBetaOnly /
    /// Features:PlacementBetaEmails), default OFF — the assessment only
    /// becomes reachable when the owner turns it on. BetaOnly narrows the
    /// enabled flag to the comma/semicolon-separated BetaEmails allowlist.</summary>
    private PlacementSettings ResolvePlacement(RuntimeSettingsRow r)
    {
        var enabled = r.PlacementEnabled ?? ParseBool(_config["Features:PlacementEnabled"]) ?? false;
        var betaOnly = r.PlacementBetaOnly ?? ParseBool(_config["Features:PlacementBetaOnly"]) ?? false;
        var betaEmails = r.PlacementBetaEmails ?? _config["Features:PlacementBetaEmails"];
        // Retention: DB override, then env (Features:PlacementRetentionDays), then the built-in 90.
        // An out-of-range value falls back to the default rather than shortening retention by accident.
        var retention = r.PlacementRetentionDays ?? ParseInt(_config["Features:PlacementRetentionDays"]);
        var retentionDays = retention is >= PlacementSettings.MinRetentionDays and <= PlacementSettings.MaxRetentionDays
            ? retention.Value
            : PlacementSettings.DefaultRetentionDays;
        // The second rater is a Placement tunable (Admin > Settings > All backend tunables); the legacy
        // RuntimeSettings columns are kept only so the conversion never drops a value on deploy.
        return new PlacementSettings(
            PlacementEnabled: enabled,
            BetaOnly: betaOnly,
            BetaEmails: betaEmails,
            RetentionDays: retentionDays);
    }

    private static int? ParseInt(string? s)
        => int.TryParse(s, out var v) ? v : null;

    private static bool? ParseBool(string? s)
        => bool.TryParse(s, out var v) ? v : null;

    private static IReadOnlyList<string> ParseCsvList(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<string>();
        return csv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static value => value.Length > 0)
            .ToArray();
    }

    private static string? Coalesce(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string? NullIfEmpty(string? s)
        => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>The stored Claude Max account list without any retired account (one Max account only, 15 Dec 2026);
    /// the primary account when nothing is stored or everything stored is retired. The stored value is never rewritten.</summary>
    private static string WithoutRetiredAccounts(string? stored)
    {
        if (stored is null) return AiGatewaySettings.DefaultClaudeMaxAccountsCsv;
        var kept = stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(code => !OetLearner.Api.Services.AiPipeline.AiPipelineDefaults.IsRetired(code))
            .ToArray();
        return kept.Length == 0 ? AiGatewaySettings.DefaultClaudeMaxAccountsCsv : string.Join(',', kept);
    }

    private string? ResolveStoredSecretOrFallback(string? cipher, string? fallback, string key)
    {
        if (string.IsNullOrEmpty(cipher))
        {
            return NullIfEmpty(fallback);
        }

        try
        {
            return _protector.Unprotect(cipher);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Runtime setting {key} could not be decrypted.", ex);
        }
    }

    private void ValidateEffectiveZoomSettings(ZoomSettings zoom)
    {
        if (_environment.IsProduction() && zoom.AllowSandboxFallback)
        {
            throw new InvalidOperationException("Zoom sandbox fallback cannot be enabled in production.");
        }

        ValidateZoomEndpoint(zoom.ApiBaseUrl, "Zoom ApiBaseUrl", ["api.zoom.us", "api.zoom.com"]);
        ValidateZoomEndpoint(zoom.TokenUrl, "Zoom TokenUrl", ["zoom.us", "zoom.com"]);
    }

    private static void ValidateZoomEndpoint(string value, string name, IReadOnlyCollection<string> allowedHosts)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"{name} must be an https:// URL.");
        }

        if (!allowedHosts.Any(host => string.Equals(host, uri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"{name} must use an official Zoom host.");
        }
    }

    private static double? ParseDouble(string? s)
        => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
}
