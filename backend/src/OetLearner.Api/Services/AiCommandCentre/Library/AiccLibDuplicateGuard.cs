using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Originality / duplicate guard (F08, AT-X3). Pure word 5-gram Jaccard similarity of an asset version's text against the other Command Centre assets
// of the same skill. Flagged versions are listed and never silently published: the publish gate below refuses a near-duplicate of PUBLISHED content
// until a Super Admin records a written override (document kind duplicate_override). Reference material outside the Command Centre bank is not
// searched: the Command Centre holds no such corpus today, and this guard never claims to.

public sealed record AiccLibDuplicateMatch(
    string AssetId, string VersionId, int VersionNumber, string Title, string AssetType, string? Status, bool IsPublished, double Similarity, int SharedShingles);

public sealed record AiccLibDuplicateScan(IReadOnlyList<AiccLibDuplicateMatch> Matches, int Compared, bool Truncated);

public sealed record AiccLibDuplicateReport(
    string? VersionId, string Skill, double Threshold, int ComparedAssets, bool Truncated, bool Flagged, bool OverrideRecorded,
    IReadOnlyList<AiccLibDuplicateMatch> Matches);

public sealed record AiccLibDuplicatePair(string VersionIdA, string TitleA, string VersionIdB, string TitleB, double Similarity, int SharedShingles);

public sealed record AiccLibDuplicateBatch(double Threshold, IReadOnlyList<AiccLibDuplicateReport> Reports, IReadOnlyList<AiccLibDuplicatePair> InternalPairs);

public sealed class AiccLibDuplicateOverrideBody
{
    public string VersionId { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public string Reason { get; set; } = "";
    public string RecordedBy { get; set; } = "";
    public DateTimeOffset RecordedAt { get; set; }
    public List<string> Matches { get; set; } = [];
}

public interface IAiccLibDuplicateGuard
{
    /// <summary>Near matches of an arbitrary text against the assets of one skill. Other modules call this before they offer a new draft.</summary>
    Task<AiccLibDuplicateScan> FindNearMatchesAsync(string skill, string text, string? excludeAssetId, double? threshold, bool publishedOnly, int maxResults, CancellationToken ct);

    Task<AiccLibDuplicateReport> CheckVersionAsync(string versionId, double? threshold, CancellationToken ct);

    Task<AiccLibDuplicateReport> CheckTextAsync(string skill, string text, double? threshold, CancellationToken ct);

    /// <summary>The publication check: the version against assets that are published now. Used by the publish gate.</summary>
    Task<AiccLibDuplicateReport> CheckForPublicationAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct);

    Task<AiccLibDuplicateBatch> CheckBatchAsync(IReadOnlyList<string> versionIds, double? threshold, CancellationToken ct);

    Task<AiccLibDuplicateReport> RecordOverrideAsync(string versionId, string reason, AiccActor actor, CancellationToken ct);
}

public sealed class AiccLibDuplicateGuard(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccLibDuplicateGuard
{
    private const int MaxBatchVersions = 50;
    private const int ChunkSize = 100;
    private const int OverrideReasonMin = 20;

    private static double ThresholdOf(double? requested)
        => requested is { } value ? Math.Clamp(value, 0.05, 1) : Tunables.AiccLibDuplicateThreshold.Value;

    /// <summary>One compared asset: the version the comparison uses (its published version when only published content is compared, else its
    /// current version) and that version's phrase set, built once.</summary>
    private sealed record Candidate(
        string AssetId, string Title, string AssetType, string VersionId, int VersionNumber, string Status, string? PublishedVersionId, HashSet<ulong> Set);

    private sealed record CandidatePool(IReadOnlyList<Candidate> Items, bool Truncated);

    /// <summary>Loads the other assets of one skill and builds each one's phrase set. Archived assets (flag or archived version) and QA Lab
    /// fixtures are never candidates. Content is read in chunks and only the phrase sets are kept.</summary>
    private async Task<CandidatePool> LoadCandidatesAsync(string skill, string? excludeAssetId, bool publishedOnly, int size, CancellationToken ct)
    {
        var cap = Tunables.AiccLibDuplicateMaxCandidates.Value;
        var assetQuery = db.AiccAssets.AsNoTracking()
            .Where(a => a.Skill == skill && !a.IsArchived && a.AssetType != AiccLibStatuses.QaCaseAssetType);
        if (!string.IsNullOrEmpty(excludeAssetId)) assetQuery = assetQuery.Where(a => a.Id != excludeAssetId);
        var liveVersions = db.AiccAssetVersions.AsNoTracking().Where(v => v.Status != AiccAssetStatuses.Archived);

        var joined = publishedOnly
            ? assetQuery.Where(a => a.PublishedVersionId != null).Join(liveVersions, a => a.PublishedVersionId!, v => v.Id, (a, v) => new { Asset = a, Version = v })
            : assetQuery.Where(a => a.CurrentVersionId != null).Join(liveVersions, a => a.CurrentVersionId!, v => v.Id, (a, v) => new { Asset = a, Version = v });

        var rows = await joined.OrderBy(x => x.Asset.Id)
            .Select(x => new
            {
                x.Asset.Id, x.Asset.Title, x.Asset.AssetType, x.Asset.PublishedVersionId,
                VersionId = x.Version.Id, x.Version.VersionNumber, x.Version.Status,
            })
            .Take(cap + 1).ToListAsync(ct);
        var truncated = rows.Count > cap;
        if (truncated) rows = rows.Take(cap).ToList();

        var items = new List<Candidate>(rows.Count);
        for (var offset = 0; offset < rows.Count; offset += ChunkSize)
        {
            var chunk = rows.Skip(offset).Take(ChunkSize).ToList();
            var versionIds = chunk.Select(c => c.VersionId).ToList();
            var contents = await db.AiccAssetVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id))
                .Select(v => new { v.Id, v.ContentJson }).ToListAsync(ct);
            var byId = contents.ToDictionary(c => c.Id, c => c.ContentJson, StringComparer.Ordinal);
            foreach (var row in chunk)
            {
                if (!byId.TryGetValue(row.VersionId, out var content)) continue;
                items.Add(new Candidate(row.Id, row.Title, row.AssetType, row.VersionId, row.VersionNumber, row.Status, row.PublishedVersionId,
                    AiccLibShingles.Set(AiccLibContent.PlainText(content), size)));
            }
        }

        return new CandidatePool(items, truncated);
    }

    /// <summary>Compares one phrase set with every candidate (skipping the asset's own) and returns the matches at or above the threshold,
    /// most similar first, with how many assets were compared.</summary>
    private static (List<AiccLibDuplicateMatch> Matches, int Compared) Compare(
        HashSet<ulong> target, IReadOnlyList<Candidate> pool, string? excludeAssetId, double limit, int maxResults)
    {
        var matches = new List<AiccLibDuplicateMatch>();
        var compared = 0;
        foreach (var candidate in pool)
        {
            if (excludeAssetId is not null && string.Equals(candidate.AssetId, excludeAssetId, StringComparison.Ordinal)) continue;
            compared++;
            var similarity = AiccLibShingles.Jaccard(target, candidate.Set, out var shared);
            if (similarity >= limit)
                matches.Add(new AiccLibDuplicateMatch(candidate.AssetId, candidate.VersionId, candidate.VersionNumber, candidate.Title, candidate.AssetType,
                    candidate.Status, candidate.PublishedVersionId == candidate.VersionId, Math.Round(similarity, 4), shared));
        }

        var ordered = matches.OrderByDescending(m => m.Similarity).ThenBy(m => m.AssetId, StringComparer.Ordinal).Take(Math.Clamp(maxResults, 1, 100)).ToList();
        return (ordered, compared);
    }

    public async Task<AiccLibDuplicateScan> FindNearMatchesAsync(
        string skill, string text, string? excludeAssetId, double? threshold, bool publishedOnly, int maxResults, CancellationToken ct)
    {
        var limit = ThresholdOf(threshold);
        var size = Tunables.AiccLibDuplicateShingleWords.Value;
        var target = AiccLibShingles.Set(text, size);
        if (target.Count == 0) return new AiccLibDuplicateScan([], 0, false);

        var pool = await LoadCandidatesAsync(skill, excludeAssetId, publishedOnly, size, ct);
        var (matches, compared) = Compare(target, pool.Items, null, limit, maxResults);
        return new AiccLibDuplicateScan(matches, compared, pool.Truncated);
    }

    public async Task<AiccLibDuplicateReport> CheckVersionAsync(string versionId, double? threshold, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == versionId)
            .Select(v => new { v.Id, v.AssetId, v.ContentJson, v.ContentHash }).FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var assetId = version.AssetId;
        var asset = await db.AiccAssets.AsNoTracking().Where(a => a.Id == assetId).Select(a => new { a.Id, a.Skill }).FirstOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");

        var limit = ThresholdOf(threshold);
        var scan = await FindNearMatchesAsync(asset.Skill, AiccLibContent.PlainText(version.ContentJson), asset.Id, limit, publishedOnly: false, 25, ct);
        var overridden = scan.Matches.Count > 0 && await HasOverrideAsync(version.Id, version.ContentHash, ct);
        return new AiccLibDuplicateReport(version.Id, asset.Skill, limit, scan.Compared, scan.Truncated, scan.Matches.Count > 0, overridden, scan.Matches);
    }

    public async Task<AiccLibDuplicateReport> CheckTextAsync(string skill, string text, double? threshold, CancellationToken ct)
    {
        if (!AiccSkills.All.Contains(skill, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_skill_invalid", "Skill must be writing, speaking, reading or listening.");
        if (string.IsNullOrWhiteSpace(text))
            throw ApiException.Validation("aicc_text_required", "Provide the text to check.");
        var limit = ThresholdOf(threshold);
        var scan = await FindNearMatchesAsync(skill, text, null, limit, publishedOnly: false, 25, ct);
        return new AiccLibDuplicateReport(null, skill, limit, scan.Compared, scan.Truncated, scan.Matches.Count > 0, false, scan.Matches);
    }

    public async Task<AiccLibDuplicateReport> CheckForPublicationAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        var limit = ThresholdOf(null);
        var scan = await FindNearMatchesAsync(asset.Skill, AiccLibContent.PlainText(version.ContentJson), asset.Id, limit, publishedOnly: true, 10, ct);
        var overridden = scan.Matches.Count > 0 && await HasOverrideAsync(version.Id, version.ContentHash, ct);
        return new AiccLibDuplicateReport(version.Id, asset.Skill, limit, scan.Compared, scan.Truncated, scan.Matches.Count > 0, overridden, scan.Matches);
    }

    public async Task<AiccLibDuplicateBatch> CheckBatchAsync(IReadOnlyList<string> versionIds, double? threshold, CancellationToken ct)
    {
        var ids = versionIds.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw ApiException.Validation("aicc_versions_required", "Provide at least one version to check.");
        if (ids.Count > MaxBatchVersions)
            throw ApiException.Validation("aicc_batch_too_large", $"A duplicate batch check accepts at most {MaxBatchVersions} versions.");

        var limit = ThresholdOf(threshold);
        var size = Tunables.AiccLibDuplicateShingleWords.Value;
        var rows = await (from v in db.AiccAssetVersions.AsNoTracking()
                          join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                          where ids.Contains(v.Id)
                          select new { v.Id, v.AssetId, v.ContentJson, v.ContentHash, a.Title, a.Skill }).ToListAsync(ct);

        // The other assets' phrase sets are built once per skill and reused for every version of the batch (not once per version).
        var pools = new Dictionary<string, CandidatePool>(StringComparer.Ordinal);
        var reports = new List<AiccLibDuplicateReport>();
        var sets = new List<(string Id, string Title, HashSet<ulong> Set)>();
        foreach (var id in ids)
        {
            var found = rows.FirstOrDefault(r => r.Id == id);
            if (found is null) continue;
            var shingles = AiccLibShingles.Set(AiccLibContent.PlainText(found.ContentJson), size);
            sets.Add((found.Id, found.Title, shingles));

            if (!pools.TryGetValue(found.Skill, out var pool))
            {
                pool = await LoadCandidatesAsync(found.Skill, null, publishedOnly: false, size, ct);
                pools[found.Skill] = pool;
            }

            var matches = new List<AiccLibDuplicateMatch>();
            var compared = 0;
            if (shingles.Count > 0) (matches, compared) = Compare(shingles, pool.Items, found.AssetId, limit, 25);
            var overridden = matches.Count > 0 && await HasOverrideAsync(found.Id, found.ContentHash, ct);
            reports.Add(new AiccLibDuplicateReport(found.Id, found.Skill, limit, compared, pool.Truncated, matches.Count > 0, overridden, matches));
        }

        var pairs = new List<AiccLibDuplicatePair>();
        for (var first = 0; first < sets.Count; first++)
        {
            for (var second = first + 1; second < sets.Count; second++)
            {
                var similarity = AiccLibShingles.Jaccard(sets[first].Set, sets[second].Set, out var shared);
                if (similarity >= limit)
                    pairs.Add(new AiccLibDuplicatePair(sets[first].Id, sets[first].Title, sets[second].Id, sets[second].Title, Math.Round(similarity, 4), shared));
            }
        }

        return new AiccLibDuplicateBatch(limit, reports, pairs.OrderByDescending(p => p.Similarity).ToList());
    }

    public async Task<AiccLibDuplicateReport> RecordOverrideAsync(string versionId, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can override a near-duplicate finding.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < OverrideReasonMin)
            throw ApiException.Validation("aicc_override_reason_required", $"A written reason of at least {OverrideReasonMin} characters is required.");
        if (reason.Length > 1000) throw ApiException.Validation("aicc_override_reason_long", "The reason may be at most 1000 characters.");

        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var assetId = version.AssetId;
        var asset = await db.AiccAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");

        var report = await CheckForPublicationAsync(asset, version, ct);
        if (report.Matches.Count == 0)
            throw ApiException.Conflict("aicc_no_duplicate", "This version has no near-duplicate of published content, so there is nothing to override.");

        await tx.RunAsync(async () =>
        {
            var body = new AiccLibDuplicateOverrideBody
            {
                VersionId = versionId,
                ContentHash = version.ContentHash,
                Reason = reason.Trim(),
                RecordedBy = actor.Name,
                RecordedAt = DateTimeOffset.UtcNow,
                Matches = report.Matches.Select(m => $"{m.Title} ({m.Similarity:P0}) {m.AssetId}").ToList(),
            };
            AiccLibDocs.Add(db, AiccLibDocumentKinds.DuplicateOverride, versionId, "active", body, actor.Id);
            await audit.AppendAsync(actor, "duplicate.override_recorded", "asset_version", versionId, null,
                new { version.ContentHash, matches = body.Matches }, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return report with { OverrideRecorded = true };
    }

    private async Task<bool> HasOverrideAsync(string versionId, string contentHash, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccLibDocumentKinds.DuplicateOverride && d.RefId == versionId && d.Status == "active").ToListAsync(ct);
        return docs.Any(d => string.Equals(AiccLibDocs.Read<AiccLibDuplicateOverrideBody>(d).ContentHash, contentHash, StringComparison.Ordinal));
    }
}

/// <summary>Refuses publication of a version that is a near-duplicate of published content unless a Super Admin recorded an override for that exact
/// content. Switched by <c>aicc.library.duplicate_gate_enabled</c> (on by default). Known limit: neither an asset nor a version records the asset it
/// was derived from (<c>ParentVersionId</c> is the same asset's version lineage), so a deliberate variant of a published asset, such as a persona
/// variant (F18), scores as a near-duplicate of its source and needs a Super Admin override; the guard cannot exempt it on its own.</summary>
public sealed class AiccLibDuplicatePublishGate(IAiccLibDuplicateGuard guard) : IAiccPublishGate
{
    public async Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (!Tunables.AiccLibDuplicateGateEnabled.Value) return null;
        var report = await guard.CheckForPublicationAsync(asset, version, ct);
        if (!report.Flagged || report.OverrideRecorded) return null;

        var listed = string.Join("; ", report.Matches.Take(3).Select(m => $"'{m.Title}' ({m.Similarity:P0} the same)"));
        return $"This version is a near-duplicate of published content: {listed}. Review it on the Library tab (duplicate check). "
               + "A Super Admin can record a written override for this exact content if the similarity is acceptable.";
    }
}

/// <summary>Optionally requires a passing export fidelity check of the exact content before publication. Switched by
/// <c>aicc.library.fidelity_gate_enabled</c> (off by default).</summary>
public sealed class AiccLibFidelityPublishGate(LearnerDbContext db) : IAiccPublishGate
{
    public async Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (!Tunables.AiccLibFidelityGateEnabled.Value) return null;
        var versionId = version.Id;
        var doc = await db.AiccDocuments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Kind == AiccLibDocumentKinds.ExportFidelity && d.RefId == versionId, ct);
        var record = doc is null ? null : AiccLibDocs.Read<AiccLibFidelityRecord>(doc);
        if (record is null)
            return "The export fidelity check has not been run for this version. Run it on the Library tab before publishing.";
        if (!string.Equals(record.ContentHash, version.ContentHash, StringComparison.Ordinal))
            return "The last export fidelity check was made on different content. Run it again before publishing.";
        return record.AllMatch ? null : "The last export fidelity check found a mismatch between an export and the approved text. Fix it and run the check again before publishing.";
    }
}
