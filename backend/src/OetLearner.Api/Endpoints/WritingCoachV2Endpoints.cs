using OetLearner.Api.Contracts;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

public static class WritingCoachV2Endpoints
{
    public static IEndpointRouteBuilder MapWritingCoachV2Endpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/writing/coach")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("writing-coach");

        group.MapPost("/hints", async (
            WritingCoachHintRequest request,
            HttpContext http,
            IWritingCoachServiceV2 service,
            CancellationToken ct) =>
        {
            var hints = await service.RequestHintsAsync(http.WritingV2UserId(), request, ct);
            return Results.Ok(new WritingCoachHintsResponse(hints));
        })
        .WithName("RequestWritingCoachHints");

        group.MapPost("/guided", async (
            WritingCoachGuidedRequest request,
            HttpContext http,
            IWritingCoachServiceV2 service,
            CancellationToken ct) =>
        {
            var guided = await service.RequestGuidedAsync(http.WritingV2UserId(), request, ct);
            return Results.Ok(guided);
        })
        .WithName("RequestWritingCoachGuided");

        group.MapPost("/compare", async (
            WritingCoachCompareRequest request,
            HttpContext http,
            IWritingCoachServiceV2 service,
            CancellationToken ct) =>
        {
            var comparison = await service.RequestCompareAsync(http.WritingV2UserId(), request, ct);
            return Results.Ok(comparison);
        })
        .WithName("CompareWritingCoach");

        return app;
    }
}
