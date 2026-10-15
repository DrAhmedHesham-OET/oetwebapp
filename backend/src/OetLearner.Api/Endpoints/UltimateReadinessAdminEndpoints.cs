using OetLearner.Api.Data;
using OetLearner.Api.Security;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Ultimate OET Course readiness report (owner order 2026-10-16). On-demand and admin-only: it reads production
/// content and plan configuration the way the candidate surfaces do and returns a PASS/WARN/FAIL list per
/// profession. Writes nothing, calls no AI provider, never scheduled, never in CI.
/// </summary>
public static class UltimateReadinessAdminEndpoints
{
    public static IEndpointRouteBuilder MapUltimateReadinessAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app
            .MapGroup("/v1/admin/ultimate-readiness")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser")
            .WithTags("UltimateReadiness");

        group.MapGet("", async (
                LearnerDbContext db,
                IRulebookLoader rulebooks,
                IWritingCataloguePreflightService writingCatalogue,
                TimeProvider clock,
                CancellationToken ct) =>
                Results.Ok(await UltimateReadinessCheck.RunAsync(db, rulebooks, writingCatalogue, clock, ct)))
            .WithAdminRead("AdminContentRead");

        return app;
    }
}
