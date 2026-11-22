using System.Globalization;
using System.Security.Claims;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Webinars;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Webinars Management System (owner brief 21 Nov 2026, docs/WEBINARS.md).
/// <list type="bullet">
/// <item>Admin &gt; Webinars: <c>webinars:manage</c> edits events; <c>webinars:registrants</c> sees and acts on personal data and exports.</item>
/// <item>Public: the directory, event pages, registration, resend, calendar file, posters, and the personal join address (a random token).</item>
/// <item>Candidate: "My webinars" and the in-account Join button (own registrations only, linked by verified email).</item>
/// </list>
/// </summary>
public static class WebinarEndpoints
{
    private const string Read = "AdminWebinarsRead";
    private const string Manage = "AdminWebinarsManage";
    private const string People = "AdminWebinarsRegistrants";

    public static IEndpointRouteBuilder MapWebinarEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/webinars").RequireAuthorization("AdminOnly").RequireRateLimiting("PerUser");

        admin.MapGet("/", async (string? tab, string? q, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(tab, q, ct))).WithAdminRead(Read);
        admin.MapGet("/overview", async (WebinarService service, CancellationToken ct)
            => Results.Ok(await service.OverviewAsync(ct))).WithAdminRead(Read);
        admin.MapGet("/readiness", async (WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ReadinessAsync(ct))).WithAdminRead(Read);
        admin.MapGet("/zoom-account", async (string? host, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ZoomAccountAsync(host, ct))).WithAdminRead(Read);
        admin.MapGet("/reports", async (HttpRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ReportsAsync(Filter(request), ct))).WithAdminRead(Read);
        admin.MapGet("/export", async (HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            var (content, fileName) = await service.ExportCsvAsync(Admin(http), Filter(http.Request), ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(content, "text/csv; charset=utf-8", fileName);
        }).WithAdminRead(People);
        admin.MapPost("/", async (HttpContext http, WebinarCreateRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.CreateAsync(Admin(http), request, ct))).WithAdminWrite(Manage);

        admin.MapGet("/{id}", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.DetailAsync(id, ct))).WithAdminRead(Read);
        admin.MapPut("/{id}", async (string id, HttpContext http, WebinarInput input, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAsync(Admin(http), id, input, ct))).WithAdminWrite(Manage);
        admin.MapGet("/{id}/issues", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ValidateAsync(id, ct))).WithAdminRead(Read);
        admin.MapGet("/{id}/preview", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.PreviewPublicAsync(id, ct))).WithAdminRead(Read);
        admin.MapGet("/{id}/report", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ReportAsync(id, ct))).WithAdminRead(Read);
        admin.MapGet("/{id}/audit", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.AuditAsync(id, ct))).WithAdminRead(Read);

        admin.MapPost("/{id}/publish", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.PublishAsync(Admin(http), id, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/unpublish", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.UnpublishAsync(Admin(http), id, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/duplicate", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.DuplicateAsync(Admin(http), id, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/archive", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveAsync(Admin(http), id, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/restore", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RestoreAsync(Admin(http), id, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/reschedule", async (string id, HttpContext http, WebinarRescheduleRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RescheduleAsync(Admin(http), id, request, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/cancel", async (string id, HttpContext http, WebinarCancelRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.CancelAsync(Admin(http), id, request, ct))).WithAdminWrite(Manage);

        admin.MapPut("/{id}/zoom", async (string id, HttpContext http, WebinarZoomRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.ConfigureZoomAsync(Admin(http), id, request, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/zoom/create", async (string id, HttpContext http, WebinarZoomRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.CreateZoomEventAsync(Admin(http), id, request, ct))).WithAdminWrite(Manage);
        admin.MapPost("/{id}/zoom/sync", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.SyncZoomAsync(Admin(http), id, ct))).WithAdminWrite(Manage);

        admin.MapPost("/{id}/images/{kind}", async (string id, string kind, HttpContext http, IFormFile file, WebinarService service, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            return Results.Ok(await service.SetImageAsync(Admin(http), id, kind, stream, ct));
        }).DisableAntiforgery().WithAdminWrite(Manage);
        admin.MapDelete("/{id}/images/{kind}", async (string id, string kind, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RemoveImageAsync(Admin(http), id, kind, ct))).WithAdminWrite(Manage);

        admin.MapPost("/{id}/email/preview", async (string id, WebinarEmailPreviewRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.PreviewEmailAsync(id, request, ct))).WithAdminRead(Read);
        admin.MapPost("/{id}/email/test", async (string id, HttpContext http, WebinarEmailTestRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.SendTestEmailAsync(Admin(http), id, request, ct))).WithAdminWrite(Manage);

        admin.MapGet("/{id}/messages", async (string id, string? status, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.MessagesAsync(id, status, ct))).WithAdminRead(People);
        admin.MapPost("/{id}/messages/{messageId}/retry", async (string id, string messageId, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RetryMessageAsync(Admin(http), id, messageId, ct))).WithAdminWrite(People);

        admin.MapGet("/{id}/registrants", async (string id, string? emailStatus, HttpRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RegistrantsAsync(id, Filter(request), emailStatus, ct))).WithAdminRead(People);
        admin.MapGet("/{id}/unmatched", async (string id, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.UnmatchedParticipantsAsync(id, ct))).WithAdminRead(People);
        admin.MapGet("/{id}/registrants/{registrationId}", async (string id, string registrationId, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RegistrantDetailAsync(id, registrationId, ct))).WithAdminRead(People);
        admin.MapPost("/{id}/registrants/{registrationId}/resend", async (string id, string registrationId, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.AdminResendAsync(Admin(http), id, registrationId, ct))).WithAdminWrite(People);
        admin.MapPost("/{id}/registrants/{registrationId}/cancel", async (string id, string registrationId, HttpContext http, WebinarReasonRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.CancelRegistrationAsync(Admin(http), id, registrationId, request, ct))).WithAdminWrite(People);
        admin.MapPost("/{id}/registrants/{registrationId}/attendance", async (string id, string registrationId, HttpContext http, WebinarAttendanceCorrection request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.CorrectAttendanceAsync(Admin(http), id, registrationId, request, ct))).WithAdminWrite(People);
        admin.MapPost("/{id}/registrants/{registrationId}/retry-zoom", async (string id, string registrationId, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RetryZoomAsync(Admin(http), id, registrationId, ct))).WithAdminWrite(People);
        admin.MapPost("/{id}/registrants/{registrationId}/erase", async (string id, string registrationId, HttpContext http, WebinarReasonRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.EraseRegistrationAsync(Admin(http), id, registrationId, request, ct))).WithAdminWrite(People);
        admin.MapPost("/{id}/attendance/sync", async (string id, HttpContext http, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.SyncAttendanceAsync(Admin(http), id, ct))).WithAdminWrite(People);

        // Public by design. Nothing here returns a registrant's name, email, link or attendance.
        var pub = app.MapGroup("/v1/public/webinars").AllowAnonymous().RequireRateLimiting("PerUser");
        pub.MapGet("/", async (string? view, HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.PublicListAsync(view, ct));
        });
        pub.MapGet("/images/{file}", Image);
        pub.MapGet("/join/{token}", async (string token, HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            return Results.Redirect(await service.JoinTargetAsync(token, ct));
        });
        pub.MapGet("/{slug}", async (string slug, HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.PublicDetailAsync(slug, ct));
        });
        pub.MapGet("/{slug}/calendar.ics", async (string slug, WebinarService service, CancellationToken ct) =>
        {
            var (content, fileName) = await service.CalendarAsync(slug, ct);
            return Results.File(content, "text/calendar; charset=utf-8", fileName);
        });
        pub.MapPost("/{slug}/register", async (string slug, HttpContext http, WebinarRegisterRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(await service.RegisterAsync(slug, request, WebinarViewer.From(http.User), http.Connection.RemoteIpAddress?.ToString(), ct)));
        // The one-click public join link: POST (never GET) so link-preview crawlers from WhatsApp, Facebook or Telegram never register as guests.
        pub.MapPost("/{slug}/public-join", async (string slug, WebinarPublicJoinRequest? request, HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.PublicJoinAsync(slug, request?.GuestKey, http.Connection.RemoteIpAddress?.ToString(), ct));
        });
        pub.MapPost("/{slug}/resend", async (string slug, WebinarResendRequest request, WebinarService service, CancellationToken ct)
            => Results.Ok(new { message = await service.ResendAsync(slug, request, ct) }));

        var me = app.MapGroup("/v1/me/webinars").RequireAuthorization().RequireRateLimiting("PerUser");
        me.MapGet("/", async (HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.MyWebinarsAsync(WebinarViewer.From(http.User), ct));
        });
        me.MapPost("/registrations/{registrationId}/join", async (string registrationId, HttpContext http, WebinarService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.MyJoinAsync(WebinarViewer.From(http.User), registrationId, ct));
        });

        return app;
    }

    private static WebinarAdmin Admin(HttpContext http) => new(
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
        http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
        http.User.FindFirstValue(ClaimTypes.Email));

    private static WebinarReportFilter Filter(HttpRequest request)
    {
        string? Value(string name) => request.Query.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v.ToString()) ? v.ToString().Trim() : null;
        DateTimeOffset? Time(string name) => Value(name) is { } raw
                                             && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;
        return new WebinarReportFilter(Value("webinarId"), Time("from"), Time("to"), Value("eventStatus"), Value("country"), Value("profession"),
            Value("registrationStatus"), Value("attendanceStatus"), Value("q"));
    }

    private static async Task<IResult> Image(string file, HttpContext http, IFileStorage storage, CancellationToken ct)
    {
        if (!WebinarService.IsImageFile(file)) return Results.NotFound();
        try
        {
            var stream = await storage.OpenReadAsync(WebinarService.ImageStorageKey(file), ct);
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(stream, WebinarService.ImageContentType(file));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Results.NotFound();
        }
    }
}
