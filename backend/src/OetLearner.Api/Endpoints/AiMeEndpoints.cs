using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiManagement;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing AI endpoints: usage snapshot and credit balance.
///
/// Candidates never manage provider API keys or AI routing preferences: all AI
/// is platform-managed, so the former credential and preference routes under
/// <c>/v1/me/ai</c> were removed (owner directive 2026-10-19).
///
/// Authorisation: requires authenticated user. All endpoints are
/// per-user; UserId is taken from the JWT and never accepted from input.
/// </summary>
public static class AiMeEndpoints
{
    public static IEndpointRouteBuilder MapAiMeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/me/ai")
            .RequireAuthorization()
            .RequireRateLimiting("PerUser");

        group.MapGet("/usage", async (IAiQuotaService quota, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            var snapshot = await quota.GetUserPolicyAsync(userId, ct);
            return Results.Ok(snapshot);
        });

        group.MapGet("/credits", async (IAiCreditService credits, HttpContext http, CancellationToken ct, int? page, int? pageSize) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            var balance = await credits.GetBalanceAsync(userId, ct);
            var entries = await credits.ListAsync(userId, page ?? 1, pageSize ?? 25, ct);
            return Results.Ok(new { balance, entries });
        });

        return app;
    }
}
