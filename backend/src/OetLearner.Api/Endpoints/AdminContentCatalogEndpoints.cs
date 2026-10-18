using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Conversation.Tts;

using static OetLearner.Api.Endpoints.AdminEndpoints;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin content catalogue: content CMS and revisions, AI generation, taxonomy, signup catalog, criteria, publishing workflow, content quality and analytics, strategy guides.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminContentCatalogEndpoints
{
    internal static RouteGroupBuilder MapAdminContentCatalog(this RouteGroupBuilder admin)
    {
        // ── Content Management ──────────────────────────────

        admin.MapGet("/content", async (HttpContext http, AdminService service, CancellationToken ct,
            string? type, string? subtest, string? profession, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetContentListAsync(type, subtest, profession, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/content/{contentId}", async (string contentId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentDetailAsync(contentId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/content", async (HttpContext http, AdminContentCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateContentAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/content/{contentId}", async (string contentId, HttpContext http, AdminContentUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateContentAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/content/{contentId}/publish", async (string contentId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishContentAsync(http.AdminId(), http.AdminName(), contentId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/content/{contentId}/archive", async (string contentId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveContentAsync(http.AdminId(), http.AdminName(), contentId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/content/bulk-action", async (HttpContext http, AdminBulkActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkActionContentAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/content/{contentId}/impact", async (string contentId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentImpactSummaryAsync(contentId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/content/{contentId}/revisions", async (string contentId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentRevisionsAsync(contentId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/content/{contentId}/revisions/{revisionId}/restore", async (string contentId, string revisionId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RestoreRevisionAsync(http.AdminId(), http.AdminName(), contentId, revisionId, ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── AI Content Generation ─────────────────────────

        admin.MapPost("/content/generate", async (HttpContext http, ContentGenerationRequest request, ContentGenerationService service, CancellationToken ct)
            => Results.Ok(await service.QueueGenerationAsync(http.AdminId(), request, ct)))
            .RequireRateLimiting("AiAdminGeneration")
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/content/generation-jobs", async (ContentGenerationService service, CancellationToken ct, int? page, int? pageSize)
            => Results.Ok(await service.GetJobsAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/content/generation-jobs/{jobId}", async (string jobId, ContentGenerationService service, CancellationToken ct)
            => Results.Ok(await service.GetJobDetailAsync(jobId, ct)))
            .WithAdminRead("AdminContentRead");

        // ── Taxonomy (Professions) ──────────────────────────

        admin.MapGet("/taxonomy", async (AdminService service, CancellationToken ct, string? type, string? status)
            => Results.Ok(await service.GetTaxonomyListAsync(type, status, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/taxonomy", async (HttpContext http, AdminTaxonomyCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateTaxonomyNodeAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/taxonomy/{professionId}", async (string professionId, HttpContext http, AdminTaxonomyUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateTaxonomyNodeAsync(http.AdminId(), http.AdminName(), professionId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/taxonomy/{professionId}/archive", async (string professionId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveTaxonomyNodeAsync(http.AdminId(), http.AdminName(), professionId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/taxonomy/{professionId}/force-delete", async (string professionId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteTaxonomyNodeAsync(http.AdminId(), http.AdminName(), professionId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/taxonomy/{professionId}/impact", async (string professionId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetTaxonomyImpactSummaryAsync(professionId, ct)))
            .WithAdminRead("AdminContentRead");

        // ── Signup Catalog (registration exam types + professions) ─────────────

        admin.MapGet("/signup-catalog", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSignupCatalogAdminAsync(ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/signup-catalog/exam-types", async (HttpContext http, AdminSignupExamTypeCatalogRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSignupExamTypeAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/signup-catalog/exam-types/{id}", async (string id, HttpContext http, AdminSignupExamTypeCatalogRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSignupExamTypeAsync(http.AdminId(), http.AdminName(), id, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/signup-catalog/exam-types/{id}/archive", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSignupExamTypeStatusAsync(http.AdminId(), http.AdminName(), id, false, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/signup-catalog/exam-types/{id}/activate", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSignupExamTypeStatusAsync(http.AdminId(), http.AdminName(), id, true, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/signup-catalog/exam-types/{id}/force-delete", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteSignupExamTypeAsync(http.AdminId(), http.AdminName(), id, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/signup-catalog/professions", async (HttpContext http, AdminSignupProfessionCatalogRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSignupProfessionAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/signup-catalog/professions/{id}", async (string id, HttpContext http, AdminSignupProfessionCatalogRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSignupProfessionAsync(http.AdminId(), http.AdminName(), id, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/signup-catalog/professions/{id}/archive", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSignupProfessionStatusAsync(http.AdminId(), http.AdminName(), id, false, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/signup-catalog/professions/{id}/force-delete", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteSignupProfessionAsync(http.AdminId(), http.AdminName(), id, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/signup-catalog/professions/{id}/activate", async (string id, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSignupProfessionStatusAsync(http.AdminId(), http.AdminName(), id, true, ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── Criteria / Rubric ──────────────────────────────

        admin.MapGet("/criteria", async (AdminService service, CancellationToken ct, string? subtest, string? status)
            => Results.Ok(await service.GetCriteriaListAsync(subtest, status, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/criteria", async (HttpContext http, AdminCriterionCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateCriterionAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/criteria/{criterionId}", async (string criterionId, HttpContext http, AdminCriterionUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateCriterionAsync(http.AdminId(), http.AdminName(), criterionId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── Content Publishing Workflow ─────────────────────

        admin.MapPost("/content/{contentId}/request-publish", async (string contentId, HttpContext http, AdminPublishRequestPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RequestContentPublishAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/content/{contentId}/submit-for-review", async (string contentId, HttpContext http, AdminPublishRequestPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SubmitContentForReviewAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/content/{contentId}/editor-approve", async (string contentId, HttpContext http, AdminEditorReviewPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.EditorApproveContentAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentEditorReview");

        admin.MapPost("/content/{contentId}/editor-reject", async (string contentId, HttpContext http, AdminEditorRejectPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.EditorRejectContentAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentEditorReview");

        admin.MapPost("/content/{contentId}/publisher-approve", async (string contentId, HttpContext http, AdminPublisherApprovePayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublisherApproveContentAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentPublisherApproval");

        admin.MapPost("/content/{contentId}/publisher-reject", async (string contentId, HttpContext http, AdminPublisherRejectPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublisherRejectContentAsync(http.AdminId(), http.AdminName(), contentId, request, ct)))
            .WithAdminWrite("AdminContentPublisherApproval");

        admin.MapGet("/content/pending-review", async (AdminService service, CancellationToken ct, string? stage, int? page, int? pageSize)
            => Results.Ok(await service.GetPendingReviewContentAsync(stage, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/publish-requests", async (AdminService service, CancellationToken ct, string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetPublishRequestsAsync(status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentPublishRequestsRead");

        admin.MapPost("/publish-requests/{requestId}/approve", async (string requestId, HttpContext http, AdminPublishReviewPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApprovePublishRequestAsync(http.AdminId(), http.AdminName(), requestId, request, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/publish-requests/{requestId}/reject", async (string requestId, HttpContext http, AdminPublishReviewPayload request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RejectPublishRequestAsync(http.AdminId(), http.AdminName(), requestId, request, ct)))
            .WithAdminWrite("AdminContentPublish");

        // ── A4: Content Quality Scoring ─────────────────

        admin.MapGet("/content-quality", async (AdminService service, CancellationToken ct,
            int? page, int? pageSize)
            => Results.Ok(await service.GetContentQualityOverviewAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/content-quality/{contentId}/score", async (string contentId, HttpContext http,
            AdminService service, CancellationToken ct)
            => Results.Ok(await service.ScoreContentQualityAsync(http.AdminId(), http.AdminName(), contentId, ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── AE1: Content Item Analytics ─────────────────

        admin.MapGet("/content-analytics/{contentId}", async (string contentId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentItemAnalyticsAsync(contentId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/strategies", async (
            StrategyGuideService service,
            CancellationToken ct,
            string? status,
            string? examTypeCode,
            string? search)
            => Results.Ok(await service.ListAdminGuidesAsync(status, examTypeCode, search, ct)))
            .WithName("AdminListStrategyGuides")
            .WithSummary("Lists strategy guides for admin publishing workflows.")
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/strategies/{guideId}", async (string guideId, StrategyGuideService service, CancellationToken ct) =>
        {
            var guide = await service.GetAdminGuideAsync(guideId, ct);
            return guide is null ? new ApiErrorResult(404, "NOT_FOUND", "Strategy guide not found.") : Results.Ok(guide);
        })
        .WithName("AdminGetStrategyGuide")
        .WithSummary("Gets a strategy guide draft or published record.")
        .WithAdminRead("AdminContentRead");

        admin.MapPost("/strategies", async (
            HttpContext http,
            StrategyGuideUpsertRequest request,
            StrategyGuideService service,
            CancellationToken ct)
            => Results.Ok(await service.CreateGuideAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithName("AdminCreateStrategyGuide")
            .WithSummary("Creates a draft strategy guide.")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/strategies/{guideId}", async (
            string guideId,
            HttpContext http,
            StrategyGuideUpsertRequest request,
            StrategyGuideService service,
            CancellationToken ct) =>
        {
            var guide = await service.UpdateGuideAsync(http.AdminId(), http.AdminName(), guideId, request, ct);
            return guide is null ? new ApiErrorResult(404, "NOT_FOUND", "Strategy guide not found.") : Results.Ok(guide);
        })
        .WithName("AdminUpdateStrategyGuide")
        .WithSummary("Updates strategy guide metadata and content.")
        .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/strategies/{guideId}/publish-gate", async (string guideId, StrategyGuideService service, CancellationToken ct) =>
        {
            var validation = await service.ValidateGuideForPublishAsync(guideId, ct);
            return validation is null ? new ApiErrorResult(404, "NOT_FOUND", "Strategy guide not found.") : Results.Ok(validation);
        })
        .WithName("AdminValidateStrategyGuidePublish")
        .WithSummary("Validates required strategy guide fields before publish.")
        .WithAdminRead("AdminContentRead");

        admin.MapPost("/strategies/{guideId}/publish", async (string guideId, HttpContext http, StrategyGuideService service, CancellationToken ct) =>
        {
            var result = await service.PublishGuideAsync(http.AdminId(), http.AdminName(), guideId, ct);
            return result.Published
                ? Results.Ok(result)
                : new ApiErrorResult(400, "strategy_guide_publish_blocked", "Strategy guide is not ready to publish.",
                    FieldErrors: result.Validation.Errors.Select(e => new ApiFieldError(e.Field, "strategy_guide_field_invalid", e.Message)).ToArray());
        })
        .WithName("AdminPublishStrategyGuide")
        .WithSummary("Publishes a valid strategy guide and writes an audit event.")
        .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/strategies/{guideId}/archive", async (string guideId, HttpContext http, StrategyGuideService service, CancellationToken ct) =>
        {
            var guide = await service.ArchiveGuideAsync(http.AdminId(), http.AdminName(), guideId, ct);
            return guide is null ? new ApiErrorResult(404, "NOT_FOUND", "Strategy guide not found.") : Results.Ok(guide);
        })
        .WithName("AdminArchiveStrategyGuide")
        .WithSummary("Archives a strategy guide and writes an audit event.")
        .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/strategies/{guideId}/force-delete", async (string guideId, HttpContext http, StrategyGuideService service, CancellationToken ct) =>
        {
            var deleted = await service.ForceDeleteGuideAsync(http.AdminId(), http.AdminName(), guideId, ct);
            return deleted is null ? new ApiErrorResult(404, "NOT_FOUND", "Strategy guide not found.") : Results.Ok(new { id = guideId, deleted = true });
        })
        .WithName("AdminForceDeleteStrategyGuide")
        .WithSummary("Permanently deletes an archived strategy guide and its learner progress.")
        .WithAdminWrite("AdminSystemAdmin");

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
