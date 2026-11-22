using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>Zoom registrants (personal links), approval follow-up, webhooks, attendance evidence and data retention.</summary>
public sealed partial class WebinarService
{
    // ── Registrant provisioning ──────────────────────────────────────────

    /// <summary>Registrations waiting for a Zoom registrant (new, retrying, or re-provisioning after a Zoom change).</summary>
    public async Task<int> ProvisionDueAsync(int max, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.WebinarRegistrations.AsNoTracking()
            .Where(r => r.Status == WebinarRegistrationStatuses.Provisioning && (r.ZoomNextAttemptAt == null || r.ZoomNextAttemptAt <= now))
            .OrderBy(r => r.CreatedAt)
            .Take(max)
            .Select(r => r.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            if (ct.IsCancellationRequested) break;
            await ProvisionRegistrationAsync(id, ct);
        }

        return ids.Count;
    }

    /// <summary>
    /// Creates the Zoom registrant and captures its personal join link. The invitation is queued only after Zoom succeeds; a
    /// registration Zoom holds for approval gets a "pending" email and no link. Claimed with a short lease so the request and the
    /// worker never both call Zoom for the same person.
    /// </summary>
    public async Task ProvisionRegistrationAsync(string registrationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var claimed = await db.WebinarRegistrations
            .Where(r => r.Id == registrationId && r.Status == WebinarRegistrationStatuses.Provisioning && (r.ZoomNextAttemptAt == null || r.ZoomNextAttemptAt <= now))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ZoomNextAttemptAt, now.AddMinutes(3)), ct);
        if (claimed == 0) return;

        var registration = await db.WebinarRegistrations.FirstAsync(r => r.Id == registrationId, ct);
        var webinar = await db.Webinars.FirstAsync(w => w.Id == registration.WebinarId, ct);
        var reprovisionFlag = registration.ZoomStatus;

        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            // Stops here for good: a provisioning row with no next attempt would otherwise be picked up again on every pass.
            registration.Status = WebinarRegistrationStatuses.Failed;
            registration.ZoomNextAttemptAt = null;
            registration.ZoomError = "The webinar is no longer active.";
            registration.EmailStatus = "not_applicable";
            registration.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return;
        }

        if (webinar.ZoomMode == WebinarZoomModes.Manual)
        {
            registration.Status = WebinarRegistrationStatuses.Confirmed;
            registration.ZoomNextAttemptAt = null;
            registration.ZoomStatus = null;
            registration.UpdatedAt = now;
            QueueInvitationAfterProvisioning(webinar, registration, reprovisionFlag);
            await db.SaveChangesAsync(ct);
            return;
        }

        if (webinar.ZoomMode != WebinarZoomModes.Api || string.IsNullOrWhiteSpace(webinar.ZoomEventId))
        {
            registration.ZoomError = "No Zoom session is linked to this webinar yet.";
            registration.ZoomNextAttemptAt = now.AddMinutes(15);
            await db.SaveChangesAsync(ct);
            return;
        }

        try
        {
            var result = await zoom.AddWebinarRegistrantAsync(webinar.ZoomEventType, webinar.ZoomEventId!, webinar.ZoomOccurrenceId, registration.Email,
                registration.FirstName, registration.LastName, registration.Phone, null, ct);
            registration.ZoomRegistrantId = result.RegistrantId;
            registration.ZoomJoinUrl = result.JoinUrl;
            registration.ZoomEventIdProvisioned = webinar.ZoomEventId;
            registration.ZoomError = null;
            registration.ZoomAttempts++;
            registration.UpdatedAt = clock.GetUtcNow();
            var pending = string.Equals(result.Status, "pending", StringComparison.OrdinalIgnoreCase)
                          || (webinar.ZoomApprovalType == 1 && !string.Equals(result.Status, "approved", StringComparison.OrdinalIgnoreCase));
            registration.ZoomStatus = pending ? "pending" : "approved";
            if (pending)
            {
                registration.Status = WebinarRegistrationStatuses.PendingApproval;
                registration.ZoomNextAttemptAt = clock.GetUtcNow().AddMinutes(10);
                var pendingKey = $"{registration.Id}:pending:{webinar.ZoomEventId}";
                if (reprovisionFlag != ReprovisionSilent && !await db.WebinarMessages.AnyAsync(m => m.DedupeKey == pendingKey, ct))
                {
                    Enqueue(webinar, registration, WebinarMessageKinds.Pending, pendingKey, null, "system");
                }
            }
            else
            {
                registration.Status = WebinarRegistrationStatuses.Confirmed;
                registration.ZoomNextAttemptAt = null;
                QueueInvitationAfterProvisioning(webinar, registration, reprovisionFlag);
            }

            await db.SaveChangesAsync(ct);
        }
        catch (ZoomApiException ex)
        {
            registration.ZoomAttempts++;
            registration.ZoomError = Truncate(ex.Message, 500);
            registration.UpdatedAt = clock.GetUtcNow();
            if (registration.ZoomAttempts >= Tunables.WebinarZoomMaxAttempts.Value)
            {
                registration.Status = WebinarRegistrationStatuses.Failed;
                registration.ZoomNextAttemptAt = null;
                registration.EmailStatus = "not_applicable";
                await RaiseAlertAsync(webinar, "zoom", $"Zoom registration failed: {webinar.Title}",
                    $"Zoom refused a registration for **{webinar.Title}** {registration.ZoomAttempts} times ({ex.Message}). The registration is kept: fix the Zoom session, then use Retry Zoom on the registrant in Admin > Webinars.",
                    ct);
            }
            else
            {
                // Growing waits: 1, 2, 4 ... minutes, at most an hour.
                registration.ZoomNextAttemptAt = clock.GetUtcNow().AddMinutes(Math.Min(60, Math.Pow(2, registration.ZoomAttempts - 1)));
                if (registration.ZoomAttempts == 3)
                {
                    await RaiseAlertAsync(webinar, "zoom", $"Zoom registrations are being retried: {webinar.Title}",
                        $"Zoom is refusing or not answering registrations for **{webinar.Title}** ({ex.Message}). They are kept and retried automatically.", ct);
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private void QueueInvitationAfterProvisioning(Webinar webinar, WebinarRegistration registration, string? reprovisionFlag)
    {
        if (reprovisionFlag == ReprovisionSilent) return;
        if (registration.Source == WebinarRules.PublicJoinSource) return; // public-link guests never get an email
        if (reprovisionFlag == ReprovisionNotify)
        {
            Enqueue(webinar, registration, WebinarMessageKinds.Updated, $"{registration.Id}:updated:{registration.ZoomEventIdProvisioned ?? "manual"}:{clock.GetUtcNow().UtcTicks}", null, "system");
            return;
        }

        if (registration.ConfirmationSentAt is null)
        {
            var key = ConfirmationKey(registration);
            if (!db.WebinarMessages.Local.Any(m => m.DedupeKey == key) && !db.WebinarMessages.Any(m => m.DedupeKey == key))
            {
                Enqueue(webinar, registration, WebinarMessageKinds.Confirmation, key, null, "system");
            }
        }
    }

    /// <summary>Registrations Zoom holds for approval: checked every 10 minutes (webhooks make it immediate when configured).</summary>
    public async Task<int> PollPendingApprovalsAsync(int max, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.WebinarRegistrations.AsNoTracking()
            .Where(r => r.Status == WebinarRegistrationStatuses.PendingApproval && r.ZoomRegistrantId != null && (r.ZoomNextAttemptAt == null || r.ZoomNextAttemptAt <= now))
            .OrderBy(r => r.ZoomNextAttemptAt)
            .Take(max)
            .Select(r => r.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            var claimed = await db.WebinarRegistrations
                .Where(r => r.Id == id && r.Status == WebinarRegistrationStatuses.PendingApproval && (r.ZoomNextAttemptAt == null || r.ZoomNextAttemptAt <= now))
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ZoomNextAttemptAt, now.AddMinutes(10)), ct);
            if (claimed == 0) continue;
            var registration = await db.WebinarRegistrations.FirstAsync(r => r.Id == id, ct);
            var webinar = await db.Webinars.FirstAsync(w => w.Id == registration.WebinarId, ct);
            if (webinar.ZoomMode != WebinarZoomModes.Api || string.IsNullOrWhiteSpace(webinar.ZoomEventId)) continue;
            try
            {
                var result = await zoom.GetWebinarRegistrantAsync(webinar.ZoomEventType, webinar.ZoomEventId!, registration.ZoomRegistrantId!, webinar.ZoomOccurrenceId, ct);
                ApplyApproval(webinar, registration, result?.Status ?? "missing", result?.JoinUrl);
                await db.SaveChangesAsync(ct);
            }
            catch (ZoomApiException ex)
            {
                registration.ZoomError = Truncate(ex.Message, 500);
                await db.SaveChangesAsync(ct);
            }
        }

        return ids.Count;
    }

    private void ApplyApproval(Webinar webinar, WebinarRegistration registration, string zoomStatus, string? joinUrl)
    {
        var now = clock.GetUtcNow();
        if (string.Equals(zoomStatus, "approved", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(joinUrl)) registration.ZoomJoinUrl = joinUrl;
            if (string.IsNullOrWhiteSpace(registration.ZoomJoinUrl)) return;
            registration.Status = WebinarRegistrationStatuses.Confirmed;
            registration.ZoomStatus = "approved";
            registration.ZoomNextAttemptAt = null;
            registration.ZoomError = null;
            registration.UpdatedAt = now;
            QueueInvitationAfterProvisioning(webinar, registration, null);
        }
        else if (zoomStatus is "denied" or "missing" || string.Equals(zoomStatus, "denied", StringComparison.OrdinalIgnoreCase))
        {
            registration.Status = WebinarRegistrationStatuses.Failed;
            registration.ZoomStatus = zoomStatus;
            registration.ZoomNextAttemptAt = null;
            registration.ZoomError = zoomStatus == "missing" ? "Zoom no longer has this registrant." : "The registration was denied in Zoom.";
            registration.EmailStatus = "not_applicable";
            registration.UpdatedAt = now;
        }
    }

    public async Task<WebinarRegistrantView> RetryZoomAsync(WebinarAdmin admin, string id, string registrationId, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.WebinarId == id, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        if (registration.Status is not (WebinarRegistrationStatuses.Failed or WebinarRegistrationStatuses.Provisioning or WebinarRegistrationStatuses.PendingApproval))
        {
            throw ApiException.Conflict("zoom_retry_not_needed", "This registration already has its Zoom link.");
        }

        if (registration.AnonymisedAt is not null) throw ApiException.Conflict("registration_erased", "This registration's personal data was erased.");
        registration.Status = WebinarRegistrationStatuses.Provisioning;
        registration.ZoomAttempts = 0;
        registration.ZoomNextAttemptAt = null;
        registration.EmailStatus = registration.ConfirmationSentAt is null ? "pending" : registration.EmailStatus;
        registration.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.registration_zoom_retry", id, new { registrationId });
        await db.SaveChangesAsync(ct);
        await ProvisionRegistrationAsync(registrationId, ct);
        await SendQueuedForRegistrationAsync(registrationId, ct);
        return await RegistrantViewAsync(registrationId, ct);
    }

    // ── Zoom webhooks (same endpoint as live classes; already signature-checked) ──

    public async Task HandleZoomWebhookAsync(string rawBody, CancellationToken ct)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawBody);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            var eventType = root.TryGetProperty("event", out var e) ? e.GetString() ?? string.Empty : string.Empty;
            if (!root.TryGetProperty("payload", out var payload) || !payload.TryGetProperty("object", out var zoomObject)) return;
            var eventId = zoomObject.TryGetProperty("id", out var idProperty) ? idProperty.ToString() : null;
            if (string.IsNullOrWhiteSpace(eventId)) return;

            switch (eventType)
            {
                case "meeting.ended":
                case "webinar.ended":
                {
                    // Reports appear a little after the end: bring the first sync forward, never later.
                    var dueAt = clock.GetUtcNow().AddMinutes(Math.Min(20, Tunables.WebinarAttendanceSyncDelayMinutes.Value));
                    var webinars = await db.Webinars.Where(w => w.ZoomEventId == eventId && w.Status == WebinarStatuses.Published && w.ZoomMode != WebinarZoomModes.None).ToListAsync(ct);
                    var now = clock.GetUtcNow();
                    foreach (var webinar in webinars.Where(w => w.StartsAt <= now.AddHours(1) && WebinarRules.EndsAt(w) >= now.AddHours(-6)))
                    {
                        if (webinar.AttendanceSyncDueAt is null || webinar.AttendanceSyncDueAt > dueAt) webinar.AttendanceSyncDueAt = dueAt;
                    }

                    await db.SaveChangesAsync(ct);
                    break;
                }
                case "meeting.registration_approved":
                case "webinar.registration_approved":
                case "meeting.registration_denied":
                case "webinar.registration_denied":
                {
                    if (!zoomObject.TryGetProperty("registrant", out var registrant)) return;
                    var registrantId = registrant.TryGetProperty("id", out var rid) ? rid.GetString() : null;
                    if (string.IsNullOrWhiteSpace(registrantId)) return;
                    var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.ZoomRegistrantId == registrantId
                                                                                              && r.Status == WebinarRegistrationStatuses.PendingApproval, ct);
                    if (registration is null) return;
                    var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == registration.WebinarId && w.ZoomEventId == eventId, ct);
                    if (webinar is null) return;
                    var joinUrl = registrant.TryGetProperty("join_url", out var j) ? j.GetString() : null;
                    ApplyApproval(webinar, registration, eventType.EndsWith("approved", StringComparison.Ordinal) ? "approved" : "denied", joinUrl);
                    await db.SaveChangesAsync(ct);
                    break;
                }
            }
        }
    }

    // ── Attendance ───────────────────────────────────────────────────────

    /// <summary>Webinars whose automatic attendance sync is due.</summary>
    public async Task<int> SyncDueAttendanceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ids = await db.Webinars.AsNoTracking()
            .Where(w => w.AttendanceSyncDueAt != null && w.AttendanceSyncDueAt <= now && w.Status == WebinarStatuses.Published)
            .Select(w => w.Id)
            .Take(5)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            // Lease: push the due time forward before calling Zoom, so a second process does not sync the same webinar.
            var lease = now.AddMinutes(Tunables.WebinarAttendanceSyncRetryMinutes.Value);
            var claimed = await db.Webinars.Where(w => w.Id == id && w.AttendanceSyncDueAt != null && w.AttendanceSyncDueAt <= now)
                .ExecuteUpdateAsync(set => set.SetProperty(w => w.AttendanceSyncDueAt, lease), ct);
            if (claimed == 0) continue;
            try
            {
                await SyncAttendanceCoreAsync(id, null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Attendance sync for webinar {WebinarId} failed", id);
            }
        }

        return ids.Count;
    }

    public async Task<WebinarSyncResult> SyncAttendanceAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (WebinarRules.EndsAt(webinar) > clock.GetUtcNow()) throw ApiException.Conflict("webinar_not_ended", "Attendance can be synced once the webinar has ended.");
        return await SyncAttendanceCoreAsync(id, admin, ct);
    }

    /// <summary>
    /// Reads Zoom's participant report for the instance(s) of THIS event's time window and applies the exact rules:
    /// Attended = matched by Zoom registrant id, or by an exact registered email; never by display name.
    /// Not attended = only when the report is complete (API mode, every participant matched or known staff).
    /// Unverified = report unavailable or incomplete, or identity not matched confidently. Manual corrections are kept.
    /// </summary>
    private async Task<WebinarSyncResult> SyncAttendanceCoreAsync(string id, WebinarAdmin? admin, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstAsync(w => w.Id == id, ct);
        var now = clock.GetUtcNow();
        var registrations = await db.WebinarRegistrations
            .Where(r => r.WebinarId == id && r.Status != WebinarRegistrationStatuses.Cancelled && r.AnonymisedAt == null)
            .ToListAsync(ct);
        webinar.AttendanceSyncAttempts++;

        async Task<WebinarSyncResult> UnavailableAsync(string message, bool failed)
        {
            // Nothing can be confirmed: everyone without a manual decision stays (or becomes) Unverified - never wrongly absent.
            foreach (var r in registrations.Where(r => r.AttendanceSource != WebinarAttendanceSources.Manual && r.AttendanceStatus != WebinarAttendanceStatuses.Attended))
            {
                r.AttendanceStatus = WebinarAttendanceStatuses.Unverified;
                r.AttendanceSyncedAt = now;
                r.UpdatedAt = now;
            }

            webinar.AttendanceSyncStatus = failed ? WebinarAttendanceSyncStatuses.Failed : WebinarAttendanceSyncStatuses.Unavailable;
            webinar.AttendanceSyncError = Truncate(message, 500);
            webinar.AttendanceSyncDueAt = webinar.AttendanceSyncAttempts < Tunables.WebinarAttendanceSyncMaxAttempts.Value
                ? now.AddMinutes(Tunables.WebinarAttendanceSyncRetryMinutes.Value)
                : null;
            if (webinar.AttendanceSyncDueAt is null)
            {
                await RaiseAlertAsync(webinar, "attendance", $"Attendance could not be synced: {webinar.Title}",
                    $"Zoom attendance for **{webinar.Title}** could not be read after {webinar.AttendanceSyncAttempts} tries ({message}). Registrants stay Unverified. Use Re-sync attendance in Admin > Webinars once the issue is fixed.",
                    ct);
            }

            if (admin is not null) Audit(admin, "webinar.attendance_sync", id, new { status = webinar.AttendanceSyncStatus, message });
            await db.SaveChangesAsync(ct);
            var unverified = registrations.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Unverified);
            return new WebinarSyncResult(webinar.AttendanceSyncStatus, message, 0, 0, registrations.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended), 0, unverified);
        }

        if (webinar.ZoomMode == WebinarZoomModes.None || string.IsNullOrWhiteSpace(webinar.ZoomEventId))
        {
            webinar.AttendanceSyncAttempts = Tunables.WebinarAttendanceSyncMaxAttempts.Value;
            return await UnavailableAsync("No Zoom meeting or webinar ID is linked, so there is no Zoom report to read.", failed: false);
        }

        List<(string Uuid, ZoomParticipantRow Row)> rows;
        try
        {
            var windowStart = webinar.StartsAt.AddHours(-3);
            var windowEnd = WebinarRules.EndsAt(webinar).AddHours(6);
            var instances = (await zoom.ListWebinarPastInstancesAsync(webinar.ZoomEventType, webinar.ZoomEventId!, ct))
                .Where(i => i.StartTime >= windowStart && i.StartTime <= windowEnd)
                .ToList();
            if (instances.Count == 0)
            {
                return await UnavailableAsync("Zoom has no ended session for this event's date and time yet.", failed: false);
            }

            rows = [];
            foreach (var instance in instances)
            {
                var report = await zoom.GetWebinarParticipantReportAsync(webinar.ZoomEventType, instance.Uuid, ct);
                if (report is null)
                {
                    return await UnavailableAsync("Zoom's participant report is not available (not ready yet, or the Zoom plan/app cannot read reports).", failed: false);
                }

                rows.AddRange(report.Select(row => (instance.Uuid, row)));
            }
        }
        catch (ZoomApiException ex)
        {
            return await UnavailableAsync(ex.Message, failed: !ex.Transient);
        }

        // Waiting-room rows are not attendance.
        rows = rows.Where(r => !string.Equals(r.Row.Status, "in_waiting_room", StringComparison.OrdinalIgnoreCase)).ToList();

        var byRegistrant = registrations.Where(r => !string.IsNullOrWhiteSpace(r.ZoomRegistrantId))
            .GroupBy(r => r.ZoomRegistrantId!).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        var byEmail = registrations.GroupBy(r => r.EmailNormalized).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        var staff = Tunables.WebinarAttendanceStaffEmails.Value.Select(WebinarRules.NormalizeEmail).ToHashSet();
        var host = (webinar.ZoomHostUserId ?? await zoom.GetDefaultHostUserIdAsync(ct))?.Trim();

        var segments = new List<WebinarAttendanceSegment>();
        var matchedRows = new Dictionary<string, List<ZoomParticipantRow>>();
        var unmatchedKeys = new HashSet<string>();
        foreach (var (uuid, row) in rows)
        {
            WebinarRegistration? match = null;
            var matchedBy = "none";
            if (!string.IsNullOrWhiteSpace(row.RegistrantId) && byRegistrant.TryGetValue(row.RegistrantId!, out var byId))
            {
                match = byId;
                matchedBy = "registrant_id";
            }
            else if (!string.IsNullOrWhiteSpace(row.Email) && byEmail.TryGetValue(WebinarRules.NormalizeEmail(row.Email!), out var byMail))
            {
                match = byMail;
                matchedBy = "email";
            }
            else if ((!string.IsNullOrWhiteSpace(row.Email) && staff.Contains(WebinarRules.NormalizeEmail(row.Email!)))
                     || (!string.IsNullOrWhiteSpace(host) && (string.Equals(row.ParticipantId, host, StringComparison.OrdinalIgnoreCase)
                                                             || string.Equals(row.Email, host, StringComparison.OrdinalIgnoreCase))))
            {
                matchedBy = "staff";
            }
            else
            {
                // One person can appear in several rows (rejoins): count unmatched people, not rows.
                unmatchedKeys.Add(row.ParticipantId ?? row.Email ?? $"{row.Name}|{row.JoinTime:O}");
            }

            if (match is not null)
            {
                if (!matchedRows.TryGetValue(match.Id, out var list)) matchedRows[match.Id] = list = [];
                list.Add(row);
            }

            segments.Add(new WebinarAttendanceSegment
            {
                Id = WebinarRules.NewId("wba"),
                WebinarId = id,
                RegistrationId = match?.Id,
                ZoomInstanceUuid = Truncate(uuid, 128),
                ZoomRegistrantId = row.RegistrantId is null ? null : Truncate(row.RegistrantId, 128),
                ZoomParticipantId = row.ParticipantId is null ? null : Truncate(row.ParticipantId, 128),
                DisplayName = row.Name is null ? null : Truncate(row.Name, 200),
                Email = row.Email is null ? null : Truncate(row.Email, 256),
                JoinAt = row.JoinTime,
                LeaveAt = row.LeaveTime,
                DurationSeconds = Math.Max(0, row.DurationSeconds),
                MatchedBy = matchedBy,
                Source = WebinarAttendanceSources.ZoomReport,
                SyncedAt = now,
            });
        }

        // A complete report can confirm absence only when each person got a personal link (API mode) and nobody in the report
        // is unaccounted for. Otherwise an absent-looking registrant may simply be an unmatched participant: Unverified.
        var complete = webinar.ZoomMode == WebinarZoomModes.Api && unmatchedKeys.Count == 0;
        int attended = 0, notAttended = 0, unverified = 0;
        foreach (var registration in registrations)
        {
            var hasEvidence = matchedRows.TryGetValue(registration.Id, out var evidence);
            if (hasEvidence)
            {
                registration.FirstJoinAt = evidence!.Where(r => r.JoinTime.HasValue).Select(r => r.JoinTime).Min();
                registration.LastLeaveAt = evidence.Where(r => r.LeaveTime.HasValue).Select(r => r.LeaveTime).Max();
                registration.TotalDurationSeconds = MergedSeconds(evidence);
                registration.JoinCount = evidence.Count;
            }
            else
            {
                registration.FirstJoinAt = null;
                registration.LastLeaveAt = null;
                registration.TotalDurationSeconds = null;
                registration.JoinCount = 0;
            }

            registration.AttendanceSyncedAt = now;
            registration.UpdatedAt = now;
            if (registration.AttendanceSource != WebinarAttendanceSources.Manual)
            {
                registration.AttendanceSource = WebinarAttendanceSources.ZoomReport;
                registration.AttendanceStatus = hasEvidence
                    ? WebinarAttendanceStatuses.Attended
                    : complete && registration.Status == WebinarRegistrationStatuses.Confirmed
                        ? WebinarAttendanceStatuses.NotAttended
                        : WebinarAttendanceStatuses.Unverified;
            }

            switch (registration.AttendanceStatus)
            {
                case WebinarAttendanceStatuses.Attended: attended++; break;
                case WebinarAttendanceStatuses.NotAttended: notAttended++; break;
                case WebinarAttendanceStatuses.Unverified: unverified++; break;
            }
        }

        // The old evidence is replaced by the new report in one transaction: never half of each.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.WebinarAttendanceSegments.Where(s => s.WebinarId == id && s.Source == WebinarAttendanceSources.ZoomReport).ExecuteDeleteAsync(ct);
        db.WebinarAttendanceSegments.AddRange(segments);
        webinar.AttendanceSyncStatus = complete ? WebinarAttendanceSyncStatuses.Complete : WebinarAttendanceSyncStatuses.Partial;
        webinar.AttendanceSyncError = complete
            ? null
            : webinar.ZoomMode == WebinarZoomModes.Manual
                ? "Manual link mode: people who could not be matched to a registration stay Unverified."
                : $"{unmatchedKeys.Count} participant(s) in the Zoom report matched no registration, so absent-looking registrants stay Unverified.";
        webinar.AttendanceSyncedAt = now;
        webinar.AttendanceSyncDueAt = null;
        webinar.UnmatchedParticipants = unmatchedKeys.Count;
        webinar.UpdatedAt = now;
        var resultMessage = complete
            ? $"Complete: {attended} attended, {notAttended} did not attend."
            : $"Synced: {attended} attended, {unverified} unverified ({unmatchedKeys.Count} unmatched participant(s)).";
        if (admin is not null)
        {
            Audit(admin, "webinar.attendance_sync", id, new { status = webinar.AttendanceSyncStatus, attended, notAttended, unverified, unmatched = unmatchedKeys.Count, rows = rows.Count });
        }
        else
        {
            AuditAs("system", "Attendance sync", "webinar.attendance_sync", id, new { status = webinar.AttendanceSyncStatus, attended, notAttended, unverified, unmatched = unmatchedKeys.Count, rows = rows.Count });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new WebinarSyncResult(webinar.AttendanceSyncStatus, resultMessage, matchedRows.Count, unmatchedKeys.Count, attended, notAttended, unverified);
    }

    /// <summary>Time in Zoom across every join, without double counting overlapping devices.</summary>
    internal static int MergedSeconds(IReadOnlyCollection<ZoomParticipantRow> rows)
    {
        var intervals = rows.Where(r => r.JoinTime.HasValue && r.LeaveTime.HasValue && r.LeaveTime > r.JoinTime)
            .Select(r => (Start: r.JoinTime!.Value, End: r.LeaveTime!.Value))
            .OrderBy(i => i.Start)
            .ToList();
        if (intervals.Count == 0) return rows.Sum(r => Math.Max(0, r.DurationSeconds));
        var total = TimeSpan.Zero;
        var (start, end) = intervals[0];
        foreach (var interval in intervals.Skip(1))
        {
            if (interval.Start <= end)
            {
                if (interval.End > end) end = interval.End;
            }
            else
            {
                total += end - start;
                (start, end) = interval;
            }
        }

        total += end - start;
        // Rows without times still count by their reported duration.
        var untimed = rows.Where(r => !(r.JoinTime.HasValue && r.LeaveTime.HasValue && r.LeaveTime > r.JoinTime)).Sum(r => Math.Max(0, r.DurationSeconds));
        return (int)Math.Min(int.MaxValue, total.TotalSeconds + untimed);
    }

    public async Task<WebinarRegistrantView> CorrectAttendanceAsync(WebinarAdmin admin, string id, string registrationId, WebinarAttendanceCorrection request, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.WebinarId == id, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        var status = request.Status?.Trim();
        if (status is not (WebinarAttendanceStatuses.Attended or WebinarAttendanceStatuses.NotAttended or WebinarAttendanceStatuses.Unverified or WebinarAttendanceStatuses.Registered))
        {
            throw ApiException.Validation("attendance_status_invalid", "Choose attended, not attended, unverified, or clear the correction.");
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 5)
        {
            throw ApiException.Validation("reason_required", "Write the reason for the correction (at least 5 characters): it is kept in the audit trail.",
                [new ApiFieldError("reason", "required", "A reason is required.")]);
        }

        var before = new { registration.AttendanceStatus, registration.AttendanceSource };
        var now = clock.GetUtcNow();
        if (status == WebinarAttendanceStatuses.Registered)
        {
            // Clears a manual correction: the next sync decides again from Zoom evidence.
            registration.AttendanceSource = null;
            registration.AttendanceStatus = WebinarAttendanceStatuses.Registered;
        }
        else
        {
            registration.AttendanceStatus = status;
            registration.AttendanceSource = WebinarAttendanceSources.Manual;
        }

        registration.AttendanceOverrideReason = Truncate(reason, 500);
        registration.AttendanceOverrideBy = Truncate(admin.Name, 128);
        registration.AttendanceOverrideAt = now;
        registration.UpdatedAt = now;
        Audit(admin, "webinar.attendance_corrected", id, new { registrationId, before, after = new { registration.AttendanceStatus, registration.AttendanceSource }, reason });
        await db.SaveChangesAsync(ct);
        return await RegistrantViewAsync(registrationId, ct);
    }

    // ── Retention ────────────────────────────────────────────────────────

    /// <summary>Removes personal data of registrations whose webinar ended longer ago than the retention period.</summary>
    public async Task<int> ApplyRetentionAsync(int max, CancellationToken ct)
    {
        var days = Tunables.WebinarRetentionDays.Value;
        if (days <= 0) return 0;
        var cutoff = clock.GetUtcNow().AddDays(-days);
        var webinarIds = await db.Webinars.AsNoTracking().Where(w => w.StartsAt < cutoff).Select(w => w.Id).ToListAsync(ct);
        if (webinarIds.Count == 0) return 0;
        var registrations = await db.WebinarRegistrations
            .Where(r => webinarIds.Contains(r.WebinarId) && r.AnonymisedAt == null)
            .Take(max)
            .ToListAsync(ct);
        foreach (var registration in registrations) await AnonymiseAsync(registration, ct);
        if (registrations.Count > 0)
        {
            AuditAs("system", "Webinar retention", "webinar.retention_applied", registrations[0].WebinarId, new { count = registrations.Count, days });
            await db.SaveChangesAsync(ct);
        }

        return registrations.Count;
    }

    private async Task AnonymiseAsync(WebinarRegistration registration, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var placeholder = $"erased-{registration.Id}@erased.invalid";
        registration.FirstName = "Erased";
        registration.LastName = "registrant";
        registration.Email = placeholder;
        registration.EmailNormalized = placeholder;
        registration.Phone = null;
        registration.IpHash = null;
        registration.UserId = null;
        registration.ZoomJoinUrl = null;
        registration.JoinToken = WebinarRules.NewToken();
        registration.AnonymisedAt = now;
        registration.UpdatedAt = now;
        await db.WebinarAttendanceSegments.Where(s => s.RegistrationId == registration.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.DisplayName, (string?)null).SetProperty(s => s.Email, (string?)null), ct);
        await db.WebinarMessages.Where(m => m.RegistrationId == registration.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.ToEmail, "erased").SetProperty(m => m.PayloadJson, "{}"), ct);
    }

    public async Task<WebinarRegistrantView> EraseRegistrationAsync(WebinarAdmin admin, string id, string registrationId, WebinarReasonRequest request, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.WebinarId == id, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        if (registration.AnonymisedAt is not null) return await RegistrantViewAsync(registrationId, ct);
        if (registration.Status != WebinarRegistrationStatuses.Cancelled)
        {
            registration.Status = WebinarRegistrationStatuses.Cancelled;
            registration.CancelledAt = clock.GetUtcNow();
            registration.CancelledReason = "Personal data erased";
        }

        await AnonymiseAsync(registration, ct);
        Audit(admin, "webinar.registration_erased", id, new { registrationId, reason = Clean(request.Reason, 300, "reason") });
        await db.SaveChangesAsync(ct);
        return await RegistrantViewAsync(registrationId, ct);
    }
}
