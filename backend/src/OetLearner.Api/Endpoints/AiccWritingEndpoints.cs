using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin API of the AI Command Centre's Writing Factory (owner specification v2.1, section 06). Mapped inside the existing
/// <c>/v1/admin/ai-command-centre</c> group under <c>/writing</c>. Permission tiers follow the Command Centre matrix: reading = <c>AdminAiccReview</c>,
/// generating, importing and editing drafts = <c>AdminAiccEdit</c>, approving or retiring a correction example = <c>AdminSystemAdmin</c>. The
/// services enforce the same rules again. Nothing here touches the candidate Writing Assessment, paper OCR, candidate marking, or the existing
/// Model Answer tables (the revalidation report only reads them).
/// </summary>
public static class AiccWritingEndpoints
{
    public sealed record ImportTextBody(string Text, bool PaperScan);
    public sealed record EditPreviewBody(string VersionId, string Instruction);
    public sealed record EditApplyBody(string VersionId, string PreviewId, bool Confirmed);
    public sealed record ApplyCorrectionBody(string CorrectionId);
    public sealed record DetectBody(string? TaskText, string? CaseNotes, string? LetterText);
    public sealed record NoteBody(string Note);
    public sealed record ReasonBody(string Reason);
    public sealed record RelevanceDecisionBody(int Line, string? Decision, string? Note);
    public sealed record ReleaseSelectionRequest(IReadOnlyList<AiccWrReleaseSelection>? Items);
    public sealed record ReleasePublishRequest(IReadOnlyList<AiccWrReleaseSelection>? Items, bool? Confirmed);

    public static RouteGroupBuilder MapAiccWriting(this RouteGroupBuilder g)
    {
        var w = g.MapGroup("/writing");

        // Readiness and the library
        w.MapGet("/readiness", async (IAiccWrGenerationService svc, CancellationToken ct)
                => Results.Ok(await svc.ReadinessAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        w.MapGet("/assets", async (string? status, string? search, int? take, IAiccWrAnalysisService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAssetsAsync(status, search, take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        // One version's full picture: the same deterministic analysis the validator runs, the evidence map, the blind-relevance report and any edit previews.
        w.MapGet("/versions/{versionId}/analysis", async (string versionId, IAiccWrAnalysisService svc, CancellationToken ct)
                => Results.Ok(await svc.AnalyseAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // A person's decision on one blind-relevance disagreement line (keep_author | accept_reviewer). A record beside the version: it changes no content, hash or status.
        w.MapPost("/versions/{versionId}/relevance-decisions", async (string versionId, RelevanceDecisionBody body, HttpContext http, IAiccWrAnalysisService svc, CancellationToken ct)
                => Results.Ok(await svc.RecordRelevanceDecisionAsync(versionId, body.Line, body.Decision, body.Note, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // The website's own import shape, for an approved version only. It publishes nothing.
        w.MapGet("/versions/{versionId}/website-json", async (string versionId, IAiccWrExportService svc, CancellationToken ct)
                => Results.Ok(await svc.WebsiteJsonAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // Publication as a learner Writing Task (owner QA item 3): plan, make the draft task, record the website sign-off, then the Command Centre's own publish with target website_task
        w.MapGet("/versions/{versionId}/publish-plan", async (string versionId, IAiccWrPublishService svc, CancellationToken ct)
                => Results.Ok(await svc.PlanAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        w.MapPost("/versions/{versionId}/prepare-task", async (string versionId, HttpContext http, IAiccWrPublishService svc, CancellationToken ct)
                => Results.Ok(await svc.PrepareTaskAsync(versionId, http.User, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // The candidate case-notes sheet of the version, attached once as the learner task's Stimulus PDF (final engineer handoff 10 Dec 2026, W2). Idempotent.
        w.MapPost("/versions/{versionId}/attach-stimulus-pdf", async (string versionId, HttpContext http, IAiccWrStimulusPdfService svc, CancellationToken ct)
                => Results.Ok(await svc.AttachAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        w.MapPost("/versions/{versionId}/record-signoff", async (string versionId, AiccWrSignOffBody body, HttpContext http, IAiccWrPublishService svc, CancellationToken ct)
                => Results.Ok(await svc.RecordSignOffAsync(versionId, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Writing Factory release path (owner handoff, 19 Dec 2026): one reconciled list of every task by stable asset id and exact version, an
        // exact preview of title/version/profession/letter type/Computer-Paper availability/stimulus PDF/blockers, then one confirmed publish of
        // the eligible items (single or batch). Preview is read only; publish needs Super Admin, never uses an override and is safe to retry.
        w.MapGet("/release/inventory", async (IAiccWrReleaseService release, CancellationToken ct)
                => Results.Ok(await release.InventoryAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        w.MapPost("/release/preview", async (ReleaseSelectionRequest body, IAiccWrReleaseService release, CancellationToken ct)
                => Results.Ok(await release.PreviewAsync(body?.Items ?? [], ct)))
            .WithAdminWrite("AdminAiccReview");

        w.MapPost("/release/publish", async (ReleasePublishRequest body, HttpContext http, IAiccWrReleaseService release, CancellationToken ct)
                => Results.Ok(await release.PublishAsync(body?.Items ?? [], body?.Confirmed ?? false, http.User, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Exam-style teaching PDFs: kind = case-notes | model-answer | pack | review-pack. An approved task gives the clean file; a draft is refused unless reviewCopy=true, which
        // prints a watermarked DRAFT - NOT APPROVED copy for the owner's checking (owner brief 17 Nov 2026). review-pack is the INTERNAL - CONFIDENTIAL pack of the exact
        // version (line numbers, labels, findings, relevance comparison, approvals): it is for reviewers, so it prints for any status and is watermarked while unapproved.
        w.MapGet("/versions/{versionId}/pdf", async (string versionId, string? kind, bool? reviewCopy, HttpContext http, IAiccOetPdfService svc, CancellationToken ct) =>
            {
                var file = await svc.WritingAsync(versionId, kind ?? "case-notes", reviewCopy ?? false, AiccActor.FromPrincipal(http.User), ct);
                return Results.File(file.Bytes, "application/pdf", file.FileName);
            })
            .WithAdminRead("AdminAiccReview");

        // Read-only report of the existing approved Model Answers against the platform word-count convention. Writes nothing.
        w.MapGet("/revalidate-existing", async (string? scope, string? profession, string? flag, int? skip, int? take, IAiccWrRevalidationService svc, CancellationToken ct)
                => Results.Ok(await svc.ReportAsync(scope, profession, flag, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminAiccReview");

        // Generation (WRITE-CN-01..05, model answer)
        w.MapPost("/generate/estimate", async (AiccWrGenerateRequest body, IAiccWrGenerationService svc, CancellationToken ct)
                => Results.Ok(await svc.EstimateAsync(body, ct)))
            .WithAdminRead("AdminAiccEdit");

        w.MapPost("/generate", async (AiccWrGenerateRequest body, HttpContext http, IAiccWrGenerationService svc, CancellationToken ct)
                => Results.Ok(await svc.GenerateAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // One click (owner brief 17 Nov 2026): the idea in plain words in, the job(s) created AND asked to run. Refused with the exact reasons when the factory is not set up.
        w.MapPost("/generate-now", async (AiccWrGenerateRequest body, HttpContext http, IAiccWrGenerationService svc, CancellationToken ct)
                => Results.Ok(await svc.GenerateNowAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Import (AT-W6): extract, show for confirmation, then create
        w.MapPost("/import/file", async (HttpContext http, IAiccWrImportService svc, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                var file = form.Files["file"] ?? throw ApiException.Validation("aicc_import_empty", "Choose a PDF, Word or text file.");
                var maxBytes = (long)Tunables.AiccWrImportMaxMb.Value * 1024 * 1024;
                if (file.Length > maxBytes)
                    throw ApiException.Validation("aicc_import_too_large", $"The file is larger than {Tunables.AiccWrImportMaxMb.Value} MB (a setting).");
                await using var stream = file.OpenReadStream();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                var paper = string.Equals(form["paperScan"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
                return Results.Ok(await svc.ExtractFileAsync(file.FileName, file.ContentType, buffer.ToArray(), paper, AiccActor.FromPrincipal(http.User), ct));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminAiccEdit");

        w.MapPost("/import/text", async (ImportTextBody body, HttpContext http, IAiccWrImportService svc, CancellationToken ct)
                => Results.Ok(await svc.ExtractTextAsync(body.Text, body.PaperScan, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapGet("/import/{extractionId}", async (string extractionId, IAiccWrImportService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(extractionId, ct)))
            .WithAdminRead("AdminAiccReview");

        w.MapPost("/import/{extractionId}/confirm", async (string extractionId, AiccWrImportConfirmRequest body, HttpContext http, IAiccWrImportService svc, CancellationToken ct)
                => Results.Ok(await svc.ConfirmAsync(extractionId, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Scoped edit with an interpretation preview (AT-W4, F03)
        w.MapPost("/edit-preview", async (EditPreviewBody body, HttpContext http, IAiccWrEditService svc, CancellationToken ct)
                => Results.Ok(await svc.PreviewAsync(body.VersionId, body.Instruction, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapPost("/edit-apply", async (EditApplyBody body, HttpContext http, IAiccWrEditService svc, CancellationToken ct)
                => Results.Ok(await svc.ApplyAsync(body.VersionId, body.PreviewId, body.Confirmed, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // "Apply this correction": one exact correction from the analysis saved as a NEW draft version. Free (no model call), audited; the earlier version is untouched.
        w.MapPost("/versions/{versionId}/apply-correction", async (string versionId, ApplyCorrectionBody body, HttpContext http, IAiccWrEditService svc, CancellationToken ct)
                => Results.Ok(await svc.ApplyCorrectionAsync(versionId, body.CorrectionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Assess a candidate letter: the platform's own grader on an admin's pasted or uploaded letter. Saves nothing about any candidate.

        // Reads ONE uploaded file (photo, PDF, Word, text) for the letter uploader. Validation is this workflow's own; a paid read follows the Command Centre's spend guard.
        w.MapPost("/assess/read-page", async (HttpContext http, IAiccWrLetterReader reader, CancellationToken ct) =>
            {
                var form = await http.Request.ReadFormAsync(ct);
                var file = form.Files["file"] ?? throw ApiException.Validation("aicc_letter_empty", "Choose a photo, PDF, Word or text file.");
                var maxMb = Tunables.AiccWrLetterMaxFileMb.Value;
                if (file.Length > (long)maxMb * 1024 * 1024)
                    throw ApiException.Validation("aicc_letter_too_large", $"The file is larger than {maxMb} MB (Tunables: Largest single letter or case-note file).");
                await using var stream = file.OpenReadStream();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, ct);
                var paperScan = !string.Equals(form["paperScan"].ToString(), "false", StringComparison.OrdinalIgnoreCase);
                // allowFallback = the administrator clicked "Try the second reader"; draftId ties this read's ledger row to the assessment it belongs to.
                var allowFallback = string.Equals(form["allowFallback"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
                return Results.Ok(await reader.ReadAsync(file.FileName, file.ContentType, buffer.ToArray(), form["kind"].ToString(), paperScan, AiccActor.FromPrincipal(http.User), ct,
                    allowFallback, form["draftId"].ToString()));
            })
            .DisableAntiforgery()
            .WithAdminWrite("AdminAiccEdit");

        // What one page read, one letter-only assessment and one full assessment are estimated to cost, shown before each paid click. Reads the ledger only.
        w.MapGet("/assess/estimates", async (IAiccWrAssessService svc, CancellationToken ct)
                => Results.Ok(await svc.EstimatesAsync(ct)))
            .WithAdminRead("AdminAiccEdit");

        // "Use a platform task": up to ten Writing tasks by id, task code or part of the title. Only id, code, title, profession, letter type and status are returned.
        w.MapGet("/assess/tasks", async (string? query, IAiccWrAssessService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.FindTasksAsync(query, ct) }))
            .WithAdminRead("AdminAiccEdit");

        // The letter type and profession the platform would choose for this text. Pure and free: no model call, nothing stored.
        w.MapPost("/assess/detect", (DetectBody body, IAiccWrAssessService svc)
                => Results.Ok(svc.Detect(body.TaskText, body.CaseNotes, body.LetterText)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapPost("/assess", async (AiccWrAssessInput body, HttpContext http, IAiccWrAssessService svc, CancellationToken ct)
                => Results.Ok(await svc.StartAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapGet("/assess", async (int? take, IAiccWrAssessService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(take ?? 30, ct) }))
            .WithAdminRead("AdminAiccReview");

        w.MapGet("/assess/{id}", async (string id, IAiccWrAssessService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        w.MapGet("/assess/{id}/report", async (string id, string? format, IAiccWrAssessService svc, CancellationToken ct) =>
            {
                var file = await svc.ReportAsync(id, format ?? "pdf", ct);
                return Results.File(file.Bytes, file.ContentType, file.FileName);
            })
            .WithAdminRead("AdminAiccReview");

        w.MapDelete("/assess/{id}", async (string id, HttpContext http, IAiccWrAssessService svc, CancellationToken ct) =>
            {
                await svc.DeleteAsync(id, AiccActor.FromPrincipal(http.User), ct);
                return Results.NoContent();
            })
            .WithAdminWrite("AdminAiccEdit");

        // Approved correction examples (AT-W10): never a rule
        w.MapGet("/examples", async (string? profession, string? letterType, string? status, int? take, IAiccWrExampleService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(profession, letterType, status, take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        w.MapPost("/examples", async (AiccWrSaveExampleRequest body, HttpContext http, IAiccWrExampleService svc, CancellationToken ct)
                => Results.Ok(await svc.SaveAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapPost("/examples/{id}/promotion-note", async (string id, NoteBody body, HttpContext http, IAiccWrExampleService svc, CancellationToken ct)
                => Results.Ok(await svc.AddPromotionNoteAsync(id, body.Note, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        w.MapPost("/examples/{id}/approve", async (string id, HttpContext http, IAiccWrExampleService svc, CancellationToken ct)
                => Results.Ok(await svc.ApproveAsync(id, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        w.MapPost("/examples/{id}/retire", async (string id, ReasonBody body, HttpContext http, IAiccWrExampleService svc, CancellationToken ct)
                => Results.Ok(await svc.RetireAsync(id, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        return g;
    }
}
