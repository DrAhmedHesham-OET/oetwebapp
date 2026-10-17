using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The QR phone-handoff token (Paper-Based Writing, docs/WRITING-PAPER-BASED.md section 7).
///
/// <para>
/// Stateless and HMAC-signed, same shape as <c>ListeningConfirmTokenService</c>:
/// <c>{base64url(payload)}.{base64url(hmac)}</c>. It is bound to ONE attempt and ONE learner, has the
/// single scope <c>upload</c> and a short lifetime (admin setting, default 15 minutes). A holder can add, list and
/// remove pages of that attempt and nothing else: no case notes, no transcript, no result, no session.
/// </para>
/// </summary>
public sealed class WritingPaperHandoffTokens
{
    private const string Scope = "upload";
    private readonly byte[] _key;

    public WritingPaperHandoffTokens(IOptions<AuthTokenOptions> options)
    {
        var key = options.Value.AccessTokenSigningKey
            ?? throw new InvalidOperationException(
                "AuthTokens:AccessTokenSigningKey not configured — required for WritingPaperHandoffTokens.");
        // A separate derived key so a handoff token can never be replayed as another token type that shares the secret.
        _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("writing-paper-handoff.v1"));
    }

    public string Issue(Guid attemptId, string userId, DateTimeOffset expiresAt)
    {
        var payload = new Payload(attemptId.ToString("N"), userId, Scope, expiresAt.ToUnixTimeSeconds());
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        var sig = HMACSHA256.HashData(_key, json);
        return $"{Encode(json)}.{Encode(sig)}";
    }

    /// <summary>Validates signature, scope and expiry. The caller still checks the attempt itself.</summary>
    public bool TryValidate(string? token, DateTimeOffset now, out Guid attemptId, out string userId, out DateTimeOffset expiresAt)
    {
        attemptId = Guid.Empty;
        userId = string.Empty;
        expiresAt = default;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1024) return false;

        var parts = token.Split('.');
        if (parts.Length != 2) return false;

        byte[] payloadBytes;
        byte[] sigBytes;
        try
        {
            payloadBytes = Decode(parts[0]);
            sigBytes = Decode(parts[1]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(_key, payloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(expected, sigBytes)) return false;

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(payloadBytes);
        }
        catch (JsonException)
        {
            return false;
        }
        if (payload is null || payload.s != Scope) return false;
        if (!Guid.TryParseExact(payload.a, "N", out attemptId)) return false;
        if (string.IsNullOrWhiteSpace(payload.u)) return false;

        expiresAt = DateTimeOffset.FromUnixTimeSeconds(payload.e);
        if (now > expiresAt) return false;

        userId = payload.u;
        return true;
    }

    private static string Encode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }

    private sealed record Payload(string a, string u, string s, long e);
}
