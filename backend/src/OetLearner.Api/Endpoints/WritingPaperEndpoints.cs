using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Contracts;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Paper-Based Writing Assessment (docs/WRITING-PAPER-BASED.md section 4). Learner routes need the Learner policy; the
/// phone-handoff routes are anonymous and authorised ONLY by the attempt-bound HMAC token; admin routes use the
/// <c>AdminAiConfig</c> policy like the other AI/Writing configuration pages.
/// </summary>
public static class WritingPaperEndpoints
{
    // One upload carries one file of at most the admin total (25 MB default, 100 MB ceiling) plus form overhead.
    private const long MaxRequestBytes = 110L * 1024 * 1024;

    public static IEndpointRouteBuilder MapWritingPaperEndpoints(this IEndpointRouteBuilder app)
    {
        MapLearner(app);
        MapHandoff(app);
        MapAdmin(app);
        MapWordReview(app);
        return app;
    }

    private static string UserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    private static string AdminId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

    // Learner

    private static void MapLearner(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/writing/paper")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/availability", async (HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.GetAvailabilityAsync(UserId(http), ct)))
            .WithName("GetWritingPaperAvailability");

        group.MapPost("/attempts", async (WritingPaperStartRequest body, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.StartAsync(UserId(http), body.ScenarioId, ct)))
            .WithName("StartWritingPaperAttempt");

        group.MapGet("/attempts", async (bool? active, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var items = await service.ListActiveAsync(UserId(http), ct);
            return Results.Ok(new { items });
        }).WithName("ListWritingPaperAttempts");

        group.MapGet("/attempts/{id:guid}", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(UserId(http), id, ct)))
            .WithName("GetWritingPaperAttempt");

        group.MapPost("/attempts/{id:guid}/finish-writing", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.FinishWritingAsync(UserId(http), id, ct)))
            .WithName("FinishWritingPaperWriting");

        group.MapPost("/attempts/{id:guid}/pages", async (Guid id, HttpRequest req, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var upload = await ReadUploadAsync(req, ct);
            var source = req.HasFormContentType && string.Equals((await req.ReadFormAsync(ct))["source"].ToString(), "phone", StringComparison.OrdinalIgnoreCase)
                ? "phone" : "web";
            return Results.Ok(await service.AddPageAsync(UserId(http), id, source, upload, ct));
        })
            .RequireRateLimiting("writing-paper-upload")
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxRequestBytes })
            .DisableAntiforgery()
            .WithName("UploadWritingPaperPage");

        group.MapDelete("/attempts/{id:guid}/pages/{pageId:guid}", async (Guid id, Guid pageId, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            await service.RemovePageAsync(UserId(http), id, pageId, ct);
            return Results.NoContent();
        }).WithName("DeleteWritingPaperPage");

        group.MapPut("/attempts/{id:guid}/pages/order", async (Guid id, WritingPaperPageOrderRequest body, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.ReorderPagesAsync(UserId(http), id, body.PageIds ?? [], ct)))
            .WithName("ReorderWritingPaperPages");

        group.MapPost("/attempts/{id:guid}/submit", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.SubmitAsync(UserId(http), id, ct)))
            .WithName("SubmitWritingPaperAttempt");

        group.MapPost("/attempts/{id:guid}/abandon", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            await service.AbandonAsync(UserId(http), id, ct);
            return Results.NoContent();
        }).WithName("AbandonWritingPaperAttempt");

        group.MapGet("/attempts/{id:guid}/pages/{pageId:guid}/content", async (Guid id, Guid pageId, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var (content, contentType) = await service.OpenPageAsync(UserId(http), id, pageId, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Stream(content, contentType);
        }).WithName("GetWritingPaperPageContent");

        group.MapGet("/attempts/{id:guid}/transcript", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var transcript = await service.GetTranscriptAsync(UserId(http), id, ct);
            return transcript is null ? Results.NotFound() : Results.Ok(transcript);
        }).WithName("GetWritingPaperTranscript");

        group.MapPost("/attempts/{id:guid}/report-transcription-error", async (Guid id, WritingPaperTranscriptionErrorRequest body, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            await service.ReportTranscriptionErrorAsync(UserId(http), id, body, ct);
            return Results.NoContent();
        }).WithName("ReportWritingPaperTranscriptionError");

        group.MapPost("/attempts/{id:guid}/handoff", async (Guid id, HttpContext http, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.CreateHandoffAsync(UserId(http), id, ct)))
            .WithName("CreateWritingPaperHandoff");

        group.MapGet("/by-submission/{submissionId:guid}", async (Guid submissionId, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var attempt = await service.GetBySubmissionAsync(UserId(http), submissionId, ct);
            return attempt is null ? Results.NotFound() : Results.Ok(attempt);
        }).WithName("GetWritingPaperAttemptBySubmission");
    }

    // Phone handoff (anonymous; the token IS the authorisation)

    private static void MapHandoff(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/writing/paper/handoff")
            .AllowAnonymous();

        group.MapGet("/state", async (string? token, IWritingPaperService service, CancellationToken ct)
            => Results.Ok(await service.GetHandoffStateAsync(token ?? string.Empty, ct)))
            .RequireRateLimiting("writing-paper-handoff-read")
            .WithName("GetWritingPaperHandoffState");

        group.MapPost("/pages", async (HttpRequest req, IWritingPaperService service, CancellationToken ct) =>
        {
            if (!req.HasFormContentType)
            {
                throw ApiException.Validation("writing_paper_multipart_required", "multipart/form-data required");
            }
            var form = await req.ReadFormAsync(ct);
            var upload = await ReadUploadAsync(req, ct);
            return Results.Ok(await service.AddHandoffPageAsync(form["token"].ToString(), upload, ct));
        })
            .RequireRateLimiting("writing-paper-upload")
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxRequestBytes })
            .DisableAntiforgery()
            .WithName("UploadWritingPaperHandoffPage");

        group.MapDelete("/pages/{pageId:guid}", async (Guid pageId, string? token, IWritingPaperService service, CancellationToken ct) =>
        {
            await service.RemoveHandoffPageAsync(token ?? string.Empty, pageId, ct);
            return Results.NoContent();
        }).RequireRateLimiting("writing-paper-upload").WithName("DeleteWritingPaperHandoffPage");

        group.MapGet("/pages/{pageId:guid}/content", async (Guid pageId, string? token, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var (content, contentType) = await service.OpenHandoffPageAsync(token ?? string.Empty, pageId, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Stream(content, contentType);
        }).RequireRateLimiting("writing-paper-handoff-read").WithName("GetWritingPaperHandoffPageContent");
    }

    // Admin

    private static void MapAdmin(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/writing/paper")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("/settings", async (IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.GetSettingsAsync(ct)));

        group.MapPut("/settings", async (WritingPaperSettingsUpdateRequest body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.UpdateSettingsAsync(body, AdminId(http), ct)));

        group.MapGet("/rules", async (IWritingPaperSettingsService settings, CancellationToken ct) =>
        {
            var rules = await settings.ListRulesAsync(ct);
            return Results.Ok(new { items = rules.Select(ToRuleResponse).ToList() });
        });

        group.MapPut("/rules", async (WritingPaperAccessRuleUpsertRequest body, HttpContext http, IWritingPaperSettingsService settings, CancellationToken ct)
            => Results.Ok(ToRuleResponse(await settings.UpsertRuleAsync(body, AdminId(http), ct))));

        group.MapDelete("/rules/{id:guid}", async (Guid id, HttpContext http, IWritingPaperSettingsService settings, CancellationToken ct)
            => await settings.DeleteRuleAsync(id, AdminId(http), ct) ? Results.NoContent() : Results.NotFound());

        group.MapGet("/overview", async (string? window, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.GetOverviewAsync(window ?? "7d", ct)));

        // OCR monitoring (Today / 7 days / 30 days / All time): reads, providers, success and failure, retries, fallbacks,
        // latency, cost and whether the second read earns its cost. Read-only; it never touches the confidence gate.
        group.MapGet("/ocr-monitor", async (string? window, OetLearner.Api.Services.AiReporting.IAiMonitoringService monitoring, CancellationToken ct) =>
        {
            var (start, end, label) = OetLearner.Api.Services.AiReporting.MonitoringWindows.Resolve(window, DateTimeOffset.UtcNow);
            return Results.Ok(await monitoring.BuildOcrAsync(label, start, end, 400, ct));
        });

        group.MapGet("/attempts", async (string? status, string? search, int? page, int? pageSize, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.ListAttemptsAsync(status, search, page ?? 1, pageSize ?? 25, ct)));

        group.MapGet("/attempts/{id:guid}", async (Guid id, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.GetDetailAsync(id, ct)));

        group.MapGet("/attempts/{id:guid}/pages/{pageId:guid}/content", async (Guid id, Guid pageId, HttpContext http, IWritingPaperService service, CancellationToken ct) =>
        {
            var (content, contentType) = await service.OpenPageAsync(null, id, pageId, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Stream(content, contentType);
        });

        group.MapPost("/attempts/{id:guid}/approve", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.ApproveAsync(id, AdminId(http), body?.Reason, ct)));

        group.MapPost("/attempts/{id:guid}/correct", async (Guid id, WritingPaperAdminCorrectRequest body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.CorrectAsync(id, AdminId(http), body.TranscriptText, body.Reason, ct)));

        // After the fact only: nothing waits for this (owner directive 2026-10-22). Replaces the letter's result with a new assessment of the corrected text.
        group.MapPost("/attempts/{id:guid}/correct-and-regrade", async (Guid id, WritingPaperAdminCorrectRequest body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.CorrectAndRegradeAsync(id, AdminId(http), body.TranscriptText, body.Reason, ct)));

        // After the fact only: the sweep reads the pages again with the current second read, then replaces the result. Nobody checks the transcript.
        group.MapPost("/attempts/{id:guid}/reread-and-regrade", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.RequestRereadAsync(id, AdminId(http), body?.Reason ?? string.Empty, ct)));

        group.MapPost("/attempts/{id:guid}/request-reupload", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.RequestReuploadAsync(id, AdminId(http), body?.Reason, ct)));

        group.MapPost("/attempts/{id:guid}/hold", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.HoldAsync(id, AdminId(http), body?.Reason, ct)));

        group.MapPost("/attempts/{id:guid}/release", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.ReleaseAsync(id, AdminId(http), body?.Reason, ct)));

        group.MapPost("/attempts/{id:guid}/requeue", async (Guid id, WritingPaperAdminRequeueRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.RequeueAsync(id, AdminId(http), body?.Reason, body?.KeepPagesAlreadyRead ?? false, ct)));

        // Stalled or failed assessment (15 Dec 2026 incident): continue the SAME letter (no re-upload, no new charge beyond the reservation
        // the learner's own balance already covers) or close the attempt with an audited reason. Both refuse a letter that is running or graded.
        group.MapPost("/attempts/{id:guid}/retry-grading", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.RetryGradingAsync(id, AdminId(http), body?.Reason, ct)));

        group.MapPost("/attempts/{id:guid}/close", async (Guid id, WritingPaperAdminActionRequest? body, HttpContext http, IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.CloseAsync(id, AdminId(http), body?.Reason ?? string.Empty, ct)));

        // On-demand golden-case check of the confidence gate: runs on the server on an admin click, calls no provider,
        // writes nothing and never runs on a schedule or in CI.
        group.MapPost("/self-check", (IWritingPaperAdminService admin) => Results.Ok(admin.RunSelfCheck()));

        group.MapGet("/booklet-audit", async (IWritingPaperAdminService admin, CancellationToken ct)
            => Results.Ok(await admin.BookletAuditAsync(ct)));
    }

    // Admin: the owner's word-level review (owner directive 13 Nov 2026)

    /// <summary>
    /// One to a few unclear handwriting words at a time, for the owner only (Super Admin). Every route requires a system administrator; no
    /// other staff are substituted. Nothing here is reachable by a candidate, and no route returns the letter, the candidate or an image
    /// (the page crops the stored photograph served by the paper admin route).
    /// </summary>
    private static void MapWordReview(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/writing/paper/word-review")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/summary", async (IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.GetSummaryAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        group.MapGet("/tasks", async (string? status, int? page, int? pageSize, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(status, page ?? 1, pageSize ?? 25, ct)))
            .WithAdminRead("AdminSystemAdmin");

        group.MapGet("/tasks/{attemptId:guid}", async (Guid attemptId, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(attemptId, ct)))
            .WithAdminRead("AdminSystemAdmin");

        group.MapPost("/tasks/{attemptId:guid}/items/{itemId}/decision", async (Guid attemptId, string itemId, WordReviewDecisionRequest body,
                HttpContext http, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.DecideAsync(attemptId, itemId, body, AdminId(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPost("/tasks/{attemptId:guid}/items/{itemId}/reopen", async (Guid attemptId, string itemId, WordReviewReopenRequest? body,
                HttpContext http, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.ReopenAsync(attemptId, itemId, body?.Reason, AdminId(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapGet("/memory", async (string? status, int? page, int? pageSize, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.ListMemoryAsync(status, page ?? 1, pageSize ?? 25, ct)))
            .WithAdminRead("AdminSystemAdmin");

        group.MapPost("/memory/{id:guid}/disable", async (Guid id, WordReviewMemoryDisableRequest? body,
                HttpContext http, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.DisableMemoryAsync(id, body?.Reason, AdminId(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapGet("/metrics", async (string? window, IWritingPaperWordReviewService service, CancellationToken ct)
            => Results.Ok(await service.GetMetricsAsync(window, ct)))
            .WithAdminRead("AdminSystemAdmin");
    }

    private static WritingPaperAccessRuleResponse ToRuleResponse(OetLearner.Api.Domain.WritingPaperAccessRule r)
        => new(r.Id, r.Scope, r.Key, r.Enabled, r.Note, r.UpdatedAt, r.UpdatedBy);

    // Upload parsing

    /// <summary>Reads the single <c>file</c> part into memory (bounded) with its optional client-side quality hints.</summary>
    private static async Task<WritingPaperUpload> ReadUploadAsync(HttpRequest req, CancellationToken ct)
    {
        if (!req.HasFormContentType)
        {
            throw ApiException.Validation("writing_paper_multipart_required", "multipart/form-data required");
        }
        var form = await req.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        if (file is null || file.Length == 0)
        {
            throw ApiException.Validation("writing_paper_file_required", "A file is required.");
        }
        if (file.Length > MaxRequestBytes)
        {
            throw ApiException.Validation("writing_paper_file_too_large", "That file is too large.");
        }

        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)Math.Min(file.Length, int.MaxValue)))
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        int? width = int.TryParse(form["width"].ToString(), out var w) && w is > 0 and < 20000 ? w : null;
        int? height = int.TryParse(form["height"].ToString(), out var h) && h is > 0 and < 20000 ? h : null;
        Guid? replace = Guid.TryParse(form["replacePageId"].ToString(), out var r) ? r : null;
        var clientQuality = form["clientQuality"].ToString();
        return new WritingPaperUpload(
            bytes,
            Path.GetFileName(file.FileName ?? "page"),
            string.IsNullOrWhiteSpace(clientQuality) ? null : clientQuality,
            width,
            height,
            replace);
    }
}

/// <summary>Requeue body. <c>KeepPagesAlreadyRead</c> defaults to false: every page is read again, exactly as before.</summary>
public sealed record WritingPaperAdminRequeueRequest(string? Reason, bool KeepPagesAlreadyRead = false);
