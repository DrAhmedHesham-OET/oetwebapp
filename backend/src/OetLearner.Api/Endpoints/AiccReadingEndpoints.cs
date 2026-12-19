using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.ReadingFactory;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// The Reading and Listening factories (<c>/reading</c> and <c>/listening</c>). Reading data = <c>AdminAiccReview</c>; commission and accept =
/// <c>AdminAiccEdit</c>; uploading a source pack = <c>AdminSystemAdmin</c>. Loading three parts into a hidden draft paper =
/// <c>AdminSystemAdmin</c>, as is estimating or producing Listening audio. Nothing here publishes.
/// </summary>
public static class AiccReadingEndpoints
{
    public sealed record AcceptBody(string? BlueprintJson);

    public static RouteGroupBuilder MapAiccReading(this RouteGroupBuilder g)
    {
        Map(g.MapGroup("/reading"), AiccSkills.Reading);
        Map(g.MapGroup("/listening"), AiccSkills.Listening);
        return g;
    }

    private static void Map(RouteGroupBuilder r, string skill)
    {
        r.MapGet("/readiness", async (IAiccRdService svc, CancellationToken ct) => Results.Ok(await svc.ReadinessAsync(skill, ct)))
            .WithAdminRead("AdminAiccReview");

        r.MapGet("/source", async (IAiccRdSourceService source, CancellationToken ct) => Results.Ok(await source.ListAsync(skill, ct)))
            .WithAdminRead("AdminAiccReview");

        r.MapPost("/source", async (HttpContext http, IAiccRdSourceService source, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                var limit = Tunables.AiccBulkMaxFileMb.Value * 1024L * 1024L;
                var files = new List<AiccRdUpload>();
                foreach (var file in form.Files)
                {
                    if (file.Length > limit)
                        throw ApiException.Validation("aicc_rd_file_size", $"'{file.FileName}' is larger than the allowed size. Nothing was saved.");
                    using var buffer = new MemoryStream();
                    await file.CopyToAsync(buffer, ct);
                    files.Add(new AiccRdUpload(file.FileName, buffer.ToArray()));
                }

                return Results.Ok(await source.UploadAsync(skill, files, AiccActor.FromPrincipal(http.User), ct));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminSystemAdmin");

        r.MapGet("/jobs", async (IAiccRdService svc, CancellationToken ct) => Results.Ok(new
            { items = await svc.JobsAsync(skill, ct), drafts = skill == AiccSkills.Reading ? await svc.EditsAsync(ct) : null }))
            .WithAdminRead("AdminAiccReview");

        if (skill == AiccSkills.Reading)
        {
            r.MapGet("/jobs/{jobId}/passages", async (string jobId, HttpContext http, IAiccRdService svc, CancellationToken ct) =>
                {
                    http.Response.Headers.CacheControl = "private, no-store";
                    return Results.Ok(await svc.PassagesAsync(jobId, AiccActor.FromPrincipal(http.User), ct));
                }).WithAdminRead("AdminAiccEdit");
            r.MapPost("/editorial-drafts", async (AiccRdEditRequest body, HttpContext http, IAiccRdService svc, CancellationToken ct) =>
                    Results.Ok(new { versionId = await svc.SaveEditAsync(body, AiccActor.FromPrincipal(http.User), ct) }))
                .WithAdminWrite("AdminAiccEdit");
        }

        r.MapPost("/plan", async (AiccRdCommission body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.PlanAsync(skill, body, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        r.MapPost("/plan/{jobId}/accept", async (string jobId, AcceptBody body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.AcceptAsync(skill, jobId, body.BlueprintJson, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        // Listening audio only. Estimating is free; producing is paid, switched off by default and needs an explicit confirmation.
        if (skill == AiccSkills.Listening)
        {
            r.MapPost("/audio/estimate", async (AiccRdAudioBody body, IAiccRdAudioService svc, CancellationToken ct) => Results.Ok(await svc.EstimateAsync(body, ct)))
                .WithAdminWrite("AdminSystemAdmin");

            r.MapPost("/audio", async (AiccRdAudioBody body, HttpContext http, IAiccRdAudioService svc, CancellationToken ct)
                    => Results.Ok(new { jobId = await svc.StartAsync(body, AiccActor.FromPrincipal(http.User), ct) }))
                .WithAdminWrite("AdminSystemAdmin");

            r.MapGet("/audio", async (IAiccRdAudioService svc, CancellationToken ct) => Results.Ok(new { items = await svc.RunsAsync(ct) }))
                .WithAdminRead("AdminAiccReview");

            r.MapGet("/audio/{jobId}/{file}", async (string jobId, string file, IAiccRdAudioService svc, CancellationToken ct) =>
                {
                    var found = await svc.FileAsync(jobId, file, ct);
                    return Results.File(found.Content, found.ContentType, found.FileName, enableRangeProcessing: true);
                })
                .WithAdminRead("AdminAiccReview");
        }

        // Creates a draft, hidden platform paper from one Part A, B and C version. It never publishes.
        r.MapPost("/draft-paper", async (AiccRdDraftPaperBody body, HttpContext http, IAiccRdDraftPaperService svc, CancellationToken ct)
                => Results.Ok(await svc.CreateAsync(skill, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        r.MapPost("/draft-paper/{paperId}/difficulty", async (string paperId, AiccDifficultyReview body, HttpContext http, IAiccRdDraftPaperService svc, CancellationToken ct) =>
        {
            await svc.RecordDifficultyAsync(skill, paperId, body, AiccActor.FromPrincipal(http.User), ct);
            return Results.Ok(new { recorded = true });
        }).WithAdminWrite("AdminSystemAdmin");

        r.MapGet("/versions/{versionId}", async (string versionId, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(await svc.VersionAsync(skill, versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        r.MapPost("/versions/{versionId}/correct", async (string versionId, [Microsoft.AspNetCore.Mvc.FromBody] System.Text.Json.Nodes.JsonArray edits, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.CorrectAsync(skill, versionId, edits, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        if (skill == AiccSkills.Reading)
            r.MapPost("/versions/{versionId}/correct-part-c", async (string versionId, [Microsoft.AspNetCore.Mvc.FromBody] System.Text.Json.Nodes.JsonArray edits, HttpContext http, IAiccRdService svc, CancellationToken ct)
                    => Results.Ok(new { jobId = await svc.CorrectAsync(skill, versionId, edits, AiccActor.FromPrincipal(http.User), ct, legacyPartC: true) }))
                .WithAdminWrite("AdminAiccEdit");

        r.MapPost("/versions/{versionId}/signoff", async (string versionId, AiccRdSignoffBody body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(await svc.SignOffAsync(skill, versionId, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        r.MapGet("/versions/{versionId}/export", async (string versionId, string? audience, string? format, HttpContext http, IAiccRdService svc, CancellationToken ct) =>
            {
                var file = await svc.ExportAsync(skill, versionId, audience ?? "candidate", format ?? "pdf", AiccActor.FromPrincipal(http.User), ct);
                return Results.File(file.Bytes, file.ContentType, file.FileName);
            })
            .WithAdminRead("AdminAiccReview");
    }
}
