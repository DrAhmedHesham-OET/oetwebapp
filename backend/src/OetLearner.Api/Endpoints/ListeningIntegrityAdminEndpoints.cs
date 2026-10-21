using System.Security.Claims;
using OetLearner.Api.Services.Listening;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin evidence for the Listening post-submission remediation (owner spec, 21 Oct 2026):
///
///   GET  /v1/admin/listening/integrity/report              — per paper: script readable and split, Part A prompts, answer keys
///   POST /v1/admin/listening/integrity/grading-self-check  — every authored alternative and every Part B/C option through the real grader
///   GET  /v1/admin/listening/integrity/remark-preview      — attempts that lost credit for an authored alternative
///   POST /v1/admin/listening/integrity/remark              — re-mark those attempts (needs { "confirm": true })
///   POST /v1/admin/listening/integrity/script-repair       — re-read unreadable script PDFs now (OCR for scans)
///
/// All routes require <c>AdminContentWrite</c> (the report carries answer keys). None runs on a schedule or in CI;
/// none calls a generation model.
/// </summary>
public static class ListeningIntegrityAdminEndpoints
{
    public sealed record RemarkBody(bool Confirm, int? Limit);

    public sealed record ScriptRepairBody(bool? Force, int? Limit);

    public static IEndpointRouteBuilder MapListeningIntegrityAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/listening/integrity")
            .RequireAuthorization("AdminContentWrite")
            .RequireRateLimiting("PerUserWrite");

        group.MapGet("/report", async (
            IListeningIntegrityService service,
            CancellationToken ct) =>
            Results.Ok(await service.BuildReportAsync(ct)));

        group.MapPost("/grading-self-check", async (
            IListeningIntegrityService service,
            CancellationToken ct) =>
            Results.Ok(await service.RunGradingSelfCheckAsync(ct)));

        group.MapGet("/remark-preview", async (
            IListeningIntegrityService service,
            CancellationToken ct) =>
            Results.Ok(await service.PreviewRemarkAsync(ct)));

        group.MapPost("/remark", async (
            RemarkBody body,
            IListeningIntegrityService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!body.Confirm)
            {
                return Results.BadRequest(new
                {
                    code = "confirmation_required",
                    message = "Re-marking changes learners' stored scores. Send { \"confirm\": true } to proceed.",
                });
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            return Results.Ok(await service.RemarkAffectedAttemptsAsync(adminId, body.Limit, ct));
        });

        group.MapPost("/script-repair", async (
            ScriptRepairBody? body,
            IListeningScriptRepairService service,
            CancellationToken ct) =>
            Results.Ok(await service.RepairAsync(body?.Force ?? false, body?.Limit ?? 3, ct)));

        return app;
    }
}
