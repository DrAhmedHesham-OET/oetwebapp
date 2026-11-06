using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin endpoints for the pre-generated, reusable Writing Model Answer per
/// task ("generate once, save permanently, reuse" — see
/// <see cref="WritingTaskModelAnswerService"/>). Never called from the
/// candidate submit path.
/// </summary>
public static class WritingTaskModelAnswerAdminEndpoints
{
    public static IEndpointRouteBuilder MapWritingTaskModelAnswerAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app
            .MapGroup("/v1/admin/writing")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser")
            .WithTags("WritingTaskModelAnswerAdmin");

        group.MapGet("/model-answers", ListModelAnswers).WithAdminRead("AdminContentRead");
        group.MapGet("/tasks/{id:guid}/model-answer", GetModelAnswer).WithAdminRead("AdminContentRead");
        group.MapPost("/tasks/{id:guid}/model-answer/generate", GenerateModelAnswer).WithAdminWrite("AdminContentWrite");
        // Hybrid generation route: certifies an offline-drafted letter through
        // the SAME grounding/word-count/rule gate as /generate. Never marks
        // Ready on say-so alone — see WritingTaskModelAnswerService.ImportAsync.
        group.MapPost("/tasks/{id:guid}/model-answer/import", ImportModelAnswer).WithAdminWrite("AdminContentWrite");
        group.MapPost("/tasks/{id:guid}/model-answer/approve", ApproveModelAnswer).WithAdminWrite("AdminContentPublish");
        group.MapPost("/tasks/{id:guid}/model-answer/reject", RejectModelAnswer).WithAdminWrite("AdminContentWrite");
        // Preparation-time backfill: generate the ONE reusable Model Answer
        // for published tasks that lack a fresh approved one. Resumable
        // (re-run with a limit to continue), idempotent (Ready+fresh answers
        // are skipped), strictly sequential and bounded per call so provider
        // rate limits are never burst. Never called from candidate submit.
        group.MapPost("/model-answers/generate-missing", GenerateMissingModelAnswers).WithAdminWrite("AdminContentWrite");

        // Option C background generation: enqueue jobs and return
        // immediately — the worker grinds through long-running max-thinking
        // calls with no HTTP/proxy timeout pressure. Idempotent, resumable,
        // restart-safe (stuck-job recovery), bounded retries, and skips
        // fresh-ready answers with zero provider calls on redelivery.
        group.MapPost("/model-answers/enqueue-missing", EnqueueMissingModelAnswers).WithAdminWrite("AdminContentWrite");

        // Addendum Rev8 (11 Sep 2026) §14: run the FULL Model Answer gate
        // (word count, grounding, every Model-Answer-mode rule, optional
        // semantic validator) on a draft WITHOUT storing it — the
        // "deterministic lint -> repair only the failed rules" loop.
        group.MapPost("/tasks/{id:guid}/model-answer/validate", ValidateModelAnswer).WithAdminWrite("AdminContentWrite");

        // Addendum Rev8 §9.5: revalidate saved candidate-facing answers with
        // the CURRENT validator ("do not trust old VERIFIED flags"). Paged;
        // apply=true stamps passing rows and holds/hides failing ones.
        group.MapPost("/model-answers/revalidate", RevalidateModelAnswers).WithAdminWrite("AdminContentWrite");

        // On-demand evidence for the clinical-abbreviation rules (owner directive 9 Oct 2026): runs golden cases
        // through the REAL deployed validator on the server. No database, no AI call, never in CI.
        // It also carries the cross-profession grading parity rows (owner brief 5 Nov 2026): it builds the real grading prompt per profession.
        group.MapPost("/validator-self-check", (WritingRuleEngine engine, IAiGatewayService gateway, TimeProvider clock) =>
            Results.Ok(WritingValidatorSelfCheck.Run(engine, clock.GetUtcNow(), gateway.BuildGroundedPrompt))).WithAdminRead("AdminContentRead");

        // Owner P0 handover 6 Nov 2026: the separately recorded, source-grounded editorial sign-off and the per-task register.
        group.MapGet("/model-answers/register", async (IWritingModelAnswerSignOffService service, CancellationToken ct) =>
            Results.Ok(await service.RegisterAsync(ct))).WithAdminRead("AdminContentRead");
        group.MapGet("/tasks/{id:guid}/model-answer/editorial", async (Guid id, IWritingModelAnswerSignOffService service, CancellationToken ct) =>
        {
            var view = await service.GetEditorialAsync(id, ct);
            return view is null
                ? new ApiErrorResult(404, "writing_model_answer_not_found", "No model answer has been generated for this task yet.")
                : Results.Ok(view);
        }).WithAdminRead("AdminContentRead");
        group.MapPost("/tasks/{id:guid}/model-answer/editorial-check", async (Guid id, ValidateModelAnswerRequest body, IWritingModelAnswerSignOffService service, CancellationToken ct) =>
            Results.Ok(new { flags = await service.ReviewDraftAsync(id, body.LetterText ?? string.Empty, ct) })).WithAdminWrite("AdminContentWrite");
        group.MapPost("/tasks/{id:guid}/model-answer/sign-off", async (Guid id, WritingModelAnswerSignOffRequest body, ClaimsPrincipal user, IWritingModelAnswerSignOffService service, CancellationToken ct) =>
            Results.Ok(await service.RecordAsync(id, body, GetUserId(user) ?? "system", ct))).WithAdminWrite("AdminContentPublish");
        group.MapPost("/model-answers/owner-sign-off", async (WritingModelAnswerOwnerSignOffRequest body, ClaimsPrincipal user, IWritingModelAnswerSignOffService service, CancellationToken ct) =>
            Results.Ok(new { signed = await service.OwnerSignAsync(body, GetUserId(user) ?? "system", ct) })).WithAdminWrite("AdminContentPublish");

        // Owner brief 5 Nov 2026: the letters released without a review and the letters whose stored result scores valid
        // wording. POST queues the re-review of them, on an admin click only; a reviewer outage leaves each result as it is.
        group.MapGet("/re-review", async (IWritingReReviewService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(ct))).WithAdminRead("AdminContentRead");
        group.MapPost("/re-review", async (WritingReReviewRequest body, ClaimsPrincipal user, IWritingReReviewService service, CancellationToken ct) =>
            Results.Ok(new { queued = await service.EnqueueAsync(body.SubmissionIds ?? [], body.Reason ?? string.Empty, GetUserId(user) ?? "system", ct) }))
            .WithAdminWrite("AdminContentWrite");

        return app;
    }

    public sealed record WritingReReviewRequest(Guid[]? SubmissionIds, string? Reason);

    private static async Task<IResult> ValidateModelAnswer(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        Guid id,
        ValidateModelAnswerRequest body,
        CancellationToken ct)
    {
        var adminId = GetUserId(user) ?? "system";
        var report = await service.ValidateAsync(id, body.LetterText ?? string.Empty, body.IncludeSemantic, adminId, ct, body.CaseNotes);
        return Results.Ok(report);
    }

    private static async Task<IResult> RevalidateModelAnswers(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        [FromQuery] bool apply = false,
        [FromQuery] bool includeSemantic = false,
        [FromQuery] string? profession = null,
        [FromQuery] int offset = 0,
        [FromQuery] int limit = 250,
        [FromQuery] bool onlyUnverified = false,
        CancellationToken ct = default)
    {
        var adminId = GetUserId(user) ?? "system";
        var result = await service.RevalidateAsync(
            new WritingModelAnswerRevalidationRequest(apply, includeSemantic, profession, offset, limit, onlyUnverified),
            adminId, ct);
        return Results.Ok(result);
    }

    public sealed record ValidateModelAnswerRequest(string? LetterText, bool IncludeSemantic = false, IReadOnlyList<WritingScenarioStructuredSentenceDto>? CaseNotes = null);

    private static async Task<IResult> ListModelAnswers(
        IWritingTaskModelAnswerService service,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        var (items, total) = await service.ListAsync(status, page, pageSize);
        return Results.Ok(new { items, total });
    }

    private static async Task<IResult> GetModelAnswer(IWritingTaskModelAnswerService service, Guid id)
    {
        var answer = await service.GetAsync(id);
        return answer is null
            ? new ApiErrorResult(404, "writing_model_answer_not_found", "No model answer has been generated for this task yet.")
            : Results.Ok(answer);
    }

    private static async Task<IResult> GenerateModelAnswer(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        Guid id,
        CancellationToken ct)
    {
        var adminId = GetUserId(user) ?? "system";
        var answer = await service.GenerateAsync(id, adminId, ct);
        return Results.Ok(answer);
    }

    private static async Task<IResult> ImportModelAnswer(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        Guid id,
        ImportModelAnswerRequest body,
        CancellationToken ct)
    {
        var adminId = GetUserId(user) ?? "system";
        var answer = await service.ImportAsync(id, body.LetterText, adminId, body.IncludeSemantic, ct);
        return Results.Ok(answer);
    }

    private static async Task<IResult> GenerateMissingModelAnswers(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        [FromQuery] int limit = 5,
        [FromQuery] bool includeStale = false,
        CancellationToken ct = default)
    {
        var adminId = GetUserId(user) ?? "system";
        var result = await service.GenerateMissingAsync(adminId, limit, includeStale, ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> EnqueueMissingModelAnswers(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        [FromQuery] int limit = 25,
        CancellationToken ct = default)
    {
        var adminId = GetUserId(user) ?? "system";
        var result = await service.EnqueueMissingAsync(adminId, limit, ct);
        return Results.Ok(new
        {
            requested = result.Requested,
            enqueued = result.Enqueued,
            skipped = result.Skipped,
            items = result.Items.Select(i => new
            {
                scenarioId = i.ScenarioId,
                title = i.Title,
                outcome = i.Outcome,
                holdReason = i.HoldReason,
            }),
        });
    }

    private static async Task<IResult> ApproveModelAnswer(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        Guid id,
        CancellationToken ct)
    {
        var adminId = GetUserId(user) ?? "system";
        var answer = await service.ApproveAsync(id, adminId, ct);
        return answer is null
            ? new ApiErrorResult(404, "writing_model_answer_not_found", "No model answer has been generated for this task yet.")
            : Results.Ok(answer);
    }

    private static async Task<IResult> RejectModelAnswer(
        IWritingTaskModelAnswerService service,
        ClaimsPrincipal user,
        Guid id,
        CancellationToken ct)
    {
        var adminId = GetUserId(user) ?? "system";
        var answer = await service.RejectAsync(id, adminId, ct);
        return answer is null
            ? new ApiErrorResult(404, "writing_model_answer_not_found", "No model answer has been generated for this task yet.")
            : Results.Ok(answer);
    }

    // IncludeSemantic defaults to true — the historical behaviour (a full
    // gate including the LLM semantic pass before anything is stored Ready).
    // An admin import that has already been semantically reviewed may pass
    // false to store on the deterministic gate alone.
    public sealed record ImportModelAnswerRequest(string LetterText, bool IncludeSemantic = true);

    private static string? GetUserId(ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        return string.IsNullOrWhiteSpace(sub) ? null : sub;
    }
}
