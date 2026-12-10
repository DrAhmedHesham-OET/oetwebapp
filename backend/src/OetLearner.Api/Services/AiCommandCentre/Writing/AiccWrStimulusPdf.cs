using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

// The learner-facing Stimulus PDF of a Writing Factory task (final engineer handoff 10 Dec 2026, W2). The factory made the learner task with structured case notes
// only, so a candidate had nothing to open or download. This renders the candidate case-notes sheet of the SAME approved version (no model answer, no line numbers,
// no hash or approver) and attaches it to the task made from that version: once, by content hash, never a duplicate, and never over a different PDF.

public sealed record AiccWrStimulusPdfResult(
    string ScenarioId, string MediaAssetId, string Sha256, int Pages, long SizeBytes, string Action, string SignOffBefore, string SignOffAfter, bool SignOffRebound);

public interface IAiccWrStimulusPdfService
{
    /// <summary>Attaches the version's candidate case-notes PDF to the learner task made from it. Super Admin only. Idempotent.</summary>
    Task<AiccWrStimulusPdfResult> AttachAsync(string versionId, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrStimulusPdfService(
    LearnerDbContext db, IAiccOetPdfService pdfs, IFileStorage storage, IOptions<StorageOptions> storageOptions, IAiccTransaction tx, IAiccAuditService audit)
    : IAiccWrStimulusPdfService
{
    /// <summary>The most A4 pages a learner's case-notes sheet may run to (owner handover W2).</summary>
    internal const int MaxPages = 2;

    public async Task<AiccWrStimulusPdfResult> AttachAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can attach the learner's case-notes PDF.");
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var link = await AiccWrLinks.FindAsync(db, versionId, ct)
                   ?? throw ApiException.Conflict("aicc_wr_not_prepared", "Create the learner task from this version first.");
        if (!Guid.TryParse(AiccWrLinks.Read(link).ScenarioId, out var scenarioId))
            throw ApiException.Conflict("aicc_wr_link_unreadable", "The record linking this version to its learner task cannot be read.");
        return await tx.RunAsync(() => AttachCoreAsync(version, scenarioId, actor, ct), ct);
    }

    /// <summary>The same step without its own transaction, for the task-creation step that already holds one.</summary>
    internal async Task<AiccWrStimulusPdfResult> AttachCoreAsync(AiccAssetVersion version, Guid scenarioId, AiccActor actor, CancellationToken ct)
    {
        AiccWrPublishService.EnsureApprovedAndIntact(version, "The learner's case-notes PDF is made from");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var content = AiccWrContentReader.Read(version.ContentJson);
        // The same layout rule the publish gate enforces: a sheet that needs a third page, or leaves a nearly empty last page, is edited first.
        var problem = AiccWrLayoutPublishGate.Check(asset, version, content);
        if (problem is not null) throw ApiException.Conflict("aicc_wr_case_notes_layout", "The case-notes sheet does not lay out: " + problem);

        var scenario = await db.WritingScenarios.FirstOrDefaultAsync(s => s.Id == scenarioId, ct)
                       ?? throw ApiException.NotFound("writing_scenario_not_found", "The learner task made from this version no longer exists.");
        var file = await pdfs.WritingAsync(version.Id, "case-notes", false, actor, ct);
        var pages = WritingCaseNotePdfService.CountPages(file.Bytes);
        if (pages < 1 || pages > MaxPages)
            throw ApiException.Conflict("aicc_wr_case_notes_pages", $"The case-notes PDF has {pages} page(s); a learner's sheet is at most {MaxPages} A4 pages. Edit the notes and try again.");
        var sha = Convert.ToHexString(SHA256.HashData(file.Bytes)).ToLowerInvariant();

        var answer = await db.WritingTaskModelAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.ScenarioId == scenarioId, ct);
        var before = answer is null ? WritingModelAnswerSignOffs.StateAwaitingReview : await WritingModelAnswerSignOffs.StateAsync(db, answer, ct);

        // One stored file per content hash: the same sheet is never stored or listed twice.
        var media = await db.MediaAssets.FirstOrDefaultAsync(m => m.Sha256 == sha && m.Format == "pdf", ct);
        if (media is null)
        {
            var key = ContentAddressed.PublishedKey(storageOptions.Value.ContentUpload.PublishedSubpath, sha, "pdf");
            if (!await storage.ExistsAsync(key, ct))
            {
                using var stream = new MemoryStream(file.Bytes, writable: false);
                await storage.WriteAsync(key, stream, ct);
            }

            media = new MediaAsset
            {
                Id = $"med_{Guid.NewGuid():N}", OriginalFilename = file.FileName, MimeType = "application/pdf", Format = "pdf", SizeBytes = file.Bytes.LongLength,
                StoragePath = key, Status = MediaAssetStatus.Ready, Sha256 = sha, MediaKind = "document", UploadedBy = actor.Id,
                UploadedAt = DateTimeOffset.UtcNow, ProcessedAt = DateTimeOffset.UtcNow,
            };
            db.MediaAssets.Add(media);
        }

        if (string.Equals(scenario.StimulusPdfMediaAssetId, media.Id, StringComparison.Ordinal))
            return new AiccWrStimulusPdfResult(scenarioId.ToString("D"), media.Id, sha, pages, file.Bytes.LongLength, "unchanged", before, before, false);
        if (!string.IsNullOrWhiteSpace(scenario.StimulusPdfMediaAssetId))
            throw ApiException.Conflict("aicc_wr_stimulus_pdf_present",
                "This task already has a different Stimulus PDF. Nothing was changed: remove it on the task first if it is to be replaced.");

        // The editorial sign-off is bound to the source PDF's hash. An owner signature must never be carried onto a changed source, so that case stops here.
        var signOff = await db.WritingModelAnswerSignOffs.Where(s => s.ScenarioId == scenarioId).OrderByDescending(s => s.RecordedAt).FirstOrDefaultAsync(ct);
        if (before == WritingModelAnswerSignOffs.StateOwnerSigned)
            throw ApiException.Conflict("aicc_wr_owner_signed",
                "The Model Answer of this task is signed by the owner. Attaching a PDF would void that signature, so nothing was changed. Ask the owner first.");

        var now = DateTimeOffset.UtcNow;
        scenario.StimulusPdfMediaAssetId = media.Id;
        scenario.UpdatedAt = now;
        var rebound = false;
        if (signOff is not null && before is WritingModelAnswerSignOffs.StateIndependentlyReviewed or WritingModelAnswerSignOffs.StateOpenException)
        {
            // The reviewers approved this exact answer, these exact notes and this exact task. The sheet added now is a print of those same notes: no text changed, so the
            // approval is carried to the new source hash as a NEW sign-off row (never an edit of the old one), and it says so.
            db.WritingModelAnswerSignOffs.Add(new WritingModelAnswerSignOff
            {
                Id = Guid.NewGuid(), ScenarioId = scenarioId, AnswerSha256 = signOff.AnswerSha256, AnswerText = signOff.AnswerText, SourceContentHash = signOff.SourceContentHash,
                SourcePdfSha256 = sha, ValidatorVersion = signOff.ValidatorVersion, HouseStyleVersion = signOff.HouseStyleVersion, Decision = signOff.Decision,
                RecipientRelationship = signOff.RecipientRelationship, RecipientEvidence = signOff.RecipientEvidence, RecipientHumanDecision = signOff.RecipientHumanDecision,
                FunctionalType = signOff.FunctionalType, FunctionEvidence = signOff.FunctionEvidence, SourceEvidence = signOff.SourceEvidence,
                SourceComparison = signOff.SourceComparison, DefectsJson = signOff.DefectsJson, FixSummary = signOff.FixSummary, FlagsJson = signOff.FlagsJson,
                ReviewerA = signOff.ReviewerA, ReviewerB = signOff.ReviewerB, SemanticReview = signOff.SemanticReview, ExceptionRef = signOff.ExceptionRef,
                Note = Clip((signOff.Note is { Length: > 0 } n ? n + " | " : string.Empty)
                         + $"Carried to the new source after the candidate case-notes PDF {media.Id} (sha256 {sha[..12]}) was attached on {now:yyyy-MM-dd}. The answer text, case notes and task are unchanged.", 2000),
                RecordedByUserId = actor.Id, RecordedAt = now,
            });
            rebound = true;
        }

        await audit.AppendAsync(actor, "writing.stimulus_pdf_attached", "asset_version", version.Id, null,
            new { scenarioId, mediaAssetId = media.Id, sha256 = sha, pages, signOffBefore = before, rebound }, "The candidate case-notes PDF of this version was attached to its learner task.", ct);
        await db.SaveChangesAsync(ct);
        var after = answer is null ? before : await WritingModelAnswerSignOffs.StateAsync(db, answer, ct);
        return new AiccWrStimulusPdfResult(scenarioId.ToString("D"), media.Id, sha, pages, file.Bytes.LongLength, "attached", before, after, rebound);
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];
}
