using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.ReadingFactory;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// The Reading and Listening factories (<c>/reading</c> and <c>/listening</c>). Reading data = <c>AdminAiccReview</c>; commission and accept =
/// <c>AdminAiccEdit</c>; uploading a source pack = <c>AdminSystemAdmin</c>. Nothing here publishes or imports into the learner platform.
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

        r.MapGet("/jobs", async (IAiccRdService svc, CancellationToken ct) => Results.Ok(new { items = await svc.JobsAsync(skill, ct) }))
            .WithAdminRead("AdminAiccReview");

        r.MapPost("/plan", async (AiccRdCommission body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.PlanAsync(skill, body, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        r.MapPost("/plan/{jobId}/accept", async (string jobId, AcceptBody body, HttpContext http, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(new { jobId = await svc.AcceptAsync(skill, jobId, body.BlueprintJson, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        r.MapGet("/versions/{versionId}", async (string versionId, IAiccRdService svc, CancellationToken ct)
                => Results.Ok(await svc.VersionAsync(skill, versionId, ct)))
            .WithAdminRead("AdminAiccReview");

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
