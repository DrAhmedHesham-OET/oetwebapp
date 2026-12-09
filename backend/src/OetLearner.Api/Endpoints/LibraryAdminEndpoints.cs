using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services.VideoLibrary;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin control of the independent libraries (owner brief 9 Dec 2026, Physiotherapy as an independent video library):
/// what is in the library, the idempotent bulk copy from another library, and adding or removing single videos,
/// collections, materials folders and files. docs/PHYSIOTHERAPY-VIDEO-LIBRARY-2026-12-09.md.
/// </summary>
public static class LibraryAdminEndpoints
{
    public static IEndpointRouteBuilder MapLibraryAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/video-library/libraries")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("", async (LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.ListLibrariesAsync(ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/{scope}", async (string scope, LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSummaryAsync(scope, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/{scope}/collections", async (string scope, LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.ListCollectionsAsync(scope, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/{scope}/videos", async (
            string scope,
            LibraryAdminService service,
            [FromQuery] string? q,
            [FromQuery] string? subtest,
            [FromQuery] string? collectionId,
            [FromQuery] string? filter,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            CancellationToken ct)
            => Results.Ok(await service.ListVideosAsync(
                scope, q, subtest, collectionId, filter, page ?? 1, pageSize ?? 50, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/{scope}/materials", async (
            string scope, [FromQuery] string? folderId, LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.BrowseMaterialsAsync(scope, folderId, ct)))
            .WithAdminRead("AdminContentRead");

        // Bulk copy. Preview by default (dryRun omitted = true); send dryRun=false to write. Idempotent.
        admin.MapPost("/{scope}/copy", async (
            string scope, HttpContext http, LibraryCopyRequest request, LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.CopyAsync(http.AdminId(), http.AdminName(), scope, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/{scope}/items", async (
            string scope, HttpContext http, LibraryItemRequest request, LibraryAdminService service, CancellationToken ct)
            => Results.Ok(await service.AddItemAsync(http.AdminId(), http.AdminName(), scope, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapDelete("/{scope}/items", async (
            string scope,
            HttpContext http,
            LibraryAdminService service,
            [FromQuery] string? kind,
            [FromQuery] string? itemId,
            [FromQuery] bool? includeContents,
            CancellationToken ct)
            => Results.Ok(await service.RemoveItemAsync(
                http.AdminId(), http.AdminName(), scope, new LibraryItemRequest(kind, itemId, includeContents), ct)))
            .WithAdminWrite("AdminContentWrite");

        return app;
    }

    // Private to match the sibling endpoint classes (a wider accessibility would make http.AdminId() ambiguous).
    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
