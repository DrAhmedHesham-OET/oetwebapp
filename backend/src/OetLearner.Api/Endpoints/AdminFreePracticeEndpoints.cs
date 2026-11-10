using System.Security.Claims;
using OetLearner.Api.Services;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin > Marketing > Free practice campaign (brief of 10 Nov 2026). One authenticated, backend-authoritative switch that every
/// client obeys, plus read-only diagnostics. The allowance itself is not editable here: it is the backend tunable
/// <c>free_practice.allowance</c> (8 at launch).
/// </summary>
public static class AdminFreePracticeEndpoints
{
    public sealed record FreePracticeSwitchRequest(bool Enabled, bool Confirm);

    public static IEndpointRouteBuilder MapAdminFreePracticeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/free-practice")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        // Read-only: switch state, current wave, attempts by skill, cooldown windows and the full ON/OFF history.
        group.MapGet("/", async (IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminStatusAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // On-demand proof (admin click only, never CI or a schedule): the brief's examples through the real rules, plus read-only
        // audits of the live tables. Writes nothing.
        group.MapPost("/self-check", async (IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.RunSelfCheckAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // The switch. The page shows the wave-specific confirmation first; the server insists on it so a stray call cannot flip it.
        group.MapPost("/switch", async (HttpContext http, FreePracticeSwitchRequest request,
            IFreePracticeService service, CancellationToken ct) =>
        {
            if (!request.Confirm)
            {
                throw ApiException.Validation(
                    "free_practice_confirmation_required",
                    "Confirm the change before the campaign is switched.");
            }

            return Results.Ok(await service.SetEnabledAsync(request.Enabled, http.AdminId(), http.AdminName(), ct));
        }).WithAdminWrite("AdminSystemAdmin");

        return app;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
