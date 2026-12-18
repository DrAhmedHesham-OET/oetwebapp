using System.Globalization;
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

/// <summary>
/// Analytics and Marketing: true = granted, false = refused, null or left out = the visitor has not decided (the stored decision and ids stay as they are).
/// ConsentTs is when the browser recorded that decision (UTC ISO-8601).
/// </summary>
public sealed record MarketingContextRequest(bool? Analytics, bool? Marketing, string? Fbp, string? Fbc, string? GaClientId, string? GaSessionId, string? ConsentTs = null);

public sealed record MarketingSecretRequest(string? Value);

/// <summary>Mode is "preview" (default) or "apply". Apply does something only with ConfirmApply and the setting marketing.reconcile_apply_enabled.</summary>
public sealed record MarketingReconcileRequest(string? Mode, DateTimeOffset? FromUtc, DateTimeOffset? ToUtc, int? MaxOrders, bool ConfirmApply);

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

        // Purchase recovery report: it can queue revenue events to third parties, so it follows send-now and test-events (system admin), not the read-only reports.
        var recovery = app.MapGroup("/v1/admin/marketing-analytics")
            .RequireAuthorization("AdminSystemAdmin")
            .RequireRateLimiting("PerUser");
        recovery.MapPost("/reconcile-purchases", ReconcilePurchases).WithAdminWrite("AdminSystemAdmin");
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

    private static string? KeepWhileConsented(bool? consent, string? fresh, string? kept)
        => consent == true ? (fresh ?? kept) : null;

    private static async Task<IResult> SaveContext(MarketingContextRequest body, HttpContext http, LearnerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return new ApiErrorResult(401, "unauthorized", "Sign in first.");

        var now = clock.GetUtcNow();
        var id = MarketingIds.ContextId(userId);

        // A visitor who has not decided yet posts no decision: it changes nothing stored (a granted decision, its ids and its time stay).
        // The date still moves forward, or the retention sweep deletes an active learner's consent snapshot.
        if (body.Analytics is null && body.Marketing is null)
        {
            await db.AnalyticsEvents.Where(e => e.Id == id).ExecuteUpdateAsync(s => s.SetProperty(e => e.OccurredAt, now), ct);
            return Results.NoContent();
        }

        var storedJson = await db.AnalyticsEvents.AsNoTracking().Where(e => e.Id == id).Select(e => e.PayloadJson).FirstOrDefaultAsync(ct);
        var old = MarketingEventSender.ReadContext(storedJson);
        var analytics = body.Analytics ?? old?.Analytics;
        var marketing = body.Marketing ?? old?.Marketing;

        // When the decision was made: the browser's own time (never in the future), else the stored time while the decision is unchanged.
        DateTimeOffset? decidedAt = null;
        if (DateTimeOffset.TryParse(body.ConsentTs, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var stamped))
            decidedAt = stamped > now ? now : stamped;
        else if (old is not null && old.Analytics == analytics && old.Marketing == marketing)
            decidedAt = old.DecidedAt ?? old.UpdatedAt;

        // An identifier is kept only while the consent that allows it is on; withdrawing consent erases it on the next post.
        // A post that leaves an identifier out keeps the stored one.
        var context = new MarketingContext
        {
            Analytics = analytics,
            Marketing = marketing,
            Fbp = KeepWhileConsented(marketing, Token(body.Fbp, 64), old?.Fbp),
            Fbc = KeepWhileConsented(marketing, Token(body.Fbc, 128), old?.Fbc),
            GaClientId = KeepWhileConsented(analytics, Token(body.GaClientId, 64), old?.GaClientId),
            GaSessionId = KeepWhileConsented(analytics, Token(body.GaSessionId, 64), old?.GaSessionId),
            UserAgent = KeepWhileConsented(marketing, Clip(http.Request.Headers.UserAgent.ToString(), 300), old?.UserAgent),
            Ip = KeepWhileConsented(marketing, Clip(http.Connection.RemoteIpAddress?.ToString(), 64), old?.Ip),
            UpdatedAt = now,
            DecidedAt = decidedAt,
        };
        var json = JsonSerializer.Serialize(context);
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

    /// <summary>
    /// Purchase recovery report (preview by default). Apply queues purchases only with confirmApply AND the setting
    /// marketing.reconcile_apply_enabled; otherwise the answer is the preview with the reason Apply was held. Counts, order keys and
    /// payment times only. A preview writes one audit event; an apply that runs writes a "started" event first and its result after.
    /// </summary>
    private static async Task<IResult> ReconcilePurchases(
        MarketingReconcileRequest? body, HttpContext http, MarketingEventSender sender, MarketingAnalyticsService audit, TimeProvider clock, CancellationToken ct)
    {
        var request = body ?? new MarketingReconcileRequest(null, null, null, null, false);
        var mode = (request.Mode ?? "preview").Trim().ToLowerInvariant();
        if (mode is not ("preview" or "apply")) return new ApiErrorResult(400, "marketing_bad_mode", "Mode must be preview or apply.");

        var to = (request.ToUtc ?? clock.GetUtcNow()).ToUniversalTime();
        var from = (request.FromUtc ?? to.AddDays(-Tunables.MarketingSenderLookbackDays.Value)).ToUniversalTime();
        if (from > to) return new ApiErrorResult(400, "marketing_bad_range", "fromUtc must not be after toUtc.");
        if (to - from > TimeSpan.FromDays(Tunables.MarketingMaxRangeDays.Value))
            return new ApiErrorResult(400, "marketing_range_too_long", $"A recovery run can cover at most {Tunables.MarketingMaxRangeDays.Value} days.");

        var cap = Tunables.MarketingReconcileMaxOrdersPerRun.Value;
        var maxOrders = Math.Clamp(request.MaxOrders ?? cap, 1, cap);

        string? blocked = null;
        if (mode == "apply")
        {
            if (!request.ConfirmApply) blocked = "Apply needs confirmApply set to true.";
            else if (!Tunables.MarketingReconcileApplyEnabled.Value) blocked = "Apply is switched off (setting marketing.reconcile_apply_enabled).";
        }

        // An apply that fails part-way must still leave a record that it was attempted.
        if (mode == "apply" && blocked is null)
            await audit.RecordExportAsync(
                http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown", http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
                "marketing.reconcile_apply_started", "reconcile", new { fromUtc = from, toUtc = to, maxOrders }, ct);

        var result = await sender.ReconcileAsync(from, to, maxOrders, apply: mode == "apply" && blocked is null, ct);
        if (blocked is not null) result = result with { ApplyBlockedReason = blocked };

        await audit.RecordExportAsync(
            http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown", http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
            "marketing.reconcile_" + result.Mode, "reconcile",
            new
            {
                requested = mode, ran = result.Mode, blocked = blocked is not null, fromUtc = from, toUtc = to,
                result.OrdersConsidered, result.Ga4SendableNow, result.Ga4SkippedBeyondBackdateLimit, result.Ga4AlreadySent,
                result.MetaSendableNow, result.MetaAlreadySent, result.SkippedNoRecordedConsent, result.SkippedOtherReason,
                result.UnrecoverableCount, result.Ga4Requeued, result.MetaRequeued,
            }, ct);
        return Results.Ok(result);
    }
}
