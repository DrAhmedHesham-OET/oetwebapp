using System.Security.Claims;
using OetLearner.Api.Services.Security;

namespace OetLearner.Api.Endpoints;

public static class RecordingSessionEndpoints
{
    public static IEndpointRouteBuilder MapRecordingSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/recording-sessions")
            .RequireAuthorization("AdminRecordingSessions")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/config", async (string? userId, RecordingSessionService service, CancellationToken ct)
            => Results.Ok(await service.GetConfigAsync(userId, ct)));

        admin.MapGet("/", async (string? userId, string? status, int? limit, RecordingSessionService service, CancellationToken ct)
            => Results.Ok(await service.ListSessionsAsync(userId, status, limit ?? 100, ct)));

        admin.MapPost("/", async (
            StartRecordingSessionRequest request,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.StartSessionAsync(http.AdminId(), http.AdminName(), request, ct));
        })
        .RequireRateLimiting("PerUserWrite");

        admin.MapPost("/{id:guid}/revoke", async (
            Guid id,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct)
            => Results.Ok(await service.RevokeSessionAsync(http.AdminId(), http.AdminName(), id, ct)))
        .RequireRateLimiting("PerUserWrite");

        var clients = app.MapGroup("/v1/admin/recording-clients")
            .RequireAuthorization("AdminRecordingSessions")
            .RequireRateLimiting("PerUser");

        clients.MapGet("/", async (RecordingSessionService service, CancellationToken ct)
            => Results.Ok(await service.ListClientsAsync(ct)));

        clients.MapPost("/", async (
            CreateRecordingClientRequest request,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            return Results.Ok(await service.CreateClientAsync(http.AdminId(), http.AdminName(), request, ct));
        })
        .RequireRateLimiting("PerUserWrite");

        clients.MapPost("/{id}/revoke", async (
            string id,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct)
            => Results.Ok(await service.RevokeClientAsync(http.AdminId(), http.AdminName(), id, ct)))
        .RequireRateLimiting("PerUserWrite");

        // Machine-to-machine routes authenticated via Authorization: Bearer orc1_<id>_<secret> (never URL params or cookies).
        var machine = app.MapGroup("/v1/recording-sessions")
            .AllowAnonymous()
            .RequireRateLimiting("AuthBruteforce");

        machine.MapGet("/pending", async (HttpContext http, RecordingSessionService service, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            return Results.Ok(await service.ListPendingForClientAsync(http, ct));
        });

        machine.MapPost("/claim", async (
            ClaimRecordingSessionRequest request,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            return Results.Ok(await service.ClaimSessionAsync(http, request, ct));
        });

        machine.MapPost("/end", async (
            EndRecordingSessionRequest request,
            HttpContext http,
            RecordingSessionService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.Pragma = "no-cache";
            await service.EndSessionByClientAsync(http, request, ct);
            return Results.NoContent();
        });

        return app;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
