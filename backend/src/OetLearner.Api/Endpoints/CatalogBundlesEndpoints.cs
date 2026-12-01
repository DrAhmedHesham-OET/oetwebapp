using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// <c>GET /v1/catalog/bundles</c> — the public Full Course / Crash Course bundle catalog
/// (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 6). One response for the marketing website, the web app and the
/// Capacitor / Tauri shells. Anonymous, read-only, built from the live billing rows on every call.
/// </summary>
public static class CatalogBundlesEndpoints
{
    public static IEndpointRouteBuilder MapCatalogBundlesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/catalog/bundles", PublicCatalogBundles)
            .AllowAnonymous()
            .RequireRateLimiting("PerUser")
            .AllowPublicWebsiteRead(app);

        return app;
    }

    /// <summary>
    /// For a route the marketing website (a different origin) reads from the visitor's browser. The response is the same
    /// public data for everyone (no cookie, no user), so the route answers any origin for a plain GET and never allows
    /// credentials; the credentialed "Frontend" policy of the rest of the API is untouched. Applied only when the CORS
    /// services exist (the policy is registered only when an origin list is configured), because an endpoint carrying
    /// CORS metadata without the CORS middleware in the pipeline is a startup-time error.
    /// </summary>
    internal static RouteHandlerBuilder AllowPublicWebsiteRead(this RouteHandlerBuilder route, IEndpointRouteBuilder app)
    {
        if (app.ServiceProvider.GetService<ICorsService>() is not null)
        {
            route.RequireCors(policy => policy.AllowAnyOrigin().AllowAnyHeader().WithMethods("GET"));
        }

        return route;
    }

    private static async Task<Ok<CatalogBundleResponse>> PublicCatalogBundles(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        // Admin-editable prices, counts and copy: no browser, WebView, CDN or service worker may keep a copy.
        http.Response.Headers.CacheControl = "private, no-store";
        return TypedResults.Ok(await CourseBundleCatalogService.BuildAsync(db, ct));
    }
}
