using System.Security.Claims;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin control of the Reading "Source Evidence &amp; Reasoning" store (owner brief 21 Oct 2026):
///
///   GET  /v1/admin/reading/reasoning/coverage     — questions with valid reasoning / held for review / not yet generated, per paper, plus the held drafts
///   POST /v1/admin/reading/reasoning/regenerate   — supersede the current rows of a paper or a question; the ai-worker generates them again
///   PUT  /v1/admin/reading/reasoning/questions/{id} — an administrator writes or corrects the text (same checks unless overridden)
///   PUT  /v1/admin/reading/reasoning/papers/{paperId}/source/{part} — stores the text of page images the platform could not read, after the text it read (never replaces it)
///   POST /v1/admin/reading/reasoning/papers/{paperId}/source/{part}/ocr — reads named pages of that PDF with the platform OCR (Mistral, one usage record per call) and returns them; stores nothing
///
///   GET  /v1/admin/reading/remark/status          — answers still marked wrong that equal an authored accepted answer, and the re-marks already done
///   POST /v1/admin/reading/remark/run             — re-marks the outstanding attempts now (the same controlled run the ai-worker does once after each start)
///
/// All routes require <c>AdminContentWrite</c> (the report carries answer keys). Nothing here runs on a schedule or in CI and
/// no route calls a model: generation happens only in the ai-worker's <see cref="ReadingReasoningWorker"/>.
/// </summary>
public static class ReadingReasoningAdminEndpoints
{
    public sealed record RegenerateBody(string? PaperId, string? QuestionId);

    public sealed record SupplementBody(string? Text, string? Method);

    public sealed record OcrPagesBody(int[]? Pages);

    public sealed record EditBody(
        string SourceReference,
        string SourceEvidence,
        string Meaning,
        string WhyCorrect,
        string? WhyNotOthers,
        bool? OverrideChecks);

    public static IEndpointRouteBuilder MapReadingReasoningAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/reading/reasoning")
            .RequireAuthorization("AdminContentWrite")
            .RequireRateLimiting("PerUserWrite");

        group.MapGet("/coverage", async (
            string? paperId,
            bool? flaggedOnly,
            IReadingReasoningService service,
            CancellationToken ct) =>
            Results.Ok(await service.BuildCoverageAsync(paperId, flaggedOnly ?? false, ct)));

        group.MapPost("/regenerate", async (
            RegenerateBody body,
            IReadingReasoningService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.PaperId) && string.IsNullOrWhiteSpace(body.QuestionId))
            {
                return Results.BadRequest(new
                {
                    code = "target_required",
                    message = "Send a paperId or a questionId.",
                });
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            var superseded = await service.InvalidateAsync(body.PaperId, body.QuestionId, adminId, ct);
            return Results.Ok(new { superseded, note = "The ai-worker generates these again on its next pass." });
        });

        group.MapPut("/questions/{questionId}", async (
            string questionId,
            EditBody body,
            IReadingReasoningService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            var result = await service.SaveReviewedAsync(
                questionId,
                new ReadingReasoningEdit(
                    body.SourceReference ?? string.Empty,
                    body.SourceEvidence ?? string.Empty,
                    body.Meaning ?? string.Empty,
                    body.WhyCorrect ?? string.Empty,
                    body.WhyNotOthers,
                    body.OverrideChecks ?? false),
                adminId,
                ct);
            return result.Saved
                ? Results.Ok(new { saved = true })
                : Results.BadRequest(new { code = result.Reason ?? "not_saved", message = result.Detail });
        });

        group.MapPut("/papers/{paperId}/source/{partCode}", async (
            string paperId,
            string partCode,
            SupplementBody body,
            IReadingReasoningService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            var result = await service.SaveSourceSupplementAsync(
                paperId, partCode, body.Text ?? string.Empty, body.Method ?? string.Empty, adminId, ct);
            return result.Saved
                ? Results.Ok(new { saved = true, result.CharactersBefore, result.CharactersAfter })
                : Results.BadRequest(new { code = result.Reason ?? "not_saved", message = result.Detail });
        });

        group.MapPost("/papers/{paperId}/source/{partCode}/ocr", async (
            string paperId,
            string partCode,
            OcrPagesBody body,
            IReadingReasoningService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            var result = await service.ReadPagesWithOcrAsync(paperId, partCode, body.Pages ?? [], adminId, ct);
            return result.Ok
                ? Results.Ok(new { model = result.Model, documentPages = result.DocumentPages, pages = result.Pages })
                : Results.BadRequest(new { code = result.Reason ?? "not_read", message = result.Detail });
        });

        var remark = app.MapGroup("/v1/admin/reading/remark");

        remark.MapGet("/status", async (LearnerDbContext db, CancellationToken ct) =>
                Results.Ok(await ReadingAuthoredVariantRemark.BuildStatusAsync(db, ct)))
            .RequireAuthorization("AdminAssessmentGovernanceRead");

        remark.MapPost("/run", async (
                LearnerDbContext db,
                IReadingGradingService grader,
                ILoggerFactory loggers,
                HttpContext http,
                CancellationToken ct) =>
            {
                var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
                var report = await ReadingAuthoredVariantRemark.RunAsync(
                    db, grader, adminId, loggers.CreateLogger("ReadingAuthoredVariantRemark"), ct);
                return Results.Ok(new { report, status = await ReadingAuthoredVariantRemark.BuildStatusAsync(db, ct) });
            })
            .RequireAuthorization("AdminAssessmentGovernanceExecute")
            .RequireRateLimiting("PerUserWrite");

        return app;
    }
}
