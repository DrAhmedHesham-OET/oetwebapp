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

namespace OetLearner.Api.Endpoints;

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        // ── Runtime infrastructure settings (Email/Stripe/Sentry/Backup/OAuth/Push) ──
        admin.MapAdminRuntimeSettings();

        // ── Dashboard (any admin) ──────────────────────────────
        admin.MapGet("/dashboard", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetDashboardSummaryAsync(ct)));

        // ── Freeze Management (billing/user lifecycle) ─────────────────
        admin.MapGet("/freeze/overview", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreezeOverviewAsync(ct)))
            .WithAdminRead("AdminFreezeRead");
        admin.MapPut("/freeze/policy", async (HttpContext http, FreezePolicyRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateFreezePolicyAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/manual", async (HttpContext http, FreezeManualCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateManualFreezeAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/approve", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApproveFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/reject", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RejectFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/end", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.EndFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/force-end", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceEndFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");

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

        // ── AI Evaluation Config ─────────────────────────────

        admin.MapGet("/ai-config", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetAIConfigListAsync(status, ct)))
            .WithAdminRead("AdminAiConfig");

        admin.MapPost("/ai-config", async (HttpContext http, AdminAIConfigCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateAIConfigAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminAiConfig");

        admin.MapPut("/ai-config/{configId}", async (string configId, HttpContext http, AdminAIConfigUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAIConfigAsync(http.AdminId(), http.AdminName(), configId, request, ct)))
            .WithAdminWrite("AdminAiConfig");

        admin.MapPost("/ai-config/{configId}/activate", async (string configId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ActivateAIConfigAsync(http.AdminId(), http.AdminName(), configId, ct)))
            .WithAdminWrite("AdminAiConfig");

        admin.MapDelete("/ai-config/{configId}", async (string configId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteAIConfigAsync(http.AdminId(), http.AdminName(), configId, ct)))
            .WithAdminWrite("AdminAiConfig");

        // ── Feature Flags ───────────────────────────────────

        admin.MapGet("/flags", async (AdminService service, CancellationToken ct, string? type)
            => Results.Ok(await service.GetFlagListAsync(type, ct)))
            .WithAdminRead("AdminFeatureFlags");

        admin.MapPost("/flags", async (HttpContext http, AdminFlagCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateFlagAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminFeatureFlags");

        admin.MapPut("/flags/{flagId}", async (string flagId, HttpContext http, AdminFlagUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateFlagAsync(http.AdminId(), http.AdminName(), flagId, request, ct)))
            .WithAdminWrite("AdminFeatureFlags");

        admin.MapPost("/flags/{flagId}/activate", async (string flagId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ActivateFlagAsync(http.AdminId(), http.AdminName(), flagId, ct)))
            .WithAdminWrite("AdminFeatureFlags");

        admin.MapPost("/flags/{flagId}/deactivate", async (string flagId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeactivateFlagAsync(http.AdminId(), http.AdminName(), flagId, ct)))
            .WithAdminWrite("AdminFeatureFlags");

        // ── Audit Logs ──────────────────────────────────────

        admin.MapGet("/audit-logs", async (AdminService service, CancellationToken ct,
            string? action, string? actor, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetAuditEventsAsync(action, actor, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminAuditLogs");

        admin.MapGet("/audit-logs/{eventId}", async (string eventId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetAuditEventDetailAsync(eventId, ct)))
            .WithAdminRead("AdminAuditLogs");

        admin.MapGet("/audit-logs/export", async (AdminService service, CancellationToken ct,
            string? action, string? actor, string? search)
            =>
            {
                var export = await service.ExportAuditEventsCsvAsync(action, actor, search, ct);
                return Results.File(export.Bytes, "text/csv; charset=utf-8", export.FileName);
            })
            .WithAdminRead("AdminAuditLogs");

        // ── User Ops ────────────────────────────────────────

        admin.MapGet("/users", async (AdminService service, CancellationToken ct,
            string? role, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetUserListAsync(role, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapGet("/users/{userId}", async (string userId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetUserDetailAsync(userId, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/users/invite", async (HttpContext http, AdminUserInviteRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.InviteUserAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // Manual "Add User": create a learner directly (password OR invite email).
        admin.MapPost("/users", async (HttpContext http, AdminUserCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateUserAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── Per-user access allocation (packages / add-ons / scope + master expiry) ──
        admin.MapGet("/users/{userId}/access", async (string userId,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GetAccessAsync(userId, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapGet("/users/{userId}/ai-credits", async (string userId,
            IAiPackageCreditService credits, CancellationToken ct, int? pageSize)
            => Results.Ok(await credits.GetSnapshotAsync(userId, pageSize ?? 100, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/users/{userId}/access/packages", async (string userId, HttpContext http,
            AdminUserAccessPackageRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GrantPackageAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapDelete("/users/{userId}/access/packages/{subscriptionId}", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.RemovePackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/primary", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.SetPrimaryPackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/suspend", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.SuspendPackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/restore", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.RestorePackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        // Absolute Start/End date override for an already-saved package (PDF date-override).
        admin.MapPut("/users/{userId}/access/packages/{subscriptionId}/dates", async (string userId, string subscriptionId,
            AdminUserAccessPackageDatesRequest request, HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.UpdatePackageDatesAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/addons", async (string userId, HttpContext http,
            AdminUserAccessAddonRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GrantAddonAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapDelete("/users/{userId}/access/addons/{addonCode}", async (
            string userId,
            string addonCode,
            string? subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc,
            CancellationToken ct)
            => Results.Ok(await svc.RemoveAddonAsync(
                http.AdminId(), http.AdminName(), userId, addonCode, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPut("/users/{userId}/access/scope", async (string userId, HttpContext http,
            AdminUserAccessScopeRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.PutScopeAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/import", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkImportUsersAsync(http.AdminId(), http.AdminName(), file, ct)))
            .RequireRateLimiting("PerUserWrite")
            .DisableAntiforgery().WithAdminRead("AdminUsersWrite");

        admin.MapPut("/users/{userId}/status", async (string userId, HttpContext http, AdminUserStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateUserStatusAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPut("/users/{userId}/profile", async (string userId, HttpContext http, AdminUserProfileUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateUserProfileAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/delete", async (string userId, HttpContext http, AdminUserLifecycleRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/restore", async (string userId, HttpContext http, AdminUserLifecycleRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RestoreUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // Compatibility endpoint for system_admin callers. The normal admin Delete
        // endpoint uses the same permanent purge service; keeping this route avoids
        // breaking existing automation while preserving its stricter permission.
        admin.MapPost("/users/{userId}/hard-delete", async (
            string userId, HttpContext http, AdminUserLifecycleRequest request,
            AdminService service, CancellationToken ct)
            => Results.Ok(await service.PermanentlyDeleteUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
        .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/users/{userId}/credits", async (string userId, HttpContext http, AdminUserCreditsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdjustUserCreditsAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/password", async (string userId, HttpContext http, AdminUserSetPasswordRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetUserPasswordAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/password-reset", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.TriggerUserPasswordResetAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/verify-email", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.VerifyUserEmailAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/sessions/revoke", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RevokeUserSessionsAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/unlock", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UnlockUserAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/resend-invite", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ResendUserInviteAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── Billing ─────────────────────────────────────────

        admin.MapAdminNativeIapEndpoints();

        admin.MapGet("/billing/plans", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingPlansAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/plans", async (HttpContext http, AdminBillingPlanCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingPlanAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // One-shot backfill: synthesize a "Paid" invoice for every paid subscription
        // that lacks one (e.g. admin-granted or non-checkout purchases). Idempotent.
        admin.MapPost("/billing/backfill-invoices", async (LearnerService service, CancellationToken ct)
            => Results.Ok(await service.BackfillSubscriptionInvoicesAsync(ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // Owner decision 2 (11 Oct 2026): the Sami price increase, previewed and applied from one
        // audited table. POST only changes plans still at their list price; see AdminService.SamiPricing.
        admin.MapGet("/billing/sami-pricing", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSamiPricingAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/sami-pricing/apply", async (HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApplySamiPricingAsync(http.AdminId(), http.AdminName(), ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/plans/{planId}", async (string planId, HttpContext http, AdminBillingPlanUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingPlanAsync(http.AdminId(), http.AdminName(), planId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/plans/{planId}", async (string planId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingPlanAsync(http.AdminId(), http.AdminName(), planId, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/plans/{planId}/versions", async (string planId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingPlanVersionsAsync(planId, ct)))
            .WithAdminRead("AdminBillingRead");

        // Wallet top-up tiers — DB-backed CMS for the tiers shown on /billing.
        // Falls back to BillingOptions.Wallet.TopUpTiers when no DB rows exist.
        admin.MapGet("/billing/wallet-tiers", async (AdminWalletTierService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/billing/wallet-tiers", async (HttpContext http, AdminWalletTierReplaceRequest request, AdminWalletTierService service, AdminService adminService, CancellationToken ct) =>
            {
                try
                {
                    var result = await service.ReplaceAsync(http.AdminId(), http.AdminName(), request, ct);
                    return Results.Ok(result);
                }
                catch (AdminWalletTierValidationException ex)
                {
                    return Results.BadRequest(new
                    {
                        code = "wallet_tier_invalid",
                        message = ex.Message,
                        errors = ex.Errors,
                    });
                }
            })
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPost("/billing/wallets/spend", async (HttpContext http, AdminWalletSpendRequest request, WalletService service, CancellationToken ct) =>
        {
            try
            {
                var transaction = await service.DebitAsync(
                    request.WalletId,
                    request.Amount,
                    "manual_adjustment",
                    "manual",
                    request.ReferenceId,
                    request.Reason,
                    http.AdminId(),
                    request.IdempotencyKey,
                    ct);
                return Results.Ok(new
                {
                    transaction.Id,
                    transaction.WalletId,
                    transaction.Amount,
                    transaction.BalanceAfter,
                    transaction.ReferenceId,
                    transaction.CreatedAt
                });
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "wallet_spend_invalid", ApiErrorResult.SafeMessage(ex, "The wallet spend request is invalid.")) { Exception = ex };
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(409, "wallet_spend_not_allowed", ApiErrorResult.SafeMessage(ex, "The wallet spend is not allowed.")) { Exception = ex };
            }
        })
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapGet("/billing/add-ons", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingAddOnsAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/add-ons", async (HttpContext http, AdminBillingAddOnCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingAddOnAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/add-ons/{addOnId}", async (string addOnId, HttpContext http, AdminBillingAddOnUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingAddOnAsync(http.AdminId(), http.AdminName(), addOnId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/add-ons/{addOnId}", async (string addOnId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingAddOnAsync(http.AdminId(), http.AdminName(), addOnId, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/add-ons/{addOnId}/versions", async (string addOnId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingAddOnVersionsAsync(addOnId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/content", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingContentAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/billing/content", async (HttpContext http, AdminBillingContentReplaceRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReplaceBillingContentAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/content/{key}", async (string key, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingContentAsync(http.AdminId(), http.AdminName(), key, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/coupons", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingCouponsAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/coupons", async (HttpContext http, AdminBillingCouponCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingCouponAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/coupons/{couponId}", async (string couponId, HttpContext http, AdminBillingCouponUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingCouponAsync(http.AdminId(), http.AdminName(), couponId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/coupons/{couponId}/versions", async (string couponId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingCouponVersionsAsync(couponId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/subscriptions", async (AdminService service, CancellationToken ct, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingSubscriptionsAsync(status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        // Subscription lifecycle (admin manual actions). Each route mutates a single
        // Subscription row in-process, writes one AuditEvent, and returns the canonical
        // projection so the UI can update the row without a refetch.
        admin.MapPost("/billing/subscriptions", async (HttpContext http, AdminSubscriptionCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSubscriptionAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/change-plan", async (string subscriptionId, HttpContext http, AdminSubscriptionChangePlanRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ChangeSubscriptionPlanAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/extend", async (string subscriptionId, HttpContext http, AdminSubscriptionExtendRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ExtendSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/cancel", async (string subscriptionId, HttpContext http, AdminSubscriptionCancelRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CancelSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/reactivate", async (string subscriptionId, HttpContext http, AdminSubscriptionReactivateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReactivateSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/status", async (string subscriptionId, HttpContext http, AdminSubscriptionStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSubscriptionStatusAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/approve-freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApproveSubscriptionFreezeAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/reject-freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RejectSubscriptionFreezeAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdminFreezeSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/resume", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdminResumeSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/entitlements", async (string subscriptionId, HttpContext http, AdminSubscriptionEntitlementAdjustRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdjustSubscriptionEntitlementsAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapGet("/billing/entitlement-diagnostics", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingEntitlementDiagnosticsAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/redemptions", async (AdminService service, CancellationToken ct, string? couponCode, string? userId, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingCouponRedemptionsAsync(couponCode, userId, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices", async (AdminService service, CancellationToken ct,
            string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingInvoicesAsync(status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices/{invoiceId}/evidence", async (string invoiceId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingInvoiceEvidenceAsync(invoiceId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices/{invoiceId}/download", async (string invoiceId, AdminService service, CancellationToken ct) =>
        {
            var file = await service.GetBillingInvoiceDownloadAsync(invoiceId, ct);
            return Results.File(file.Stream, file.ContentType, fileDownloadName: file.FileName);
        }).WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/payment-transactions", async (AdminService service, CancellationToken ct,
            string? status, string? gateway, string? transactionType, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingPaymentTransactionsAsync(status, gateway, transactionType, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/payment-transactions/{transactionId}/refund", async (
            string transactionId,
            HttpContext http,
            RefundIssueRequest request,
            RefundService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.IssueRefundAsync(new RefundRequest(
                    transactionId,
                    request.Amount,
                    request.Reason,
                    request.IdempotencyKey,
                    http.AdminId(),
                    http.AdminName(),
                    request.AdminNote), ct));
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "refund_invalid", ApiErrorResult.SafeMessage(ex, "The refund request is invalid.")) { Exception = ex };
            }
            catch (InvalidOperationException ex)
            {
                // PaymobGateway interpolates the provider response body into its IOE; never echo it.
                var message = ex.Message.StartsWith("Paymob refund failed", StringComparison.Ordinal)
                    ? "The payment gateway rejected the refund."
                    : ApiErrorResult.SafeMessage(ex, "The refund is not allowed for this transaction.");
                return new ApiErrorResult(409, "refund_not_allowed", message) { Exception = ex };
            }
        })
            .WithAdminWrite("AdminBillingRefundWrite");

        admin.MapGet("/billing/disputes", async (LearnerDbContext db, CancellationToken ct,
            string? status, string? gateway, string? search, int? page, int? pageSize) =>
        {
            var currentPage = Math.Max(1, page ?? 1);
            var take = Math.Clamp(pageSize ?? 20, 1, 100);
            var query = db.PaymentDisputes.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(status))
            {
                query = query.Where(dispute => dispute.Status == status);
            }
            if (!string.IsNullOrWhiteSpace(gateway))
            {
                query = query.Where(dispute => dispute.Gateway == gateway);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(dispute => dispute.GatewayDisputeId.Contains(search) || dispute.PaymentTransactionId.Contains(search) || dispute.LearnerUserId.Contains(search));
            }

            var total = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(dispute => dispute.UpdatedAt)
                .Skip((currentPage - 1) * take)
                .Take(take)
                .Select(dispute => new
                {
                    dispute.Id,
                    dispute.PaymentTransactionId,
                    dispute.LearnerUserId,
                    dispute.SubscriptionId,
                    dispute.Gateway,
                    dispute.GatewayDisputeId,
                    dispute.Status,
                    dispute.Reason,
                    dispute.AmountDisputed,
                    dispute.Currency,
                    dispute.EntitlementsFrozen,
                    dispute.OpenedAt,
                    dispute.FundsWithdrawnAt,
                    dispute.ResolvedAt,
                    dispute.CreatedAt,
                    dispute.UpdatedAt
                })
                .ToListAsync(ct);

            return Results.Ok(new { items, page = currentPage, pageSize = take, total });
        })
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/provider-lifecycle-signals", async (AdminService service, CancellationToken ct,
            string? gateway, string? category, string? processingStatus, string? verificationStatus, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingProviderLifecycleSignalsAsync(gateway, category, processingStatus, verificationStatus, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        // ── Review Ops ──────────────────────────────────────

        admin.MapGet("/review-ops/summary", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetReviewOpsSummaryAsync(ct)))
            .WithAdminRead("AdminReviewOps");

        admin.MapGet("/review-ops/queue", async (AdminService service, CancellationToken ct, string? status, string? priority)
            => Results.Ok(await service.GetReviewOpsQueueAsync(status, priority, ct)))
            .WithAdminRead("AdminReviewOps");

        admin.MapPost("/review-ops/{reviewRequestId}/assign", async (string reviewRequestId, HttpContext http, AdminReviewAssignRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AssignReviewAsync(http.AdminId(), http.AdminName(), reviewRequestId, request, ct)))
            .WithAdminWrite("AdminReviewOps");

        admin.MapPost("/review-ops/{reviewRequestId}/cancel", async (string reviewRequestId, HttpContext http, AdminReviewCancelRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CancelReviewAsync(http.AdminId(), http.AdminName(), reviewRequestId, request, ct)))
            .WithAdminWrite("AdminReviewOps");

        admin.MapPost("/review-ops/{reviewRequestId}/reopen", async (string reviewRequestId, HttpContext http, AdminReviewReopenRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReopenReviewAsync(http.AdminId(), http.AdminName(), reviewRequestId, request, ct)))
            .WithAdminWrite("AdminReviewOps");

        admin.MapGet("/review-ops/failures", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetReviewFailuresAsync(ct)))
            .WithAdminRead("AdminReviewOps");

        // ── Quality Analytics ───────────────────────────────

        admin.MapGet("/quality-analytics", async (AdminService service, CancellationToken ct, string? timeRange, string? subtest, string? profession)
            => Results.Ok(await service.GetQualityAnalyticsAsync(timeRange, subtest, profession, ct)))
            .WithAdminRead("AdminQualityAnalytics");

        // ── Admin Permissions (RBAC) ────────────────────────

        admin.MapGet("/permissions", (AdminService service)
            => Results.Ok(service.GetAllPermissions()))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/permissions/{userId}", async (string userId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminPermissionsAsync(userId, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPut("/permissions/{userId}", async (string userId, HttpContext http, AdminPermissionUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAdminPermissionsAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Permission Templates ────────────────────────────

        admin.MapGet("/permission-templates", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetPermissionTemplatesAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/permission-templates", async (HttpContext http, CreatePermissionTemplateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreatePermissionTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/permission-templates/{templateId}", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeletePermissionTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/users/{userId}/apply-template/{templateId}", async (string userId, string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApplyPermissionTemplateAsync(http.AdminId(), http.AdminName(), userId, templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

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

        // ── Webhook Monitoring ──────────────────────────────

        admin.MapGet("/webhooks", async (AdminService service, CancellationToken ct,
            string? gateway, string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetWebhookEventsAsync(gateway, status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/webhooks/summary", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetWebhookSummaryAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/webhooks/{eventId}/retry", async (string eventId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RetryWebhookAsync(http.AdminId(), http.AdminName(), eventId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Recover ONE named gateway payment that settled at the provider but was
        // never fulfilled locally — the tool for working a live billing incident
        // without waiting for the daily reconciliation sweep (owner P0, 15 Sep 2026:
        // a GBP 100 Whop payment succeeded and no OET record existed).
        //
        // It is not a grant button: the provider is queried server-to-server first
        // and nothing is granted unless the provider itself reports the payment
        // settled. Idempotent — running it twice grants once.
        admin.MapPost("/billing/gateways/{gateway}/payments/{paymentId}/reconcile", async (
                string gateway,
                string paymentId,
                OetLearner.Api.Services.Billing.BillingReconciliationWorker reconciliation,
                CancellationToken ct)
            => Results.Ok(await reconciliation.RecoverPaymentAsync(gateway, paymentId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Review Escalation (Disagreement Resolution) ─────

        admin.MapGet("/escalations", async (AdminService service, CancellationToken ct,
            string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetReviewEscalationsAsync(status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminReviewOps");

        admin.MapPost("/escalations/{escalationId}/assign", async (string escalationId, HttpContext http,
            AdminEscalationAssignRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AssignEscalationReviewerAsync(http.AdminId(), http.AdminName(), escalationId, request, ct)))
            .WithAdminWrite("AdminReviewOps");

        admin.MapPost("/escalations/{escalationId}/resolve", async (string escalationId, HttpContext http,
            AdminEscalationResolveRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ResolveEscalationAsync(http.AdminId(), http.AdminName(), escalationId, request, ct)))
            .WithAdminWrite("AdminReviewOps");

        // ── Score Guarantee Claims ──────────────────────

        admin.MapGet("/score-guarantee-claims", async (AdminService service, CancellationToken ct,
            string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetScoreGuaranteeClaimsAsync(status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/score-guarantee-claims/{pledgeId}/review", async (string pledgeId, HttpContext http,
            AdminScoreGuaranteeReviewRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReviewScoreGuaranteeClaimAsync(http.AdminId(), http.AdminName(), pledgeId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // ── A4: Content Quality Scoring ─────────────────

        admin.MapGet("/content-quality", async (AdminService service, CancellationToken ct,
            int? page, int? pageSize)
            => Results.Ok(await service.GetContentQualityOverviewAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/content-quality/{contentId}/score", async (string contentId, HttpContext http,
            AdminService service, CancellationToken ct)
            => Results.Ok(await service.ScoreContentQualityAsync(http.AdminId(), http.AdminName(), contentId, ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── A6: Bulk Learner Operations ─────────────────

        admin.MapPost("/bulk/credits", async (HttpContext http,
            AdminBulkCreditRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkCreditAdjustmentAsync(http.AdminId(), http.AdminName(), request.UserIds, request.CreditAmount, request.Reason, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/bulk/notifications", async (HttpContext http,
            AdminBulkNotificationRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkNotificationAsync(http.AdminId(), http.AdminName(), request.UserIds, request.Title, request.Message, request.Category, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/bulk/status", async (HttpContext http,
            AdminBulkStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkStatusChangeAsync(http.AdminId(), http.AdminName(), request.UserIds, request.NewStatus, request.Reason, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── B3: Enterprise / Sponsor Channel ────────────

        admin.MapGet("/sponsors", async (IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            string? status, int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetSponsorsAsync(status, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/sponsors", async (IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            SponsorCreateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.CreateSponsorAsync(http.AdminId(), http.AdminName(), request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPatch("/sponsors/{sponsorId}", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            SponsorUpdateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.UpdateSponsorAsync(http.AdminId(), http.AdminName(), sponsorId, request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/sponsors/{sponsorId}/learners", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetSponsorLearnersAsync(sponsorId, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/sponsors/{sponsorId}/learners", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortMemberAddRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.LinkSponsorLearnerAsync(http.AdminId(), http.AdminName(), sponsorId, request.LearnerId, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/cohorts", async (IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            string? sponsorId, string? status, int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetCohortsAsync(sponsorId, status, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/cohorts", async (IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortCreateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.CreateCohortAsync(http.AdminId(), http.AdminName(), request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPatch("/cohorts/{cohortId}", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortUpdateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.UpdateCohortAsync(http.AdminId(), http.AdminName(), cohortId, request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/cohorts/{cohortId}/members", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetCohortMembersAsync(cohortId, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/cohorts/{cohortId}/members", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortMemberAddRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.AddCohortMemberAsync(http.AdminId(), http.AdminName(), cohortId, request.LearnerId, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        // ── AE1: Content Item Analytics ─────────────────

        admin.MapGet("/content-analytics/{contentId}", async (string contentId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentItemAnalyticsAsync(contentId, ct)))
            .WithAdminRead("AdminContentRead");

        // ── AE3: SLA Health Check ───────────────────────

        admin.MapGet("/sla-health", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.CheckSlaHealthAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        // ── B2: Credit Lifecycle Policy ─────────────────

        admin.MapGet("/credit-lifecycle", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetCreditLifecyclePolicyAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // ── R1: Learner Cohort Analysis ─────────────────

        admin.MapGet("/analytics/cohort", async ([FromQuery] string? groupBy, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetLearnerCohortAnalysisAsync(groupBy, ct)))
            .WithAdminRead("AdminContentRead");

        // ── R2: Content Effectiveness ───────────────────

        admin.MapGet("/analytics/content-effectiveness", async ([FromQuery] string? subtestCode, [FromQuery] int? top, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetContentEffectivenessAsync(subtestCode, top ?? 50, ct)))
            .WithAdminRead("AdminContentRead");

        // ── R3: Expert Efficiency Report ────────────────

        admin.MapGet("/analytics/expert-efficiency", async ([FromQuery] int? days, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetExpertEfficiencyReportAsync(days ?? 30, ct)))
            .WithAdminRead("AdminContentRead");

        // ── R4: Subscription Health ─────────────────────

        admin.MapGet("/analytics/subscription-health", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSubscriptionHealthAsync(ct)))
            .WithAdminRead("AdminContentRead");

        // ── Grammar Admin CRUD ────────────────────────

        admin.MapGet("/grammar/lessons", async (AdminService service, CancellationToken ct,
            string? profession, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetGrammarLessonsAsync(profession, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/grammar/lessons/{lessonId}", async (string lessonId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetGrammarLessonDetailAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/lessons", async (HttpContext http, AdminGrammarLessonCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateGrammarLessonAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/grammar/lessons/{lessonId}", async (string lessonId, HttpContext http, AdminGrammarLessonUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/grammar/lessons/{lessonId}/archive", async (string lessonId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/grammar/lessons/{lessonId}/force-delete", async (string lessonId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Grammar Publish Gate + AI Draft (Grounded) ────────────────

        admin.MapGet("/grammar/lessons/{lessonId}/publish-gate",
            async (string lessonId,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.EvaluateAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/lessons/{lessonId}/publish",
            async (string lessonId, HttpContext http,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            =>
            {
                var result = await gate.PublishAsync(lessonId, http.AdminId(), http.AdminName(), ct);
                return result.CanPublish
                    ? Results.Ok(new { published = true, status = "active", errors = Array.Empty<string>() })
                    : Results.Json(new { code = "grammar_lesson_publish_blocked", message = "Grammar lesson is not ready to publish.", published = false, errors = result.Errors }, statusCode: 422);
            })
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/grammar/lessons/{lessonId}/unpublish",
            async (string lessonId, HttpContext http,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.UnpublishAsync(lessonId, http.AdminId(), http.AdminName(), ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapGet("/grammar/lessons/{lessonId}/stats",
            async (string lessonId,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.GetStatsAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/ai-draft",
            async (HttpContext http,
                AdminGrammarAiDraftRequest body,
                OetLearner.Api.Services.Grammar.IGrammarDraftService draft,
                CancellationToken ct) =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.Prompt))
                    return new ApiErrorResult(400, "ai_draft_prompt_required", "prompt is required");

                try
                {
                    var result = await draft.GenerateAsync(new OetLearner.Api.Services.Grammar.GrammarDraftRequest(
                        ExamTypeCode: OetLearner.Api.Services.Common.ExamCodes.NormalizeOrNull(body.ExamTypeCode) ?? OetLearner.Api.Services.Common.ExamCodes.DefaultCode,
                        TopicSlug: body.TopicSlug,
                        Prompt: body.Prompt,
                        Level: body.Level ?? "intermediate",
                        TargetExerciseCount: body.TargetExerciseCount ?? 6,
                        Profession: body.Profession),
                        adminId: http.AdminId(),
                        adminName: http.AdminName(),
                        authAccountId: http.User.FindFirst("aid")?.Value,
                        ct);
                    return Results.Ok(new
                    {
                        lessonId = result.LessonId,
                        title = result.Title,
                        contentBlockCount = result.ContentBlockCount,
                        exerciseCount = result.ExerciseCount,
                        rulebookVersion = result.RulebookVersion,
                        appliedRuleIds = result.AppliedRuleIds,
                        warning = result.Warning,
                    });
                }
                catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
                {
                    return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
                }
            })
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/writing/ai-draft",
            async (HttpContext http,
                AdminWritingAiDraftRequest body,
                OetLearner.Api.Services.Writing.IWritingDraftService draft,
                CancellationToken ct) =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.Prompt))
                    return new ApiErrorResult(400, "ai_draft_prompt_required", "prompt is required");

                try
                {
                    var result = await draft.GenerateAsync(new OetLearner.Api.Services.Writing.WritingDraftRequest(
                        Profession: body.Profession ?? "medicine",
                        LetterType: body.LetterType ?? "routine_referral",
                        RecipientSpecialty: body.RecipientSpecialty,
                        Prompt: body.Prompt,
                        Difficulty: body.Difficulty ?? "medium",
                        TargetCaseNoteCount: body.TargetCaseNoteCount ?? 12),
                        adminId: http.AdminId(),
                        adminName: http.AdminName(),
                        authAccountId: http.User.FindFirst("aid")?.Value,
                        ct);
                    return Results.Ok(new
                    {
                        contentId = result.ContentId,
                        title = result.Title,
                        caseNoteCount = result.CaseNoteCount,
                        modelLetterWordCount = result.ModelLetterWordCount,
                        rulebookVersion = result.RulebookVersion,
                        appliedRuleIds = result.AppliedRuleIds,
                        warning = result.Warning,
                    });
                }
                catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
                {
                    return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
                }
            })
            .WithAdminWrite("AdminContentWrite");

        // ── Writing Options (kill-switch + entitlement) ────────────────

        admin.MapGet("/writing/options",
            async (OetLearner.Api.Services.Writing.IWritingOptionsProvider provider,
                CancellationToken ct) =>
            {
                var opts = await provider.GetAsync(ct);
                return Results.Ok(new
                {
                    aiGradingEnabled = opts.AiGradingEnabled,
                    aiCoachEnabled = opts.AiCoachEnabled,
                    killSwitchReason = opts.KillSwitchReason,
                    freeTierEnabled = opts.FreeTierEnabled,
                    freeTierLimit = opts.FreeTierLimit,
                    freeTierWindowDays = opts.FreeTierWindowDays,
                    updatedAt = opts.UpdatedAt,
                    updatedByAdminId = opts.UpdatedByAdminId,
                });
            })
            .WithAdminRead("AdminAiConfig");

        admin.MapPut("/writing/options",
            async (HttpContext http,
                AdminWritingOptionsUpdateRequest body,
                OetLearner.Api.Services.Writing.IWritingOptionsProvider provider,
                CancellationToken ct) =>
            {
                var update = new OetLearner.Api.Domain.WritingOptions
                {
                    Id = "global",
                    AiGradingEnabled = body.AiGradingEnabled,
                    AiCoachEnabled = body.AiCoachEnabled,
                    KillSwitchReason = body.KillSwitchReason,
                    FreeTierEnabled = body.FreeTierEnabled,
                    FreeTierLimit = body.FreeTierLimit,
                    FreeTierWindowDays = body.FreeTierWindowDays,
                };
                var saved = await provider.UpdateAsync(update, http.AdminId(), ct);
                return Results.Ok(new
                {
                    aiGradingEnabled = saved.AiGradingEnabled,
                    aiCoachEnabled = saved.AiCoachEnabled,
                    killSwitchReason = saved.KillSwitchReason,
                    freeTierEnabled = saved.FreeTierEnabled,
                    freeTierLimit = saved.FreeTierLimit,
                    freeTierWindowDays = saved.FreeTierWindowDays,
                    updatedAt = saved.UpdatedAt,
                    updatedByAdminId = saved.UpdatedByAdminId,
                });
            })
            .WithAdminWrite("AdminAiConfig");

        // ── Vocabulary Admin CRUD ────────────────────────

        admin.MapGet("/vocabulary/items", async (AdminService service, CancellationToken ct,
            string? profession, string? category, string? status, string? search, int? page, int? pageSize, string? recallSet)
            => Results.Ok(await service.GetVocabularyItemsAsync(profession, category, status, search, page ?? 1, pageSize ?? 20, ct, recallSet)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/vocabulary/items/{itemId}", async (string itemId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetVocabularyItemDetailAsync(itemId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/items", async (HttpContext http, AdminVocabularyItemCreateRequestV2 request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateVocabularyItemAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/vocabulary/items/{itemId}", async (string itemId, HttpContext http, AdminVocabularyItemUpdateRequestV2 request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateVocabularyItemAsync(http.AdminId(), http.AdminName(), itemId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-delete", async (HttpContext http, AdminVocabularyBulkDeleteRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteVocabularyItemsBulkAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-activate", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkActivateVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-archive", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkArchiveVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-draft", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkDraftVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        // Set/clear the free-preview flag in bulk. Free-preview terms are the
        // only Recall Vocabulary Bank terms a non-subscribed learner can access.
        admin.MapPost("/vocabulary/items/bulk-free-preview", async (HttpContext http, AdminVocabularyBulkPreviewRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetVocabularyFreePreviewBulkAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        // Selection-scoped audio generation. ForceRegenerate=false → only
        // absent/broken audio is generated (terms with Ready audio are skipped);
        // true → re-synthesise every found term (per-row "Regenerate audio").
        // DryRun=true returns the counts without enqueuing (cost preview).
        admin.MapPost("/vocabulary/items/audio/generate", async (HttpContext http, AdminVocabularyAudioGenerateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GenerateVocabularyAudioForItemsAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/audio/progress", async (HttpContext http, AdminService service, CancellationToken ct) =>
            {
                // Never cache progress — a stale 304/cached body freezes the admin
                // panel at an old "N pending" value even after generation finishes.
                http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
                http.Response.Headers.Pragma = "no-cache";
                return Results.Ok(await service.GetVocabularyAudioProgressAsync(ct));
            })
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/audio/resume", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.ResumeVocabularyAudioAsync(ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapDelete("/vocabulary/items/{itemId}", async (string itemId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteVocabularyItemAsync(http.AdminId(), http.AdminName(), itemId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/categories", async (AdminService service, CancellationToken ct,
            string? examTypeCode, string? professionId)
            => Results.Ok(await service.GetVocabularyCategoriesAdminAsync(examTypeCode, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        // Recall-set registry (year/source dimension) with admin-side counts
        // by status. Companion to /vocabulary/categories. See
        // backend/src/OetLearner.Api/Domain/RecallSetCodes.cs.
        admin.MapGet("/vocabulary/recall-sets", async (AdminService service, CancellationToken ct,
            string? examTypeCode, string? professionId)
            => Results.Ok(await service.GetRecallSetsAdminAsync(examTypeCode, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/preview", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct,
                [FromQuery] string? importBatchId, [FromQuery] string? recallSetCode)
            => Results.Ok(await service.PreviewVocabularyImportAsync(file, importBatchId, recallSetCode, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct,
                [FromQuery] bool? dryRun, [FromQuery] string? importBatchId, [FromQuery] string? recallSetCode)
            => Results.Ok(await service.BulkImportVocabularyV2Async(http.AdminId(), http.AdminName(), file, dryRun ?? true, importBatchId, recallSetCode, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentWrite");

        // Phase 3 — backfill TTS audio for vocabulary terms missing audio.
        // `batchId` (optional) limits to terms imported under that batch;
        // omitted = platform-wide sweep capped at 5000 rows.
        admin.MapPost("/vocabulary/audio/backfill", async (AdminService service, CancellationToken ct,
                [FromQuery] string? batchId, [FromQuery] bool? missingOnly)
            => Results.Ok(await service.EnqueueVocabularyAudioBackfillAsync(batchId, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/audio/cancel", async (string importBatchId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CancelVocabularyImportAudioBackfillAsync(importBatchId, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/import/batches/{importBatchId}", async (string importBatchId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetVocabularyImportBatchSummaryAsync(importBatchId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/vocabulary/import/batches/{importBatchId}/export", async (string importBatchId, AdminService service, CancellationToken ct) =>
            {
                var export = await service.ExportVocabularyImportBatchCsvAsync(importBatchId, ct);
                return Results.File(export.Bytes, "text/csv; charset=utf-8", export.FileName);
            })
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/reconcile", async (string importBatchId, IFormFile file, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReconcileVocabularyImportBatchAsync(importBatchId, file, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/rollback", async (string importBatchId, HttpContext http, AdminVocabularyImportRollbackRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RollbackVocabularyImportBatchAsync(http.AdminId(), http.AdminName(), importBatchId, request, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/ai/draft", async (HttpContext http, AdminVocabularyAiDraftRequest request,
            VocabularyDraftService draftSvc, CancellationToken ct) =>
        {
            try
            {
                var result = await draftSvc.GenerateAsync(request, http.AdminId(), http.AdminName(), null, ct);
                return Results.Ok(result);
            }
            catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
            {
                return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
            }
        })
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/ai/draft/accept", async (HttpContext http, AdminVocabularyAiDraftAcceptRequest request,
            VocabularyDraftService draftSvc, CancellationToken ct) =>
        {
            var created = await draftSvc.AcceptAsync(request, http.AdminId(), http.AdminName(), ct);
            return Results.Ok(new { createdIds = created, count = created.Count });
        })
            .WithAdminWrite("AdminContentWrite");

        // ── Conversation Template Admin CRUD ────────────────

        admin.MapGet("/conversation/templates", async (AdminService service, CancellationToken ct,
            string? profession, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetConversationTemplatesAsync(profession, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/templates/{templateId}", async (string templateId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetConversationTemplateDetailAsync(templateId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/conversation/templates", async (HttpContext http, AdminConversationTemplateCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateConversationTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/conversation/templates/{templateId}", async (string templateId, HttpContext http, AdminConversationTemplateUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/conversation/templates/{templateId}/archive", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/conversation/templates/{templateId}/force-delete", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/conversation/templates/{templateId}/publish", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/conversation/settings", async (
                OetLearner.Api.Services.Conversation.IConversationOptionsProvider provider,
                CancellationToken ct) =>
            {
                var merged = await provider.GetAsync(ct);
                // Mask secret material — admins should re-enter to change.
                return Results.Ok(new
                {
                    merged.Enabled,
                    merged.AsrProvider,
                    merged.TtsProvider,
                    merged.AzureSpeechRegion,
                    merged.AzureLocale,
                    merged.WhisperBaseUrl,
                    merged.WhisperModel,
                    merged.DeepgramModel,
                    merged.DeepgramLanguage,
                    merged.RealtimeSttEnabled,
                    merged.RealtimeAsrProvider,
                    merged.RealtimeSttAllowRealProvider,
                    merged.RealtimeSttRealProviderProductionAuthorized,
                    merged.RealtimeSttFallbackToBatch,
                    merged.RealtimeSttProviderConnectTimeoutSeconds,
                    merged.RealtimeSttMaxChunkBytes,
                    merged.RealtimeSttPartialMinIntervalMs,
                    merged.RealtimeSttTurnIdleTimeoutSeconds,
                    merged.RealtimeSttMaxConcurrentStreamsPerUser,
                    merged.RealtimeSttMaxAudioSecondsPerSession,
                    merged.RealtimeSttDailyAudioSecondsPerUser,
                    merged.RealtimeSttMonthlyBudgetCapUsd,
                    merged.RealtimeSttEstimatedCostUsdPerMinute,
                    merged.RealtimeSttProviderSessionTopology,
                    merged.RealtimeSttRegionId,
                    merged.RealtimeSttAssumeLearnersAdult,
                    merged.RealtimeSttAllowManagedLearnerRealProvider,
                    merged.RealtimeSttConsentVersion,
                    merged.RealtimeSttRollbackMode,
                    merged.RealtimeSttAllowedMimeTypes,
                    merged.ElevenLabsSttBaseUrl,
                    merged.ElevenLabsSttModel,
                    merged.ElevenLabsSttLanguage,
                    merged.ElevenLabsSttAudioFormat,
                    merged.ElevenLabsSttCommitStrategy,
                    merged.ElevenLabsSttKeytermsCsv,
                    merged.ElevenLabsSttEnableProviderLogging,
                    merged.ElevenLabsSttTokenTtlSeconds,
                    merged.ElevenLabsTtsBaseUrl,
                    merged.ElevenLabsDefaultVoiceId,
                    merged.ElevenLabsModel,
                    merged.ElevenLabsOutputFormat,
                    merged.ElevenLabsPronunciationDictionaryId,
                    merged.ElevenLabsPronunciationDictionaryVersionId,
                    merged.ElevenLabsStability,
                    merged.ElevenLabsSimilarityBoost,
                    merged.ElevenLabsStyle,
                    merged.ElevenLabsUseSpeakerBoost,
                    merged.MaxAudioBytes,
                    merged.AllowedMimeTypes,
                    merged.AudioRetentionDays,
                    merged.PrepDurationSeconds,
                    merged.MaxSessionDurationSeconds,
                    merged.MaxTurnDurationSeconds,
                    merged.EnabledTaskTypes,
                    merged.FreeTierSessionsLimit,
                    merged.FreeTierWindowDays,
                    merged.ReplyModel,
                    merged.EvaluationModel,
                    merged.ReplyTemperature,
                    merged.EvaluationTemperature,
                    // secret hints only
                    AzureSpeechKeyPresent = !string.IsNullOrEmpty(merged.AzureSpeechKey),
                    WhisperApiKeyPresent = !string.IsNullOrEmpty(merged.WhisperApiKey),
                    DeepgramApiKeyPresent = !string.IsNullOrEmpty(merged.DeepgramApiKey),
                    ElevenLabsSttApiKeyPresent = !string.IsNullOrEmpty(merged.ElevenLabsSttApiKey),
                    ElevenLabsApiKeyPresent = !string.IsNullOrEmpty(merged.ElevenLabsApiKey),
                });
            })
            .WithAdminRead("AdminAiConfig");

        admin.MapPut("/conversation/settings", async (
                HttpContext http,
                OetLearner.Api.Contracts.AdminConversationSettingsRequest request,
                OetLearner.Api.Data.LearnerDbContext db,
                OetLearner.Api.Services.Conversation.IConversationOptionsProvider provider,
                ILaunchReadinessService launchReadinessService,
                IOptions<ConversationOptions> baseConversationOptions,
                IWebHostEnvironment environment,
                IConfiguration configuration,
                CancellationToken ct) =>
            {
                ValidateConversationSettingsRequest(request);
                var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationSettings.Where(r => r.Id == "default"), ct);
                var now = DateTimeOffset.UtcNow;
                if (row is null)
                {
                    row = new OetLearner.Api.Domain.ConversationSettingsRow { Id = "default", UpdatedAt = now };
                    db.ConversationSettings.Add(row);
                }

                // Scalar overrides — null in request = leave stored value untouched.
                if (request.Enabled.HasValue) row.Enabled = request.Enabled;
                if (request.AsrProvider is not null) row.AsrProvider = request.AsrProvider;
                if (request.TtsProvider is not null) row.TtsProvider = request.TtsProvider;
                if (request.AzureSpeechRegion is not null) row.AzureSpeechRegion = request.AzureSpeechRegion;
                if (request.AzureLocale is not null) row.AzureLocale = request.AzureLocale;
                if (request.WhisperBaseUrl is not null) row.WhisperBaseUrl = request.WhisperBaseUrl;
                if (request.WhisperModel is not null) row.WhisperModel = request.WhisperModel;
                if (request.DeepgramModel is not null) row.DeepgramModel = request.DeepgramModel;
                if (request.DeepgramLanguage is not null) row.DeepgramLanguage = request.DeepgramLanguage;
                if (request.RealtimeSttEnabled.HasValue) row.RealtimeSttEnabled = request.RealtimeSttEnabled;
                if (request.RealtimeAsrProvider is not null) row.RealtimeAsrProvider = NormalizeRealtimeAsrProvider(request.RealtimeAsrProvider);
                if (request.RealtimeSttAllowRealProvider.HasValue) row.RealtimeSttAllowRealProvider = request.RealtimeSttAllowRealProvider;
                if (request.RealtimeSttRealProviderProductionAuthorized.HasValue) row.RealtimeSttRealProviderProductionAuthorized = request.RealtimeSttRealProviderProductionAuthorized;
                if (request.RealtimeSttFallbackToBatch.HasValue) row.RealtimeSttFallbackToBatch = request.RealtimeSttFallbackToBatch;
                if (request.RealtimeSttProviderConnectTimeoutSeconds.HasValue) row.RealtimeSttProviderConnectTimeoutSeconds = request.RealtimeSttProviderConnectTimeoutSeconds;
                if (request.RealtimeSttMaxChunkBytes.HasValue) row.RealtimeSttMaxChunkBytes = request.RealtimeSttMaxChunkBytes;
                if (request.RealtimeSttPartialMinIntervalMs.HasValue) row.RealtimeSttPartialMinIntervalMs = request.RealtimeSttPartialMinIntervalMs;
                if (request.RealtimeSttTurnIdleTimeoutSeconds.HasValue) row.RealtimeSttTurnIdleTimeoutSeconds = request.RealtimeSttTurnIdleTimeoutSeconds;
                if (request.RealtimeSttMaxConcurrentStreamsPerUser.HasValue) row.RealtimeSttMaxConcurrentStreamsPerUser = request.RealtimeSttMaxConcurrentStreamsPerUser;
                if (request.RealtimeSttMaxAudioSecondsPerSession.HasValue) row.RealtimeSttMaxAudioSecondsPerSession = request.RealtimeSttMaxAudioSecondsPerSession;
                if (request.RealtimeSttDailyAudioSecondsPerUser.HasValue) row.RealtimeSttDailyAudioSecondsPerUser = request.RealtimeSttDailyAudioSecondsPerUser;
                if (request.RealtimeSttMonthlyBudgetCapUsd.HasValue) row.RealtimeSttMonthlyBudgetCapUsd = request.RealtimeSttMonthlyBudgetCapUsd;
                if (request.RealtimeSttEstimatedCostUsdPerMinute.HasValue) row.RealtimeSttEstimatedCostUsdPerMinute = request.RealtimeSttEstimatedCostUsdPerMinute;
                if (request.RealtimeSttProviderSessionTopology is not null) row.RealtimeSttProviderSessionTopology = NormalizeRealtimeTopology(request.RealtimeSttProviderSessionTopology);
                if (request.RealtimeSttRegionId is not null) row.RealtimeSttRegionId = request.RealtimeSttRegionId;
                if (request.RealtimeSttAssumeLearnersAdult.HasValue) row.RealtimeSttAssumeLearnersAdult = request.RealtimeSttAssumeLearnersAdult;
                if (request.RealtimeSttAllowManagedLearnerRealProvider.HasValue) row.RealtimeSttAllowManagedLearnerRealProvider = request.RealtimeSttAllowManagedLearnerRealProvider;
                if (request.RealtimeSttConsentVersion is not null) row.RealtimeSttConsentVersion = request.RealtimeSttConsentVersion;
                if (request.RealtimeSttRollbackMode is not null) row.RealtimeSttRollbackMode = request.RealtimeSttRollbackMode;
                if (request.RealtimeSttAllowedMimeTypes is not null) row.RealtimeSttAllowedMimeTypesCsv = string.Join(",", request.RealtimeSttAllowedMimeTypes.Select(x => x.Trim()).Where(x => x.Length > 0));
                if (request.ElevenLabsSttBaseUrl is not null) row.ElevenLabsSttBaseUrl = request.ElevenLabsSttBaseUrl;
                if (request.ElevenLabsSttModel is not null) row.ElevenLabsSttModel = request.ElevenLabsSttModel;
                if (request.ElevenLabsSttLanguage is not null) row.ElevenLabsSttLanguage = request.ElevenLabsSttLanguage;
                if (request.ElevenLabsSttAudioFormat is not null) row.ElevenLabsSttAudioFormat = request.ElevenLabsSttAudioFormat;
                if (request.ElevenLabsSttCommitStrategy is not null) row.ElevenLabsSttCommitStrategy = request.ElevenLabsSttCommitStrategy;
                if (request.ElevenLabsSttKeytermsCsv is not null) row.ElevenLabsSttKeytermsCsv = request.ElevenLabsSttKeytermsCsv;
                if (request.ElevenLabsSttEnableProviderLogging.HasValue) row.ElevenLabsSttEnableProviderLogging = request.ElevenLabsSttEnableProviderLogging;
                if (request.ElevenLabsSttTokenTtlSeconds.HasValue) row.ElevenLabsSttTokenTtlSeconds = request.ElevenLabsSttTokenTtlSeconds;
                if (request.ElevenLabsTtsBaseUrl is not null) row.ElevenLabsTtsBaseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(request.ElevenLabsTtsBaseUrl);
                if (request.ElevenLabsDefaultVoiceId is not null) row.ElevenLabsDefaultVoiceId = request.ElevenLabsDefaultVoiceId;
                if (request.ElevenLabsModel is not null) row.ElevenLabsModel = request.ElevenLabsModel;
                if (request.ElevenLabsOutputFormat is not null) row.ElevenLabsOutputFormat = NormalizeElevenLabsOutputFormat(request.ElevenLabsOutputFormat);
                if (request.ElevenLabsPronunciationDictionaryId is not null) row.ElevenLabsPronunciationDictionaryId = request.ElevenLabsPronunciationDictionaryId;
                if (request.ElevenLabsPronunciationDictionaryVersionId is not null) row.ElevenLabsPronunciationDictionaryVersionId = request.ElevenLabsPronunciationDictionaryVersionId;
                if (request.ElevenLabsStability.HasValue) row.ElevenLabsStability = request.ElevenLabsStability;
                if (request.ElevenLabsSimilarityBoost.HasValue) row.ElevenLabsSimilarityBoost = request.ElevenLabsSimilarityBoost;
                if (request.ElevenLabsStyle.HasValue) row.ElevenLabsStyle = request.ElevenLabsStyle;
                if (request.ElevenLabsUseSpeakerBoost.HasValue) row.ElevenLabsUseSpeakerBoost = request.ElevenLabsUseSpeakerBoost;
                if (request.MaxAudioBytes.HasValue) row.MaxAudioBytes = request.MaxAudioBytes;
                if (request.AudioRetentionDays.HasValue) row.AudioRetentionDays = request.AudioRetentionDays;
                if (request.PrepDurationSeconds.HasValue) row.PrepDurationSeconds = request.PrepDurationSeconds;
                if (request.MaxSessionDurationSeconds.HasValue) row.MaxSessionDurationSeconds = request.MaxSessionDurationSeconds;
                if (request.MaxTurnDurationSeconds.HasValue) row.MaxTurnDurationSeconds = request.MaxTurnDurationSeconds;
                if (request.EnabledTaskTypes is not null) row.EnabledTaskTypesCsv = string.Join(",", request.EnabledTaskTypes);
                if (request.FreeTierSessionsLimit.HasValue) row.FreeTierSessionsLimit = request.FreeTierSessionsLimit;
                if (request.FreeTierWindowDays.HasValue) row.FreeTierWindowDays = request.FreeTierWindowDays;
                if (request.ReplyModel is not null) row.ReplyModel = request.ReplyModel;
                if (request.EvaluationModel is not null) row.EvaluationModel = request.EvaluationModel;
                if (request.ReplyTemperature.HasValue) row.ReplyTemperature = request.ReplyTemperature;
                if (request.EvaluationTemperature.HasValue) row.EvaluationTemperature = request.EvaluationTemperature;

                // Secrets — encrypt on the way in. Empty string = clear; null = leave.
                var optsProvider = (OetLearner.Api.Services.Conversation.ConversationOptionsProvider)provider;
                if (request.AzureSpeechKey is not null) row.AzureSpeechKeyEncrypted = request.AzureSpeechKey.Length == 0 ? null : optsProvider.Protect(request.AzureSpeechKey);
                if (request.WhisperApiKey is not null) row.WhisperApiKeyEncrypted = request.WhisperApiKey.Length == 0 ? null : optsProvider.Protect(request.WhisperApiKey);
                if (request.DeepgramApiKey is not null) row.DeepgramApiKeyEncrypted = request.DeepgramApiKey.Length == 0 ? null : optsProvider.Protect(request.DeepgramApiKey);
                if (request.ElevenLabsSttApiKey is not null) row.ElevenLabsSttApiKeyEncrypted = request.ElevenLabsSttApiKey.Length == 0 ? null : optsProvider.Protect(request.ElevenLabsSttApiKey);
                if (request.ElevenLabsApiKey is not null) row.ElevenLabsApiKeyEncrypted = request.ElevenLabsApiKey.Length == 0 ? null : optsProvider.Protect(request.ElevenLabsApiKey);

                row.UpdatedAt = now;
                row.UpdatedByUserId = http.AdminId();
                row.UpdatedByUserName = http.AdminName();
                var effectiveAllowRealProvider = row.RealtimeSttAllowRealProvider ?? baseConversationOptions.Value.RealtimeSttAllowRealProvider;
                var effectiveProductionAuthorized = row.RealtimeSttRealProviderProductionAuthorized ?? baseConversationOptions.Value.RealtimeSttRealProviderProductionAuthorized;
                var effectiveRealtimeEnabled = row.RealtimeSttEnabled ?? baseConversationOptions.Value.RealtimeSttEnabled;
                var effectiveRealtimeProvider = NormalizeRealtimeAsrProvider(row.RealtimeAsrProvider ?? baseConversationOptions.Value.RealtimeAsrProvider);
                var allowProductionMocks = configuration.GetValue<bool>(ProductionProviderSafetyValidator.AllowMockProvidersKey);
                if (environment.IsProduction() && !allowProductionMocks && effectiveRealtimeEnabled && effectiveRealtimeProvider == "mock")
                {
                    throw ApiException.Validation(
                        "REALTIME_PRODUCTION_MOCK_FORBIDDEN",
                        "Production realtime STT cannot use the mock provider. Configure a real provider or disable realtime STT.");
                }

                if (effectiveAllowRealProvider || effectiveProductionAuthorized)
                {
                    if (RealtimeCriticalSettingsChanged(request))
                    {
                        throw ApiException.Validation(
                            "REALTIME_LAUNCH_READINESS_STALE",
                            "Disable realtime real-provider authorization before changing provider, model, region, spend, consent, topology, or audio-format settings; re-approve launch readiness after new evidence is attached.");
                    }

                    var effectiveBudgetCap = row.RealtimeSttMonthlyBudgetCapUsd ?? baseConversationOptions.Value.RealtimeSttMonthlyBudgetCapUsd;
                    var effectiveDailySeconds = row.RealtimeSttDailyAudioSecondsPerUser ?? baseConversationOptions.Value.RealtimeSttDailyAudioSecondsPerUser;
                    var effectiveCostPerMinute = row.RealtimeSttEstimatedCostUsdPerMinute ?? baseConversationOptions.Value.RealtimeSttEstimatedCostUsdPerMinute;
                    var effectiveTopology = NormalizeRealtimeTopology(row.RealtimeSttProviderSessionTopology ?? baseConversationOptions.Value.RealtimeSttProviderSessionTopology);
                    var effectiveRegion = row.RealtimeSttRegionId ?? baseConversationOptions.Value.RealtimeSttRegionId;
                    var effectiveAdultAssumption = row.RealtimeSttAssumeLearnersAdult ?? baseConversationOptions.Value.RealtimeSttAssumeLearnersAdult;
                    var effectiveManagedLearnerRealProvider = row.RealtimeSttAllowManagedLearnerRealProvider ?? baseConversationOptions.Value.RealtimeSttAllowManagedLearnerRealProvider;
                    var effectiveElevenLabsSttKeyPresent = row.ElevenLabsSttApiKeyEncrypted is not null
                                                           || !string.IsNullOrWhiteSpace(baseConversationOptions.Value.ElevenLabsSttApiKey);
                    if (effectiveBudgetCap <= 0 || effectiveDailySeconds <= 0 || effectiveCostPerMinute <= 0)
                    {
                        throw ApiException.Validation(
                            "REALTIME_SPEND_GATES_REQUIRED",
                            "Realtime STT real-provider authorization requires positive monthly budget, daily seconds, and estimated cost-per-minute controls.");
                    }

                    if (effectiveRealtimeProvider is not ("elevenlabs" or "elevenlabs-stt" or "elevenlabs-scribe")
                        || !effectiveElevenLabsSttKeyPresent
                        || !effectiveAdultAssumption
                        || effectiveManagedLearnerRealProvider
                        || string.IsNullOrWhiteSpace(effectiveRegion)
                        || !IsApprovedRealtimeTopology(effectiveTopology))
                    {
                        throw ApiException.Validation(
                            "REALTIME_REAL_PROVIDER_GATES_REQUIRED",
                            "Realtime STT real-provider authorization requires ElevenLabs STT credentials, adult-only learner assumption, managed-learner real-provider processing disabled, approved topology, and a region id.");
                    }

                    var readiness = await launchReadinessService.GetSettingsAsync(ct);
                    ValidateRealtimeLaunchReadiness(readiness);
                }
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ActorId = row.UpdatedByUserId ?? "system",
                    ActorName = row.UpdatedByUserName ?? "system",
                    Action = "ConversationSettingsUpdated",
                    ResourceType = "ConversationSettings",
                    ResourceId = row.Id,
                    Details = JsonSupport.Serialize(new
                    {
                        row.Enabled,
                        row.RealtimeSttEnabled,
                        row.RealtimeAsrProvider,
                        row.RealtimeSttAllowRealProvider,
                        row.RealtimeSttRealProviderProductionAuthorized,
                        row.RealtimeSttFallbackToBatch,
                        row.RealtimeSttProviderConnectTimeoutSeconds,
                        row.RealtimeSttMaxChunkBytes,
                        row.RealtimeSttMaxConcurrentStreamsPerUser,
                        row.RealtimeSttMaxAudioSecondsPerSession,
                        row.RealtimeSttDailyAudioSecondsPerUser,
                        row.RealtimeSttMonthlyBudgetCapUsd,
                        row.RealtimeSttEstimatedCostUsdPerMinute,
                        row.RealtimeSttProviderSessionTopology,
                        row.RealtimeSttRegionId,
                        row.RealtimeSttAssumeLearnersAdult,
                        row.RealtimeSttAllowManagedLearnerRealProvider,
                        row.RealtimeSttRollbackMode,
                        row.RealtimeSttAllowedMimeTypesCsv,
                        ElevenLabsSttApiKeyChanged = request.ElevenLabsSttApiKey is not null,
                    }),
                    OccurredAt = now,
                });
                await db.SaveChangesAsync(ct);
                provider.Invalidate();

                return Results.Ok(new { ok = true, updatedAt = now });
            })
            .WithAdminWrite("AdminAiConfig");

        // Admin sessions / evaluations operational viewer
        admin.MapGet("/conversation/sessions", async (
                OetLearner.Api.Data.LearnerDbContext db,
                string? userId, string? state, string? taskTypeCode, int? page, int? pageSize,
                CancellationToken ct) =>
            {
                var p = page is null or < 1 ? 1 : page.Value;
                var ps = pageSize is null or < 1 or > 100 ? 25 : pageSize.Value;
                var q = db.ConversationSessions.AsQueryable();
                if (!string.IsNullOrWhiteSpace(userId)) q = q.Where(s => s.UserId == userId);
                if (!string.IsNullOrWhiteSpace(state)) q = q.Where(s => s.State == state);
                if (!string.IsNullOrWhiteSpace(taskTypeCode)) q = q.Where(s => s.TaskTypeCode == taskTypeCode);
                var total = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(q, ct);
                var items = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    q.OrderByDescending(s => s.CreatedAt).Skip((p - 1) * ps).Take(ps), ct);
                return Results.Ok(new { total, page = p, pageSize = ps, items = items.Select(s => new
                {
                    s.Id, s.UserId, s.TaskTypeCode, s.Profession, s.State, s.TurnCount, s.DurationSeconds,
                    s.TemplateId, s.LastErrorCode, s.CreatedAt, s.StartedAt, s.CompletedAt,
                }) });
            })
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/sessions/{sessionId}", async (
                string sessionId,
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
            {
                var session = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationSessions.AsQueryable(), s => s.Id == sessionId, ct);
                if (session is null) return Results.NotFound();
                var turns = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.ConversationTurns.Where(t => t.SessionId == sessionId).OrderBy(t => t.TurnNumber), ct);
                var evaluation = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationEvaluations.AsQueryable(), e => e.SessionId == sessionId, ct);
                var annotations = evaluation is null
                    ? new List<OetLearner.Api.Domain.ConversationTurnAnnotation>()
                    : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                        db.ConversationTurnAnnotations.Where(a => a.EvaluationId == evaluation.Id).OrderBy(a => a.TurnNumber), ct);
                return Results.Ok(new
                {
                    session = new
                    {
                        session.Id, session.UserId, session.TaskTypeCode, session.Profession, session.State,
                        session.TurnCount, session.DurationSeconds, session.TemplateId, session.LastErrorCode,
                        session.CreatedAt, session.StartedAt, session.CompletedAt, session.ScenarioJson,
                    },
                    turns = turns.Select(t => new
                    {
                        t.TurnNumber, t.Role, t.Content, t.AudioUrl, t.DurationMs,
                        t.TimestampMs, t.ConfidenceScore, t.AiFeatureCode, t.CreatedAt,
                    }),
                    evaluation = evaluation is null ? null : new
                    {
                        evaluation.Id, evaluation.OverallScaled, evaluation.OverallGrade, evaluation.Passed,
                        evaluation.CriteriaJson, evaluation.StrengthsJson, evaluation.ImprovementsJson,
                        evaluation.SuggestedPracticeJson, evaluation.AppliedRuleIdsJson,
                        evaluation.RulebookVersion, evaluation.Advisory, evaluation.CreatedAt,
                    },
                    annotations = annotations.Select(a => new
                    {
                        a.TurnNumber, a.Type, a.Category, a.RuleId, a.Evidence, a.Suggestion, a.CreatedAt,
                    }),
                });
            })
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/evaluations.csv", async (
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
            {
                var evals = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.ConversationEvaluations.OrderByDescending(e => e.CreatedAt).Take(10000), ct);
                var csv = new System.Text.StringBuilder();
                csv.AppendLine("Id,SessionId,UserId,OverallScaled,OverallGrade,Passed,RulebookVersion,CreatedAt");
                foreach (var e in evals)
                    csv.AppendLine($"{e.Id},{e.SessionId},{e.UserId},{e.OverallScaled},{e.OverallGrade},{e.Passed},{e.RulebookVersion},{e.CreatedAt:O}");
                return Results.File(System.Text.Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "conversation-evaluations.csv");
            })
            .WithAdminRead("AdminContentRead");

        // TTS voice preview — posts sample text to the currently-configured TTS
        // and returns the audio bytes so admins can hear the configured voice.
        admin.MapPost("/conversation/tts-preview", async (
                OetLearner.Api.Contracts.AdminConversationTtsPreviewRequest request,
                OetLearner.Api.Services.Conversation.Tts.IConversationTtsProviderSelector selector,
                CancellationToken ct) =>
            {
                var provider = await selector.TrySelectAsync(ct);
                if (provider is null) return new ApiErrorResult(400, "tts_disabled", "Text-to-speech is not configured.");
                var text = string.IsNullOrWhiteSpace(request.Text)
                    ? "Good morning. Thank you for coming in today. How can I help you?"
                    : request.Text;
                var voice = request.Voice ?? "";
                var locale = string.IsNullOrWhiteSpace(request.Locale) ? "en-GB" : request.Locale;
                var result = await provider.SynthesizeAsync(
                    new OetLearner.Api.Services.Conversation.Tts.ConversationTtsRequest(
                        text, voice, locale,
                        ModelVariant: request.ModelVariant,
                        Instructions: request.Instructions),
                    ct);
                if (result.Audio.Length == 0) return Results.NoContent();
                return Results.File(result.Audio, result.MimeType, "tts-preview.mp3");
            })
            .RequireRateLimiting("PerUserWrite")
            .WithAdminRead("AdminContentRead");

        // ── Pronunciation Drill Admin CRUD ──────────────────

        admin.MapGet("/pronunciation/drills", async (AdminService service, CancellationToken ct,
            string? profession, string? difficulty, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetPronunciationDrillsAsync(profession, difficulty, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/pronunciation/drills/{drillId}", async (string drillId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetPronunciationDrillDetailAsync(drillId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/pronunciation/drills", async (HttpContext http, AdminPronunciationDrillCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreatePronunciationDrillAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/pronunciation/drills/{drillId}", async (string drillId, HttpContext http, AdminPronunciationDrillUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdatePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/pronunciation/drills/{drillId}/archive", async (string drillId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchivePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/pronunciation/drills/{drillId}/force-delete", async (string drillId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeletePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // AI-assisted draft of a pronunciation drill. Routes through the
        // grounded gateway (Kind=Pronunciation, Task=GeneratePronunciationDrill,
        // FeatureCode=admin.pronunciation_draft). Platform-only by policy.
        admin.MapPost("/pronunciation/drills/ai-draft", async (
            HttpContext http,
            AdminPronunciationDrillAiDraftRequest request,
            OetLearner.Api.Services.Pronunciation.IPronunciationAdminDraftService draftService,
            CancellationToken ct)
            => Results.Ok(await draftService.GenerateDraftAsync(request, http.AdminId(), ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── Notification Template Admin CRUD ────────────────

        admin.MapGet("/notification-templates", async (AdminService service, CancellationToken ct,
            string? channel, string? category, int? page, int? pageSize)
            => Results.Ok(await service.GetNotificationTemplatesAsync(channel, category, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/notification-templates/{templateId}", async (string templateId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetNotificationTemplateDetailAsync(templateId, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/notification-templates", async (HttpContext http, AdminNotificationTemplateCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateNotificationTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPut("/notification-templates/{templateId}", async (string templateId, HttpContext http, AdminNotificationTemplateUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateNotificationTemplateAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/notification-templates/{templateId}", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteNotificationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPatch("/notification-templates/{templateId}/status", async (string templateId, HttpContext http, AdminNotificationTemplateStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetNotificationTemplateStatusAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Sends the template to the acting admin's own inbox (the UI posts no body).
        admin.MapPost("/notification-templates/{templateId}/test-send", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SendNotificationTemplateTestAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Free Tier Management ────────────────────────────

        admin.MapGet("/free-tier", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreeTierConfigAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/free-tier", async (HttpContext http, AdminFreeTierConfigUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateFreeTierConfigAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/free-tier/content", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreeTierContentAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/free-tier/content", async (
            HttpContext http,
            AdminFreeTierContentSelectionUpdateRequest request,
            AdminService service,
            CancellationToken ct)
            => Results.Ok(await service.UpdateFreeTierContentAsync(
                http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/free-tier/usage-stats", async (AdminService service, CancellationToken ct,
            int? page, int? pageSize)
            => Results.Ok(await service.GetFreeTierUsageStatsAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        // ── Community Moderation ────────────────────────

        admin.MapGet("/community/threads", async (
            [FromQuery] string? categoryId,
            [FromQuery] int page,
            [FromQuery] int pageSize,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var ps = pageSize <= 0 ? 20 : pageSize;
            var pg = page <= 0 ? 1 : page;
            var query = db.ForumThreads.AsQueryable();
            if (!string.IsNullOrEmpty(categoryId)) query = query.Where(t => t.CategoryId == categoryId);
            var total = await query.CountAsync(ct);
            var threads = await query
                .OrderByDescending(t => t.IsPinned)
                .ThenByDescending(t => t.LastActivityAt)
                .Skip((pg - 1) * ps)
                .Take(ps)
                .ToListAsync(ct);

            return Results.Ok(new
            {
                total,
                threads = threads.Select(t => new
                {
                    id = t.Id,
                    categoryId = t.CategoryId,
                    title = t.Title,
                    authorDisplayName = t.AuthorDisplayName,
                    authorRole = t.AuthorRole,
                    isPinned = t.IsPinned,
                    isLocked = t.IsLocked,
                    replyCount = t.ReplyCount,
                    viewCount = t.ViewCount,
                    likeCount = t.LikeCount,
                    createdAt = t.CreatedAt,
                    lastActivityAt = t.LastActivityAt
                })
            });
        }).WithAdminRead("AdminSystemAdmin");

        admin.MapPatch("/community/threads/{threadId}/pin", async (string threadId,
            AdminCommunityPinRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread == null) return new ApiErrorResult(404, "THREAD_NOT_FOUND", "Thread not found.");
            thread.IsPinned = request.IsPinned;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = thread.Id, isPinned = thread.IsPinned });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapPatch("/community/threads/{threadId}/lock", async (string threadId,
            AdminCommunityLockRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread == null) return new ApiErrorResult(404, "THREAD_NOT_FOUND", "Thread not found.");
            thread.IsLocked = request.IsLocked;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = thread.Id, isLocked = thread.IsLocked });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/community/threads/{threadId}", async (string threadId,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread == null) return new ApiErrorResult(404, "THREAD_NOT_FOUND", "Thread not found.");
            var replies = await db.ForumReplies.Where(r => r.ThreadId == threadId).ToListAsync(ct);
            db.ForumReplies.RemoveRange(replies);
            db.ForumThreads.Remove(thread);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { deleted = true });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/community/threads/{threadId}/replies/{replyId}", async (string threadId, string replyId,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var reply = await db.ForumReplies.FirstOrDefaultAsync(r => r.Id == replyId && r.ThreadId == threadId, ct);
            if (reply == null) return new ApiErrorResult(404, "REPLY_NOT_FOUND", "Reply not found.");
            db.ForumReplies.Remove(reply);
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread != null && thread.ReplyCount > 0) thread.ReplyCount--;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { deleted = true });
        }).WithAdminWrite("AdminSystemAdmin");

        // ── Role & Permission Management ────────────────────

        admin.MapGet("/roles", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var builtInRoles = AdminRoleCatalog.BuiltInRoles.Select(role => new
            {
                id = role.Id,
                name = role.Name,
                description = role.Description,
                isBuiltIn = true,
                permissions = role.Permissions
            });
            return Results.Ok(new { roles = builtInRoles });
        }).WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/roles", async (AdminRoleCreateRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return new ApiErrorResult(400, "ROLE_NAME_REQUIRED", "Role name is required.");
            var invalidPerms = request.Permissions.Except(AdminPermissions.All).ToArray();
            if (invalidPerms.Length > 0)
                return InvalidPermissions(invalidPerms);
            var role = new
            {
                id = Guid.NewGuid().ToString(),
                name = request.Name,
                description = request.Description,
                isBuiltIn = false,
                permissions = request.Permissions,
                createdAt = DateTime.UtcNow
            };
            return Results.Ok(new { role });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapPut("/roles/{roleId}", async (string roleId, AdminRoleUpdateRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            if (AdminRoleCatalog.BuiltInRoleIds.Contains(roleId))
                return new ApiErrorResult(400, "CANNOT_MODIFY_BUILTIN_ROLE", "Built-in roles cannot be modified.");
            if (string.IsNullOrWhiteSpace(request.Name))
                return new ApiErrorResult(400, "ROLE_NAME_REQUIRED", "Role name is required.");
            var invalidPerms = request.Permissions.Except(AdminPermissions.All).ToArray();
            if (invalidPerms.Length > 0)
                return InvalidPermissions(invalidPerms);
            return Results.Ok(new { id = roleId, name = request.Name, description = request.Description, permissions = request.Permissions, updatedAt = DateTime.UtcNow });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/roles/{roleId}", async (string roleId, LearnerDbContext db, CancellationToken ct) =>
        {
            if (AdminRoleCatalog.BuiltInRoleIds.Contains(roleId))
                return new ApiErrorResult(400, "CANNOT_DELETE_BUILTIN_ROLE", "Built-in roles cannot be deleted.");
            return Results.Ok(new { deleted = true, roleId });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/roles/{roleId}/users", async (string roleId, LearnerDbContext db, CancellationToken ct) =>
        {
            var users = await db.AdminUsers
                .Where(u => u.Role == roleId)
                .Select(u => new { u.Id, u.DisplayName, u.Email, u.Role, u.IsActive })
                .ToListAsync(ct);
            return Results.Ok(new { roleId, users });
        }).WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/roles/{roleId}/users/{userId}", async (string roleId, string userId, HttpContext http, LearnerDbContext db, IOptions<OwnerAgentOptions> ownerAgentOptions, CancellationToken ct) =>
        {
            // Owner-account hardening: only the owner may change the owner's admin role.
            OwnerAgentAccountProtection.EnsureMutationAllowed(
                ownerAgentOptions.Value, http.User.FindFirstValue(ClaimTypes.NameIdentifier), userId, "change the admin role");

            var role = AdminRoleCatalog.Find(roleId);
            if (role is null)
                return Results.BadRequest(new { code = "BUILTIN_ROLE_NOT_FOUND", message = $"Role '{roleId}' is not a built-in role.", roleId });

            var user = await db.AdminUsers.FindAsync([userId], ct);
            if (user == null) return new ApiErrorResult(404, "USER_NOT_FOUND", "User not found.");

            var account = await db.ApplicationUserAccounts
                .AsNoTracking()
                .SingleOrDefaultAsync(account => account.Id == userId, ct);
            if (account is null || !string.Equals(account.Role, ApplicationUserRoles.Admin, StringComparison.Ordinal))
                return Results.BadRequest(new { code = "ROLE_TARGET_MUST_BE_ADMIN", message = $"User '{userId}' is not an admin account, so it cannot hold an admin role.", userId });

            user.Role = role.Id;

            var existingGrants = await db.AdminPermissionGrants
                .Where(grant => grant.AdminUserId == userId)
                .ToListAsync(ct);
            db.AdminPermissionGrants.RemoveRange(existingGrants);

            var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            var grantedAt = DateTimeOffset.UtcNow;
            var activeSessions = await db.RefreshTokenRecords
                .Where(token => token.ApplicationUserAccountId == userId && token.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var session in activeSessions)
            {
                session.RevokedAt = grantedAt;
            }
            foreach (var permission in role.Permissions.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                db.AdminPermissionGrants.Add(new AdminPermissionGrant
                {
                    Id = Guid.NewGuid().ToString("N"),
                    AdminUserId = userId,
                    Permission = permission,
                    GrantedBy = actorId,
                    GrantedAt = grantedAt
                });
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = grantedAt,
                ActorId = actorId,
                ActorAuthAccountId = actorId,
                ActorName = actorName,
                Action = "AssignAdminRole",
                ResourceType = "AdminRole",
                ResourceId = userId,
                Details = $"role={role.Id};permissions={string.Join(",", role.Permissions)};revokedSessions={activeSessions.Count}"
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new { assigned = true, userId, roleId = role.Id, permissions = role.Permissions });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/roles/{roleId}/users/{userId}", async (string roleId, string userId, HttpContext http, LearnerDbContext db, IOptions<OwnerAgentOptions> ownerAgentOptions, CancellationToken ct) =>
        {
            OwnerAgentAccountProtection.EnsureMutationAllowed(
                ownerAgentOptions.Value, http.User.FindFirstValue(ClaimTypes.NameIdentifier), userId, "change the admin role");

            var user = await db.AdminUsers.FindAsync([userId], ct);
            if (user == null) return new ApiErrorResult(404, "USER_NOT_FOUND", "User not found.");
            if (!string.Equals(user.Role, roleId, StringComparison.OrdinalIgnoreCase))
                return new ApiErrorResult(400, "USER_NOT_IN_ROLE", "The user is not in this role.");
            user.Role = "unassigned";

            // Admin policies consume AdminPermissionGrant rows, not the legacy
            // AdminUser.Role metadata. Removing a role must revoke those rows
            // or the account would retain effective access after the UI says it
            // was removed from the role.
            var grants = await db.AdminPermissionGrants
                .Where(grant => grant.AdminUserId == userId)
                .ToListAsync(ct);
            db.AdminPermissionGrants.RemoveRange(grants);

            var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            var removedAt = DateTimeOffset.UtcNow;
            var activeSessions = await db.RefreshTokenRecords
                .Where(token => token.ApplicationUserAccountId == userId && token.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var session in activeSessions)
            {
                session.RevokedAt = removedAt;
            }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = removedAt,
                ActorId = actorId,
                ActorAuthAccountId = actorId,
                ActorName = actorName,
                Action = "RemoveAdminRole",
                ResourceType = "AdminRole",
                ResourceId = userId,
                Details = $"role={roleId};revokedPermissions={string.Join(",", grants.Select(grant => grant.Permission))};revokedSessions={activeSessions.Count}"
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new
            {
                removed = true,
                userId,
                roleId,
                revokedPermissions = grants.Select(grant => grant.Permission).ToArray(),
                revokedSessions = activeSessions.Count
            });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/roles/permissions", (LearnerDbContext db, CancellationToken ct) =>
        {
            var permissions = AdminPermissions.All.Select(p => new
            {
                key = p,
                category = p.Contains(':') ? p.Split(':')[0] : "general",
                name = p.Replace(':', ' ').Replace('_', ' ')
            }).ToArray();
            return Results.Ok(new { permissions });
        }).WithAdminRead("AdminSystemAdmin");

        // Strategy Guide Management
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

        // ── Speaking mock sets (Wave 3 of docs/SPEAKING-MODULE-PLAN.md) ──
        // Curatorial pairing of two speaking role-plays. Permissions reuse
        // the existing AdminContent* grants — mock sets are a thin
        // composition over content the AdminContent permission already
        // governs.
        admin.MapGet("/speaking/mock-sets", async (AdminService service, CancellationToken ct,
            string? status, string? professionId)
            => Results.Ok(await service.ListSpeakingMockSetsAsync(status, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/speaking/mock-sets/{mockSetId}", async (string mockSetId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSpeakingMockSetAsync(mockSetId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/speaking/mock-sets", async (HttpContext http, AdminSpeakingMockSetCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSpeakingMockSetAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/speaking/mock-sets/{mockSetId}", async (string mockSetId, HttpContext http, AdminSpeakingMockSetUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/publish", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/archive", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/force-delete", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Speaking calibration (Wave 4 of docs/SPEAKING-MODULE-PLAN.md) ──
        // Admin curates gold-marked recordings; tutors then submit their
        // own rubric for the same recording. Drift report aggregates the
        // per-tutor mean absolute error so admins can spot outliers.
        admin.MapGet("/speaking/calibration/samples", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.ListSpeakingCalibrationSamplesAsync(status, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/speaking/calibration/samples/{sampleId}", async (string sampleId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSpeakingCalibrationSampleAsync(sampleId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/speaking/calibration/samples", async (HttpContext http, AdminSpeakingCalibrationSampleCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/speaking/calibration/samples/{sampleId}", async (string sampleId, HttpContext http, AdminSpeakingCalibrationSampleUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/speaking/calibration/samples/{sampleId}/publish", async (string sampleId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/calibration/samples/{sampleId}/archive", async (string sampleId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapGet("/speaking/calibration/drift", async (AdminService service, CancellationToken ct, int? minSubmissions)
            => Results.Ok(await service.GetSpeakingCalibrationDriftAsync(minSubmissions ?? 1, ct)))
            .WithAdminRead("AdminContentRead");

        return app;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

    private static bool SponsorPortalEnabled(IOptionsMonitor<FeatureFlagOptions> features)
        => features.CurrentValue.SponsorPortalEnabled;

    private static IResult SponsorPortalDisabled()
        => new ApiErrorResult(404, "SPONSOR_PORTAL_DISABLED", "Sponsor and enterprise management are held for a later launch gate.");

    private static IResult InvalidPermissions(string[] invalid)
        => Results.BadRequest(new { code = "INVALID_PERMISSIONS", message = "One or more permissions are not recognised.", invalid });

    private static string NormalizeRealtimeAsrProvider(string provider)
        => provider.Trim().ToLowerInvariant() switch
        {
            "mock" => "mock",
            "elevenlabs" or "elevenlabs-stt" or "elevenlabs-scribe" => "elevenlabs-stt",
            _ => throw ApiException.Validation("REALTIME_PROVIDER_UNSUPPORTED", "Realtime STT provider must be mock or elevenlabs-stt."),
        };

    private static string NormalizeRealtimeTopology(string topology)
        => topology.Trim().ToLowerInvariant() switch
        {
            "unconfigured" => "unconfigured",
            "single-instance" => "single-instance",
            "single-region-sticky" => "single-region-sticky",
            "distributed" => "distributed",
            _ => throw ApiException.Validation("REALTIME_TOPOLOGY", "Realtime STT provider topology must be unconfigured, single-instance, single-region-sticky, or distributed."),
        };

    private static string NormalizeElevenLabsOutputFormat(string outputFormat)
        => outputFormat.Trim().StartsWith("mp3_", StringComparison.OrdinalIgnoreCase)
            ? outputFormat.Trim()
            : "mp3_44100_128";

    private static void ValidateConversationSettingsRequest(AdminConversationSettingsRequest request)
    {
        if (request.RealtimeAsrProvider is not null)
        {
            _ = NormalizeRealtimeAsrProvider(request.RealtimeAsrProvider);
        }

        if (request.RealtimeSttProviderConnectTimeoutSeconds is < 1 or > 60)
        {
            throw ApiException.Validation("REALTIME_PROVIDER_CONNECT_TIMEOUT", "Realtime STT provider connect timeout must be between 1 and 60 seconds.");
        }

        if (request.RealtimeSttMaxChunkBytes is < 1024 or > OetLearner.Api.Services.Conversation.ConversationRealtimeTransportLimits.MaxBinaryChunkBytes)
        {
            throw ApiException.Validation("REALTIME_CHUNK_LIMIT", $"Realtime STT chunk size must be between 1024 and {OetLearner.Api.Services.Conversation.ConversationRealtimeTransportLimits.MaxBinaryChunkBytes} bytes.");
        }

        if (request.RealtimeSttPartialMinIntervalMs is < 100 or > 5000)
        {
            throw ApiException.Validation("REALTIME_PARTIAL_INTERVAL", "Realtime STT partial interval must be between 100 and 5000 ms.");
        }

        if (request.RealtimeSttTurnIdleTimeoutSeconds is < 2 or > 120)
        {
            throw ApiException.Validation("REALTIME_IDLE_TIMEOUT", "Realtime STT idle timeout must be between 2 and 120 seconds.");
        }

        if (request.RealtimeSttMaxConcurrentStreamsPerUser is not null && request.RealtimeSttMaxConcurrentStreamsPerUser != 1)
        {
            throw ApiException.Validation("REALTIME_CONCURRENCY", "Realtime STT currently supports exactly one active stream per user.");
        }

        if (request.RealtimeSttMaxAudioSecondsPerSession is < 5 or > 1800)
        {
            throw ApiException.Validation("REALTIME_SESSION_SECONDS", "Realtime STT audio seconds per session must be between 5 and 1800.");
        }

        if (request.RealtimeSttDailyAudioSecondsPerUser is < 60 or > 86400)
        {
            throw ApiException.Validation("REALTIME_DAILY_SECONDS", "Realtime STT daily audio seconds per user must be between 60 and 86400.");
        }

        if (request.RealtimeSttMonthlyBudgetCapUsd is < 1 or > 10000)
        {
            throw ApiException.Validation("REALTIME_BUDGET_CAP", "Realtime STT monthly budget cap must be between 1 and 10000 USD.");
        }

        if (request.RealtimeSttEstimatedCostUsdPerMinute is < 0.0001m or > 10m)
        {
            throw ApiException.Validation("REALTIME_COST_PER_MINUTE", "Realtime STT estimated cost per minute must be between 0.0001 and 10 USD.");
        }

        if (request.RealtimeSttProviderSessionTopology is not null)
        {
            _ = NormalizeRealtimeTopology(request.RealtimeSttProviderSessionTopology);
        }

        if (request.RealtimeSttRegionId is { Length: > 96 } || request.RealtimeSttRegionId is not null && string.IsNullOrWhiteSpace(request.RealtimeSttRegionId))
        {
            throw ApiException.Validation("REALTIME_REGION", "Realtime STT region id must be non-empty and at most 96 characters.");
        }

        if (request.RealtimeSttConsentVersion is { Length: > 96 } || request.RealtimeSttConsentVersion is not null && string.IsNullOrWhiteSpace(request.RealtimeSttConsentVersion))
        {
            throw ApiException.Validation("REALTIME_CONSENT_VERSION", "Realtime STT consent version must be non-empty and at most 96 characters.");
        }

        if (request.RealtimeSttRollbackMode is not null)
        {
            var rollbackMode = request.RealtimeSttRollbackMode.Trim();
            var allowed = new[] { "disable-conversation-audio", "disable-realtime-stt", "fallback-only" };
            if (!allowed.Contains(rollbackMode, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Validation("REALTIME_ROLLBACK_MODE", "Realtime STT rollback mode must be disable-conversation-audio, disable-realtime-stt, or fallback-only.");
            }
        }

        if (request.RealtimeSttAllowedMimeTypes is { Length: 0 })
        {
            throw ApiException.Validation("REALTIME_MIME_TYPES", "Realtime STT allowed MIME types cannot be empty.");
        }

        if (request.RealtimeSttAllowedMimeTypes is not null)
        {
            foreach (var mime in request.RealtimeSttAllowedMimeTypes)
            {
                if (string.IsNullOrWhiteSpace(mime) || mime.Length > 96 || !mime.Contains('/', StringComparison.Ordinal))
                {
                    throw ApiException.Validation("REALTIME_MIME_TYPES", "Realtime STT MIME types must be non-empty media types such as audio/pcm.");
                }
            }
        }
    }

    private static void ValidateRealtimeLaunchReadiness(AdminLaunchReadinessSettingsResponse readiness)
    {
        if (!IsLaunchApproved(readiness.RealtimeLegalApprovalStatus)
            || !IsLaunchApproved(readiness.RealtimePrivacyApprovalStatus)
            || !IsLaunchApproved(readiness.RealtimeProtectedSmokeStatus)
            || !readiness.RealtimeSpendCapApproved
            || !readiness.RealtimeTopologyApproved
            || string.IsNullOrWhiteSpace(readiness.RealtimeEvidenceUrl))
        {
            throw ApiException.Validation(
                "REALTIME_LAUNCH_READINESS_REQUIRED",
                "Realtime STT real-provider authorization requires approved legal, privacy, protected-smoke, spend-cap, topology, and evidence URL launch-readiness gates.");
        }
    }

    private static bool RealtimeCriticalSettingsChanged(AdminConversationSettingsRequest request)
        => request.RealtimeAsrProvider is not null
           || request.RealtimeSttMonthlyBudgetCapUsd.HasValue
           || request.RealtimeSttEstimatedCostUsdPerMinute.HasValue
           || request.RealtimeSttDailyAudioSecondsPerUser.HasValue
           || request.RealtimeSttMaxAudioSecondsPerSession.HasValue
           || request.MaxTurnDurationSeconds.HasValue
           || request.RealtimeSttProviderSessionTopology is not null
           || request.RealtimeSttRegionId is not null
           || request.RealtimeSttAssumeLearnersAdult.HasValue
           || request.RealtimeSttAllowManagedLearnerRealProvider.HasValue
           || request.RealtimeSttConsentVersion is not null
           || request.RealtimeSttAllowedMimeTypes is not null
           || request.ElevenLabsSttBaseUrl is not null
           || request.ElevenLabsSttModel is not null
           || request.ElevenLabsSttLanguage is not null
           || request.ElevenLabsSttAudioFormat is not null
           || request.ElevenLabsSttCommitStrategy is not null
           || request.ElevenLabsSttKeytermsCsv is not null
           || request.ElevenLabsSttEnableProviderLogging.HasValue
           || request.ElevenLabsSttTokenTtlSeconds.HasValue
           || request.ElevenLabsSttApiKey is not null;

    private static bool IsLaunchApproved(string? value)
        => string.Equals(value?.Trim(), "approved", StringComparison.OrdinalIgnoreCase)
           || string.Equals(value?.Trim(), "complete", StringComparison.OrdinalIgnoreCase);

    private static bool IsApprovedRealtimeTopology(string? value)
        => value is "single-instance" or "single-region-sticky" or "distributed";
}

public record AdminCommunityPinRequest(bool IsPinned);
public record AdminCommunityLockRequest(bool IsLocked);
public record AdminRoleCreateRequest(string Name, string Description, string[] Permissions);
public record AdminRoleUpdateRequest(string Name, string Description, string[] Permissions);
