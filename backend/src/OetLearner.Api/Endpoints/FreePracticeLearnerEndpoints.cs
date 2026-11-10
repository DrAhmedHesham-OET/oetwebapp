using System.Security.Claims;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// The one learner-facing read of the Free Practice Campaign: whether the campaign currently covers this account. A flag only,
/// never a count or a remaining number, so a page can stop describing a start as paid while the campaign pays for it.
/// </summary>
public static class FreePracticeLearnerEndpoints
{
    public static IEndpointRouteBuilder MapFreePracticeLearnerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/free-practice")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/coverage", async (HttpContext http, IFreePracticeService service, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("Authenticated user id is required.");
            var availability = await service.GetAvailabilityAsync(userId, ct);
            return Results.Ok(new { covered = availability.Eligible });
        });

        return app;
    }
}
