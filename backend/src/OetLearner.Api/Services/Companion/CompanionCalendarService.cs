using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Companion;

/// <summary>What the learner sees about their calendar connection. Never carries a token.</summary>
public sealed record CompanionCalendarStatus(
    bool Configured,
    bool Connected,
    string? ConnectedEmail,
    DateTimeOffset? ConnectedAt,
    DateTimeOffset? LastCheckedAt,
    string? LastError,
    /// <summary>True when the granted scopes include calendar.events, i.e. two-way sync can run.</summary>
    bool SyncEnabled,
    /// <summary>Connected, but granted before two-way sync existed — a reconnect is required.</summary>
    bool NeedsReconsent);

public sealed record CompanionCalendarConnectResult(string AuthorizationUrl, DateTimeOffset ExpiresAt);

/// <summary>
/// One two-way sync pass (owner decision G05, 14 Oct 2026: full two-way sync, reversing the
/// earlier busy-times-only boundary). Every count is reported so the learner and the operator can
/// see what actually happened; a refusal is never silently retried.
/// </summary>
public sealed record CompanionCalendarSyncResult(
    bool Connected,
    bool NeedsReconsent,
    int Pushed,
    int Updated,
    int RemovedByLearner,
    int MovedByLearner,
    int SkippedDeclined,
    string Note);

/// <summary>
/// The rule that turns a day's busy time into study capacity. Pure, so it is the one place the
/// numbers live. A day committed end to end (a shift, travel, an exam or leave) gives no study
/// time; a long busy day halves what the learner declared, matching the long-day-shift rule; and
/// study time never exceeds the waking hours left over.
/// </summary>
public static class CompanionCalendarCapacity
{
    /// <summary>Waking window the busy time is measured in: 06:00 to 22:00 local.</summary>
    public const int WindowStartHour = 6;
    public const int WindowEndHour = 22;
    public const int WindowMinutes = (WindowEndHour - WindowStartHour) * 60;

    /// <summary>Busy minutes in the window at or above which the day is closed for study.</summary>
    public static int ClosedDayBusyMinutes => OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarClosedDayBusyMinutes.Value;

    /// <summary>Busy minutes at or above which the declared capacity is halved.</summary>
    public static int LongDayBusyMinutes => OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarLongDayBusyMinutes.Value;

    public static int Apply(int declaredMinutes, int busyMinutes)
    {
        if (declaredMinutes <= 0 || busyMinutes <= 0) return Math.Max(0, declaredMinutes);
        if (busyMinutes >= ClosedDayBusyMinutes) return 0;
        var capacity = busyMinutes >= LongDayBusyMinutes ? declaredMinutes / 2 : declaredMinutes;
        return Math.Max(0, Math.Min(capacity, WindowMinutes - busyMinutes));
    }
}

/// <summary>
/// Learner Google Calendar for study planning (F-117).
///
/// <para>
/// <b>Two-way sync, per the owner's decision on 14 Oct 2026 (G05)</b>, which supersedes the earlier
/// busy-times-only boundary: the connection grants <c>calendar.events</c>, planned study sessions
/// are written into the learner's calendar, and what the learner then does with them is honoured —
/// a session they delete is never re-created, and one they move is recorded rather than fought.
/// </para>
///
/// <para>
/// The busy-time read (and the capacity rule built on it) is unchanged and still uses
/// <c>calendar.freebusy</c>. Only events this service created are ever read back: they are filtered
/// by the <c>oetUserId</c> private property it stamps on them, so a learner's own events are never
/// fetched, stored or surfaced.
/// </para>
/// </summary>
public interface ICompanionCalendarService
{
    Task<CompanionCalendarStatus> GetStatusAsync(string userId, CancellationToken ct);

    Task<CompanionCalendarConnectResult> BuildConnectUrlAsync(string userId, CancellationToken ct);

    /// <summary>True when <paramref name="state"/> was issued by a learner connect request.</summary>
    bool OwnsState(string state);

    Task CompleteCallbackAsync(string code, string state, CancellationToken ct);

    Task DisconnectAsync(string userId, CancellationToken ct);

    /// <summary>
    /// Busy minutes on <paramref name="date"/> inside the learner's waking window, in their own
    /// time zone. Zero when no calendar is connected, the date is beyond the horizon, or Google
    /// cannot be reached: a calendar problem must never block planning.
    /// </summary>
    Task<int> BusyMinutesOnAsync(string userId, DateOnly date, CancellationToken ct);

    /// <summary>
    /// Two-way sync of the learner's upcoming plan sessions with their Google Calendar: pushes what
    /// is not there, updates what moved on our side, and HONOURS what the learner changed — a
    /// session they deleted is never re-created, and one they moved is recorded, not fought.
    /// </summary>
    Task<CompanionCalendarSyncResult> SyncAsync(string userId, int days, CancellationToken ct);
}

public sealed class CompanionCalendarService(
    LearnerDbContext db,
    IHttpClientFactory httpClientFactory,
    IRuntimeSettingsProvider runtimeSettings,
    IDataProtectionProvider dataProtectionProvider,
    PlatformLinkService platformLinks,
    IMemoryCache cache,
    TimeProvider clock,
    ILogger<CompanionCalendarService> logger) : ICompanionCalendarService
{
    /// <summary>Read + write events: the scope that makes two-way sync possible.</summary>
    private const string EventsScope = "https://www.googleapis.com/auth/calendar.events";

    // `openid email` lets the learner see which Google account is connected; freebusy keeps the
    // existing capacity read working; calendar.events is the two-way sync grant. Google keeps a
    // per-request scope set, and the tutor calendar already has calendar.events on the consent
    // screen, so a learner needs no new Google configuration.
    private static readonly string[] Scopes =
    [
        "openid",
        "email",
        "https://www.googleapis.com/auth/calendar.freebusy",
        EventsScope,
    ];

    /// <summary>Days ahead of today whose busy time is read; later dates plan on declared availability.</summary>
    private static int HorizonDays => OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarHorizonDays.Value;

    private static TimeSpan CacheFor => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarCacheMinutes.Value);
    private static TimeSpan CacheFailureFor => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarFailureCacheMinutes.Value);

    private readonly IDataProtector _stateProtector =
        dataProtectionProvider.CreateProtector("Companion.CalendarOAuthState.v1");

    private HttpClient GoogleClient => httpClientFactory.CreateClient("GoogleCalendar");

    private static string CacheKey(string userId) => $"companion-calendar-busy:{userId}";

    // ── status ───────────────────────────────────────────────────────────────

    public async Task<CompanionCalendarStatus> GetStatusAsync(string userId, CancellationToken ct)
    {
        var settings = await runtimeSettings.GetAsync(ct);
        var configured = !string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientId)
            && !string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientSecret);

        var row = await db.CompanionCalendarConnections.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (row is null || row.DisconnectedAt is not null || row.RefreshTokenEncrypted is null)
            return new CompanionCalendarStatus(configured, false, null, null, null, null, false, false);

        // A connection made before two-way sync existed holds a freebusy-only token. It is still a
        // valid connection for capacity, so it is reported as connected-but-needs-reconsent rather
        // than broken: the learner reconnects once and sync turns on.
        var syncEnabled = row.Scopes is not null && row.Scopes.Contains(EventsScope, StringComparison.Ordinal);
        return new CompanionCalendarStatus(
            configured, true, row.ConnectedEmail, row.ConnectedAt, row.LastCheckedAt, row.LastError,
            syncEnabled, !syncEnabled);
    }

    // ── connect ──────────────────────────────────────────────────────────────

    public async Task<CompanionCalendarConnectResult> BuildConnectUrlAsync(string userId, CancellationToken ct)
    {
        var settings = await runtimeSettings.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientId)
            || string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientSecret))
        {
            throw ApiException.ServiceUnavailable(
                "google_calendar_not_configured",
                "Google Calendar is not configured for this environment.",
                retryable: false);
        }

        var expiresAt = clock.GetUtcNow().AddMinutes(10);
        var state = _stateProtector.Protect(JsonSerializer.Serialize(new LearnerCalendarState(userId, expiresAt)));
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = settings.OAuth.GoogleClientId,
            ["redirect_uri"] = BuildCallbackUrl(),
            ["response_type"] = "code",
            ["scope"] = string.Join(' ', Scopes),
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["include_granted_scopes"] = "true",
            ["state"] = state,
        };

        return new CompanionCalendarConnectResult(
            QueryHelpers.AddQueryString("https://accounts.google.com/o/oauth2/v2/auth", query),
            expiresAt);
    }

    public bool OwnsState(string state)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<LearnerCalendarState>(_stateProtector.Unprotect(state));
            return payload is not null && !string.IsNullOrWhiteSpace(payload.UserId);
        }
        catch (Exception)
        {
            // Not ours (a tutor's state is protected under a different purpose), or tampered.
            return false;
        }
    }

    public async Task CompleteCallbackAsync(string code, string state, CancellationToken ct)
    {
        LearnerCalendarState payload;
        try
        {
            payload = JsonSerializer.Deserialize<LearnerCalendarState>(_stateProtector.Unprotect(state))
                ?? throw new InvalidOperationException("empty state");
        }
        catch (Exception)
        {
            throw ApiException.Forbidden("calendar_oauth_state_invalid", "Invalid Google Calendar connection state.");
        }

        if (payload.ExpiresAt <= clock.GetUtcNow() || string.IsNullOrWhiteSpace(payload.UserId))
            throw ApiException.Forbidden("calendar_oauth_state_invalid", "The Google Calendar connection request expired. Please try again.");

        var settings = await runtimeSettings.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientId)
            || string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientSecret))
        {
            throw ApiException.ServiceUnavailable(
                "google_calendar_not_configured",
                "Google Calendar is not configured for this environment.",
                retryable: false);
        }

        var token = await ExchangeCodeAsync(
            code, settings.OAuth.GoogleClientId!, settings.OAuth.GoogleClientSecret!, ct);

        var row = await db.CompanionCalendarConnections.FirstOrDefaultAsync(c => c.UserId == payload.UserId, ct);
        if (string.IsNullOrWhiteSpace(token.RefreshToken) && string.IsNullOrWhiteSpace(row?.RefreshTokenEncrypted))
        {
            throw ApiException.Conflict(
                "calendar_refresh_token_missing",
                "Google did not return offline calendar access. Please reconnect and approve it.");
        }

        var now = clock.GetUtcNow();
        if (row is null)
        {
            row = new CompanionCalendarConnection { UserId = payload.UserId, ConnectedAt = now };
            db.CompanionCalendarConnections.Add(row);
        }

        row.Provider = "google";
        row.CalendarId = "primary";
        row.ConnectedEmail = await TryGetEmailAsync(token.AccessToken, ct) ?? row.ConnectedEmail;
        row.Scopes = Truncate(token.Scope ?? string.Join(' ', Scopes), 1024);
        row.DisconnectedAt = null;
        row.LastError = null;
        row.ConnectedAt = now;
        row.UpdatedAt = now;
        if (!string.IsNullOrWhiteSpace(token.RefreshToken))
            row.RefreshTokenEncrypted = runtimeSettings.Protect(token.RefreshToken!);

        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey(payload.UserId));
    }

    // ── disconnect ───────────────────────────────────────────────────────────

    public async Task DisconnectAsync(string userId, CancellationToken ct)
    {
        cache.Remove(CacheKey(userId));
        var row = await db.CompanionCalendarConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (row is null) return;

        var refreshToken = runtimeSettings.Unprotect(row.RefreshTokenEncrypted);
        row.RefreshTokenEncrypted = null;
        row.DisconnectedAt = clock.GetUtcNow();
        row.UpdatedAt = row.DisconnectedAt.Value;
        await db.SaveChangesAsync(ct);

        // Best effort: the stored token is already gone, so a Google outage cannot leave access behind.
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/revoke")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken }),
                };
                using var response = await GoogleClient.SendAsync(request, ct);
                _ = response.StatusCode;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Google token revocation failed during calendar disconnect.");
            }
        }
    }

    // ── busy time ────────────────────────────────────────────────────────────

    private sealed record BusyWindow(
        bool Connected,
        DateOnly From,
        DateOnly To,
        string TimeZoneId,
        IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Intervals);

    public async Task<int> BusyMinutesOnAsync(string userId, DateOnly date, CancellationToken ct)
    {
        var window = await GetBusyWindowAsync(userId, ct);
        if (!window.Connected || date < window.From || date > window.To) return 0;

        var zone = ResolveZone(window.TimeZoneId);
        var localStart = date.ToDateTime(new TimeOnly(CompanionCalendarCapacity.WindowStartHour, 0));
        var localEnd = date.ToDateTime(new TimeOnly(CompanionCalendarCapacity.WindowEndHour, 0));
        var startUtc = ToUtc(localStart, zone);
        var endUtc = ToUtc(localEnd, zone);

        // Merge overlaps first so two overlapping meetings are not counted twice.
        var clipped = window.Intervals
            .Select(i => (Start: i.Start > startUtc ? i.Start : startUtc, End: i.End < endUtc ? i.End : endUtc))
            .Where(i => i.End > i.Start)
            .OrderBy(i => i.Start)
            .ToList();

        double minutes = 0;
        DateTimeOffset? runStart = null;
        DateTimeOffset runEnd = default;
        foreach (var interval in clipped)
        {
            if (runStart is null) { runStart = interval.Start; runEnd = interval.End; continue; }
            if (interval.Start <= runEnd)
            {
                if (interval.End > runEnd) runEnd = interval.End;
                continue;
            }

            minutes += (runEnd - runStart.Value).TotalMinutes;
            runStart = interval.Start;
            runEnd = interval.End;
        }

        if (runStart is not null) minutes += (runEnd - runStart.Value).TotalMinutes;
        return (int)Math.Round(minutes);
    }

    // ── two-way sync ─────────────────────────────────────────────────────────

    /// <summary>Where our own events are marked, so a learner's own events are never touched.</summary>
    private const string ItemProperty = "oetStudyPlanItemId";
    private const string UserProperty = "oetUserId";

    /// <summary>Local hour of day a planned session is placed at when pushed.</summary>
    private static int SessionHour => OetLearner.Api.Services.TunableConfig.Tunables.SamiCalendarSessionHour.Value;

    public async Task<CompanionCalendarSyncResult> SyncAsync(string userId, int days, CancellationToken ct)
    {
        var row = await db.CompanionCalendarConnections
            .FirstOrDefaultAsync(c => c.UserId == userId && c.DisconnectedAt == null && c.RefreshTokenEncrypted != null, ct);
        if (row is null)
        {
            return new CompanionCalendarSyncResult(false, false, 0, 0, 0, 0, 0,
                "No Google Calendar is connected, so there is nothing to sync.");
        }

        var syncEnabled = row.Scopes is not null && row.Scopes.Contains(EventsScope, StringComparison.Ordinal);
        if (!syncEnabled)
        {
            return new CompanionCalendarSyncResult(true, true, 0, 0, 0, 0, 0,
                "This calendar was connected before two-way sync existed, so it only grants busy-time "
                + "access. Reconnect once to allow the plan to be written to it.");
        }

        var horizon = Math.Clamp(days, 1, 30);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var zoneId = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Timezone)
            .FirstOrDefaultAsync(ct) ?? "UTC";
        var zone = ResolveZone(zoneId);

        var plan = await db.StudyPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.GeneratedAt)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(ct);
        if (plan is null)
        {
            return new CompanionCalendarSyncResult(true, false, 0, 0, 0, 0, 0,
                "There is no active study plan to sync yet.");
        }

        var from = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var to = from.AddDays(horizon);
        var items = await db.StudyPlanItems
            .Where(i => i.StudyPlanId == plan && i.DueDate >= from && i.DueDate <= to
                        && i.Status != StudyPlanItemStatus.Completed)
            .OrderBy(i => i.DueDate)
            .Take(60)
            .ToListAsync(ct);

        var accessToken = await RefreshAccessTokenAsync(row, ct);
        var pushed = 0; var updated = 0; var removed = 0; var skippedDeclined = 0;

        foreach (var item in items)
        {
            var tags = ReadTags(item.TagsJson);
            if (tags.TryGetValue("gcalDeclined", out var declined) && declined == "true")
            {
                // The learner deleted this session in Google. Honour it: never re-create it.
                skippedDeclined++;
                continue;
            }

            var start = ToUtc(item.DueDate.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromHours(SessionHour))), zone);
            var body = JsonSerializer.Serialize(BuildStudyEventBody(item, userId, start));

            if (tags.TryGetValue("gcal", out var eventId) && !string.IsNullOrWhiteSpace(eventId))
            {
                using var patch = new HttpRequestMessage(
                    HttpMethod.Patch, $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(row.CalendarId)}/events/{Uri.EscapeDataString(eventId)}");
                patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                patch.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                using var patchResponse = await GoogleClient.SendAsync(patch, ct);
                if (patchResponse.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
                {
                    // Deleted in Google between passes — same rule as an explicit decline.
                    tags["gcalDeclined"] = "true";
                    tags.Remove("gcal");
                    item.TagsJson = WriteTags(tags);
                    removed++;
                    continue;
                }
                if (patchResponse.IsSuccessStatusCode) { updated++; }
                continue;
            }

            using var insert = new HttpRequestMessage(
                HttpMethod.Post, $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(row.CalendarId)}/events");
            insert.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            insert.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var insertResponse = await GoogleClient.SendAsync(insert, ct);
            if (!insertResponse.IsSuccessStatusCode) continue;

            using var doc = JsonDocument.Parse(await insertResponse.Content.ReadAsStringAsync(ct));
            var createdId = ReadString(doc.RootElement, "id");
            if (string.IsNullOrWhiteSpace(createdId)) continue;
            tags["gcal"] = createdId!;
            tags.Remove("gcalDeclined");
            item.TagsJson = WriteTags(tags);
            pushed++;
        }

        // Honour moves: read back OUR events only (privateExtendedProperty keeps other events out)
        // and record a session the learner moved, plus one they deleted since the last pass.
        var moved = 0;
        try
        {
            var listed = await ListOurEventsAsync(userId, row, accessToken, from, to, ct);
            foreach (var item in items)
            {
                var tags = ReadTags(item.TagsJson);
                if (!tags.TryGetValue("gcal", out var eventId) || string.IsNullOrWhiteSpace(eventId)) continue;
                if (!listed.TryGetValue(eventId, out var startUtc))
                {
                    tags["gcalDeclined"] = "true";
                    tags.Remove("gcal");
                    item.TagsJson = WriteTags(tags);
                    removed++;
                    continue;
                }

                var ours = ToUtc(item.DueDate.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromHours(SessionHour))), zone);
                if (Math.Abs((startUtc - ours).TotalMinutes) >= 15)
                {
                    tags["gcalMovedTo"] = startUtc.UtcDateTime.ToString("O");
                    item.TagsJson = WriteTags(tags);
                    moved++;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Companion calendar sync could not read the learner's own events back.");
        }

        row.LastCheckedAt = clock.GetUtcNow();
        row.LastError = null;
        row.UpdatedAt = row.LastCheckedAt.Value;
        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey(userId));

        var note = pushed + updated + removed + moved + skippedDeclined == 0
            ? "Nothing to sync in this window — your plan has no upcoming sessions."
            : $"Pushed {pushed}, updated {updated}. You deleted {removed} in Google, and those stay deleted. "
              + (moved > 0 ? $"{moved} you moved are recorded at your new time. " : string.Empty)
              + "Your plan is never rewritten around your edits.";

        return new CompanionCalendarSyncResult(true, false, pushed, updated, removed, moved, skippedDeclined, note);
    }

    /// <summary>Our events only: filtered by the private property we stamp on them.</summary>
    private async Task<Dictionary<string, DateTimeOffset>> ListOurEventsAsync(
        string userId, CompanionCalendarConnection row, string accessToken, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var timeMin = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var timeMax = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var url = "https://www.googleapis.com/calendar/v3/calendars/"
            + Uri.EscapeDataString(row.CalendarId)
            + "/events?singleEvents=true&maxResults=250"
            + "&privateExtendedProperty=" + Uri.EscapeDataString($"{UserProperty}={userId}")
            + "&timeMin=" + Uri.EscapeDataString(timeMin.UtcDateTime.ToString("O"))
            + "&timeMax=" + Uri.EscapeDataString(timeMax.UtcDateTime.ToString("O"));

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await GoogleClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return [];

        var found = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return found;
        foreach (var ev in items.EnumerateArray())
        {
            var id = ReadString(ev, "id");
            if (string.IsNullOrWhiteSpace(id)) continue;
            // A cancelled event is a deletion the learner made.
            if (string.Equals(ReadString(ev, "status"), "cancelled", StringComparison.OrdinalIgnoreCase)) continue;
            if (ev.TryGetProperty("start", out var start) && TryReadTime(start, "dateTime", out var when))
                found[id!] = when;
        }
        return found;
    }

    private object BuildStudyEventBody(StudyPlanItem item, string userId, DateTimeOffset start) => new
    {
        summary = item.Title,
        description = "Study session from your OET plan. Move or delete it and the plan respects that — it will not be re-created.",
        start = new { dateTime = start.UtcDateTime.ToString("O"), timeZone = "UTC" },
        end = new { dateTime = start.AddMinutes(Math.Max(5, item.DurationMinutes)).UtcDateTime.ToString("O"), timeZone = "UTC" },
        transparency = "opaque",
        visibility = "private",
        extendedProperties = new
        {
            @private = new Dictionary<string, string>
            {
                [ItemProperty] = item.Id,
                [UserProperty] = userId,
            },
        },
    };

    /// <summary>Reads the item's tag bag, tolerating anything else that ever wrote to it.</summary>
    private static Dictionary<string, string> ReadTags(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            if (parsed is null) return new Dictionary<string, string>(StringComparer.Ordinal);
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in parsed)
            {
                tags[key] = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
            }
            return tags;
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static string WriteTags(Dictionary<string, string> tags)
        => JsonSerializer.Serialize(tags);

    private async Task<BusyWindow> GetBusyWindowAsync(string userId, CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey(userId), out BusyWindow? hit) && hit is not null) return hit;

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var notConnected = new BusyWindow(false, today, today, "UTC", []);

        var row = await db.CompanionCalendarConnections
            .FirstOrDefaultAsync(c => c.UserId == userId && c.DisconnectedAt == null && c.RefreshTokenEncrypted != null, ct);
        if (row is null)
        {
            cache.Set(CacheKey(userId), notConnected, CacheFor);
            return notConnected;
        }

        var zoneId = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Timezone)
            .FirstOrDefaultAsync(ct) ?? "UTC";

        // One read for the whole horizon (a day of slack either side covers every time zone).
        var rangeFrom = today.AddDays(-1);
        var rangeTo = today.AddDays(HorizonDays);
        try
        {
            var accessToken = await RefreshAccessTokenAsync(row, ct);
            var timeMin = new DateTimeOffset(rangeFrom.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var timeMax = new DateTimeOffset(rangeTo.AddDays(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/calendar/v3/freeBusy");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Content = new StringContent(
                JsonSerializer.Serialize(new
                {
                    timeMin = timeMin.UtcDateTime.ToString("O"),
                    timeMax = timeMax.UtcDateTime.ToString("O"),
                    timeZone = "UTC",
                    items = new[] { new { id = row.CalendarId } },
                }),
                System.Text.Encoding.UTF8,
                "application/json");

            using var response = await GoogleClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Google free-busy read failed: {(int)response.StatusCode}");

            var intervals = new List<(DateTimeOffset, DateTimeOffset)>();
            using (var doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.TryGetProperty("calendars", out var calendars)
                    && calendars.TryGetProperty(row.CalendarId, out var calendar)
                    && calendar.TryGetProperty("busy", out var busy)
                    && busy.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in busy.EnumerateArray())
                    {
                        if (TryReadTime(item, "start", out var start) && TryReadTime(item, "end", out var end) && end > start)
                            intervals.Add((start, end));
                    }
                }
            }

            row.LastCheckedAt = clock.GetUtcNow();
            row.LastError = null;
            row.UpdatedAt = row.LastCheckedAt.Value;
            await db.SaveChangesAsync(ct);

            var result = new BusyWindow(true, rangeFrom, rangeTo, zoneId, intervals);
            cache.Set(CacheKey(userId), result, CacheFor);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail open: planning continues on declared availability, and the learner sees the error.
            logger.LogWarning(ex, "Companion calendar busy-time read failed for a learner.");
            try
            {
                row.LastCheckedAt = clock.GetUtcNow();
                row.LastError = Truncate(ex.Message, 500);
                row.UpdatedAt = row.LastCheckedAt.Value;
                await db.SaveChangesAsync(ct);
            }
            catch (Exception saveEx) when (saveEx is not OperationCanceledException)
            {
                logger.LogDebug(saveEx, "Could not record the calendar read error.");
            }

            cache.Set(CacheKey(userId), notConnected, CacheFailureFor);
            return notConnected;
        }
    }

    // ── Google plumbing ──────────────────────────────────────────────────────

    private string BuildCallbackUrl()
        // The redirect URI the tutor calendar already registered with Google, so a learner connecting
        // needs no new configuration; the callback tells the two flows apart by their signed state.
        => platformLinks.BuildApiUrl("/v1/expert/private-speaking/calendar/google/callback");

    private async Task<GoogleToken> ExchangeCodeAsync(
        string code, string clientId, string clientSecret, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["redirect_uri"] = BuildCallbackUrl(),
                ["grant_type"] = "authorization_code",
            }),
        };
        using var response = await GoogleClient.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw ApiException.ServiceUnavailable(
                "google_calendar_token_exchange_failed",
                "Google Calendar authorization could not be completed.");
        }

        using var doc = JsonDocument.Parse(body);
        var access = ReadString(doc.RootElement, "access_token");
        if (string.IsNullOrWhiteSpace(access))
        {
            throw ApiException.ServiceUnavailable(
                "google_calendar_token_exchange_failed",
                "Google Calendar authorization could not be completed.");
        }

        return new GoogleToken(access!, ReadString(doc.RootElement, "refresh_token"), ReadString(doc.RootElement, "scope"));
    }

    private async Task<string> RefreshAccessTokenAsync(CompanionCalendarConnection row, CancellationToken ct)
    {
        var refreshToken = runtimeSettings.Unprotect(row.RefreshTokenEncrypted)
            ?? throw new InvalidOperationException("Google Calendar refresh token is unavailable.");
        var settings = await runtimeSettings.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientId)
            || string.IsNullOrWhiteSpace(settings.OAuth.GoogleClientSecret))
        {
            throw new InvalidOperationException("Google Calendar is not configured.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://oauth2.googleapis.com/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = settings.OAuth.GoogleClientId!,
                ["client_secret"] = settings.OAuth.GoogleClientSecret!,
                ["refresh_token"] = refreshToken,
                ["grant_type"] = "refresh_token",
            }),
        };
        using var response = await GoogleClient.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google Calendar token refresh failed: {(int)response.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        return ReadString(doc.RootElement, "access_token")
            ?? throw new InvalidOperationException("Google response did not include an access token.");
    }

    private async Task<string?> TryGetEmailAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await GoogleClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return Truncate(ReadString(doc.RootElement, "email"), 256);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Google userinfo lookup failed during learner calendar connect.");
            return null;
        }
    }

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(unspecified, zone), TimeSpan.Zero);
        }
        catch (ArgumentException)
        {
            // A wall-clock time that does not exist (the hour a DST change skips): read it as UTC.
            return new DateTimeOffset(unspecified, TimeSpan.Zero);
        }
    }

    private static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception) { return TimeZoneInfo.Utc; }
    }

    private static bool TryReadTime(JsonElement element, string name, out DateTimeOffset value)
    {
        value = default;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(property.GetString(), out value);
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string? Truncate(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];

    private sealed record LearnerCalendarState(string UserId, DateTimeOffset ExpiresAt);

    private sealed record GoogleToken(string AccessToken, string? RefreshToken, string? Scope);
}
