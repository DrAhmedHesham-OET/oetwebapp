namespace OetLearner.Api.Contracts;

public sealed record CurrentUserResponse(
    string UserId,
    string Email,
    string Role,
    string? DisplayName,
    bool IsEmailVerified,
    bool IsAuthenticatorEnabled,
    bool RequiresEmailVerification,
    bool RequiresMfa,
    DateTimeOffset? EmailVerifiedAt,
    DateTimeOffset? AuthenticatorEnabledAt,
    string[]? AdminPermissions = null,
    string? ActiveProfessionId = null,
    string? ActiveProfessionLabel = null,
    string? AvatarUrl = null,
    // True only for the permanent Writing allowlist (result release + copy/paste exemption); omitted from
    // the JSON for every other account, so an ordinary candidate's payload never carries the field.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? WritingUnrestricted = null,
    // Ads funnel (1 Dec 2026): true only for an account the ads checkout created whose registration is not finished, so the app
    // can send it to /complete-registration; omitted from the JSON for every other account.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? AccountSetupPending = null,
    // Set only inside an admin-issued recording session; omitted for ordinary sessions.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? IsRecording = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? RecordingExpiresAt = null);

public sealed record AuthSessionResponse(
    string AccessToken,
    string? RefreshToken,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset RefreshTokenExpiresAt,
    CurrentUserResponse CurrentUser);

public sealed record OtpChallengeResponse(
    string ChallengeId,
    string Purpose,
    string DeliveryChannel,
    string DestinationHint,
    DateTimeOffset ExpiresAt,
    int RetryAfterSeconds);

public sealed record AuthenticatorSetupResponse(
    string SecretKey,
    string OtpAuthUri,
    string QrCodeDataUrl,
    IReadOnlyList<string> RecoveryCodes);

public sealed record SignupCatalogResponse(
    IReadOnlyList<SignupExamTypeResponse> ExamTypes,
    IReadOnlyList<SignupProfessionResponse> Professions,
    IReadOnlyList<string> ExternalAuthProviders,
    IReadOnlyList<string> TargetCountryOptions,
    bool CandidateSignupEnabled = true,
    string DefaultPhoneCountry = "gb");

public sealed record SignupExamTypeResponse(
    string Id,
    string Label,
    string Code,
    string Description);

public sealed record SignupProfessionResponse(
    string Id,
    string Label,
    IReadOnlyList<string> CountryTargets,
    IReadOnlyList<string> ExamTypeIds,
    string Description);

public sealed record ExternalRegistrationPromptResponse(
    string RegistrationToken,
    string Provider,
    string Email,
    string? FirstName,
    string? LastName,
    string? NextPath);

public sealed record ExternalAuthExchangeResponse(
    string Status,
    AuthSessionResponse? Session,
    ExternalRegistrationPromptResponse? Registration);

public sealed record ActiveSessionResponse(
    Guid Id,
    string? DeviceInfo,
    string? IpAddress,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset CreatedAt,
    bool IsCurrent,
    string? CountryCode = null,
    string? Platform = null,
    string? DeviceId = null);

/// <summary>The account's currently-trusted device (Security spec §3.2), as
/// shown on the learner's own sessions screen.</summary>
public sealed record TrustedDeviceSelfResponse(
    string? DeviceName,
    string? Platform,
    DateTimeOffset TrustedAt,
    DateTimeOffset? LastSeenAt,
    bool IsCurrentDevice,
    int ActiveDeviceCount = 1,
    int MaxDevices = 1);

public sealed record ActiveSessionListResponse(
    IReadOnlyList<ActiveSessionResponse> Sessions);
