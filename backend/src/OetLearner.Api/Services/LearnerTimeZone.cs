using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

/// <summary>The learner's display time zone (an IANA id) and how it is kept: <c>auto</c> follows the device, <c>manual</c> is permanent.</summary>
public sealed record LearnerTimeZoneState(string TimeZone, string Mode);

/// <summary>
/// The ONE place a learner's time zone is read or changed (owner handover 2 Nov 2026, section 04).
///
/// <see cref="LearnerUser.Timezone"/> is the single source of truth: reminders, quiet hours, digests and the streak read it,
/// and the <see cref="NotificationPreference.Timezone"/> copy follows it. Instants stay UTC everywhere; this only decides which
/// calendar day and wall-clock time a candidate lives in.
///
/// Mode lives in <see cref="LearnerSettings.NotificationsJson"/> under <c>timeZoneMode</c> (no schema change; that blob is only
/// merged key by key, never rewritten wholesale): <c>auto</c> (the default) follows the device each time the app opens, so it
/// follows the candidate when they travel; <c>manual</c> is a permanent override that no device report can move. The first read of
/// an account that has no marker yet keeps an explicit choice made on the old Notifications page (a non-UTC zone on the
/// preference row that differs from the learner row) as <c>manual</c>, so nobody's earlier pick is lost.
/// </summary>
public static class LearnerTimeZone
{
    public const string ModeAuto = "auto";
    public const string ModeManual = "manual";
    public const string DefaultZone = "UTC";

    private const string ModeKey = "timeZoneMode";
    private const int MaxZoneIdLength = 64;
    private static readonly Regex ZoneIdShape = new("^[A-Za-z0-9_+\\-/]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The trimmed IANA id when this server knows the zone, otherwise null.</summary>
    public static string? Canonical(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmed = id.Trim();
        if (trimmed.Length > MaxZoneIdLength || !ZoneIdShape.IsMatch(trimmed))
        {
            return null;
        }

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(trimmed);
            return trimmed;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>The learner's stored zone and mode. Returns UTC / auto for an unknown learner.</summary>
    public static async Task<LearnerTimeZoneState> GetAsync(LearnerDbContext db, string userId, CancellationToken ct)
        => await ApplyAsync(db, userId, mode: null, timeZone: null, deviceTimeZone: null, ct);

    /// <summary>
    /// Changes the zone or mode, or just follows the device. <paramref name="mode"/> <c>manual</c> needs a valid
    /// <paramref name="timeZone"/> (or keeps the stored one when none is sent); <c>auto</c> adopts a valid
    /// <paramref name="deviceTimeZone"/>. With no <paramref name="mode"/> a device report only moves an <c>auto</c> account.
    /// A device zone this server does not know is ignored, so an unusual browser can never fail an app load.
    /// </summary>
    public static async Task<LearnerTimeZoneState> UpdateAsync(
        LearnerDbContext db,
        string userId,
        string? mode,
        string? timeZone,
        string? deviceTimeZone,
        CancellationToken ct)
        => await ApplyAsync(db, userId, mode, timeZone, deviceTimeZone, ct);

    /// <summary>The zone to cut study days and reminders in. A device report is adopted only while the account follows the device.</summary>
    public static async Task<string> ResolveAsync(LearnerDbContext db, string userId, string? deviceTimeZone, CancellationToken ct)
    {
        if (Canonical(deviceTimeZone) is null)
        {
            var stored = await db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.Timezone).FirstOrDefaultAsync(ct);
            return Canonical(stored) ?? DefaultZone;
        }

        try
        {
            return (await ApplyAsync(db, userId, mode: null, timeZone: null, deviceTimeZone, ct)).TimeZone;
        }
        catch (DbUpdateException)
        {
            // A concurrent request saved a zone first; fall back to whatever is stored now.
            db.ChangeTracker.Clear();
            var stored = await db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => user.Timezone).FirstOrDefaultAsync(ct);
            return Canonical(stored) ?? DefaultZone;
        }
    }

    private static async Task<LearnerTimeZoneState> ApplyAsync(
        LearnerDbContext db,
        string userId,
        string? mode,
        string? timeZone,
        string? deviceTimeZone,
        CancellationToken ct)
    {
        string? requestedMode = null;
        if (!string.IsNullOrWhiteSpace(mode))
        {
            requestedMode = mode.Trim().ToLowerInvariant();
            if (requestedMode is not (ModeAuto or ModeManual))
            {
                throw ApiException.Validation(
                    "invalid_time_zone_mode",
                    "Choose automatic or manual time zone mode.",
                    [new ApiFieldError("mode", "invalid_mode", "Use auto or manual.")]);
            }
        }

        var user = await db.Users.FirstOrDefaultAsync(existing => existing.Id == userId, ct);
        if (user is null)
        {
            return new LearnerTimeZoneState(DefaultZone, ModeAuto);
        }

        var settings = await db.Settings.FirstOrDefaultAsync(existing => existing.UserId == userId, ct);
        var values = JsonSupport.Deserialize(settings?.NotificationsJson, new Dictionary<string, object?>());
        var changed = false;

        var currentMode = ReadMode(values);
        if (currentMode is null)
        {
            // First time this account is seen by the new rules: an explicit zone picked on the old Notifications page stays.
            var preference = string.IsNullOrWhiteSpace(user.AuthAccountId)
                ? null
                : await db.NotificationPreferences.FirstOrDefaultAsync(existing => existing.AuthAccountId == user.AuthAccountId, ct);
            var legacy = Canonical(preference?.Timezone);
            if (legacy is not null
                && !string.Equals(legacy, DefaultZone, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(legacy, user.Timezone, StringComparison.OrdinalIgnoreCase))
            {
                user.Timezone = legacy;
                currentMode = ModeManual;
            }
            else
            {
                currentMode = ModeAuto;
            }

            changed = true;
        }

        var effectiveMode = requestedMode ?? currentMode;
        var storedZone = Canonical(user.Timezone) ?? DefaultZone;
        var nextZone = storedZone;

        if (effectiveMode == ModeManual)
        {
            if (!string.IsNullOrWhiteSpace(timeZone))
            {
                nextZone = Canonical(timeZone) ?? throw ApiException.Validation(
                    "invalid_time_zone",
                    "That time zone is not recognised. Choose one from the list.",
                    [new ApiFieldError("timeZone", "invalid_time_zone", "Use an IANA time zone such as Africa/Cairo.")]);
            }
        }
        else if (Canonical(deviceTimeZone) is { } device)
        {
            nextZone = device;
        }

        if (!string.Equals(nextZone, user.Timezone, StringComparison.Ordinal))
        {
            user.Timezone = nextZone;
            changed = true;
        }

        if (!string.Equals(effectiveMode, ReadMode(values), StringComparison.Ordinal))
        {
            values[ModeKey] = effectiveMode;
            changed = true;
        }

        if (changed)
        {
            if (settings is null)
            {
                settings = new LearnerSettings { Id = Guid.NewGuid(), UserId = userId };
                db.Settings.Add(settings);
            }

            settings.NotificationsJson = JsonSupport.Serialize(values);

            // The notification preference row keeps a copy for delivery code that has no learner row at hand; it always follows.
            if (!string.IsNullOrWhiteSpace(user.AuthAccountId))
            {
                var preference = await db.NotificationPreferences.FirstOrDefaultAsync(existing => existing.AuthAccountId == user.AuthAccountId, ct);
                if (preference is not null && !string.Equals(preference.Timezone, nextZone, StringComparison.Ordinal))
                {
                    preference.Timezone = nextZone;
                    preference.UpdatedAt = DateTimeOffset.UtcNow;
                }
            }

            await db.SaveChangesAsync(ct);
        }

        return new LearnerTimeZoneState(nextZone, effectiveMode);
    }

    private static string? ReadMode(IReadOnlyDictionary<string, object?> values)
    {
        if (!values.TryGetValue(ModeKey, out var raw) || raw is null)
        {
            return null;
        }

        var text = raw switch
        {
            string value => value,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };

        return string.Equals(text, ModeManual, StringComparison.OrdinalIgnoreCase) ? ModeManual
            : string.Equals(text, ModeAuto, StringComparison.OrdinalIgnoreCase) ? ModeAuto
            : null;
    }
}
