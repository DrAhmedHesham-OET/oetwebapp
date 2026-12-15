using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Listening;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin endpoints for the Listening authoring + publish-gate surface.
///
/// Mirrors the Reading pattern (<c>ReadingAuthoringAdminEndpoints</c>):
///
///   GET  /v1/admin/papers/{id}/listening/structure   — load authored 42-item map
///   PUT  /v1/admin/papers/{id}/listening/structure   — replace authored 42-item map
///   GET  /v1/admin/papers/{id}/listening/validate    — publish-gate report
///   GET  /v1/admin/papers/{id}/listening/preview-structure — answer-key-free preview
///
/// All routes require <c>AdminContentWrite</c>. Structure/extract writes remain
/// JSON-compatible for admin editing and can be projected into the relational
/// Listening tables through the backfill endpoint. Authored learner attempts
/// prefer relational rows when present and keep JSON fallback for migration.
/// </summary>
public static class ListeningAuthoringAdminEndpoints
{
    public sealed record ReplaceStructureBody(IReadOnlyList<ListeningAuthoredQuestion> Questions);
    public sealed record ReplaceExtractsBody(IReadOnlyList<ListeningAuthoredExtract> Extracts);
    public sealed record AcceptedVariantAuditEntry(
        string QuestionId,
        string Id,
        string ActorId,
        string ActorName,
        DateTimeOffset OccurredAt,
        string Reason);

    /// <summary>WS5: import body — a spec §19 manifest plus the replace toggle.</summary>
    public sealed record ImportManifestBody(bool ReplaceExisting, ListeningStructureManifest Manifest);

    /// <summary>Optional reason when rejecting an AI extraction draft.</summary>
    public sealed record RejectExtractionBody(string? Reason);

    /// <summary>Body for creating Part A answer-key slots to match the authored gaps.</summary>
    public sealed record EnsurePartASlotsBody(string Code, int Count);

    public sealed record TranscriptSegmentDto(int StartMs, int EndMs, string SpeakerId, string Text);
    public sealed record ReplaceTranscriptBody(IReadOnlyList<TranscriptSegmentDto> Segments);

    // OCR/AI provider failures can carry the upstream response body, so the real
    // cause goes to the server log (ApiErrorResult.Exception), not the response.
    private const string ExtractFailedHint =
        "Check the OCR and AI provider rows in Admin > AI Providers; the server log has the provider error for this correlation id.";

    /// <summary>
    /// Validates the If-Match header against the paper's RowVersion.
    /// Returns a 412 Precondition Failed result if they don't match, or null to proceed.
    /// Accepts the weak form W/"n": the gzip reverse proxy weakens our own strong ETag in transit,
    /// so clients echo W/"n" back and a strict parse would 412 every edit.
    /// </summary>
    internal static IResult? CheckIfMatch(HttpContext http, ContentPaper paper)
    {
        var ifMatch = http.Request.Headers.IfMatch.FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(ifMatch)) return null;
        if (ifMatch.StartsWith("W/", StringComparison.Ordinal)) ifMatch = ifMatch[2..];
        if (!int.TryParse(ifMatch.Trim('"'), out var clientVersion)
            || clientVersion != paper.RowVersion)
        {
            return Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        }
        return null;
    }

    /// <summary>Sets the ETag response header to the paper's current RowVersion.</summary>
    private static void SetETag(HttpContext http, ContentPaper paper)
    {
        http.Response.Headers.ETag = $"\"{paper.RowVersion}\"";
    }

    /// <summary>
    /// H2: Published papers require AdminContentPublish (or system_admin) for any mutation.
    /// Returns a Forbid result when the paper is Published and the caller lacks permission.
    /// Returns null when the caller is allowed to proceed.
    /// </summary>
    private static IResult? EnforcePublishGate(ContentPaper paper, HttpContext http)
    {
        if (paper.Status != ContentStatus.Published) return null;
        var perms = http.User.FindFirstValue(AuthTokenService.AdminPermissionsClaimType);
        if (AdminPermissionEvaluator.HasAny(perms, AdminPermissions.ContentPublish, AdminPermissions.SystemAdmin))
            return null;
        return Results.Forbid();
    }

    private static IResult? EnforceQuestionValidationPublishPermission(HttpContext http, bool promotingToPublished)
    {
        if (!promotingToPublished) return null;
        var perms = http.User.FindFirstValue(AuthTokenService.AdminPermissionsClaimType);
        return AdminPermissionEvaluator.HasAny(
            perms,
            AdminPermissions.ContentPublish,
            AdminPermissions.ContentPublisherApproval,
            AdminPermissions.SystemAdmin)
            ? null
            : Results.Forbid();
    }

    public static IEndpointRouteBuilder MapListeningAuthoringAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/papers/{paperId}/listening")
            .RequireAuthorization("AdminContentWrite")
            .RequireRateLimiting("PerUserWrite");

        group.MapGet("/validate", async (
            string paperId,
            IListeningStructureService svc,
            CancellationToken ct) =>
        {
            var report = await svc.ValidatePaperAsync(paperId, ct);
            return Results.Ok(report);
        });

        // Part B/C source-stem recovery
        // Restores the printed question above each Part B/C item from the
        // paper's own question-paper text. Needed because migration
        // 20261128000000 replaced every sentinel stem with one generic heading
        // and 20261129000000 then blanked it, leaving candidates with three
        // options and no question. The normal authoring routes refuse to write
        // a paper that already has learner attempts, which is every affected
        // paper, so recovery has its own route. It can only FILL an unreadable
        // stem or option from source — it never edits an answer key, an
        // option's correctness, or question numbering.
        group.MapGet("/part-bc/source-audit", async (
            string paperId,
            IListeningPartBCSourceRecoveryService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.RecoverPaperAsync(paperId, dryRun: true, adminId: "system:audit", ct)));

        group.MapPost("/part-bc/recover-source", async (
            string paperId,
            bool? dryRun,
            IListeningPartBCSourceRecoveryService svc,
            IListeningStructureService structure,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var report = await svc.RecoverPaperAsync(paperId, dryRun ?? false, adminId, ct);
            // Surface the publish gate alongside the recovery result so an
            // operator sees immediately whether anything still blocks the paper.
            var validation = await structure.ValidatePaperAsync(paperId, ct);
            return Results.Ok(new { recovery = report, validation });
        });


        // Section 12: candidate preview must be projected without the answer
        // key. The marking preview continues to use the admin structure route,
        // which is permission-protected and intentionally carries answers.
        group.MapGet("/preview-structure", async (
            string paperId,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .Where(p => p.Id == paperId)
                .Select(p => new { p.Id, p.Title, p.SubtestCode, p.EstimatedDurationMinutes })
                .FirstOrDefaultAsync(ct);
            if (paper is null) return Results.NotFound();

            var questionPaperAssets = await db.ContentPaperAssets.AsNoTracking()
                .Where(asset => asset.PaperId == paperId
                    && asset.Role == PaperAssetRole.QuestionPaper
                    && asset.IsPrimary
                    && asset.MediaAsset != null
                    && asset.MediaAsset.Status == MediaAssetStatus.Ready)
                .Include(asset => asset.MediaAsset)
                .OrderBy(asset => asset.DisplayOrder)
                .ThenBy(asset => asset.Part)
                .Select(asset => new
                {
                    asset.Id,
                    asset.Part,
                    title = asset.Title ?? asset.MediaAsset!.OriginalFilename,
                    downloadPath = $"/v1/media/{asset.MediaAssetId}/content",
                })
                .ToListAsync(ct);

            var audioAssets = await db.ContentPaperAssets.AsNoTracking()
                .Where(asset => asset.PaperId == paperId
                    && asset.Role == PaperAssetRole.Audio
                    && asset.IsPrimary
                    && asset.MediaAsset != null
                    && asset.MediaAsset.Status == MediaAssetStatus.Ready)
                .Include(asset => asset.MediaAsset)
                .OrderBy(asset => asset.DisplayOrder)
                .ThenBy(asset => asset.Part)
                .Select(asset => new
                {
                    asset.Id,
                    asset.Part,
                    title = asset.Title ?? asset.MediaAsset!.OriginalFilename,
                    durationSeconds = asset.MediaAsset!.DurationSeconds,
                    downloadPath = $"/v1/media/{asset.MediaAssetId}/content",
                })
                .ToListAsync(ct);

            var structure = await svc.GetStructureAsync(paperId, ct);
            var extracts = await svc.GetExtractsAsync(paperId, ct);
            return Results.Ok(new
            {
                paper = new
                {
                    paper.Id,
                    paper.Title,
                    paper.SubtestCode,
                    paper.EstimatedDurationMinutes,
                    questionPaperAssets,
                    audioAssets,
                },
                counts = structure.Counts,
                // Learner-safe extract metadata lets authors verify the
                // candidate-facing context, speakers, and timing without
                // exposing answer keys, variants, rationales, or distractors.
                extracts = extracts.Select(extract => new
                {
                    extract.PartCode,
                    extract.DisplayOrder,
                    extract.Kind,
                    extract.Title,
                    extract.AccentCode,
                    speakers = extract.Speakers.Select(speaker => new
                    {
                        speaker.Role,
                        speaker.Gender,
                        speaker.Accent,
                    }),
                    extract.AudioStartMs,
                    extract.AudioEndMs,
                    extract.TimeLimitSeconds,
                    extract.ContextIntro,
                }),
                questions = structure.Questions.Select(q => new
                {
                    q.Id,
                    q.Number,
                    q.PartCode,
                    q.Type,
                    q.Stem,
                    options = q.Options ?? Array.Empty<string>(),
                    q.Points,
                }),
            });
        });

        group.MapGet("/structure", async (
            string paperId,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is not null) SetETag(http, paper);
            var doc = await svc.GetStructureAsync(paperId, ct);
            return Results.Ok(doc);
        });

        // Section 12: accepted typed-answer variants must expose the audit
        // actor, time, and reason in the authoring UI. Project only those
        // fields; the stored before/after snapshots can contain answer keys.
        group.MapGet("/accepted-variant-history", async (
            string paperId,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var structure = await svc.GetStructureAsync(paperId, ct);
            var questionIds = structure.Questions.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);
            if (questionIds.Count == 0) return Results.Ok(Array.Empty<AcceptedVariantAuditEntry>());

            var events = await db.AuditEvents.AsNoTracking()
                .Where(e => e.ResourceType == "ListeningQuestion"
                    && e.Action == "listening.question.patch"
                    && e.ResourceId != null
                    && questionIds.Contains(e.ResourceId))
                .OrderByDescending(e => e.OccurredAt)
                .Take(200)
                .ToListAsync(ct);

            var history = events
                .Select(e =>
                {
                    var reason = TryReadAcceptedVariantReason(e.Details, paperId);
                    return reason is null
                        ? null
                        : new AcceptedVariantAuditEntry(
                            e.ResourceId!, e.Id, e.ActorId, e.ActorName, e.OccurredAt, reason);
                })
                .Where(entry => entry is not null)
                .Select(entry => entry!)
                .ToArray();

            return Results.Ok(history);
        });

        group.MapPut("/structure", async (
            string paperId,
            ReplaceStructureBody body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;

            var current = await svc.GetStructureAsync(paperId, ct);
            var currentById = current.Questions.ToDictionary(q => q.Id, StringComparer.OrdinalIgnoreCase);
            var promotesQuestion = (body?.Questions ?? []).Any(q =>
                string.Equals(q.ValidationStatus, "published", StringComparison.OrdinalIgnoreCase)
                && (!currentById.TryGetValue(q.Id, out var existing)
                    || !string.Equals(existing.ValidationStatus, "published", StringComparison.OrdinalIgnoreCase)));
            var validationForbidden = EnforceQuestionValidationPublishPermission(http, promotesQuestion);
            if (validationForbidden is not null) return validationForbidden;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var doc = await svc.ReplaceStructureAsync(paperId, body.Questions ?? [], adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(doc);
        });

        // Gap B6: per-question PATCH. Mutates only fields explicitly supplied
        // in the body; null fields are left untouched. Returns the full
        // re-tallied structure so the admin UI can refresh in one round trip.
        group.MapPatch("/structure/{questionId}", async (
            string paperId,
            string questionId,
            ListeningQuestionPatch body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;

            var validationForbidden = EnforceQuestionValidationPublishPermission(
                http,
                string.Equals(body?.ValidationStatus, "published", StringComparison.OrdinalIgnoreCase));
            if (validationForbidden is not null) return validationForbidden;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var doc = await svc.PatchQuestionAsync(paperId, questionId, body ?? new(), adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(doc);
        });

        // Phase 5 tail: admin CRUD for paper-level extract metadata
        // (accent / speakers / audio window / extract title). Persisted under
        // ContentPaper.ExtractedTextJson["listeningExtracts"] so it ships
        // additively next to the questions blob.
        group.MapGet("/extracts", async (
            string paperId,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is not null) SetETag(http, paper);
            var doc = await svc.GetExtractsAsync(paperId, ct);
            return Results.Ok(new { extracts = doc });
        });

        group.MapPut("/extracts", async (
            string paperId,
            ReplaceExtractsBody body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var doc = await svc.ReplaceExtractsAsync(paperId, body.Extracts ?? [], adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(new { extracts = doc });
        });

        // Gap B6: per-extract PATCH. The extractCode segment is one of the
        // canonical part codes (A1 | A2 | B | C1 | C2). Mutates only fields
        // explicitly supplied in the body.
        group.MapPatch("/extracts/{extractCode}", async (
            string paperId,
            string extractCode,
            ListeningExtractPatch body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var doc = await svc.PatchExtractAsync(paperId, extractCode, body ?? new(), adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(new { extracts = doc });
        });

        // Part A AI-assisted data entry (Mistral OCR + Claude)
        //
        // POST   .../listening/extract — OCR the uploaded QuestionPaper +
        //        AnswerKey PDFs and stage a Pending draft (synchronous; ~20-40s).
        // GET    .../listening/extractions — list Pending drafts.
        // POST   .../listening/extractions/{draftId}/approve — import the
        //        proposed manifest via the same validated path as a manual edit.
        // POST   .../listening/extractions/{draftId}/reject — discard the draft.
        // Same AdminContentWrite auth as the group; approve is publish-gated.
        // Drafts are NEVER auto-published.
        group.MapPost("/extract", async (
            string paperId,
            IListeningPartAExtractionService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            try
            {
                var result = await svc.ExtractAsync(paperId, adminId, ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(502, "listening_extract_failed", "Listening AI extraction failed.", SupportHint: ExtractFailedHint) { Exception = ex };
            }
        });

        // POST .../listening/part-a/import — one-click "AI import": OCR an
        // AD-HOC uploaded question-paper (+ optional answer-key) file and return
        // the projected draft detail so the editor can be pre-filled for review.
        // Uses HttpRequest.ReadFormAsync (not IFormFile binding) so no
        // antiforgery token is required for this admin-authenticated upload.
        group.MapPost("/part-a/import", async (
            string paperId,
            HttpRequest request,
            IListeningPartAExtractionService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return new ApiErrorResult(415, "listening_import_bad_content_type", "Expected multipart/form-data with a question-paper file.");

            var form = await request.ReadFormAsync(ct);
            var questionFile = form.Files.GetFile("questionPaper") ?? form.Files.GetFile("file");
            var answerFile = form.Files.GetFile("answerKey");
            if (questionFile is null || questionFile.Length == 0)
                return new ApiErrorResult(400, "listening_import_missing_file", "Upload a question-paper PDF or image (field 'questionPaper').");

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            try
            {
                byte[] qBytes;
                await using (var qs = questionFile.OpenReadStream())
                using (var ms = new MemoryStream())
                {
                    await qs.CopyToAsync(ms, ct);
                    qBytes = ms.ToArray();
                }

                byte[]? aBytes = null;
                string? aMime = null;
                if (answerFile is { Length: > 0 })
                {
                    await using var as_ = answerFile.OpenReadStream();
                    using var ms2 = new MemoryStream();
                    await as_.CopyToAsync(ms2, ct);
                    aBytes = ms2.ToArray();
                    aMime = answerFile.ContentType;
                }

                var detail = await svc.ExtractFromUploadAsync(
                    paperId, qBytes, questionFile.ContentType, aBytes, aMime, adminId, ct);
                return Results.Ok(detail);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(502, "listening_extract_failed", "Listening AI extraction failed.", SupportHint: ExtractFailedHint) { Exception = ex };
            }
        });

        // POST .../listening/part-bc/import — one-click "AI extraction" for Part B
        // or Part C: OCR the AD-HOC uploaded question paper(s) + answer-key file and
        // return the projected per-question correct option (A/B/C) + rationale for
        // the admin to review then Save. Part C uploads two question docs (C1 + C2).
        // Uses HttpRequest.ReadFormAsync (not IFormFile binding) so no antiforgery
        // token is required for this admin-authenticated upload.
        group.MapPost("/part-bc/import", async (
            string paperId,
            HttpRequest request,
            IListeningPartBCExtractionService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return new ApiErrorResult(415, "listening_partbc_bad_content_type", "Expected multipart/form-data with question paper + answer-key files.");

            var form = await request.ReadFormAsync(ct);
            var part = (form["part"].ToString() ?? string.Empty).Trim().ToUpperInvariant();
            if (part != "B" && part != "C")
                return new ApiErrorResult(400, "listening_partbc_invalid_part", "Field 'part' must be 'B' or 'C'.");

            var questionFile = form.Files.GetFile("questionPaper");
            var questionFile2 = form.Files.GetFile("questionPaper2"); // optional — Part C2
            var answerFile = form.Files.GetFile("answerKey");
            if (questionFile is null || questionFile.Length == 0)
                return new ApiErrorResult(400, "listening_partbc_missing_file", "Upload the question-paper PDF or image (field 'questionPaper').");
            if (answerFile is null || answerFile.Length == 0)
                return new ApiErrorResult(400, "listening_partbc_missing_answer_key", "Upload the answer-key PDF (field 'answerKey').");

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            try
            {
                async Task<(byte[] Bytes, string Mime)> ReadAsync(IFormFile f)
                {
                    await using var s = f.OpenReadStream();
                    using var ms = new MemoryStream();
                    await s.CopyToAsync(ms, ct);
                    return (ms.ToArray(), f.ContentType);
                }

                var questionDocs = new List<(byte[] Bytes, string Mime)> { await ReadAsync(questionFile) };
                if (questionFile2 is { Length: > 0 }) questionDocs.Add(await ReadAsync(questionFile2));
                var (answerBytes, answerMime) = await ReadAsync(answerFile);

                var result = await svc.ExtractFromUploadAsync(paperId, part, questionDocs, answerBytes, answerMime, adminId, ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(502, "listening_extract_failed", "Listening AI extraction failed.", SupportHint: ExtractFailedHint) { Exception = ex };
            }
        });

        // POST .../listening/part-a/ensure-slots — create answer-key question
        // slots (A1 → Q1..12, A2 → Q13..24) matching the authored gap count, so
        // the answer-key column populates for manual authoring. Publish-gated.
        group.MapPost("/part-a/ensure-slots", async (
            string paperId,
            EnsurePartASlotsBody body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var structure = await svc.EnsurePartASlotsAsync(paperId, body.Code, body.Count, adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(structure);
        });

        group.MapGet("/extractions", async (
            string paperId,
            IListeningPartAExtractionService svc,
            CancellationToken ct) =>
        {
            var drafts = await svc.ListPendingAsync(paperId, ct);
            return Results.Ok(new { drafts });
        });

        group.MapGet("/extractions/{draftId}", async (
            string paperId,
            string draftId,
            IListeningPartAExtractionService svc,
            CancellationToken ct) =>
        {
            var detail = await svc.GetDraftAsync(paperId, draftId, ct);
            return Results.Ok(detail);
        });

        group.MapPost("/extractions/{draftId}/approve", async (
            string paperId,
            string draftId,
            IListeningPartAExtractionService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var result = await svc.ApproveAsync(paperId, draftId, adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            return Results.Ok(new { draftId = result.DraftId, structure = result.Import.Structure, report = result.Import.Report });
        });

        group.MapPost("/extractions/{draftId}/reject", async (
            string paperId,
            string draftId,
            RejectExtractionBody? body,
            IListeningPartAExtractionService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            await svc.RejectAsync(paperId, draftId, adminId, body?.Reason, ct);
            return Results.Ok(new { ok = true });
        });

        // WS5: spec §19 manifest import / export
        //
        // GET  /v1/admin/papers/{id}/listening/manifest — export the current
        //      authored structure + extracts as a §19 manifest (round-trips).
        // POST /v1/admin/papers/{id}/listening/manifest — import a complete
        //      Listening test from a §19 manifest. Reuses the same auth
        //      (AdminContentWrite) + rate-limit (PerUserWrite) + publish-gate +
        //      If-Match helpers as the structure/extracts routes. Validation
        //      failures map to 400; learner-attempt / already-authored conflicts
        //      map to 409. Mirrors ReadingAuthoringAdminEndpoints' /manifest pair.
        group.MapGet("/manifest", async (
            string paperId,
            IListeningAuthoringService svc,
            CancellationToken ct) =>
        {
            var manifest = await svc.ExportManifestAsync(paperId, ct);
            return Results.Ok(manifest);
        });

        group.MapPost("/manifest", async (
            string paperId,
            ImportManifestBody body,
            IListeningAuthoringService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (body?.Manifest is null)
                return new ApiErrorResult(400, "listening_manifest_required", "Request body must contain a manifest.");

            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            try
            {
                var result = await svc.ImportManifestAsync(paperId, body.Manifest, body.ReplaceExisting, adminId, ct);
                await db.Entry(paper).ReloadAsync(ct);
                SetETag(http, paper);
                return Results.Ok(new { structure = result.Structure, report = result.Report });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "listening_manifest_import_rejected", ApiErrorResult.SafeMessage(ex, "The manifest could not be imported.")) { Exception = ex };
            }
        });

        // Transcript Segment CRUD

        group.MapGet("/extracts/{extractId}/transcript", async (
            string paperId,
            string extractId,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var extract = await db.ListeningExtracts
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == extractId, ct);
            if (extract is null)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} not found.");

            // Validate extract belongs to this paper via part → paper linkage.
            var part = await db.ListeningParts
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == extract.ListeningPartId, ct);
            if (part is null || part.PaperId != paperId)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} does not belong to paper {paperId}.");

            var segments = System.Text.Json.JsonSerializer
                .Deserialize<List<TranscriptSegmentDto>>(
                    extract.TranscriptSegmentsJson,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    }) ?? [];

            return Results.Ok(new { extractId, segments });
        })
        .WithName("GetListeningExtractTranscript")
        .WithSummary("Return deserialized transcript segments for a listening extract.");

        group.MapPut("/extracts/{extractId}/transcript", async (
            string paperId,
            string extractId,
            ReplaceTranscriptBody body,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            // Validate paper exists and enforce publish gate (tracked for RowVersion).
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;

            // Concurrency check via If-Match header.
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;

            var extract = await db.ListeningExtracts
                .FirstOrDefaultAsync(e => e.Id == extractId, ct);
            if (extract is null)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} not found.");

            // Validate extract belongs to this paper via part → paper linkage.
            var part = await db.ListeningParts
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == extract.ListeningPartId, ct);
            if (part is null || part.PaperId != paperId)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} does not belong to paper {paperId}.");

            // Validate each segment.
            if (body.Segments is null || body.Segments.Count == 0)
                return new ApiErrorResult(400, "invalid_segments", "Segments array must contain at least one entry.");

            for (var i = 0; i < body.Segments.Count; i++)
            {
                var seg = body.Segments[i];
                if (seg.StartMs < 0)
                    return new ApiErrorResult(400, "invalid_segment", $"Segment[{i}]: startMs must be >= 0.");
                if (seg.StartMs >= seg.EndMs)
                    return new ApiErrorResult(400, "invalid_segment", $"Segment[{i}]: startMs must be less than endMs.");
                if (string.IsNullOrWhiteSpace(seg.Text))
                    return new ApiErrorResult(400, "invalid_segment", $"Segment[{i}]: text must not be empty.");
                if (string.IsNullOrWhiteSpace(seg.SpeakerId))
                    return new ApiErrorResult(400, "invalid_segment", $"Segment[{i}]: speakerId must not be empty.");
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

            extract.TranscriptSegmentsJson = System.Text.Json.JsonSerializer.Serialize(
                body.Segments,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                });

            paper.RowVersion++;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = adminId,
                ActorName = adminId,
                Action = "listening.transcript.updated",
                ResourceType = "ListeningExtract",
                ResourceId = extractId,
                Details = $"segmentCount={body.Segments.Count}",
            });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                return new ApiErrorResult(409, "listening_paper_concurrent_update", "Another user modified this paper. Reload and retry.") { Exception = ex };
            }

            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);

            var saved = System.Text.Json.JsonSerializer
                .Deserialize<List<TranscriptSegmentDto>>(
                    extract.TranscriptSegmentsJson,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    }) ?? [];

            return Results.Ok(new { extractId, segments = saved });
        })
        .WithName("ReplaceListeningExtractTranscript")
        .WithSummary("Replace transcript segments for a listening extract.");

        // TTS synthesis. Enqueues a ListeningTtsJob so the background worker
        // (ListeningTtsJobWorker) reads the extract's transcript segments and
        // synthesises audio asynchronously via whichever provider is registered
        // in Program.cs. The endpoint returns 202 Accepted with the job ID
        // immediately; the client polls
        // GET /v1/admin/papers/{id}/listening/extracts/{eid}/synthesize/{jobId}.
        group.MapPost("/extracts/{extractId}/synthesize", async (
            string paperId,
            string extractId,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            // H2: Published papers require AdminContentPublish for mutations
            var paper = await db.ContentPapers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

            // Validate extract belongs to this paper via part → paper linkage.
            var extract = await db.ListeningExtracts
                .FirstOrDefaultAsync(e => e.Id == extractId, ct);
            if (extract is null)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} not found.");

            var ttsPart = await db.ListeningParts.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == extract.ListeningPartId, ct);
            if (ttsPart is null || ttsPart.PaperId != paperId)
                return new ApiErrorResult(404, "listening_extract_not_found", $"Extract {extractId} does not belong to paper {paperId}.");

            var job = new ListeningTtsJob
            {
                Id          = Guid.NewGuid().ToString("N"),
                ExtractId   = extractId,
                RequestedBy = adminId,
                Status      = ListeningTtsJobStatus.Pending,
                CreatedAt   = DateTimeOffset.UtcNow,
                UpdatedAt   = DateTimeOffset.UtcNow,
            };
            db.ListeningTtsJobs.Add(job);
            await db.SaveChangesAsync(ct);

            return Results.Accepted($"/v1/admin/papers/{paperId}/listening/extracts/{extractId}/synthesize/{job.Id}",
                new { jobId = job.Id, status = "queued", extractId });
        })
        .WithName("SynthesizeListeningExtract")
        .WithSummary("Enqueue background TTS synthesis for an extract. Returns 202 Accepted with jobId.");

        // Poll a TTS job status.
        group.MapGet("/extracts/{extractId}/synthesize/{jobId}", async (
            string paperId,
            string extractId,
            string jobId,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var job = await db.ListeningTtsJobs
                .FirstOrDefaultAsync(j => j.Id == jobId && j.ExtractId == extractId, ct);
            if (job is null)
                return new ApiErrorResult(404, "tts_job_not_found", "TTS job not found.");

            return Results.Ok(new
            {
                jobId      = job.Id,
                status     = job.Status.ToString().ToLowerInvariant(),
                retryCount = job.RetryCount,
                error      = job.ErrorMessage,
                updatedAt  = job.UpdatedAt,
            });
        })
        .WithName("GetListeningTtsJobStatus")
        .WithSummary("Poll TTS synthesis job status.");

        // Bulk validate (not scoped to a single paperId)
        app.MapPost("/v1/admin/papers/listening/bulk-validate", async (
            BulkValidateRequest body,
            IListeningStructureService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (body.PaperIds is null || body.PaperIds.Count == 0)
                return new ApiErrorResult(400, "empty_paper_ids", "At least one paperId is required.");
            if (body.PaperIds.Count > 50)
                return new ApiErrorResult(400, "too_many_paper_ids", "Maximum 50 paper IDs per request.");

            var papers = await db.ContentPapers.AsNoTracking()
                .Where(p => body.PaperIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);

            var results = new List<BulkValidateResult>(body.PaperIds.Count);
            foreach (var paperId in body.PaperIds)
            {
                if (!papers.TryGetValue(paperId, out var paper))
                {
                    results.Add(new BulkValidateResult(paperId, null, "Unknown", false, ["Paper not found"]));
                    continue;
                }

                try
                {
                    var report = await svc.ValidatePaperAsync(paperId, ct);
                    results.Add(new BulkValidateResult(
                        paperId,
                        paper.Title,
                        paper.Status.ToString(),
                        report.IsPublishReady,
                        report.Issues.Select(i => i.Message).ToList()));
                }
                catch
                {
                    results.Add(new BulkValidateResult(paperId, paper.Title, paper.Status.ToString(), false, ["Validation failed unexpectedly"]));
                }
            }

            var ready = results.Count(r => r.IsPublishReady);
            var response = new BulkValidateResponse(
                results,
                new BulkValidateSummary(results.Count, ready, results.Count - ready));
            return Results.Ok(response);
        })
        .WithAdminWrite("AdminContentRead")
        .WithName("BulkValidateListeningPapers")
        .WithSummary("Validate multiple papers for publish readiness.");

        // QA: STT-transcribe an uploaded audio window
        //
        // Powers the Listening audio-boundary audit (scripts/listening/
        // fix-audio-boundaries.mjs): Extract Two cue detection needs a
        // segment-timed transcript of an arbitrary window, and the STT
        // credential only resolves inside the app (Admin → AI Providers →
        // whisper-asr, or Speaking:Whisper runtime settings). Writes the
        // upload into IFileStorage, runs the SAME ISpeakingTranscriptionProvider
        // the Speaking pipeline uses, and returns its segments — never any
        // credential material. AdminContentWrite because each call spends
        // provider budget.
        app.MapPost("/v1/admin/listening/qa/transcribe", async (
            HttpRequest request,
            OetLearner.Api.Services.Content.IFileStorage storage,
            OetLearner.Api.Services.Speaking.ISpeakingTranscriptionProvider stt,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return new ApiErrorResult(415, "listening_qa_bad_content_type", "Expected multipart/form-data with an 'audio' file.");

            var form = await request.ReadFormAsync(ct);
            var audio = form.Files.GetFile("audio") ?? form.Files.GetFile("file");
            if (audio is null || audio.Length == 0)
                return new ApiErrorResult(400, "listening_qa_missing_file", "Upload an audio window (field 'audio').");
            if (audio.Length > 25 * 1024 * 1024)
                return new ApiErrorResult(400, "listening_qa_too_large", "Audio window exceeds the 25 MB STT limit.");

            var key = $"qa/cuescan/{Guid.NewGuid():N}{Path.GetExtension(audio.FileName)}";
            await using (var source = audio.OpenReadStream())
            {
                await storage.WriteAsync(key, source, ct);
            }

            try
            {
                var language = form["language"].ToString();
                var result = await stt.TranscribeAsync(key, language.Length >= 2 ? language[..2] : "en", ct);
                if (string.Equals(result.Provider, "mock", StringComparison.OrdinalIgnoreCase))
                    return new ApiErrorResult(503, "listening_qa_stt_unconfigured", "Speech-to-text is not configured (mock provider active).");
                return Results.Ok(new
                {
                    provider = result.Provider,
                    language = result.Language,
                    model = result.Model,
                    wordCount = result.WordCount,
                    meanConfidence = result.MeanConfidence,
                    segments = JsonSerializer.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(result.SegmentsJson) ? "[]" : result.SegmentsJson),
                });
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(502, "listening_qa_transcribe_failed", ApiErrorResult.SafeMessage(ex, "Speech-to-text transcription failed.")) { Exception = ex };
            }
        })
        .RequireAuthorization("AdminContentWrite")
        .RequireRateLimiting("PerUserWrite")
        .WithName("QaTranscribeListeningWindow")
        .WithSummary("Transcribe an uploaded audio window through the platform speech-to-text provider (QA tooling).");

        // WS4: Admin Sequence Builder
        //
        // Optional explicit exam-sequence (ordered FSM phases + per-phase
        // window durations) authored per paper. Consumed by the session FSM
        // when present; absent ⇒ derived canonical fallback (byte-identical to
        // the prior policy-only timing). Reuses the same auth / rate-limit /
        // publish-gate / If-Match helpers as the structure routes.
        var seqGroup = app.MapGroup("/v1/admin/papers/{paperId}/listening/sequence")
            .RequireAuthorization("AdminContentWrite")
            .RequireRateLimiting("PerUserWrite");

        seqGroup.MapGet("", async (
            string paperId,
            ListeningSequenceService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            SetETag(http, paper);
            var sequence = await svc.GetAsync(paperId, ct);
            return Results.Ok(new { sequence, isAuthored = sequence is not null });
        });

        seqGroup.MapPut("", async (
            string paperId,
            ListeningSequence body,
            ListeningSequenceService svc,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (body?.Items is null)
                return new ApiErrorResult(400, "listening_sequence_missing_body", "Request body must contain an items array.");
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var forbidden = EnforcePublishGate(paper, http);
            if (forbidden is not null) return forbidden;
            var conflict = CheckIfMatch(http, paper);
            if (conflict is not null) return conflict;

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var report = await svc.ReplaceAsync(paperId, body, adminId, ct);
            await db.Entry(paper).ReloadAsync(ct);
            SetETag(http, paper);
            var sequence = await svc.GetAsync(paperId, ct);
            return Results.Ok(new { sequence, report });
        });

        // Returns the canonical sequence derived from the effective policy for
        // the requested mode (default Exam). Powers the "Reset to canonical"
        // affordance in the builder UI. Read-only — does not persist.
        seqGroup.MapPost("/derive", async (
            string paperId,
            string? mode,
            ListeningSequenceService svc,
            ListeningModePolicyResolver modes,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();

            var policyRow = await db.ListeningPolicies.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == "global", ct);
            var policy = ListeningPolicyResolver.Resolve(policyRow, null);
            var attemptMode = Enum.TryParse<ListeningAttemptMode>(mode, ignoreCase: true, out var m)
                ? m
                : ListeningAttemptMode.Exam;
            var modePolicy = modes.For(attemptMode);

            var sequence = svc.DeriveFromPolicy(policy, modePolicy);
            return Results.Ok(new { sequence, mode = modePolicy.Mode });
        });

        // Validates a candidate sequence against the paper's authored structure
        // (1:1 phase mapping, audio-extract resolution, 42-question coverage)
        // without persisting it. Powers the live validation banner.
        seqGroup.MapPost("/validate", async (
            string paperId,
            ListeningSequence body,
            ListeningSequenceService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (body?.Items is null)
                return new ApiErrorResult(400, "listening_sequence_missing_body", "Request body must contain an items array.");
            var paper = await db.ContentPapers.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == paperId, ct);
            if (paper is null) return Results.NotFound();
            var report = await svc.ValidateForPaperAsync(paperId, body, ct);
            return Results.Ok(report);
        });

        // Fleet-wide Part B/C source recovery
        // The per-paper routes above are keyed on {paperId}; these sweep the
        // whole Listening catalogue in one call. Restoring ~46 Atlas/Nova papers
        // one at a time is exactly the kind of manual loop that leaves a gap,
        // so the sweep is the intended way to run the repair.
        var fleet = app.MapGroup("/v1/admin/listening/part-bc")
            .RequireAuthorization("AdminContentWrite")
            .RequireRateLimiting("PerUserWrite");

        fleet.MapGet("/source-audit", async (
            bool? publishedOnly,
            IListeningPartBCSourceRecoveryService svc,
            CancellationToken ct) =>
        {
            var reports = await svc.AuditAllAsync(publishedOnly ?? true, ct);
            return Results.Ok(new
            {
                papersScanned = reports.Count,
                papersNeedingManualEntry = reports.Count(r => r.Unrecoverable > 0),
                papersWithoutSourceText = reports.Count(r => !r.SourceTextAvailable && r.PartBCQuestionCount > 0),
                totalRecoverable = reports.Sum(r => r.Recovered),
                totalUnrecoverable = reports.Sum(r => r.Unrecoverable),
                papers = reports,
            });
        });

        fleet.MapPost("/recover-source", async (
            bool? publishedOnly,
            bool? dryRun,
            IListeningPartBCSourceRecoveryService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var report = await svc.RecoverAllAsync(publishedOnly ?? true, dryRun ?? false, adminId, ct);
            return Results.Ok(report);
        });

        // Stray watermark letters in published Part B/C stems/options. The audit
        // writes nothing but a refreshed PDF-text cache; the repair writes ONLY
        // the "paperId:number" keys an operator approved from the audit.
        fleet.MapGet("/watermark-audit", async (
            IListeningPartBCSourceRecoveryService svc,
            CancellationToken ct) =>
            Results.Ok(await svc.RepairWatermarkResidueAsync(null, "system:audit", ct)));

        fleet.MapPost("/watermark-repair", async (
            ListeningPartBCWatermarkRepairRequest request,
            IListeningPartBCSourceRecoveryService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (request.Items is not { Count: > 0 })
            {
                throw ApiException.Validation("listening_watermark_repair_items_required",
                    "List the approved \"paperId:number\" items from /watermark-audit.");
            }
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            return Results.Ok(await svc.RepairWatermarkResidueAsync(request.Items, adminId, ct));
        });

        return app;
    }

    private static string? TryReadAcceptedVariantReason(string? details, string paperId)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try
        {
            using var document = JsonDocument.Parse(details);
            if (!document.RootElement.TryGetProperty("paperId", out var paperProperty)
                || paperProperty.ValueKind != JsonValueKind.String
                || !string.Equals(paperProperty.GetString(), paperId, StringComparison.Ordinal))
                return null;
            if (!document.RootElement.TryGetProperty("acceptedVariantChangeReason", out var property)
                || property.ValueKind != JsonValueKind.String)
                return null;

            var reason = property.GetString()?.Trim();
            return string.IsNullOrWhiteSpace(reason) ? null : reason;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Bulk validate DTOs
    public sealed record BulkValidateRequest(IReadOnlyList<string> PaperIds);
    public sealed record BulkValidateResult(string PaperId, string? Title, string Status, bool IsPublishReady, IReadOnlyList<string> Issues);
    public sealed record BulkValidateSummary(int Total, int Ready, int NotReady);
    public sealed record BulkValidateResponse(IReadOnlyList<BulkValidateResult> Results, BulkValidateSummary Summary);
    public sealed record ListeningPartBCWatermarkRepairRequest(IReadOnlyList<string>? Items);
}
