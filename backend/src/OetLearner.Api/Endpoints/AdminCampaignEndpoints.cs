using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

public static class AdminCampaignEndpoints
{
    // The API has no global string-enum converter, and the admin page reads status and channel as words.
    private static readonly JsonSerializerOptions CampaignJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static IEndpointRouteBuilder MapAdminCampaignEndpoints(this IEndpointRouteBuilder app)
    {
        var campaigns = app.MapGroup("/v1/admin/campaigns")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        campaigns.MapGet("/", async (INotificationCampaignService service, CancellationToken ct,
            int? page, int? pageSize, NotificationCampaignStatus? status)
            => Results.Json(await service.ListAsync(page ?? 1, pageSize ?? 20, status, ct), CampaignJson))
            .WithAdminRead("AdminNotifications");

        campaigns.MapGet("/{id:guid}", async (Guid id, INotificationCampaignService service, CancellationToken ct) =>
        {
            var campaign = await service.GetAsync(id, ct);
            return campaign is null ? Results.NotFound() : Results.Json(campaign, CampaignJson);
        }).WithAdminRead("AdminNotifications");

        campaigns.MapPost("/", async (HttpContext http,
            CreateCampaignRequest request, INotificationCampaignService service, CancellationToken ct)
            => Results.Json(await service.CreateAsync(http.AdminId(), request, ct), CampaignJson))
            .WithAdminWrite("AdminNotifications");

        campaigns.MapPut("/{id:guid}", async (Guid id, HttpContext http,
            UpdateCampaignRequest request, INotificationCampaignService service, CancellationToken ct)
            => Results.Json(await service.UpdateAsync(http.AdminId(), id, request, ct), CampaignJson))
            .WithAdminWrite("AdminNotifications");

        campaigns.MapPost("/{id:guid}/approve", async (Guid id, HttpContext http,
            INotificationCampaignService service, CancellationToken ct)
            => Results.Json(await service.ApproveAsync(http.AdminId(), id, ct), CampaignJson))
            .WithAdminWrite("AdminNotifications");

        campaigns.MapPost("/{id:guid}/cancel", async (Guid id, HttpContext http,
            INotificationCampaignService service, CancellationToken ct) =>
        {
            await service.CancelAsync(http.AdminId(), id, ct);
            return Results.NoContent();
        }).WithAdminWrite("AdminNotifications");

        campaigns.MapPost("/{id:guid}/evaluate-segment", async (Guid id,
            INotificationCampaignService service, CancellationToken ct)
            => Results.Ok(new { recipientCount = await service.EvaluateSegmentAsync(id, ct) }))
            .WithAdminWrite("AdminNotifications");

        // Writes nothing: answers who the channel and segment typed in the form would reach.
        campaigns.MapPost("/preview-audience", async (PreviewCampaignAudienceRequest request,
            INotificationCampaignService service, CancellationToken ct)
            => Results.Ok(new { recipientCount = await service.PreviewAudienceAsync(request.Channel, request.SegmentJson, ct) }))
            .WithAdminRead("AdminNotifications");

        campaigns.MapPost("/{id:guid}/send", async (Guid id,
            INotificationCampaignService service, CancellationToken ct)
            => Results.Ok(await service.SendAsync(id, ct)))
            .WithAdminWrite("AdminNotifications");

        return app;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");
}
