using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using OetLearner.Api.Services.AccessActivation;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Candidate access confirmation (brief of 20 Oct 2026).
///
/// <list type="bullet">
///   <item><c>GET /v1/me/active-access</c> - every course, package, Recalls product and assessment entitlement the learner can
///   use right now (Primary is a highlight, never a filter).</item>
///   <item><c>GET /v1/me/access-activations/pending</c> and <c>POST /v1/me/access-activations/acknowledge</c> - the one-time
///   dashboard confirmation, acknowledged on the SERVER so it holds across devices and refreshes.</item>
///   <item><c>GET /v1/admin/access-activations</c> and <c>POST /v1/admin/access-activations/{id}/resend-email</c> - the
///   admin delivery ledger (event, masked recipient, item, timestamps, send status, error) with a safe resend.</item>
/// </list>
/// All learner routes read only the authenticated learner's own rows; nothing here is reachable for another learner.
/// </summary>
public static class LearnerAccessActivationEndpoints
{
    public static IEndpointRouteBuilder MapLearnerAccessActivationEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/v1/me").RequireAuthorization();

        me.MapGet("/active-access", GetActiveAccess);
        me.MapGet("/access-activations/pending", GetPending);
        me.MapPost("/access-activations/acknowledge", Acknowledge);

        var admin = app
            .MapGroup("/v1/admin/access-activations")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser")
            .WithTags("AccessActivations");

        admin.MapGet("", async (
                LearnerAccessActivationService service,
                string? status,
                string? userId,
                int? take,
                CancellationToken ct) =>
                Results.Ok(await service.ListLedgerAsync(status, userId, take ?? 100, ct)))
            .WithAdminRead("AdminNotifications");

        admin.MapPost("/{activationId}/resend-email", async (
                string activationId,
                LearnerAccessActivationService service,
                CancellationToken ct) =>
            {
                var (sent, reason) = await service.ResendEmailAsync(activationId, ct);
                return sent
                    ? Results.Ok(new { sent = true })
                    : Results.Conflict(new { sent = false, reason });
            })
            .WithAdminWrite("AdminNotifications");

        return app;
    }

    private static string GetUserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static async Task<Ok<LearnerActiveAccessResponse>> GetActiveAccess(
        HttpContext http,
        LearnerAccessActivationService service,
        CancellationToken ct)
        => TypedResults.Ok(await service.GetActiveAccessAsync(GetUserId(http), ct));

    private static async Task<Ok<LearnerAccessConfirmationResponse>> GetPending(
        HttpContext http,
        LearnerAccessActivationService service,
        CancellationToken ct)
        => TypedResults.Ok(await service.GetPendingConfirmationsAsync(GetUserId(http), ct));

    private static async Task<Ok<object>> Acknowledge(
        HttpContext http,
        AcknowledgeAccessActivationsRequest? request,
        LearnerAccessActivationService service,
        CancellationToken ct)
    {
        var acknowledged = await service.AcknowledgeAsync(GetUserId(http), request?.Ids, ct);
        return TypedResults.Ok((object)new { acknowledged });
    }

    public sealed record AcknowledgeAccessActivationsRequest(IReadOnlyCollection<string>? Ids);
}
