using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>
/// Webinars Management System (owner brief 21 Nov 2026, docs/WEBINARS.md). This part: the admin control centre (list, overview,
/// editor, validation, lifecycle, Zoom linking, images). Other parts: public registration and the candidate area
/// (<c>.Public.cs</c>), Zoom registrants and attendance (<c>.Zoom.cs</c>), emails (<c>.Messages.cs</c>), registrants and reports
/// (<c>.Reports.cs</c>).
/// </summary>
public sealed partial class WebinarService(
    LearnerDbContext db,
    ZoomMeetingService zoom,
    IFileStorage storage,
    PlatformLinkService links,
    IEmailSender sender,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    ILogger<WebinarService> log)
{
    public const string AuditType = "Webinar";

    private static ApiException NotFound() => ApiException.NotFound("webinar_not_found", "That webinar does not exist.");

    // ── Overview and list ─────────────────────────────────────────────────

    public async Task<WebinarReadiness> ReadinessAsync(CancellationToken ct)
    {
        var (ready, sandbox, reason) = await zoom.GetWebinarReadinessAsync(ct);
        return new WebinarReadiness(
            ready, sandbox, reason, await zoom.GetDefaultHostUserIdAsync(ct), Tunables.WebinarSupportEmail.Value,
            Tunables.WebinarProfessions.Value, DefaultZoneId(), Tunables.WebinarDefaultDurationMinutes.Value, WebinarEmail.Variables);
    }

    /// <summary>The Zoom account the website is connected to, as Zoom itself reports it (host email, licence type, meeting capacity).</summary>
    public async Task<ZoomHostAccount> ZoomAccountAsync(string? host, CancellationToken ct)
    {
        var hostUser = string.IsNullOrWhiteSpace(host) ? await zoom.GetDefaultHostUserIdAsync(ct) : host.Trim();
        if (string.IsNullOrWhiteSpace(hostUser))
            throw ApiException.ServiceUnavailable("zoom_host_missing", "No Zoom host is set. Set the default host in Admin > Settings > Zoom.");
        try
        {
            return await zoom.GetHostAccountAsync(hostUser, ct);
        }
        catch (ZoomApiException ex)
        {
            throw ApiException.ServiceUnavailable("zoom_account_unavailable", ex.Message);
        }
    }

    public async Task<WebinarOverview> OverviewAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var webinars = await db.Webinars.AsNoTracking().ToListAsync(ct);
        var counts = await CountsAsync(webinars.Select(w => w.Id).ToList(), ct);
        var items = webinars.Select(w => ToListItem(w, counts.GetValueOrDefault(w.Id) ?? EmptyCounts, now)).ToList();
        int Phase(string phase) => items.Count(i => i.Phase == phase);

        var emailFailures = await db.WebinarMessages.CountAsync(m => m.Status == WebinarMessageStatuses.Failed && m.Kind != WebinarMessageKinds.Test, ct);
        var emailUnconfirmed = await db.WebinarMessages.CountAsync(m => m.Status == WebinarMessageStatuses.Unconfirmed, ct);
        var completed = items.Where(i => i.Phase == WebinarRules.Phases.Completed).ToList();

        return new WebinarOverview(
            items.Count,
            Phase(WebinarRules.Phases.Draft),
            Phase(WebinarRules.Phases.Upcoming),
            Phase(WebinarRules.Phases.Live),
            completed.Count,
            Phase(WebinarRules.Phases.Cancelled),
            Phase(WebinarRules.Phases.Archived),
            items.Where(i => i.Phase is WebinarRules.Phases.Upcoming or WebinarRules.Phases.Live).Sum(i => i.Counts.Registered),
            completed.Sum(i => i.Counts.Attended),
            completed.Sum(i => i.Counts.Registered),
            emailFailures,
            emailUnconfirmed,
            items.Where(i => i.Phase != WebinarRules.Phases.Archived).Sum(i => i.Counts.ZoomFailed),
            completed.Count(i => i.AttendanceSyncStatus is WebinarAttendanceSyncStatuses.Failed or WebinarAttendanceSyncStatuses.Unavailable),
            items.Where(i => i.Phase is WebinarRules.Phases.Upcoming or WebinarRules.Phases.Live).OrderBy(i => i.StartsAt).Take(8).ToList(),
            await ReadinessAsync(ct));
    }

    public async Task<IReadOnlyList<WebinarListItem>> ListAsync(string? tab, string? search, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = db.Webinars.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(w => w.Title.ToLower().Contains(term) || w.Slug.Contains(term) || w.PresenterName.ToLower().Contains(term));
        }

        var webinars = await query.OrderByDescending(w => w.StartsAt).Take(1000).ToListAsync(ct);
        var counts = await CountsAsync(webinars.Select(w => w.Id).ToList(), ct);
        var items = webinars.Select(w => ToListItem(w, counts.GetValueOrDefault(w.Id) ?? EmptyCounts, now));
        var wanted = (tab ?? "all").Trim().ToLowerInvariant();
        if (wanted != "all")
        {
            items = items.Where(i => i.Phase == wanted);
        }
        else
        {
            items = items.Where(i => i.Phase != WebinarRules.Phases.Archived);
        }

        var list = items.ToList();
        return wanted is WebinarRules.Phases.Upcoming or WebinarRules.Phases.Live or WebinarRules.Phases.Draft
            ? list.OrderBy(i => i.StartsAt).ToList()
            : list;
    }

    public async Task<WebinarAdminView> DetailAsync(string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        return await ToViewAsync(webinar, ct);
    }

    // ── Create, edit, duplicate ───────────────────────────────────────────

    public async Task<WebinarAdminView> CreateAsync(WebinarAdmin admin, WebinarCreateRequest request, CancellationToken ct)
    {
        var title = Clean(request.Title, 200, "title") ?? "Untitled webinar";
        var now = clock.GetUtcNow();
        var zoneId = DefaultZoneId();
        var webinar = new Webinar
        {
            Id = WebinarRules.NewId("wbn"),
            Slug = await UniqueSlugAsync(WebinarRules.Slugify(title), null, ct),
            Title = title,
            PresenterName = Tunables.WebinarDefaultPresenter.Value.Trim().Length > 0 ? Tunables.WebinarDefaultPresenter.Value.Trim() : "Dr Ahmed Hesham",
            StartsAt = DefaultStart(now, zoneId),
            DurationMinutes = Tunables.WebinarDefaultDurationMinutes.Value,
            TimeZoneId = zoneId,
            ConfirmationSubject = Tunables.WebinarDefaultConfirmationSubject.Value,
            ConfirmationPreheader = NullIfBlank(Tunables.WebinarDefaultConfirmationPreheader.Value),
            ConfirmationBodyMarkup = Tunables.WebinarDefaultConfirmationBody.Value,
            ConfirmationCtaLabel = NullIfBlank(Tunables.WebinarDefaultCtaLabel.Value) ?? "Join on Zoom",
            ReminderHoursCsv = string.Join(',', WebinarRules.ParseReminderHours(Tunables.WebinarDefaultReminderHours.Value)),
            FollowUpSubject = NullIfBlank(Tunables.WebinarDefaultFollowUpSubject.Value),
            FollowUpBodyMarkup = Tunables.WebinarDefaultFollowUpBody.Value,
            CreatedByAdminId = admin.Id,
            CreatedByAdminName = Truncate(admin.Name, 128),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Webinars.Add(webinar);
        Audit(admin, "webinar.created", webinar.Id, new { webinar.Title, webinar.Slug });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> UpdateAsync(WebinarAdmin admin, string id, WebinarInput input, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status == WebinarStatuses.Archived) throw ApiException.Conflict("webinar_archived", "Restore this webinar before editing it.");
        var hasRegistrations = await db.WebinarRegistrations.AnyAsync(r => r.WebinarId == id, ct);
        var changed = new List<string>();

        void Set<T>(string name, T current, T next, Action<T> apply)
        {
            if (!EqualityComparer<T>.Default.Equals(current, next))
            {
                apply(next);
                changed.Add(name);
            }
        }

        var title = Clean(input.Title, 200, "title") ?? throw Field("title", "required", "Enter a title.");
        Set("title", webinar.Title, title, v => webinar.Title = v);
        Set("subtitle", webinar.Subtitle, Clean(input.Subtitle, 300, "subtitle"), v => webinar.Subtitle = v);

        var slug = Clean(input.Slug, 120, "slug")?.ToLowerInvariant() ?? webinar.Slug;
        if (slug != webinar.Slug)
        {
            if (webinar.Status != WebinarStatuses.Draft || hasRegistrations)
            {
                throw Field("slug", "slug_locked", "The web address cannot change after the webinar was published or has registrations: shared links would break.");
            }

            if (!WebinarRules.IsSlug(slug)) throw Field("slug", "slug_invalid", "Use 3-120 lower-case letters, numbers and single hyphens.");
            if (await db.Webinars.AnyAsync(w => w.Slug == slug && w.Id != id, ct)) throw Field("slug", "slug_taken", "Another webinar already uses that web address.");
            Set("slug", webinar.Slug, slug, v => webinar.Slug = v);
        }

        Set("description", webinar.DescriptionMarkup, CleanText(input.DescriptionMarkup, 20000, "descriptionMarkup"), v => webinar.DescriptionMarkup = v);
        Set("agenda", webinar.AgendaMarkup, CleanText(input.AgendaMarkup, 10000, "agendaMarkup"), v => webinar.AgendaMarkup = v);
        Set("presenter", webinar.PresenterName, Clean(input.PresenterName, 200, "presenterName") ?? throw Field("presenterName", "required", "Enter the presenter."), v => webinar.PresenterName = v);
        Set("presenterTitle", webinar.PresenterTitle, Clean(input.PresenterTitle, 200, "presenterTitle"), v => webinar.PresenterTitle = v);
        Set("presenterBio", webinar.PresenterBio, Clean(input.PresenterBio, 1000, "presenterBio"), v => webinar.PresenterBio = v);
        Set("posterAltText", webinar.PosterAltText, Clean(input.PosterAltText, 300, "posterAltText"), v => webinar.PosterAltText = v);
        Set("audience", webinar.Audience, Clean(input.Audience, 500, "audience"), v => webinar.Audience = v);
        var professions = (input.Professions ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var professionsCsv = professions.Count == 0 ? null : string.Join(',', professions);
        if (professionsCsv?.Length > 500) throw Field("professions", "too_long", "Too many professions selected.");
        Set("professions", webinar.ProfessionsCsv, professionsCsv, v => webinar.ProfessionsCsv = v);
        Set("language", webinar.Language, Clean(input.Language, 64, "language") ?? "English", v => webinar.Language = v);

        // Schedule: free while a draft; afterwards only through Reschedule (it notifies registrants and moves Zoom).
        var startsAt = input.StartsAt ?? webinar.StartsAt;
        var duration = input.DurationMinutes ?? webinar.DurationMinutes;
        var zoneId = Clean(input.TimeZoneId, 64, "timeZoneId") ?? webinar.TimeZoneId;
        if (!WebinarRules.TryZone(zoneId, out _)) throw Field("timeZoneId", "time_zone_invalid", "Choose a valid time zone (for example Europe/London).");
        if (duration is < 5 or > 1440) throw Field("durationMinutes", "duration_invalid", "The duration must be between 5 and 1,440 minutes.");
        var scheduleChanged = startsAt.UtcDateTime != webinar.StartsAt.UtcDateTime || duration != webinar.DurationMinutes || zoneId != webinar.TimeZoneId;
        if (scheduleChanged && webinar.Status != WebinarStatuses.Draft)
        {
            throw ApiException.Conflict("use_reschedule", "This webinar is not a draft: change its date, time, time zone or duration with Reschedule, which updates Zoom and can notify registrants.");
        }

        Set("startsAt", webinar.StartsAt, startsAt.ToUniversalTime(), v => webinar.StartsAt = v);
        Set("durationMinutes", webinar.DurationMinutes, duration, v => webinar.DurationMinutes = v);
        Set("timeZoneId", webinar.TimeZoneId, zoneId, v => webinar.TimeZoneId = v);
        Set("registrationOpensAt", webinar.RegistrationOpensAt, input.RegistrationOpensAt?.ToUniversalTime(), v => webinar.RegistrationOpensAt = v);
        Set("registrationClosesAt", webinar.RegistrationClosesAt, input.RegistrationClosesAt?.ToUniversalTime(), v => webinar.RegistrationClosesAt = v);

        var visibility = Clean(input.Visibility, 16, "visibility") ?? WebinarVisibilities.Public;
        if (!WebinarVisibilities.All.Contains(visibility)) throw Field("visibility", "invalid", "Choose public or unlisted.");
        Set("visibility", webinar.Visibility, visibility, v => webinar.Visibility = v);
        Set("isFeatured", webinar.IsFeatured, input.IsFeatured, v => webinar.IsFeatured = v);
        if (input.Capacity is < 1 or > 1_000_000) throw Field("capacity", "capacity_invalid", "Capacity must be at least 1, or empty for no limit.");
        Set("capacity", webinar.Capacity, input.Capacity, v => webinar.Capacity = v);
        Set("registrationDisabled", webinar.RegistrationDisabled, input.RegistrationDisabled, v => webinar.RegistrationDisabled = v);
        Set("phoneField", webinar.PhoneField, FieldMode(input.PhoneField, "phoneField"), v => webinar.PhoneField = v);
        Set("professionField", webinar.ProfessionField, FieldMode(input.ProfessionField, "professionField"), v => webinar.ProfessionField = v);
        Set("countryField", webinar.CountryField, FieldMode(input.CountryField, "countryField"), v => webinar.CountryField = v);

        var emailChanged = false;
        void SetEmail<T>(string name, T current, T next, Action<T> apply)
        {
            if (!EqualityComparer<T>.Default.Equals(current, next))
            {
                apply(next);
                changed.Add(name);
                emailChanged = true;
            }
        }

        SetEmail("confirmationSubject", webinar.ConfirmationSubject, Clean(input.ConfirmationSubject, 300, "confirmationSubject") ?? string.Empty, v => webinar.ConfirmationSubject = v);
        SetEmail("confirmationPreheader", webinar.ConfirmationPreheader, Clean(input.ConfirmationPreheader, 300, "confirmationPreheader"), v => webinar.ConfirmationPreheader = v);
        SetEmail("confirmationBody", webinar.ConfirmationBodyMarkup, CleanText(input.ConfirmationBodyMarkup, 20000, "confirmationBodyMarkup"), v => webinar.ConfirmationBodyMarkup = v);
        SetEmail("confirmationCtaLabel", webinar.ConfirmationCtaLabel, Clean(input.ConfirmationCtaLabel, 80, "confirmationCtaLabel") ?? string.Empty, v => webinar.ConfirmationCtaLabel = v);
        SetEmail("senderDisplayName", webinar.SenderDisplayName, Clean(input.SenderDisplayName, 128, "senderDisplayName"), v => webinar.SenderDisplayName = v);
        if (emailChanged) webinar.EmailVersion++;

        Set("remindersEnabled", webinar.RemindersEnabled, input.RemindersEnabled, v => webinar.RemindersEnabled = v);
        var reminderHours = string.Join(',', WebinarRules.ParseReminderHours(input.ReminderHoursCsv));
        Set("reminderHours", webinar.ReminderHoursCsv, reminderHours, v => webinar.ReminderHoursCsv = v);
        Set("followUpEnabled", webinar.FollowUpEnabled, input.FollowUpEnabled, v => webinar.FollowUpEnabled = v);
        Set("followUpSubject", webinar.FollowUpSubject, Clean(input.FollowUpSubject, 300, "followUpSubject"), v => webinar.FollowUpSubject = v);
        Set("followUpBody", webinar.FollowUpBodyMarkup, CleanText(input.FollowUpBodyMarkup, 20000, "followUpBodyMarkup"), v => webinar.FollowUpBodyMarkup = v);
        var followUpHours = input.FollowUpHoursAfter ?? webinar.FollowUpHoursAfter;
        if (followUpHours is < 0 or > 720) throw Field("followUpHoursAfter", "invalid", "Send the follow-up between 0 and 720 hours after the end.");
        Set("followUpHoursAfter", webinar.FollowUpHoursAfter, followUpHours, v => webinar.FollowUpHoursAfter = v);

        var recordingUrl = Clean(input.RecordingUrl, 1000, "recordingUrl");
        if (recordingUrl is not null && (!Uri.TryCreate(recordingUrl, UriKind.Absolute, out var recordingUri) || recordingUri.Scheme != Uri.UriSchemeHttps))
        {
            throw Field("recordingUrl", "url_invalid", "The recording link must be a full https:// address.");
        }

        Set("recordingUrl", webinar.RecordingUrl, recordingUrl, v => webinar.RecordingUrl = v);
        Set("resources", webinar.ResourcesMarkup, CleanText(input.ResourcesMarkup, 10000, "resourcesMarkup"), v => webinar.ResourcesMarkup = v);
        Set("replayPublished", webinar.ReplayPublished, input.ReplayPublished, v => webinar.ReplayPublished = v);
        Set("postEventNotes", webinar.PostEventNotes, Clean(input.PostEventNotes, 20000, "postEventNotes"), v => webinar.PostEventNotes = v);

        if (changed.Count > 0)
        {
            webinar.UpdatedAt = clock.GetUtcNow();
            if (scheduleChanged) webinar.AttendanceSyncDueAt = null;
            Audit(admin, emailChanged ? "webinar.updated_with_email_template" : "webinar.updated", id, new { fields = changed, emailVersion = webinar.EmailVersion });
            await db.SaveChangesAsync(ct);
        }

        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> DuplicateAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var source = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var now = clock.GetUtcNow();
        var start = source.StartsAt;
        while (start <= now.AddDays(1)) start = start.AddDays(7);

        var copy = new Webinar
        {
            Id = WebinarRules.NewId("wbn"),
            Slug = await UniqueSlugAsync(source.Slug + "-copy", null, ct),
            Title = Truncate(source.Title + " (copy)", 200),
            Subtitle = source.Subtitle,
            DescriptionMarkup = source.DescriptionMarkup,
            AgendaMarkup = source.AgendaMarkup,
            PresenterName = source.PresenterName,
            PresenterTitle = source.PresenterTitle,
            PresenterBio = source.PresenterBio,
            SpeakerPhotoKey = source.SpeakerPhotoKey,
            PosterKey = source.PosterKey,
            PosterAltText = source.PosterAltText,
            Audience = source.Audience,
            ProfessionsCsv = source.ProfessionsCsv,
            Language = source.Language,
            StartsAt = start,
            DurationMinutes = source.DurationMinutes,
            TimeZoneId = source.TimeZoneId,
            Visibility = source.Visibility,
            Capacity = source.Capacity,
            PhoneField = source.PhoneField,
            ProfessionField = source.ProfessionField,
            CountryField = source.CountryField,
            // A copy never silently reuses another event's Zoom registrants: API events are linked again; a manual shared link is kept.
            ZoomMode = source.ZoomMode == WebinarZoomModes.Manual ? WebinarZoomModes.Manual : WebinarZoomModes.None,
            ZoomEventType = source.ZoomEventType,
            ZoomHostUserId = source.ZoomHostUserId,
            ZoomJoinUrl = source.ZoomMode == WebinarZoomModes.Manual ? source.ZoomJoinUrl : null,
            ZoomSyncStatus = source.ZoomMode == WebinarZoomModes.Manual ? "manual" : "not_linked",
            ConfirmationSubject = source.ConfirmationSubject,
            ConfirmationPreheader = source.ConfirmationPreheader,
            ConfirmationBodyMarkup = source.ConfirmationBodyMarkup,
            ConfirmationCtaLabel = source.ConfirmationCtaLabel,
            SenderDisplayName = source.SenderDisplayName,
            RemindersEnabled = source.RemindersEnabled,
            ReminderHoursCsv = source.ReminderHoursCsv,
            FollowUpEnabled = source.FollowUpEnabled,
            FollowUpSubject = source.FollowUpSubject,
            FollowUpBodyMarkup = source.FollowUpBodyMarkup,
            FollowUpHoursAfter = source.FollowUpHoursAfter,
            DuplicatedFromId = source.Id,
            CreatedByAdminId = admin.Id,
            CreatedByAdminName = Truncate(admin.Name, 128),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Webinars.Add(copy);
        Audit(admin, "webinar.duplicated", copy.Id, new { from = source.Id, copy.Slug });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(copy, ct);
    }

    // ── Lifecycle ────────────────────────────────────────────────────────

    public async Task<WebinarAdminView> PublishAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            throw ApiException.Conflict("webinar_not_publishable", "A cancelled or archived webinar cannot be published. Duplicate it to run it again.");
        }

        var issues = await IssuesAsync(webinar, ct);
        var blocking = issues.Where(i => i.Blocking).ToList();
        if (blocking.Count > 0)
        {
            throw ApiException.Validation("webinar_not_ready", "Fix these before publishing: " + string.Join(" ", blocking.Select(i => i.Message)),
                blocking.Select(i => new ApiFieldError(i.Field, i.Code, i.Message)));
        }

        var previous = webinar.Status;
        var now = clock.GetUtcNow();
        webinar.Status = WebinarStatuses.Published;
        webinar.PublishedAt ??= now;
        webinar.UpdatedAt = now;
        ScheduleAttendanceSync(webinar);
        Audit(admin, "webinar.published", id, new { from = previous });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> UnpublishAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status != WebinarStatuses.Published) throw ApiException.Conflict("webinar_not_published", "Only a published webinar can be unpublished.");
        webinar.Status = WebinarStatuses.Draft;
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.unpublished", id, new { });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> ArchiveAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var phase = WebinarRules.Phase(webinar, clock.GetUtcNow());
        if (phase is WebinarRules.Phases.Upcoming or WebinarRules.Phases.Live)
        {
            throw ApiException.Conflict("webinar_active", "An upcoming or live webinar cannot be archived. Cancel or unpublish it first.");
        }

        if (webinar.Status == WebinarStatuses.Archived) return await ToViewAsync(webinar, ct);
        var previous = webinar.Status;
        webinar.Status = WebinarStatuses.Archived;
        webinar.ArchivedAt = clock.GetUtcNow();
        webinar.UpdatedAt = webinar.ArchivedAt.Value;
        Audit(admin, "webinar.archived", id, new { from = previous });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> RestoreAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status != WebinarStatuses.Archived) throw ApiException.Conflict("webinar_not_archived", "Only an archived webinar can be restored.");
        // Restored webinars return as published past events if they ran, otherwise as drafts.
        webinar.Status = webinar.PublishedAt is not null && webinar.CancelledAt is null && WebinarRules.EndsAt(webinar) <= clock.GetUtcNow()
            ? WebinarStatuses.Published
            : webinar.CancelledAt is not null ? WebinarStatuses.Cancelled : WebinarStatuses.Draft;
        webinar.ArchivedAt = null;
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.restored", id, new { to = webinar.Status });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> RescheduleAsync(WebinarAdmin admin, string id, WebinarRescheduleRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            throw ApiException.Conflict("webinar_not_reschedulable", "A cancelled or archived webinar cannot be rescheduled. Duplicate it instead.");
        }

        var now = clock.GetUtcNow();
        var zoneId = Clean(request.TimeZoneId, 64, "timeZoneId") ?? webinar.TimeZoneId;
        if (!WebinarRules.TryZone(zoneId, out _)) throw Field("timeZoneId", "time_zone_invalid", "Choose a valid time zone.");
        if (request.StartsAt <= now) throw Field("startsAt", "start_in_past", "The new start must be in the future.");
        if (request.DurationMinutes is < 5 or > 1440) throw Field("durationMinutes", "duration_invalid", "The duration must be between 5 and 1,440 minutes.");
        var newStart = request.StartsAt.ToUniversalTime();
        if (newStart.UtcDateTime == webinar.StartsAt.UtcDateTime && request.DurationMinutes == webinar.DurationMinutes && zoneId == webinar.TimeZoneId)
        {
            throw ApiException.Validation("schedule_unchanged", "The new schedule is the same as the current one.");
        }

        // Zoom first: if Zoom refuses, nothing changes here and the admin sees why.
        if (webinar.ZoomMode == WebinarZoomModes.Api && !string.IsNullOrWhiteSpace(webinar.ZoomEventId))
        {
            try
            {
                await zoom.UpdateWebinarEventScheduleAsync(webinar.ZoomEventType, webinar.ZoomEventId!, webinar.ZoomOccurrenceId, webinar.Title, newStart,
                    request.DurationMinutes, zoneId, ct);
            }
            catch (ZoomApiException ex)
            {
                throw ApiException.ServiceUnavailable("zoom_update_failed", $"{ex.Message} Nothing was changed; try again or update the time in Zoom first.");
            }
        }

        var previousText = WebinarRules.FormatFull(webinar.StartsAt, webinar.TimeZoneId);
        var before = new { webinar.StartsAt, webinar.DurationMinutes, webinar.TimeZoneId };
        webinar.StartsAt = newStart;
        webinar.DurationMinutes = request.DurationMinutes;
        webinar.TimeZoneId = zoneId;
        webinar.ScheduleVersion++;
        webinar.RescheduledAt = now;
        webinar.UpdatedAt = now;
        webinar.AttendanceSyncAttempts = 0;
        ScheduleAttendanceSync(webinar);

        var notified = 0;
        if (request.NotifyRegistrants && webinar.Status == WebinarStatuses.Published)
        {
            var registrations = await db.WebinarRegistrations
                .Where(r => r.WebinarId == id && r.Status == WebinarRegistrationStatuses.Confirmed && r.AnonymisedAt == null
                            && (r.Source == null || r.Source != WebinarRules.PublicJoinSource))
                .ToListAsync(ct);
            foreach (var registration in registrations)
            {
                Enqueue(webinar, registration, WebinarMessageKinds.Rescheduled, $"{registration.Id}:rescheduled:v{webinar.ScheduleVersion}",
                    new MessagePayload(PreviousTime: previousText, AdminMessage: Clean(request.AdminMessage, 2000, "adminMessage")), admin.Name);
                notified++;
            }
        }

        Audit(admin, "webinar.rescheduled", id, new
        {
            before,
            after = new { webinar.StartsAt, webinar.DurationMinutes, webinar.TimeZoneId },
            notify = request.NotifyRegistrants,
            notified,
        });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> CancelAsync(WebinarAdmin admin, string id, WebinarCancelRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            throw ApiException.Conflict("webinar_not_cancellable", "This webinar is already cancelled or archived.");
        }

        if (WebinarRules.Phase(webinar, clock.GetUtcNow()) == WebinarRules.Phases.Completed)
        {
            throw ApiException.Conflict("webinar_completed", "A webinar that has already taken place cannot be cancelled. Archive it instead.");
        }

        var now = clock.GetUtcNow();
        var wasPublished = webinar.Status == WebinarStatuses.Published;
        webinar.Status = WebinarStatuses.Cancelled;
        webinar.CancelledAt = now;
        webinar.CancellationReason = Clean(request.Reason, 500, "reason");
        webinar.UpdatedAt = now;
        webinar.AttendanceSyncDueAt = null;

        var notified = 0;
        if (request.NotifyRegistrants && wasPublished)
        {
            var registrations = await db.WebinarRegistrations
                .Where(r => r.WebinarId == id && r.Status != WebinarRegistrationStatuses.Cancelled && r.Status != WebinarRegistrationStatuses.Failed && r.AnonymisedAt == null
                            && (r.Source == null || r.Source != WebinarRules.PublicJoinSource))
                .ToListAsync(ct);
            foreach (var registration in registrations)
            {
                Enqueue(webinar, registration, WebinarMessageKinds.Cancelled, $"{registration.Id}:cancelled",
                    new MessagePayload(AdminMessage: Clean(request.AdminMessage, 2000, "adminMessage")), admin.Name);
                notified++;
            }
        }

        Audit(admin, "webinar.cancelled", id, new { reason = webinar.CancellationReason, notify = request.NotifyRegistrants, notified });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<IReadOnlyList<WebinarIssue>> ValidateAsync(string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        return await IssuesAsync(webinar, ct);
    }

    // ── Zoom linking ─────────────────────────────────────────────────────

    public async Task<WebinarAdminView> ConfigureZoomAsync(WebinarAdmin admin, string id, WebinarZoomRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            throw ApiException.Conflict("webinar_closed", "Zoom settings of a cancelled or archived webinar cannot change.");
        }

        var mode = Clean(request.Mode, 16, "mode") ?? WebinarZoomModes.None;
        if (!WebinarZoomModes.All.Contains(mode)) throw Field("mode", "invalid", "Choose the Zoom API, a manual link, or none.");
        var eventType = Clean(request.EventType, 16, "eventType") ?? WebinarZoomEventTypes.Meeting;
        if (!WebinarZoomEventTypes.All.Contains(eventType)) throw Field("eventType", "invalid", "Choose Zoom Meeting or Zoom Webinar.");

        var activeRegistrations = await db.WebinarRegistrations
            .Where(r => r.WebinarId == id && r.Status != WebinarRegistrationStatuses.Cancelled && r.AnonymisedAt == null)
            .ToListAsync(ct);
        if (mode == WebinarZoomModes.None && activeRegistrations.Count > 0)
        {
            throw ApiException.Conflict("zoom_required", "This webinar has registrants, so it needs a Zoom session (API or manual link).");
        }

        var before = new { webinar.ZoomMode, webinar.ZoomEventType, webinar.ZoomEventId, webinar.ZoomOccurrenceId, Link = SafeLinkForAudit(webinar.ZoomJoinUrl) };
        var hostUserId = Clean(request.HostUserId, 128, "hostUserId");

        if (mode == WebinarZoomModes.Manual)
        {
            var url = Clean(request.JoinUrl, 1000, "joinUrl");
            var problem = WebinarRules.ZoomJoinUrlProblem(url);
            if (problem is not null) throw Field("joinUrl", "zoom_link_invalid", problem);
            webinar.ZoomMode = WebinarZoomModes.Manual;
            webinar.ZoomEventType = eventType;
            webinar.ZoomJoinUrl = url;
            webinar.ZoomEventId = ExtractZoomId(url);
            webinar.ZoomOccurrenceId = null;
            webinar.ZoomHostUserId = hostUserId;
            webinar.ZoomApprovalType = null;
            webinar.ZoomSyncStatus = "manual";
            webinar.ZoomSyncError = null;
            webinar.ZoomSyncedAt = clock.GetUtcNow();
        }
        else if (mode == WebinarZoomModes.Api)
        {
            var eventId = new string((Clean(request.EventId, 40, "eventId") ?? string.Empty).Where(char.IsDigit).ToArray());
            if (eventId.Length is < 9 or > 13) throw Field("eventId", "zoom_id_invalid", "Enter the Zoom meeting or webinar ID (9 to 13 digits), or use Create in Zoom.");
            webinar.ZoomMode = WebinarZoomModes.Api;
            webinar.ZoomEventType = eventType;
            webinar.ZoomEventId = eventId;
            webinar.ZoomOccurrenceId = Clean(request.OccurrenceId, 32, "occurrenceId");
            webinar.ZoomHostUserId = hostUserId;
            await SyncZoomEventAsync(webinar, ct);
        }
        else
        {
            webinar.ZoomMode = WebinarZoomModes.None;
            webinar.ZoomEventId = null;
            webinar.ZoomOccurrenceId = null;
            webinar.ZoomJoinUrl = null;
            webinar.ZoomApprovalType = null;
            webinar.ZoomSyncStatus = "not_linked";
            webinar.ZoomSyncError = null;
        }

        var reprovisioned = ReprovisionAfterZoomChange(webinar, activeRegistrations, request.NotifyRegistrants, Clean(request.AdminMessage, 2000, "adminMessage"), admin.Name,
            linkChanged: before.Link != SafeLinkForAudit(webinar.ZoomJoinUrl) || before.ZoomEventId != webinar.ZoomEventId || before.ZoomMode != webinar.ZoomMode);
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.zoom_changed", id, new
        {
            before,
            after = new { webinar.ZoomMode, webinar.ZoomEventType, webinar.ZoomEventId, webinar.ZoomOccurrenceId, Link = SafeLinkForAudit(webinar.ZoomJoinUrl), webinar.ZoomSyncStatus },
            reprovisioned,
            notify = request.NotifyRegistrants,
        });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> CreateZoomEventAsync(WebinarAdmin admin, string id, WebinarZoomRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.Status is WebinarStatuses.Cancelled or WebinarStatuses.Archived)
        {
            throw ApiException.Conflict("webinar_closed", "Zoom settings of a cancelled or archived webinar cannot change.");
        }

        if (webinar.StartsAt <= clock.GetUtcNow()) throw ApiException.Validation("start_in_past", "Set a future start time before creating the Zoom session.");
        var eventType = Clean(request.EventType, 16, "eventType") ?? WebinarZoomEventTypes.Meeting;
        if (!WebinarZoomEventTypes.All.Contains(eventType)) throw Field("eventType", "invalid", "Choose Zoom Meeting or Zoom Webinar.");
        var (ready, _, reason) = await zoom.GetWebinarReadinessAsync(ct);
        if (!ready) throw ApiException.Conflict("zoom_not_ready", reason ?? "Zoom is not connected.");

        ZoomEventInfo created;
        try
        {
            created = await zoom.CreateWebinarEventAsync(eventType, Clean(request.HostUserId, 128, "hostUserId"), webinar.Title, webinar.StartsAt,
                webinar.DurationMinutes, webinar.TimeZoneId, WebinarRules.Summary(webinar.DescriptionMarkup, 1500), ct);
        }
        catch (ZoomApiException ex)
        {
            throw ApiException.ServiceUnavailable("zoom_create_failed", ex.Message + (eventType == WebinarZoomEventTypes.Webinar
                ? " A Zoom Webinar needs a Zoom Webinars licence on the host user; use Zoom Meeting otherwise."
                : string.Empty));
        }

        var activeRegistrations = await db.WebinarRegistrations
            .Where(r => r.WebinarId == id && r.Status != WebinarRegistrationStatuses.Cancelled && r.AnonymisedAt == null)
            .ToListAsync(ct);
        var previous = new { webinar.ZoomMode, webinar.ZoomEventId };
        webinar.ZoomMode = WebinarZoomModes.Api;
        webinar.ZoomEventType = eventType;
        webinar.ZoomEventId = created.Id;
        webinar.ZoomOccurrenceId = null;
        webinar.ZoomHostUserId = Clean(request.HostUserId, 128, "hostUserId");
        webinar.ZoomApprovalType = created.ApprovalType ?? 0;
        webinar.ZoomJoinUrl = created.JoinUrl;
        webinar.ZoomSyncStatus = "synced";
        webinar.ZoomSyncError = null;
        webinar.ZoomSyncedAt = clock.GetUtcNow();
        webinar.UpdatedAt = webinar.ZoomSyncedAt.Value;
        var reprovisioned = ReprovisionAfterZoomChange(webinar, activeRegistrations, request.NotifyRegistrants, Clean(request.AdminMessage, 2000, "adminMessage"), admin.Name, linkChanged: true);
        Audit(admin, "webinar.zoom_created", id, new { previous, eventType, zoomEventId = created.Id, reprovisioned });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> SyncZoomAsync(WebinarAdmin admin, string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (webinar.ZoomMode != WebinarZoomModes.Api) throw ApiException.Conflict("zoom_not_api", "Only a Zoom session linked through the API can be synced.");
        await SyncZoomEventAsync(webinar, ct);
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.zoom_synced", id, new { webinar.ZoomSyncStatus, webinar.ZoomApprovalType, error = webinar.ZoomSyncError });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    /// <summary>Reads the linked Zoom event: approval type, generic link, occurrence. Never throws: the state is stored for the admin.</summary>
    private async Task SyncZoomEventAsync(Webinar webinar, CancellationToken ct)
    {
        webinar.ZoomSyncedAt = clock.GetUtcNow();
        try
        {
            var info = await zoom.GetWebinarEventAsync(webinar.ZoomEventType, webinar.ZoomEventId!, ct);
            webinar.ZoomApprovalType = info.ApprovalType;
            webinar.ZoomJoinUrl = info.JoinUrl;
            if (info.Occurrences.Count > 0)
            {
                if (string.IsNullOrWhiteSpace(webinar.ZoomOccurrenceId))
                {
                    // A recurring Zoom event: pick the occurrence at this webinar's start, so evidence maps to the right session.
                    var match = info.Occurrences.FirstOrDefault(o => Math.Abs((o.StartTime - webinar.StartsAt).TotalMinutes) <= 5);
                    webinar.ZoomOccurrenceId = match?.OccurrenceId;
                }
                else if (info.Occurrences.All(o => o.OccurrenceId != webinar.ZoomOccurrenceId))
                {
                    webinar.ZoomSyncStatus = "error";
                    webinar.ZoomSyncError = "The occurrence ID is not one of this Zoom event's occurrences.";
                    return;
                }
            }

            webinar.ZoomSyncStatus = "synced";
            webinar.ZoomSyncError = null;
        }
        catch (ZoomApiException ex)
        {
            webinar.ZoomSyncStatus = "error";
            webinar.ZoomSyncError = Truncate(ex.Message, 500);
        }
    }

    /// <summary>
    /// After the Zoom session behind a webinar changes, everyone whose personal link belongs to the old session gets a new one.
    /// API mode: back to provisioning (the worker creates the new Zoom registrant, then emails the new link if asked).
    /// Manual mode: confirmed at once (the personal fallback address now leads to the new link).
    /// </summary>
    private int ReprovisionAfterZoomChange(Webinar webinar, List<WebinarRegistration> registrations, bool notify, string? adminMessage, string requestedBy, bool linkChanged)
    {
        if (!linkChanged) return 0;
        var now = clock.GetUtcNow();
        var count = 0;
        foreach (var registration in registrations.Where(r => r.Status != WebinarRegistrationStatuses.Cancelled))
        {
            if (webinar.ZoomMode == WebinarZoomModes.Api)
            {
                if (registration.ZoomEventIdProvisioned == webinar.ZoomEventId && registration.Status == WebinarRegistrationStatuses.Confirmed) continue;
                var hadInvitation = registration.ConfirmationSentAt is not null;
                registration.Status = WebinarRegistrationStatuses.Provisioning;
                registration.ZoomRegistrantId = null;
                registration.ZoomJoinUrl = null;
                registration.ZoomEventIdProvisioned = null;
                registration.ZoomAttempts = 0;
                registration.ZoomNextAttemptAt = null;
                registration.ZoomError = null;
                registration.ZoomStatus = hadInvitation ? (notify ? ReprovisionNotify : ReprovisionSilent) : null;
                registration.UpdatedAt = now;
                count++;
            }
            else if (webinar.ZoomMode == WebinarZoomModes.Manual)
            {
                var wasConfirmed = registration.Status == WebinarRegistrationStatuses.Confirmed && registration.ConfirmationSentAt is not null;
                registration.Status = WebinarRegistrationStatuses.Confirmed;
                registration.ZoomRegistrantId = null;
                registration.ZoomJoinUrl = null;
                registration.ZoomEventIdProvisioned = null;
                registration.ZoomError = null;
                registration.ZoomStatus = null;
                registration.UpdatedAt = now;
                if (!wasConfirmed && registration.ConfirmationSentAt is null)
                {
                    // Checks the outbox first: a confirmation already queued for this person is never added twice.
                    QueueInvitationAfterProvisioning(webinar, registration, null);
                }
                else if (notify)
                {
                    Enqueue(webinar, registration, WebinarMessageKinds.Updated, $"{registration.Id}:updated:{now.UtcTicks}", new MessagePayload(AdminMessage: adminMessage), requestedBy);
                }

                count++;
            }
        }

        return count;
    }

    internal const string ReprovisionNotify = "reprovision_notify";
    internal const string ReprovisionSilent = "reprovision_silent";

    // ── Images ───────────────────────────────────────────────────────────

    public async Task<WebinarAdminView> SetImageAsync(WebinarAdmin admin, string id, string kind, Stream content, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (kind is not ("poster" or "speaker")) throw ApiException.Validation("image_kind", "Upload a poster or a speaker photo.");
        var maxBytes = Tunables.WebinarImageMaxKb.Value * 1024L;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0) throw ApiException.Validation("image_empty", "That file is empty.");
        if (buffer.Length > maxBytes) throw ApiException.Validation("image_too_large", $"The image is larger than {Tunables.WebinarImageMaxKb.Value} KB. Use a smaller JPG, PNG or WEBP.");
        var extension = SniffImage(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)) ?? throw ApiException.Validation("image_type", "Upload a JPG, PNG or WEBP image.");
        var file = $"{Guid.NewGuid():N}.{extension}";
        buffer.Position = 0;
        await storage.WriteAsync(ImageStorageKey(file), buffer, ct);
        if (kind == "poster") webinar.PosterKey = file; else webinar.SpeakerPhotoKey = file;
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.image_set", id, new { kind, file, bytes = buffer.Length });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public async Task<WebinarAdminView> RemoveImageAsync(WebinarAdmin admin, string id, string kind, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        if (kind == "poster") webinar.PosterKey = null;
        else if (kind == "speaker") webinar.SpeakerPhotoKey = null;
        else throw ApiException.Validation("image_kind", "Choose the poster or the speaker photo.");
        webinar.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.image_removed", id, new { kind });
        await db.SaveChangesAsync(ct);
        return await ToViewAsync(webinar, ct);
    }

    public static string ImageStorageKey(string file) => $"webinars/images/{file}";

    public static bool IsImageFile(string? file)
        => file is { Length: >= 36 and <= 40 } && System.Text.RegularExpressions.Regex.IsMatch(file, "^[a-f0-9]{32}\\.(jpg|png|webp)\\z");

    public static string ImageContentType(string file) => file.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
        : file.EndsWith(".webp", StringComparison.Ordinal) ? "image/webp" : "image/jpeg";

    /// <summary>API-relative path; the web app loads it through its same-origin proxy, emails use the absolute API address.</summary>
    public static string? ImagePath(string? file) => file is null ? null : $"/v1/public/webinars/images/{file}";

    private static string? SniffImage(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 12 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "jpg";
        if (bytes.Length > 12 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "png";
        if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return "webp";
        return null;
    }

    // ── Audit ────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<WebinarAuditView>> AuditAsync(string id, CancellationToken ct)
    {
        if (!await db.Webinars.AnyAsync(w => w.Id == id, ct)) throw NotFound();
        return await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == AuditType && a.ResourceId == id)
            .OrderByDescending(a => a.OccurredAt)
            .Take(300)
            .Select(a => new WebinarAuditView(a.Id, a.OccurredAt, a.ActorName, a.Action, a.Details ?? string.Empty))
            .ToListAsync(ct);
    }

    private void Audit(WebinarAdmin admin, string action, string webinarId, object details)
        => AuditAs(admin.Id, admin.Name, action, webinarId, details);

    private void AuditAs(string actorId, string actorName, string action, string webinarId, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = Truncate(actorId, 64),
            ActorName = Truncate(actorName, 128),
            Action = action,
            ResourceType = AuditType,
            ResourceId = Truncate(webinarId, 64),
            Details = JsonSerializer.Serialize(details),
            OccurredAt = clock.GetUtcNow(),
        });

    // ── Validation (publish gate) ────────────────────────────────────────

    private async Task<List<WebinarIssue>> IssuesAsync(Webinar w, CancellationToken ct)
    {
        var issues = new List<WebinarIssue>();
        var now = clock.GetUtcNow();
        void Block(string field, string code, string message) => issues.Add(new WebinarIssue(field, code, message, true));
        void Warn(string field, string code, string message) => issues.Add(new WebinarIssue(field, code, message, false));

        if (string.IsNullOrWhiteSpace(w.Title)) Block("title", "title_missing", "Enter a title.");
        if (string.IsNullOrWhiteSpace(w.PresenterName)) Block("presenterName", "presenter_missing", "Enter the presenter.");
        if (string.IsNullOrWhiteSpace(w.DescriptionMarkup)) Warn("descriptionMarkup", "description_missing", "Add a description so visitors know what the webinar covers.");
        if (string.IsNullOrWhiteSpace(w.AgendaMarkup)) Warn("agendaMarkup", "agenda_missing", "Add an agenda.");
        if (!WebinarRules.IsSlug(w.Slug)) Block("slug", "slug_invalid", "The web address is not valid.");

        if (w.Status != WebinarStatuses.Published && w.StartsAt <= now) Block("startsAt", "start_in_past", "The start time is in the past. Choose a future date and time.");
        if (w.DurationMinutes is < 10 or > 600) Block("durationMinutes", "duration_invalid", "The duration must be between 10 and 600 minutes.");
        if (!WebinarRules.TryZone(w.TimeZoneId, out _)) Block("timeZoneId", "time_zone_invalid", "Choose a valid time zone.");

        if (w.RegistrationOpensAt is { } opens && w.RegistrationClosesAt is { } closes && closes <= opens)
        {
            Block("registrationClosesAt", "window_invalid", "Registration closes before it opens.");
        }

        if (w.RegistrationClosesAt is { } closeAt && closeAt <= now && WebinarRules.EndsAt(w) > now)
        {
            Warn("registrationClosesAt", "window_closed", "The registration window has already closed, so nobody can register. Check the closing time.");
        }

        if (w.RegistrationOpensAt is { } openAt && openAt >= w.StartsAt) Warn("registrationOpensAt", "opens_after_start", "Registration opens only after the webinar starts.");
        if (w.RegistrationClosesAt is { } closeTime && closeTime < w.StartsAt.AddHours(-48)) Warn("registrationClosesAt", "closes_early", "Registration closes more than two days before the start.");
        if (w.RegistrationDisabled) Warn("registrationDisabled", "registration_disabled", "Registration is switched off: the page shows the event but nobody can register.");
        if (w.Capacity is < 1) Block("capacity", "capacity_invalid", "Capacity must be at least 1, or empty for no limit.");

        switch (w.ZoomMode)
        {
            case WebinarZoomModes.None:
                Block("zoom", "zoom_missing", "Link a Zoom session (Create in Zoom, link an existing ID, or enter a manual joining link).");
                break;
            case WebinarZoomModes.Manual:
                if (WebinarRules.ZoomJoinUrlProblem(w.ZoomJoinUrl) is { } problem) Block("zoom", "zoom_link_invalid", problem);
                Warn("zoom", "attendance_limited", "Manual link mode: everyone uses the same Zoom link, so individual attendance tracking is limited and unmatched people stay Unverified.");
                break;
            case WebinarZoomModes.Api:
                var (ready, _, reason) = await zoom.GetWebinarReadinessAsync(ct);
                if (!ready) Block("zoom", "zoom_not_ready", reason ?? "Zoom is not connected.");
                if (string.IsNullOrWhiteSpace(w.ZoomEventId)) Block("zoom", "zoom_id_missing", "Link the Zoom meeting or webinar ID.");
                else if (w.ZoomSyncStatus != "synced") Block("zoom", "zoom_not_synced", "The Zoom session could not be read" + (w.ZoomSyncError is null ? "." : $": {w.ZoomSyncError}") + " Use Re-sync from Zoom.");
                if (w.ZoomApprovalType == 2) Block("zoom", "zoom_registration_off", "Registration is switched off on this Zoom session, so no personal links can be created. Turn registration on in Zoom (or use Create in Zoom), then Re-sync.");
                if (w.ZoomApprovalType == 1) Warn("zoom", "zoom_manual_approval", "Zoom approves registrants manually: invitations are held as 'pending' until you approve each registrant in Zoom.");
                if (!string.IsNullOrWhiteSpace(w.ZoomEventId))
                {
                    var overlapping = await db.Webinars.AsNoTracking()
                        .Where(o => o.Id != w.Id && o.ZoomEventId == w.ZoomEventId && o.Status == WebinarStatuses.Published)
                        .Select(o => new { o.Title, o.StartsAt, o.DurationMinutes })
                        .ToListAsync(ct);
                    var end = WebinarRules.EndsAt(w);
                    if (overlapping.Any(o => o.StartsAt < end.AddHours(3) && o.StartsAt.AddMinutes(o.DurationMinutes) > w.StartsAt.AddHours(-3)))
                    {
                        Warn("zoom", "zoom_id_shared", "Another published webinar uses the same Zoom ID within three hours of this one: attendance could not be told apart. Use a separate Zoom session.");
                    }
                }

                break;
        }

        if (string.IsNullOrWhiteSpace(w.ConfirmationSubject)) Block("confirmationSubject", "subject_missing", "Enter the confirmation email subject.");
        if (!WebinarEmail.ContainsVariable(w.ConfirmationBodyMarkup, "join_url")) Block("confirmationBodyMarkup", "join_url_missing", "The confirmation email must contain {{join_url}} (the personal joining link).");
        if (string.IsNullOrWhiteSpace(w.ConfirmationCtaLabel)) Block("confirmationCtaLabel", "cta_missing", "Enter the Join button label.");
        foreach (var unknown in WebinarEmail.UnknownVariables(w.ConfirmationSubject).Concat(WebinarEmail.UnknownVariables(w.ConfirmationBodyMarkup))
                     .Concat(WebinarEmail.UnknownVariables(w.ConfirmationPreheader)).Distinct())
        {
            Block("confirmationBodyMarkup", "unknown_variable", $"Unknown variable {{{{{unknown}}}}} in the confirmation email.");
        }

        if (!WebinarEmail.ContainsVariable(Tunables.WebinarReminderBody.Value, "join_url") && w.RemindersEnabled)
        {
            Warn("reminders", "reminder_join_url", "The reminder message (Admin > Settings > Webinars) has no {{join_url}}; the Join button is still included.");
        }

        if (w.RemindersEnabled && WebinarRules.ParseReminderHours(w.ReminderHoursCsv).Count == 0) Warn("reminderHoursCsv", "reminders_empty", "Reminders are on but no reminder time is set.");
        if (w.FollowUpEnabled && (string.IsNullOrWhiteSpace(w.FollowUpSubject) || string.IsNullOrWhiteSpace(w.FollowUpBodyMarkup)))
        {
            Block("followUp", "follow_up_incomplete", "The follow-up email is on but has no subject or message.");
        }

        if (w.ReplayPublished && string.IsNullOrWhiteSpace(w.RecordingUrl) && string.IsNullOrWhiteSpace(w.ResourcesMarkup))
        {
            Warn("replayPublished", "replay_empty", "Replay is published but there is no recording link or resources.");
        }

        if (w.PosterKey is not null && string.IsNullOrWhiteSpace(w.PosterAltText)) Warn("posterAltText", "alt_missing", "Describe the poster for people using screen readers.");
        if (w.LastTestEmailVersion != w.EmailVersion) Warn("confirmationEmail", "test_not_sent", "Send yourself a test of the current confirmation email before publishing.");
        return issues;
    }

    // ── Mapping ──────────────────────────────────────────────────────────

    private static readonly WebinarCounts EmptyCounts = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private async Task<Dictionary<string, WebinarCounts>> CountsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<string, WebinarCounts>();
        var idList = ids.ToList();
        var rows = await db.WebinarRegistrations.AsNoTracking()
            .Where(r => idList.Contains(r.WebinarId) && (r.Source == null || r.Source != WebinarRules.PublicJoinSource))
            .Select(r => new { r.WebinarId, r.Status, r.AttendanceStatus, r.EmailStatus, r.TotalDurationSeconds })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.WebinarId).ToDictionary(g => g.Key, g =>
        {
            var active = g.Where(r => r.Status != WebinarRegistrationStatuses.Cancelled).ToList();
            return new WebinarCounts(
                active.Count,
                active.Count(r => r.Status == WebinarRegistrationStatuses.Confirmed),
                active.Count(r => r.Status == WebinarRegistrationStatuses.PendingApproval),
                active.Count(r => r.Status == WebinarRegistrationStatuses.Provisioning),
                active.Count(r => r.Status == WebinarRegistrationStatuses.Failed),
                g.Count(r => r.Status == WebinarRegistrationStatuses.Cancelled),
                active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Attended),
                active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.NotAttended),
                active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Unverified),
                active.Count(r => r.AttendanceStatus == WebinarAttendanceStatuses.Registered),
                active.Count(r => r.EmailStatus == "sent"),
                active.Count(r => r.EmailStatus == "failed"),
                active.Count(r => r.EmailStatus == "pending"),
                active.Sum(r => (long)(r.TotalDurationSeconds ?? 0)));
        });
    }

    private WebinarListItem ToListItem(Webinar w, WebinarCounts counts, DateTimeOffset now)
        => new(w.Id, w.Slug, w.Title, w.Status, WebinarRules.Phase(w, now), WebinarRules.RegistrationState(w, counts.Registered, now), w.StartsAt,
            w.DurationMinutes, w.TimeZoneId, WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId), w.Visibility, w.IsFeatured, w.Capacity, w.ZoomMode,
            w.AttendanceSyncStatus, counts);

    private async Task<WebinarAdminView> ToViewAsync(Webinar w, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var counts = (await CountsAsync([w.Id], ct)).GetValueOrDefault(w.Id) ?? EmptyCounts;
        var issues = await IssuesAsync(w, ct);
        return new WebinarAdminView(
            w.Id, w.Slug, w.Title, w.Subtitle, w.DescriptionMarkup, w.AgendaMarkup, w.PresenterName, w.PresenterTitle, w.PresenterBio,
            ImagePath(w.SpeakerPhotoKey), ImagePath(w.PosterKey), w.PosterAltText, w.Audience, SplitCsv(w.ProfessionsCsv), w.Language,
            w.StartsAt, WebinarRules.EndsAt(w), w.DurationMinutes, w.TimeZoneId, WebinarRules.ZoneLabel(w.TimeZoneId, w.StartsAt),
            WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId), WebinarRules.Conversions(w.StartsAt, w.TimeZoneId, Tunables.WebinarEmailExtraTimeZones.Value),
            w.RegistrationOpensAt, w.RegistrationClosesAt, w.Status, WebinarRules.Phase(w, now), WebinarRules.RegistrationState(w, counts.Registered, now),
            w.Visibility, w.IsFeatured, w.Capacity, w.RegistrationDisabled, w.PhoneField, w.ProfessionField, w.CountryField,
            w.ZoomMode, w.ZoomEventType, w.ZoomEventId, w.ZoomOccurrenceId, w.ZoomHostUserId, w.ZoomApprovalType, w.ZoomJoinUrl, w.ZoomSyncStatus,
            w.ZoomSyncError, w.ZoomSyncedAt, w.ConfirmationSubject, w.ConfirmationPreheader, w.ConfirmationBodyMarkup, w.ConfirmationCtaLabel,
            w.SenderDisplayName, w.EmailVersion, w.LastTestEmailAt is not null && w.LastTestEmailVersion == w.EmailVersion, w.LastTestEmailAt,
            w.LastTestEmailTo, w.RemindersEnabled, w.ReminderHoursCsv, w.FollowUpEnabled, w.FollowUpSubject, w.FollowUpBodyMarkup,
            w.FollowUpHoursAfter, w.RecordingUrl, w.ResourcesMarkup, w.ReplayPublished, w.PostEventNotes, w.AttendanceSyncStatus,
            w.AttendanceSyncedAt, w.AttendanceSyncError, w.AttendanceSyncDueAt, w.UnmatchedParticipants, w.ScheduleVersion, w.PublishedAt,
            w.CancelledAt, w.CancellationReason, w.ArchivedAt, w.RescheduledAt, w.DuplicatedFromId, w.CreatedByAdminName, w.CreatedAt,
            w.UpdatedAt, links.BuildWebUrl($"/webinars/{w.Slug}"), counts, issues);
    }

    // ── Small helpers ────────────────────────────────────────────────────

    private void ScheduleAttendanceSync(Webinar webinar)
    {
        if (webinar.ZoomMode == WebinarZoomModes.None) return;
        webinar.AttendanceSyncDueAt = WebinarRules.EndsAt(webinar).AddMinutes(Tunables.WebinarAttendanceSyncDelayMinutes.Value);
    }

    private static string DefaultZoneId()
        => WebinarRules.TryZone(Tunables.WebinarDefaultTimeZone.Value, out _) ? Tunables.WebinarDefaultTimeZone.Value.Trim() : "Europe/London";

    /// <summary>Two weeks ahead at 18:00 in the event zone (DST-correct).</summary>
    private static DateTimeOffset DefaultStart(DateTimeOffset now, string zoneId)
    {
        var zone = WebinarRules.Zone(zoneId);
        var local = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(14).AddHours(18);
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    private async Task<string> UniqueSlugAsync(string baseSlug, string? exceptId, CancellationToken ct)
    {
        var root = WebinarRules.IsSlug(baseSlug) ? baseSlug : WebinarRules.Slugify(baseSlug);
        if (root.Length > 110) root = root[..110].Trim('-');
        var candidate = root;
        for (var n = 2; await db.Webinars.AnyAsync(w => w.Slug == candidate && w.Id != exceptId, ct); n++)
        {
            candidate = $"{root}-{n}";
        }

        return candidate;
    }

    private static string? ExtractZoomId(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var id = segments.Length >= 2 ? new string(segments[1].Where(char.IsDigit).ToArray()) : string.Empty;
        return id.Length is >= 9 and <= 13 ? id : null;
    }

    /// <summary>A link for the audit trail without its password/token query.</summary>
    private static string? SafeLinkForAudit(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? $"{uri.Host}{uri.AbsolutePath}" : null;

    internal static IReadOnlyList<string> SplitCsv(string? csv)
        => (csv ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string FieldMode(string? value, string field)
    {
        var mode = string.IsNullOrWhiteSpace(value) ? WebinarFieldModes.Optional : value.Trim();
        return WebinarFieldModes.All.Contains(mode) ? mode : throw Field(field, "invalid", "Choose hidden, optional or required.");
    }

    private static ApiException Field(string field, string code, string message)
        => ApiException.Validation(code, message, [new ApiFieldError(field, code, message)]);

    private static string? Clean(string? value, int max, string field)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw Field(field, "too_long", $"That text is too long (at most {max:N0} characters).");
        return text;
    }

    private static string CleanText(string? value, int max, string field)
    {
        var text = (value ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (text.Length > max) throw Field(field, "too_long", $"That text is too long (at most {max:N0} characters).");
        return text;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string Truncate(string? value, int max) => string.IsNullOrEmpty(value) ? string.Empty : value.Length <= max ? value : value[..max];
}
