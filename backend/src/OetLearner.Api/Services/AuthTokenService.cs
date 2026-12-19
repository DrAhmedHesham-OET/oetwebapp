using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public sealed record AuthenticatedSessionSubject(
    string UserId,
    string AuthAccountId,
    string Email,
    string Role,
    string DisplayName,
    bool IsEmailVerified,
    bool IsAuthenticatorEnabled,
    bool RequiresEmailVerification,
    bool RequiresMfa,
    DateTimeOffset? EmailVerifiedAt,
    DateTimeOffset? AuthenticatorEnabledAt,
    string[]? AdminPermissions = null,
    string? ActiveProfessionId = null,
    string? ActiveProfessionLabel = null,
    string? SubscriptionTier = null,
    string? AvatarUrl = null);

public sealed record IssuedAuthSession(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    string RefreshTokenHash,
    DateTimeOffset RefreshTokenExpiresAt);

public sealed class AuthTokenService(
    IOptions<AuthTokenOptions> authTokenOptions,
    TimeProvider timeProvider,
    IRuntimeSettingsProvider? runtimeSettings = null)
{
    public const string AuthAccountIdClaimType = "auth_account_id";
    public const string IsEmailVerifiedClaimType = "email_verified";
    public const string IsAuthenticatorEnabledClaimType = "authenticator_enabled";
    public const string RequiresEmailVerificationClaimType = "requires_email_verification";
    public const string RequiresMfaClaimType = "requires_mfa";
    public const string EmailVerifiedAtClaimType = "email_verified_at";
    public const string AuthenticatorEnabledAtClaimType = "authenticator_enabled_at";
    public const string AdminPermissionsClaimType = "admin_permissions";
    public const string SessionIdClaimType = "sid";

    /// <summary>Refresh-token family id (Security spec §3.1) — the session
    /// IDENTITY that survives rotation, unlike <see cref="SessionIdClaimType"/>
    /// which changes on every refresh. Single-active-session enforcement keys
    /// on this claim, not "sid".</summary>
    public const string SessionFamilyClaimType = "sfam";

    private readonly AuthTokenOptions _options = authTokenOptions.Value;
    private readonly IRuntimeSettingsProvider? _runtimeSettings = runtimeSettings;

    public IssuedAuthSession IssueSession(
        AuthenticatedSessionSubject subject,
        Guid? sessionId = null,
        Guid? sessionFamilyId = null,
        bool isRecording = false,
        Guid? recordingSessionId = null,
        DateTimeOffset? expiresAtCap = null)
    {
        var now = timeProvider.GetUtcNow();
        // Token lifetimes are DB-overridable (Wave 4). Token issuance is a
        // synchronous CPU-only operation, so it reads the provider's atomic
        // last-known snapshot and never performs database I/O here. Signing
        // keys / issuer / audience stay env-only (trust anchors).
        var (accessLifetime, refreshLifetime) = ResolveTokenLifetimes();
        var accessTokenExpiresAt = now.Add(accessLifetime);
        var refreshTokenExpiresAt = now.Add(refreshLifetime);
        if (expiresAtCap is { } cap)
        {
            if (accessTokenExpiresAt > cap) accessTokenExpiresAt = cap;
            if (refreshTokenExpiresAt > cap) refreshTokenExpiresAt = cap;
        }
        var refreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.AccessTokenSigningKey!));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subject.UserId),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(AuthAccountIdClaimType, subject.AuthAccountId),
            new(ClaimTypes.NameIdentifier, subject.UserId),
            new(ClaimTypes.Role, subject.Role),
            new(ClaimTypes.Email, subject.Email),
            new(ClaimTypes.Name, subject.DisplayName),
            new(IsEmailVerifiedClaimType, subject.IsEmailVerified.ToString().ToLowerInvariant()),
            new(IsAuthenticatorEnabledClaimType, subject.IsAuthenticatorEnabled.ToString().ToLowerInvariant()),
            new(RequiresEmailVerificationClaimType, subject.RequiresEmailVerification.ToString().ToLowerInvariant()),
            new(RequiresMfaClaimType, subject.RequiresMfa.ToString().ToLowerInvariant())
        };

        if (subject.EmailVerifiedAt is not null)
        {
            claims.Add(new Claim(EmailVerifiedAtClaimType, subject.EmailVerifiedAt.Value.ToString("O")));
        }

        if (subject.AuthenticatorEnabledAt is not null)
        {
            claims.Add(new Claim(AuthenticatorEnabledAtClaimType, subject.AuthenticatorEnabledAt.Value.ToString("O")));
        }

        if (!isRecording && subject.AdminPermissions is { Length: > 0 })
        {
            claims.Add(new Claim(AdminPermissionsClaimType, string.Join(",", subject.AdminPermissions)));
        }

        if (isRecording && recordingSessionId is not null)
        {
            claims.Add(new Claim(RecordingSessionClaims.IsRecording, "true"));
            claims.Add(new Claim(RecordingSessionClaims.RecordingSessionId, recordingSessionId.Value.ToString()));
        }

        if (!string.IsNullOrEmpty(subject.SubscriptionTier))
        {
            claims.Add(new Claim("subscription_tier", subject.SubscriptionTier));
        }

        if (sessionId is not null)
        {
            claims.Add(new Claim(SessionIdClaimType, sessionId.Value.ToString()));
        }

        if (sessionFamilyId is not null)
        {
            claims.Add(new Claim(SessionFamilyClaimType, sessionFamilyId.Value.ToString()));
        }

        var accessTokenDescriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = accessTokenExpiresAt.UtcDateTime,
            SigningCredentials = credentials
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        tokenHandler.OutboundClaimTypeMap.Clear();
        var accessToken = tokenHandler.WriteToken(tokenHandler.CreateToken(accessTokenDescriptor));

        return new IssuedAuthSession(
            accessToken,
            accessTokenExpiresAt,
            refreshToken,
            HashRefreshToken(refreshToken),
            refreshTokenExpiresAt);
    }

    public string HashRefreshToken(string refreshToken)
    {
        var bytes = Encoding.UTF8.GetBytes(refreshToken);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private (TimeSpan Access, TimeSpan Refresh) ResolveTokenLifetimes()
    {
        if (_runtimeSettings is null)
            return (_options.AccessTokenLifetime, _options.RefreshTokenLifetime);

        var effective = _runtimeSettings.CurrentSnapshot?.Effective.AuthTokens;
        if (effective is null)
            return (_options.AccessTokenLifetime, _options.RefreshTokenLifetime);

        var access = effective.AccessTokenLifetime > TimeSpan.Zero ? effective.AccessTokenLifetime : _options.AccessTokenLifetime;
        var refresh = effective.RefreshTokenLifetime > TimeSpan.Zero ? effective.RefreshTokenLifetime : _options.RefreshTokenLifetime;
        return (access, refresh);
    }
}
