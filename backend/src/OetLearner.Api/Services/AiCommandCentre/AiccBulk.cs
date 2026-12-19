using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Speaking;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

// Bulk upload and batch review (owner feature request, 8 Dec 2026). ONE reusable batch layer for the Writing and Speaking factories. It adds no
// second pipeline: every item becomes an ordinary asset through IAiccAssetService, is checked by the same validators, queued for the same
// independent review (IAiccReviewService, worked by the ai-worker's review queue with controlled parallelism), approved by the same
// ApproveAsync gates and published through the same publish gates. The batch itself is one AiccDocument (kind "aicc_bulk_batch") that lists
// its items; every item's status is read LIVE from its asset's latest version and review runs, so closing or refreshing the page loses nothing
// and the single-item screens and the batch screen can never disagree.

/// <summary>One uploaded item as the batch remembers it. <paramref name="AssetId"/> is null when the item could not be imported
/// (<paramref name="Error"/> says why) or was a duplicate (<paramref name="DuplicateOfAssetId"/>).</summary>
public sealed record AiccBulkItem(
    string Id, string FileName, int Index, string Title, string? Profession, string? Category, string AssetType, string? AssetId, string? Error,
    string? DuplicateOfAssetId, string? ContentHash, decimal? EstimateUsd = null, string? Profile = null, int Retries = 0, string? JobId = null);

public sealed record AiccBulkBody(string Skill, string Title, List<AiccBulkItem> Items);

/// <summary>An item with its live state. <paramref name="Stage"/> is one of: importing, to_convert, converting, failed, duplicate, imported, validated,
/// queued, reviewing, passed, requires_corrections, ready_for_testing, approved, published, archived.</summary>
public sealed record AiccBulkItemView(
    string Id, string FileName, int Index, string Title, string? Profession, string? Category, string AssetType, string? AssetId, string? VersionId,
    int? VersionNumber, string? VersionStatus, string Stage, string? Detail, bool Retryable, decimal? EstimateUsd, decimal SpentUsd, int OpenFindings,
    string? DuplicateOfAssetId, int Retries, string? NextAction = null);

public sealed record AiccBulkBatchView(
    string Id, string Skill, string Title, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, IReadOnlyList<AiccBulkItemView> Items,
    IReadOnlyDictionary<string, int> Stages, int Done, int Total, decimal EstimateUsd, decimal SpentUsd);

public sealed record AiccBulkSummary(string Id, string Skill, string Title, int Items, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccBulkFile(string FileName, byte[] Bytes);

/// <summary>The outcome of one item in a batch action. <paramref name="Ok"/> false never stops the other items. <paramref name="NextAction"/>
/// is the one action that clears the blocker (owner handoff, 19 Dec 2026: show each rejected card's exact blocker and the next action).</summary>
public sealed record AiccBulkItemResult(string ItemId, string Title, bool Ok, string Message, decimal? EstimateUsd = null, string? NextAction = null);

/// <summary><paramref name="NeedsConfirmation"/> = nothing was queued because the total is above the admin's confirmation limit; ask the person and send again with confirmSpend.</summary>
public sealed record AiccBulkActionResult(
    IReadOnlyList<AiccBulkItemResult> Results, int Succeeded, int Skipped, decimal TotalEstimateUsd, bool NeedsConfirmation, string? Message, AiccBulkBatchView Batch);

public interface IAiccBulkService
{
    /// <param name="profession">Used for a Word, PDF or text file whose text names no profession; factory JSON files carry their own.</param>
    Task<AiccBulkBatchView> ImportAsync(string skill, string? title, IReadOnlyList<AiccBulkFile> files, string? profession, AiccActor actor, CancellationToken ct);
    Task<AiccBulkBatchView> AddFilesAsync(string batchId, IReadOnlyList<AiccBulkFile> files, string? profession, AiccActor actor, CancellationToken ct);

    /// <summary>Asks the ai-worker to convert the selected (or all waiting) Word, PDF and text files: one paid model call each, after one spend confirmation.</summary>
    Task<AiccBulkActionResult> ConvertAsync(string batchId, IReadOnlyList<string>? itemIds, bool confirmSpend, bool estimateOnly, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccBulkSummary>> ListAsync(string? skill, int take, CancellationToken ct);
    Task<AiccBulkBatchView> GetAsync(string batchId, CancellationToken ct);

    /// <summary>Queues the independent review of the selected (or all eligible) items. <paramref name="estimateOnly"/> returns the per-item and total
    /// estimates without queueing anything.</summary>
    Task<AiccBulkActionResult> ReviewAsync(string batchId, IReadOnlyList<string>? itemIds, string profile, bool confirmSpend, bool estimateOnly, AiccActor actor, CancellationToken ct);

    /// <summary>Items whose review failed for a technical reason (not because of findings) get a fresh copy of the same text, are checked again and are queued again.</summary>
    Task<AiccBulkActionResult> RetryAsync(string batchId, IReadOnlyList<string>? itemIds, string profile, bool confirmSpend, AiccActor actor, CancellationToken ct);

    Task<AiccBulkActionResult> ApproveAsync(string batchId, IReadOnlyList<string> itemIds, AiccActor actor, CancellationToken ct);
    Task<AiccBulkActionResult> PublishAsync(string batchId, IReadOnlyList<string> itemIds, bool speakingPractice, ClaimsPrincipal user, AiccActor actor, CancellationToken ct);
    /// <summary>Exact Library preview for the chosen Speaking items of a bulk batch (read only): titles, exact versions, profession, existing card
    /// category, eligibility, blockers and next action, reconciled by stable asset and version id.</summary>
    Task<AiccSpLibraryPreview> LibraryPreviewAsync(string batchId, IReadOnlyList<string> itemIds, CancellationToken ct);
    /// <summary>Publishes the eligible chosen Speaking batch items to the candidate practice Library only (never a mock set); held items keep their reasons.</summary>
    Task<AiccSpLibraryPublishResult> LibraryPublishAsync(string batchId, IReadOnlyList<string> itemIds, bool confirmed, AiccActor actor, CancellationToken ct);
}

public static class AiccBulkStages
{
    public const string Importing = "importing", ToConvert = "to_convert", Converting = "converting", Failed = "failed", Duplicate = "duplicate", Imported = "imported", Validated = "validated", Queued = "queued",
        Reviewing = "reviewing", Passed = "passed", RequiresCorrections = "requires_corrections", ReadyForTesting = "ready_for_testing", Approved = "approved",
        Published = "published", Archived = "archived";

    /// <summary>Stages where nothing more happens without a person: they count as done in the batch progress.</summary>
    public static readonly HashSet<string> Settled = new(StringComparer.Ordinal)
    {
        Failed, Duplicate, Passed, RequiresCorrections, ReadyForTesting, Approved, Published, Archived,
    };
}

public sealed class AiccBulkService(
    LearnerDbContext db,
    IAiccAssetService assets,
    IAiccReviewService reviews,
    IAiccSpendGuard spend,
    IAiccAuditService audit,
    IAiccSpPublishService speakingPublish,
    IAiccSpLibraryService spLibrary,
    IAiccWrPublishService writingPublish,
    IAiccJobService jobs,
    IEnumerable<IAiccDocumentImporter> importers,
    ILogger<AiccBulkService> logger) : IAiccBulkService
{
    public const string DocumentKind = "aicc_bulk_batch";
    private const string ValidatorsProfile = "validators";

    // Upload

    public async Task<AiccBulkBatchView> ImportAsync(string skill, string? title, IReadOnlyList<AiccBulkFile> files, string? profession, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Uploading needs the Content Editor role.");
        if (skill is not (AiccSkills.Writing or AiccSkills.Speaking))
            throw ApiException.Validation("aicc_bulk_skill", "Bulk upload is for the Writing and Speaking factories.");
        var name = string.IsNullOrWhiteSpace(title) ? $"{(skill == AiccSkills.Writing ? "Writing" : "Speaking")} upload {DateTimeOffset.UtcNow:d MMM yyyy HH:mm}" : title.Trim();
        var now = AiccHash.NowMicros();
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = DocumentKind, RefId = skill, Status = "open",
            BodyJson = JsonSupport.Serialize(new AiccBulkBody(skill, name.Length <= 200 ? name : name[..200], [])),
            CreatedBy = Clip(actor.Id, 64), CreatedAt = now, UpdatedAt = now,
        };
        db.AiccDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
        await audit.AppendAsync(actor, "bulk.created", "bulk_batch", doc.Id, null, new { skill, files = files.Count }, null, ct);
        await db.SaveChangesAsync(ct);
        return await AddFilesAsync(doc.Id, files, profession, actor, ct);
    }

    public async Task<AiccBulkBatchView> AddFilesAsync(string batchId, IReadOnlyList<AiccBulkFile> files, string? profession, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Uploading needs the Content Editor role.");
        if (files.Count == 0) throw ApiException.Validation("aicc_bulk_no_files", "Choose at least one file.");
        var maxBytes = Tunables.AiccBulkMaxFileMb.Value * 1_000_000L;
        var doc = await LoadDocAsync(batchId, ct);
        var body = Read(doc);

        // Parse every file first, so a limit is refused before anything is created.
        var parsed = new List<(string FileName, int Index, string? Raw, string? Error, byte[]? Document)>();
        foreach (var file in files)
        {
            var fileName = Clip(Path.GetFileName(file.FileName ?? "upload.json"), 200);
            if (file.Bytes.LongLength > maxBytes)
            {
                parsed.Add((fileName, 1, null, $"The file is larger than {Tunables.AiccBulkMaxFileMb.Value} MB.", null));
                continue;
            }

            // A Word, PDF or text file is one item that is converted later (step two); a factory JSON file may hold many.
            if (AiccBulkConvert.IsDocument(fileName)) parsed.Add((fileName, 1, null, null, file.Bytes));
            else parsed.AddRange(SplitFile(fileName, file.Bytes).Select(p => (fileName, p.Index, p.Raw, p.Error, (byte[]?)null)));
        }

        // A corrected file with the same name replaces that file's failed items (the "retry" of an item that could not be imported).
        var replaced = parsed.Select(p => p.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        body.Items.RemoveAll(i => i.AssetId is null && i.DuplicateOfAssetId is null && (i.Error is not null || i.JobId is null) && replaced.Contains(i.FileName));
        var max = Tunables.AiccBulkMaxItems.Value;
        if (body.Items.Count + parsed.Count > max)
            throw ApiException.Validation("aicc_bulk_too_many",
                $"A batch may hold at most {max} items (the setting 'Most items in one bulk upload'); this upload would make {body.Items.Count + parsed.Count}. Split it into smaller batches.");

        var seen = body.Items.Where(i => i.ContentHash is not null).Select(i => i.ContentHash!).ToHashSet(StringComparer.Ordinal);
        foreach (var p in parsed)
        {
            var itemId = Guid.NewGuid().ToString("N")[..16];
            AiccBulkItem item;
            if (p.Document is not null)
            {
                item = await PrepareConversionAsync(body.Skill, doc.Id, itemId, p.FileName, p.Document, profession, seen, actor, ct);
            }
            else if (p.Raw is null)
            {
                item = new AiccBulkItem(itemId, p.FileName, p.Index, p.FileName, null, null, AssetTypeOf(body.Skill), null, p.Error, null, null);
            }
            else
            {
                item = await ImportOneAsync(body.Skill, itemId, p.FileName, p.Index, p.Raw, seen, actor, ct);
            }

            body.Items.Add(item);
            // Saved after every item: an upload interrupted half-way keeps what it created and the page shows it after a refresh.
            await SaveAsync(doc, body, ct);
        }

        await audit.AppendAsync(actor, "bulk.files_added", "bulk_batch", doc.Id, null,
            new { files = files.Count, items = parsed.Count, failed = body.Items.Count(i => i.Error is not null) }, null, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(batchId, ct);
    }

    /// <summary>One file holds one item (a JSON object) or many (a JSON array, or an object with an "items" array).</summary>
    internal static IReadOnlyList<(int Index, string? Raw, string? Error)> SplitFile(string fileName, byte[] bytes)
    {
        if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return [(1, null, "The bulk upload reads factory .json files and Word (.docx), PDF and text (.txt, .md) files.")];
        JsonNode? root;
        try
        {
            ReadOnlySpan<byte> utf8 = bytes;
            if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) utf8 = utf8[3..]; // a UTF-8 byte-order mark
            root = JsonNode.Parse(utf8, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            return [(1, null, $"The file is not valid JSON ({Clip(ex.Message, 160)}).")];
        }

        List<JsonNode?> list = root switch
        {
            JsonArray arr => arr.ToList(),
            JsonObject obj when obj["items"] is JsonArray items => items.ToList(),
            JsonObject obj => [obj],
            _ => [],
        };
        if (list.Count == 0) return [(1, null, "The file holds no item: expected a JSON object, an array of objects, or an object with an \"items\" array.")];
        var result = new List<(int Index, string? Raw, string? Error)>();
        for (var i = 0; i < list.Count; i++)
            result.Add(list[i] is JsonObject o ? (i + 1, o.ToJsonString(), null) : (i + 1, null, "This entry is not a JSON object."));
        return result;
    }

    private async Task<AiccBulkItem> ImportOneAsync(string skill, string itemId, string fileName, int index, string raw, HashSet<string> seen, AiccActor actor, CancellationToken ct)
    {
        var assetType = AssetTypeOf(skill);
        string title = $"{fileName} #{index}";
        try
        {
            var obj = JsonNode.Parse(raw)!.AsObject();
            // A wrapper { "title": ..., "content": { ... } } is accepted as well as the content object itself.
            string? wrapperTitle = null;
            if (obj["content"] is JsonObject inner && obj["profession"] is null)
            {
                wrapperTitle = Str(obj, "title");
                obj = JsonNode.Parse(inner.ToJsonString())!.AsObject();
            }

            var professionRaw = Str(obj, "profession");
            var profession = AiccWrContentReader.CanonicalProfession(professionRaw);
            var category = skill == AiccSkills.Writing ? Str(obj, "letterType") : Str(obj, "cardType");
            title = Clip(wrapperTitle ?? Str(obj, "title") ?? DefaultTitle(skill, obj, profession, category), 256);
            if (profession is null)
                return new AiccBulkItem(itemId, fileName, index, title, professionRaw, category, assetType, null,
                    $"The profession '{professionRaw ?? "(missing)"}' is not one the platform rulebooks know. Set \"profession\" (for example \"medicine\").", null, null);
            if (string.IsNullOrWhiteSpace(category))
                return new AiccBulkItem(itemId, fileName, index, title, profession, null, assetType, null,
                    skill == AiccSkills.Writing ? "The item has no \"letterType\" (LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT)." : "The item has no \"cardType\".", null, null);

            var content = obj.ToJsonString();
            var hash = AiccHash.Sha256Hex(content);
            if (!seen.Add(hash))
                return new AiccBulkItem(itemId, fileName, index, title, profession, category, assetType, null, null, "same_upload", hash);
            // shortcut: duplicates are found by the exact compact JSON (what bulk upload stores); a copy saved through the form editor has other whitespace and is not matched.
            var existing = await db.AiccAssetVersions.AsNoTracking().Where(v => v.ContentHash == hash).Select(v => v.AssetId).FirstOrDefaultAsync(ct);
            if (existing is not null)
                return new AiccBulkItem(itemId, fileName, index, title, profession, category, assetType, null, null, existing, hash);

            var detail = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
                skill, Clip(skill == AiccSkills.Speaking ? professionRaw!.Trim() : profession, 32), assetType, NullIfEmpty(Clip(Str(obj, "topic") ?? Str(obj, "setting") ?? "", 256)),
                NullIfEmpty(Clip(Str(obj, "difficulty") ?? "", 24)), title, content, null, null,
                skill == AiccSkills.Writing && Tunables.AiccWrRequireSecondApproval.Value), actor, ct);
            // The free automatic checks run at once; a paid review is only ever queued by a person (Review all / Review selected). The asset is kept even
            // if the check cannot run, so the item stays in the batch ("not checked yet") instead of being lost.
            try
            {
                if (detail.Asset.CurrentVersionId is { } versionId) await reviews.ValidateAsync(versionId, actor, ct);
            }
            catch (ApiException ex)
            {
                logger.LogWarning("Bulk item {File} #{Index}: the automatic checks did not run ({Code}).", fileName, index, ex.ErrorCode);
            }

            return new AiccBulkItem(itemId, fileName, index, title, profession, category, assetType, detail.Asset.Id, null, null, hash);
        }
        catch (ApiException ex)
        {
            return new AiccBulkItem(itemId, fileName, index, title, null, null, assetType, null, ex.Message, null, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Bulk item {File} #{Index} could not be imported.", fileName, index);
            return new AiccBulkItem(itemId, fileName, index, title, null, null, assetType, null, "The item could not be read as a factory item.", null, null);
        }
    }

    /// <summary>A Word, PDF or text file: its text is read now (free) and a conversion job is created but NOT run; a person starts the paid conversion with
    /// 'Convert documents' after seeing the estimate.</summary>
    private async Task<AiccBulkItem> PrepareConversionAsync(
        string skill, string batchId, string itemId, string fileName, byte[] bytes, string? professionHint, HashSet<string> seen, AiccActor actor, CancellationToken ct)
    {
        var assetType = AssetTypeOf(skill);
        AiccBulkItem Failed(string? profession, string error) => new(itemId, fileName, 1, fileName, profession, null, assetType, null, error, null, null);
        try
        {
            string text;
            string format;
            if (AiccBulkConvert.ContentTypeOf(fileName) == "text/plain")
            {
                text = System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                format = "text";
            }
            else
            {
                var importer = importers.FirstOrDefault();
                if (importer is null) return Failed(null, "The PDF and Word reader is not available in this deployment. Upload the text as a .txt file instead.");
                var extracted = await importer.ExtractAsync(fileName, AiccBulkConvert.ContentTypeOf(fileName), bytes, ct);
                text = extracted.Text;
                format = extracted.Format;
            }

            text = text.Replace("\0", "").Trim();
            if (text.Length < 40)
                return Failed(null, "No readable text was found in the file. A scanned page has no text layer: upload a text PDF, a Word file or the text itself.");
            if (text.Length > AiccBulkConvert.MaxTextChars)
                return Failed(null, $"The file holds more than {AiccBulkConvert.MaxTextChars:N0} characters of text. Upload one task or card per file.");

            var hash = AiccHash.Sha256Hex(text);
            if (!seen.Add(hash)) return new AiccBulkItem(itemId, fileName, 1, fileName, null, null, assetType, null, null, "same_upload", hash);

            // The profession comes from the document when it names one, else from the upload form. Never a silent default.
            var profession = ProfessionOf(skill, text, professionHint);
            if (profession is null)
                return Failed(null, "The document does not name a profession. Choose the profession on the upload form and upload the file again.");

            var input = JsonSupport.Serialize(new AiccBulkConvertInput(skill, fileName, format, text, profession, batchId, itemId));
            var estimate = (decimal)Tunables.AiccBulkConvertEstimateUsd.Value;
            var job = await jobs.CreateAsync(new AiccCreateJobRequest(
                skill == AiccSkills.Writing ? AiccAgentTypes.WritingGenerator : AiccAgentTypes.SpeakingFactory, AiccBulkConvert.JobKind, $"bulk-conv-{itemId}", input,
                [AiccBulkConvert.StepName], null, estimate, null), actor, ct);
            return new AiccBulkItem(itemId, fileName, 1, fileName, profession, null, assetType, null, null, null, hash, JobId: job.Job.Id);
        }
        catch (ApiException ex)
        {
            return Failed(null, ex.Message);
        }
    }

    private static string? ProfessionOf(string skill, string text, string? hint)
    {
        if (skill == AiccSkills.Writing)
        {
            if (AiccWrContentReader.CanonicalProfession(hint) is { } chosen) return chosen;
            return AiccWrContentReader.CanonicalProfession(AiccWrLetterTypeDetector.Detect(text, null, null, Tunables.AiccWrProfessions.Value).Profession.Value);
        }

        if (!string.IsNullOrWhiteSpace(hint) && AiccWrContentReader.CanonicalProfession(hint) is not null) return Clip(hint.Trim(), 32);
        return AiccSpAutoFill.FindProfession(text, Tunables.AiccSpProfessions.Value).Profession;
    }

    private static string DefaultTitle(string skill, JsonObject obj, string? profession, string? category)
    {
        var lead = skill == AiccSkills.Writing ? Str(obj["task"] as JsonObject, "instruction") : Str(obj, "topic") ?? Str(obj, "candidateSetting");
        var words = string.Join(' ', (lead ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8));
        return $"{profession ?? "unknown"} {category ?? ""}: {(words.Length > 0 ? words : "uploaded item")}".Trim();
    }

    // Read

    public async Task<IReadOnlyList<AiccBulkSummary>> ListAsync(string? skill, int take, CancellationToken ct)
    {
        var q = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == DocumentKind);
        if (!string.IsNullOrWhiteSpace(skill)) q = q.Where(d => d.RefId == skill);
        var rows = await q.OrderByDescending(d => d.UpdatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return rows.Select(d =>
        {
            var b = Read(d);
            return new AiccBulkSummary(d.Id, b.Skill, b.Title, b.Items.Count, d.CreatedBy, d.CreatedAt, d.UpdatedAt);
        }).ToList();
    }

    public async Task<AiccBulkBatchView> GetAsync(string batchId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == batchId && d.Kind == DocumentKind, ct)
                  ?? throw ApiException.NotFound("aicc_bulk_not_found", "That batch does not exist.");
        var body = Read(doc);
        var items = await ViewItemsAsync(body, ct);
        var stages = items.GroupBy(i => i.Stage).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return new AiccBulkBatchView(doc.Id, body.Skill, body.Title, doc.CreatedBy, doc.CreatedAt, doc.UpdatedAt, items, stages,
            items.Count(i => AiccBulkStages.Settled.Contains(i.Stage)), items.Count,
            items.Sum(i => i.EstimateUsd ?? 0m), items.Sum(i => i.SpentUsd));
    }

    private async Task<List<AiccBulkItemView>> ViewItemsAsync(AiccBulkBody body, CancellationToken ct)
    {
        // A converted document's asset is found through its conversion job (the job, not the batch record, holds the result), so the worker never
        // writes the batch record and an admin's upload can never overwrite a finished conversion.
        var jobIds = body.Items.Where(i => i.JobId is not null).Select(i => i.JobId!).Distinct().ToList();
        var jobRows = await db.AiccJobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.Status, j.ErrorMessage, j.ResultAssetVersionId, j.EstimatedCostUsd }).ToListAsync(ct);
        var resultVersionIds = jobRows.Where(j => j.ResultAssetVersionId != null).Select(j => j.ResultAssetVersionId!).ToList();
        var jobAssets = await db.AiccAssetVersions.AsNoTracking().Where(v => resultVersionIds.Contains(v.Id)).Select(v => new { v.Id, v.AssetId }).ToListAsync(ct);
        var jobCosts = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.JobId != null && jobIds.Contains(l.JobId))
            .Select(l => new { l.JobId, Cost = l.ActualChargeUsd ?? l.EstimatedCostUsd }).ToListAsync(ct);
        string? AssetOf(AiccBulkItem i)
        {
            if (i.AssetId is not null || i.JobId is null) return i.AssetId;
            var versionId = jobRows.FirstOrDefault(j => j.Id == i.JobId)?.ResultAssetVersionId;
            return versionId is null ? null : jobAssets.FirstOrDefault(a => a.Id == versionId)?.AssetId;
        }

        var assetIds = body.Items.Select(AssetOf).Where(a => a is not null).Select(a => a!).Distinct().ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => assetIds.Contains(v.AssetId))
            .Select(v => new { v.Id, v.AssetId, v.VersionNumber, v.Status }).ToListAsync(ct);
        var versionIds = versions.Select(v => v.Id).ToList();
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => versionIds.Contains(r.AssetVersionId))
            .Select(r => new { r.Id, r.AssetVersionId, r.Profile, r.Status, r.Result, r.DegradedReason, r.StartedAt }).ToListAsync(ct);
        var runIds = runs.Select(r => r.Id).ToList();
        var costs = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => (l.ReviewRunId != null && runIds.Contains(l.ReviewRunId)) || (l.AssetVersionId != null && versionIds.Contains(l.AssetVersionId)))
            .Select(l => new { l.ReviewRunId, l.AssetVersionId, Cost = l.ActualChargeUsd ?? l.EstimatedCostUsd }).ToListAsync(ct);
        var openRows = await db.AiccFindings.AsNoTracking()
            .Where(f => versionIds.Contains(f.AssetVersionId) && f.Status == AiccFindingStatuses.Open)
            .Select(f => new { f.AssetVersionId, f.Severity, f.Category, f.LocationSpan, f.Explanation }).ToListAsync(ct);
        var findings = openRows.GroupBy(f => f.AssetVersionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var tested = body.Skill == AiccSkills.Speaking
            ? await db.AiccDocuments.AsNoTracking()
                .Where(d => (d.Kind == AiccSp.DocCardTest || d.Kind == AiccSpLive.DocKind) && d.Status == AiccSp.StatusPassed && d.RefId != null && versionIds.Contains(d.RefId))
                .Select(d => new { d.RefId, d.Kind }).ToListAsync(ct)
            : [];

        var list = new List<AiccBulkItemView>();
        foreach (var item in body.Items)
        {
            var assetId = AssetOf(item);
            var convertSpent = item.JobId is null ? 0m : jobCosts.Where(c => c.JobId == item.JobId).Sum(c => c.Cost);
            if (assetId is null && item.JobId is not null && item.Error is null)
            {
                var job = jobRows.FirstOrDefault(j => j.Id == item.JobId);
                var (stage, detail, retryable) = job?.Status switch
                {
                    AiccJobStatuses.Queued => (AiccBulkStages.ToConvert, $"Ready to convert: one paid model call, about ${job.EstimatedCostUsd:0.00}.", false),
                    AiccJobStatuses.RunRequested or AiccJobStatuses.Running => (AiccBulkStages.Converting, "Being converted into a factory item.", false),
                    AiccJobStatuses.Failed or AiccJobStatuses.Blocked or AiccJobStatuses.Paused or AiccJobStatuses.Cancelled
                        => (AiccBulkStages.Failed, "The conversion stopped: " + (job.ErrorMessage ?? "no reason was recorded") + " Use Retry.", job.Status != AiccJobStatuses.Cancelled),
                    AiccJobStatuses.Completed => (AiccBulkStages.Failed, "The conversion finished without creating an item.", false),
                    _ => (AiccBulkStages.Failed, "The conversion job no longer exists. Upload the file again.", false),
                };
                list.Add(new AiccBulkItemView(item.Id, item.FileName, item.Index, item.Title, item.Profession, item.Category, item.AssetType, null, null, null, null,
                    stage, detail, retryable, job?.EstimatedCostUsd, convertSpent, 0, null, item.Retries));
                continue;
            }

            if (assetId is null)
            {
                var dup = item.DuplicateOfAssetId is not null;
                list.Add(new AiccBulkItemView(item.Id, item.FileName, item.Index, item.Title, item.Profession, item.Category, item.AssetType, null, null, null, null,
                    item.Error is null && !dup ? AiccBulkStages.Importing : dup ? AiccBulkStages.Duplicate : AiccBulkStages.Failed,
                    dup ? (item.DuplicateOfAssetId == "same_upload" ? "The same content appears earlier in this batch; it was not created twice." : "The same content already exists in the factory; it was not created again.")
                        : item.Error,
                    false, null, 0m, 0, dup && item.DuplicateOfAssetId != "same_upload" ? item.DuplicateOfAssetId : null, item.Retries));
                continue;
            }

            var own = versions.Where(v => v.AssetId == assetId).ToList();
            var ownIds = own.Select(v => v.Id).ToHashSet(StringComparer.Ordinal);
            var latest = own.OrderByDescending(v => v.VersionNumber).FirstOrDefault();
            var ownRuns = runs.Where(r => ownIds.Contains(r.AssetVersionId)).ToList();
            var ownRunIds = ownRuns.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var spent = convertSpent + costs.Where(c => (c.ReviewRunId != null && ownRunIds.Contains(c.ReviewRunId)) || (c.AssetVersionId != null && ownIds.Contains(c.AssetVersionId))).Sum(c => c.Cost);
            if (latest is null)
            {
                list.Add(new AiccBulkItemView(item.Id, item.FileName, item.Index, item.Title, item.Profession, item.Category, item.AssetType, assetId, null, null, null,
                    AiccBulkStages.Failed, "The asset has no version.", false, item.EstimateUsd, spent, 0, null, item.Retries));
                continue;
            }

            var lastReview = ownRuns.Where(r => r.AssetVersionId == latest.Id && r.Profile != ValidatorsProfile).OrderByDescending(r => r.StartedAt).FirstOrDefault();
            var lastCheck = ownRuns.Where(r => r.AssetVersionId == latest.Id && r.Profile == ValidatorsProfile).OrderByDescending(r => r.StartedAt).FirstOrDefault();
            var ownOpen = findings.TryGetValue(latest.Id, out var openList) ? openList : null;
            var open = ownOpen?.Count ?? 0;
            IReadOnlyList<string> riskFlags = body.Skill == AiccSkills.Speaking && ownOpen is not null
                ? AiccSpTestingPolicy.DialogueTestRequired(ownOpen.Select(f => new AiccSpTestingPolicy.FindingFlag(f.Severity, f.Category, f.LocationSpan, f.Explanation)))
                : new List<string>();
            var testKinds = tested.Where(t => t.RefId == latest.Id).Select(t => t.Kind).ToHashSet(StringComparer.Ordinal);
            var (itemStage, itemDetail, itemRetryable) = StageOf(body.Skill, latest.Status, lastReview?.Status, lastReview?.DegradedReason, lastCheck is not null, open, testKinds,
                riskFlags.Count > 0, riskFlags.Count > 0 ? string.Join(" | ", riskFlags.Take(2)) : null);
            if (item.JobId is not null && itemStage is AiccBulkStages.Validated or AiccBulkStages.RequiresCorrections)
                itemDetail = "Converted from the uploaded document: open it and compare it with the file before review. " + itemDetail;
            var nextAction = NextActionFor(itemStage, body.Skill, riskFlags.Count > 0);
            list.Add(new AiccBulkItemView(item.Id, item.FileName, item.Index, item.Title, item.Profession, item.Category, item.AssetType, assetId, latest.Id,
                latest.VersionNumber, latest.Status, itemStage, itemDetail, itemRetryable, item.EstimateUsd, spent, open, null, item.Retries, nextAction));
        }

        return list;
    }

    /// <summary>The batch stage of an item, from its latest version's status and its latest review run. Pure, so the self-check can prove the mapping.
    /// Speaking: the dialogue ("Test this card" text) test is optional for a routine reviewed card (owner handoff, 19 Dec 2026) and required only
    /// when the stored findings flag a disclosure or behaviour risk (<paramref name="flaggedRisk"/>).</summary>
    internal static (string Stage, string? Detail, bool Retryable) StageOf(
        string skill, string versionStatus, string? reviewStatus, string? reviewReason, bool checkedByValidators, int openFindings, ISet<string> passedTests,
        bool flaggedRisk = false, string? riskReasons = null)
    {
        switch (versionStatus)
        {
            case AiccAssetStatuses.Published: return (AiccBulkStages.Published, null, false);
            case AiccAssetStatuses.Approved or AiccAssetStatuses.Staged: return (AiccBulkStages.Approved, null, false);
            case AiccAssetStatuses.Archived or AiccAssetStatuses.Unpublished: return (AiccBulkStages.Archived, null, false);
            case AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings:
                if (skill != AiccSkills.Speaking)
                    return (AiccBulkStages.Passed, openFindings > 0 ? $"{openFindings} low-priority comment(s)." : null, false);
                if (flaggedRisk && !passedTests.Contains(AiccSp.DocCardTest))
                    return (AiccBulkStages.ReadyForTesting, "Review passed, but the checks flagged a disclosure or behaviour risk"
                        + (string.IsNullOrWhiteSpace(riskReasons) ? "" : ": " + riskReasons) + ". The dialogue test is required for this flagged card.",
                        false);
                // Owner handoff, 19 Dec 2026: a routine reviewed card needs no dialogue test and no per-card microphone test; the profession's recorded
                // audio coverage on the live route is checked when the card is released to the Library.
                return (AiccBulkStages.Passed, passedTests.Contains(AiccSp.DocCardTest)
                    ? "Review and dialogue test passed: ready for approval. A per-card audio check is optional; the profession's recorded audio coverage is checked at release."
                    : "Review passed: ready for approval. The dialogue test is optional for routine cards; no per-card audio check is required.", false);
            case AiccAssetStatuses.InReview or AiccAssetStatuses.ReReview:
                return reviewStatus == "running" ? (AiccBulkStages.Reviewing, null, false) : (AiccBulkStages.Queued, null, false);
            case AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Revising:
                return (AiccBulkStages.RequiresCorrections, $"{openFindings} open finding(s).", false);
            case AiccAssetStatuses.Blocked:
                // A review that ended "failed" stopped for a technical reason (a provider, a time-out, a switch turned off), not because of the content: retry it.
                if (reviewStatus == "failed")
                    return (AiccBulkStages.Failed, string.IsNullOrWhiteSpace(reviewReason) ? "The review stopped for a technical reason." : reviewReason, true);
                return (AiccBulkStages.RequiresCorrections,
                    openFindings > 0 ? $"{openFindings} open finding(s)" + (checkedByValidators && reviewStatus is null ? " from the automatic checks." : ".")
                                     : "Blocked. Open the item to see why.", false);
            case AiccAssetStatuses.CodeValidated: return (AiccBulkStages.Validated, "Automatic checks passed: ready for the independent review.", false);
            default: return (AiccBulkStages.Imported, "Not checked yet.", false);
        }
    }

    /// <summary>The one next action for an item in a stage the owner wants explained. Pure; the batch row shows it beside the blocker.</summary>
    private static string NextActionForError(ApiException ex) => ex.ErrorCode switch
    {
        "aicc_already_approved_by_you" => "Have a second, different Super Admin approve this exact version.",
        "aicc_override_forbidden" => "Fix the non-overridable finding in a new version, validate and review it again.",
        "aicc_override_reason_required" => "Open the item and read its findings: correct them in a new version, or approve it individually with a written override reason.",
        "aicc_wr_signoff_needed" => "Open the Writing item's Publish tab to record the website editorial sign-off for this exact Model Answer, then retry.",
        "aicc_bulk_signoff_needed" => "Open the Writing item's Publish tab to record the website editorial sign-off for this exact Model Answer, then retry.",
        "aicc_publish_gate_failed" => "Open the item's publish card to read the exact website/gate refusal, fix it in a new version, then retry.",
        _ => "Open the item, fix the stated blocker and retry; no content is regenerated.",
    };

    private static string? NextActionFor(string stage, string skill, bool flaggedRisk = false) => stage switch
    {
        AiccBulkStages.Imported or AiccBulkStages.ToConvert => "Open the item or run its automatic checks; no regeneration is needed for a reviewed card.",
        AiccBulkStages.Validated => "Queue the independent review (Review selected); existing successful checks are reused.",
        AiccBulkStages.Queued or AiccBulkStages.Reviewing => "Wait for the review to finish; reopened items resume without paying again for answered reviewers.",
        AiccBulkStages.Passed => skill == AiccSkills.Speaking
            ? "Approve it, then publish it from the Speaking Library release list (no override, dialogue test or per-card audio test is needed for a routine card)."
            : "Approve it, then publish it from the Writing release list or its Publish tab.",
        AiccBulkStages.ReadyForTesting => flaggedRisk
            ? "Open Test this card and pass the dialogue test for this exact version, or correct the flagged wording in a new version."
            : "Approve the card or run its optional tests.",
        AiccBulkStages.RequiresCorrections => "Open the card and read the findings; save a corrected version, run the automatic checks and review that version.",
        AiccBulkStages.Failed => "Use Retry failed; only missing or failed checks are rerun, answered checks are kept.",
        AiccBulkStages.Approved => "Publish it from the Library release list or the item's Publish tab.",
        AiccBulkStages.Published => "Already live; no duplicate is created by a repeat action.",
        AiccBulkStages.Duplicate => "The same content already exists; open the existing item instead of creating it again.",
        _ => null,
    };

    // Review, retry

    public async Task<AiccBulkActionResult> ReviewAsync(
        string batchId, IReadOnlyList<string>? itemIds, string profile, bool confirmSpend, bool estimateOnly, AiccActor actor, CancellationToken ct)
    {
        var doc = await LoadDocAsync(batchId, ct);
        var body = Read(doc);
        var view = await ViewItemsAsync(body, ct);
        var chosen = Choose(view, itemIds);
        var results = new List<AiccBulkItemResult>();
        var eligible = new List<(AiccBulkItemView Item, decimal Estimate)>();
        foreach (var item in chosen)
        {
            if (item.Stage != AiccBulkStages.Validated || item.VersionId is null)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, NotReviewable(item)));
                continue;
            }

            try
            {
                var e = await reviews.EstimateReviewAsync(item.VersionId, profile, null, ct);
                eligible.Add((item, e.TotalUsd));
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message));
            }
        }

        var total = eligible.Sum(e => e.Estimate);
        if (estimateOnly || eligible.Count == 0)
        {
            results.AddRange(eligible.Select(e => new AiccBulkItemResult(e.Item.Id, e.Item.Title, true, "Ready to review.", e.Estimate)));
            return await ResultAsync(batchId, results, 0, total, false, eligible.Count == 0 ? "No selected item is ready for review." : null, ct);
        }

        // One confirmation and one spend check for the whole batch, so 50 queued reviews can never pass the daily limit item by item.
        try
        {
            AiccSpend.RequireConfirmation(total, confirmSpend, $"reviewing {eligible.Count} item(s) ({profile})");
        }
        catch (ApiException ex) when (ex.ErrorCode == AiccSpend.ConfirmCode)
        {
            results.AddRange(eligible.Select(e => new AiccBulkItemResult(e.Item.Id, e.Item.Title, false, "Waiting for your confirmation of the batch cost.", e.Estimate)));
            return await ResultAsync(batchId, results, 0, total, true, ex.Message, ct);
        }

        await spend.EnsureCanSpendAsync(body.Skill, AiccPurposes.Review, total, ct);

        var queued = 0;
        foreach (var (item, estimate) in eligible)
        {
            try
            {
                // confirmSpend: null = the batch confirmation above already covered it. The review service still refuses a version that is not
                // code-validated or that already has a completed review of this profile, so a double click never pays twice.
                await reviews.StartReviewAsync(item.VersionId!, profile, null, actor, ct);
                queued++;
                results.Add(new AiccBulkItemResult(item.Id, item.Title, true, "Queued for review.", estimate));
                var i = body.Items.FindIndex(x => x.Id == item.Id);
                if (i >= 0) body.Items[i] = body.Items[i] with { EstimateUsd = (body.Items[i].EstimateUsd ?? 0m) + estimate, Profile = profile };
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message, estimate));
            }
        }

        await SaveAsync(doc, body, ct);
        await audit.AppendAsync(actor, "bulk.review_queued", "bulk_batch", batchId, null, new { profile, queued, estimateUsd = total }, null, ct);
        await db.SaveChangesAsync(ct);
        return await ResultAsync(batchId, results, queued, total, false, null, ct);
    }

    public async Task<AiccBulkActionResult> ConvertAsync(string batchId, IReadOnlyList<string>? itemIds, bool confirmSpend, bool estimateOnly, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Converting needs the Content Editor role.");
        var body = Read(await LoadDocAsync(batchId, ct));
        var results = new List<AiccBulkItemResult>();
        var eligible = new List<(AiccBulkItemView Item, string JobId, decimal Estimate)>();
        foreach (var item in Choose(await ViewItemsAsync(body, ct), itemIds))
        {
            var jobId = body.Items.FirstOrDefault(x => x.Id == item.Id)?.JobId;
            if (item.Stage != AiccBulkStages.ToConvert || jobId is null)
            {
                if (itemIds is not null) results.Add(new AiccBulkItemResult(item.Id, item.Title, false, $"Only an uploaded Word, PDF or text file waiting for conversion can be converted; this item is {Label(item.Stage)}."));
                continue;
            }

            eligible.Add((item, jobId, item.EstimateUsd ?? (decimal)Tunables.AiccBulkConvertEstimateUsd.Value));
        }

        var total = eligible.Sum(e => e.Estimate);
        if (estimateOnly || eligible.Count == 0)
        {
            results.AddRange(eligible.Select(e => new AiccBulkItemResult(e.Item.Id, e.Item.Title, true, "Ready to convert.", e.Estimate)));
            return await ResultAsync(batchId, results, 0, total, false, eligible.Count == 0 ? "No selected item is waiting for conversion." : null, ct);
        }

        try
        {
            AiccSpend.RequireConfirmation(total, confirmSpend, $"converting {eligible.Count} document(s)");
        }
        catch (ApiException ex) when (ex.ErrorCode == AiccSpend.ConfirmCode)
        {
            results.AddRange(eligible.Select(e => new AiccBulkItemResult(e.Item.Id, e.Item.Title, false, "Waiting for your confirmation of the cost.", e.Estimate)));
            return await ResultAsync(batchId, results, 0, total, true, ex.Message, ct);
        }

        await spend.EnsureCanSpendAsync(body.Skill, AiccPurposes.Generation, total, ct);
        var started = 0;
        foreach (var (item, jobId, estimate) in eligible)
        {
            try
            {
                // The ai-worker runs it; a second click finds the job already requested and never starts it twice.
                await jobs.RequestRunAsync(jobId, actor, ct);
                started++;
                results.Add(new AiccBulkItemResult(item.Id, item.Title, true, "Conversion started.", estimate));
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message, estimate));
            }
        }

        await audit.AppendAsync(actor, "bulk.convert_requested", "bulk_batch", batchId, null, new { started, estimateUsd = total }, null, ct);
        await db.SaveChangesAsync(ct);
        return await ResultAsync(batchId, results, started, total, false, null, ct);
    }

    public async Task<AiccBulkActionResult> RetryAsync(string batchId, IReadOnlyList<string>? itemIds, string profile, bool confirmSpend, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Retrying needs the Content Editor role.");
        var doc = await LoadDocAsync(batchId, ct);
        var body = Read(doc);
        var view = await ViewItemsAsync(body, ct);
        var results = new List<AiccBulkItemResult>();
        var reset = new List<string>();

        // A conversion that stopped (a provider error, a time-out, a switch turned off) is resumed: one more paid call each, after the same confirmation.
        var conversions = Choose(view, itemIds).Where(i => i.Retryable && i.AssetId is null)
            .Select(i => (Item: i, JobId: body.Items.FirstOrDefault(x => x.Id == i.Id)?.JobId)).Where(x => x.JobId is not null).ToList();
        if (conversions.Count > 0)
        {
            var estimate = (decimal)Tunables.AiccBulkConvertEstimateUsd.Value;
            var cost = estimate * conversions.Count;
            try
            {
                AiccSpend.RequireConfirmation(cost, confirmSpend, $"converting {conversions.Count} document(s) again");
            }
            catch (ApiException ex) when (ex.ErrorCode == AiccSpend.ConfirmCode)
            {
                results.AddRange(conversions.Select(c => new AiccBulkItemResult(c.Item.Id, c.Item.Title, false, "Waiting for your confirmation of the cost.", estimate)));
                return await ResultAsync(batchId, results, 0, cost, true, ex.Message, ct);
            }

            await spend.EnsureCanSpendAsync(body.Skill, AiccPurposes.Generation, cost, ct);
            foreach (var (item, jobId) in conversions)
            {
                try
                {
                    await jobs.ResumeAsync(jobId!, actor, ct);
                    results.Add(new AiccBulkItemResult(item.Id, item.Title, true, "Conversion started again.", estimate));
                    var i = body.Items.FindIndex(x => x.Id == item.Id);
                    if (i >= 0) body.Items[i] = body.Items[i] with { Retries = body.Items[i].Retries + 1 };
                }
                catch (ApiException ex)
                {
                    results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message, estimate));
                }
            }
        }

        foreach (var item in Choose(view, itemIds))
        {
            if (conversions.Any(c => c.Item.Id == item.Id)) continue;
            if (!item.Retryable || item.AssetId is null || item.VersionId is null)
            {
                if (itemIds is not null)
                    results.Add(new AiccBulkItemResult(item.Id, item.Title, false,
                        item.Stage == AiccBulkStages.Failed && item.AssetId is null
                            ? "Upload a corrected file with the same name to retry an item that could not be imported."
                            : "Only an item whose review failed for a technical reason can be retried."));
                continue;
            }

            try
            {
                // The platform returns the version to CODE VALIDATED (the text is unchanged, so no new version is made); the review below then resumes the
                // failed run, keeping the reviewers that already answered, so none is paid twice.
                await reviews.ReleaseFailedReviewAsync(item.VersionId, actor, ct);
                reset.Add(item.Id);
                var i = body.Items.FindIndex(x => x.Id == item.Id);
                if (i >= 0) body.Items[i] = body.Items[i] with { Retries = body.Items[i].Retries + 1 };
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message));
            }
        }

        await SaveAsync(doc, body, ct);
        if (reset.Count == 0)
            return await ResultAsync(batchId, results, results.Count(r => r.Ok), 0m, false, results.Count == 0 ? "No selected item needs a retry." : null, ct);
        var review = await ReviewAsync(batchId, reset, profile, confirmSpend, false, actor, ct);
        return review with { Results = results.Concat(review.Results).ToList(), Succeeded = review.Succeeded + results.Count(r => r.Ok), Skipped = review.Skipped + results.Count(r => !r.Ok) };
    }

    // Approve, publish

    public async Task<AiccBulkActionResult> ApproveAsync(string batchId, IReadOnlyList<string> itemIds, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve.");
        var body = Read(await LoadDocAsync(batchId, ct));
        var results = new List<AiccBulkItemResult>();
        var ok = 0;
        foreach (var item in Choose(await ViewItemsAsync(body, ct), itemIds))
        {
            if (item.Stage != AiccBulkStages.Passed || item.VersionId is null)
            {
                var blocker = item.Stage == AiccBulkStages.ReadyForTesting
                    ? (item.Detail ?? "The dialogue test of this flagged card has not passed yet.")
                    : $"Only an item whose review passed can be approved; this one is {Label(item.Stage)}." + (string.IsNullOrWhiteSpace(item.Detail) ? "" : " " + item.Detail);
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, blocker, null, item.NextAction));
                continue;
            }

            try
            {
                // The same approval as the single-item screen: every gate, finding rule and second-approval rule applies. Never an override.
                await assets.ApproveAsync(item.VersionId, actor, null, ct);
                ok++;
                results.Add(new AiccBulkItemResult(item.Id, item.Title, true, "Approved."));
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message, null, NextActionForError(ex)));
            }
        }

        await audit.AppendAsync(actor, "bulk.approved", "bulk_batch", batchId, null, new { approved = ok, asked = itemIds.Count }, null, ct);
        await db.SaveChangesAsync(ct);
        return await ResultAsync(batchId, results, ok, 0m, false, null, ct);
    }

    public async Task<AiccBulkActionResult> PublishAsync(
        string batchId, IReadOnlyList<string> itemIds, bool speakingPractice, ClaimsPrincipal user, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can publish.");
        var body = Read(await LoadDocAsync(batchId, ct));
        var results = new List<AiccBulkItemResult>();
        var ok = 0;
        foreach (var item in Choose(await ViewItemsAsync(body, ct), itemIds))
        {
            if (item.Stage != AiccBulkStages.Approved || item.VersionId is null)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false,
                    $"Only approved content can be published here; this item is {Label(item.Stage)}." + (string.IsNullOrWhiteSpace(item.Detail) ? "" : " " + item.Detail),
                    null, item.NextAction));
                continue;
            }

            try
            {
                if (item.VersionStatus == AiccAssetStatuses.Approved) await assets.StageAsync(item.VersionId, actor, ct);
                List<AiccPublishTarget> targets;
                if (body.Skill == AiccSkills.Speaking)
                {
                    var card = await speakingPublish.PrepareCardAsync(item.VersionId, actor, ct);
                    var plan = await speakingPublish.PlanAsync(item.VersionId, ct);
                    if (!plan.GatesPass) throw ApiException.Conflict("aicc_publish_gate_failed", plan.GateRefusal ?? "The publication gates are not met.");
                    targets = [new AiccPublishTarget(AiccSp.TargetCard, plan.CardId ?? card.RefId ?? "")];
                    if (speakingPractice) targets.Add(new AiccPublishTarget(AiccSp.TargetPractice, AiccSp.PracticeLivePatient));
                }
                else
                {
                    var plan = await writingPublish.PrepareTaskAsync(item.VersionId, user, actor, ct);
                    // The website sign-off is a person's attestation of one letter; it is never recorded in bulk.
                    if (plan.SignOff is { Required: true, AllowsPublishing: false })
                        throw ApiException.Conflict("aicc_bulk_signoff_needed", "The website sign-off of this letter is not recorded. Open the item and record it, then publish again.");
                    if (plan.PublishBlockers.Count > 0) throw ApiException.Conflict("aicc_publish_gate_failed", string.Join(" ", plan.PublishBlockers));
                    targets = [new AiccPublishTarget(AiccWrConstants.TargetWebsiteTask, plan.ScenarioId ?? "")];
                }

                await assets.PublishAsync(item.VersionId, targets, actor, ct);
                ok++;
                results.Add(new AiccBulkItemResult(item.Id, item.Title, true, "Published."));
            }
            catch (ApiException ex)
            {
                results.Add(new AiccBulkItemResult(item.Id, item.Title, false, ex.Message, null, NextActionForError(ex)));
            }
        }

        await audit.AppendAsync(actor, "bulk.published", "bulk_batch", batchId, null, new { published = ok, asked = itemIds.Count, speakingPractice }, null, ct);
        await db.SaveChangesAsync(ct);
        return await ResultAsync(batchId, results, ok, 0m, false, null, ct);
    }

    public async Task<AiccSpLibraryPreview> LibraryPreviewAsync(string batchId, IReadOnlyList<string> itemIds, CancellationToken ct)
    {
        var body = Read(await LoadDocAsync(batchId, ct));
        var view = await ViewItemsAsync(body, ct);
        var chosen = Choose(view, itemIds)
            .Where(i => body.Skill == AiccSkills.Speaking && i.AssetId is not null && i.VersionId is not null)
            .Select(i => new AiccSpLibrarySelection(i.AssetId!, i.VersionId!)).Distinct().ToList();
        return await spLibrary.PreviewAsync(chosen, ct);
    }

    public async Task<AiccSpLibraryPublishResult> LibraryPublishAsync(string batchId, IReadOnlyList<string> itemIds, bool confirmed, AiccActor actor, CancellationToken ct)
    {
        var body = Read(await LoadDocAsync(batchId, ct));
        var view = await ViewItemsAsync(body, ct);
        var chosen = Choose(view, itemIds).ToList();
        var resolvable = chosen
            .Where(i => body.Skill == AiccSkills.Speaking && i.AssetId is not null && i.VersionId is not null)
            .Select(i => new AiccSpLibrarySelection(i.AssetId!, i.VersionId!)).Distinct().ToList();
        var result = await spLibrary.PublishAsync(resolvable, confirmed, actor, ct);
        var extras = chosen.Where(i => body.Skill != AiccSkills.Speaking || i.AssetId is null || i.VersionId is null)
            .Select(i =>
            {
                var why = body.Skill != AiccSkills.Speaking
                    ? "This is not a Speaking batch item; the Library release publishes Speaking practice cards only."
                    : i.Detail ?? "This item has no Speaking scenario version to release.";
                return new AiccSpLibraryPublishItem(i.AssetId ?? "", i.VersionId ?? "", i.Title, i.Profession ?? "", i.Category ?? "", false, false, "held", null,
                    why, [new AiccSpLibraryBlocker("not_releasable", why, i.NextAction ?? "Open the item to see its blocker.")]);
            }).ToList();
        if (extras.Count == 0) return result;
        var results = extras.Concat(result.Results).ToList();
        var held = result.Held + extras.Count;
        return result with
        {
            Results = results, Held = held,
            Message = $"{result.Published} published, {result.AlreadyPublished} already published (no duplicate), {held + result.Failed} held.",
        };
    }

    private static IEnumerable<AiccBulkItemView> Choose(IReadOnlyList<AiccBulkItemView> items, IReadOnlyList<string>? ids)
        => ids is null || ids.Count == 0 ? items : items.Where(i => ids.Contains(i.Id, StringComparer.Ordinal));

    private static string NotReviewable(AiccBulkItemView item) => item.Stage switch
    {
        AiccBulkStages.ToConvert => "Convert it first ('Convert documents').",
        AiccBulkStages.Converting => "It is still being converted.",
        AiccBulkStages.Queued or AiccBulkStages.Reviewing => "Already queued or in review; it is not queued twice.",
        AiccBulkStages.Failed when item.Retryable => "Its review failed for a technical reason: use Retry.",
        AiccBulkStages.Failed => item.Detail ?? "It could not be imported.",
        AiccBulkStages.Duplicate => "A duplicate is not reviewed.",
        AiccBulkStages.RequiresCorrections => "It needs corrections first (the automatic checks or the review found problems).",
        _ => $"It is already {Label(item.Stage)}.",
    };

    private static string Label(string stage) => stage.Replace('_', ' ');

    private async Task<AiccBulkActionResult> ResultAsync(
        string batchId, List<AiccBulkItemResult> results, int succeeded, decimal total, bool needsConfirmation, string? message, CancellationToken ct)
        => new(results, succeeded, results.Count(r => !r.Ok), total, needsConfirmation, message, await GetAsync(batchId, ct));

    private async Task<AiccDocument> LoadDocAsync(string batchId, CancellationToken ct)
        => await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == batchId && d.Kind == DocumentKind, ct)
           ?? throw ApiException.NotFound("aicc_bulk_not_found", "That batch does not exist.");

    // shortcut: two people editing the SAME batch at the same moment can overwrite each other's item list (last save wins); the assets themselves are never lost.
    private async Task SaveAsync(AiccDocument doc, AiccBulkBody body, CancellationToken ct)
    {
        doc.BodyJson = JsonSupport.Serialize(body);
        doc.UpdatedAt = AiccHash.NowMicros();
        await db.SaveChangesAsync(ct);
    }

    private static AiccBulkBody Read(AiccDocument doc)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccBulkBody(doc.RefId ?? "", "Batch", []));
        return body with { Items = body.Items ?? [] };
    }

    private static string AssetTypeOf(string skill) => skill == AiccSkills.Writing ? AiccWrConstants.AssetType : AiccSp.AssetType;

    private static string? Str(JsonObject? obj, string name)
        => obj is not null && obj[name] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
