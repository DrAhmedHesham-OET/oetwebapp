using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// Machine-generated security telemetry: auth lifecycle, session/device
/// changes, playback session lifecycle, risk signals, and admin security
/// actions. Distinct from <see cref="AuditEvent"/> (admin-action audit trail)
/// because the actor model, volume, and retention window differ — see
/// Course Platform Security Requirements §4.4. Range-partitioned monthly on
/// <see cref="OccurredAt"/> on Npgsql (composite PK declared in
/// LearnerDbContext.OnModelCreating, gated to Npgsql like <see cref="AuditEvent"/>);
/// paired migration: 20260812090000_AddSecurityEvents.
/// </summary>
[Index(nameof(AuthAccountId), nameof(OccurredAt))]
[Index(nameof(Kind), nameof(OccurredAt))]
[Index(nameof(SessionFamilyId))]
public class SecurityEvent
{
    [Key]
    public Guid Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Null when the event predates account resolution (e.g. a
    /// failed sign-in against an unrecognised email is not logged here at
    /// all — see <see cref="OetLearner.Api.Security.ISecurityEventLogger"/>).</summary>
    [MaxLength(64)]
    public string? AuthAccountId { get; set; }

    /// <summary>One of <see cref="SecurityEventKinds"/>.All.</summary>
    [MaxLength(64)]
    public string Kind { get; set; } = default!;

    /// <summary>One of <see cref="SecurityEventKinds"/>.Severities ("info" | "warning" | "critical").</summary>
    [MaxLength(16)]
    public string Severity { get; set; } = "info";

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    /// <summary>ISO 3166-1 alpha-2 country code from CF-IPCountry, when present.</summary>
    [MaxLength(8)]
    public string? CountryCode { get; set; }

    [MaxLength(256)]
    public string? UserAgent { get; set; }

    /// <summary>web | desktop | capacitor-android | capacitor-ios, from X-OET-Client-Platform.</summary>
    [MaxLength(32)]
    public string? Platform { get; set; }

    /// <summary>Refresh-token family id (the identity that survives rotation —
    /// see <c>RefreshTokenRecord.FamilyId</c>), when the event is session-scoped.</summary>
    public Guid? SessionFamilyId { get; set; }

    [MaxLength(128)]
    public string? DeviceId { get; set; }

    /// <summary>Free-form JSON detail payload. Mapped to Postgres <c>text</c>
    /// via fluent config in LearnerDbContext (same pattern as
    /// <see cref="AuditEvent.Details"/>) — payloads can exceed a short varchar cap.
    /// SQLite test provider stores it as TEXT regardless.</summary>
    public string? DetailsJson { get; set; }
}

/// <summary>
/// Canonical <see cref="SecurityEvent.Kind"/> whitelist. Backend-only today
/// (unlike <c>MockProctoringKinds</c>, no frontend caller submits these
/// directly — they are all server-emitted from known code paths), but kept
/// as a static whitelist for the same reason: a typo in a kind string is a
/// silent data-quality bug that only surfaces months later in a dashboard.
/// </summary>
public static class SecurityEventKinds
{
    public const string AuthSignInSucceeded = "auth.sign_in_succeeded";
    public const string AuthSignInFailed = "auth.sign_in_failed";
    public const string AuthSignOut = "auth.sign_out";
    public const string AuthMfaFailed = "auth.mfa_failed";
    public const string AuthRefreshReuseDetected = "auth.refresh_reuse_detected";
    public const string AuthRefreshDeviceMismatch = "auth.refresh_device_mismatch";
    public const string AuthTokenRejected = "auth.token_rejected";

    public const string SessionCreated = "session.created";
    public const string SessionRevoked = "session.revoked";
    public const string SessionRevokedAll = "session.revoked_all";

    public const string DeviceTrustRequested = "device.trust_requested";
    public const string DeviceTrusted = "device.trusted";
    public const string DeviceRevoked = "device.revoked";
    public const string DeviceChangeBlockedCooldown = "device.change_blocked_cooldown";
    public const string DeviceTrustRejected = "device.trust_rejected";
    public const string DeviceAdminReset = "device.admin_reset";

    public const string PlaybackSessionStarted = "playback.session_started";
    public const string PlaybackSessionsRevoked = "playback.sessions_revoked";

    public const string RiskCountryChanged = "risk.country_changed";
    public const string RiskImpossibleTravel = "risk.impossible_travel";
    public const string RiskStepUpRequired = "risk.step_up_required";
    public const string RiskSignInBlocked = "risk.sign_in_blocked";

    public const string AdminSessionRevoked = "admin.session_revoked";
    public const string AdminDeviceReset = "admin.device_reset";
    public const string AdminDeviceLimitOverride = "admin.device_limit_override";
    public const string AdminAccountSuspended = "admin.account_suspended";
    public const string AdminAccountReactivated = "admin.account_reactivated";
    public const string AdminPlaybackBlocked = "admin.playback_blocked";

    // Mirrors OetLearner.Api.Domain.VideoProtectionKinds 1:1 (same suffixes,
    // "video." prefix) so capture/tamper telemetry — already written to the
    // dedicated VideoProtectionEvents table by VideoProtectionEventService —
    // is ALSO visible in the general admin security-events feed for ad-hoc
    // browsing/filtering, alongside auth/session/device/risk/admin events.
    public const string VideoProtectionEngaged = "video.protection_engaged";
    public const string VideoProtectionUnavailable = "video.protection_unavailable";
    public const string VideoCaptureDetected = "video.capture_detected";
    public const string VideoScreenshotDetected = "video.screenshot_detected";
    public const string VideoWatermarkTampered = "video.watermark_tampered";
    public const string VideoDevtoolsSuspected = "video.devtools_suspected";
    public const string VideoVisibilityHidden = "video.visibility_hidden";
    public const string VideoFocusLost = "video.focus_lost";
    public const string VideoIntegritySignal = "video.integrity_signal";

    // Authenticator step-up, hardened re-enrolment and the Owner Agent Console
    // unlock lifecycle. Written atomically through OwnerAgentSecurityEvents (they
    // double as durable state); aliased by Security.OwnerAgentSecurityEventKinds.
    public const string AuthStepUpSucceeded = "auth.step_up_succeeded";
    public const string AuthAuthenticatorReenrolled = "auth.authenticator_reenrolled";
    public const string OwnerAgentUnlocked = "owner_agent.unlocked";
    public const string OwnerAgentLocked = "owner_agent.locked";

    public const string RecordingSessionStarted = "recording.session_started";
    public const string RecordingSessionClaimed = "recording.session_claimed";
    public const string RecordingSessionRevoked = "recording.session_revoked";
    public const string RecordingSessionEnded = "recording.session_ended";
    public const string RecordingSessionBlockedAction = "recording.session_blocked_action";
    public const string RecordingClientCreated = "recording.client_created";
    public const string RecordingClientRevoked = "recording.client_revoked";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        AuthSignInSucceeded, AuthSignInFailed, AuthSignOut, AuthMfaFailed,
        AuthRefreshReuseDetected, AuthRefreshDeviceMismatch, AuthTokenRejected,
        SessionCreated, SessionRevoked, SessionRevokedAll,
        DeviceTrustRequested, DeviceTrusted, DeviceRevoked, DeviceChangeBlockedCooldown, DeviceTrustRejected, DeviceAdminReset,
        PlaybackSessionStarted, PlaybackSessionsRevoked,
        RiskCountryChanged, RiskImpossibleTravel, RiskStepUpRequired, RiskSignInBlocked,
        AdminSessionRevoked, AdminDeviceReset, AdminDeviceLimitOverride, AdminAccountSuspended, AdminAccountReactivated, AdminPlaybackBlocked,
        VideoProtectionEngaged, VideoProtectionUnavailable, VideoCaptureDetected, VideoScreenshotDetected,
        VideoWatermarkTampered, VideoDevtoolsSuspected, VideoVisibilityHidden, VideoFocusLost, VideoIntegritySignal,
        AuthStepUpSucceeded, AuthAuthenticatorReenrolled, OwnerAgentUnlocked, OwnerAgentLocked,
        RecordingSessionStarted, RecordingSessionClaimed, RecordingSessionRevoked, RecordingSessionEnded,
        RecordingSessionBlockedAction, RecordingClientCreated, RecordingClientRevoked,
    };

    public static readonly IReadOnlySet<string> Severities = new HashSet<string>(StringComparer.Ordinal)
    {
        "info", "warning", "critical",
    };

    /// <summary>Default severity per kind when the caller does not override one.</summary>
    public static string DefaultSeverity(string kind) => kind switch
    {
        AuthSignInFailed or AuthMfaFailed or DeviceChangeBlockedCooldown or DeviceTrustRejected or RiskCountryChanged
            or RiskStepUpRequired or AuthAuthenticatorReenrolled or OwnerAgentUnlocked or OwnerAgentLocked
            or RecordingSessionBlockedAction => "warning",
        AuthRefreshReuseDetected or AuthRefreshDeviceMismatch or RiskImpossibleTravel or RiskSignInBlocked
            or AdminAccountSuspended or AdminPlaybackBlocked => "critical",
        // Matches VideoProtectionKinds.DefaultSeverity exactly — kept in sync
        // by convention, not by shared code, since the two whitelists live in
        // different domains (SecurityEvent vs VideoProtectionEvent).
        VideoCaptureDetected or VideoScreenshotDetected or VideoWatermarkTampered or VideoIntegritySignal => "critical",
        VideoDevtoolsSuspected => "warning",
        _ => "info",
    };
}

/// <summary>
/// An approved client identity for an account (Course Platform Security
/// Requirements §3.2). It outlives sessions — a session
/// (RefreshTokenRecord) rotates every ~15 minutes, while this identity remains
/// approved until the account policy replaces or revokes it. The enforced
/// default is one active identity; a positive per-learner admin override may
/// retain more. The server counts these stable identities consistently across
/// web browser profiles and official app installations.
/// </summary>
[Index(nameof(ApplicationUserAccountId))]
public class TrustedDevice
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    /// <summary>Client-generated opaque id (lib/device-id.ts), sent as the
    /// X-OET-Device-Id header on every auth request.</summary>
    [MaxLength(128)]
    public string DeviceId { get; set; } = default!;

    /// <summary>Human-readable label derived from the User-Agent at trust time
    /// (e.g. "Chrome on Windows"), for the account holder's sessions page.</summary>
    [MaxLength(256)]
    public string? DeviceName { get; set; }

    [MaxLength(32)]
    public string? Platform { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset TrustedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>"bootstrap" (first device, auto-trusted) | "otp_verified"
    /// (explicit email-OTP approval of a new device) | "admin_reset".</summary>
    [MaxLength(32)]
    public string TrustGrantedVia { get; set; } = "bootstrap";
}
