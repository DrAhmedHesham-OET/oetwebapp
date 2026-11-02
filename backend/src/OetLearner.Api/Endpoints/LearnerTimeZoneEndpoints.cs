using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// One request body for both "follow my device" and "I chose this zone". <c>Mode</c> is <c>auto</c> or <c>manual</c> (omit it for a
/// plain device report), <c>TimeZone</c> is the IANA id of a manual choice, <c>DeviceTimeZone</c> is what the browser or app reports.
/// </summary>
public sealed record LearnerTimeZoneRequest(string? Mode, string? TimeZone, string? DeviceTimeZone);

/// <summary>
/// The candidate's display time zone (owner handover 2 Nov 2026, section 04). Mapped from <see cref="NotificationEndpoints"/> so no
/// separate registration is needed. Deliberately NOT behind the freeze write gate: a subscription freeze pauses paid access only,
/// so a candidate can always read and change their time zone.
/// </summary>
public static class LearnerTimeZoneEndpoints
{
    public static IEndpointRouteBuilder MapLearnerTimeZoneEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/me/time-zone")
            .RequireAuthorization()
            .RequireRateLimiting("PerUser");

        group.MapGet("/", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var learnerId = await ResolveLearnerIdAsync(http, db, ct);
            return Results.Ok(await LearnerTimeZone.GetAsync(db, learnerId, ct));
        });

        group.MapPut("/", async (HttpContext http, LearnerTimeZoneRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            var learnerId = await ResolveLearnerIdAsync(http, db, ct);
            return Results.Ok(await LearnerTimeZone.UpdateAsync(db, learnerId, request.Mode, request.TimeZone, request.DeviceTimeZone, ct));
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private static async Task<string> ResolveLearnerIdAsync(HttpContext http, LearnerDbContext db, CancellationToken ct)
    {
        var authAccountId = http.User.FindFirstValue(AuthTokenService.AuthAccountIdClaimType)
            ?? throw new InvalidOperationException("Authenticated auth account id is required.");

        var learnerId = await db.Users
            .AsNoTracking()
            .Where(user => user.AuthAccountId == authAccountId && user.Role == ApplicationUserRoles.Learner)
            .Select(user => user.Id)
            .FirstOrDefaultAsync(ct);

        return learnerId ?? throw ApiException.Forbidden("learner_only", "Time zone settings are only available to candidate accounts.");
    }
}
