using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace OetLearner.Api.Domain;

/// <summary>
/// Runtime overrides for cross-cutting infrastructure secrets and tunables
/// (Brevo / SMTP, Stripe, Sentry, Backup S3, OAuth providers, Push, Upload scanner, Zoom). Singleton
/// row keyed on <c>Id == "default"</c> — admins edit this via
/// <c>PUT /v1/admin/runtime-settings</c>. At request time, the
/// <see cref="OetLearner.Api.Services.Settings.IRuntimeSettingsProvider"/>
/// merges these overrides on top of the env-var / appsettings defaults and
/// returns a computed effective view.
///
/// Secret fields (API keys, client secrets, webhook secrets, private keys)
/// are encrypted at rest via ASP.NET Data Protection with the purpose
/// <c>RuntimeSettings.Secret.v1</c> — never stored plain. They always carry
/// the <c>XxxEncrypted</c> suffix to make the storage contract obvious at
/// the type level.
///
/// All override fields are nullable: <c>null</c> means "no override — fall
/// back to the env/appsettings value".
/// </summary>
public class RuntimeSettingsRow
{
    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = "default";

    // ── Email / Brevo ──────────────────────────────────────────────
    public string? BrevoApiKeyEncrypted { get; set; }
    public int? BrevoEmailVerificationTemplateId { get; set; }
    public int? BrevoPasswordResetTemplateId { get; set; }

    [MaxLength(256)] public string? SmtpHost { get; set; }
    public int? SmtpPort { get; set; }
    [MaxLength(256)] public string? SmtpUsername { get; set; }
    public string? SmtpPasswordEncrypted { get; set; }
    [MaxLength(256)] public string? SmtpFromAddress { get; set; }
    [MaxLength(256)] public string? SmtpFromName { get; set; }

    // ── Email partial-coverage gap (Wave 3) ────────────────────────
    // Extends the existing Email/Brevo + SMTP coverage with the remaining
    // template IDs, the Brevo webhook secret, and the Brevo/SMTP master flags.
    // Brevo:BaseUrl / FromEmail / FromName + the core SMTP host/port/etc stay as
    // the existing columns above and are intentionally not duplicated.
    public int? BrevoWelcomeTemplateId { get; set; }
    public int? BrevoPasswordChangedTemplateId { get; set; }
    public int? BrevoMfaEnabledTemplateId { get; set; }
    public int? BrevoAdminInviteTemplateId { get; set; }
    public int? BrevoSecurityAlertTemplateId { get; set; }
    public int? BrevoReviewCompletedTemplateId { get; set; }
    public string? BrevoWebhookSecretEncrypted { get; set; }
    public bool? BrevoEnabled { get; set; }
    public bool? SmtpEnabled { get; set; }
    public bool? SmtpEnableSsl { get; set; }

    // ── Transactional / marketing sender split ─────────────────────
    [MaxLength(256)] public string? AuthFromAddress { get; set; }
    [MaxLength(256)] public string? AuthFromName { get; set; }
    [MaxLength(256)] public string? MarketingFromAddress { get; set; }
    [MaxLength(256)] public string? MarketingFromName { get; set; }
    [MaxLength(256)] public string? ProductFromAddress { get; set; }
    [MaxLength(256)] public string? ProductFromName { get; set; }
    [MaxLength(256)] public string? SupportFromAddress { get; set; }
    [MaxLength(256)] public string? SupportFromName { get; set; }

    // ── Billing / Stripe ───────────────────────────────────────────
    public string? StripeSecretKeyEncrypted { get; set; }
    [MaxLength(256)] public string? StripePublishableKey { get; set; }
    public string? StripeWebhookSecretEncrypted { get; set; }
    [MaxLength(1024)] public string? StripeSuccessUrl { get; set; }
    [MaxLength(1024)] public string? StripeCancelUrl { get; set; }
    /// <summary>
    /// Public app/web base URL (e.g. https://app.oetwithdrhesham.co.uk) used to build
    /// absolute checkout success/cancel return URLs without depending on the
    /// <c>Platform:PublicWebBaseUrl</c> environment variable. Falls back to that env var
    /// when null. Lets admins drive Stripe checkout entirely from the settings UI.
    /// </summary>
    [MaxLength(1024)] public string? BillingPublicAppBaseUrl { get; set; }

    // ── Stripe Tax / Customer Portal / Radar (Wave A5) ─────────────
    public bool? StripeTaxAutomaticEnabled { get; set; }
    /// <summary>CSV of Stripe tax registration codes (e.g., "UK_VAT,EU_OSS,AU_GST").</summary>
    [MaxLength(1024)] public string? StripeTaxRegistrationsCsv { get; set; }
    [MaxLength(128)] public string? StripeCustomerPortalConfigurationId { get; set; }
    public bool? StripeRadarHighRiskCountryAllowReview { get; set; }
    [MaxLength(1024)] public string? StripeRadarBlockEmailDomainsCsv { get; set; }

    [MaxLength(256)] public string? PayPalClientId { get; set; }
    public string? PayPalClientSecretEncrypted { get; set; }
    public string? PayPalWebhookIdEncrypted { get; set; }
    [MaxLength(1024)] public string? PayPalSuccessUrl { get; set; }
    [MaxLength(1024)] public string? PayPalCancelUrl { get; set; }
    /// <summary>
    /// Whether PayPal Expanded checkout may render embedded Advanced Card Fields (type the
    /// card directly on our page). Null = use the env/default (true). Admins flip this off
    /// instantly — without a deploy — if the live account loses Advanced Cards eligibility;
    /// the embedded UI then degrades to PayPal/Venmo/Pay Later buttons only.
    /// </summary>
    public bool? PayPalAdvancedCardsEnabled { get; set; }

    // ── Sentry ─────────────────────────────────────────────────────
    [MaxLength(512)] public string? SentryDsn { get; set; }
    [MaxLength(64)] public string? SentryEnvironment { get; set; }
    public double? SentrySampleRate { get; set; }

    // ── Backup S3 ──────────────────────────────────────────────────
    [MaxLength(1024)] public string? BackupS3Url { get; set; }
    [MaxLength(256)] public string? BackupAwsAccessKeyId { get; set; }
    public string? BackupAwsSecretAccessKeyEncrypted { get; set; }
    public string? BackupGpgPassphraseEncrypted { get; set; }
    [MaxLength(1024)] public string? BackupAlertWebhook { get; set; }

    // ── OAuth providers ────────────────────────────────────────────
    [MaxLength(256)] public string? GoogleClientId { get; set; }
    public string? GoogleClientSecretEncrypted { get; set; }

    [MaxLength(256)] public string? AppleClientId { get; set; }
    [MaxLength(64)] public string? AppleTeamId { get; set; }
    [MaxLength(64)] public string? AppleKeyId { get; set; }
    public string? ApplePrivateKeyEncrypted { get; set; }

    [MaxLength(256)] public string? FacebookAppId { get; set; }
    public string? FacebookAppSecretEncrypted { get; set; }

    // ── Push (APNs / FCM) ──────────────────────────────────────────
    [MaxLength(64)] public string? ApnsKeyId { get; set; }
    [MaxLength(64)] public string? ApnsTeamId { get; set; }
    [MaxLength(256)] public string? ApnsBundleId { get; set; }
    public string? ApnsAuthKeyEncrypted { get; set; }
    /// <summary>
    /// Full Firebase service-account JSON key (Firebase Console → Project Settings →
    /// Service Accounts → Generate new private key). FCM's legacy server-key HTTP API
    /// was shut down by Google in 2024 — sending now requires the HTTP v1 API, which
    /// authenticates via an OAuth2 token minted from this service account, not a static key.
    /// </summary>
    public string? FcmServiceAccountJsonEncrypted { get; set; }
    [MaxLength(256)] public string? FcmProjectId { get; set; }
    [MaxLength(256)] public string? VapidSubject { get; set; }
    [MaxLength(512)] public string? VapidPublicKey { get; set; }
    public string? VapidPrivateKeyEncrypted { get; set; }

    // ── Upload scanner / ClamAV ────────────────────────────────────
    [MaxLength(32)] public string? UploadScannerProvider { get; set; }
    [MaxLength(256)] public string? UploadScannerHost { get; set; }
    public int? UploadScannerPort { get; set; }
    public int? UploadScannerTimeoutSeconds { get; set; }
    public bool? UploadScannerFailClosedOnError { get; set; }

    // ── Zoom live classes ──────────────────────────────────────────
    public bool? ZoomEnabled { get; set; }
    [MaxLength(256)] public string? ZoomAccountId { get; set; }
    [MaxLength(256)] public string? ZoomClientId { get; set; }
    public string? ZoomClientSecretEncrypted { get; set; }
    [MaxLength(512)] public string? ZoomApiBaseUrl { get; set; }
    [MaxLength(512)] public string? ZoomTokenUrl { get; set; }
    [MaxLength(256)] public string? ZoomHostUserId { get; set; }
    [MaxLength(256)] public string? ZoomMeetingSdkKey { get; set; }
    public string? ZoomMeetingSdkSecretEncrypted { get; set; }
    public string? ZoomWebhookSecretTokenEncrypted { get; set; }
    public int? ZoomWebhookRetryToleranceSeconds { get; set; }
    public bool? ZoomAllowSandboxFallback { get; set; }

    // ── Live Class AI Pipeline (Wave A2) ──────────────────────────
    /// <summary>
    /// Feature flag for the AI recording-processing pipeline (transcribe,
    /// summarise, translate, embed). When <c>null</c> or <c>false</c> the
    /// background-job bodies short-circuit cleanly without making any AI
    /// calls. Defaults <c>false</c> (off) until an admin enables it.
    /// </summary>
    public bool? LiveClassesAiRecordingProcessingEnabled { get; set; }

    // ── Speaking Whisper transcription (RULE_40 tone pipeline) ─────
    // 2026-05-28 audit fix — Dr. Hesham asked for the Whisper API key to be
    // configurable from the admin panel. Stored encrypted via the existing
    // RuntimeSettings.Secret.v1 protector. When null the OpenAiWhisperSpeakingProvider
    // falls back to the appsettings (`Speaking:Whisper:ApiKey`) or, when no
    // key is configured, an explicit unavailable provider.
    public string? SpeakingWhisperApiKeyEncrypted { get; set; }
    [MaxLength(512)] public string? SpeakingWhisperBaseUrl { get; set; }
    [MaxLength(64)] public string? SpeakingWhisperModel { get; set; }

    // ── Speaking LiveKit (live tutor rooms + egress recording) ─────
    [MaxLength(32)] public string? SpeakingLiveKitProvider { get; set; }
    public string? SpeakingLiveKitApiKeyEncrypted { get; set; }
    public string? SpeakingLiveKitApiSecretEncrypted { get; set; }
    [MaxLength(512)] public string? SpeakingLiveKitWssUrl { get; set; }
    public string? SpeakingLiveKitWebhookSigningSecretEncrypted { get; set; }
    [MaxLength(256)] public string? SpeakingLiveKitEgressBucket { get; set; }
    public int? SpeakingLiveKitDefaultMaxDurationSeconds { get; set; }
    public bool? SpeakingLiveKitEgressEnabled { get; set; }

    // ── Speaking AI (Anthropic — scoring + patient turns) ──────────
    public string? SpeakingAnthropicApiKeyEncrypted { get; set; }

    // ── Speaking ElevenLabs (AI patient TTS) ───────────────────────
    public string? SpeakingElevenLabsApiKeyEncrypted { get; set; }

    // ── Speaking AWS S3 (recording archive) ────────────────────────
    [MaxLength(256)] public string? SpeakingAwsAccessKeyId { get; set; }
    public string? SpeakingAwsSecretAccessKeyEncrypted { get; set; }
    [MaxLength(64)] public string? SpeakingAwsRegion { get; set; }
    [MaxLength(256)] public string? SpeakingAwsBucket { get; set; }

    // ── Speaking Compliance (consent versioning + retention) ───────
    [MaxLength(64)] public string? SpeakingComplianceCurrentConsentVersion { get; set; }
    [MaxLength(64)] public string? SpeakingComplianceCurrentLiveVideoConsentVersion { get; set; }
    public int? SpeakingComplianceRetentionDaysDefault { get; set; }
    public int? SpeakingComplianceRetentionDaysWhenTutorReviewed { get; set; }
    public int? SpeakingComplianceAuditLogRetentionDays { get; set; }

    // ── Speaking Feature Flag ──────────────────────────────────────
    public bool? SpeakingV2Enabled { get; set; }

    // ── Placement Test (private GEPA engine) ───────────────────────
    public bool? PlacementEnabled { get; set; }
    public bool? PlacementBetaOnly { get; set; }
    [MaxLength(2048)] public string? PlacementBetaEmails { get; set; }
    /// <summary>Days a placement session's recordings (and an abandoned session) are kept before
    /// the retention sweep removes them. Null = the built-in default (90).</summary>
    public int? PlacementRetentionDays { get; set; }
    /// <summary>Legacy location of the second-rater settings. The live values are the Placement tunables
    /// <c>placement.second_rater_enabled/model/effort</c> (Admin &gt; Settings &gt; All backend tunables); the
    /// conversion migration copied any value stored here. The columns stay so no deploy drops a production value.</summary>
    public bool? PlacementSecondRaterEnabled { get; set; }
    /// <summary>Legacy: see <see cref="PlacementSecondRaterEnabled"/>.</summary>
    [MaxLength(64)] public string? PlacementSecondRaterModel { get; set; }
    /// <summary>Legacy: see <see cref="PlacementSecondRaterEnabled"/>.</summary>
    [MaxLength(16)] public string? PlacementSecondRaterEffort { get; set; }

    // ── Checkout.com (premium MENA + global cards) ─────────────────
    [MaxLength(512)] public string? CheckoutComApiBaseUrl { get; set; }
    public string? CheckoutComSecretKeyEncrypted { get; set; }
    [MaxLength(256)] public string? CheckoutComPublicKey { get; set; }
    [MaxLength(128)] public string? CheckoutComProcessingChannelId { get; set; }
    public string? CheckoutComWebhookSecretEncrypted { get; set; }
    [MaxLength(1024)] public string? CheckoutComSuccessUrl { get; set; }
    [MaxLength(1024)] public string? CheckoutComCancelUrl { get; set; }

    // ── Paymob (Egypt) ─────────────────────────────────────────────
    [MaxLength(512)] public string? PaymobApiBaseUrl { get; set; }
    public string? PaymobApiKeyEncrypted { get; set; }
    [MaxLength(128)] public string? PaymobMerchantId { get; set; }
    public string? PaymobHmacSecretEncrypted { get; set; }
    /// <summary>JSON map of method name → integration id (e.g. {"card":123}).</summary>
    [MaxLength(1024)] public string? PaymobIntegrationIdsJson { get; set; }
    public int? PaymobIframeId { get; set; }
    [MaxLength(1024)] public string? PaymobSuccessUrl { get; set; }
    [MaxLength(1024)] public string? PaymobCancelUrl { get; set; }

    // ── PayTabs (Gulf/Egypt) ───────────────────────────────────────
    [MaxLength(512)] public string? PayTabsApiBaseUrl { get; set; }
    public string? PayTabsServerKeyEncrypted { get; set; }
    [MaxLength(128)] public string? PayTabsProfileId { get; set; }
    public string? PayTabsWebhookSecretEncrypted { get; set; }
    [MaxLength(1024)] public string? PayTabsSuccessUrl { get; set; }
    [MaxLength(1024)] public string? PayTabsCancelUrl { get; set; }

    // ── EasyKash (Egypt hosted Direct-Pay) ─────────────────────────
    [MaxLength(512)] public string? EasyKashApiBaseUrl { get; set; }
    public string? EasyKashApiKeyEncrypted { get; set; }
    public string? EasyKashHmacSecretEncrypted { get; set; }
    /// <summary>CSV of EasyKash payment-method ids to offer (e.g. "2,4,5"). Empty = all dashboard-enabled.</summary>
    [MaxLength(256)] public string? EasyKashPaymentOptionsCsv { get; set; }
    /// <summary>"passthrough" (charge quote currency) or "egp" (FX-convert to EGP).</summary>
    [MaxLength(32)] public string? EasyKashCurrencyMode { get; set; }
    [MaxLength(1024)] public string? EasyKashSuccessUrl { get; set; }
    [MaxLength(1024)] public string? EasyKashCancelUrl { get; set; }

    // ── Whop (primary Global / Outside Egypt) ──────────────────────
    [MaxLength(512)] public string? WhopApiBaseUrl { get; set; }
    public string? WhopApiKeyEncrypted { get; set; }
    [MaxLength(128)] public string? WhopCompanyId { get; set; }
    public string? WhopWebhookSecretEncrypted { get; set; }
    [MaxLength(1024)] public string? WhopSuccessUrl { get; set; }
    [MaxLength(1024)] public string? WhopCancelUrl { get; set; }

    // ── Fawaterak (secondary Global / Outside Egypt) ───────────────
    [MaxLength(512)] public string? FawaterakApiBaseUrl { get; set; }
    public string? FawaterakHashApiKeyEncrypted { get; set; }
    [MaxLength(128)] public string? FawaterakProviderKey { get; set; }
    [MaxLength(1024)] public string? FawaterakSuccessUrl { get; set; }
    [MaxLength(1024)] public string? FawaterakFailUrl { get; set; }
    [MaxLength(1024)] public string? FawaterakPendingUrl { get; set; }
    // API v3 (OAuth client credentials; v2 ends 31 Dec 2026). Secret is encrypted; null base URL = live host.
    [MaxLength(512)] public string? FawaterakV3ApiBaseUrl { get; set; }
    [MaxLength(256)] public string? FawaterakV3ClientId { get; set; }
    public string? FawaterakV3ClientSecretEncrypted { get; set; }

    // ── Soketi (realtime websocket push) ───────────────────────────
    [MaxLength(256)] public string? SoketiHost { get; set; }
    public int? SoketiPort { get; set; }
    [MaxLength(128)] public string? SoketiAppId { get; set; }
    [MaxLength(256)] public string? SoketiAppKey { get; set; }
    public string? SoketiAppSecretEncrypted { get; set; }
    public bool? SoketiUseTls { get; set; }
    public bool? SoketiEnabled { get; set; }

    // ── Data retention sweeper (high-volume event tables) ──────────
    // Retention windows are stored as whole days; the sweep cadence as whole
    // hours. null on any field falls back to the env/appsettings default in
    // DataRetentionOptions. A retention of 0 disables the sweep for that table.
    public int? DataRetentionAnalyticsEventsDays { get; set; }
    public int? DataRetentionAuditEventsDays { get; set; }
    public int? DataRetentionPaymentWebhookEventsDays { get; set; }
    public int? DataRetentionPaymentWebhookPiiNullOutAgeDays { get; set; }
    public int? DataRetentionNotificationDeliveryAttemptsDays { get; set; }
    public int? DataRetentionSweepIntervalHours { get; set; }
    public int? DataRetentionBatchSize { get; set; }

    /// <summary>Security spec §4.4 retention for the SecurityEvents table
    /// (auth lifecycle / session / device / risk telemetry). Default (env):
    /// 180 days — shorter than AuditEvents because volume is much higher and
    /// the forensic value decays faster than admin-action history.</summary>
    public int? DataRetentionSecurityEventsDays { get; set; }

    // ── Expert auto-assignment loop (Writing review queue) ─────────
    public bool? ExpertAutoAssignmentEnabled { get; set; }
    public int? ExpertAutoAssignmentPollingIntervalSeconds { get; set; }
    public int? ExpertAutoAssignmentSlaEscalationIntervalSeconds { get; set; }
    public int? ExpertAutoAssignmentSlaHoursStandard { get; set; }
    public int? ExpertAutoAssignmentSlaHoursExpress { get; set; }
    public int? ExpertAutoAssignmentMaxActiveAssignmentsPerExpert { get; set; }
    public int? ExpertAutoAssignmentLookbackHoursForLoad { get; set; }
    public int? ExpertAutoAssignmentBatchSize { get; set; }

    // ── Password policy (complexity + HIBP breach check) ───────────
    public int? PasswordPolicyMinimumLength { get; set; }
    public bool? PasswordPolicyRequireMixedCase { get; set; }
    public bool? PasswordPolicyRequireDigit { get; set; }
    public bool? PasswordPolicyRequireSymbol { get; set; }
    public bool? PasswordPolicyBreachCheckEnabled { get; set; }
    [MaxLength(512)] public string? PasswordPolicyBreachApiBaseUrl { get; set; }
    public int? PasswordPolicyBreachApiTimeoutSeconds { get; set; }

    // ── AI Assistant (orchestration tunables — Wave 2) ─────────────
    // Orchestration logic knobs for the codebase AI assistant. AI provider
    // CREDENTIALS live in AiProviderRegistry, never here. AllowedRoots /
    // IndexExcludePatterns stay env-only (security boundary) and are excluded.
    public bool? AiAssistantGlobalEnabled { get; set; }
    public bool? AiAssistantRequireApprovalAlways { get; set; }
    public int? AiAssistantMaxIterations { get; set; }
    public int? AiAssistantMaxContextMessages { get; set; }
    public int? AiAssistantBackupRetentionDays { get; set; }
    public long? AiAssistantMaxWriteFileSizeBytes { get; set; }
    public int? AiAssistantCommandTimeoutSeconds { get; set; }
    public int? AiAssistantCircuitBreakerMaxFailures { get; set; }
    public int? AiAssistantCircuitBreakerFailureWindowSeconds { get; set; }
    public int? AiAssistantCircuitBreakerMaxWrites { get; set; }
    public int? AiAssistantCircuitBreakerWriteWindowSeconds { get; set; }
    public string? AiAssistantEmbeddingModel { get; set; }
    public int? AiAssistantMaxChunkTokens { get; set; }

    // ── AI gateway / tooling knobs (Wave 2) ────────────────────────
    // Non-credential AiProviderOptions (AI:*) + AiToolOptions (AiTool:*).
    // AI:ApiKey is EXCLUDED — handled by AiProviderRegistry (encrypted row).
    [MaxLength(64)] public string? AiProviderProviderId { get; set; }
    [MaxLength(512)] public string? AiProviderBaseUrl { get; set; }
    [MaxLength(128)] public string? AiProviderDefaultModel { get; set; }
    [MaxLength(16)] public string? AiProviderReasoningEffort { get; set; }
    public int? AiProviderDefaultMaxTokens { get; set; }
    public double? AiProviderDefaultTemperature { get; set; }
    public int? AiToolMaxToolCallsPerCompletion { get; set; }
    public int? AiToolFeatureGrantCacheSeconds { get; set; }
    [MaxLength(1024)] public string? AiToolAllowedExternalHostsCsv { get; set; }
    public int? AiToolExternalNetworkPerUserDailyCalls { get; set; }
    public int? AiToolExternalNetworkTimeoutMilliseconds { get; set; }
    public int? AiToolExternalNetworkMaxResponseBytes { get; set; }

    // Claude Max retry for a failed paid Anthropic API call (owner directive 2026-10-23). Null = built-in default.
    public bool? AiProviderClaudeMaxFallbackEnabled { get; set; }
    [MaxLength(128)] public string? AiProviderClaudeMaxFallbackModel { get; set; }
    [MaxLength(16)] public string? AiProviderClaudeMaxFallbackEffort { get; set; }
    [MaxLength(256)] public string? AiProviderClaudeMaxFallbackAccountsCsv { get; set; }

    // Reading "Source Evidence & Reasoning" batch (ai-worker). Null = built-in default.
    public bool? ReadingReasoningEnabled { get; set; }
    [MaxLength(256)] public string? ReadingReasoningProvidersCsv { get; set; }
    [MaxLength(128)] public string? ReadingReasoningModel { get; set; }
    [MaxLength(16)] public string? ReadingReasoningEffort { get; set; }
    public int? ReadingReasoningMaxParallel { get; set; }
    public int? ReadingReasoningMaxQuestionsPerPass { get; set; }
    public int? ReadingReasoningBudgetMinutes { get; set; }
    public int? AiProviderClaudeMaxFallbackMaxTokens { get; set; }
    [MaxLength(512)] public string? AiProviderClaudeMaxFallbackExcludedFeaturesCsv { get; set; }

    // ── Writing module V2 (Wave 2) ─────────────────────────────────
    // Feature flags + coach/queue/OCR tunables. GcvApiKey is the only secret.
    // TessdataPath + V2Seeder.Enabled stay env-only (excluded).
    public bool? WritingCronsEnabled { get; set; }
    public bool? WritingCoachEnabled { get; set; }
    [Column(TypeName = "numeric(10,2)")] public decimal? WritingCoachDailyCostCapPerLearnerUsd { get; set; }
    public int? WritingCoachMaxHintsPerSession { get; set; }
    public int? WritingCoachMinSecondsBetweenHints { get; set; }
    public string? WritingGcvApiKeyEncrypted { get; set; }
    public bool? WritingOcrEnabled { get; set; }
    public bool? WritingAppealsEnabled { get; set; }
    public int? WritingTutorReviewQueueMaxDepth { get; set; }
    public int? WritingTutorReviewMaxWaitHours { get; set; }
    public int? WritingMaxDailyPlanRegenerationsPerDay { get; set; }
    public int? WritingGradeIdempotencyTtlHours { get; set; }

    // ── Writing AI subscription provider (owner directive 2026-09-29) ──────
    // Controls which subscription-backed provider serves Writing AI calls.
    // Mode: "auto" (Claude 20x primary, Codex fallback) | "claude" | "codex".
    // Warn/Failover are weekly-utilisation percentages for the Claude 20x
    // allowance; the quota-exhaustion marker is set by the selector when the
    // Claude sidecar reports a rate-limit, and cleared after the weekly reset.
    [MaxLength(16)] public string? WritingAiProviderMode { get; set; }
    public double? WritingAiWarnPct { get; set; }
    public double? WritingAiFailoverPct { get; set; }
    public DateTimeOffset? WritingAiClaudeQuotaExceededUntil { get; set; }

    // ── Platform (public host URLs — Wave 2) ───────────────────────
    [MaxLength(1024)] public string? PublicApiBaseUrl { get; set; }
    [MaxLength(1024)] public string? PublicWebBaseUrl { get; set; }
    [MaxLength(256)] public string? FallbackEmailDomain { get; set; }

    // ── Messaging (Twilio SMS / WhatsApp Business Cloud — Wave 3) ───
    // Billing notification channels. AuthToken / AccessToken are SECRETS
    // (encrypted at rest). AccountSid is a public identifier (not encrypted).
    public bool? TwilioEnabled { get; set; }
    [MaxLength(512)] public string? TwilioApiBaseUrl { get; set; }
    [MaxLength(256)] public string? TwilioAccountSid { get; set; }
    public string? TwilioAuthTokenEncrypted { get; set; }
    [MaxLength(32)] public string? TwilioFromNumber { get; set; }
    [MaxLength(256)] public string? TwilioMessagingServiceSid { get; set; }
    public bool? WhatsAppEnabled { get; set; }
    [MaxLength(512)] public string? WhatsAppApiBaseUrl { get; set; }
    public string? WhatsAppAccessTokenEncrypted { get; set; }
    [MaxLength(256)] public string? WhatsAppPhoneNumberId { get; set; }
    [MaxLength(256)] public string? WhatsAppFallbackTemplateName { get; set; }

    // ── FX / Currency (Wave 4) ─────────────────────────────────────
    // FxOptions (Fx:*). ApiKey is the only secret. BaseCurrency/ApiBaseUrl/
    // DynamicPricingEnabled are plain.
    [MaxLength(3)] public string? FxBaseCurrency { get; set; }
    public string? FxApiKeyEncrypted { get; set; }
    [MaxLength(512)] public string? FxApiBaseUrl { get; set; }
    public bool? FxDynamicPricingEnabled { get; set; }

    // ── Billing Core (non-gateway — Wave 4) ────────────────────────
    // Extends the existing Stripe/PayPal/Checkout/Paymob/PayTabs gateway fields
    // above with the core billing knobs. Billing:AllowSandboxFallbacks stays
    // env-only (prod guard) and is intentionally NOT a column.
    [MaxLength(1024)] public string? BillingCheckoutBaseUrl { get; set; }
    public int? BillingWebhookMaxAgeSeconds { get; set; }
    public int? BillingWebhookMaxAttempts { get; set; }
    [MaxLength(10)] public string? BillingDefaultCurrency { get; set; }
    [MaxLength(64)] public string? BillingDefaultRegion { get; set; }
    [MaxLength(10)] public string? WalletCurrency { get; set; }
    /// <summary>JSON array of wallet tier objects [{Amount,Credits,Bonus,Label,IsPopular}, ...].</summary>
    public string? WalletTopUpTiersJson { get; set; }
    public bool? PayPalUseSandbox { get; set; }
    [MaxLength(512)] public string? PayPalApiBaseUrl { get; set; }

    // ── Storage (S3 / object store — Wave 4) ───────────────────────
    // StorageOptions (Storage:*) + ContentUpload limits. AccessKeyId and
    // SecretAccessKey are SECRETS. Filesystem paths (LocalRootPath/*Subpath)
    // stay env-only (security boundary) and are intentionally NOT columns.
    [MaxLength(32)] public string? StorageProvider { get; set; }
    [MaxLength(256)] public string? StorageBucketName { get; set; }
    [MaxLength(512)] public string? StorageEndpointUrl { get; set; }
    public string? StorageAccessKeyIdEncrypted { get; set; }
    public string? StorageSecretAccessKeyEncrypted { get; set; }
    [MaxLength(64)] public string? StorageAwsRegion { get; set; }
    public int? StorageSignedReadTtlSeconds { get; set; }
    public long? StorageContentUploadMaxAudioBytes { get; set; }
    public long? StorageContentUploadMaxPdfBytes { get; set; }
    public long? StorageContentUploadMaxImageBytes { get; set; }
    public long? StorageContentUploadMaxZipBytes { get; set; }
    public int? StorageContentUploadMaxZipEntries { get; set; }
    public long? StorageContentUploadMaxZipEntryBytes { get; set; }
    public long? StorageContentUploadMaxZipUncompressedBytes { get; set; }
    public double? StorageContentUploadMaxZipCompressionRatio { get; set; }
    public long? StorageContentUploadChunkSizeBytes { get; set; }
    public int? StorageContentUploadStagingTtlHours { get; set; }

    // ── PDF Extraction & Pronunciation (Wave 4) ────────────────────
    // PdfExtractionOptions (PdfExtraction:*) — Azure key is the only secret.
    // PronunciationOptions (Pronunciation:*) — NON-credential knobs only;
    // the Azure/Whisper/Gemini API keys are registry-backed (AiProviderRegistry
    // via IPronunciationCredentialResolver) and are intentionally NOT columns.
    [MaxLength(32)] public string? PdfExtractionProvider { get; set; }
    [MaxLength(512)] public string? PdfExtractionAzureEndpoint { get; set; }
    public string? PdfExtractionAzureApiKeyEncrypted { get; set; }
    public int? PdfExtractionMinTextLengthForSuccess { get; set; }
    [MaxLength(32)] public string? PronunciationProvider { get; set; }
    [MaxLength(64)] public string? PronunciationAzureSpeechRegion { get; set; }
    [MaxLength(16)] public string? PronunciationAzureLocale { get; set; }
    [MaxLength(512)] public string? PronunciationWhisperBaseUrl { get; set; }
    [MaxLength(64)] public string? PronunciationWhisperModel { get; set; }
    [MaxLength(512)] public string? PronunciationGeminiBaseUrl { get; set; }
    [MaxLength(64)] public string? PronunciationGeminiModel { get; set; }
    public long? PronunciationMaxAudioBytes { get; set; }
    public int? PronunciationAudioRetentionDays { get; set; }
    public int? PronunciationFreeTierWeeklyAttemptLimit { get; set; }
    public int? PronunciationFreeTierWindowDays { get; set; }

    // ── Auth — External providers (LinkedIn) + per-provider toggles (Wave 4) ─
    // Extends the existing OAuth group. LinkedIn ClientId + ClientSecret are
    // SECRETS (encrypted). Google/Facebook ClientId/Secret already exist above;
    // these are just the genuine LinkedIn gap + per-provider Enabled toggles.
    // Signing keys / Issuer / Audience / Authority stay env-only (trust anchors).
    public string? LinkedInClientIdEncrypted { get; set; }
    public string? LinkedInClientSecretEncrypted { get; set; }
    public bool? LinkedInEnabled { get; set; }
    public bool? GoogleAuthEnabled { get; set; }
    public bool? FacebookAuthEnabled { get; set; }

    // ── Auth tokens (safe AuthTokenOptions subset — Wave 4) ────────
    // Lifetimes stored as whole seconds; AuthenticatorIssuer is the label shown
    // in authenticator apps. Signing keys / Issuer / Audience stay env-only.
    public int? AuthTokenAccessTokenLifetimeSeconds { get; set; }
    public int? AuthTokenRefreshTokenLifetimeSeconds { get; set; }
    public int? AuthTokenOtpLifetimeSeconds { get; set; }
    [MaxLength(512)] public string? AuthTokenAuthenticatorIssuer { get; set; }

    // ── Web push enablement (Wave 4) ───────────────────────────────
    // Extends the existing Push group. VAPID keys are already in Push above; this
    // is just the WebPush:Enabled master toggle.
    public bool? WebPushEnabled { get; set; }

    // Catalog storefront presentation document (admin CMS). JSON holding the
    // storefront config + per-plan/per-add-on overlay keyed by product code.
    // Null = client uses built-in defaults (zero behaviour change until set).
    public string? CatalogPresentationJson { get; set; }

    // ── Bunny Stream (Video Library CDN) ───────────────────────────
    // Video hosting + HLS delivery for the Video Library. ApiKey (Bunny
    // Stream library API key), TokenAuthKey (CDN token-auth signing key) and
    // WebhookSecret are SECRETS (encrypted at rest). LibraryId / CdnHostname /
    // CollectionId are public identifiers. Enabled=null falls back to env.
    [MaxLength(32)] public string? BunnyStreamLibraryId { get; set; }
    public string? BunnyStreamApiKeyEncrypted { get; set; }
    [MaxLength(256)] public string? BunnyStreamCdnHostname { get; set; }
    public string? BunnyStreamTokenAuthKeyEncrypted { get; set; }
    public string? BunnyStreamWebhookSecretEncrypted { get; set; }
    [MaxLength(64)] public string? BunnyStreamCollectionId { get; set; }
    public int? BunnyStreamPlaybackTokenTtlSeconds { get; set; }
    public bool? BunnyStreamEnabled { get; set; }

    // ── Video Library playback attestation keys ────────────────────
    // Encrypted JSON map of "{platform}:{keyId}" → lowercase-hex HMAC secret,
    // e.g. {"tauri:v1":"<hex>","capacitor-android:v1":"<hex>","capacitor-ios:v1":"<hex>"}.
    // Playback sessions are issued ONLY to clients that can produce a valid
    // HMAC over the attestation challenge with one of these secrets.
    public string? VideoAttestationKeysEncrypted { get; set; }

    /// <summary>Security spec §2: when true, a capture/screenshot protection
    /// event with a valid session id immediately revokes that playback
    /// session. Null defaults to true (block-on-detection).</summary>
    public bool? VideoProtectionRevokeOnCaptureDetected { get; set; }

    /// <summary>Security spec §3 (mobile hardening): reject a new playback
    /// session when the client reports rooted/jailbroken integrity signals.
    /// Null defaults to true (owner directive — block immediately).</summary>
    public bool? VideoProtectionBlockRootedDevices { get; set; }

    /// <summary>Same as <see cref="VideoProtectionBlockRootedDevices"/> but
    /// for emulator signals. Null defaults to true.</summary>
    public bool? VideoProtectionBlockEmulators { get; set; }

    /// <summary>Security spec §3.1: single active session enforcement.
    /// Null defaults to true (owner directive — enforce immediately).</summary>
    public bool? SecuritySingleActiveSessionEnabled { get; set; }

    /// <summary>Security spec §3.3 sign-in risk mode: "off" | "log_only" |
    /// "enforce". Null defaults to "log_only".</summary>
    [MaxLength(16)]
    public string? SecurityRiskMode { get; set; }

    /// <summary>Security spec §3.2: require email-OTP verification of a new
    /// device before it can complete sign-in. Null defaults to FALSE. The
    /// frontend challenge UI (app/(auth)/device/verify) has shipped, but this
    /// stays off until a real end-to-end OTP round-trip has been observed
    /// against a non-stale backend — flip only after that verification.</summary>
    public bool? SecurityTrustedDeviceRequired { get; set; }

    /// <summary>Rolling window (days) for the device-change cooldown count.
    /// Null defaults to 7.</summary>
    public int? SecurityDeviceChangeWindowDays { get; set; }

    /// <summary>Max device changes allowed within the window before further
    /// changes are blocked. Null defaults to 3.</summary>
    public int? SecurityDeviceChangeMaxPerWindow { get; set; }

    /// <summary>Security spec §4.2: idle sessions (no refresh-token activity
    /// for this many days) are revoked by AuthDataRetentionWorker. Null
    /// defaults to 30.</summary>
    public int? SecurityInactiveSessionTimeoutDays { get; set; }

    /// <summary>Security spec §4.2 hard gate: when true, learner API access
    /// requires a verified email — unverified learners get
    /// 403 email_verification_required and the app routes them to the verify
    /// screen. Null defaults to FALSE (banner-only) so the owner can flip it
    /// once the banner has drained the unverified backlog.</summary>
    public bool? SecurityRequireVerifiedEmailForLearners { get; set; }

    /// <summary>Security spec §3.3: comma-separated ISO 3166-1 alpha-2 codes
    /// (e.g. "EG,SA,AE") a sign-in country must be in. Empty/null = no
    /// restriction. Only consulted when the mode below is not "off".</summary>
    [MaxLength(512)]
    public string? SecurityCountryAllowList { get; set; }

    /// <summary>"off" | "step_up" | "block" — what happens to a sign-in from
    /// outside the allow-list (step_up = email-OTP challenge, block = 403).
    /// Null defaults to "off". Sign-ins with no CF-IPCountry always pass.</summary>
    [MaxLength(16)]
    public string? SecurityCountryAllowListMode { get; set; }

    /// <summary>Spec §3.2/§3.3 safety valve: comma-separated, normalized
    /// (upper-invariant) emails fully exempt from the trusted-device OTP
    /// challenge AND the risk-based step-up — owner/staff accounts that must
    /// never be blocked by a flaky IP-derived country signal or the
    /// device-churn heuristic. Null/empty = no exemptions.</summary>
    [MaxLength(2000)]
    public string? SecurityDeviceVerificationExemptEmails { get; set; }

    /// <summary>External VPN/proxy/Tor/datacenter intelligence provider:
    /// "off" or "ipinfo". Null falls back to configuration.</summary>
    [MaxLength(32)]
    public string? SecurityIpIntelligenceProvider { get; set; }

    /// <summary>Encrypted IPinfo Core/Plus/Max API token. The free Lite tier
    /// does not include the privacy/network flags used by the risk engine.</summary>
    public string? SecurityIpinfoTokenEncrypted { get; set; }

    /// <summary>Encrypted ProxyCheck.io API key (owner brief 10 Dec 2026: VPN/proxy/Tor check for the one-time Free Trial; free tier).</summary>
    public string? SecurityProxycheckApiKeyEncrypted { get; set; }

    /// <summary>Public Cloudflare Turnstile site key (shown in the browser). Null falls back to the tunable default.</summary>
    [MaxLength(128)]
    public string? SecurityTurnstileSiteKey { get; set; }

    /// <summary>Encrypted Cloudflare Turnstile secret key. Server-only; never returned to a client.</summary>
    public string? SecurityTurnstileSecretKeyEncrypted { get; set; }

    // ── Support (WhatsApp proof channel) ───────────────────────────
    // Public support number offered next to every package ("send your proof on
    // WhatsApp"). Not a secret — it is printed in the learner UI. Null falls back
    // to the PLATFORM_WHATSAPP constant in lib/billing/whatsapp.ts.
    [MaxLength(32)] public string? SupportWhatsAppNumber { get; set; }
    /// <summary>Message template pre-filled in the WhatsApp deep link. Supports the
    /// placeholders the proof button substitutes (name / course / reference).</summary>
    [MaxLength(1000)] public string? SupportWhatsAppProofTemplate { get; set; }

    // ── Firebase OTP (SMS transport only; not the login authority) ─
    public bool? FirebaseOtpEnabled { get; set; }
    public bool? FirebaseOtpSmsEnabled { get; set; }
    public bool? FirebaseOtpEmailLinksEnabled { get; set; }
    public bool? FirebaseOtpFallbackToBrevo { get; set; }
    [MaxLength(128)] public string? FirebaseOtpProjectId { get; set; }
    [MaxLength(256)] public string? FirebaseOtpAuthDomain { get; set; }
    public string? FirebaseOtpWebApiKeyEncrypted { get; set; }

    // ── Audit ──────────────────────────────────────────────────────
    [MaxLength(64)]
    public string? UpdatedByUserId { get; set; }

    [MaxLength(128)]
    public string? UpdatedByUserName { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
