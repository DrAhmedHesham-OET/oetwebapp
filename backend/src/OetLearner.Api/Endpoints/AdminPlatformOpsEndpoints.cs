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
/// Admin platform operations: AI evaluation config, feature flags, audit logs, review ops, quality analytics, webhooks, escalations, SLA health, learner and tutor analytics, notification templates and community moderation.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminPlatformOpsEndpoints
{
    internal static RouteGroupBuilder MapAdminPlatformOps(this RouteGroupBuilder admin)
    {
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

        // ── AE3: SLA Health Check ───────────────────────

        admin.MapGet("/sla-health", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.CheckSlaHealthAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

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

        // ── Notification Template Admin CRUD ────────────────

        admin.MapGet("/notification-templates", async (AdminService service, CancellationToken ct,
            string? channel, string? category, int? page, int? pageSize)
            => Results.Ok(await service.GetNotificationTemplatesAsync(channel, category, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/notification-templates", async (HttpContext http, AdminNotificationTemplateCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateNotificationTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPut("/notification-templates/{templateId}", async (string templateId, HttpContext http, AdminNotificationTemplateUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateNotificationTemplateAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPatch("/notification-templates/{templateId}/status", async (string templateId, HttpContext http, AdminNotificationTemplateStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetNotificationTemplateStatusAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Sends the template to the acting admin's own inbox (the UI posts no body).
        admin.MapPost("/notification-templates/{templateId}/test-send", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SendNotificationTemplateTestAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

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

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
