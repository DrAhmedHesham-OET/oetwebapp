using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Library;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin API of the AI Command Centre content library (owner specification v2.1, sections 10 and 13): export and fidelity (F04), Tutor Book builder
/// (F23), duplicate guard (F08), coverage map (F16), clinical currency (F17), mock assembler (F20) and the library views. Mapped onto the existing
/// <c>/v1/admin/ai-command-centre</c> group. Permission tiers follow the matrix: reading and exporting approved content = <c>AdminAiccReview</c>;
/// tagging, scanning, assembling and building = <c>AdminAiccEdit</c>; approving an assembly plan and overriding a duplicate finding =
/// <c>AdminSystemAdmin</c>. The services enforce the same rules again. Nothing here calls a provider or touches a candidate-facing runtime.
/// </summary>
public static class AiccLibraryEndpoints
{
    public sealed record TutorBookRequest(string Title, string? Subtitle, AiccLibTutorBookItem[]? Items, string? Format);
    public sealed record TutorBookPreflightRequest(AiccLibTutorBookItem[]? Items);
    public sealed record BulkExportRequest(string[]? VersionIds, string? Format);
    public sealed record BulkArchiveRequest(string[]? AssetIds, string Reason);
    public sealed record DuplicateCheckRequest(string? VersionId, string? Skill, string? Text, double? Threshold);
    public sealed record DuplicateBatchRequest(string[]? VersionIds, double? Threshold);
    public sealed record DuplicateOverrideRequest(string VersionId, string Reason);
    public sealed record GapRequestBody(string Skill, string? Profession, string? Topic, string? Difficulty);
    public sealed record TagBody(string VersionId, string Tag, string? TagType, string? SourceLabel, string? ReviewedUntil, string? Note);
    public sealed record ReasonBody(string Reason);
    public sealed record AlertBody(string Tag, string? TagType, string? ChangedOn, string? Note);
    public sealed record ScanBody(bool Persist);
    public sealed record ResolveFlagBody(string Outcome, string Note, string? NewReviewedUntil);
    public sealed record AssembleBody(
        string Skill, string? Profession, int Items, string[]? Difficulties, Dictionary<string, int>? DifficultyMix, string[]? Topics, string[]? Tags,
        string[]? AssetTypes, bool FillShortfall, bool Save);
    public sealed record PlanDecisionBody(bool Approve, string Reason);
    public sealed record RecordUseBody(string[]? AssetIds, string? Source);

    public static RouteGroupBuilder MapAiccLibrary(this RouteGroupBuilder g)
    {
        // ── Export and fidelity (F04, AT-X4) ────────────────────────────────
        // Only an approved, staged or published version can be exported cleanly. With reviewCopy=true a Writing or Speaking draft is exported too, marked
        // DRAFT - NOT APPROVED in its content and file name and audited as a review copy. part (Speaking: candidate, roleplayer, persona) exports one of the
        // three outputs as its own file. The file is rendered from the neutral print document of the asset's skill (or the generic mapper) and the export is
        // audited with its fingerprint.
        g.MapGet("/export/{versionId}", async (string versionId, string? format, string? part, bool? reviewCopy, HttpContext http, IAiccLibExporter exporter, CancellationToken ct) =>
            {
                var file = await exporter.ExportAsync(versionId, format ?? "pdf", part, reviewCopy ?? false, AiccActor.FromPrincipal(http.User), ct);
                http.Response.Headers["X-Aicc-Fingerprint"] = file.Fingerprint;
                return Results.File(file.Bytes, file.ContentType, file.FileName);
            })
            .WithAdminRead("AdminAiccReview");

        // Renders every format, reads each file back, and compares the text and provenance with the approved version. A mismatch is reported.
        // It records the result (a document row and an audit entry) and is CPU-heavy, so it is a POST under the editor tier, not a read.
        g.MapPost("/export/{versionId}/fidelity", async (string versionId, HttpContext http, IAiccLibExporter exporter, CancellationToken ct)
                => Results.Ok(await exporter.VerifyFidelityAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/export/{versionId}/fidelity/last", async (string versionId, IAiccLibExporter exporter, CancellationToken ct)
                => Results.Ok(new { record = await exporter.GetFidelityAsync(versionId, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/export/bulk", async (BulkExportRequest body, HttpContext http, IAiccLibLibrary library, CancellationToken ct) =>
            {
                var result = await library.BulkExportAsync(body.VersionIds ?? [], body.Format ?? "pdf", AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new
                {
                    fileName = result.FileName,
                    contentType = "application/zip",
                    zipBase64 = Convert.ToBase64String(result.Bytes),
                    items = result.Items,
                });
            })
            .WithAdminWrite("AdminAiccEdit");

        // ── Tutor Book builder (F23, AT-X11) ────────────────────────────────
        g.MapPost("/export/tutor-book/preflight", async (TutorBookPreflightRequest body, IAiccLibTutorBook books, CancellationToken ct)
                => Results.Ok(await books.PreflightAsync(body.Items ?? [], ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapPost("/export/tutor-book", async (TutorBookRequest body, HttpContext http, IAiccLibTutorBook books, CancellationToken ct) =>
            {
                var result = await books.BuildAsync(new AiccLibTutorBookRequest(body.Title, body.Subtitle, body.Items ?? [], body.Format ?? "pdf"),
                    AiccActor.FromPrincipal(http.User), ct);
                http.Response.Headers["X-Aicc-Fingerprint"] = result.Fingerprint;
                http.Response.Headers["X-Aicc-Build-Id"] = result.BuildId;
                return Results.File(result.Bytes, result.ContentType, result.FileName);
            })
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/export/tutor-book/builds", async (int? take, IAiccLibTutorBook books, CancellationToken ct)
                => Results.Ok(new { items = await books.ListBuildsAsync(take ?? 25, ct) }))
            .WithAdminRead("AdminAiccReview");

        // ── Universal search, compare, where-used, bulk (spec section 10) ───
        g.MapGet("/library/search", async (
                string? q, string? skill, string? profession, string? topic, string? assetType, string? difficulty, string? author, string? status,
                string? approval, string? target, string? bundleId, string? model, DateTimeOffset? since, DateTimeOffset? until, bool? includeArchived,
                string? sort, int? skip, int? take, IAiccLibLibrary library, CancellationToken ct)
                => Results.Ok(await library.SearchAsync(
                    new AiccLibSearchQuery(q, skill, profession, topic, assetType, difficulty, author, status, approval, target, bundleId, model, since, until,
                        includeArchived ?? false, sort, skip ?? 0, take ?? 25), ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/library/compare", async (string fromVersion, string toVersion, IAiccLibLibrary library, CancellationToken ct)
                => Results.Ok(await library.CompareAsync(fromVersion, toVersion, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/library/where-used/{versionId}", async (string versionId, IAiccLibLibrary library, CancellationToken ct)
                => Results.Ok(await library.WhereUsedAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/library/bulk/archive", async (BulkArchiveRequest body, HttpContext http, IAiccLibLibrary library, CancellationToken ct)
                => Results.Ok(new { items = await library.BulkArchiveAsync(body.AssetIds ?? [], body.Reason, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        // ── Duplicate / originality guard (F08, AT-X3) ──────────────────────
        g.MapPost("/library/duplicates/check", async (DuplicateCheckRequest body, IAiccLibDuplicateGuard guard, CancellationToken ct) =>
            {
                if (!string.IsNullOrWhiteSpace(body.VersionId)) return Results.Ok(await guard.CheckVersionAsync(body.VersionId.Trim(), body.Threshold, ct));
                return Results.Ok(await guard.CheckTextAsync(body.Skill ?? "", body.Text ?? "", body.Threshold, ct));
            })
            .WithAdminWrite("AdminAiccReview");

        g.MapPost("/library/duplicates/batch", async (DuplicateBatchRequest body, IAiccLibDuplicateGuard guard, CancellationToken ct)
                => Results.Ok(await guard.CheckBatchAsync(body.VersionIds ?? [], body.Threshold, ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapPost("/library/duplicates/override", async (DuplicateOverrideRequest body, HttpContext http, IAiccLibDuplicateGuard guard, CancellationToken ct)
                => Results.Ok(await guard.RecordOverrideAsync(body.VersionId, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Coverage map (F16, AT-X13) ──────────────────────────────────────
        g.MapGet("/library/coverage", async (string? skill, IAiccLibCoverage coverage, CancellationToken ct)
                => Results.Ok(await coverage.BuildAsync(skill, ct)))
            .WithAdminRead("AdminAiccReview");

        // Returns the prefilled generation request for one gap. It creates, queues and spends nothing.
        g.MapPost("/library/coverage/gap-request", async (GapRequestBody body, IAiccLibCoverage coverage, CancellationToken ct)
                => Results.Ok(await coverage.GapRequestAsync(body.Skill, body.Profession, body.Topic, body.Difficulty, ct)))
            .WithAdminWrite("AdminAiccReview");

        // ── Clinical currency (F17, AT-X12) ─────────────────────────────────
        g.MapGet("/library/currency/tags", async (string? versionId, string? tag, int? take, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(new { items = await currency.ListTagsAsync(versionId, tag, take ?? 200, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/library/currency/tags", async (TagBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(await currency.AddTagAsync(
                    new AiccLibCurrencyTagRequest(body.VersionId, body.Tag, body.TagType, body.SourceLabel, body.ReviewedUntil, body.Note),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/library/currency/tags/{tagId}/remove", async (string tagId, ReasonBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct) =>
            {
                await currency.RemoveTagAsync(tagId, body.Reason, AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new { removed = true });
            })
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/library/currency/alerts", async (bool? activeOnly, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(new { items = await currency.ListAlertsAsync(activeOnly ?? true, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/library/currency/alerts", async (AlertBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(await currency.AddAlertAsync(new AiccLibCurrencyAlertRequest(body.Tag, body.TagType, body.ChangedOn, body.Note),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/library/currency/alerts/{alertId}/retire", async (string alertId, ReasonBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct) =>
            {
                await currency.RetireAlertAsync(alertId, body.Reason, AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new { retired = true });
            })
            .WithAdminWrite("AdminAiccEdit");

        // Lists what a qualified reviewer must look at. persist=true also adds new flags to the review queue. Nothing is rewritten or unpublished.
        g.MapPost("/library/currency/scan", async (ScanBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(await currency.ScanAsync(AiccActor.FromPrincipal(http.User), body.Persist, ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapGet("/library/currency/queue", async (string? status, int? take, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(new { items = await currency.QueueAsync(status, take ?? 200, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/library/currency/flags/{flagId}/resolve", async (string flagId, ResolveFlagBody body, HttpContext http, IAiccLibCurrency currency, CancellationToken ct)
                => Results.Ok(await currency.ResolveFlagAsync(flagId, body.Outcome, body.Note, body.NewReviewedUntil, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccReview");

        // ── Mock assembler with exposure control (F20) ──────────────────────
        // save=false previews a plan; save=true stores it as 'proposed'. Approving a plan (Super Admin) records the exposure; nothing is published.
        g.MapPost("/library/assembler/plan", async (AssembleBody body, HttpContext http, IAiccLibAssembler assembler, CancellationToken ct)
                => Results.Ok(await assembler.AssembleAsync(
                    new AiccLibAssembleRequest(body.Skill, body.Profession, body.Items, body.Difficulties, body.DifficultyMix, body.Topics, body.Tags,
                        body.AssetTypes, body.FillShortfall, body.Save),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/library/assembler/plans", async (string? status, int? take, IAiccLibAssembler assembler, CancellationToken ct)
                => Results.Ok(new { items = await assembler.ListPlansAsync(status, take ?? 25, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/library/assembler/plans/{planId}/decision", async (string planId, PlanDecisionBody body, HttpContext http, IAiccLibAssembler assembler, CancellationToken ct)
                => Results.Ok(await assembler.DecideAsync(planId, body.Approve, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/library/assembler/exposure/record", async (RecordUseBody body, HttpContext http, IAiccLibAssembler assembler, CancellationToken ct) =>
            {
                await assembler.RecordUseAsync(body.AssetIds ?? [], body.Source ?? "manual", AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new { recorded = true });
            })
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/library/assembler/exposure", async (string? skill, int? take, IAiccLibAssembler assembler, CancellationToken ct)
                => Results.Ok(new { items = await assembler.ListExposureAsync(skill, take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        return g;
    }
}
