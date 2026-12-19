using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.VideoLibrary;

namespace OetLearner.Api.Services;

/// <summary>Admin-facing session/device management (Course Platform Security
/// Requirements §4.4) — targeted session revoke, trusted-device reset, and
/// immediate playback block for a single account. Every mutation here is
/// dual-logged: a <see cref="SecurityEvent"/> (the account's own security
/// history) plus an <see cref="AuditEvent"/> (the admin's action log), and
/// routes through <see cref="ISessionRevocationService"/>/
/// <see cref="ITrustedDeviceService"/> rather than touching
/// <see cref="Domain.RefreshTokenRecord"/>/<see cref="TrustedDevice"/> rows
/// directly, so playback-kill + push-notify + logging all happen together.</summary>
public sealed class AdminSecurityService(
    LearnerDbContext db,
    AdminService adminService,
    ISessionRevocationService sessionRevocationService,
    ITrustedDeviceService trustedDeviceService,
    IVideoPlaybackSessionService playbackSessions,
    ISecurityEventLogger securityEventLogger,
    OetLearner.Api.Services.Settings.IRuntimeSettingsProvider runtimeSettingsProvider)
{
    public async Task<IReadOnlyList<AdminSecuritySessionResponse>> GetSessionsAsync(string userId, CancellationToken ct)
    {
        var authAccountId = await adminService.ResolveAuthAccountIdAsync(userId, ct);
        if (authAccountId is null)
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow;
        return await db.RefreshTokenRecords.AsNoTracking()
            .Where(t => t.ApplicationUserAccountId == authAccountId && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.LastUsedAt ?? t.CreatedAt)
            .Take(20)
            .Select(t => new AdminSecuritySessionResponse(
                t.FamilyId, t.IpAddress, t.CountryCode,
                t.RecordingSessionId != null && string.IsNullOrWhiteSpace(t.DeviceInfo) ? "Recording session" : t.DeviceInfo,
                t.CreatedAt, t.LastUsedAt, t.ExpiresAt,
                t.DeviceId, t.Platform,
                t.RecordingSessionId != null, t.RecordingSessionId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AdminSecurityDeviceResponse>> GetDevicesAsync(string userId, CancellationToken ct)
    {
        var authAccountId = await adminService.ResolveAuthAccountIdAsync(userId, ct);
        if (authAccountId is null)
        {
            return [];
        }

        return await db.TrustedDevices.AsNoTracking()
            .Where(d => d.ApplicationUserAccountId == authAccountId)
            .OrderByDescending(d => d.TrustedAt)
            .Take(10)
            .Select(d => new AdminSecurityDeviceResponse(
                d.Id, d.DeviceId, d.DeviceName, d.Platform, d.TrustedAt, d.LastSeenAt, d.RevokedAt))
            .ToListAsync(ct);
    }

    public async Task<bool> RevokeSessionAsync(
        string adminId, string adminName, string userId, Guid familyId, CancellationToken ct)
    {
        var authAccountId = await RequireAuthAccountIdAsync(userId, ct);
        var revoked = await sessionRevocationService.RevokeFamilyAsync(authAccountId, familyId, "admin_revoke", ct);
        if (revoked)
        {
            await securityEventLogger.TryLogAsync(
                authAccountId, SecurityEventKinds.AdminSessionRevoked, sessionFamilyId: familyId, cancellationToken: ct);
            await LogAuditAsync(adminId, adminName, "Revoked Session", "User", userId,
                $"Revoked session family {familyId}.", ct);
        }
        return revoked;
    }

    public async Task ResetDeviceAsync(string adminId, string adminName, string userId, CancellationToken ct)
    {
        var authAccountId = await RequireAuthAccountIdAsync(userId, ct);
        await trustedDeviceService.ResetDeviceAsync(authAccountId, "admin_reset", ct);
        await securityEventLogger.TryLogAsync(authAccountId, SecurityEventKinds.AdminDeviceReset, cancellationToken: ct);
        await LogAuditAsync(adminId, adminName, "Reset Trusted Device", "User", userId,
            "Cleared the account's trusted device; next sign-in bootstraps a new one.", ct);
    }

    public async Task<bool> SetDeviceExemptionAsync(
        string adminId, string adminName, string userId, bool exempt, CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (learner is null)
        {
            throw ApiException.NotFound("user_not_found", "User not found.");
        }

        var authAccountId = learner.AuthAccountId;
        var emailToToggle = learner.Email?.Trim();
        if (string.IsNullOrWhiteSpace(emailToToggle) && authAccountId is not null)
        {
            var authAcc = await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == authAccountId, ct);
            emailToToggle = authAcc?.Email?.Trim();
        }

        if (string.IsNullOrWhiteSpace(emailToToggle))
        {
            throw ApiException.Validation("email_missing", "This user account does not have an email address.");
        }

        var normalizedEmail = AuthEmailAddress.NormalizeOrThrow(emailToToggle);

        // The list is one shared CSV: take the settings row lock (Postgres) for the whole read-modify-write so two concurrent
        // changes cannot overwrite each other (a lost add, or a withdrawn exemption coming back). Same lock as WithPresentationLockAsync.
        var ownsTx = db.Database.CurrentTransaction is null && !db.Database.IsInMemory();
        await using var tx = ownsTx ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockSettingsRowAsync(db, ct);

        var row = await db.RuntimeSettings.FirstOrDefaultAsync(ct)
            ?? new RuntimeSettingsRow { Id = "default" };

        var currentList = ParseDeviceExemptionList(row.SecurityDeviceVerificationExemptEmails);

        if (exempt)
        {
            if (!currentList.Contains(normalizedEmail, StringComparer.OrdinalIgnoreCase))
            {
                currentList.Add(normalizedEmail);
            }
        }
        else
        {
            currentList.RemoveAll(e => string.Equals(e, normalizedEmail, StringComparison.OrdinalIgnoreCase));
        }

        var updatedCsv = string.Join(',', currentList);
        if (updatedCsv.Length > DeviceExemptionMaxCharacters)
        {
            throw ApiException.Validation("device_exemption_list_full", "The device exemption list is full. Remove an account that no longer needs it, then try again.");
        }
        row.SecurityDeviceVerificationExemptEmails = updatedCsv.Length > 0 ? updatedCsv : null;

        if (db.Entry(row).State == EntityState.Detached)
        {
            db.RuntimeSettings.Add(row);
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }
        runtimeSettingsProvider.Invalidate();

        await LogAuditAsync(adminId, adminName, exempt ? "Granted Device Security Exemption" : "Revoked Device Security Exemption",
            "User", userId, $"Set 'Too Many Device Changes' security exemption to {exempt} for {normalizedEmail}.", ct);

        // A newly exempt account signs in fresh. The reset opens its own transaction, so it runs after the commit above (and after the
        // audit row, so a failure here never leaves a granted exemption without its audit event).
        if (exempt && authAccountId is not null)
        {
            await trustedDeviceService.ResetDeviceAsync(authAccountId, "admin_exemption_granted", ct);
        }

        return exempt;
    }

    /// <summary>The device exemption list is one comma-separated string in a varchar(2000) column. The whole-list save in
    /// <c>AdminRuntimeSettingsEndpoints.Apply.cs</c> enforces the same 2000.</summary>
    public const int DeviceExemptionMaxCharacters = 2000;

    /// <summary>Serialises writers of the settings row inside the current transaction (Postgres only; a no-op elsewhere).</summary>
    private static async Task LockSettingsRowAsync(LearnerDbContext db, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null
            || db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) != true)
        {
            return;
        }

        var lockedRowId = "default";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT \"Id\" FROM \"RuntimeSettings\" WHERE \"Id\" = {lockedRowId} FOR UPDATE",
            ct);
    }

    /// <summary>The stored list as upper-cased, distinct entries (the form this service and the settings save both write).</summary>
    internal static List<string> ParseDeviceExemptionList(string? csv)
        => (csv ?? string.Empty)
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();

    /// <summary>Removes the given addresses from the device exemption list and saves. Returns true when an entry was removed.
    /// Used by the permanent account delete, inside its transaction (so it cannot leave a standing exemption for an address that no
    /// longer has an account). A pure tightening: it never adds an entry. The caller invalidates the settings cache after its
    /// commit, exactly as <see cref="SetDeviceExemptionAsync"/> does after its save.</summary>
    internal static async Task<bool> RemoveFromDeviceExemptionListAsync(
        LearnerDbContext db, IEnumerable<string?> emails, CancellationToken ct)
    {
        var targets = emails
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
        if (targets.Count == 0)
        {
            return false;
        }

        // Most deletions are for accounts that are not on the list: look first without a lock, and take the row lock only when an entry must go.
        var stored = await db.RuntimeSettings.AsNoTracking().Select(r => r.SecurityDeviceVerificationExemptEmails).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(stored) || !ParseDeviceExemptionList(stored).Any(targets.Contains))
        {
            return false;
        }

        await LockSettingsRowAsync(db, ct);
        var row = await db.RuntimeSettings.FirstOrDefaultAsync(ct);
        if (row is null || string.IsNullOrWhiteSpace(row.SecurityDeviceVerificationExemptEmails))
        {
            return false;
        }

        var list = ParseDeviceExemptionList(row.SecurityDeviceVerificationExemptEmails);
        if (list.RemoveAll(e => targets.Contains(e)) == 0)
        {
            return false;
        }

        var csv = string.Join(',', list);
        row.SecurityDeviceVerificationExemptEmails = csv.Length > 0 ? csv : null;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task ClearDeviceCooldownAsync(
        string adminId, string adminName, string userId, CancellationToken ct)
    {
        var authAccountId = await RequireAuthAccountIdAsync(userId, ct);
        await trustedDeviceService.ResetDeviceAsync(authAccountId, "admin_clear_cooldown", ct);
        await securityEventLogger.TryLogAsync(authAccountId, SecurityEventKinds.AdminDeviceReset, cancellationToken: ct);
        await LogAuditAsync(adminId, adminName, "Cleared Device Cooldown", "User", userId,
            "Cleared active device change cooldown and reset trusted device for sign-in.", ct);
    }

    /// <summary>Playback sessions that are neither revoked nor expired, newest first, each flagged with whether it
    /// currently counts toward the learner's different-videos limit. Read-only.</summary>
    public async Task<IReadOnlyList<AdminPlaybackSessionResponse>> GetPlaybackSessionsAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var liveSince = now - VideoPlaybackSessionService.LiveWindow;
        var rows = await (
                from s in db.VideoPlaybackSessions.AsNoTracking()
                join v in db.LibraryVideos.AsNoTracking() on s.VideoId equals v.Id into videos
                from v in videos.DefaultIfEmpty()
                where s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now
                orderby s.IssuedAt descending
                select new { s.Id, s.VideoId, Title = v == null ? null : v.Title, s.Platform, s.DeviceId, s.IpAddress, s.IssuedAt, s.LastSeenAt, s.ExpiresAt })
            .Take(50)
            .ToListAsync(ct);
        return rows
            .Select(r => new AdminPlaybackSessionResponse(
                r.Id, r.VideoId, r.Title, r.Platform, r.DeviceId, r.IpAddress, r.IssuedAt, r.LastSeenAt, r.ExpiresAt,
                (r.LastSeenAt ?? r.IssuedAt) >= liveSince))
            .ToList();
    }

    /// <summary>Clears every video playback session of one learner. Touches only <c>VideoPlaybackSessions</c>: the
    /// learner's subscription, entitlements, progress and sign-in are unchanged, and the next Play starts a fresh session.</summary>
    public async Task<int> BlockPlaybackAsync(string adminId, string adminName, string userId, CancellationToken ct)
    {
        var authAccountId = await adminService.ResolveAuthAccountIdAsync(userId, ct);
        var revoked = await playbackSessions.RevokeAllForUserAsync(userId, ct);
        if (authAccountId is not null)
        {
            await securityEventLogger.TryLogAsync(
                authAccountId, SecurityEventKinds.AdminPlaybackBlocked, details: new { revoked }, cancellationToken: ct);
        }
        await LogAuditAsync(adminId, adminName, "Reset Video Playback Sessions", "User", userId,
            $"Cleared {revoked} active playback session(s).", ct);
        return revoked;
    }

    public async Task<AdminDeviceLimitUpdateResponse> SetCandidateDeviceLimitAsync(
        string adminId, string adminName, string userId, int? maxDevices, CancellationToken ct)
    {
        if (maxDevices is < 1 or > TrustedDeviceService.MaxAllowedDevicesOverride)
        {
            throw ApiException.Validation(
                "invalid_device_limit",
                $"The approved-device limit must be between 1 and {TrustedDeviceService.MaxAllowedDevicesOverride}, or left at default.");
        }

        var authAccountId = await RequireAuthAccountIdAsync(userId, ct);
        var account = await db.ApplicationUserAccounts.FirstOrDefaultAsync(a => a.Id == authAccountId, ct);
        if (account is null)
        {
            throw ApiException.NotFound("user_not_found", "User account not found.");
        }

        var previousOverride = account.MaxDevicesOverride;
        account.MaxDevicesOverride = maxDevices;
        account.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var effectiveMaxDevices = await trustedDeviceService.GetEffectiveMaxDevicesAsync(authAccountId, CancellationToken.None);
        var revokedDevices = await trustedDeviceService.EnforceDeviceLimitAsync(authAccountId, effectiveMaxDevices, CancellationToken.None);
        await securityEventLogger.TryLogAsync(
            authAccountId,
            SecurityEventKinds.AdminDeviceLimitOverride,
            details: new
            {
                previousOverride,
                maxDevices,
                effectiveMaxDevices,
                revokedDevices,
            },
            cancellationToken: CancellationToken.None);
        await LogAuditAsync(adminId, adminName, "Updated Candidate Device Limit", "User", userId,
            $"Updated approved client-identity limit override from {previousOverride?.ToString() ?? "default"} to {maxDevices?.ToString() ?? "default"}. Effective limit: {effectiveMaxDevices}; revoked devices: {revokedDevices}.", CancellationToken.None);

        return new AdminDeviceLimitUpdateResponse(maxDevices, effectiveMaxDevices, revokedDevices);
    }

    public async Task<bool> RevokeDeviceAsync(
        string adminId, string adminName, string userId, Guid deviceId, CancellationToken ct)
    {
        var authAccountId = await RequireAuthAccountIdAsync(userId, ct);
        var device = await db.TrustedDevices.FirstOrDefaultAsync(
            d => d.ApplicationUserAccountId == authAccountId && d.Id == deviceId, ct);
        if (device is null)
        {
            return false;
        }

        device.RevokedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(CancellationToken.None);

        var revokedSessions = await sessionRevocationService.RevokeDeviceFamiliesAsync(
            authAccountId, device.DeviceId, "admin_device_revoke", CancellationToken.None);

        await securityEventLogger.TryLogAsync(
            authAccountId,
            SecurityEventKinds.DeviceRevoked,
            deviceId: device.DeviceId,
            details: new { reason = "admin_device_revoke", revokedSessions },
            cancellationToken: CancellationToken.None);
        await LogAuditAsync(adminId, adminName, "Revoked Device", "User", userId,
            $"Revoked registered device {device.DeviceName ?? device.DeviceId}; revoked {revokedSessions} associated session family(ies).", CancellationToken.None);

        return true;
    }

    private async Task<string> RequireAuthAccountIdAsync(string userId, CancellationToken ct)
        => await adminService.ResolveAuthAccountIdAsync(userId, ct)
           ?? throw ApiException.Validation("auth_account_missing", "This user does not have an authentication account.");

    private async Task LogAuditAsync(
        string actorId, string actorName, string action, string resourceType, string? resourceId, string? details, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = actorId,
            ActorAuthAccountId = actorId,
            ActorName = actorName,
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Details = details,
        });
        await db.SaveChangesAsync(ct);
    }
}

public sealed record AdminSecuritySessionResponse(
    Guid FamilyId,
    string? IpAddress,
    string? CountryCode,
    string? DeviceInfo,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset ExpiresAt,
    string? DeviceId,
    string? Platform,
    bool IsRecording = false,
    Guid? RecordingSessionId = null);

public sealed record AdminPlaybackSessionResponse(
    string Id,
    string VideoId,
    string? VideoTitle,
    string Platform,
    string? DeviceId,
    string? IpAddress,
    DateTimeOffset IssuedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset ExpiresAt,
    bool CountsTowardLimit);

public sealed record AdminDeviceLimitUpdateResponse(
    int? MaxDevices,
    int EffectiveMaxDevices,
    int RevokedDevices);

public sealed record AdminSecurityDeviceResponse(
    Guid Id,
    string DeviceId,
    string? DeviceName,
    string? Platform,
    DateTimeOffset TrustedAt,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset? RevokedAt);
