using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// A learner's connection to their Google Calendar for study planning (owner decision G05,
/// 14 Oct 2026: read busy times only). One row per learner, keyed by user id, so reconnecting
/// updates the row rather than adding one.
///
/// <para>
/// <b>What is kept.</b> Only an encrypted refresh token and the connection's status. Event
/// titles, descriptions and attendees are never requested (the Google free/busy endpoint returns
/// time ranges only) and never stored; busy intervals are read on demand and held in a short
/// in-memory cache, not in the database. Disconnecting deletes the token and revokes it at Google.
/// </para>
/// </summary>
public class CompanionCalendarConnection
{
    [Key]
    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>Always <c>google</c> today.</summary>
    [MaxLength(16)]
    public string Provider { get; set; } = "google";

    [MaxLength(128)]
    public string CalendarId { get; set; } = "primary";

    [MaxLength(256)]
    public string? ConnectedEmail { get; set; }

    /// <summary>Scopes Google actually granted (space-separated).</summary>
    [MaxLength(1024)]
    public string? Scopes { get; set; }

    /// <summary>Encrypted with the runtime-settings protector; null once disconnected.</summary>
    [MaxLength(4096)]
    public string? RefreshTokenEncrypted { get; set; }

    public DateTimeOffset ConnectedAt { get; set; }

    public DateTimeOffset? DisconnectedAt { get; set; }

    public DateTimeOffset? LastCheckedAt { get; set; }

    [MaxLength(512)]
    public string? LastError { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
