using System.Security.Claims;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner Google Calendar connection (owner decision G05, F-117): connect, status, disconnect.
/// Busy times only. The OAuth callback is the one the tutor calendar already registered with
/// Google (<c>/v1/expert/private-speaking/calendar/google/callback</c>); that endpoint hands a
/// learner's signed state to <see cref="ICompanionCalendarService"/>, so connecting needs no new
/// Google configuration.
/// </summary>
public static class CompanionCalendarEndpoints
{
    public static IEndpointRouteBuilder MapCompanionCalendarEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/companion/calendar")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/status", async (
            HttpContext http,
            ICompanionCalendarService calendar,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            return Results.Ok(await calendar.GetStatusAsync(userId, ct));
        });

        group.MapPost("/google/connect", async (
            HttpContext http,
            ICompanionCalendarService calendar,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            return Results.Ok(await calendar.BuildConnectUrlAsync(userId, ct));
        });

        // Two-way sync (owner decision G05, 14 Oct 2026). Explicitly learner-triggered: the learner
        // decides when their plan is written to their calendar, and the pass reports exactly what it
        // did — including what it refused to touch.
        group.MapPost("/sync", async (
            HttpContext http,
            ICompanionCalendarService calendar,
            CancellationToken ct,
            int? days) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            return Results.Ok(await calendar.SyncAsync(userId, days ?? 14, ct));
        });

        group.MapDelete("/connection", async (
            HttpContext http,
            ICompanionCalendarService calendar,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            await calendar.DisconnectAsync(userId, ct);
            return Results.Ok(new { disconnected = true });
        });

        return app;
    }
}
