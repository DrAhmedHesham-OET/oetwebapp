using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace OetLearner.Api.Services;

public sealed class ExternalAuthTicketService(IDataProtectionProvider dataProtectionProvider)
{
    private readonly ITimeLimitedDataProtector _stateProtector = dataProtectionProvider
        .CreateProtector("ExternalAuth.State")
        .ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _exchangeProtector = dataProtectionProvider
        .CreateProtector("ExternalAuth.Exchange")
        .ToTimeLimitedDataProtector();

    private readonly ITimeLimitedDataProtector _registrationProtector = dataProtectionProvider
        .CreateProtector("ExternalAuth.Registration")
        .ToTimeLimitedDataProtector();

    /// <param name="codeChallenge">PKCE S256 challenge of a native app (mobile or desktop). The matching verifier never leaves the device.</param>
    /// <param name="nonce">Random value the provider echoes in its ID token, so a response cannot be replayed into another sign-in.</param>
    public string CreateStateToken(string provider, string? nextPath, string? platform, string? codeChallenge = null, string? nonce = null)
        => Protect(
            _stateProtector,
            new ExternalAuthStateTicket(provider, NormalizeNextPath(nextPath), NormalizePlatform(platform), NormalizeCodeChallenge(codeChallenge), nonce),
            lifetime: TimeSpan.FromMinutes(10));

    public ExternalAuthStateTicket ReadStateToken(string provider, string token)
    {
        var ticket = Unprotect<ExternalAuthStateTicket>(_stateProtector, token, "invalid_external_auth_state");
        if (!string.Equals(ticket.Provider, provider, StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Validation("invalid_external_auth_state", "The external sign-in state is invalid.");
        }

        return ticket with { NextPath = NormalizeNextPath(ticket.NextPath) };
    }

    /// <summary>Null when the state is missing or invalid, so a provider error can still be routed back to the right client.</summary>
    public ExternalAuthStateTicket? TryReadStateToken(string provider, string? token)
    {
        try
        {
            return ReadStateToken(provider, token ?? string.Empty);
        }
        catch (ApiException)
        {
            return null;
        }
    }

    public static bool IsNativePlatform(string? platform)
        => NormalizePlatform(platform) is not null;

    public string CreateAuthenticatedExchangeToken(string provider, string accountId, string? nextPath, bool emailVerified, string? codeChallenge = null)
        => Protect(
            _exchangeProtector,
            new ExternalAuthExchangeTicket(
                provider,
                Kind: ExternalAuthExchangeKinds.Authenticated,
                AccountId: accountId,
                ProviderSubject: null,
                Email: null,
                FirstName: null,
                LastName: null,
                NextPath: NormalizeNextPath(nextPath),
                EmailVerified: emailVerified,
                CodeChallenge: codeChallenge),
            lifetime: TimeSpan.FromMinutes(10));

    public string CreateRegistrationExchangeToken(
        string provider,
        string providerSubject,
        string email,
        string? firstName,
        string? lastName,
        string? nextPath,
        bool emailVerified,
        string? codeChallenge = null)
        => Protect(
            _exchangeProtector,
            new ExternalAuthExchangeTicket(
                provider,
                Kind: ExternalAuthExchangeKinds.RegistrationRequired,
                AccountId: null,
                ProviderSubject: providerSubject,
                Email: email,
                FirstName: firstName,
                LastName: lastName,
                NextPath: NormalizeNextPath(nextPath),
                EmailVerified: emailVerified,
                CodeChallenge: codeChallenge),
            lifetime: TimeSpan.FromMinutes(10));

    /// <summary>RFC 7636 S256: base64url(SHA-256(verifier)) must equal the challenge the sign-in started with.</summary>
    public static bool CodeVerifierMatches(string codeChallenge, string? codeVerifier)
    {
        if (string.IsNullOrEmpty(codeVerifier) || codeVerifier.Length is < 43 or > 128)
        {
            return false;
        }

        var computed = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(computed), Encoding.ASCII.GetBytes(codeChallenge));
    }

    public ExternalAuthExchangeTicket ReadExchangeToken(string provider, string token)
    {
        var ticket = Unprotect<ExternalAuthExchangeTicket>(_exchangeProtector, token, "invalid_external_exchange_token");
        if (!string.Equals(ticket.Provider, provider, StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Validation("invalid_external_exchange_token", "The external exchange token is invalid.");
        }

        return ticket with { NextPath = NormalizeNextPath(ticket.NextPath) };
    }

    public string CreateRegistrationToken(
        string provider,
        string providerSubject,
        string email,
        string? firstName,
        string? lastName,
        string? nextPath)
        => Protect(
            _registrationProtector,
            new ExternalRegistrationTicket(
                provider,
                providerSubject,
                email,
                firstName,
                lastName,
                NormalizeNextPath(nextPath)),
            lifetime: TimeSpan.FromMinutes(30));

    public ExternalRegistrationTicket ReadRegistrationToken(string token)
    {
        var ticket = Unprotect<ExternalRegistrationTicket>(
            _registrationProtector,
            token,
            "invalid_external_registration_token");

        return ticket with { NextPath = NormalizeNextPath(ticket.NextPath) };
    }

    private static string? NormalizeNextPath(string? nextPath)
        => !string.IsNullOrWhiteSpace(nextPath)
           && nextPath.StartsWith("/", StringComparison.Ordinal)
           && !nextPath.StartsWith("//", StringComparison.Ordinal)
            ? nextPath
            : null;

    // "desktop" = the Windows/macOS shell, "mobile" = the Android/iOS app. Both leave for the system browser and come back by deep link.
    private static string? NormalizePlatform(string? platform)
        => platform?.Trim().ToLowerInvariant() switch
        {
            "desktop" => "desktop",
            "mobile" => "mobile",
            _ => null,
        };

    // SHA-256 in base64url without padding is exactly 43 characters.
    private static string? NormalizeCodeChallenge(string? codeChallenge)
    {
        if (string.IsNullOrWhiteSpace(codeChallenge))
        {
            return null;
        }

        var value = codeChallenge.Trim();
        if (value.Length != 43 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw ApiException.Validation("external_auth_pkce_invalid", "The sign-in request is not valid.");
        }

        return value;
    }

    private static string Protect<T>(ITimeLimitedDataProtector protector, T ticket, TimeSpan lifetime)
    {
        var json = JsonSupport.Serialize(ticket);
        var protectedPayload = protector.Protect(json, lifetime);
        return WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(protectedPayload));
    }

    private static T Unprotect<T>(ITimeLimitedDataProtector protector, string token, string errorCode)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw ApiException.Validation(errorCode, "The external authentication token is missing.");
        }

        try
        {
            var protectedPayload = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
            var json = protector.Unprotect(protectedPayload);
            return JsonSupport.Deserialize<T>(json, fallback: default!)
                   ?? throw new InvalidOperationException("Protected ticket payload was empty.");
        }
        catch (ApiException)
        {
            throw;
        }
        catch
        {
            throw ApiException.Validation(errorCode, "The external authentication token is invalid or expired.");
        }
    }
}

public static class ExternalAuthExchangeKinds
{
    public const string Authenticated = "authenticated";
    public const string RegistrationRequired = "registration_required";
}

public sealed record ExternalAuthStateTicket(string Provider, string? NextPath, string? Platform, string? CodeChallenge = null, string? Nonce = null);

public static class ExternalAuthNonce
{
    public static string New() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// An ID token that came straight from the provider's token endpoint over TLS is trusted for its claims (OIDC Core 3.1.3.7).
    /// Its nonce must be the one this sign-in sent. A token without a nonce claim is refused only when <paramref name="require"/> is set (native sign-in).
    /// </summary>
    public static void Verify(string? idToken, string? expected, bool require)
    {
        if (string.IsNullOrEmpty(expected))
        {
            return;
        }

        string? actual = null;
        var parts = idToken?.Split('.');
        if (parts is { Length: 3 })
        {
            try
            {
                using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
                if (payload.RootElement.TryGetProperty("nonce", out var claim) && claim.ValueKind == JsonValueKind.String)
                {
                    actual = claim.GetString();
                }
            }
            catch (Exception exception) when (exception is JsonException or FormatException)
            {
                // Treated as "no nonce claim" below.
            }
        }

        var matches = actual is not null
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actual), Encoding.UTF8.GetBytes(expected));
        if (actual is null ? require : !matches)
        {
            throw ApiException.Validation("external_auth_nonce_mismatch", "The sign-in response did not match this sign-in request.");
        }
    }
}

public sealed record ExternalAuthExchangeTicket(
    string Provider,
    string Kind,
    string? AccountId,
    string? ProviderSubject,
    string? Email,
    string? FirstName,
    string? LastName,
    string? NextPath,
    // H4 (security): whether the upstream provider asserted email verification.
    // Defaults to false on deserialisation of older tokens.
    bool EmailVerified = false,
    // Native sign-in only: the exchange needs the PKCE verifier that started it, so a ticket caught by another app is useless.
    string? CodeChallenge = null);

public sealed record ExternalRegistrationTicket(
    string Provider,
    string ProviderSubject,
    string Email,
    string? FirstName,
    string? LastName,
    string? NextPath);
