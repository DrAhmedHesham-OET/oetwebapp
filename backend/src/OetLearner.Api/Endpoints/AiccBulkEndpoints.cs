using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Bulk upload and batch review of the Writing and Speaking factories (owner feature request, 8 Dec 2026). Same permission tiers as the
/// single-item routes: reading = <c>AdminAiccReview</c>; upload, review and retry = <c>AdminAiccEdit</c> / <c>AdminAiccReview</c>; approve and
/// publish = <c>AdminSystemAdmin</c>. The service checks the same roles again, and every item goes through the single-item gates.
/// </summary>
public static class AiccBulkEndpoints
{
    public sealed record ReviewBody(string[]? ItemIds, string? Profile, bool? ConfirmSpend, bool? EstimateOnly);
    public sealed record ItemsBody(string[]? ItemIds);
    public sealed record PublishBody(string[]? ItemIds, bool? SpeakingPractice);
    public sealed record LibraryPublishBody(string[]? ItemIds, bool? Confirmed);

    public static RouteGroupBuilder MapAiccBulk(this RouteGroupBuilder g)
    {
        var b = g.MapGroup("/bulk");

        b.MapGet("/limits", () => Results.Ok(new
            {
                maxItems = Tunables.AiccBulkMaxItems.Value,
                maxFileMb = Tunables.AiccBulkMaxFileMb.Value,
                convertEstimateUsd = Tunables.AiccBulkConvertEstimateUsd.Value,
                parallelReviews = Tunables.AiccReviewParallelRuns.Value,
            }))
            .WithAdminRead("AdminAiccReview");

        b.MapGet("/", async (string? skill, int? take, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(skill, take ?? 30, ct) }))
            .WithAdminRead("AdminAiccReview");

        b.MapGet("/{batchId}", async (string batchId, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(batchId, ct)))
            .WithAdminRead("AdminAiccReview");

        b.MapPost("/", async (HttpContext http, IAiccBulkService svc, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                return Results.Ok(await svc.ImportAsync(form["skill"].ToString().Trim().ToLowerInvariant(), form["title"].ToString(), await FilesAsync(form, ct),
                    NullIfBlank(form["profession"].ToString()), AiccActor.FromPrincipal(http.User), ct));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminAiccEdit");

        b.MapPost("/{batchId}/files", async (string batchId, HttpContext http, IAiccBulkService svc, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                return Results.Ok(await svc.AddFilesAsync(batchId, await FilesAsync(form, ct), NullIfBlank(form["profession"].ToString()), AiccActor.FromPrincipal(http.User), ct));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminAiccEdit");

        b.MapPost("/{batchId}/review", async (string batchId, ReviewBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.ReviewAsync(batchId, body.ItemIds, body.Profile ?? AiccReviewProfiles.Standard, body.ConfirmSpend ?? false,
                    body.EstimateOnly ?? false, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccReview");

        b.MapPost("/{batchId}/convert", async (string batchId, ReviewBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.ConvertAsync(batchId, body.ItemIds, body.ConfirmSpend ?? false, body.EstimateOnly ?? false, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        b.MapPost("/{batchId}/retry", async (string batchId, ReviewBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.RetryAsync(batchId, body.ItemIds, body.Profile ?? AiccReviewProfiles.Standard, body.ConfirmSpend ?? false,
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        b.MapPost("/{batchId}/approve", async (string batchId, ItemsBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.ApproveAsync(batchId, Required(body.ItemIds), AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        b.MapPost("/{batchId}/publish", async (string batchId, PublishBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.PublishAsync(batchId, Required(body.ItemIds), body.SpeakingPractice ?? false, http.User,
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Library release for a Speaking bulk batch (owner handoff, 19 Dec 2026): exact preview first, then one confirmed publish.
        // Eligible cards only; held cards keep their exact blocker and next action; a repeat attempt never creates a duplicate.
        b.MapPost("/{batchId}/library-preview", async (string batchId, ItemsBody body, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.LibraryPreviewAsync(batchId, Required(body.ItemIds), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        b.MapPost("/{batchId}/library-publish", async (string batchId, LibraryPublishBody body, HttpContext http, IAiccBulkService svc, CancellationToken ct)
                => Results.Ok(await svc.LibraryPublishAsync(batchId, Required(body.ItemIds), body.Confirmed ?? false, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        return g;
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Approve and publish name their items explicitly: "all" is never implied for an action a person must choose.</summary>
    private static IReadOnlyList<string> Required(string[]? ids)
        => ids is { Length: > 0 } ? ids : throw ApiException.Validation("aicc_bulk_select", "Select the items first.");

    private static async Task<IReadOnlyList<AiccBulkFile>> FilesAsync(IFormCollection form, CancellationToken ct)
    {
        var files = new List<AiccBulkFile>();
        var hardLimit = (long)Tunables.AiccBulkMaxFileMb.Value * 1_000_000L + 1;
        foreach (var file in form.Files)
        {
            // An over-size file is passed on with only its first bytes, so the service reports it as failed and imports the other files.
            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < hardLimit) buffer.Write(chunk, 0, read);
            files.Add(new AiccBulkFile(file.FileName, buffer.ToArray()));
        }

        return files;
    }
}
