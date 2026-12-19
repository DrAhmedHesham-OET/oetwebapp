using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

[Index(nameof(NormalizedEmail), IsUnique = true)]
public class ApplicationUserAccount
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(256)]
    public string Email { get; set; } = default!;

    [MaxLength(256)]
    public string NormalizedEmail { get; set; } = default!;

    [MaxLength(512)]
    public string PasswordHash { get; set; } = default!;

    [MaxLength(32)]
    public string Role { get; set; } = ApplicationUserRoles.Learner;

    [MaxLength(1024)]
    public string? ProtectedAuthenticatorSecret { get; set; }

    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public DateTimeOffset? AuthenticatorEnabledAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>ISO 3166-1 alpha-2 country code captured at signup or via /billing/profile.</summary>
    [MaxLength(2)]
    public string? Country { get; set; }

    /// <summary>ISO 4217 preferred currency for checkout display. Falls back to plan/wallet currency.</summary>
    [MaxLength(3)]
    public string? PreferredCurrency { get; set; }

    /// <summary>Computed billing region (UK/GULF/EGYPT/PK/ROW). Drives gateway routing and tax.</summary>
    [MaxLength(16)]
    public string? PreferredRegion { get; set; }
    // H1 (security): per-account sign-in failure counter + soft lockout. The
    // IP-keyed AuthBruteforce limiter protects against volumetric attacks;
    // these columns protect against credential stuffing where the attacker
    // rotates IPs but targets a single account. Lockout is time-boxed (see
    // AuthService.SignInAsync) so support does not need to unlock accounts.
    public int FailedSignInCount { get; set; }
    public DateTimeOffset? LockoutUntil { get; set; }
    /// <summary>Per-learner maximum approved client identities. Null uses the
    /// enforced one-device default; positive values are explicit admin
    /// overrides. Zero and negative values are invalid.</summary>
    public int? MaxDevicesOverride { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? StripeCustomerId { get; set; }

    public ICollection<RefreshTokenRecord> RefreshTokens { get; set; } = new List<RefreshTokenRecord>();
    public ICollection<EmailOtpChallenge> EmailOtpChallenges { get; set; } = new List<EmailOtpChallenge>();
    public ICollection<MfaRecoveryCode> RecoveryCodes { get; set; } = new List<MfaRecoveryCode>();
    public ICollection<ExternalIdentityLink> ExternalIdentityLinks { get; set; } = new List<ExternalIdentityLink>();
}

[Index(nameof(ApplicationUserAccountId), nameof(TokenHash), IsUnique = true)]
public class RefreshTokenRecord
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    [MaxLength(512)]
    public string TokenHash { get; set; } = default!;

    // H3 (security): refresh-token family. Every token issued from a
    // successful sign-in shares a FamilyId; each refresh rotation preserves
    // it. Presenting a token whose FamilyId has ANY revoked-and-reused member
    // is treated as compromise → all active tokens in the family are revoked
    // (see AuthService.RefreshAsync). Initial family = token.Id.
    public Guid FamilyId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    [MaxLength(512)]
    public string? DeviceInfo { get; set; }

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    /// <summary>ISO 3166-1 alpha-2 country from CF-IPCountry at sign-in
    /// (Security spec §3.3). Null for tokens minted before this column
    /// existed or when the header is absent (e.g. local dev).</summary>
    [MaxLength(8)]
    public string? CountryCode { get; set; }

    /// <summary>The client-supplied X-OET-Device-Id at the time this session
    /// was created (Security spec §3.2). Legacy null-device records are revoked
    /// by the mandatory security-profile migration; enforced fresh sign-ins
    /// require a device id.</summary>
    [MaxLength(128)]
    public string? DeviceId { get; set; }

    /// <summary>X-OET-Client-Platform at session create (web | tauri |
    /// capacitor-android | capacitor-ios). Surfaced in the session list
    /// (Security spec §3.3). Null for sessions minted before this column.</summary>
    [MaxLength(32)]
    public string? Platform { get; set; }

    /// <summary>X-App-Version (the forced-update gate's version header) at
    /// session create. Null for web clients or pre-column sessions.</summary>
    [MaxLength(64)]
    public string? AppVersion { get; set; }

    /// <summary>Set when this refresh-token family belongs to an admin-issued recording session.</summary>
    public Guid? RecordingSessionId { get; set; }

    public ApplicationUserAccount ApplicationUserAccount { get; set; } = default!;
}

public class EmailOtpChallenge
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    [MaxLength(64)]
    public string Purpose { get; set; } = "sign_in";

    [MaxLength(512)]
    public string CodeHash { get; set; } = default!;

    public int AttemptCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>OTP transport that issued this challenge: brevo_email or firebase_sms.</summary>
    [MaxLength(32)]
    public string Provider { get; set; } = EmailOtpProviders.BrevoEmail;

    /// <summary>Learner-facing channel: email or sms.</summary>
    [MaxLength(16)]
    public string DeliveryChannel { get; set; } = "email";

    [MaxLength(64)]
    public string? DestinationHint { get; set; }

    /// <summary>Data-protected Firebase sessionInfo. Never store plaintext.</summary>
    public string? ExternalSessionInfoEncrypted { get; set; }

    // Anti-duplicate-send: when the email was actually handed to the sender.
    // Null = challenge created but the send failed (or is in flight), so a
    // retry must re-send instead of silently returning an unusable code.
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>
    /// Later Brevo webhook status for this challenge. API "Sent" is only
    /// accepted-by-provider — blocked/hard-bounce must be recorded here.
    /// </summary>
    [MaxLength(32)]
    public string? DeliveryStatus { get; set; }

    [MaxLength(512)]
    public string? DeliveryReason { get; set; }

    public DateTimeOffset? DeliveryUpdatedAt { get; set; }

    public ApplicationUserAccount ApplicationUserAccount { get; set; } = default!;
}

public static class EmailOtpProviders
{
    public const string BrevoEmail = "brevo_email";
    public const string FirebaseSms = "firebase_sms";
}

public class MfaRecoveryCode
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    [MaxLength(512)]
    public string CodeHash { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RedeemedAt { get; set; }

    public ApplicationUserAccount ApplicationUserAccount { get; set; } = default!;
}

[Index(nameof(Provider), nameof(ProviderSubject), IsUnique = true)]
public class ExternalIdentityLink
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    [MaxLength(32)]
    public string Provider { get; set; } = default!;

    [MaxLength(256)]
    public string ProviderSubject { get; set; } = default!;

    [MaxLength(256)]
    public string Email { get; set; } = default!;

    [MaxLength(128)]
    public string? FirstName { get; set; }

    [MaxLength(128)]
    public string? LastName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? LastSignedInAt { get; set; }

    public ApplicationUserAccount ApplicationUserAccount { get; set; } = default!;
}

public static class ApplicationUserRoles
{
    public const string Learner = "learner";
    public const string Expert = "expert";
    public const string Admin = "admin";
    public const string Sponsor = "sponsor";
}

/// <summary>Granular permissions for admin users. Stored as comma-separated claim values.</summary>
public static class AdminPermissions
{
    public const string ContentRead = "content:read";
    public const string ContentWrite = "content:write";
    public const string ContentPublish = "content:publish";
    public const string ContentEditorReview = "content:editor_review";
    public const string ContentPublisherApproval = "content:publisher_approval";
    /// <summary>Read access to Listening/Reading scoring governance without candidate PII.</summary>
    public const string AssessmentGovernanceRead = "assessment:governance_read";
    /// <summary>Create drafts for score tables, marking policies, rationales, and re-mark jobs.</summary>
    public const string AssessmentGovernanceWrite = "assessment:governance_write";
    /// <summary>Approve owner-controlled governance artifacts and re-mark jobs.</summary>
    public const string AssessmentGovernanceApprove = "assessment:governance_approve";
    /// <summary>Execute an approved controlled re-mark job.</summary>
    public const string AssessmentGovernanceExecute = "assessment:governance_execute";
    /// <summary>Read candidate Listening/Reading attempt results and assignments.</summary>
    public const string AssessmentResultsRead = "assessment:results_read";
    /// <summary>Write candidate Listening/Reading tutor review and assignment actions.</summary>
    public const string AssessmentResultsWrite = "assessment:results_write";
    public const string BillingRead = "billing:read";

    /// <summary>
    /// Legacy superset write permission. Continues to grant every billing-write
    /// surface. Billing-hardening I-7 (May 2026) introduces 3 granular siblings
    /// below that should be preferred for new role definitions; existing
    /// admins with just <c>billing:write</c> remain fully capable.
    /// </summary>
    public const string BillingWrite = "billing:write";

    /// <summary>Billing-hardening I-7: grants refund + dispute mutations only.</summary>
    public const string BillingRefundWrite = "billing:refund_write";

    /// <summary>Billing-hardening I-7: grants catalog (plans, add-ons, coupons,
    /// wallet-tiers, free-tier, score-guarantee review) mutations only.</summary>
    public const string BillingCatalogWrite = "billing:catalog_write";

    /// <summary>Billing-hardening I-7: grants subscription lifecycle mutations
    /// (create, change-plan, extend, cancel, reactivate, status, wallet spend) only.</summary>
    public const string BillingSubscriptionWrite = "billing:subscription_write";

    /// <summary>Grants the money-moving manual-payment decisions only — approving a
    /// proof of payment, waiving proof for a confirmed offline payment, and marking a
    /// paid subscription fulfilled. Deliberately separate from
    /// <see cref="BillingRefundWrite"/> so the role that may reverse a charge is not
    /// automatically the role that may recognise one.</summary>
    public const string BillingMarkPaidWrite = "billing:mark_paid_write";

    public const string LearnerRead = "learner:read";
    public const string LearnerWrite = "learner:write";
    public const string UsersRead = "users:read";
    public const string UsersWrite = "users:write";
    public const string ReviewOps = "review_ops";
    public const string QualityAnalytics = "quality_analytics";
    public const string AiConfig = "ai_config";
    public const string FeatureFlags = "feature_flags";
    public const string Notifications = "notifications";
    public const string AuditLogs = "audit_logs";
    public const string SystemAdmin = "system_admin";
    public const string ManagePermissions = "manage_permissions";

    /// <summary>AI Command Centre, Content Editor tier: generate and edit drafts, run reviews, draft rulebooks, assign existing voices.
    /// Approving, publishing, activating bundles and licence records stay Super Admin (<see cref="SystemAdmin"/>) only.</summary>
    public const string AiccEdit = "aicc:edit";

    /// <summary>AI Command Centre, Reviewer tier: run reviews and comment only.</summary>
    public const string AiccReview = "aicc:review";

    /// <summary>Security spec §4.4: read access to the security events feed,
    /// active sessions/devices, and computed risk alerts.</summary>
    public const string SecurityRead = "security:read";

    /// <summary>Security spec §4.4: revoke a session/device, reset a user's
    /// trusted device, or block playback immediately.</summary>
    public const string SecurityWrite = "security:write";
    /// <summary>Start and revoke short-lived recording sessions for any account and manage recording-client credentials.</summary>
    public const string RecordingSessions = "security:recording";
    public const string CustomerSupportRead = "support:ticket_read";
    public const string CustomerSupportWrite = "support:ticket_write";

    /// <summary>View the Marketing Analytics reports. Never includes candidate personal data.</summary>
    public const string MarketingAnalyticsRead = "marketing:analytics_read";

    /// <summary>Download the aggregated Marketing Analytics exports (the agency level). Internal order-level exports also need billing:read.</summary>
    public const string MarketingAnalyticsExport = "marketing:analytics_export";
    /// <summary>Operational candidate export: any scope and column on Admin > Users > Candidate database.</summary>
    public const string UsersExport = "users:export";
    /// <summary>Marketing candidate export: only contacts with current consent for the chosen channel, contact columns only.</summary>
    public const string UsersExportMarketing = "users:export_marketing";

    /// <summary>Webinars: create, edit, publish, reschedule, cancel and archive events, Zoom and email templates (no registrant personal data).</summary>
    public const string WebinarsManage = "webinars:manage";

    /// <summary>Webinars: see and act on registrants' personal data (roster, CSV export, resend, cancel, attendance corrections).</summary>
    public const string WebinarsRegistrants = "webinars:registrants";

    /// <summary>Mock Exam Centre: products, release mode, content sets, mentors, sittings, invalidation and restoration.</summary>
    public const string MockExamsManage = "mock_exams:manage";

    /// <summary>Mock Exam Centre: assessment queues (personal Writing, real-mentor Speaking scoring and publication).</summary>
    public const string MockExamsAssess = "mock_exams:assess";

    /// <summary>Full permission set granted to system administrators.</summary>
    public static readonly string[] All =
    [
        ContentRead, ContentWrite, ContentPublish,
        ContentEditorReview, ContentPublisherApproval,
        AssessmentGovernanceRead, AssessmentGovernanceWrite,
        AssessmentGovernanceApprove, AssessmentGovernanceExecute,
        AssessmentResultsRead, AssessmentResultsWrite,
        BillingRead, BillingWrite,
        BillingRefundWrite, BillingCatalogWrite, BillingSubscriptionWrite, BillingMarkPaidWrite,
        LearnerRead, LearnerWrite,
        UsersRead, UsersWrite,
        ReviewOps, QualityAnalytics, AiConfig,
        FeatureFlags, Notifications, AuditLogs, SystemAdmin,
        ManagePermissions, SecurityRead, SecurityWrite, RecordingSessions,
        CustomerSupportRead, CustomerSupportWrite,
        MarketingAnalyticsRead, MarketingAnalyticsExport,
        UsersExport, UsersExportMarketing,
        AiccEdit, AiccReview,
        WebinarsManage, WebinarsRegistrants,
        MockExamsManage, MockExamsAssess
    ];
}

/// <summary>Admin permission assignment record.</summary>
public class AdminPermissionGrant
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AdminUserId { get; set; } = default!;

    [MaxLength(64)]
    public string Permission { get; set; } = default!;

    [MaxLength(128)]
    public string GrantedBy { get; set; } = default!;

    public DateTimeOffset GrantedAt { get; set; }

    public ApplicationUserAccount? AdminUser { get; set; }
}

/// <summary>Reusable permission role template.</summary>
public class PermissionTemplate
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    [MaxLength(512)]
    public string? Description { get; set; }

    /// <summary>JSON array of permission strings, e.g. ["content:read","content:write"]</summary>
    public string Permissions { get; set; } = "[]";

    [MaxLength(128)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Admin user record for role-based management.</summary>
public class AdminUser
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(256)]
    public string DisplayName { get; set; } = default!;

    [MaxLength(256)]
    public string Email { get; set; } = default!;

    [MaxLength(64)]
    public string Role { get; set; } = "unassigned";

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
