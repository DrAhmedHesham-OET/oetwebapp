using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

public sealed record MarketingContextRequest(bool Analytics, bool Marketing, string? Fbp, string? Fbc, string? GaClientId, string? GaSessionId);

public sealed record MarketingSecretRequest(string? Value);

/// <summary>
/// Tracking plumbing for the Web App (owner brief 2026-11-01): the public tag IDs, the consent and click-identifier snapshot the browser
/// posts for a signed-in candidate, the verified purchase the return page may hand to the Meta Pixel, and the admin connection settings.
/// Nothing here creates or changes an order.
/// </summary>
public static class MarketingTrackingEndpoints
{
    public static IEndpointRouteBuilder MapMarketingTrackingEndpoints(this IEndpointRouteBuilder app)
    {
        // Public by design: these IDs are in every page's source once the tags load.
        app.MapGet("/v1/public/marketing-config", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=300";
            return Results.Ok(new
            {
                ga4MeasurementId = Tunables.MarketingGa4MeasurementId.Value.Trim(),
                metaPixelId = Tunables.MarketingMetaPixelId.Value.Trim(),
                tiktokPixelId = Tunables.MarketingTikTokPixelId.Value.Trim(),
                googleAdsId = Tunables.MarketingGoogleAdsId.Value.Trim(),
            });
        }).AllowAnonymous().RequireRateLimiting("PerUser").AllowOwnSitesRead(app);

        var learner = app.MapGroup("/v1/marketing").RequireAuthorization("LearnerOnly").RequireRateLimiting("PerUser");
        learner.MapPost("/context", SaveContext);
        learner.MapGet("/purchase-event", GetPurchaseEvent);

        var admin = app.MapGroup("/v1/admin/marketing-analytics/connections")
            .RequireAuthorization("AdminSystemAdmin")
            .RequireRateLimiting("PerUser");
        admin.MapGet("/", GetConnections);
        admin.MapPut("/secrets/{name}", SetSecret).WithAdminWrite("AdminSystemAdmin");
        admin.MapPost("/send-now", SendNow).WithAdminWrite("AdminSystemAdmin");
        admin.MapPost("/test-events", SendTestEvents).WithAdminWrite("AdminSystemAdmin");
        return app;
    }

    /// <summary>
    /// Management review of 8 Dec 2026: the tag IDs are read cross-origin only by our own sites, a narrow allowlist instead of any
    /// origin. Allowed = the Web App's browser origins (the "Frontend" policy, ads page included) plus the admin list
    /// <see cref="Tunables.MarketingPublicConfigOrigins"/>, read per request. No credentials, GET only. Applied only when the CORS
    /// services exist, like <c>AllowPublicWebsiteRead</c>.
    /// </summary>
    private static RouteHandlerBuilder AllowOwnSitesRead(this RouteHandlerBuilder route, IEndpointRouteBuilder app)
    {
        if (app.ServiceProvider.GetService<ICorsService>() is null) return route;
        var frontend = app.ServiceProvider.GetService<IOptions<CorsOptions>>()?.Value.GetPolicy("Frontend")?.Origins.ToArray() ?? [];
        return route.RequireCors(policy => policy
            .SetIsOriginAllowed(origin => IsOwnSite(origin, frontend))
            .AllowAnyHeader()
            .WithMethods("GET"));
    }

    private static bool IsOwnSite(string origin, string[] frontend)
    {
        var o = origin.Trim().TrimEnd('/');
        return frontend.Any(x => string.Equals(x.TrimEnd('/'), o, StringComparison.OrdinalIgnoreCase))
            || Tunables.MarketingPublicConfigOrigins.Value.Any(x => string.Equals(x.TrimEnd('/'), o, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Token(string? value, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > max) return null;
        return text.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-') ? text : null;
    }

    private static string? Clip(string? value, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length <= max ? text : text[..max];
    }

    private static async Task<IResult> SaveContext(MarketingContextRequest body, HttpContext http, LearnerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return new ApiErrorResult(401, "unauthorized", "Sign in first.");

        // An identifier is kept only while the consent that allows it is on; withdrawing consent erases it on the next post.
        var context = new MarketingContext
        {
            Analytics = body.Analytics,
            Marketing = body.Marketing,
            Fbp = body.Marketing ? Token(body.Fbp, 64) : null,
            Fbc = body.Marketing ? Token(body.Fbc, 128) : null,
            GaClientId = body.Analytics ? Token(body.GaClientId, 64) : null,
            GaSessionId = body.Analytics ? Token(body.GaSessionId, 64) : null,
            UserAgent = body.Marketing ? Clip(http.Request.Headers.UserAgent.ToString(), 300) : null,
            Ip = body.Marketing ? Clip(http.Connection.RemoteIpAddress?.ToString(), 64) : null,
            UpdatedAt = clock.GetUtcNow(),
        };
        var json = JsonSerializer.Serialize(context);
        var id = MarketingIds.ContextId(userId);
        // OccurredAt is part of the EF key on PostgreSQL, so a tracked row cannot change it: update in one statement.
        // It must still move forward, or the retention sweep deletes an active learner's consent snapshot.
        var updated = await db.AnalyticsEvents.Where(e => e.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.PayloadJson, json)
            .SetProperty(e => e.OccurredAt, context.UpdatedAt), ct);
        if (updated > 0) return Results.NoContent();

        db.AnalyticsEvents.Add(new AnalyticsEventRecord { Id = id, UserId = userId, EventName = MarketingIds.ContextEvent, PayloadJson = json, OccurredAt = context.UpdatedAt });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent save of the same snapshot won; the newest write is all that matters.
        }

        return Results.NoContent();
    }

    private static async Task<IResult> GetPurchaseEvent(string? quoteId, HttpContext http, LearnerDbContext db, CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return new ApiErrorResult(401, "unauthorized", "Sign in first.");
        if (string.IsNullOrWhiteSpace(quoteId) || quoteId.Length > 64) return new ApiErrorResult(400, "marketing_bad_order", "quoteId is required.");

        var tx = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.LearnerUserId == userId && t.QuoteId == quoteId && t.Amount > 0
                && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))
            .OrderByDescending(t => t.UpdatedAt)
            .Select(t => new { t.Amount, t.Currency, t.GatewayTransactionId, t.ProductId })
            .FirstOrDefaultAsync(ct);
        if (tx is null) return new ApiErrorResult(404, "marketing_event_not_ready", "This order has no verified payment yet.");

        var testIds = await MarketingEventSender.TestLearnerIdsAsync(db, ct);
        var eligible = !testIds.Contains(userId) && !tx.GatewayTransactionId.Contains("_sandbox_", StringComparison.OrdinalIgnoreCase);
        var plan = await db.BillingQuotes.AsNoTracking().Where(q => q.Id == quoteId).Select(q => q.PlanCode).FirstOrDefaultAsync(ct);
        return Results.Ok(new
        {
            eligible,
            eventId = MarketingIds.PurchaseEventId(quoteId),
            orderKey = quoteId,
            value = tx.Amount,
            currency = tx.Currency,
            itemId = plan ?? tx.ProductId ?? "unknown",
        });
    }

    private static async Task<IResult> GetConnections(MarketingSecretStore secrets, LearnerDbContext db, CancellationToken ct)
    {
        var status = await secrets.StatusAsync(ct);
        var counts = await db.AnalyticsEvents.AsNoTracking()
            .Where(e => e.Id.StartsWith(MarketingIds.OutboxPrefix))
            .GroupBy(e => e.EventName)
            .Select(g => new { status = g.Key, count = g.Count() })
            .ToListAsync(ct);
        return Results.Ok(new
        {
            ga4MeasurementId = Tunables.MarketingGa4MeasurementId.Value.Trim(),
            metaPixelId = Tunables.MarketingMetaPixelId.Value.Trim(),
            metaServerEnabled = Tunables.MarketingMetaServerEnabled.Value,
            ga4ServerEnabled = Tunables.MarketingGa4ServerEnabled.Value,
            metaTestEventCode = Tunables.MarketingMetaTestEventCode.Value.Trim(),
            tiktokPixelId = Tunables.MarketingTikTokPixelId.Value.Trim(),
            tiktokServerEnabled = Tunables.MarketingTikTokServerEnabled.Value,
            tiktokTestEventCode = Tunables.MarketingTikTokTestEventCode.Value.Trim(),
            testAccounts = string.Join(", ", Tunables.MarketingTestAccounts.Value),
            secrets = status.Select(s => new { name = s.Name, configured = s.Configured, updatedAt = s.UpdatedAt, updatedBy = s.UpdatedBy }),
            outbox = counts,
        });
    }

    private static async Task<IResult> SetSecret(
        string name, MarketingSecretRequest body, HttpContext http, MarketingSecretStore secrets, MarketingAnalyticsService audit, CancellationToken ct)
    {
        if (!MarketingSecretStore.Names.Contains(name)) return new ApiErrorResult(404, "marketing_secret_unknown", "No such setting.");
        var value = body.Value?.Trim();
        if (value is { Length: > 600 }) return new ApiErrorResult(400, "marketing_secret_too_long", "That value is too long.");

        var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
        await secrets.SetAsync(name, value, actorName, ct);
        // The audit row names the setting only, never the value.
        await audit.RecordExportAsync(
            http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown", actorName,
            string.IsNullOrEmpty(value) ? "marketing.secret_cleared" : "marketing.secret_saved", name, new { name }, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SendTestEvents(HttpContext http, MarketingEventSender sender, MarketingAnalyticsService audit, CancellationToken ct)
    {
        var results = await sender.SendTestEventsAsync(ct);
        await audit.RecordExportAsync(
            http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown", http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
            "marketing.test_events_sent", "test", new { results = results.Select(r => new { r.Destination, r.Ok }) }, ct);
        return Results.Ok(results);
    }

    private static async Task<IResult> SendNow(MarketingEventSender sender, CancellationToken ct)
        => Results.Ok(await sender.RunOnceAsync(ct));
}
