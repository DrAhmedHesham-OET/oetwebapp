import type { EmailSettings, BillingSettings, SentrySettings, BackupSettings, OAuthSettings, PushSettings, UploadScannerSettings, SecuritySettings, VideoProtectionSettings, ZoomSettings, SpeakingWhisperSettings, SpeakingLiveKitSettings, SpeakingStorageSettings, SpeakingComplianceSettingsData, SpeakingFeaturesSettings, CheckoutComSettings, BunnyStreamSettings, PaymobSettings, EasyKashSettings, PayTabsSettings, SoketiSettings, DataRetentionSettings, ExpertAutoAssignmentSettings, PasswordPolicySettings, AiAssistantSettings, AiGatewaySettings, WritingSettings, PlatformSettings, MessagingSettings, FxSettings, BillingCoreSettings, StorageSettings, PdfExtractionSettings, PronunciationSettings, AuthTokensSettings, WebPushSettings, SupportSettings, FirebaseOtpSettings, PlacementSettings, RuntimeSettingsResponse, RuntimeSettingsIntegrationTestResponse } from './runtime-settings-types';

export type SectionId = 'email' | 'billing' | 'paypal' | 'sentry' | 'backup' | 'oauth' | 'push' | 'uploadScanner' | 'zoom' | 'speakingWhisper' | 'speakingLiveKit' | 'speakingStorage' | 'speakingCompliance' | 'speakingFeatures' | 'checkoutCom' | 'bunnyStream' | 'paymob' | 'payTabs' | 'easyKash' | 'soketi' | 'dataRetention' | 'expertAutoAssignment' | 'passwordPolicy' | 'aiAssistant' | 'aiGateway' | 'writing' | 'platform' | 'messaging' | 'fx' | 'billingCore' | 'storage' | 'pdfExtraction' | 'pronunciation' | 'authTokens' | 'webPush' | 'support' | 'firebaseOtp' | 'security' | 'videoProtection' | 'placement';

// The object-valued payload keys (every UI section maps to one of these; the "paypal"
// UI section writes into "billing"). Excludes the scalar audit fields so updateField can
// safely spread the prior section object.
export type DataSectionId = Exclude<keyof RuntimeSettingsResponse, 'updatedBy' | 'updatedByUserId' | 'updatedAt'>;

export type ToastState = { variant: 'success' | 'error'; message: string } | null;
export type TestStatusState = Partial<Record<SectionId, RuntimeSettingsIntegrationTestResponse>>;

/* ───────────────────────── Field metadata ───────────────────────── */

export interface FieldDef<TSection> {
  key: keyof TSection & string;
  label: string;
  /** One short clause shown under the field (format, default, range). */
  hint?: string;
  /** A rule or warning, shown behind the small "i" beside the label. */
  tip?: string;
  secret?: boolean;
  type?: 'text' | 'number' | 'url' | 'checkbox' | 'select' | 'textarea';
  /** Options for a 'select' field. */
  options?: { value: string; label: string }[];
  placeholder?: string;
  /** Shown for reference only: the value comes from server configuration or AI Providers and is not changed here. */
  readOnly?: boolean;
}

export const EMAIL_FIELDS: FieldDef<EmailSettings>[] = [
  { key: 'brevoApiKey', label: 'Brevo API Key', secret: true },
  { key: 'brevoEmailVerificationTemplateId', label: 'Verification Template ID' },
  { key: 'brevoPasswordResetTemplateId', label: 'Password Reset Template ID' },
  { key: 'smtpHost', label: 'SMTP Host' },
  { key: 'smtpPort', label: 'SMTP Port', type: 'number', hint: 'Usually 587 (STARTTLS) or 465 (TLS).' },
  { key: 'smtpUsername', label: 'SMTP Username' },
  { key: 'smtpPassword', label: 'SMTP Password', secret: true },
  { key: 'smtpFromAddress', label: 'Fallback From Address', hint: 'Used when a lane address is empty.' },
  { key: 'smtpFromName', label: 'Fallback From Name' },
  { key: 'authFromAddress', label: 'Auth From Address', hint: 'OTP, verification and security mail. Default auth@oetwithdrhesham.co.uk.' },
  { key: 'authFromName', label: 'Auth From Name' },
  { key: 'marketingFromAddress', label: 'Marketing From Address', hint: 'Promotions and digests. Default updates@oetwithdrhesham.co.uk.' },
  { key: 'marketingFromName', label: 'Marketing From Name' },
  { key: 'productFromAddress', label: 'Product From Address', hint: 'Product notifications. Default no-reply@oetwithdrhesham.co.uk.' },
  { key: 'productFromName', label: 'Product From Name' },
  { key: 'supportFromAddress', label: 'Support From Address', hint: 'Ops and admin alerts. Default support@oetwithdrhesham.co.uk.' },
  { key: 'supportFromName', label: 'Support From Name' },
  { key: 'brevoEnabled', label: 'Brevo Enabled', type: 'checkbox' },
  { key: 'smtpEnabled', label: 'SMTP Enabled', type: 'checkbox' },
  { key: 'smtpEnableSsl', label: 'SMTP Enable SSL', type: 'checkbox', hint: 'Recommended.' },
  { key: 'brevoWelcomeTemplateId', label: 'Welcome Template ID', type: 'number' },
  { key: 'brevoPasswordChangedTemplateId', label: 'Password Changed Template ID', type: 'number' },
  { key: 'brevoMfaEnabledTemplateId', label: 'MFA Enabled Template ID', type: 'number' },
  { key: 'brevoAdminInviteTemplateId', label: 'Admin Invite Template ID', type: 'number' },
  { key: 'brevoSecurityAlertTemplateId', label: 'Security Alert Template ID', type: 'number' },
  { key: 'brevoReviewCompletedTemplateId', label: 'Review Completed Template ID', type: 'number' },
  { key: 'brevoWebhookSecret', label: 'Brevo Webhook Secret', secret: true, hint: 'Reserved for future use.' },
];

export const BILLING_FIELDS: FieldDef<BillingSettings>[] = [
  { key: 'stripeSecretKey', label: 'Stripe Secret Key', secret: true, hint: 'Starts with sk_live_ or sk_test_.' },
  { key: 'stripePublishableKey', label: 'Stripe Publishable Key', hint: 'Starts with pk_.' },
  { key: 'stripeWebhookSecret', label: 'Stripe Webhook Signing Secret', secret: true, hint: 'Starts with whsec_.' },
  { key: 'stripeSuccessUrl', label: 'Checkout Success URL', type: 'url' },
  { key: 'stripeCancelUrl', label: 'Checkout Cancel URL', type: 'url' },
  { key: 'publicAppBaseUrl', label: 'Public App Base URL', type: 'url', hint: 'e.g. https://app.oetwithdrhesham.co.uk. Blank uses the server APP_URL.' },
];

export const PAYPAL_FIELDS: FieldDef<BillingSettings>[] = [
  { key: 'paypalClientId', label: 'PayPal Client ID', hint: 'Public: also used by the browser SDK.' },
  { key: 'paypalClientSecret', label: 'PayPal Client Secret', secret: true, hint: 'Server-side only.' },
  { key: 'paypalWebhookId', label: 'PayPal Webhook ID', secret: true, hint: 'Verifies PayPal webhook signatures.' },
  { key: 'paypalAdvancedCardsEnabled', label: 'Embedded card fields (Advanced Cards)', type: 'checkbox', tip: 'Shows on-page card fields. Needs PayPal "Advanced Credit and Debit Card Payments" eligibility. Turn off to show PayPal, Venmo and Pay Later buttons only. Default on.' },
  { key: 'paypalSuccessUrl', label: 'PayPal Success URL', type: 'url', hint: 'Return URL for the redirect flow.' },
  { key: 'paypalCancelUrl', label: 'PayPal Cancel URL', type: 'url' },
];

export const SENTRY_FIELDS: FieldDef<SentrySettings>[] = [
  { key: 'dsn', label: 'Sentry DSN' },
  { key: 'environment', label: 'Sentry Environment', hint: 'e.g. production or staging.' },
  { key: 'sampleRate', label: 'Sentry Sample Rate', type: 'number', hint: '0 to 1 (0.1 = 10%).' },
];

export const BACKUP_FIELDS: FieldDef<BackupSettings>[] = [
  { key: 's3Url', label: 'Backup S3 URL', type: 'url', hint: 's3://bucket/prefix or an https endpoint.' },
  { key: 'awsAccessKeyId', label: 'AWS Access Key ID' },
  { key: 'awsSecretAccessKey', label: 'AWS Secret Access Key', secret: true },
  { key: 'gpgPassphrase', label: 'GPG Passphrase', secret: true, hint: 'Encrypts backup archives.' },
  { key: 'alertWebhook', label: 'Backup Alert Webhook', type: 'url', hint: 'POSTed when a backup fails.' },
];

export const OAUTH_FIELDS: FieldDef<OAuthSettings>[] = [
  { key: 'googleClientId', label: 'Google Client ID' },
  { key: 'googleClientSecret', label: 'Google Client Secret', secret: true },
  { key: 'googleAuthEnabled', label: 'Enable Google Sign-In', type: 'checkbox' },
  { key: 'facebookAppId', label: 'Facebook App ID' },
  { key: 'facebookAppSecret', label: 'Facebook App Secret', secret: true },
  { key: 'facebookAuthEnabled', label: 'Enable Facebook Sign-In', type: 'checkbox' },
  { key: 'linkedInClientId', label: 'LinkedIn Client ID', secret: true },
  { key: 'linkedInClientSecret', label: 'LinkedIn Client Secret', secret: true },
  { key: 'linkedInEnabled', label: 'Enable LinkedIn Sign-In', type: 'checkbox' },
];

export const PUSH_FIELDS: FieldDef<PushSettings>[] = [
  { key: 'vapidSubject', label: 'Browser Push VAPID Subject', hint: 'Contact URI, e.g. mailto:support@example.com.' },
  { key: 'vapidPublicKey', label: 'Browser Push VAPID Public Key' },
  { key: 'vapidPrivateKey', label: 'Browser Push VAPID Private Key', secret: true },
  { key: 'apnsKeyId', label: 'APNs Key ID' },
  { key: 'apnsTeamId', label: 'APNs Team ID' },
  { key: 'apnsBundleId', label: 'APNs Bundle ID' },
  { key: 'apnsAuthKey', label: 'APNs Auth Key (.p8)', secret: true },
  { key: 'fcmServiceAccountJson', label: 'FCM Service Account JSON', secret: true, tip: 'Full JSON key from Firebase Console > Project settings > Service accounts > Generate new private key. The legacy FCM server-key API is retired, so sending needs this.' },
  { key: 'fcmProjectId', label: 'FCM Project ID' },
];

export const UPLOAD_SCANNER_FIELDS: FieldDef<UploadScannerSettings>[] = [
  { key: 'provider', label: 'Scanner Provider', tip: 'Use "clamav" in production. "noop" is for development only.' },
  { key: 'host', label: 'ClamAV Host', hint: 'e.g. clamav or 127.0.0.1.' },
  { key: 'port', label: 'ClamAV Port', type: 'number', hint: 'Default 3310.' },
  { key: 'timeoutSeconds', label: 'Scan Timeout (seconds)', type: 'number', hint: 'Range 1-120.' },
  { key: 'failClosedOnError', label: 'Fail closed on scanner errors', type: 'checkbox', hint: 'Reject uploads when ClamAV is down or times out.' },
];

export const SECURITY_FIELDS: FieldDef<SecuritySettings>[] = [
  { key: 'singleActiveSessionEnabled', label: 'Enforce single active session', type: 'checkbox', hint: 'A new sign-in revokes the account’s other sessions.' },
  {
    key: 'riskMode',
    label: 'Sign-in Risk Mode',
    type: 'select',
    options: [
      { value: 'off', label: 'Off — no risk evaluation' },
      { value: 'log_only', label: 'Log only — record risk signals, never block' },
      { value: 'enforce', label: 'Enforce — step-up/block on risk signals' },
    ],
    hint: 'Review a week of log_only data before enforcing.',
  },
  { key: 'trustedDeviceRequired', label: 'Require device verification', type: 'checkbox', tip: 'A sign-in from an unrecognized device needs an email-OTP challenge. Do not enable until the device-verification sign-in screen (app/(auth)/device/verify) has been verified end to end.' },
  { key: 'deviceChangeWindowDays', label: 'Device Change Window (days)', type: 'number', hint: 'Rolling window, 1-365.' },
  { key: 'deviceChangeMaxPerWindow', label: 'Max Device Changes per Window', type: 'number', hint: 'Allowed before changes are blocked, 1-100.' },
  { key: 'inactiveSessionTimeoutDays', label: 'Inactive Session Timeout (days)', type: 'number', hint: 'Idle sessions are revoked, 1-365.' },
  { key: 'requireVerifiedEmailForLearners', label: 'Require verified email for learners', type: 'checkbox', tip: 'When on, unverified learners get 403 email_verification_required on every learner endpoint and are sent to the verify screen. Leave off until the banner has cleared the unverified backlog.' },
  { key: 'countryAllowList', label: 'Country Allow-List', type: 'text', placeholder: 'e.g. EG,SA,AE', hint: 'Comma-separated ISO codes. Empty = no restriction. Unknown country passes.' },
  {
    key: 'countryAllowListMode',
    label: 'Country Allow-List Mode',
    type: 'select',
    options: [
      { value: 'off', label: 'Off — list is ignored' },
      { value: 'step_up', label: 'Step up — email-OTP challenge outside the list' },
      { value: 'block', label: 'Block — reject sign-ins outside the list' },
    ],
    hint: 'Action for sign-ins from outside the list.',
  },
  {
    key: 'ipIntelligenceProvider',
    label: 'IP Intelligence Provider',
    type: 'select',
    options: [
      { value: 'off', label: 'Off — account-history risk signals only' },
      { value: 'proxycheck', label: 'ProxyCheck.io — VPN, proxy and Tor detection (free tier, used by the free trial)' },
      { value: 'ipinfo', label: 'IPinfo — VPN, proxy, Tor and hosting detection (paid)' },
    ],
    tip: 'Sign-in risk keeps failing open when the provider errors. The one-time free trial fails closed: when the check cannot run, a free claim or start is held back and credits are untouched.',
  },
  {
    key: 'proxycheckApiKey',
    label: 'ProxyCheck.io API Key',
    secret: true,
    hint: 'Server-side only; saved encrypted and never shown again. Free tier is about 1,000 lookups a day.',
  },
  {
    key: 'turnstileSiteKey',
    label: 'Cloudflare Turnstile Site Key',
    hint: 'Public key shown to the browser (Managed widget for oetwithdrhesham.co.uk and app.oetwithdrhesham.co.uk).',
  },
  {
    key: 'turnstileSecretKey',
    label: 'Cloudflare Turnstile Secret Key',
    secret: true,
    hint: 'Server-side only; saved encrypted. Sign-up, sign-in and the free-trial claim are verified on the server once both Turnstile keys are saved.',
  },
  {
    key: 'ipinfoToken',
    label: 'IPinfo API Token',
    secret: true,
    hint: 'Core, Plus or Max token; the free Lite tier lacks privacy flags.',
  },
];

export const VIDEO_PROTECTION_FIELDS: FieldDef<VideoProtectionSettings>[] = [
  { key: 'revokeOnCaptureDetected', label: 'Revoke playback on capture detected', type: 'checkbox', hint: 'Ends playback when the client reports screen capture.' },
  { key: 'blockRootedDevices', label: 'Block rooted/jailbroken devices', type: 'checkbox', tip: 'Rejects a new playback session when the client reports root or jailbreak signals. A client that sends no signal (old shell, desktop) always passes.' },
  { key: 'blockEmulators', label: 'Block emulators', type: 'checkbox', hint: 'Same rule, for emulator signals.' },
];

export const ZOOM_FIELDS: FieldDef<ZoomSettings>[] = [
  { key: 'enabled', label: 'Enable Zoom live classes', type: 'checkbox' },
  { key: 'accountId', label: 'Account ID' },
  { key: 'clientId', label: 'Client ID' },
  { key: 'clientSecret', label: 'Client Secret', secret: true },
  { key: 'apiBaseUrl', label: 'API Base URL', type: 'url', hint: 'Default https://api.zoom.us/v2.' },
  { key: 'tokenUrl', label: 'Token URL', type: 'url', hint: 'Default https://zoom.us/oauth/token.' },
  { key: 'hostUserId', label: 'Host User ID', hint: 'User ID or email that hosts meetings.' },
  { key: 'meetingSdkKey', label: 'Meeting SDK Key' },
  { key: 'meetingSdkSecret', label: 'Meeting SDK Secret', secret: true },
  { key: 'webhookSecretToken', label: 'Webhook Secret Token', secret: true },
  { key: 'webhookRetryToleranceSeconds', label: 'Webhook Tolerance (seconds)', type: 'number', hint: 'Range 60-3600.' },
  { key: 'allowSandboxFallback', label: 'Allow sandbox fallback', type: 'checkbox', hint: 'Development only.' },
];

// Read-only stored fallback: the whisper-asr row on AI Providers is where Whisper is configured now.
export const SPEAKING_WHISPER_FIELDS: FieldDef<SpeakingWhisperSettings>[] = [
  { key: 'apiKey', label: 'OpenAI Whisper API Key', secret: true, hint: 'Stored fallback key. Replace it on the whisper-asr row of AI Providers.' },
  { key: 'baseUrl', label: 'Whisper API Base URL', type: 'url', readOnly: true, hint: 'Stored fallback. Default: https://api.openai.com/v1.' },
  { key: 'model', label: 'Whisper Model', readOnly: true, hint: 'Stored fallback. Default: whisper-1.' },
];

export const SPEAKING_LIVEKIT_FIELDS: FieldDef<SpeakingLiveKitSettings>[] = [
  { key: 'provider', label: 'LiveKit Provider', hint: '"livekit_cloud" to enable, "disabled" to stub out.' },
  { key: 'apiKey', label: 'LiveKit API Key', secret: true },
  { key: 'apiSecret', label: 'LiveKit API Secret', secret: true },
  { key: 'wssUrl', label: 'LiveKit WebSocket URL', type: 'url', hint: 'e.g. wss://your-project.livekit.cloud' },
  { key: 'webhookSigningSecret', label: 'Webhook Signing Secret', secret: true },
  { key: 'egressBucket', label: 'Egress S3 Bucket' },
  { key: 'defaultMaxDurationSeconds', label: 'Max Session Duration (seconds)', type: 'number', hint: '60-7200 (default 1800).' },
  { key: 'egressEnabled', label: 'Enable Egress Recording', type: 'checkbox', hint: 'Completed sessions are recorded to S3.' },
];

export const SPEAKING_STORAGE_FIELDS: FieldDef<SpeakingStorageSettings>[] = [
  { key: 'awsAccessKeyId', label: 'AWS Access Key ID', hint: 'IAM user with S3 PutObject and GetObject.' },
  { key: 'awsSecretAccessKey', label: 'AWS Secret Access Key', secret: true },
  { key: 'region', label: 'AWS Region', hint: 'e.g. eu-west-2.' },
  { key: 'bucket', label: 'S3 Bucket Name' },
];

export const SPEAKING_COMPLIANCE_FIELDS: FieldDef<SpeakingComplianceSettingsData>[] = [
  { key: 'currentConsentVersion', label: 'Recording Consent Version', hint: 'e.g. recording.v1.' },
  { key: 'currentLiveVideoConsentVersion', label: 'Live Video Consent Version', hint: 'e.g. live_video_with_tutor.v1.' },
  { key: 'retentionDaysDefault', label: 'Default Retention (days)', type: 'number', hint: 'Default 90.' },
  { key: 'retentionDaysWhenTutorReviewed', label: 'Tutor-Reviewed Retention (days)', type: 'number', hint: 'Default 365.' },
  { key: 'auditLogRetentionDays', label: 'Audit Log Retention (days)', type: 'number', hint: 'Default 2555 (about 7 years).' },
];

export const SPEAKING_FEATURES_FIELDS: FieldDef<SpeakingFeaturesSettings>[] = [
  { key: 'speakingV2Enabled', label: 'Enable Speaking V2 Module', type: 'checkbox', hint: 'Gates the Speaking v2 rollout to learners.' },
];

// Free General English placement test. Beta only defaults to OFF at the server, so Enabled without Beta only opens
// the test to every learner.
export const PLACEMENT_FIELDS: FieldDef<PlacementSettings>[] = [
  { key: 'placementEnabled', label: 'Enable Placement test', type: 'checkbox', hint: 'Master switch for the free placement test.' },
  { key: 'betaOnly', label: 'Beta only', type: 'checkbox', hint: "Off = every learner can start the test once Enabled. Keep ON until the owner's real-device UAT passes." },
  { key: 'betaEmails', label: 'Beta emails', type: 'textarea', hint: 'Separate addresses with commas, semicolons or one per line. Only these accounts can start the test while Beta only is on. Blank clears the list.' },
  { key: 'retentionDays', label: 'Retention (days)', type: 'number', hint: 'Speaking recordings and abandoned attempts are removed after this many days. 7-730. Blank = the built-in 90.' },
  // The second rater (enabled, model, effort) is edited on Admin > Settings > All backend tunables > Placement
  // ("Second rater when the rater fails"), alongside the rater and listener models.
];

export const CHECKOUT_COM_FIELDS: FieldDef<CheckoutComSettings>[] = [
  { key: 'apiBaseUrl', label: 'API Base URL', type: 'url', hint: 'Default https://api.checkout.com (sandbox: api.sandbox.checkout.com).' },
  { key: 'secretKey', label: 'Secret Key', secret: true, hint: 'Starts with sk_.' },
  { key: 'publicKey', label: 'Public Key', hint: 'Starts with pk_.' },
  { key: 'processingChannelId', label: 'Processing Channel ID', hint: 'pc_… channel ID.' },
  { key: 'webhookSecret', label: 'Webhook Signing Secret', secret: true, hint: 'Verifies Cko-Signature headers.' },
  { key: 'successUrl', label: 'Success URL', type: 'url' },
  { key: 'cancelUrl', label: 'Cancel URL', type: 'url' },
];

export const BUNNY_STREAM_FIELDS: FieldDef<BunnyStreamSettings>[] = [
  { key: 'enabled', label: 'Enabled', type: 'checkbox', tip: 'Master switch. When off, the Video Library stays dormant: uploads and playback return 503 bunny_not_configured.' },
  { key: 'libraryId', label: 'Library ID', hint: 'Numeric ID (Bunny dashboard > Stream).' },
  { key: 'apiKey', label: 'API Key', secret: true, hint: 'Per-library key, used for uploads and metadata.' },
  { key: 'cdnHostname', label: 'CDN Hostname', hint: 'Pull-zone host, e.g. vz-xxxxxxxx-xxx.b-cdn.net.' },
  { key: 'tokenAuthKey', label: 'CDN Token-Auth Key', secret: true, tip: "Pull zone > Security > Token Authentication Key. Signs playback URLs, so the zone's token authentication must be ON." },
  { key: 'webhookSecret', label: 'Webhook Secret', secret: true, tip: 'Embedded in the Bunny webhook URL as ?secret=... Set the webhook to https://api.oetwithdrhesham.co.uk/v1/webhooks/bunny-stream?secret=<this>.' },
  { key: 'collectionId', label: 'Collection ID (optional)' },
  { key: 'playbackTokenTtlSeconds', label: 'Playback Token TTL (seconds)', type: 'number', hint: 'Range 300-86400 (default 14400).' },
  { key: 'videoAttestationKeysJson', label: 'App Attestation Keys (JSON)', secret: true, tip: 'JSON map of "platform:keyId" to hex secret, e.g. {"tauri:v1":"<hex>","capacitor-android:v1":"<hex>","capacitor-ios:v1":"<hex>"}. Must match the OET_DESKTOP/MOBILE_ATTEST_SECRET baked into the app builds. Leave blank to keep playback disabled.' },
];

export const PAYMOB_FIELDS: FieldDef<PaymobSettings>[] = [
  { key: 'apiBaseUrl', label: 'API Base URL', type: 'url', hint: 'Default https://accept.paymob.com.' },
  { key: 'apiKey', label: 'API Key', secret: true },
  { key: 'merchantId', label: 'Merchant ID' },
  { key: 'hmacSecret', label: 'HMAC Secret', secret: true, hint: 'Verifies the SHA-512 webhook signature.' },
  { key: 'integrationIdsJson', label: 'Integration IDs (JSON)', hint: 'Method to ID map, e.g. {"card":123,"fawry":456}.' },
  { key: 'iframeId', label: 'Iframe ID', type: 'number' },
  { key: 'successUrl', label: 'Success URL', type: 'url' },
  { key: 'cancelUrl', label: 'Cancel URL', type: 'url' },
];

export const EASYKASH_FIELDS: FieldDef<EasyKashSettings>[] = [
  { key: 'apiBaseUrl', label: 'API Base URL', type: 'url', hint: 'Default https://back.easykash.net.' },
  { key: 'apiKey', label: 'API Key', secret: true },
  { key: 'hmacSecret', label: 'HMAC Secret', secret: true, tip: 'Verifies the SHA-512 callback signature. EasyKash generates it after you save the Callback URL and payment methods in their dashboard.' },
  {
    key: 'currencyMode',
    label: 'Currency Mode',
    type: 'select',
    options: [
      { value: 'passthrough', label: 'Charge quote currency (e.g. GBP)' },
      { value: 'egp', label: 'Convert to EGP' },
    ],
    tip: 'Passthrough charges the displayed price as is. EGP converts at the live FX rate and unlocks Fawry, wallets and instalments on the EasyKash page.',
  },
  { key: 'paymentOptionsCsv', label: 'Payment Method IDs (CSV)', hint: 'e.g. "2,4,5" (2 card, 4 wallet, 5 Fawry). Empty = all enabled in the dashboard.' },
  { key: 'successUrl', label: 'Success URL', type: 'url', hint: 'Optional return URL override.' },
  { key: 'cancelUrl', label: 'Cancel URL', type: 'url' },
];

export const PAYTABS_FIELDS: FieldDef<PayTabsSettings>[] = [
  { key: 'apiBaseUrl', label: 'API Base URL', type: 'url', hint: 'Per region, e.g. https://secure.paytabs.com or https://secure-egypt.paytabs.com.' },
  { key: 'serverKey', label: 'Server Key', secret: true },
  { key: 'profileId', label: 'Profile ID', hint: 'Identifies account and region.' },
  { key: 'webhookSecret', label: 'Webhook Secret', secret: true, hint: 'Verifies the HMAC-SHA256 Signature header.' },
  { key: 'successUrl', label: 'Success URL', type: 'url' },
  { key: 'cancelUrl', label: 'Cancel URL', type: 'url' },
];

export const SOKETI_FIELDS: FieldDef<SoketiSettings>[] = [
  { key: 'enabled', label: 'Enable Soketi push', type: 'checkbox' },
  { key: 'host', label: 'Host', hint: 'e.g. soketi or 127.0.0.1.' },
  { key: 'port', label: 'Port', type: 'number', hint: 'Default 6001.' },
  { key: 'appId', label: 'App ID' },
  { key: 'appKey', label: 'App Key', tip: 'The browser client reads its key from NEXT_PUBLIC_* env. This setting affects server-side dispatch only.' },
  { key: 'appSecret', label: 'App Secret', secret: true, hint: 'Signs Pusher-protocol requests.' },
  { key: 'useTls', label: 'Use TLS (wss/https)', type: 'checkbox' },
];

export const DATA_RETENTION_FIELDS: FieldDef<DataRetentionSettings>[] = [
  { key: 'auditEventsDays', label: 'Audit Events (days)', type: 'number', hint: '0 disables the sweep. Default 730.' },
  { key: 'analyticsEventsDays', label: 'Analytics Events (days)', type: 'number', hint: '0 disables the sweep. Default 365.' },
  { key: 'paymentWebhookEventsDays', label: 'Payment Webhooks (days)', type: 'number', hint: 'Processed rows. Default 180.' },
  { key: 'paymentWebhookPiiNullOutAgeDays', label: 'Webhook PII Null-out (days)', type: 'number', hint: 'Payload bodies are nulled after this; metadata stays. Default 90.' },
  { key: 'notificationDeliveryAttemptsDays', label: 'Notification Attempts (days)', type: 'number', hint: 'Default 90.' },
  { key: 'securityEventsDays', label: 'Security Events (days)', type: 'number', hint: 'Default 180.' },
  { key: 'sweepIntervalHours', label: 'Sweep Interval (hours)', type: 'number', hint: 'Default 24.' },
  { key: 'batchSize', label: 'Batch Size (rows per sweep)', type: 'number', hint: 'Per table per sweep, avoids long locks. Default 5000.' },
];

export const EXPERT_AUTO_ASSIGNMENT_FIELDS: FieldDef<ExpertAutoAssignmentSettings>[] = [
  { key: 'enabled', label: 'Enable auto-assignment', type: 'checkbox', hint: 'Sends Writing reviews to the least-loaded eligible expert.' },
  { key: 'slaHoursStandard', label: 'Standard SLA (hours)', type: 'number', hint: 'Default 48.' },
  { key: 'slaHoursExpress', label: 'Express SLA (hours)', type: 'number', hint: 'Default 12.' },
  { key: 'maxActiveAssignmentsPerExpert', label: 'Max Active Assignments / Expert', type: 'number', hint: 'New work stops at this load. Default 8.' },
  { key: 'lookbackHoursForLoad', label: 'Load Lookback (hours)', type: 'number', hint: 'Default 24.' },
  { key: 'batchSize', label: 'Batch Size (per poll)', type: 'number', hint: 'Default 50.' },
  { key: 'pollingIntervalSeconds', label: 'Polling Interval (seconds)', type: 'number', hint: 'Default 30.' },
  { key: 'slaEscalationIntervalSeconds', label: 'SLA Escalation Interval (seconds)', type: 'number', hint: 'Default 60.' },
];

export const PASSWORD_POLICY_FIELDS: FieldDef<PasswordPolicySettings>[] = [
  { key: 'minimumLength', label: 'Minimum Length', type: 'number', hint: 'Default 10 (NIST suggests 8+).' },
  { key: 'requireMixedCase', label: 'Require mixed case', type: 'checkbox' },
  { key: 'requireDigit', label: 'Require a digit', type: 'checkbox' },
  { key: 'requireSymbol', label: 'Require a symbol', type: 'checkbox' },
  { key: 'breachCheckEnabled', label: 'Enable HIBP breach check', type: 'checkbox', tip: 'k-anonymity check against HaveIBeenPwned; the password never leaves the server. Disable for air-gapped deployments.' },
  { key: 'breachApiBaseUrl', label: 'Breach API Base URL', type: 'url', hint: 'Self-hosted mirror only. Default https://api.pwnedpasswords.com/.' },
  { key: 'breachApiTimeoutSeconds', label: 'Breach API Timeout (seconds)', type: 'number', hint: '1-60, default 3. Fails open.' },
];

export const AI_ASSISTANT_FIELDS: FieldDef<AiAssistantSettings>[] = [
  { key: 'requireApprovalAlways', label: 'Require approval for all writes', type: 'checkbox', hint: 'Every write needs explicit approval. Default on.' },
  { key: 'maxContextMessages', label: 'Max Context Messages', type: 'number', hint: 'Default 50.' },
  { key: 'backupRetentionDays', label: 'Backup Retention (days)', type: 'number', hint: 'Default 30.' },
  { key: 'maxWriteFileSizeBytes', label: 'Max Write File Size (bytes)', type: 'number', hint: 'Default 1048576 (1 MB).' },
  { key: 'commandTimeoutSeconds', label: 'Command Timeout (seconds)', type: 'number', hint: 'Default 300.' },
  { key: 'circuitBreakerMaxFailures', label: 'Circuit Breaker: Max Failures', type: 'number', hint: 'Consecutive failures before the assistant pauses requests. Default 5.' },
  { key: 'circuitBreakerMaxWrites', label: 'Circuit Breaker: Max Writes', type: 'number', hint: 'Writes in the window before requests pause. Default 10.' },
  { key: 'circuitBreakerWriteWindowSeconds', label: 'Circuit Breaker: Write Window (seconds)', type: 'number', hint: 'Window for the max-writes limit. Default 60.' },
  { key: 'embeddingModel', label: 'Embedding Model', type: 'text', hint: 'For codebase indexing. Default text-embedding-3-small.' },
  { key: 'maxChunkTokens', label: 'Max Chunk Tokens', type: 'number', hint: 'Tree-sitter chunk size. Default 512.' },
];

export const AI_GATEWAY_FIELDS: FieldDef<AiGatewaySettings>[] = [
  { key: 'aiProviderProviderId', label: 'AI Provider ID', type: 'text', hint: 'Stable code, e.g. anthropic. Env fallback AI:ProviderId.' },
  { key: 'aiProviderBaseUrl', label: 'AI Provider Base URL', type: 'url', hint: 'Env fallback AI:BaseUrl.', tip: 'Must be an OpenAI-compatible endpoint (e.g. https://inference.do-ai.run/v1). It is validated for safety before use.' },
  { key: 'aiProviderDefaultModel', label: 'Default Model', type: 'text', hint: 'Used when none is given, e.g. glm-5. Env fallback AI:DefaultModel.' },
  { key: 'aiProviderReasoningEffort', label: 'Reasoning Effort (o-series)', type: 'text', hint: 'low, medium or high; blank otherwise. Env fallback AI:ReasoningEffort.' },
  { key: 'aiProviderDefaultTemperature', label: 'Default Temperature', type: 'number', hint: '0.0-1.0, e.g. 0.2. Env fallback AI:DefaultTemperature.' },
  { key: 'aiToolMaxToolCallsPerCompletion', label: 'Max Tool Calls per Completion', type: 'number', hint: 'Loop breaker. Default 4 (env AiTool:MaxToolCallsPerCompletion).' },
  { key: 'aiToolFeatureGrantCacheSeconds', label: 'Feature Grant Cache TTL (seconds)', type: 'number', hint: 'Default 30 (env AiTool:FeatureGrantCacheSeconds).' },
  { key: 'aiToolAllowedExternalHostsCsv', label: 'Allowed External Hosts (CSV)', type: 'text', hint: 'Exact hostnames, no scheme or path. Default api.dictionaryapi.dev (env AiTool:AllowedExternalHosts).' },
  { key: 'aiToolExternalNetworkPerUserDailyCalls', label: 'External Network Daily Calls per User', type: 'number', hint: '0 disables. Default 200 (env AiTool:ExternalNetworkPerUserDailyCalls).', tip: 'Calls per user per day for ExternalNetwork tools. Admin-class features (admin and expert assistant, admin drafts) are exempt.' },
  { key: 'aiToolExternalNetworkTimeoutMilliseconds', label: 'External Network Timeout (ms)', type: 'number', hint: 'Default 4000 (env AiTool:ExternalNetworkTimeoutMilliseconds).' },
  { key: 'aiToolExternalNetworkMaxResponseBytes', label: 'External Network Max Response (bytes)', type: 'number', hint: 'Blocks unbounded downloads. Default 65536 (env AiTool:ExternalNetworkMaxResponseBytes).' },
  { key: 'claudeMaxFallbackEnabled', label: 'Claude Max retry when the Anthropic API fails', type: 'checkbox', hint: 'On (default): a failed paid Anthropic API call is repeated on the Claude Max accounts below, so a dead API key never fails a job.', tip: 'By default never used for Writing or Speaking tasks (see the exclusion list below): those keep their saved order on AI Pipelines. Only calls that did not pin a provider are retried, and never audio.' },
  { key: 'claudeMaxFallbackModel', label: 'Claude Max retry: model', type: 'text', hint: 'Default claude-sonnet-5-5. Blank = the default.' },
  { key: 'claudeMaxFallbackEffort', label: 'Claude Max retry: thinking effort', type: 'text', hint: 'low, medium, high, xhigh or max. Default xhigh (extra high). Blank = the default.' },
  { key: 'claudeMaxFallbackAccountsCsv', label: 'Claude Max retry: accounts (CSV)', type: 'text', hint: 'Provider codes tried in order. Default writing-claude-sub,writing-claude-sub-2. Inactive rows are skipped.' },
  { key: 'readingReasoningEnabled', label: 'Reading reasoning batch', type: 'checkbox', hint: 'On (default): the ai-worker keeps every Reading question\'s Source Evidence & Reasoning written and current.' },
  { key: 'readingReasoningProvidersCsv', label: 'Reading reasoning: accounts (CSV)', type: 'text', hint: 'Questions are spread over these provider codes. Default writing-claude-sub,writing-claude-sub-2 (the Claude Max pool).' },
  { key: 'readingReasoningModel', label: 'Reading reasoning: model', type: 'text', hint: 'Default claude-sonnet-5-5. Blank = the default.' },
  { key: 'readingReasoningEffort', label: 'Reading reasoning: thinking effort', type: 'text', hint: 'low, medium, high, xhigh or max. Default xhigh (extra high).' },
  { key: 'readingReasoningMaxParallel', label: 'Reading reasoning: parallel questions', type: 'number', hint: '1-16. Default 4.' },
  { key: 'readingReasoningMaxQuestionsPerPass', label: 'Reading reasoning: questions per pass', type: 'number', hint: '1-5000. Default 400.' },
  { key: 'readingReasoningBudgetMinutes', label: 'Reading reasoning: minutes per pass', type: 'number', hint: '1-240. Default 40.' },
  { key: 'claudeMaxFallbackMaxTokens', label: 'Claude Max retry: output token budget', type: 'number', hint: '1000-128000. Default 32000. Thinking tokens count against it.' },
  { key: 'claudeMaxFallbackExcludedFeaturesCsv', label: 'Claude Max retry: never retry features containing (CSV)', type: 'text', hint: 'Feature-code fragments the retry never serves. Default writing,speaking (those keep their saved flow). Blank = the default.' },
];

export const WRITING_FIELDS: FieldDef<WritingSettings>[] = [
  { key: 'cronsEnabled', label: 'Enable Writing Cron Jobs', type: 'checkbox', tip: 'Master switch. When off, all scheduled Writing tasks (coach queue, appeals, daily-plan regeneration, tutor-queue worker) stop. Use it to pause processing during deployments.' },
  { key: 'coachEnabled', label: 'Enable Writing Coach hints (V2)', type: 'checkbox', tip: 'Controls the V2 coach hints. The legacy coach-check screen has its own switch in Writing > AI Options. When off, V2 coach endpoints return no hints. Cost stays $0.' },
  { key: 'coachDailyCostCapPerLearnerUsd', label: 'Coach Daily Cost Cap (USD)', type: 'number', hint: 'Per-learner 24-hour spend, e.g. 0.5. 0 disables the cap.' },
  { key: 'coachMaxHintsPerSession', label: 'Coach Max Hints Per Session', type: 'number', hint: 'Per user and session, e.g. 80.' },
  { key: 'coachMinSecondsBetweenHints', label: 'Coach Min Seconds Between Hints', type: 'number', hint: 'Wait after the last hint, e.g. 30.' },
  { key: 'gcvApiKey', label: 'Google Cloud Vision API Key', secret: true, tip: 'OCR fallback when Tesseract confidence is below 95%. Leave blank to skip GCV and mark jobs manual_required.' },
  { key: 'ocrEnabled', label: 'Enable OCR Pipeline', type: 'checkbox', tip: 'Tesseract with Google Cloud Vision fallback. When off, enqueue returns manual_required without attempting extraction.' },
  { key: 'appealsEnabled', label: 'Enable Grade Appeals', type: 'checkbox', hint: 'When off, appeals already in review are unaffected.' },
  { key: 'tutorReviewQueueMaxDepth', label: 'Tutor Queue Max Depth', type: 'number', hint: 'Auto-assignment pauses above this many unassigned, e.g. 50.' },
  { key: 'tutorReviewMaxWaitHours', label: 'Tutor Queue Max Wait (hours)', type: 'number', hint: 'Unassigned longer than this pauses the queue and alerts, e.g. 36.' },
  { key: 'maxDailyPlanRegenerationsPerDay', label: 'Max Daily Plan Regens Per Learner', type: 'number', hint: 'Rolling 24 hours, e.g. 1.' },
  { key: 'gradeIdempotencyTtlHours', label: 'Grade Idempotency TTL (hours)', type: 'number', hint: 'De-duplicates concurrent grade requests, e.g. 24.' },
];

export const PLATFORM_FIELDS: FieldDef<PlatformSettings>[] = [
  { key: 'publicApiBaseUrl', label: 'Public API Base URL', type: 'url', hint: 'e.g. https://api.oetwithdrhesham.co.uk. Blank uses env Platform:PublicApiBaseUrl.' },
  { key: 'publicWebBaseUrl', label: 'Public Web Base URL', type: 'url', hint: 'e.g. https://app.oetwithdrhesham.co.uk.', tip: 'Used for external-auth redirects and cookie CSRF origin validation. Required in production when external auth is enabled.' },
  { key: 'fallbackEmailDomain', label: 'Fallback Email Domain', type: 'text', hint: 'For synthesized learner emails, without @. Default example.invalid.' },
];

export const MESSAGING_FIELDS: FieldDef<MessagingSettings>[] = [
  { key: 'twilioEnabled', label: 'Twilio SMS Enabled', type: 'checkbox', hint: 'Needs Account SID and Auth Token.' },
  { key: 'twilioApiBaseUrl', label: 'Twilio API Base URL', type: 'url', hint: 'Default https://api.twilio.com.' },
  { key: 'twilioAccountSid', label: 'Twilio Account SID', type: 'text' },
  { key: 'twilioAuthToken', label: 'Twilio Auth Token', secret: true },
  { key: 'twilioFromNumber', label: 'Twilio From Number', type: 'text', hint: 'E.164, e.g. +1234567890. Empty if using a Messaging Service SID.' },
  { key: 'twilioMessagingServiceSid', label: 'Twilio Messaging Service SID', type: 'text', hint: 'Optional. Takes precedence over From Number.' },
  { key: 'whatsAppEnabled', label: 'WhatsApp Business Cloud Enabled', type: 'checkbox', hint: 'Needs Access Token and Phone Number ID.' },
  { key: 'whatsAppApiBaseUrl', label: 'WhatsApp API Base URL', type: 'url', hint: 'Default https://graph.facebook.com/v20.0.' },
  { key: 'whatsAppAccessToken', label: 'WhatsApp Access Token', secret: true },
  { key: 'whatsAppPhoneNumberId', label: 'WhatsApp Phone Number ID', type: 'text' },
  { key: 'whatsAppFallbackTemplateName', label: 'WhatsApp Fallback Template Name', type: 'text', hint: 'Approved template for messages outside the 24-hour window. Empty disables it.' },
];

export const FX_FIELDS: FieldDef<FxSettings>[] = [
  { key: 'baseCurrency', label: 'Base Currency', type: 'text', hint: 'ISO 4217 code. Default USD.' },
  { key: 'apiKey', label: 'FX Provider API Key', secret: true, hint: 'The openexchangerates.org App ID. Required: with no key there are no exchange rates, so no converted amount (EGP transfers, ads prices) can be shown. Use Test to see the live GBP to EGP rate.' },
  { key: 'apiBaseUrl', label: 'FX Provider Base URL', type: 'url', hint: 'e.g. https://openexchangerates.org/api. Ignored without a key.' },
  { key: 'dynamicPricingEnabled', label: 'Enable Dynamic Pricing', type: 'checkbox', hint: 'Checkout amounts convert to the buyer’s display currency.' },
];

export const BILLING_CORE_FIELDS: FieldDef<BillingCoreSettings>[] = [
  { key: 'checkoutBaseUrl', label: 'Checkout Base URL', type: 'url', hint: 'Hosted-checkout return links. Blank uses the env value.' },
  { key: 'webhookMaxAgeSeconds', label: 'Webhook Max Age (seconds)', type: 'number', hint: 'Older webhooks are rejected as replays. Range 1-3600, default 300.' },
  { key: 'webhookMaxAttempts', label: 'Webhook Max Attempts', type: 'number', hint: 'Retries before dead-letter. Default 5.' },
  { key: 'defaultCurrency', label: 'Default Currency', type: 'text', hint: 'ISO 4217 fallback. Default GBP.' },
  { key: 'defaultRegion', label: 'Default Region', type: 'text', hint: 'When country is undetected: UK, GULF, EGYPT, PAKISTAN or ROW. Default ROW.' },
  { key: 'walletCurrency', label: 'Wallet Currency', type: 'text', hint: 'ISO 4217. Default AUD.' },
  { key: 'walletTopUpTiersJson', label: 'Wallet Top-Up Tiers (JSON)', type: 'text', hint: 'e.g. [{"Amount":10,"Credits":3,"Bonus":0,"Label":"Starter","IsPopular":false}]. Blank uses appsettings.' },
  // NOTE: "Use PayPal Sandbox" + "PayPal API Base URL" were moved into the
  // "PayPal" section (next to the credentials) so the live/sandbox switch
  // sits with the keys it applies to. They still persist into billingCore on save.
];

export const STORAGE_FIELDS: FieldDef<StorageSettings>[] = [
  { key: 'provider', label: 'Storage Provider', type: 'text', hint: '"local" or "s3".', tip: 'Switching provider needs a restart. Only S3 credentials, bucket, endpoint and region change without one.' },
  { key: 'bucketName', label: 'S3 Bucket Name', type: 'text', hint: 'Required for s3, e.g. oet-media.' },
  { key: 'endpointUrl', label: 'S3 Endpoint URL', type: 'url', hint: 'For Spaces or R2. Omit for AWS S3.' },
  { key: 'accessKeyId', label: 'S3 Access Key ID', secret: true, hint: 'Required for s3.' },
  { key: 'secretAccessKey', label: 'S3 Secret Access Key', secret: true, hint: 'Required for s3.' },
  { key: 'awsRegion', label: 'AWS Region', type: 'text', hint: 'e.g. eu-west-2. Default us-east-1.' },
  { key: 'signedReadTtlSeconds', label: 'Signed Read URL TTL (seconds)', type: 'number', hint: 'Presigned GET lifetime. Default 3600.' },
  { key: 'maxAudioBytes', label: 'Max Audio Size (bytes)', type: 'number', hint: 'Audio and Listening MP3. Default 150 MB.' },
  { key: 'maxPdfBytes', label: 'Max PDF Size (bytes)', type: 'number', hint: 'Default 25 MB.' },
  { key: 'maxImageBytes', label: 'Max Image Size (bytes)', type: 'number', hint: 'Images and thumbnails. Default 5 MB.' },
  { key: 'maxZipBytes', label: 'Max ZIP Size (bytes)', type: 'number', hint: 'Compressed, bulk import. Default 500 MB.' },
  { key: 'maxZipEntries', label: 'Max ZIP Entries', type: 'number', hint: 'Files per ZIP import. Default 5000.' },
  { key: 'maxZipEntryBytes', label: 'Max ZIP Entry Size (bytes)', type: 'number', hint: 'Uncompressed, per entry. Default 150 MB.' },
  { key: 'maxZipUncompressedBytes', label: 'Max ZIP Total Size (bytes)', type: 'number', hint: 'Uncompressed, per import. Default 2 GB.' },
  { key: 'maxZipCompressionRatio', label: 'Max ZIP Compression Ratio', type: 'number', hint: 'Zip-bomb guard. Default 100.' },
  { key: 'chunkSizeBytes', label: 'Chunk Upload Size (bytes)', type: 'number', hint: 'Default 8 MB.' },
  { key: 'stagingTtlHours', label: 'Staging Upload TTL (hours)', type: 'number', hint: 'Incomplete uploads are cleaned up after this. Default 24.' },
];

export const PDF_EXTRACTION_FIELDS: FieldDef<PdfExtractionSettings>[] = [
  { key: 'provider', label: 'PDF Extraction Provider', type: 'text', hint: 'noop | pdfpig | azure | auto (default: pdfpig with Azure fallback).' },
  { key: 'azureEndpoint', label: 'Azure Document Intelligence Endpoint', type: 'url', hint: 'e.g. https://{name}.cognitiveservices.azure.com/. Empty disables OCR.' },
  { key: 'azureApiKey', label: 'Azure Document Intelligence API Key', secret: true },
  { key: 'minTextLengthForSuccess', label: 'Min Text Length (chars)', type: 'number', hint: 'Below this, retries with Azure OCR if set. Default 50.' },
];

// Provider, region, locale, base URLs and models are informational: the live values come from server
// configuration (Pronunciation__*) and the AI Providers rows, so they are shown read-only. The free-tier
// fields below are read from here at runtime.
export const PRONUNCIATION_FIELDS: FieldDef<PronunciationSettings>[] = [
  { key: 'provider', label: 'Pronunciation ASR Provider', type: 'text', readOnly: true, hint: 'Read from server configuration; not changed here. Options: azure, gemini, whisper, mock or auto (auto = azure, then gemini, then whisper).' },
  { key: 'azureSpeechRegion', label: 'Azure Speech Service Region', type: 'text', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'azureLocale', label: 'Azure Locale (ASR)', type: 'text', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'whisperBaseUrl', label: 'Whisper Base URL', type: 'url', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'whisperModel', label: 'Whisper Model', type: 'text', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'geminiBaseUrl', label: 'Gemini Base URL', type: 'url', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'geminiModel', label: 'Gemini Model', type: 'text', readOnly: true, hint: 'Read from server configuration; not changed here.' },
  { key: 'maxAudioBytes', label: 'Max Audio Size (bytes)', type: 'number', hint: 'Default 15 MB (15728640).' },
  { key: 'audioRetentionDays', label: 'Audio Retention (days)', type: 'number', hint: 'Default 45.' },
  { key: 'freeTierWeeklyAttemptLimit', label: 'Free-Tier Weekly Attempts', type: 'number', hint: 'Per rolling window; -1 disables. Default 20.' },
  { key: 'freeTierWindowDays', label: 'Free-Tier Window (days)', type: 'number', hint: 'Default 7.' },
];

export const AUTH_TOKENS_FIELDS: FieldDef<AuthTokensSettings>[] = [
  { key: 'accessTokenLifetimeSeconds', label: 'Access Token Lifetime (seconds)', type: 'number', hint: 'e.g. 3600 (1 hour). Blank uses the env default.' },
  { key: 'refreshTokenLifetimeSeconds', label: 'Refresh Token Lifetime (seconds)', type: 'number', hint: 'e.g. 2592000 (30 days). Blank uses the env default.' },
  { key: 'otpLifetimeSeconds', label: 'OTP / MFA Lifetime (seconds)', type: 'number', hint: 'e.g. 300 (5 min). Blank uses the env default.' },
  { key: 'authenticatorIssuer', label: 'Authenticator Issuer', type: 'text', hint: 'Shown in authenticator apps. Blank uses the env default.' },
];

export const WEB_PUSH_FIELDS: FieldDef<WebPushSettings>[] = [
  { key: 'enabled', label: 'Enable Browser Web Push', type: 'checkbox', hint: 'Needs VAPID keys in the Push section.' },
];

export const SUPPORT_FIELDS: FieldDef<SupportSettings>[] = [
  { key: 'whatsAppNumber', label: 'Support WhatsApp Number', type: 'text', hint: 'Digits only, country code first, no + or spaces (e.g. 447961725989). Blank uses the built-in number.', tip: 'Learners message this number for help and, after they submit a payment proof on the platform, to send the same order details on WhatsApp (the receipt itself is already saved on the platform), and it goes straight into a wa.me/<number> link, so the server strips + spaces and dashes and rejects anything else. It is NOT the WhatsApp Phone Number ID in Messaging: that is the Meta Cloud API sender ID and cannot be dialled.' },
  { key: 'whatsAppProofTemplate', label: 'Payment-Proof Message', type: 'text', hint: 'Optional wording for the message a learner can send on WhatsApp AFTER submitting a payment proof. The server fills it in from the learner\'s locked order. Blank uses the standard message (every purchased item, total, method, proof ID, order ID, status).', tip: 'Placeholders: {name} {email} {course} {amount} {currency} {reference} {items} {total} {method} {account} {proofId} {orderId} {status}. A template without {items} automatically gets the full purchased-items block appended, so no item is ever left out. wa.me can only pre-fill text; the receipt is already uploaded to the platform and staff open it in the admin panel.' },
];

export const FIREBASE_OTP_FIELDS: FieldDef<FirebaseOtpSettings>[] = [
  { key: 'enabled', label: 'Enable Firebase SMS OTP', type: 'checkbox', tip: 'Master switch. Leave off until Phone Auth, SMS regions and the authorized domain are ready in Firebase Console. Email verification always stays on Brevo.' },
  { key: 'smsEnabled', label: 'Allow SMS OTP', type: 'checkbox', hint: 'Prefer Firebase SMS when a mobile number and reCAPTCHA token are present.' },
  { key: 'fallbackToBrevo', label: 'Fall back to Brevo email', type: 'checkbox', tip: 'Required safety net. If Firebase SMS fails or is unavailable, the existing 6-digit Brevo email is sent instead.' },
  { key: 'projectId', label: 'Firebase Project ID', type: 'text', hint: 'Usually oet-prep-learner. Not the FCM service-account JSON.' },
  { key: 'authDomain', label: 'Auth Domain', type: 'text', hint: 'Usually {projectId}.firebaseapp.com; must be an authorized domain.' },
  { key: 'webApiKey', label: 'Web API Key', secret: true, tip: 'Identity Toolkit browser key from Firebase Console > Project settings. Stored encrypted. The public runtime config publishes it as webKey, never apiKey.' },
];
