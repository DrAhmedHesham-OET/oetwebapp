using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.ReadingFactory;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// The Reading Factory, Part A (slice 1, owner instruction of 13 Dec 2026). Reading = <c>AdminAiccReview</c>; commission and accept =
/// <c>AdminAiccEdit</c>; uploading the source pack = <c>AdminSystemAdmin</c>. Nothing here publishes or imports into the learner Reading platform.
/// </summary>
public static class AiccReadingEndpoints
{
    public sealed record AcceptBody(string? BlueprintJson);

    public static RouteGroupBuilder MapAiccReading(this RouteGroupBuilder g)
    {
        var r = g.MapGroup("/reading");

        r.MapGet("/readiness", async (IAiccRdService svc, CancellationToken ct) => Results.Ok(await svc.ReadinessAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        r.MapGet("/source", async (IAiccRdSourceService source, CancellationToken ct) => Results.Ok(await source.ListAsync(ct)))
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

                return Results.Ok(await source.UploadAsync(files, AiccActor.FromPrincipal(http.User), ct));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminSystemAdmin");

        r.MapGet("/jobs", async (IAiccRdService svc, CancellationToken ct) => Results.Ok(new { items = await svc.JobsAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        r.MapPost("/plan", async (AiccRdCommission body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.PlanAsync(body, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        r.MapPost("/plan/{jobId}/accept", async (string jobId, AcceptBody body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.AcceptAsync(jobId, body.BlueprintJson, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        r.MapGet("/versions/{versionId}", async (string versionId, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(await svc.VersionAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        r.MapPost("/versions/{versionId}/signoff", async (string versionId, AiccRdSignoffBody body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(await svc.SignOffAsync(versionId, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        r.MapGet("/versions/{versionId}/export", async (string versionId, string? audience, string? format, HttpContext http, IAiccRdService svc, CancellationToken ct) =>
            {
                var file = await svc.ExportAsync(versionId, audience ?? "candidate", format ?? "pdf", AiccActor.FromPrincipal(http.User), ct);
                return Results.File(file.Bytes, file.ContentType, file.FileName);
            })
            .WithAdminRead("AdminAiccReview");

        return g;
    }
}
