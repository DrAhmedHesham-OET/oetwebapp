using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Jahshan Listening script downloads (owner brief, 23 Oct 2026).
//
// Materials > Listening > Jahshan > Jahshan Script holds one script PDF per Jahshan exam, titled "9- Practice Test 5" ...
// "14- E2language Test V". For Atlas 10-15 those files were the publisher's own prints (Atlas 14 and 15: web printouts of
// part of Part C). The owner wants the verified scripts there instead: one Complete Script and one Part A / B / C Script per
// exam, the same PDFs as the admin ZIP export (ListeningScriptPdfService.PlanExportAsync), for every profession.
//
//   • Listening materials are SHARED: CourseContentMatrix resolves every folder under "Listening" to the shared scope, so one
//     set of rows in one folder is seen by Medicine, Nursing, Physiotherapy, Pharmacy and the rest. Nothing is duplicated.
//   • The existing "9- Practice Test 5" ... "14- E2language Test V" row of an exam is REPLACED IN PLACE (its media asset is
//     swapped, the row is renamed and keeps its place), so old and new never appear together. The old media asset is not
//     deleted and its id is kept in the audit event.
//   • Part A / B / C rows are added next to it. Rows this sync made are told apart from the publisher's by an audit event per
//     file (never by text a candidate could read); a row an admin archived is left archived.
//   • A PDF is rendered again only when the stored text (or the file name) it is made from changed.
//   • Fail closed: no folder, two folders, or two legacy rows for one exam means that exam is not touched and the report says why.
//   • No generation model and no recogniser is called; the audio, question papers, answer keys and every other row stay as they are.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ListeningScriptMaterialItem(
    int Atlas,
    string Exam,
    string Part,
    string Title,
    string Action,
    string? FileId,
    string? Note);

public sealed record ListeningScriptMaterialsReport(
    bool Applied,
    string FolderPath,
    string? FolderId,
    string? FolderStatus,
    string? FolderAudience,
    IReadOnlyList<string> ProfessionsReached,
    IReadOnlyList<ListeningScriptMaterialItem> Items,
    IReadOnlyList<string> Problems);

public interface IListeningScriptMaterialsService
{
    /// <param name="apply">False: report what would change and write nothing.</param>
    Task<ListeningScriptMaterialsReport> SyncAsync(bool apply, CancellationToken ct);
}

public sealed class ListeningScriptMaterialsService(
    LearnerDbContext db,
    IListeningScriptPdfService pdfs,
    IFileStorage storage,
    IOptions<StorageOptions> storageOptions,
    ILogger<ListeningScriptMaterialsService> logger) : IListeningScriptMaterialsService
{
    internal const string ActorId = "system:listening-script-materials";
    internal const string FileAction = "listening.materials.script_synced";
    internal const string RunAction = "listening.materials.sync_run";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);
    private static readonly string[] FolderPath = ["Listening", "Jahshan", "Jahshan Script"];

    /// <summary>The Jahshan exam behind each Atlas paper, the number the folder files it under, and how its row is titled today.</summary>
    private sealed record Exam(int Atlas, string Label, Regex LegacyTitle)
    {
        /// <summary>"9- Practice Test 5", "10- E2language Test I": the folder's own numbering, one less than the Atlas number.</summary>
        public string FolderTitle => $"{(Atlas - 1).ToString(CultureInfo.InvariantCulture)}- {Label}";
    }

    private static readonly Exam[] Exams =
    [
        new(10, "Practice Test 5", Token(@"practice\s+test\s+5")),
        new(11, "E2language Test I", Token(@"e2\s*language\s+test\s+i")),
        new(12, "E2language Test II", Token(@"e2\s*language\s+test\s+ii")),
        new(13, "E2language Test III", Token(@"e2\s*language\s+test\s+iii")),
        new(14, "E2language Test IV", Token(@"e2\s*language\s+test\s+iv")),
        new(15, "E2language Test V", Token(@"e2\s*language\s+test\s+v")),
    ];

    private static Regex Token(string pattern) =>
        new($@"\b{pattern}\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, MatchTimeout);

    private sealed record ManagedRef(string FileId, string Fingerprint);

    public async Task<ListeningScriptMaterialsReport> SyncAsync(bool apply, CancellationToken ct)
    {
        var problems = new List<string>();
        var items = new List<ListeningScriptMaterialItem>();
        var pathText = string.Join(" > ", FolderPath);

        var folders = await db.MaterialFolders.AsNoTracking().ToListAsync(ct);
        var folderById = folders.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var matches = folders.Where(f => f.Status != ContentStatus.Archived && IsAtPath(f, folderById)).ToList();
        if (matches.Count != 1)
        {
            problems.Add(matches.Count == 0
                ? $"Folder \"{pathText}\" was not found. Nothing was changed."
                : $"{matches.Count} folders match \"{pathText}\". Nothing was changed.");
            return new ListeningScriptMaterialsReport(apply, pathText, null, null, null, [], items, problems);
        }

        var folder = matches[0];
        var scope = CourseContentMatrix.ResolveMaterialScope(folder, folderById);
        var professions = CourseContentMatrix.Professions
            .Where(p => scope.Kind == MaterialScopeKinds.Shared
                || (scope.Kind == MaterialScopeKinds.Profession
                    && string.Equals(scope.ProfessionId, p.Id, StringComparison.OrdinalIgnoreCase)))
            .Select(p => p.Label)
            .ToList();
        var report = (IReadOnlyList<ListeningScriptMaterialItem> done) => new ListeningScriptMaterialsReport(
            apply, pathText, folder.Id, folder.Status.ToString(), EffectiveAudience(folder, folderById), professions, done, problems);

        // Files of the folder: tracked, because an applied run edits them.
        var files = await db.MaterialFiles.Where(f => f.FolderId == folder.Id).ToListAsync(ct);
        var filesById = files.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var managed = await LoadManagedAsync(filesById, ct);

        IReadOnlyList<ListeningScriptExportItem> plan;
        try
        {
            plan = await pdfs.PlanExportAsync(Exams[0].Atlas, Exams[^1].Atlas, failOnMissing: false, ct);
        }
        catch (InvalidOperationException ex)
        {
            problems.Add(ex.Message);
            return report(items);
        }

        var changedRows = false;
        foreach (var exam in Exams)
        {
            ct.ThrowIfCancellationRequested();
            var examPlan = plan.Where(p => p.Atlas == exam.Atlas).ToList();
            if (examPlan.Count == 0)
            {
                problems.Add($"Atlas {exam.Atlas} has no verified stored script yet; its downloads were not touched.");
                continue;
            }

            // The legacy row (the publisher's print) of this exam, found by its title and only among rows this sync did not make.
            var managedIds = managed.Values.Select(m => m.FileId).ToHashSet(StringComparer.Ordinal);
            var legacy = files
                .Where(f => f.Status != ContentStatus.Archived && !managedIds.Contains(f.Id) && exam.LegacyTitle.IsMatch(f.Title))
                .ToList();
            if (legacy.Count > 1 && !managed.ContainsKey((exam.Atlas, "complete")))
            {
                var legacyTitles = string.Join("; ", legacy.Select(f => f.Title));
                problems.Add(
                    $"Atlas {exam.Atlas}: {legacy.Count} existing rows look like its script ({legacyTitles}). Left untouched; archive the extra ones, then update again.");
                continue;
            }

            foreach (var item in examPlan)
            {
                var title = TitleOf(exam, item.Part);
                managed.TryGetValue((exam.Atlas, item.Part), out var known);
                var existing = known is not null && filesById.TryGetValue(known.FileId, out var row) ? row : null;
                var replaceLegacy = existing is null && item.Part == "complete" && legacy.Count == 1 ? legacy[0] : null;
                var target = existing ?? replaceLegacy;

                if (target is { Status: ContentStatus.Archived })
                {
                    items.Add(new(exam.Atlas, exam.Label, item.Part, title, "skipped_archived_by_admin", target.Id, "An administrator archived this file; it was left archived."));
                    continue;
                }

                var current = known is not null && existing is not null
                    && string.Equals(known.Fingerprint, item.Fingerprint, StringComparison.Ordinal)
                    && string.Equals(existing.Title, title, StringComparison.Ordinal);
                if (current)
                {
                    items.Add(new(exam.Atlas, exam.Label, item.Part, title, "up_to_date", existing!.Id, null));
                    continue;
                }

                var action = existing is not null ? "updated" : replaceLegacy is not null ? "replaced_legacy" : "added";
                if (!apply)
                {
                    items.Add(new(exam.Atlas, exam.Label, item.Part, title, "would_" + action, target?.Id,
                        replaceLegacy is not null ? $"Replaces {replaceLegacy.Title}." : null));
                    continue;
                }

                try
                {
                    var media = await StoreAsync(exam, item, title, ct);
                    var now = DateTimeOffset.UtcNow;
                    var previousMedia = target?.MediaAssetId;
                    var previousTitle = target?.Title;
                    var file = target;
                    if (file is null)
                    {
                        file = new MaterialFile
                        {
                            Id = $"mfl_{Guid.NewGuid():N}",
                            FolderId = folder.Id,
                            SubtestCode = "listening",
                            Status = ContentStatus.Published,
                            SortOrder = files.Count == 0 ? 0 : files.Max(f => f.SortOrder) + 1,
                            CreatedBy = ActorId,
                            CreatedAt = now,
                        };
                        db.MaterialFiles.Add(file);
                        files.Add(file);
                        filesById[file.Id] = file;
                    }

                    file.MediaAssetId = media.Id;
                    file.Kind = "pdf";
                    file.Title = title;
                    file.Description = DescriptionOf(exam, item.Part);
                    file.UpdatedAt = now;
                    managed[(exam.Atlas, item.Part)] = new ManagedRef(file.Id, item.Fingerprint);
                    changedRows = true;

                    db.AuditEvents.Add(new AuditEvent
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        OccurredAt = now,
                        ActorId = ActorId,
                        ActorName = nameof(ListeningScriptMaterialsService),
                        Action = FileAction,
                        ResourceType = "MaterialFile",
                        ResourceId = file.Id,
                        Details = JsonSerializer.Serialize(new
                        {
                            exam.Atlas,
                            item.Part,
                            Outcome = action,
                            item.Fingerprint,
                            MediaAssetId = media.Id,
                            PreviousMediaAssetId = previousMedia,
                            PreviousTitle = previousTitle,
                            Title = title,
                            Folder = pathText,
                        }),
                    });
                    await db.SaveChangesAsync(ct);
                    items.Add(new(exam.Atlas, exam.Label, item.Part, title, action, file.Id,
                        replaceLegacy is not null ? $"Replaced {previousTitle}." : null));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Updating the Jahshan script download {Title} failed.", title);
                    db.ChangeTracker.Clear();
                    problems.Add($"Atlas {exam.Atlas} {item.Part}: could not be updated ({ex.GetType().Name}).");
                    return report(items);
                }
            }
        }

        if (apply && changedRows)
        {
            try
            {
                await ResequenceAsync(files, managed, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Putting the Jahshan script downloads in order failed.");
                db.ChangeTracker.Clear();
                problems.Add("The files were updated but their order could not be saved.");
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = ActorId,
                ActorName = nameof(ListeningScriptMaterialsService),
                Action = RunAction,
                ResourceType = "MaterialFolder",
                ResourceId = folder.Id,
                Details = JsonSerializer.Serialize(new { Folder = pathText, Changed = items.Count(i => i.Action is "added" or "updated" or "replaced_legacy"), Problems = problems }),
            });
            await db.SaveChangesAsync(ct);
        }

        return report(items);
    }

    // ── Folder and rows ─────────────────────────────────────────────────────

    private static bool IsAtPath(MaterialFolder folder, IReadOnlyDictionary<string, MaterialFolder> byId)
    {
        var current = folder;
        for (var i = FolderPath.Length - 1; i >= 0; i--)
        {
            if (current is null || !string.Equals(current.Name?.Trim(), FolderPath[i], StringComparison.OrdinalIgnoreCase)) return false;
            if (i == 0) return true;
            if (current.ParentFolderId is null || !byId.TryGetValue(current.ParentFolderId, out var parent)) return false;
            current = parent;
        }

        return false;
    }

    private static string EffectiveAudience(MaterialFolder folder, IReadOnlyDictionary<string, MaterialFolder> byId)
    {
        var current = folder;
        for (var guard = 0; guard < 64; guard++)
        {
            if (current.AudienceMode != MaterialAudienceMode.Inherit) return current.AudienceMode.ToString();
            if (current.ParentFolderId is null || !byId.TryGetValue(current.ParentFolderId, out var parent)) return nameof(MaterialAudienceMode.Inherit);
            current = parent;
        }

        return nameof(MaterialAudienceMode.Inherit);
    }

    /// <summary>The newest sync audit event for each (Atlas, part), kept only while its file is still in the folder.</summary>
    private async Task<Dictionary<(int Atlas, string Part), ManagedRef>> LoadManagedAsync(
        IReadOnlyDictionary<string, MaterialFile> filesById, CancellationToken ct)
    {
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == FileAction && e.ResourceId != null)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.ResourceId, e.Details })
            .ToListAsync(ct);

        var managed = new Dictionary<(int, string), ManagedRef>();
        foreach (var row in rows)
        {
            if (row.ResourceId is null || row.Details is null || !filesById.ContainsKey(row.ResourceId)) continue;
            try
            {
                using var document = JsonDocument.Parse(row.Details);
                var root = document.RootElement;
                if (!root.TryGetProperty("Atlas", out var atlas) || !atlas.TryGetInt32(out var number)) continue;
                var part = root.TryGetProperty("Part", out var p) ? p.GetString() : null;
                var fingerprint = root.TryGetProperty("Fingerprint", out var f) ? f.GetString() : null;
                if (part is null || fingerprint is null) continue;
                managed.TryAdd((number, part), new ManagedRef(row.ResourceId, fingerprint));
            }
            catch (JsonException)
            {
                // An unreadable event is not evidence of a managed file.
            }
        }

        return managed;
    }

    private static string TitleOf(Exam exam, string part) => part == "complete"
        ? $"{exam.FolderTitle} — Complete Listening Script (Atlas {exam.Atlas})"
        : $"{exam.FolderTitle} — Part {part} Listening Script (Atlas {exam.Atlas})";

    private static string DescriptionOf(Exam exam, string part) => part == "complete"
        ? $"Complete script of the recording. Atlas {exam.Atlas}."
        : $"Script of Part {part} of the recording. Atlas {exam.Atlas}.";

    // ── Storage ─────────────────────────────────────────────────────────────

    private async Task<MediaAsset> StoreAsync(Exam exam, ListeningScriptExportItem item, string title, CancellationToken ct)
    {
        var bytes = item.Render();
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var key = ContentAddressed.PublishedKey(storageOptions.Value.ContentUpload.PublishedSubpath, sha, "pdf");
        if (!await storage.ExistsAsync(key, ct))
        {
            using var stream = new MemoryStream(bytes);
            await storage.WriteAsync(key, stream, ct);
        }

        var media = await db.MediaAssets.FirstOrDefaultAsync(m => m.Sha256 == sha && m.Format == "pdf", ct);
        if (media is not null) return media;

        var now = DateTimeOffset.UtcNow;
        var fileName = item.Part == "complete"
            ? $"Atlas {exam.Atlas} - Complete Listening Script.pdf"
            : $"Atlas {exam.Atlas} - Part {item.Part} Listening Script.pdf";
        media = new MediaAsset
        {
            Id = $"med_{Guid.NewGuid():N}",
            OriginalFilename = fileName,
            MimeType = "application/pdf",
            Format = "pdf",
            SizeBytes = bytes.Length,
            StoragePath = key,
            Status = MediaAssetStatus.Ready,
            Sha256 = sha,
            MediaKind = "document",
            UploadedBy = ActorId,
            UploadedAt = now,
            ProcessedAt = now,
        };
        db.MediaAssets.Add(media);
        logger.LogInformation("Stored {Title} as media asset {MediaId} ({Bytes} bytes).", title, media.Id, bytes.Length);
        return media;
    }

    /// <summary>
    /// Keeps the folder's existing order and puts each exam's Part A / B / C rows straight after its complete script.
    /// Only a row whose number changes is written.
    /// </summary>
    private async Task ResequenceAsync(
        List<MaterialFile> files, Dictionary<(int Atlas, string Part), ManagedRef> managed, CancellationToken ct)
    {
        var live = files.Where(f => f.Status != ContentStatus.Archived).ToList();
        if (live.Count == 0) return;

        var partRows = new Dictionary<(int, string), MaterialFile>();
        var completeAtlas = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var ((atlas, part), reference) in managed)
        {
            var row = live.FirstOrDefault(f => string.Equals(f.Id, reference.FileId, StringComparison.Ordinal));
            if (row is null) continue;
            if (part == "complete") completeAtlas[row.Id] = atlas;
            else partRows[(atlas, part)] = row;
        }

        var partIds = partRows.Values.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var ordered = new List<MaterialFile>(live.Count);
        foreach (var file in live.Where(f => !partIds.Contains(f.Id))
                     .OrderBy(f => f.SortOrder)
                     .ThenBy(NumberPrefix)
                     .ThenBy(f => f.Title, StringComparer.Ordinal))
        {
            ordered.Add(file);
            if (!completeAtlas.TryGetValue(file.Id, out var atlas)) continue;
            foreach (var part in new[] { "A", "B", "C" })
            {
                if (partRows.TryGetValue((atlas, part), out var partRow)) ordered.Add(partRow);
            }
        }

        var start = Math.Max(0, live.Min(f => f.SortOrder));
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].SortOrder == start + i) continue;
            ordered[i].SortOrder = start + i;
            ordered[i].UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The leading number of a title such as "10- E2language Test I"; titles without one sort last.</summary>
    private static int NumberPrefix(MaterialFile file)
    {
        var title = file.Title.AsSpan().TrimStart();
        var end = 0;
        while (end < title.Length && char.IsAsciiDigit(title[end])) end++;
        return end > 0 && int.TryParse(title[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : int.MaxValue;
    }
}
