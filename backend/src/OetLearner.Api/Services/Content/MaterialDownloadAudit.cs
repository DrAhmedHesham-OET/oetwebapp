using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Content;

public sealed record MaterialAuditIssue(string FileId, string Title, string Folder, string Code, string Detail);

public sealed record MaterialAuditCategory(string Subtest, int Files, int Passed, int Failed, long Bytes);

public sealed record MaterialAuditFormat(string Format, int Files, long Bytes);

public sealed record MaterialAuditFolder(string FolderId, string Path, int Files, long Bytes, bool NeedsZip64, bool OverArchiveLimit);

public sealed record MaterialAuditFile(string FileId, string Title, string Folder, string Format, long Bytes);

/// <summary>One "folder should hold N files" entry and what it holds. Status: ok | short | over | folder_not_found | bad_entry.</summary>
public sealed record MaterialAuditExpected(string Path, int Expected, int Published, int Drafts, string Status);

public sealed record MaterialDownloadAuditReport(
    DateTimeOffset RanAt,
    bool DeepHashCheck,
    int TotalFiles,
    int PublishedFiles,
    int Passed,
    int Failed,
    long PublishedBytes,
    IReadOnlyList<MaterialAuditCategory> Categories,
    IReadOnlyList<MaterialAuditFormat> Formats,
    IReadOnlyList<MaterialAuditFolder> LargestFolders,
    IReadOnlyList<MaterialAuditFile> LargestFiles,
    IReadOnlyList<MaterialAuditIssue> Issues,
    int IssuesNotListed,
    int ArchiveLimitGb,
    int InPageLimitMb,
    int LinkMinutes,
    IReadOnlyList<MaterialAuditExpected> ExpectedCounts);

/// <summary>
/// On-demand, admin-only inventory of every published Course Materials file (owner brief 23 Nov 2026, download QA gate).
/// It proves that each file a learner can be offered resolves to a real stored object of the recorded size, and
/// lists the folders big enough to need ZIP64. It reads only; it never repairs, never calls a provider and never runs on a schedule.
/// </summary>
public sealed class MaterialDownloadAuditService(LearnerDbContext db, IFileStorage storage, ILogger<MaterialDownloadAuditService> logger)
{
    private const int MaxListedIssues = 300;
    private const long Zip64Threshold = 4L * 1024 * 1024 * 1024;

    public async Task<MaterialDownloadAuditReport> RunAsync(bool deepHashCheck, CancellationToken ct)
    {
        var folders = await db.MaterialFolders.AsNoTracking().ToListAsync(ct);
        var folderById = folders.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var allFiles = await db.MaterialFiles.AsNoTracking().Include(f => f.MediaAsset).ToListAsync(ct);

        var published = allFiles.Where(f => f.Status == ContentStatus.Published).ToList();
        var issues = new List<MaterialAuditIssue>();
        var failedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in published)
        {
            ct.ThrowIfCancellationRequested();
            var problem = await CheckAsync(file, deepHashCheck, ct);
            if (problem is null) continue;

            failedIds.Add(file.Id);
            issues.Add(new MaterialAuditIssue(file.Id, file.Title, FolderPath(file.FolderId, folderById), problem.Value.Code, problem.Value.Detail));
        }

        var categories = published
            .GroupBy(f => string.IsNullOrWhiteSpace(f.SubtestCode) ? "(none)" : f.SubtestCode.ToLowerInvariant())
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new MaterialAuditCategory(
                g.Key,
                g.Count(),
                g.Count(f => !failedIds.Contains(f.Id)),
                g.Count(f => failedIds.Contains(f.Id)),
                g.Sum(f => f.MediaAsset?.SizeBytes ?? 0)))
            .ToList();

        var formats = published
            .GroupBy(f => (f.MediaAsset?.Format ?? "(unknown)").ToLowerInvariant())
            .OrderByDescending(g => g.Sum(f => f.MediaAsset?.SizeBytes ?? 0))
            .Select(g => new MaterialAuditFormat(g.Key, g.Count(), g.Sum(f => f.MediaAsset?.SizeBytes ?? 0)))
            .ToList();

        var largestFiles = published
            .OrderByDescending(f => f.MediaAsset?.SizeBytes ?? 0)
            .Take(10)
            .Select(f => new MaterialAuditFile(f.Id, f.Title, FolderPath(f.FolderId, folderById), f.MediaAsset?.Format ?? "", f.MediaAsset?.SizeBytes ?? 0))
            .ToList();

        var capBytes = Tunables.MaterialsArchiveMaxGb.Value * 1024L * 1024L * 1024L;
        var largestFolders = folders
            .Where(f => f.Status == ContentStatus.Published)
            .Select(f =>
            {
                var (count, bytes) = Subtotal(f.Id, folders, published);
                return new MaterialAuditFolder(f.Id, FolderPath(f.Id, folderById), count, bytes, bytes > Zip64Threshold, bytes > capBytes);
            })
            .Where(f => f.Files > 0)
            .OrderByDescending(f => f.Bytes)
            .Take(15)
            .ToList();

        var passed = published.Count - failedIds.Count;
        logger.LogInformation(
            "Course Materials download audit: {Published} published files, {Passed} passed, {Failed} failed (deep hash check {Deep}).",
            published.Count, passed, failedIds.Count, deepHashCheck);

        return new MaterialDownloadAuditReport(
            DateTimeOffset.UtcNow,
            deepHashCheck,
            allFiles.Count,
            published.Count,
            passed,
            failedIds.Count,
            published.Sum(f => f.MediaAsset?.SizeBytes ?? 0),
            categories,
            formats,
            largestFolders,
            largestFiles,
            issues.Take(MaxListedIssues).ToList(),
            Math.Max(0, issues.Count - MaxListedIssues),
            Tunables.MaterialsArchiveMaxGb.Value,
            Tunables.MaterialsInPageMaxMb.Value,
            Tunables.MaterialsDownloadTicketMinutes.Value,
            CheckExpectedCounts(folders, folderById, allFiles));
    }

    /// <summary>Just the expected-count check, without the per-file storage proof, so Admin Home can show it cheaply.</summary>
    public async Task<List<MaterialAuditExpected>> ExpectedCountsAsync(CancellationToken ct)
    {
        var folders = await db.MaterialFolders.AsNoTracking().ToListAsync(ct);
        var allFiles = await db.MaterialFiles.AsNoTracking().ToListAsync(ct);
        return CheckExpectedCounts(folders, folders.ToDictionary(f => f.Id, StringComparer.Ordinal), allFiles);
    }

    // Owner request 26 Nov 2026 (Benchmark audios were only ever 3 of 20 and nothing flagged it): each listed folder must hold its expected number of published files.
    private static List<MaterialAuditExpected> CheckExpectedCounts(
        List<MaterialFolder> folders, Dictionary<string, MaterialFolder> folderById, List<MaterialFile> allFiles)
    {
        static string Key(string path) => string.Join('/', path.Split('/').Select(p => p.Trim())).ToLowerInvariant();

        var byPath = folders.ToLookup(f => Key(FolderPath(f.Id, folderById)));
        var result = new List<MaterialAuditExpected>();
        foreach (var entry in Tunables.MaterialsExpectedFileCounts.Value)
        {
            var cut = entry.LastIndexOf('=');
            if (cut <= 0 || !int.TryParse(entry[(cut + 1)..].Trim(), out var expected) || expected < 0)
            {
                result.Add(new MaterialAuditExpected(entry, 0, 0, 0, "bad_entry"));
                continue;
            }

            var path = entry[..cut].Trim();
            var ids = byPath[Key(path)].Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            if (ids.Count == 0)
            {
                result.Add(new MaterialAuditExpected(path, expected, 0, 0, "folder_not_found"));
                continue;
            }

            var inFolder = allFiles.Where(f => f.FolderId is not null && ids.Contains(f.FolderId)).ToList();
            var published = inFolder.Count(f => f.Status == ContentStatus.Published);
            var status = published == expected ? "ok" : published < expected ? "short" : "over";
            result.Add(new MaterialAuditExpected(path, expected, published, inFolder.Count - published, status));
        }

        return result;
    }

    private async Task<(string Code, string Detail)?> CheckAsync(MaterialFile file, bool deep, CancellationToken ct)
    {
        var media = file.MediaAsset;
        if (media is null) return ("media_record_missing", "The file points at a media record that does not exist.");
        if (media.Status != MediaAssetStatus.Ready) return ("media_not_ready", $"The media record is '{media.Status}', not Ready.");
        if (string.IsNullOrWhiteSpace(media.StoragePath)) return ("storage_path_missing", "The media record has no storage path.");
        if (media.SizeBytes <= 0) return ("size_unrecorded", "The media record has no byte size, so a download cannot show a total.");
        if (string.IsNullOrWhiteSpace(media.MimeType)) return ("content_type_missing", "The media record has no content type.");

        try
        {
            if (!await storage.ExistsAsync(media.StoragePath, ct)) return ("storage_object_missing", $"No stored object at '{media.StoragePath}'.");
            var actual = await storage.LengthAsync(media.StoragePath, ct);
            if (actual != media.SizeBytes) return ("size_mismatch", $"Recorded {media.SizeBytes} bytes but the stored object is {actual} bytes.");

            if (deep && !string.IsNullOrWhiteSpace(media.Sha256))
            {
                await using var stream = await storage.OpenReadAsync(media.StoragePath, ct);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
                if (!string.Equals(hash, media.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return ("hash_mismatch", "The stored bytes do not match the recorded SHA-256, so the file is damaged.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ("storage_unreadable", $"The stored object could not be read: {ex.GetType().Name}.");
        }

        return null;
    }

    private static (int Files, long Bytes) Subtotal(string folderId, List<MaterialFolder> folders, List<MaterialFile> published)
    {
        var files = 0;
        long bytes = 0;
        var stack = new Stack<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        stack.Push(folderId);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!seen.Add(id)) continue;
            foreach (var file in published.Where(f => f.FolderId == id))
            {
                files++;
                bytes += file.MediaAsset?.SizeBytes ?? 0;
            }

            foreach (var child in folders.Where(f => f.ParentFolderId == id && f.Status == ContentStatus.Published))
            {
                stack.Push(child.Id);
            }
        }

        return (files, bytes);
    }

    private static string FolderPath(string? folderId, Dictionary<string, MaterialFolder> folderById)
    {
        if (folderId is null) return "(root)";
        var parts = new List<string>();
        var current = folderId;
        var guard = 0;
        while (current is not null && folderById.TryGetValue(current, out var folder) && guard++ < 12)
        {
            parts.Insert(0, folder.Name);
            current = folder.ParentFolderId;
        }

        return parts.Count == 0 ? "(unknown folder)" : string.Join(" / ", parts);
    }
}
