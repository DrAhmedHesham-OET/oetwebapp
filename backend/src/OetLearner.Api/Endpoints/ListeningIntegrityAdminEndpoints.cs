using System.IO.Compression;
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
///   GET  /v1/admin/listening/integrity/script-export       — ZIP of the stored verified transcripts as PDFs (?from=11&amp;to=15; read + render only)
///   GET  /v1/admin/listening/integrity/script-tail         — does the recording continue after a stored script's last words? (?atlas=15; reads kept readings only)
///   GET  /v1/admin/listening/integrity/materials-sync      — what the Jahshan script downloads under Materials would change (writes nothing)
///   POST /v1/admin/listening/integrity/materials-sync      — update them now (same work the maintenance worker does)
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

        // R9 (owner decisions of 10 Dec 2026): counts of attempts exposed to the republish-mid-attempt risk. Read-only.
        group.MapGet("/revision-risk", async (
            OetLearner.Api.Data.LearnerDbContext db,
            CancellationToken ct) =>
            Results.Ok(await ListeningRevisionRiskReport.BuildAsync(db, ct)));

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

        group.MapGet("/script-export", async (
            IListeningScriptPdfService pdfs,
            CancellationToken ct,
            int from = 11,
            int to = 15) =>
        {
            if (from < 8 || to < from || to > 99 || to - from + 1 > 10)
            {
                return Results.BadRequest(new
                {
                    code = "invalid_range",
                    message = "from and to must satisfy 8 <= from <= to <= 99, with at most 10 papers.",
                });
            }

            IReadOnlyList<ListeningScriptExportFile> files;
            try
            {
                files = await pdfs.ExportAsync(from, to, ct);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { code = "transcripts_not_verified", message = ex.Message });
            }

            using var zipStream = new MemoryStream();
            using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in files)
                {
                    var entry = zip.CreateEntry(file.FileName, CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    entryStream.Write(file.Content);
                }
            }

            return Results.File(zipStream.ToArray(), "application/zip", "E2-Listening-Transcripts.zip");
        });

        group.MapGet("/script-tail", async (
            IListeningScriptTailCheck check,
            CancellationToken ct,
            int atlas = 15) =>
            atlas is < 1 or > 99
                ? Results.BadRequest(new { code = "invalid_atlas", message = "atlas must be between 1 and 99." })
                : Results.Ok(await check.CheckAsync(atlas, ct)));

        group.MapGet("/materials-sync", async (
            IListeningScriptMaterialsService service,
            CancellationToken ct) =>
            Results.Ok(await service.SyncAsync(apply: false, ct)));

        group.MapPost("/materials-sync", async (
            IListeningScriptMaterialsService service,
            CancellationToken ct) =>
            Results.Ok(await service.SyncAsync(apply: true, ct)));

        return app;
    }
}
