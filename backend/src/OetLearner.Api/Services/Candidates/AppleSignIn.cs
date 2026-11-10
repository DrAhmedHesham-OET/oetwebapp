using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Candidates;

public sealed record AppleSignInSettings(bool Enabled, string? ClientId, string? TeamId, string? KeyId, string? PrivateKey)
{
    public bool Configured => Enabled
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(TeamId)
        && !string.IsNullOrWhiteSpace(KeyId)
        && !string.IsNullOrWhiteSpace(PrivateKey);
}

/// <summary>
/// Apple sign-in settings, encrypted with Data Protection in an <c>AdminTunables</c> row no tunable declares (same pattern as
/// <c>MarketingSecretStore</c>): never shown on the tunables page, the private key never returned by any endpoint, no migration.
/// Managed from Admin > Users > Candidate database > Sign-in providers.
/// </summary>
public sealed class AppleSignInStore(LearnerDbContext db, IDataProtectionProvider protection, TimeProvider clock)
{
    private const string Key = "auth.apple.settings";
    private const string Purpose = "Auth.Apple.Settings.v1";

    public async Task<AppleSignInSettings> GetAsync(CancellationToken ct)
    {
        var row = await db.AdminTunables.AsNoTracking().FirstOrDefaultAsync(t => t.Key == Key, ct);
        if (row is null || string.IsNullOrEmpty(row.ValueJson)) return new AppleSignInSettings(false, null, null, null, null);
        try
        {
            var json = protection.CreateProtector(Purpose).Unprotect(row.ValueJson);
            return JsonSerializer.Deserialize<AppleSignInSettings>(json) ?? new AppleSignInSettings(false, null, null, null, null);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // A value written under a lost key ring reads as "not set": the Apple button hides and email sign-up keeps working.
            return new AppleSignInSettings(false, null, null, null, null);
        }
    }

    public async Task SaveAsync(AppleSignInSettings settings, string actorName, CancellationToken ct)
    {
        var protectedValue = protection.CreateProtector(Purpose).Protect(JsonSerializer.Serialize(settings));
        var row = await db.AdminTunables.FirstOrDefaultAsync(t => t.Key == Key, ct);
        if (row is null)
        {
            row = new AdminTunable { Key = Key };
            db.AdminTunables.Add(row);
        }
        row.ValueJson = protectedValue;
        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedBy = actorName;
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Sign in with Apple, code flow: Apple posts the code back, the client secret is an ES256 JWT signed with the private key.</summary>
public sealed class AppleIdentityClient(HttpClient http, TimeProvider clock)
{
    private const string Issuer = "https://appleid.apple.com";

    public static Uri BuildAuthorizationUri(AppleSignInSettings settings, string state, string redirectUri, string? nonce = null)
        => new(QueryHelpers.AddQueryString($"{Issuer}/auth/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            // Apple refuses a GET callback when name or email is requested.
            ["response_mode"] = "form_post",
            ["scope"] = "name email",
            ["state"] = state,
            ["nonce"] = nonce,
        }));

    public async Task<ExternalIdentityProfile> ExchangeCodeAsync(
        AppleSignInSettings settings, string code, string redirectUri, string? userJson, CancellationToken ct,
        string? expectedNonce = null, bool requireNonce = false)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw ApiException.Validation("external_auth_code_required", "The external sign-in code is missing.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Issuer}/auth/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = settings.ClientId!,
                ["client_secret"] = BuildClientSecret(settings),
                ["code"] = code,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = redirectUri,
            }),
        };
        using var response = await http.SendAsync(request, ct);
        var content = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw ApiException.Validation("external_auth_token_exchange_failed", "The apple sign-in token exchange failed.");
        }

        using var token = JsonDocument.Parse(content);
        var idToken = token.RootElement.TryGetProperty("id_token", out var value) ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(idToken))
        {
            throw ApiException.Validation("external_auth_profile_failed", "Apple did not return an identity token.");
        }

        var (subject, email, emailVerified) = ReadIdentityToken(idToken, settings.ClientId!);
        ExternalAuthNonce.Verify(idToken, expectedNonce, requireNonce);
        var (firstName, lastName) = ReadUserName(userJson);
        return new ExternalIdentityProfile(
            ExternalAuthProviders.Apple,
            subject,
            email,
            firstName,
            lastName,
            $"{firstName} {lastName}".Trim(),
            emailVerified);
    }

    private string BuildClientSecret(AppleSignInSettings settings)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["alg"] = "ES256", ["kid"] = settings.KeyId! });
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = settings.TeamId!,
            ["iat"] = now,
            ["exp"] = now + 300,
            ["aud"] = Issuer,
            ["sub"] = settings.ClientId!,
        });
        var signingInput = $"{WebEncoders.Base64UrlEncode(header)}.{WebEncoders.Base64UrlEncode(payload)}";

        using var key = ECDsa.Create();
        key.ImportFromPem(settings.PrivateKey!);
        // ES256 in a JWT needs the fixed-length r||s form, which is what SignData returns by default.
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256);
        return $"{signingInput}.{WebEncoders.Base64UrlEncode(signature)}";
    }

    // The token came straight from Apple's token endpoint over TLS against our client secret (OIDC Core 3.1.3.7), so issuer, audience
    // and expiry are checked here and the signature does not need a second network fetch of Apple's keys.
    private (string Subject, string Email, bool EmailVerified) ReadIdentityToken(string idToken, string clientId)
    {
        var parts = idToken.Split('.');
        if (parts.Length != 3)
        {
            throw ApiException.Validation("external_auth_profile_failed", "Apple returned an invalid identity token.");
        }

        using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
        var root = payload.RootElement;
        var issuer = root.TryGetProperty("iss", out var iss) ? iss.GetString() : null;
        var audience = root.TryGetProperty("aud", out var aud) ? aud.GetString() : null;
        var expires = root.TryGetProperty("exp", out var exp) ? exp.GetInt64() : 0;
        var subject = root.TryGetProperty("sub", out var sub) ? sub.GetString() : null;
        var email = root.TryGetProperty("email", out var mail) ? mail.GetString() : null;
        if (!string.Equals(issuer, Issuer, StringComparison.Ordinal)
            || !string.Equals(audience, clientId, StringComparison.Ordinal)
            || expires <= clock.GetUtcNow().ToUnixTimeSeconds()
            || string.IsNullOrWhiteSpace(subject)
            || string.IsNullOrWhiteSpace(email))
        {
            throw ApiException.Validation("external_auth_profile_failed", "Apple did not return a valid email profile.");
        }

        // Apple sends this claim as true or as the string "true".
        var verified = root.TryGetProperty("email_verified", out var flag)
            && (flag.ValueKind == JsonValueKind.True
                || (flag.ValueKind == JsonValueKind.String && string.Equals(flag.GetString(), "true", StringComparison.OrdinalIgnoreCase)));
        return (subject!, email!, verified);
    }

    /// <summary>Apple sends the name once, on the first authorisation only, in an unsigned form field: a default for the name fields, nothing more.</summary>
    private static (string? FirstName, string? LastName) ReadUserName(string? userJson)
    {
        if (string.IsNullOrWhiteSpace(userJson)) return (null, null);
        try
        {
            using var document = JsonDocument.Parse(userJson);
            if (!document.RootElement.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.Object) return (null, null);
            var first = name.TryGetProperty("firstName", out var f) ? f.GetString() : null;
            var last = name.TryGetProperty("lastName", out var l) ? l.GetString() : null;
            return (first, last);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
