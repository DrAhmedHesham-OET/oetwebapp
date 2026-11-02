using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/notifications/push-config", async (
            IRuntimeSettingsProvider runtimeSettingsProvider,
            IOptions<WebPushOptions> webPushOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var options = webPushOptions.Value;
            var publicKey = options.PublicKey;
            // Wave 4: WebPush:Enabled is DB-overridable via the Push section.
            var enabled = options.Enabled;
            try
            {
                var pushSettings = (await runtimeSettingsProvider.GetAsync(ct)).Push;
                publicKey = Coalesce(pushSettings.VapidPublicKey, options.PublicKey);
                enabled = pushSettings.WebPushEnabled;
            }
            catch (DbException ex)
            {
                var logger = loggerFactory.CreateLogger("NotificationEndpoints");
                logger.LogWarning(ex, "Runtime browser push configuration unavailable; falling back to WebPush options.");
            }

            return Results.Ok(new
            {
                enabled = enabled && !string.IsNullOrWhiteSpace(publicKey),
                publicKey = publicKey ?? string.Empty
            });
        }).AllowAnonymous(); // VAPID public key: needed before sign-in.

        var notifications = app.MapGroup("/v1/notifications")
            .RequireAuthorization()
            .RequireRateLimiting("PerUser");

        notifications.MapGet("/", async (
            HttpContext http,
            NotificationService service,
            CancellationToken ct,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] bool unreadOnly = false,
            [FromQuery] string? category = null,
            [FromQuery] string? channel = null) =>
            Results.Ok(await service.GetFeedAsync(
                http.AuthAccountId(),
                new NotificationFeedQuery(page, pageSize, unreadOnly, category, channel),
                ct)));

        notifications.MapPost("/{notificationId}/read", async (
            HttpContext http,
            string notificationId,
            NotificationService service,
            CancellationToken ct) =>
        {
            await service.MarkReadAsync(http.AuthAccountId(), notificationId, ct);
            return Results.Ok(new { ok = true });
        });

        notifications.MapPost("/read-all", async (
            HttpContext http,
            NotificationService service,
            CancellationToken ct) =>
        {
            await service.MarkAllReadAsync(http.AuthAccountId(), ct);
            return Results.Ok(new { ok = true });
        });

        notifications.MapGet("/preferences", async (
            HttpContext http,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetPreferencesAsync(http.AuthAccountId(), http.UserRole(), ct)));

        notifications.MapPatch("/preferences", async (
            HttpContext http,
            NotificationPreferencePatchRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.PatchPreferencesAsync(http.AuthAccountId(), http.UserRole(), request, ct)))
            .RequireRateLimiting("PerUserWrite");

        notifications.MapPost("/push-subscriptions", async (
            HttpContext http,
            PushSubscriptionPayload payload,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpsertPushSubscriptionAsync(http.AuthAccountId(), payload, ct)))
            .RequireRateLimiting("PerUserWrite");

        notifications.MapDelete("/push-subscriptions/{subscriptionId:guid}", async (
            HttpContext http,
            Guid subscriptionId,
            NotificationService service,
            CancellationToken ct) =>
        {
            await service.DeletePushSubscriptionAsync(http.AuthAccountId(), subscriptionId, ct);
            return Results.Ok(new { ok = true });
        }).RequireRateLimiting("PerUserWrite");

        notifications.MapPost("/push-token", async (
            HttpContext http,
            RegisterPushTokenRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.RegisterPushTokenAsync(http.AuthAccountId(), request, ct)))
            .RequireRateLimiting("PerUserWrite");

        notifications.MapGet("/consents", async (
            HttpContext http,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.GetConsentsAsync(http.AuthAccountId(), ct)));

        notifications.MapPut("/consents/{channel}", async (
            HttpContext http,
            string channel,
            NotificationConsentUpdateRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpdateConsentAsync(http.AuthAccountId(), channel, request, ct)))
            .RequireRateLimiting("PerUserWrite");

        var admin = app.MapGroup("/v1/admin/notifications")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/catalog", async (NotificationService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminCatalogAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/policies", async (NotificationService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminPoliciesAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPut("/policies/{audienceRole}/{eventKey}", async (
            HttpContext http,
            string audienceRole,
            string eventKey,
            AdminNotificationPolicyUpdateRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpdateAdminPolicyAsync(http.AdminId(), http.AdminName(), audienceRole, eventKey, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/policies/{audienceRole}/{eventKey}", async (
            HttpContext http,
            string audienceRole,
            string eventKey,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.ResetAdminPolicyOverrideAsync(http.AdminId(), http.AdminName(), audienceRole, eventKey, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/health", async (NotificationService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminHealthAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/deliveries", async (
            NotificationService service,
            CancellationToken ct,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? status = null,
            [FromQuery] string? channel = null,
            [FromQuery] string? audienceRole = null,
            [FromQuery] string? eventKey = null) =>
            Results.Ok(await service.GetAdminDeliveriesAsync(page, pageSize, status, channel, audienceRole, eventKey, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/consents", async (
            NotificationService service,
            CancellationToken ct,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? authAccountId = null,
            [FromQuery] string? channel = null) =>
            Results.Ok(await service.GetAdminConsentsAsync(page, pageSize, authAccountId, channel, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPut("/consents/{authAccountId}/{channel}", async (
            HttpContext http,
            string authAccountId,
            string channel,
            NotificationConsentUpdateRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.SetAdminConsentAsync(http.AdminId(), http.AdminName(), authAccountId, channel, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/suppressions", async (
            NotificationService service,
            CancellationToken ct,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? authAccountId = null,
            [FromQuery] string? channel = null,
            [FromQuery] bool activeOnly = true) =>
            Results.Ok(await service.GetAdminSuppressionsAsync(page, pageSize, authAccountId, channel, activeOnly, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/suppressions", async (
            HttpContext http,
            AdminNotificationSuppressionCreateRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.CreateAdminSuppressionAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/suppressions/{suppressionId:guid}", async (
            HttpContext http,
            Guid suppressionId,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.ReleaseAdminSuppressionAsync(http.AdminId(), http.AdminName(), suppressionId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/email-delivery", async (
            EmailDeliveryMailboxService mailbox,
            CancellationToken ct,
            [FromQuery] string email) =>
            Results.Ok(await mailbox.InspectAsync(email, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/email-delivery/unblock", async (
            HttpContext http,
            AdminEmailDeliveryUnblockRequest request,
            EmailDeliveryMailboxService mailbox,
            CancellationToken ct) =>
            Results.Ok(await mailbox.UnblockAsync(http.AdminId(), http.AdminName(), request.Email, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/test-email", async (
            HttpContext http,
            AdminNotificationTestEmailRequest request,
            NotificationService service,
            CancellationToken ct) =>
        {
            await service.SendTestEmailAsync(http.AdminId(), http.AdminName(), request, ct);
            return Results.Ok(new { ok = true });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/proof/trigger", async (
            HttpContext http,
            AdminNotificationProofTriggerRequest request,
            NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.TriggerProofNotificationAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        app.MapLearnerTimeZoneEndpoints();

        return app;
    }

    private static string AuthAccountId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(AuthTokenService.AuthAccountIdClaimType)
           ?? throw new InvalidOperationException("Authenticated auth account id is required.");

    private static string UserRole(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Role)
           ?? throw new InvalidOperationException("Authenticated role is required.");

    private static string? Coalesce(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
