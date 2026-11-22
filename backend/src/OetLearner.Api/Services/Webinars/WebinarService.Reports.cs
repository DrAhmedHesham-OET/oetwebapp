using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Webinars;

/// <summary>Registrant management, the per-webinar report, cross-event reporting and the CSV export (authorised admins only).</summary>
public sealed partial class WebinarService
{
    // ── Registrants ──────────────────────────────────────────────────────

    public async Task<IReadOnlyList<WebinarRegistrantView>> RegistrantsAsync(string id, WebinarReportFilter filter, string? emailStatus, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var registrations = ApplyRegistrantFilter(db.WebinarRegistrations.AsNoTracking().Where(r => r.WebinarId == id), filter);
        if (!string.IsNullOrWhiteSpace(emailStatus)) registrations = registrations.Where(r => r.EmailStatus == emailStatus);
        var rows = await registrations.OrderByDescending(r => r.CreatedAt).Take(5000).ToListAsync(ct);
        return rows.Select(r => ToRegistrantView(r, webinar.Title)).ToList();
    }

    public async Task<WebinarRegistrantDetail> RegistrantDetailAsync(string id, string registrationId, CancellationToken ct)
    {
        var view = await RegistrantViewAsync(registrationId, ct);
        if (view.WebinarId != id) throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        var messages = await db.WebinarMessages.AsNoTracking().Where(m => m.RegistrationId == registrationId).OrderByDescending(m => m.CreatedAt).ToListAsync(ct);
        var segments = await db.WebinarAttendanceSegments.AsNoTracking().Where(s => s.RegistrationId == registrationId).OrderBy(s => s.JoinAt).ToListAsync(ct);
        return new WebinarRegistrantDetail(
            view,
            messages.Select(ToMessageView).ToList(),
            segments.Select(s => new WebinarSegmentView(s.Id, s.RegistrationId, s.DisplayName, s.Email, s.JoinAt, s.LeaveAt, s.DurationSeconds, s.MatchedBy, s.ZoomInstanceUuid, s.SyncedAt)).ToList());
    }

    /// <summary>Participants in the last Zoom report that matched no registration (the reason registrants may stay Unverified).</summary>
    public async Task<IReadOnlyList<WebinarSegmentView>> UnmatchedParticipantsAsync(string id, CancellationToken ct)
    {
        if (!await db.Webinars.AnyAsync(w => w.Id == id, ct)) throw NotFound();
        var segments = await db.WebinarAttendanceSegments.AsNoTracking()
            .Where(s => s.WebinarId == id && s.RegistrationId == null)
            .OrderBy(s => s.JoinAt)
            .Take(2000)
            .ToListAsync(ct);
        return segments.Select(s => new WebinarSegmentView(s.Id, null, s.DisplayName, s.Email, s.JoinAt, s.LeaveAt, s.DurationSeconds, s.MatchedBy, s.ZoomInstanceUuid, s.SyncedAt)).ToList();
    }

    private async Task<WebinarRegistrantView> RegistrantViewAsync(string registrationId, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == registrationId, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        var title = await db.Webinars.AsNoTracking().Where(w => w.Id == registration.WebinarId).Select(w => w.Title).FirstOrDefaultAsync(ct) ?? string.Empty;
        return ToRegistrantView(registration, title);
    }

    private static WebinarRegistrantView ToRegistrantView(WebinarRegistration r, string title)
        => new(r.Id, r.WebinarId, title, r.FirstName, r.LastName, r.Email, r.Phone, r.Profession, r.Country, r.MarketingConsent, r.MarketingConsentAt,
            r.PrivacyPolicyVersion, r.Source, r.SourceCampaign, r.UserId is not null, r.Status, r.ZoomRegistrantId, r.ZoomStatus, r.ZoomError, r.ZoomAttempts,
            r.EmailStatus, r.ConfirmationSentAt, r.LastEmailAttemptAt, r.LastEmailError, r.ResendCount, r.AttendanceStatus, r.AttendanceSource, r.FirstJoinAt,
            r.LastLeaveAt, r.TotalDurationSeconds, r.JoinCount, r.AttendanceSyncedAt, r.AttendanceOverrideReason, r.AttendanceOverrideBy, r.AttendanceOverrideAt,
            r.CancelledAt, r.CancelledReason, r.AnonymisedAt, r.CreatedAt);

    private static IQueryable<WebinarRegistration> ApplyRegistrantFilter(IQueryable<WebinarRegistration> query, WebinarReportFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(r => r.EmailNormalized.Contains(term) || r.FirstName.ToLower().Contains(term) || r.LastName.ToLower().Contains(term)
                                     || (r.Phone != null && r.Phone.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(filter.RegistrationStatus)) query = query.Where(r => r.Status == filter.RegistrationStatus);
        if (!string.IsNullOrWhiteSpace(filter.AttendanceStatus)) query = query.Where(r => r.AttendanceStatus == filter.AttendanceStatus);
        if (!string.IsNullOrWhiteSpace(filter.Country)) query = query.Where(r => r.Country == filter.Country);
        if (!string.IsNullOrWhiteSpace(filter.Profession)) query = query.Where(r => r.Profession == filter.Profession);
        return query;
    }

    public async Task<WebinarRegistrantView> AdminResendAsync(WebinarAdmin admin, string id, string registrationId, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.WebinarId == id, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        var webinar = await db.Webinars.FirstAsync(w => w.Id == id, ct);
        if (registration.AnonymisedAt is not null || registration.Status == WebinarRegistrationStatuses.Cancelled)
        {
            throw ApiException.Conflict("registration_inactive", "This registration is cancelled.");
        }

        if (webinar.Status == WebinarStatuses.Cancelled) throw ApiException.Conflict("webinar_cancelled", "This webinar is cancelled; its joining links no longer work.");
        if (registration.Status is not (WebinarRegistrationStatuses.Confirmed or WebinarRegistrationStatuses.PendingApproval))
        {
            throw ApiException.Conflict("no_link_yet", "This registrant has no Zoom joining link yet. Use Retry Zoom first.");
        }

        var now = clock.GetUtcNow();
        var message = Enqueue(webinar, registration, WebinarMessageKinds.Resend, $"{registration.Id}:resend:{now.UtcTicks}", null, admin.Name);
        Audit(admin, "webinar.invitation_resent", id, new { registrationId });
        await db.SaveChangesAsync(ct);
        await SendMessageAsync(message.Id, ct);
        return await RegistrantViewAsync(registrationId, ct);
    }

    public async Task<WebinarRegistrantView> CancelRegistrationAsync(WebinarAdmin admin, string id, string registrationId, WebinarReasonRequest request, CancellationToken ct)
    {
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.Id == registrationId && r.WebinarId == id, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "That registration does not exist.");
        if (registration.Status == WebinarRegistrationStatuses.Cancelled) return await RegistrantViewAsync(registrationId, ct);
        var webinar = await db.Webinars.FirstAsync(w => w.Id == id, ct);

        // The personal Zoom link stops working too (best effort: Zoom being down must not block the cancellation).
        string? zoomNote = null;
        if (webinar.ZoomMode == WebinarZoomModes.Api && !string.IsNullOrWhiteSpace(registration.ZoomRegistrantId) && !string.IsNullOrWhiteSpace(registration.ZoomEventIdProvisioned))
        {
            try
            {
                await zoom.CancelWebinarRegistrantAsync(webinar.ZoomEventType, registration.ZoomEventIdProvisioned!, webinar.ZoomOccurrenceId, registration.ZoomRegistrantId!,
                    registration.Email, ct);
                zoomNote = "cancelled in Zoom";
            }
            catch (ZoomApiException ex)
            {
                zoomNote = "Zoom not updated: " + ex.Message;
            }
        }

        var now = clock.GetUtcNow();
        registration.Status = WebinarRegistrationStatuses.Cancelled;
        registration.CancelledAt = now;
        registration.CancelledReason = Clean(request.Reason, 300, "reason") ?? "Cancelled by an admin";
        registration.ZoomNextAttemptAt = null;
        registration.UpdatedAt = now;
        Audit(admin, "webinar.registration_cancelled", id, new { registrationId, reason = registration.CancelledReason, zoom = zoomNote });
        await db.SaveChangesAsync(ct);
        return await RegistrantViewAsync(registrationId, ct);
    }

    // ── Reports ──────────────────────────────────────────────────────────

    public async Task<WebinarReport> ReportAsync(string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var registrations = await db.WebinarRegistrations.AsNoTracking().Where(r => r.WebinarId == id).ToListAsync(ct);
        return BuildReport(webinar, registrations, clock.GetUtcNow());
    }

    public async Task<WebinarReportsSummary> ReportsAsync(WebinarReportFilter filter, CancellationToken ct)
    {
        var (webinars, registrations) = await FilteredAsync(filter, ct);
        var now = clock.GetUtcNow();
        var byWebinar = registrations.GroupBy(r => r.WebinarId).ToDictionary(g => g.Key, g => g.ToList());
        var reports = webinars
            .Select(w => BuildReport(w, byWebinar.GetValueOrDefault(w.Id) ?? [], now))
            .OrderByDescending(r => r.StartsAt)
            .ToList();
        var total = reports.Sum(r => r.Registrations);
        var confirmed = reports.Sum(r => r.Confirmed);
        var attended = reports.Sum(r => r.Attended);
        var noShow = reports.Sum(r => r.NoShow);
        var unverified = reports.Sum(r => r.Unverified);
        var invited = registrations.Count(r => r.Status != WebinarRegistrationStatuses.Cancelled && r.EmailStatus == "sent");
        return new WebinarReportsSummary(reports, total, confirmed, attended, noShow, unverified, Rate(attended, attended + noShow), Funnel(total, confirmed, invited, attended));
    }

    /// <summary>
    /// Brief section 5.1. Every count is unique registrants; cancelled registrations are reported separately and never counted
    /// as registered, confirmed, absent or unverified. The show-up rate uses only registrants whose attendance is determinable.
    /// </summary>
    private static WebinarReport BuildReport(Webinar w, List<WebinarRegistration> everyone, DateTimeOffset now)
    {
        // Public-link guests (no form, no real email) are reported on their own line, never as website registrants.
        var guests = everyone.Where(r => r.Source == WebinarRules.PublicJoinSource && r.Status != WebinarRegistrationStatuses.Cancelled).ToList();
        var all = everyone.Where(r => r.Source != WebinarRules.PublicJoinSource).ToList();
        var active = all.Where(r => r.Status != WebinarRegistrationStatuses.Cancelled).ToList();
        var confirmed = active.Count(r => r.Status == WebinarRegistrationStatuses.Confirmed);
        var attended = active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended);
        var noShow = active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.NotAttended);
        var unverified = active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Unverified);
        var awaiting = active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Registered);
        var withDuration = active.Where(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended && r.TotalDurationSeconds.HasValue).ToList();
        var totalDuration = withDuration.Sum(r => (long)r.TotalDurationSeconds!.Value);
        var invited = active.Count(r => r.EmailStatus == "sent");

        static IReadOnlyList<WebinarBreakdownRow> Breakdown(IEnumerable<WebinarRegistration> rows, Func<WebinarRegistration, string?> key)
            => rows.GroupBy(r => string.IsNullOrWhiteSpace(key(r)) ? "Not given" : key(r)!.Trim())
                .Select(g => new WebinarBreakdownRow(g.Key, g.Count(), g.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended)))
                .OrderByDescending(r => r.Registrations)
                .ThenBy(r => r.Label)
                .ToList();

        return new WebinarReport(
            w.Id, w.Title, w.StartsAt, WebinarRules.Phase(w, now), w.ZoomMode, w.ZoomMode == WebinarZoomModes.Manual,
            active.Count, confirmed, attended, noShow, unverified, awaiting, all.Count - active.Count,
            Rate(attended, attended + noShow), attended + noShow,
            totalDuration, withDuration.Count == 0 ? null : (int)(totalDuration / withDuration.Count), withDuration.Count,
            invited, active.Count(r => r.EmailStatus == "failed"), active.Count(r => r.EmailStatus == "pending"),
            active.Max(r => r.LastEmailAttemptAt),
            w.AttendanceSyncStatus, w.AttendanceSyncedAt, w.UnmatchedParticipants,
            Funnel(active.Count, confirmed, invited, attended),
            Breakdown(active, r => r.Profession),
            Breakdown(active, r => r.Country),
            Breakdown(active, r => r.Source),
            guests.Count, guests.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended));
    }

    private static double? Rate(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    private static IReadOnlyList<WebinarFunnelStep> Funnel(int registered, int confirmed, int invited, int attended)
        =>
        [
            new("Registered", registered, registered == 0 ? null : 100),
            new("Confirmed in Zoom", confirmed, Rate(confirmed, registered)),
            new("Invitation delivered to the provider", invited, Rate(invited, registered)),
            new("Attended (verified)", attended, Rate(attended, registered)),
        ];

    private async Task<(List<Webinar> Webinars, List<WebinarRegistration> Registrations)> FilteredAsync(WebinarReportFilter filter, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var webinarQuery = db.Webinars.AsNoTracking().Where(w => w.Status != WebinarStatuses.Draft);
        if (!string.IsNullOrWhiteSpace(filter.WebinarId)) webinarQuery = webinarQuery.Where(w => w.Id == filter.WebinarId);
        if (filter.From is { } from) webinarQuery = webinarQuery.Where(w => w.StartsAt >= from);
        if (filter.To is { } to) webinarQuery = webinarQuery.Where(w => w.StartsAt <= to);
        var webinars = await webinarQuery.ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(filter.EventStatus))
        {
            webinars = webinars.Where(w => WebinarRules.Phase(w, now) == filter.EventStatus).ToList();
        }

        var ids = webinars.Select(w => w.Id).ToList();
        var registrations = await ApplyRegistrantFilter(db.WebinarRegistrations.AsNoTracking().Where(r => ids.Contains(r.WebinarId)), filter).ToListAsync(ct);
        return (webinars, registrations);
    }

    // ── CSV ──────────────────────────────────────────────────────────────

    public async Task<(byte[] Content, string FileName)> ExportCsvAsync(WebinarAdmin admin, WebinarReportFilter filter, CancellationToken ct)
    {
        var (webinars, registrations) = await FilteredAsync(filter, ct);
        var byId = webinars.ToDictionary(w => w.Id);
        string Time(DateTimeOffset? value) => value?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? string.Empty;

        var csv = new StringBuilder();
        string[] header =
        [
            "Webinar", "Webinar start (UTC)", "Webinar time zone", "Webinar local start", "Registration ID", "First name", "Last name", "Email", "WhatsApp / mobile",
            "Profession", "Country", "Registered at (UTC)", "Registration status", "Zoom registrant ID", "Zoom status", "Email status", "Invitation sent at (UTC)",
            "Last email error", "Attendance status", "Attendance source", "First join (UTC)", "Last leave (UTC)", "Minutes in Zoom", "Joins", "Correction reason",
            "Corrected by", "Source", "Campaign", "Marketing consent", "Marketing consent at (UTC)", "Privacy notice version", "Linked account", "Cancelled at (UTC)",
        ];
        csv.AppendLine(string.Join(',', header.Select(WebinarRules.CsvText)));
        foreach (var r in registrations.OrderBy(r => byId[r.WebinarId].StartsAt).ThenBy(r => r.CreatedAt))
        {
            var w = byId[r.WebinarId];
            string[] cells =
            [
                w.Title, Time(w.StartsAt), w.TimeZoneId, WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId), r.Id, r.FirstName, r.LastName, r.Email, r.Phone ?? string.Empty,
                r.Profession ?? string.Empty, r.Country ?? string.Empty, Time(r.CreatedAt), r.Status, r.ZoomRegistrantId ?? string.Empty, r.ZoomStatus ?? string.Empty,
                r.EmailStatus, Time(r.ConfirmationSentAt), r.LastEmailError ?? string.Empty, r.AttendanceStatus, r.AttendanceSource ?? string.Empty,
                Time(r.FirstJoinAt), Time(r.LastLeaveAt),
                r.TotalDurationSeconds.HasValue ? Math.Round(r.TotalDurationSeconds.Value / 60.0, 1).ToString(CultureInfo.InvariantCulture) : string.Empty,
                r.JoinCount.ToString(CultureInfo.InvariantCulture), r.AttendanceOverrideReason ?? string.Empty, r.AttendanceOverrideBy ?? string.Empty,
                r.Source ?? string.Empty, r.SourceCampaign ?? string.Empty, r.MarketingConsent ? "yes" : "no", Time(r.MarketingConsentAt), r.PrivacyPolicyVersion,
                r.UserId is null ? "no" : "yes", Time(r.CancelledAt),
            ];
            csv.AppendLine(string.Join(',', cells.Select(WebinarRules.CsvText)));
        }

        var scope = filter.WebinarId is not null && byId.TryGetValue(filter.WebinarId, out var single) ? single.Slug : "webinars";
        AuditAs(admin.Id, admin.Name, "webinar.registrants_exported", filter.WebinarId ?? "all",
            new { filter.WebinarId, filter.From, filter.To, filter.EventStatus, filter.Country, filter.Profession, filter.RegistrationStatus, filter.AttendanceStatus, rows = registrations.Count });
        await db.SaveChangesAsync(ct);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return (bytes, $"{scope}-registrants-{clock.GetUtcNow():yyyyMMdd-HHmm}.csv");
    }
}
