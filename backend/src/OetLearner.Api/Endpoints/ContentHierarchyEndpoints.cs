using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

public static class ContentHierarchyEndpoints
{
    public static IEndpointRouteBuilder MapContentHierarchyEndpoints(this IEndpointRouteBuilder app)
    {
        // Admin: Programs, Tracks, Modules, Packages

        var admin = app.MapGroup("/v1/admin")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/programs", async (ContentHierarchyService service, CancellationToken ct,
            string? type, string? language, string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetProgramsAsync(type, language, status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/programs/{programId}", async (string programId, ContentHierarchyService service, CancellationToken ct)
            => await service.GetProgramAsync(programId, ct) is { } p ? Results.Ok(p) : Results.NotFound())
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/programs", async (HttpContext http, ContentProgram program, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateProgramAsync(AdminId(http), program, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/programs/{programId}", async (string programId, ContentProgram update, ContentHierarchyService service, CancellationToken ct)
            => await service.UpdateProgramAsync(programId, update, ct) is { } p ? Results.Ok(p) : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/programs/{programId}/tracks", async (string programId, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetTracksAsync(programId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/tracks", async (ContentTrack track, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateTrackAsync(track, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/tracks/{trackId}", async (string trackId, ContentTrack update, ContentHierarchyService service, CancellationToken ct)
            => await service.UpdateTrackAsync(trackId, update, ct) is { } t ? Results.Ok(t) : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/tracks/{trackId}/modules", async (string trackId, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetModulesAsync(trackId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/modules", async (ContentModule module, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateModuleAsync(module, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/modules/{moduleId}", async (string moduleId, ContentModule update, ContentHierarchyService service, CancellationToken ct)
            => await service.UpdateModuleAsync(moduleId, update, ct) is { } m ? Results.Ok(m) : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/modules/{moduleId}/lessons", async (string moduleId, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetLessonsAsync(moduleId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/lessons", async (ContentLesson lesson, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateLessonAsync(lesson, ct)))
            .WithAdminWrite("AdminContentWrite");

        // Packages

        admin.MapPut("/lessons/{lessonId}", async (string lessonId, ContentLesson update, ContentHierarchyService service, CancellationToken ct)
            => await service.UpdateLessonAsync(lessonId, update, ct) is { } lesson ? Results.Ok(lesson) : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/packages", async (ContentHierarchyService service, CancellationToken ct,
            string? type, string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetPackagesAsync(type, status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/packages/{packageId}", async (string packageId, ContentHierarchyService service, CancellationToken ct)
            => await service.GetPackageAsync(packageId, ct) is { } p ? Results.Ok(p) : Results.NotFound())
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/packages", async (ContentPackage package, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreatePackageAsync(package, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/packages/{packageId}", async (string packageId, ContentPackage update, ContentHierarchyService service, CancellationToken ct)
            => await service.UpdatePackageAsync(packageId, update, ct) is { } p ? Results.Ok(p) : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/packages/{packageId}/rules", async (string packageId, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetPackageRulesAsync(packageId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/packages/{packageId}/rules", async (string packageId, PackageContentRule rule, ContentHierarchyService service, CancellationToken ct) =>
        {
            rule.PackageId = packageId;
            return Results.Ok(await service.AddPackageRuleAsync(rule, ct));
        }).WithAdminWrite("AdminContentWrite");

        admin.MapDelete("/packages/rules/{ruleId}", async (string ruleId, ContentHierarchyService service, CancellationToken ct)
            => await service.RemovePackageRuleAsync(ruleId, ct) ? Results.Ok() : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        // Import Batches

        admin.MapGet("/import-batches", async (ContentHierarchyService service, CancellationToken ct, int? page, int? pageSize)
            => Results.Ok(await service.GetImportBatchesAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/import-batches", async (HttpContext http, ImportBatchCreateRequest request, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateImportBatchAsync(AdminId(http), request.Title, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/import-batches/{batchId}/rollback", async (string batchId, ContentHierarchyService service, CancellationToken ct)
            => await service.RollbackImportBatchAsync(batchId, ct) ? Results.Ok() : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        // Testimonials

        admin.MapGet("/testimonials", async (ContentHierarchyService service, CancellationToken ct, int? page, int? pageSize)
            => Results.Ok(await service.GetTestimonialsAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/testimonials", async (TestimonialAsset testimonial, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateTestimonialAsync(testimonial, ct)))
            .WithAdminWrite("AdminContentWrite");

        // Foundation Resources

        admin.MapGet("/foundation-resources", async (ContentHierarchyService service, CancellationToken ct, string? type)
            => Results.Ok(await service.GetFoundationResourcesAsync(type, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/foundation-resources", async (FoundationResource resource, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.CreateFoundationResourceAsync(resource, ct)))
            .WithAdminWrite("AdminContentWrite");

        // Dedup Review Queue

        admin.MapPost("/dedup/scan", async (ContentDeduplicationService dedupService, CancellationToken ct)
            => Results.Ok(await dedupService.ScanForDuplicatesAsync(ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/dedup/groups", async (ContentDeduplicationService dedupService, CancellationToken ct,
            int? page, int? pageSize)
            => Results.Ok(await dedupService.GetDuplicateGroupsAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/dedup/groups/{groupId}", async (string groupId, ContentDeduplicationService dedupService, CancellationToken ct)
            => await dedupService.GetDuplicateGroupAsync(groupId, ct) is { } g ? Results.Ok(g) : Results.NotFound())
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/dedup/groups/{groupId}/designate-canonical", async (string groupId, DesignateCanonicalRequest request,
            ContentDeduplicationService dedupService, CancellationToken ct)
            => await dedupService.DesignateCanonicalAsync(groupId, request.CanonicalItemId, ct)
                ? Results.Ok() : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/dedup/items/{itemId}/remove-from-group", async (string itemId,
            ContentDeduplicationService dedupService, CancellationToken ct)
            => await dedupService.RemoveFromGroupAsync(itemId, ct)
                ? Results.Ok() : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        // Content Validation

        admin.MapPost("/content/validate", (ContentValidateRequest request) =>
        {
            var detailResult = ContentSchemaValidator.ValidateDetailJson(request.SubtestCode, request.DetailJson);
            var modelResult = ContentSchemaValidator.ValidateModelAnswerJson(request.SubtestCode, request.ModelAnswerJson ?? "{}");
            return Results.Ok(new
            {
                detailValid = detailResult.IsValid,
                detailErrors = detailResult.Errors,
                modelAnswerValid = modelResult.IsValid,
                modelAnswerErrors = modelResult.Errors,
                isValid = detailResult.IsValid && modelResult.IsValid
            });
        }).WithAdminWrite("AdminContentWrite");

        // Learner: Program Browser (public, auth required)

        var learner = app.MapGroup("/v1")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        learner.MapGet("/programs", async (ContentHierarchyService service, CancellationToken ct,
            string? type, string? language, int? page, int? pageSize)
            => Results.Ok(await service.GetProgramsAsync(type, language, "Published", page ?? 1, pageSize ?? 20, ct)));

        learner.MapGet("/programs/{programId}", async (string programId, ContentHierarchyService service, CancellationToken ct)
            => await service.GetProgramAsync(programId, ct) is { } p && p.Status == ContentStatus.Published
                ? Results.Ok(p) : Results.NotFound());

        learner.MapGet("/programs/{programId}/tracks", async (string programId, ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetTracksAsync(programId, ct)));

        learner.MapGet("/packages", async (ContentHierarchyService service, CancellationToken ct,
            string? type, int? page, int? pageSize)
            => Results.Ok(await service.GetPackagesAsync(type, "Published", page ?? 1, pageSize ?? 20, ct)));

        learner.MapGet("/packages/{packageId}", async (string packageId, ContentHierarchyService service, CancellationToken ct)
            => await service.GetPackageAsync(packageId, ct) is { } p && p.Status == ContentStatus.Published
                ? Results.Ok(p) : Results.NotFound());

        learner.MapGet("/free-previews", async (ContentHierarchyService service, CancellationToken ct)
            => Results.Ok(await service.GetFreePreviewAssetsAsync(ct)));

        learner.MapGet("/foundation-resources", async (ContentHierarchyService service, CancellationToken ct, string? type)
            => Results.Ok(await service.GetFoundationResourcesAsync(type, ct)));

        // Content Browser (access-aware)

        learner.MapGet("/content-browser", async (HttpContext http, ContentAccessService accessService, CancellationToken ct,
            string? subtest, string? profession, string? difficulty, string? language, string? provenance,
            int? page, int? pageSize)
            => Results.Ok(await accessService.BrowseContentAsync(
                UserId(http), subtest, profession, difficulty, language, provenance,
                page ?? 1, pageSize ?? 20, ct)));

        learner.MapGet("/content-browser/{contentId}/access", async (string contentId, HttpContext http,
            ContentAccessService accessService, CancellationToken ct)
            => Results.Ok(await accessService.CheckAccessAsync(UserId(http), contentId, ct)));

        learner.MapGet("/programs-browser", async (HttpContext http, ContentAccessService accessService, CancellationToken ct,
            string? type, string? language, int? page, int? pageSize)
            => Results.Ok(await accessService.BrowseProgramsWithAccessAsync(
                UserId(http), type, language, page ?? 1, pageSize ?? 20, ct)));

        // Phase 7: Admin Bulk Import & Inventory

        admin.MapPost("/content/bulk-import", async (HttpContext http, BulkImportRequest request,
            ContentImportService importService, CancellationToken ct)
            => Results.Ok(await importService.BulkImportAsync(AdminId(http), request.BatchTitle ?? "Import", request.Rows, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/content/inventory", async (ContentImportService importService, CancellationToken ct,
            string? subtest, string? profession, string? language, string? provenance,
            string? freshness, string? qaStatus, string? status, string? packageId,
            string? importBatchId, string? search, int? page, int? pageSize)
            => Results.Ok(await importService.GetContentInventoryAsync(
                new ContentInventoryQuery
                {
                    SubtestCode = subtest, ProfessionId = profession, Language = language, Provenance = provenance,
                    Freshness = freshness, QaStatus = qaStatus, Status = status, PackageId = packageId,
                    ImportBatchId = importBatchId, Search = search, Page = page ?? 1, PageSize = pageSize ?? 20
                }, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/media-assets", async (MediaAsset asset, ContentImportService importService, CancellationToken ct)
            => Results.Ok(await importService.UpsertMediaAssetAsync(asset, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/media-assets", async (ContentImportService importService, CancellationToken ct,
            string? mimeType, string? status, int? page, int? pageSize)
            => Results.Ok(await importService.GetMediaAssetsAsync(mimeType, status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        // Phase 9: Search & Recommendations

        learner.MapGet("/search", async (ContentSearchService searchService, CancellationToken ct,
            string? q, string? subtest, string? profession, string? difficulty,
            string? language, string? provenance, string? contentType,
            int? minQuality, bool? mockEligible, bool? previewEligible,
            int? page, int? pageSize, string? cursor, bool? includeTotal)
            => Results.Ok(await searchService.SearchContentAsync(
                new ContentSearchQuery
                {
                    Text = q, SubtestCode = subtest, ProfessionId = profession, Difficulty = difficulty,
                    Language = language, Provenance = provenance, ContentType = contentType,
                    MinQuality = minQuality ?? 0, MockEligibleOnly = mockEligible ?? false,
                    PreviewEligibleOnly = previewEligible ?? false,
                    Page = page ?? 1, PageSize = pageSize ?? 20,
                    Cursor = cursor, IncludeTotal = includeTotal ?? false
                }, ct)));

        learner.MapGet("/search/facets", async (ContentSearchService searchService, CancellationToken ct)
            => Results.Ok(await searchService.GetSearchFacetsAsync(ct)));

        learner.MapGet("/recommendations", async (HttpContext http, ContentSearchService searchService, CancellationToken ct,
            int? count)
            => Results.Ok(await searchService.GetRecommendationsAsync(UserId(http), count ?? 10, ct)));

        // Phase 11: Media Normalization

        learner.MapGet("/media/{assetId}/url", async (string assetId, HttpContext http,
            MediaNormalizationService mediaService,
            OetLearner.Api.Services.Content.MediaAssetAccessService access,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (!await access.CanAccessAsync(http.User, assetId, ct)) return Results.NotFound();

            // Published Listening audio must stay on the protected playback
            // endpoint. Never issue a direct/signed storage path that would
            // bypass the inline/no-range playback response.
            var isPublishedListeningAudio = await db.ContentPaperAssets
                .AsNoTracking()
                .Where(asset => asset.MediaAssetId == assetId
                    && asset.Role == PaperAssetRole.Audio
                    && asset.Paper != null)
                .AnyAsync(asset => asset.Paper!.Status == ContentStatus.Published
                    && asset.Paper!.SubtestCode == "listening", ct);
            if (isPublishedListeningAudio) return Results.NotFound();

            return Results.Ok(await mediaService.GetSignedMediaUrlAsync(assetId, UserId(http), ct));
        });

        admin.MapPost("/media/{assetId}/process", async (string assetId, MediaNormalizationService mediaService, CancellationToken ct)
            => Results.Ok(await mediaService.EnqueueForProcessingAsync(assetId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/media/{assetId}/complete-processing", async (string assetId, CompleteProcessingRequest req,
            MediaNormalizationService mediaService, CancellationToken ct)
            => (await mediaService.CompleteProcessingAsync(assetId, req.ThumbnailPath, req.CaptionPath, req.TranscriptPath, ct)) is not null
                ? Results.Ok() : Results.NotFound())
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/media/audit", async (MediaNormalizationService mediaService, CancellationToken ct)
            => Results.Ok(await mediaService.AuditMediaAssetsAsync(ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/media/normalization-plan", (string mimeType)
            => Results.Ok(MediaNormalizationService.GetNormalizationPlan(mimeType)))
            .WithAdminRead("AdminContentRead");

        return app;
    }

    private static string AdminId(HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string UserId(HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

public record ImportBatchCreateRequest(string Title);
public record DesignateCanonicalRequest(string CanonicalItemId);
public record ContentValidateRequest(string SubtestCode, string DetailJson, string? ModelAnswerJson);
public record EligibilityPatchRequest(bool? IsMockEligible, bool? IsDiagnosticEligible);
public record CompleteProcessingRequest(string? ThumbnailPath, string? CaptionPath, string? TranscriptPath);
public record BulkImportRequest(string? BatchTitle, List<ContentImportRow> Rows);
