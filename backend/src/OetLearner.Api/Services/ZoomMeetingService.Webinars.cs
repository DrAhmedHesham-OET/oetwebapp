using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services;

/// <summary>
/// Zoom calls used by the Webinars module (owner brief 21 Nov 2026): Zoom Meetings AND Zoom Webinars, native registrants with
/// personal join links, schedule updates, past instances (occurrence mapping) and participant reports (attendance evidence).
/// Same Server-to-Server OAuth token and admin-stored credentials as the rest of this class; nothing reaches the browser.
/// </summary>
public sealed partial class ZoomMeetingService
{
    private static string ZoomPath(string eventType) => eventType == WebinarZoomEventTypes.Webinar ? "webinars" : "meetings";

    /// <summary>True when credentials exist (or the admin-enabled sandbox stands in for them).</summary>
    public async Task<(bool Ready, bool Sandbox, string? Reason)> GetWebinarReadinessAsync(CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        if (!settings.Enabled) return (false, false, "Zoom integration is switched off in Admin > Settings > Zoom.");
        if (settings.AllowSandboxFallback && string.IsNullOrEmpty(settings.ClientId)) return (true, true, "Zoom sandbox mode: no real Zoom calls are made.");
        if (string.IsNullOrWhiteSpace(settings.AccountId) || string.IsNullOrWhiteSpace(settings.ClientId) || string.IsNullOrWhiteSpace(settings.ClientSecret))
        {
            return (false, false, "Zoom Server-to-Server OAuth credentials (account id, client id, client secret) are not set in Admin > Settings > Zoom.");
        }

        return (true, false, null);
    }

    public async Task<string?> GetDefaultHostUserIdAsync(CancellationToken ct) => (await GetSettingsAsync(ct)).HostUserId;

    /// <summary>
    /// Reads the Zoom host's own profile and meeting settings (account email, licence type, meeting capacity) so an admin can see
    /// which Zoom account the website is really connected to. Two read-only calls; each part fails on its own (for example when the
    /// Zoom app lacks the user:read scope) and says so, so one missing scope never hides the rest.
    /// </summary>
    public async Task<ZoomHostAccount> GetHostAccountAsync(string hostUserId, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return new ZoomHostAccount(hostUserId, null, null, null, null, null, null, null, "Zoom sandbox mode: no real Zoom account is connected.", null);

        var id = Uri.EscapeDataString(hostUserId);
        string? email = null, name = null, status = null, role = null, userError = null;
        int? userType = null;
        string? accountId = null;
        try
        {
            using var response = await client.GetAsync($"{settings.ApiBaseUrl}/users/{id}", ct);
            using var document = JsonDocument.Parse(await ReadOrThrowAsync(response, "read the Zoom host account", ct));
            var root = document.RootElement;
            email = ReadString(root, "email");
            name = string.Join(' ', new[] { ReadString(root, "first_name"), ReadString(root, "last_name") }.Where(s => !string.IsNullOrWhiteSpace(s)));
            status = ReadString(root, "status");
            role = ReadString(root, "role_name");
            accountId = ReadString(root, "account_id");
            userType = int.TryParse(ReadString(root, "type"), out var t) ? t : null;
        }
        catch (ZoomApiException ex)
        {
            userError = ex.Message;
        }

        int? capacity = null;
        string? settingsError = null;
        try
        {
            using var response = await client.GetAsync($"{settings.ApiBaseUrl}/users/{id}/settings", ct);
            using var document = JsonDocument.Parse(await ReadOrThrowAsync(response, "read the Zoom host's meeting settings", ct));
            if (document.RootElement.TryGetProperty("feature", out var feature) && int.TryParse(ReadString(feature, "meeting_capacity"), out var c)) capacity = c;
        }
        catch (ZoomApiException ex)
        {
            settingsError = ex.Message;
        }

        return new ZoomHostAccount(hostUserId, email, string.IsNullOrWhiteSpace(name) ? null : name, status, role, userType, capacity,
            string.IsNullOrWhiteSpace(accountId) || accountId.Length < 4 ? null : "..." + accountId[^4..], userError, settingsError);
    }

    public async Task<ZoomEventInfo> CreateWebinarEventAsync(
        string eventType, string? hostUserId, string topic, DateTimeOffset startUtc, int durationMinutes, string timeZoneId, string? agenda, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox)
        {
            var id = (990_000_000_000L + Random.Shared.Next(100_000, 999_999)).ToString(CultureInfo.InvariantCulture);
            return new ZoomEventInfo(id, topic, startUtc, durationMinutes, timeZoneId, $"https://zoom.us/j/{id}", 0, null, []);
        }

        var host = hostUserId;
        if (string.IsNullOrWhiteSpace(host)) host = settings.HostUserId;
        if (string.IsNullOrWhiteSpace(host)) throw new ZoomApiException(0, null, "No Zoom host is set: enter a host user (id or email) on the event or in Admin > Settings > Zoom.", transient: false);

        object payload = eventType == WebinarZoomEventTypes.Webinar
            ? new
            {
                topic = Clip(topic, 200),
                type = 5,
                start_time = startUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                duration = durationMinutes,
                timezone = timeZoneId,
                agenda = Clip(agenda, 2000),
                settings = new
                {
                    approval_type = 0,
                    registrants_email_notification = false,
                    registrants_confirmation_email = false,
                    host_video = true,
                    panelists_video = true,
                    auto_recording = "cloud",
                },
            }
            : new
            {
                topic = Clip(topic, 200),
                type = 2,
                start_time = startUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                duration = durationMinutes,
                timezone = timeZoneId,
                agenda = Clip(agenda, 2000),
                settings = new
                {
                    approval_type = 0,
                    registration_type = 1,
                    registrants_email_notification = false,
                    registrants_confirmation_email = false,
                    host_video = true,
                    participant_video = false,
                    join_before_host = false,
                    mute_upon_entry = true,
                    waiting_room = false,
                    auto_recording = "cloud",
                    meeting_authentication = false,
                },
            };

        using var response = await client.PostAsync(
            $"{settings.ApiBaseUrl}/users/{Uri.EscapeDataString(host!)}/{ZoomPath(eventType)}",
            new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json"), ct);
        var json = await ReadOrThrowAsync(response, "create the Zoom " + eventType, ct);
        return ParseEvent(json);
    }

    public async Task<ZoomEventInfo> GetWebinarEventAsync(string eventType, string eventId, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return new ZoomEventInfo(eventId, "Sandbox event", null, null, null, $"https://zoom.us/j/{eventId}", 0, null, []);

        using var response = await client.GetAsync($"{settings.ApiBaseUrl}/{ZoomPath(eventType)}/{Uri.EscapeDataString(eventId)}", ct);
        var json = await ReadOrThrowAsync(response, "read the Zoom " + eventType, ct);
        return ParseEvent(json);
    }

    /// <summary>Moves the Zoom event (or one occurrence) to the new time. The join links stay the same.</summary>
    public async Task UpdateWebinarEventScheduleAsync(
        string eventType, string eventId, string? occurrenceId, string topic, DateTimeOffset startUtc, int durationMinutes, string timeZoneId, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return;

        var payload = new
        {
            topic = Clip(topic, 200),
            start_time = startUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            duration = durationMinutes,
            timezone = timeZoneId,
        };
        var url = $"{settings.ApiBaseUrl}/{ZoomPath(eventType)}/{Uri.EscapeDataString(eventId)}";
        if (!string.IsNullOrWhiteSpace(occurrenceId)) url += $"?occurrence_id={Uri.EscapeDataString(occurrenceId)}";
        using var request = new HttpRequestMessage(HttpMethod.Patch, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json"),
        };
        using var response = await client.SendAsync(request, ct);
        await ReadOrThrowAsync(response, "update the Zoom schedule", ct);
    }

    /// <summary>Creates (or returns the existing) Zoom registrant and its personal join link.</summary>
    public async Task<ZoomRegistrantResult> AddWebinarRegistrantAsync(
        string eventType, string eventId, string? occurrenceId, string email, string firstName, string lastName, string? phone, string? country, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox)
        {
            var fake = Guid.NewGuid().ToString("N");
            return new ZoomRegistrantResult(fake, $"https://zoom.us/w/{eventId}?tk=sandbox-{fake}", "approved");
        }

        var body = new Dictionary<string, object?>
        {
            ["email"] = email,
            ["first_name"] = Clip(firstName, 64),
            ["last_name"] = Clip(lastName, 64),
        };
        if (!string.IsNullOrWhiteSpace(phone)) body["phone"] = Clip(phone, 40);
        if (!string.IsNullOrWhiteSpace(country) && country.Trim().Length == 2) body["country"] = country.Trim().ToUpperInvariant();

        var url = $"{settings.ApiBaseUrl}/{ZoomPath(eventType)}/{Uri.EscapeDataString(eventId)}/registrants";
        if (!string.IsNullOrWhiteSpace(occurrenceId)) url += $"?occurrence_ids={Uri.EscapeDataString(occurrenceId)}";
        // One stuck connection to Zoom must not hold a person (or the registration lease) for minutes: each try is time-boxed and
        // retried once; the registrant call is safe to repeat because Zoom returns the existing registrant for the same email.
        var payload = JsonSerializer.Serialize(body, JsonOpts);
        var callLimit = TimeSpan.FromSeconds(Tunables.WebinarZoomCallTimeoutSeconds.Value);
        HttpResponseMessage? response = null;
        for (var attempt = 1; response is null; attempt++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(callLimit);
            try
            {
                response = await client.PostAsync(url, new StringContent(payload, Encoding.UTF8, "application/json"), limit.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
            {
                if (attempt >= 2) throw new ZoomApiException(0, null, "Zoom did not answer the registration in time.", transient: true);
            }
        }

        using var registrantResponse = response!;
        var json = await ReadOrThrowAsync(registrantResponse, "register the attendee in Zoom", ct);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var registrantId = ReadString(root, "registrant_id") ?? ReadString(root, "id");
        var joinUrl = ReadString(root, "join_url");
        if (string.IsNullOrWhiteSpace(registrantId) || string.IsNullOrWhiteSpace(joinUrl))
        {
            throw new ZoomApiException((int)response.StatusCode, null, "Zoom accepted the registrant but returned no registrant id or join link.", transient: true);
        }

        return new ZoomRegistrantResult(registrantId!, joinUrl!, ReadString(root, "status"));
    }

    /// <summary>The registrant's current Zoom status ("approved", "pending", "denied") and link; null when Zoom no longer knows it.</summary>
    public async Task<ZoomRegistrantResult?> GetWebinarRegistrantAsync(string eventType, string eventId, string registrantId, string? occurrenceId, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return new ZoomRegistrantResult(registrantId, $"https://zoom.us/w/{eventId}?tk=sandbox-{registrantId}", "approved");

        var url = $"{settings.ApiBaseUrl}/{ZoomPath(eventType)}/{Uri.EscapeDataString(eventId)}/registrants/{Uri.EscapeDataString(registrantId)}";
        if (!string.IsNullOrWhiteSpace(occurrenceId)) url += $"?occurrence_id={Uri.EscapeDataString(occurrenceId)}";
        using var response = await client.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        var json = await ReadOrThrowAsync(response, "read the Zoom registrant", ct);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new ZoomRegistrantResult(
            ReadString(root, "id") ?? registrantId,
            ReadString(root, "join_url") ?? string.Empty,
            ReadString(root, "status"));
    }

    /// <summary>Cancels the registrant in Zoom so the personal link stops working. Best effort: a missing registrant is not an error.</summary>
    public async Task CancelWebinarRegistrantAsync(string eventType, string eventId, string? occurrenceId, string registrantId, string email, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return;

        var url = $"{settings.ApiBaseUrl}/{ZoomPath(eventType)}/{Uri.EscapeDataString(eventId)}/registrants/status";
        if (!string.IsNullOrWhiteSpace(occurrenceId)) url += $"?occurrence_id={Uri.EscapeDataString(occurrenceId)}";
        var payload = new { action = "cancel", registrants = new[] { new { id = registrantId, email } } };
        using var request = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json"),
        };
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await ReadOrThrowAsync(response, "cancel the Zoom registrant", ct);
    }

    /// <summary>Ended instances of a meeting/webinar (UUID + start). Empty when Zoom has none yet.</summary>
    public async Task<IReadOnlyList<ZoomPastInstance>> ListWebinarPastInstancesAsync(string eventType, string eventId, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return [];

        var prefix = eventType == WebinarZoomEventTypes.Webinar ? "past_webinars" : "past_meetings";
        using var response = await client.GetAsync($"{settings.ApiBaseUrl}/{prefix}/{Uri.EscapeDataString(eventId)}/instances", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return [];
        var json = await ReadOrThrowAsync(response, "list the ended Zoom sessions", ct);
        using var document = JsonDocument.Parse(json);
        var list = new List<ZoomPastInstance>();
        var arrayName = eventType == WebinarZoomEventTypes.Webinar ? "webinars" : "meetings";
        if (document.RootElement.TryGetProperty(arrayName, out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var uuid = ReadString(item, "uuid");
                var start = ReadTime(item, "start_time");
                if (!string.IsNullOrWhiteSpace(uuid) && start.HasValue) list.Add(new ZoomPastInstance(uuid!, start.Value));
            }
        }

        return list;
    }

    /// <summary>
    /// Every participant row of one ended instance, all pages. Returns <c>null</c> when Zoom has no report for it (not ready yet,
    /// or the account/plan cannot read reports); throws when a page fails so a partial report is never mistaken for a complete one.
    /// </summary>
    public async Task<IReadOnlyList<ZoomParticipantRow>?> GetWebinarParticipantReportAsync(string eventType, string instanceUuid, CancellationToken ct)
    {
        var (client, settings, sandbox) = await WebinarClientAsync(ct);
        if (sandbox) return null;

        // A UUID that starts with '/' or contains "//" must be encoded twice (Zoom API rule).
        var encoded = Uri.EscapeDataString(instanceUuid);
        if (instanceUuid.StartsWith('/') || instanceUuid.Contains("//", StringComparison.Ordinal)) encoded = Uri.EscapeDataString(encoded);

        var reportPath = $"{settings.ApiBaseUrl}/report/{ZoomPath(eventType)}/{encoded}/participants";
        var rows = new List<ZoomParticipantRow>();
        string? nextToken = null;
        var page = 0;
        do
        {
            var url = $"{reportPath}?page_size=300" + (string.IsNullOrEmpty(nextToken) ? string.Empty : $"&next_page_token={Uri.EscapeDataString(nextToken)}");
            using var response = await client.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.NotFound && page == 0) return null;
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized && page == 0)
            {
                // Report scope or plan missing: Zoom cannot provide attendance evidence for this account.
                var reason = SanitizeProviderErrorBody(await response.Content.ReadAsStringAsync(ct));
                logger.LogWarning("Zoom participant report unavailable for {Instance}: {Status} {Body}", instanceUuid, response.StatusCode, reason);
                return null;
            }

            var json = await ReadOrThrowAsync(response, "read the Zoom participant report", ct);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("participants", out var participants) && participants.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in participants.EnumerateArray())
                {
                    rows.Add(new ZoomParticipantRow(
                        ParticipantId: ReadString(p, "participant_user_id") ?? ReadString(p, "user_id") ?? ReadString(p, "id"),
                        Name: ReadString(p, "name"),
                        Email: ReadString(p, "user_email"),
                        RegistrantId: ReadString(p, "registrant_id"),
                        JoinTime: ReadTime(p, "join_time"),
                        LeaveTime: ReadTime(p, "leave_time"),
                        DurationSeconds: p.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 0,
                        Status: ReadString(p, "status")));
                }
            }

            nextToken = ReadString(root, "next_page_token");
            page++;
        }
        while (!string.IsNullOrEmpty(nextToken) && page < 100);

        if (!string.IsNullOrEmpty(nextToken))
        {
            throw new ZoomApiException(0, null, "The Zoom participant report has more than 100 pages; it was not read completely.", transient: false);
        }

        return rows;
    }

    private async Task<(HttpClient Client, ZoomSettings Settings, bool Sandbox)> WebinarClientAsync(CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        if (!settings.Enabled) throw new ZoomApiException(0, null, "Zoom integration is switched off in Admin > Settings > Zoom.", transient: false);
        if (settings.AllowSandboxFallback && string.IsNullOrEmpty(settings.ClientId))
        {
            return (httpClientFactory.CreateClient("ZoomApi"), settings, true);
        }

        string token;
        try
        {
            token = await GetAccessTokenAsync(settings, ct);
        }
        catch (InvalidOperationException ex)
        {
            throw new ZoomApiException(0, null, ex.Message, transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw new ZoomApiException(0, null, "Zoom could not be reached: " + ex.Message, transient: true);
        }

        var client = httpClientFactory.CreateClient("ZoomApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, settings, false);
    }

    private static async Task<string> ReadOrThrowAsync(HttpResponseMessage response, string action, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return string.IsNullOrWhiteSpace(body) ? "{}" : body;

        var status = (int)response.StatusCode;
        string? zoomMessage = null;
        int? zoomCode = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            zoomMessage = ReadString(document.RootElement, "message");
            if (document.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number) zoomCode = code.GetInt32();
        }
        catch (JsonException)
        {
            // Not JSON; the sanitised body is used below.
        }

        var transient = status is 429 or >= 500;
        var message = $"Zoom could not {action} ({status}{(zoomCode.HasValue ? $", code {zoomCode}" : string.Empty)}): {zoomMessage ?? SanitizeProviderErrorBody(body)}";
        throw new ZoomApiException(status, zoomCode, message.Length > 480 ? message[..480] : message, transient);
    }

    private static ZoomEventInfo ParseEvent(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var id = root.TryGetProperty("id", out var idProperty) ? idProperty.ToString() : null;
        if (string.IsNullOrWhiteSpace(id)) throw new ZoomApiException(0, null, "Zoom returned an event without an id.", transient: false);

        int? approval = null;
        int? registrationType = null;
        if (root.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object)
        {
            if (settings.TryGetProperty("approval_type", out var a) && a.ValueKind == JsonValueKind.Number) approval = a.GetInt32();
            if (settings.TryGetProperty("registration_type", out var r) && r.ValueKind == JsonValueKind.Number) registrationType = r.GetInt32();
        }

        var occurrences = new List<ZoomOccurrence>();
        if (root.TryGetProperty("occurrences", out var occ) && occ.ValueKind == JsonValueKind.Array)
        {
            foreach (var o in occ.EnumerateArray())
            {
                var occurrenceId = ReadString(o, "occurrence_id");
                var start = ReadTime(o, "start_time");
                if (!string.IsNullOrWhiteSpace(occurrenceId) && start.HasValue)
                {
                    occurrences.Add(new ZoomOccurrence(occurrenceId!, start.Value, ReadString(o, "status")));
                }
            }
        }

        return new ZoomEventInfo(
            id!,
            ReadString(root, "topic"),
            ReadTime(root, "start_time"),
            root.TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number ? duration.GetInt32() : null,
            ReadString(root, "timezone"),
            ReadString(root, "join_url"),
            approval,
            registrationType,
            occurrences);
    }

    private static string? ReadString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.ToString(),
                _ => null,
            }
            : null;

    private static DateTimeOffset? ReadTime(JsonElement element, string name)
    {
        var raw = ReadString(element, name);
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;
    }

    private static string? Clip(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : (value.Trim().Length <= max ? value.Trim() : value.Trim()[..max]);
}

/// <summary>A Zoom API refusal or outage. <see cref="Transient"/> = worth retrying later (429, 5xx, network, token).</summary>
public sealed class ZoomApiException(int statusCode, int? zoomCode, string message, bool transient) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public int? ZoomCode { get; } = zoomCode;
    public bool Transient { get; } = transient;
}

/// <summary>The Zoom host as Zoom reports it. <c>UserType</c>: 1 Basic, 2 Licensed, 4 Unassigned (on-prem 99). Errors name what Zoom refused.</summary>
public sealed record ZoomHostAccount(
    string Host,
    string? Email,
    string? DisplayName,
    string? Status,
    string? Role,
    int? UserType,
    int? MeetingCapacity,
    string? AccountIdTail,
    string? ProfileError,
    string? SettingsError);

public sealed record ZoomOccurrence(string OccurrenceId, DateTimeOffset StartTime, string? Status);

public sealed record ZoomEventInfo(
    string Id,
    string? Topic,
    DateTimeOffset? StartTime,
    int? DurationMinutes,
    string? TimeZone,
    string? JoinUrl,
    int? ApprovalType,
    int? RegistrationType,
    IReadOnlyList<ZoomOccurrence> Occurrences);

public sealed record ZoomRegistrantResult(string RegistrantId, string JoinUrl, string? Status);

public sealed record ZoomPastInstance(string Uuid, DateTimeOffset StartTime);

public sealed record ZoomParticipantRow(
    string? ParticipantId,
    string? Name,
    string? Email,
    string? RegistrantId,
    DateTimeOffset? JoinTime,
    DateTimeOffset? LeaveTime,
    int DurationSeconds,
    string? Status);
