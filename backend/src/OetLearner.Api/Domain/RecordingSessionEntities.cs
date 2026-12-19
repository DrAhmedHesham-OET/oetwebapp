using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>Machine-to-machine credential used by an external screen recorder to claim pending recording sessions.</summary>
[Index(nameof(Prefix), IsUnique = true)]
[Index(nameof(RevokedAt))]
public sealed class RecordingClient
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>Public lookup token prefix (e.g. "orc1_0123456789abcdef").</summary>
    [MaxLength(32)]
    public string Prefix { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    /// <summary>Hex-encoded SHA-256 of the 256-bit secret; plaintext is returned once on creation.</summary>
    [MaxLength(64)]
    public string SecretHash { get; set; } = default!;

    [MaxLength(64)]
    public string CreatedByAdminId { get; set; } = default!;

    [MaxLength(160)]
    public string CreatedByAdminName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    [MaxLength(64)]
    public string? RevokedByAdminId { get; set; }

    [MaxLength(160)]
    public string? RevokedByAdminName { get; set; }
}

/// <summary>Audited, expiring, revocable admin-issued recording session bound to a single account.</summary>
[Index(nameof(TargetAuthAccountId), nameof(StartedAt))]
[Index(nameof(TargetUserId), nameof(StartedAt))]
[Index(nameof(SessionFamilyId))]
[Index(nameof(ExpiresAt))]
public sealed class RecordingSession
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string TargetAuthAccountId { get; set; } = default!;

    [MaxLength(64)]
    public string TargetUserId { get; set; } = default!;

    [MaxLength(32)]
    public string TargetRole { get; set; } = default!;

    [MaxLength(256)]
    public string TargetEmail { get; set; } = default!;

    [MaxLength(256)]
    public string TargetDisplayName { get; set; } = default!;

    [MaxLength(64)]
    public string StartedByAdminId { get; set; } = default!;

    [MaxLength(160)]
    public string StartedByAdminName { get; set; } = default!;

    public DateTimeOffset StartedAt { get; set; }
    public int DurationMinutes { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>True when the target matched the admin-configured demo account allow-list or domain list.</summary>
    public bool IsDemoAccount { get; set; }

    /// <summary>True when an admin explicitly confirmed the warning for a non-demo (real) account.</summary>
    public bool RealAccountConfirmed { get; set; }

    [MaxLength(512)]
    public string? Note { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    [MaxLength(64)]
    public string? ClaimedByClientId { get; set; }

    [MaxLength(128)]
    public string? ClaimedByClientName { get; set; }

    [MaxLength(64)]
    public string? ClaimedIpAddress { get; set; }

    [MaxLength(256)]
    public string? ClaimedUserAgent { get; set; }

    public Guid? SessionFamilyId { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }

    [MaxLength(64)]
    public string? EndReason { get; set; }

    [MaxLength(64)]
    public string? RevokedByAdminId { get; set; }

    [MaxLength(160)]
    public string? RevokedByAdminName { get; set; }
}

public static class RecordingSessionEndReasons
{
    public const string Revoked = "revoked";
    public const string Expired = "expired";
    public const string SignedOut = "signed_out";
    public const string ClientEnded = "client_ended";
    public const string AccountSessionsRevoked = "account_sessions_revoked";
}

/// <summary>JWT claim names attached to every recording session access token.</summary>
public static class RecordingSessionClaims
{
    public const string IsRecording = "is_recording";
    public const string RecordingSessionId = "rec_sid";
}

/// <summary>
/// Format, generation and constant-time verification for recording-client bearer credentials
/// (<c>orc1_&lt;16-hex-id&gt;_&lt;43-base64url-secret&gt;</c>). No dot, so JwtBearer rejects it immediately.
/// </summary>
public static class RecordingTokenFormat
{
    public const string Prefix = "orc1";
    public const int ClientIdLength = 16;
    public const int SecretLength = 43;
    public const int MaxLength = 80;

    private static readonly byte[] DummyHash = SHA256.HashData(Encoding.ASCII.GetBytes("recording-client-dummy-secret-0000000000000"));

    public static bool LooksLikeRecordingClientToken(string? authorizationHeader)
    {
        if (string.IsNullOrEmpty(authorizationHeader)) return false;
        const string bearer = "Bearer ";
        if (!authorizationHeader.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return false;
        var token = authorizationHeader.AsSpan(bearer.Length).Trim();
        return token.StartsWith(Prefix + "_", StringComparison.Ordinal);
    }

    public static (string ClientId, string LookupPrefix, string RawToken, string SecretHashHex) Generate()
    {
        var clientId = Convert.ToHexString(RandomNumberGenerator.GetBytes(ClientIdLength / 2)).ToLowerInvariant();
        string secret;
        do
        {
            secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
        while (secret.Contains('_'));

        var lookupPrefix = $"{Prefix}_{clientId}";
        var rawToken = $"{lookupPrefix}_{secret}";
        return (clientId, lookupPrefix, rawToken, HashSecretHex(secret));
    }

    public static bool TryParse(string? authorizationHeader, out string lookupPrefix, out string secret)
    {
        lookupPrefix = string.Empty;
        secret = string.Empty;
        if (string.IsNullOrEmpty(authorizationHeader)) return false;

        const string bearer = "Bearer ";
        if (!authorizationHeader.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return false;

        var token = authorizationHeader[bearer.Length..].Trim();
        if (token.Length is 0 or > MaxLength) return false;

        var parts = token.Split('_');
        if (parts.Length != 3) return false;
        if (!string.Equals(parts[0], Prefix, StringComparison.Ordinal)) return false;
        if (!IsLowerHex(parts[1], ClientIdLength)) return false;
        if (!IsSecret(parts[2])) return false;

        lookupPrefix = $"{parts[0]}_{parts[1]}";
        secret = parts[2];
        return true;
    }

    public static string HashSecretHex(string secret)
        => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret))).ToLowerInvariant();

    public static bool VerifySecret(string secret, string? storedHashHex)
    {
        var candidate = SHA256.HashData(Encoding.ASCII.GetBytes(secret));
        var expected = DummyHash;
        if (!string.IsNullOrWhiteSpace(storedHashHex) && storedHashHex.Length == 64)
        {
            try
            {
                expected = Convert.FromHexString(storedHashHex);
            }
            catch (FormatException)
            {
                expected = DummyHash;
            }
        }

        return CryptographicOperations.FixedTimeEquals(candidate, expected) && !string.IsNullOrWhiteSpace(storedHashHex);
    }

    private static bool IsLowerHex(string value, int length)
    {
        if (value.Length != length) return false;
        foreach (var c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        }
        return true;
    }

    private static bool IsSecret(string value)
    {
        if (value.Length != SecretLength) return false;
        foreach (var c in value)
        {
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')) return false;
        }
        return true;
    }
}
