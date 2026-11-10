using System.Text.Json.Serialization;

namespace OetLearner.Api.Contracts;

public record RegisterRequest(
    string Email,
    string? Password,
    string Role,
    string? DisplayName,
    string? FirstName = null,
    string? LastName = null,
    string? MobileNumber = null,
    string? ExamTypeId = null,
    string? ProfessionId = null,
    string? CountryTarget = null,
    DateOnly? TargetExamDate = null,
    bool? AgreeToTerms = null,
    bool? AgreeToPrivacy = null,
    bool? MarketingOptIn = null,
    string? ExternalRegistrationToken = null,
    string? UtmSource = null,
    string? UtmMedium = null,
    string? UtmCampaign = null,
    string? UtmTerm = null,
    string? UtmContent = null,
    string? ReferrerUrl = null,
    string? LandingPath = null,
    /// <summary>Why this account is being created. <c>null</c> = the standard
    /// OET enrollment signup (all enrollment fields required);
    /// <c>"placement"</c> = the free General-English placement test — minimal
    /// identity fields only, healthcare-enrollment fields deferred until the
    /// learner actually enrolls; <c>"candidate"</c> = the one-page signup
    /// (owner brief 6 Nov 2026): the first-time Welcome collects those instead.</summary>
    string? RegistrationPurpose = null,
    bool? MarketingEmailOptIn = null,
    bool? MarketingWhatsAppOptIn = null,
    string? MobileCountryIso = null);

public record PasswordSignInRequest(
    string Email,
    string Password,
    bool RememberMe,
    /// <summary>Links a Google or Apple identity to this account once the password has proved ownership.</summary>
    string? ExternalLinkToken = null);

public record RefreshTokenRequest(string? RefreshToken);

public record SignOutRequest(string? RefreshToken);

public record SendEmailOtpRequest(
    string Email,
    string Purpose,
    bool ForceNew = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RecaptchaToken = null);

public record VerifyEmailOtpRequest(
    string Email,
    string Purpose,
    string Code);

public record BeginAuthenticatorSetupRequest();

/// <summary>
/// Optional body of <c>POST /v1/auth/mfa/authenticator/begin</c>. Only consulted when
/// the account already has an enabled authenticator; all fields may be omitted for a
/// first-time enrolment (the existing <c>{}</c> / empty-body callers keep working).
/// </summary>
public sealed record AuthenticatorReenrolmentRequest(string? Password, string? Code, string? RecoveryCode);

public record ConfirmAuthenticatorSetupRequest(string Code);

public record MfaChallengeRequest(
    string Email,
    string Code,
    string? ChallengeToken,
    string? RecoveryCode);

/// <summary>Security spec §3.2: device-verification challenge requests.</summary>
public record DeviceOtpSendRequest(
    string? ChallengeToken,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RecaptchaToken = null);

public record DeviceOtpVerifyRequest(string? ChallengeToken, string? Code);

public record DeviceReplacementSelectRequest(string? ChallengeToken, Guid SelectedTrustedDeviceId);

public record ForgotPasswordRequest(
    string Email,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RecaptchaToken = null);

public record ResetPasswordRequest(
    string Email,
    string ResetToken,
    string NewPassword);

public record ExternalAuthExchangeRequest(string ExchangeToken, string? CodeVerifier = null);

public record DeleteAccountRequest(string Password, string? Reason = null);
