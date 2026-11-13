using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Library views (spec section 10): universal search, bulk actions with per-item results, where-used of any version across every place it appears,
// and a text comparison of two versions of an asset. Read-only except bulk archive, which goes through the one state machine.

public sealed record AiccLibSearchQuery(
    string? Text, string? Skill, string? Profession, string? Topic, string? AssetType, string? Difficulty, string? Author, string? Status,
    string? Approval, string? Target, string? BundleId, string? Model, DateTimeOffset? Since, DateTimeOffset? Until, bool IncludeArchived,
    string? Sort, int Skip, int Take);

public sealed record AiccLibSearchItem(
    string AssetId, string Skill, string? Profession, string AssetType, string? Topic, string? Difficulty, string Title, bool IsArchived,
    bool RequiresSecondApproval, string CurrentVersionId, int CurrentVersionNumber, string CurrentStatus, string? PublishedVersionId, string Author,
    string? SourceBundleId, string? Model, int ApprovalCount, IReadOnlyList<string> Targets, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccLibSearchResult(int Total, int Skip, int Take, IReadOnlyList<AiccLibSearchItem> Items);

public sealed record AiccLibVersionRef(string VersionId, int VersionNumber, string Status, string ContentHash, DateTimeOffset CreatedAt);

public sealed record AiccLibDiffLine(string Path, string Change, string? Before, string? After, IReadOnlyList<AiccLibDiffSegment> Segments);

public sealed record AiccLibVersionComparison(
    string AssetId, string AssetTitle, AiccLibVersionRef From, AiccLibVersionRef To, bool Identical, int Added, int Removed, int Changed, int Unchanged,
    bool Truncated, IReadOnlyList<AiccLibDiffLine> Lines);

public sealed record AiccLibWhereUsedEntry(string Kind, string Reference, string Status, string Detail, DateTimeOffset? At);

public sealed record AiccLibVersionWhereUsed(string VersionId, string AssetId, string AssetTitle, int VersionNumber, string Status, IReadOnlyList<AiccLibWhereUsedEntry> Entries);

public sealed record AiccLibBulkExport(string FileName, byte[] Bytes, IReadOnlyList<AiccLibBulkItem> Items);

public sealed record AiccLibBulkManifestItem(string VersionId, bool Ok, string? FileName, string? Fingerprint, string? Message);

public interface IAiccLibLibrary
{
    Task<AiccLibSearchResult> SearchAsync(AiccLibSearchQuery query, CancellationToken ct);
    Task<AiccLibVersionComparison> CompareAsync(string fromVersionId, string toVersionId, CancellationToken ct);
    Task<AiccLibVersionWhereUsed> WhereUsedAsync(string versionId, CancellationToken ct);
    Task<IReadOnlyList<AiccLibBulkItem>> BulkArchiveAsync(IReadOnlyList<string> assetIds, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccLibBulkExport> BulkExportAsync(IReadOnlyList<string> versionIds, string format, AiccActor actor, CancellationToken ct);
}

public sealed class AiccLibLibraryService(LearnerDbContext db, IAiccAssetService assets, IAiccLibExporter exporter) : IAiccLibLibrary
{
    private const int MaxDiffLines = 500;
    private const int MaxSegmentedLines = 200;

    // ── Search ──────────────────────────────────────────────────────────────

    public async Task<AiccLibSearchResult> SearchAsync(AiccLibSearchQuery request, CancellationToken ct)
    {
        var maxPage = Tunables.AiccLibSearchMaxPage.Value;
        var take = Math.Clamp(request.Take <= 0 ? 25 : request.Take, 1, maxPage);
        var skip = Math.Max(0, request.Skip);

        // QA Lab fixtures are not library content. Archiving moves the version to "archived" through the state machine and does not set the asset's
        // own flag, so an archived asset is one whose flag is set OR whose current version is archived.
        var query = db.AiccAssets.AsNoTracking().Where(a => a.AssetType != AiccLibStatuses.QaCaseAssetType)
            .Join(db.AiccAssetVersions.AsNoTracking(), a => a.CurrentVersionId!, v => v.Id, (a, v) => new { Asset = a, Version = v });

        if (!request.IncludeArchived) query = query.Where(x => !x.Asset.IsArchived && x.Version.Status != AiccAssetStatuses.Archived);

        var skill = AiccLibText.Blank(request.Skill)?.ToLowerInvariant();
        if (skill is not null) query = query.Where(x => x.Asset.Skill == skill);

        var profession = AiccLibText.Blank(request.Profession)?.ToLowerInvariant();
        if (profession is not null) query = query.Where(x => x.Asset.Profession != null && x.Asset.Profession.ToLower() == profession);

        var topic = AiccLibText.Blank(request.Topic)?.ToLowerInvariant();
        if (topic is not null) query = query.Where(x => x.Asset.Topic != null && x.Asset.Topic.ToLower().Contains(topic));

        var assetType = AiccLibText.Blank(request.AssetType)?.ToLowerInvariant();
        if (assetType is not null) query = query.Where(x => x.Asset.AssetType.ToLower() == assetType);

        var difficulty = AiccLibText.Blank(request.Difficulty)?.ToLowerInvariant();
        if (difficulty is not null) query = query.Where(x => x.Asset.Difficulty != null && x.Asset.Difficulty.ToLower() == difficulty);

        var author = AiccLibText.Blank(request.Author);
        if (author is not null) query = query.Where(x => x.Version.Author == author || x.Asset.CreatedBy == author);

        var status = AiccLibText.Blank(request.Status)?.ToLowerInvariant();
        if (status is not null) query = query.Where(x => x.Version.Status == status);

        var bundleId = AiccLibText.Blank(request.BundleId);
        if (bundleId is not null) query = query.Where(x => x.Version.SourceBundleId == bundleId);

        var text = AiccLibText.Blank(request.Text);
        if (text is not null)
        {
            var term = text.ToLowerInvariant();
            query = query.Where(x => x.Asset.Title.ToLower().Contains(term)
                                     || (x.Asset.Topic != null && x.Asset.Topic.ToLower().Contains(term))
                                     || x.Asset.Id == text || x.Version.Id == text);
        }

        var approval = AiccLibText.Blank(request.Approval)?.ToLowerInvariant();
        if (approval == "approved")
            query = query.Where(x => db.AiccApprovals.Any(p => p.AssetVersionId == x.Version.Id && p.Decision != "rejected"));
        else if (approval == "none")
            query = query.Where(x => !db.AiccApprovals.Any(p => p.AssetVersionId == x.Version.Id && p.Decision != "rejected"));

        var model = AiccLibText.Blank(request.Model);
        if (model is not null)
        {
            var bundleIds = await db.AiccReleaseBundles.AsNoTracking().Where(b => b.ModelConfigJson.Contains(model)).Select(b => b.Id).ToListAsync(ct);
            query = query.Where(x => x.Version.SourceBundleId != null && bundleIds.Contains(x.Version.SourceBundleId));
        }

        var target = AiccLibText.Blank(request.Target);
        if (target is not null)
        {
            var colon = target.IndexOf(':');
            var kind = colon > 0 ? target[..colon].Trim() : target;
            var reference = colon > 0 ? target[(colon + 1)..].Trim() : "";
            query = reference.Length == 0
                ? query.Where(x => db.AiccPublications.Any(p => p.Status == AiccPublicationStatuses.Published
                                                                && p.AssetVersionId == x.Asset.PublishedVersionId && p.TargetKind == kind))
                : query.Where(x => db.AiccPublications.Any(p => p.Status == AiccPublicationStatuses.Published
                                                               && p.AssetVersionId == x.Asset.PublishedVersionId && p.TargetKind == kind && p.TargetRef == reference));
        }

        if (request.Since is { } since) query = query.Where(x => x.Asset.UpdatedAt >= since);
        if (request.Until is { } until) query = query.Where(x => x.Asset.UpdatedAt <= until);

        var total = await query.CountAsync(ct);

        var sort = (request.Sort ?? "").Trim().ToLowerInvariant();
        var ordered = sort switch
        {
            "title" => query.OrderBy(x => x.Asset.Title).ThenBy(x => x.Asset.Id),
            "created" => query.OrderByDescending(x => x.Asset.CreatedAt).ThenBy(x => x.Asset.Id),
            _ => query.OrderByDescending(x => x.Asset.UpdatedAt).ThenBy(x => x.Asset.Id),
        };

        var page = await ordered.Skip(skip).Take(take).Select(x => new
        {
            x.Asset.Id, x.Asset.Skill, x.Asset.Profession, x.Asset.AssetType, x.Asset.Topic, x.Asset.Difficulty, x.Asset.Title, x.Asset.IsArchived,
            x.Asset.RequiresSecondApproval, x.Asset.PublishedVersionId, x.Asset.CreatedAt, x.Asset.UpdatedAt,
            VersionId = x.Version.Id, VersionNumber = x.Version.VersionNumber, VersionStatus = x.Version.Status, x.Version.Author, x.Version.SourceBundleId,
        }).ToListAsync(ct);

        var versionIds = page.Select(r => r.VersionId).ToList();
        var publishedIds = page.Where(r => r.PublishedVersionId != null).Select(r => r.PublishedVersionId!).ToList();
        var bundleKeys = page.Where(r => r.SourceBundleId != null).Select(r => r.SourceBundleId!).Distinct(StringComparer.Ordinal).ToList();

        var approvals = await db.AiccApprovals.AsNoTracking()
            .Where(p => versionIds.Contains(p.AssetVersionId) && p.Decision != "rejected")
            .Select(p => new { p.AssetVersionId, p.Approver }).ToListAsync(ct);
        var publications = await db.AiccPublications.AsNoTracking()
            .Where(p => publishedIds.Contains(p.AssetVersionId) && p.Status == AiccPublicationStatuses.Published)
            .Select(p => new { p.AssetVersionId, p.TargetKind, p.TargetRef }).ToListAsync(ct);
        var bundles = await db.AiccReleaseBundles.AsNoTracking().Where(b => bundleKeys.Contains(b.Id))
            .Select(b => new { b.Id, b.ModelConfigJson }).ToListAsync(ct);
        var modelByBundle = bundles.ToDictionary(b => b.Id, b => ModelLabel(b.ModelConfigJson), StringComparer.Ordinal);

        var items = page.Select(r => new AiccLibSearchItem(
            r.Id, r.Skill, r.Profession, r.AssetType, r.Topic, r.Difficulty, r.Title, r.IsArchived || r.VersionStatus == AiccAssetStatuses.Archived, r.RequiresSecondApproval,
            r.VersionId, r.VersionNumber, r.VersionStatus, r.PublishedVersionId, r.Author, r.SourceBundleId,
            r.SourceBundleId is not null && modelByBundle.TryGetValue(r.SourceBundleId, out var label) ? label : null,
            approvals.Where(p => p.AssetVersionId == r.VersionId).Select(p => p.Approver).Distinct(StringComparer.Ordinal).Count(),
            publications.Where(p => p.AssetVersionId == r.PublishedVersionId).Select(p => $"{p.TargetKind}:{p.TargetRef}").OrderBy(t => t, StringComparer.Ordinal).ToList(),
            r.CreatedAt, r.UpdatedAt)).ToList();

        return new AiccLibSearchResult(total, skip, take, items);
    }

    private static string? ModelLabel(string modelConfigJson)
    {
        var provider = AiccJson.GetString(modelConfigJson, "provider");
        var model = AiccJson.GetString(modelConfigJson, "model");
        if (string.IsNullOrWhiteSpace(model)) return null;
        return string.IsNullOrWhiteSpace(provider) ? model : $"{provider} / {model}";
    }

    // ── Compare ─────────────────────────────────────────────────────────────

    public async Task<AiccLibVersionComparison> CompareAsync(string fromVersionId, string toVersionId, CancellationToken ct)
    {
        var rows = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == fromVersionId || v.Id == toVersionId).ToListAsync(ct);
        var left = rows.FirstOrDefault(v => v.Id == fromVersionId) ?? throw ApiException.NotFound("aicc_version_not_found", "The first version does not exist.");
        var right = rows.FirstOrDefault(v => v.Id == toVersionId) ?? throw ApiException.NotFound("aicc_version_not_found", "The second version does not exist.");
        if (!string.Equals(left.AssetId, right.AssetId, StringComparison.Ordinal))
            throw ApiException.Validation("aicc_compare_mismatch", "Compare two versions of the same asset.");

        var assetId = left.AssetId;
        var title = await db.AiccAssets.AsNoTracking().Where(a => a.Id == assetId).Select(a => a.Title).FirstOrDefaultAsync(ct) ?? "";

        var leftMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var leftOrder = new List<string>();
        foreach (var line in AiccAssetText.Flatten(left.ContentJson))
        {
            if (!leftMap.ContainsKey(line.Key)) leftOrder.Add(line.Key);
            leftMap[line.Key] = line.Value;
        }

        var rightMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var rightOrder = new List<string>();
        foreach (var line in AiccAssetText.Flatten(right.ContentJson))
        {
            if (!rightMap.ContainsKey(line.Key)) rightOrder.Add(line.Key);
            rightMap[line.Key] = line.Value;
        }

        var paths = leftOrder.Concat(rightOrder.Where(p => !leftMap.ContainsKey(p))).ToList();
        var diffLines = new List<AiccLibDiffLine>();
        int added = 0, removed = 0, changed = 0, unchanged = 0;
        var truncated = false;
        var segmented = 0;
        foreach (var path in paths)
        {
            var inLeft = leftMap.TryGetValue(path, out var before);
            var inRight = rightMap.TryGetValue(path, out var after);
            AiccLibDiffLine? entry = null;
            if (inLeft && inRight)
            {
                if (string.Equals(before, after, StringComparison.Ordinal))
                {
                    unchanged++;
                    continue;
                }

                changed++;
                var segments = segmented < MaxSegmentedLines ? AiccLibDiff.Words(before, after) : Array.Empty<AiccLibDiffSegment>();
                if (segmented < MaxSegmentedLines) segmented++;
                entry = new AiccLibDiffLine(path, "changed", before, after, segments);
            }
            else if (inLeft)
            {
                removed++;
                entry = new AiccLibDiffLine(path, "removed", before, null, Array.Empty<AiccLibDiffSegment>());
            }
            else
            {
                added++;
                entry = new AiccLibDiffLine(path, "added", null, after, Array.Empty<AiccLibDiffSegment>());
            }

            if (diffLines.Count < MaxDiffLines) diffLines.Add(entry);
            else truncated = true;
        }

        return new AiccLibVersionComparison(
            assetId, title,
            new AiccLibVersionRef(left.Id, left.VersionNumber, left.Status, left.ContentHash, left.CreatedAt),
            new AiccLibVersionRef(right.Id, right.VersionNumber, right.Status, right.ContentHash, right.CreatedAt),
            string.Equals(left.ContentHash, right.ContentHash, StringComparison.Ordinal), added, removed, changed, unchanged, truncated, diffLines);
    }

    // ── Where used ──────────────────────────────────────────────────────────

    public async Task<AiccLibVersionWhereUsed> WhereUsedAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == versionId)
            .Select(v => new { v.Id, v.AssetId, v.VersionNumber, v.Status }).FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var assetId = version.AssetId;
        var title = await db.AiccAssets.AsNoTracking().Where(a => a.Id == assetId).Select(a => a.Title).FirstOrDefaultAsync(ct) ?? "";
        var entries = new List<AiccLibWhereUsedEntry>();

        // Publication targets (live, staged, and past): the website, mocks and practice sections the version was released to.
        var publications = await db.AiccPublications.AsNoTracking().Where(p => p.AssetVersionId == versionId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        foreach (var publication in publications)
            entries.Add(new AiccLibWhereUsedEntry("publication", $"{publication.TargetKind}:{publication.TargetRef}", publication.Status, "Release target", publication.CreatedAt));

        // Tutor Books compiled from this exact version.
        var books = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccLibDocumentKinds.TutorBookBuild && d.BodyJson.Contains(versionId)).OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        foreach (var book in books)
        {
            var body = AiccLibDocs.Read<AiccLibTutorBookBuildBody>(book);
            if (body.Items.Any(i => i.VersionId == versionId))
                entries.Add(new AiccLibWhereUsedEntry("tutor_book", book.RefId ?? book.Id, book.Status ?? "built", $"Tutor Book '{body.Title}' ({body.Format})", book.CreatedAt));
        }

        // Mock assembly plans that include the asset.
        var plans = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccLibDocumentKinds.MockAssemblyPlan && d.BodyJson.Contains(assetId)).OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        foreach (var plan in plans)
        {
            var body = AiccLibDocs.Read<AiccLibPlanBody>(plan);
            if (body.Items.Any(i => i.AssetId == assetId))
                entries.Add(new AiccLibWhereUsedEntry("mock_plan", plan.Id, plan.Status ?? "proposed", $"Assembled {body.Skill} mock plan", plan.CreatedAt));
        }

        // Exports of this version (from the audit trail: format and time only).
        var exportsMade = await db.AiccAuditEntries.AsNoTracking()
            .Where(a => a.EntityKind == "asset_version" && a.EntityId == versionId && a.Action == "export.created")
            .OrderByDescending(a => a.Seq).Take(20).Select(a => new { a.AfterJson, a.OccurredAt }).ToListAsync(ct);
        foreach (var made in exportsMade)
            entries.Add(new AiccLibWhereUsedEntry("export", FormatOf(made.AfterJson), "created", "Exported file", made.OccurredAt));

        return new AiccLibVersionWhereUsed(version.Id, assetId, title, version.VersionNumber, version.Status, entries);
    }

    private static string FormatOf(string? afterJson)
    {
        if (string.IsNullOrWhiteSpace(afterJson)) return "export";
        try
        {
            using var doc = JsonDocument.Parse(afterJson);
            return doc.RootElement.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String ? format.GetString() ?? "export" : "export";
        }
        catch (JsonException)
        {
            return "export";
        }
    }

    // ── Bulk actions ────────────────────────────────────────────────────────

    private static List<string> CleanIds(IReadOnlyList<string> ids, string noun)
    {
        var cleaned = (ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (cleaned.Count == 0) throw ApiException.Validation("aicc_items_required", $"Choose at least one {noun}.");
        var cap = Tunables.AiccLibBulkMaxItems.Value;
        if (cleaned.Count > cap) throw ApiException.Validation("aicc_bulk_too_large", $"A bulk action handles at most {cap} items; you chose {cleaned.Count}.");
        return cleaned;
    }

    public async Task<IReadOnlyList<AiccLibBulkItem>> BulkArchiveAsync(IReadOnlyList<string> assetIds, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Archiving needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required.");
        var ids = CleanIds(assetIds, "asset");

        var results = new List<AiccLibBulkItem>();
        foreach (var id in ids)
        {
            try
            {
                var row = await db.AiccAssets.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.CurrentVersionId, a.Title }).FirstOrDefaultAsync(ct);
                if (row?.CurrentVersionId is null)
                {
                    results.Add(new AiccLibBulkItem(id, false, "The asset does not exist."));
                    continue;
                }

                // The state machine decides: a draft or reviewed version can be archived by an editor; released content needs a Super Admin.
                var view = await assets.TransitionAsync(row.CurrentVersionId, AiccAssetStatuses.Archived, actor, reason.Trim(), ct);
                results.Add(new AiccLibBulkItem(id, true, $"'{row.Title}' version {view.VersionNumber} archived."));
            }
            catch (ApiException ex)
            {
                // A refused item leaves the rest of the batch intact; drop anything the failed call left half-tracked.
                db.ChangeTracker.Clear();
                results.Add(new AiccLibBulkItem(id, false, ex.Message));
            }
        }

        return results;
    }

    public async Task<AiccLibBulkExport> BulkExportAsync(IReadOnlyList<string> versionIds, string format, AiccActor actor, CancellationToken ct)
    {
        var chosen = AiccLibExportService.NormalizeFormat(format);
        var ids = CleanIds(versionIds, "version");

        var results = new List<AiccLibBulkItem>();
        var manifest = new List<AiccLibBulkManifestItem>();
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
            {
                try
                {
                    var file = await exporter.ExportAsync(id, chosen, actor, ct);
                    var name = file.FileName;
                    if (!used.Add(name))
                    {
                        var dot = name.LastIndexOf('.');
                        name = dot > 0 ? $"{name[..dot]}-{id[..Math.Min(8, id.Length)]}{name[dot..]}" : $"{name}-{id}";
                        used.Add(name);
                    }

                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    await using (var entryStream = entry.Open())
                    {
                        await entryStream.WriteAsync(file.Bytes, ct);
                    }

                    results.Add(new AiccLibBulkItem(id, true, name));
                    manifest.Add(new AiccLibBulkManifestItem(id, true, name, file.Fingerprint, null));
                }
                catch (ApiException ex)
                {
                    db.ChangeTracker.Clear();
                    results.Add(new AiccLibBulkItem(id, false, ex.Message));
                    manifest.Add(new AiccLibBulkManifestItem(id, false, null, null, ex.Message));
                }
            }

            var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            await using (var manifestStream = manifestEntry.Open())
            {
                var json = JsonSupport.Serialize(new { format = chosen, exportedAt = DateTimeOffset.UtcNow, items = manifest });
                await manifestStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(json), ct);
            }
        }

        var fileName = $"aicc-export-{chosen}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip";
        return new AiccLibBulkExport(fileName, stream.ToArray(), results);
    }
}
