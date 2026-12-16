using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.VideoLibrary;

// Admin control of the independent libraries (owner brief 9 Dec 2026, Physiotherapy as an independent video library;
// docs/PHYSIOTHERAPY-VIDEO-LIBRARY-2026-12-09.md; extended on 15 Dec 2026 to the eight Modified Allied Health professions,
// docs/PROFESSION-LEVEL-VIDEO-ACCESS-2026-12-15.md). An item is either NATIVE to a library (a video whose VisibilityScope is
// the library's scope, a materials folder scoped to its profession) or a MEMBER (a LibraryMemberships row: another library's
// item added to it, keeping its id and its own library). Nothing here changes a Medicine learner's view: copying only adds rows.

public sealed record LibraryCopyRequest(
    string? SourceScope,
    string? Subtest,
    string[]? CollectionIds,
    string[]? ExcludeCollectionIds,
    string[]? MaterialFolderIds,
    bool? DryRun);

public sealed record LibraryItemRequest(string? Kind, string? ItemId, bool? IncludeContents);

// Several libraries at once (15 Dec 2026): name them in Scopes, or set AllProfessions to mean every independent library.
public sealed record LibraryMultiCopyRequest(
    string[]? Scopes,
    bool? AllProfessions,
    string? SourceScope,
    string? Subtest,
    string[]? CollectionIds,
    string[]? ExcludeCollectionIds,
    string[]? MaterialFolderIds,
    bool? DryRun,
    bool? AllIndependentLibraries = null);

public sealed record LibraryMultiItemRequest(
    string[]? Scopes, bool? AllProfessions, string? Kind, string? ItemId, bool? IncludeContents,
    bool? AllIndependentLibraries = null);

public sealed record LibraryMultiReplaceRequest(
    string[]? Scopes, bool? AllProfessions, string? Kind, string? RemoveItemId, string? AddItemId, bool? IncludeContents,
    bool? AllIndependentLibraries = null);

public sealed record LibraryMultiLine<T>(string Scope, string Label, T Result);

public sealed record LibraryMultiResult<T>(IReadOnlyList<LibraryMultiLine<T>> Libraries);

public sealed record LibraryCopyCollectionLine(string Id, string Title, int Videos, string Action);

public sealed record LibraryCopyResult(
    bool DryRun,
    string LibraryScope,
    string SourceScope,
    int CollectionsSelected,
    int CollectionsAdded,
    int CollectionsAlreadyIn,
    int VideosSelected,
    int VideosAdded,
    int VideosAlreadyIn,
    int VideosExcluded,
    int MaterialFoldersAdded,
    int MaterialFoldersAlreadyIn,
    IReadOnlyList<LibraryCopyCollectionLine> Collections,
    IReadOnlyList<string> ExcludedCollectionTitles);

public sealed record LibraryItemResult(string Kind, string ItemId, bool Included, bool Changed, int VideosAffected);

public sealed record LibraryCountsDto(
    int Collections, int Videos, int MaterialFolders, int MaterialFiles, int NativeVideosPublished, int NativeVideosNotPublished);

public sealed record LibrarySummaryDto(string Scope, string Label, string ProfessionId, LibraryCountsDto Counts);

public sealed record LibraryCollectionDto(
    string Id, string Title, string Status, int Videos, int PublishedVideos, int NativeVideos, int MemberVideos, bool InLibrary);

public sealed record LibraryVideoDto(
    string Id,
    string Title,
    string Status,
    string? SubtestCode,
    string? VisibilityScope,
    IReadOnlyList<string> Professions,
    bool Native,
    bool Member,
    IReadOnlyList<string> Collections);

public sealed record LibraryVideoPageDto(int Total, int Page, int PageSize, IReadOnlyList<LibraryVideoDto> Items);

public sealed record LibraryPathItemDto(string Id, string Name);

public sealed record LibraryMaterialFolderDto(
    string Id,
    string Name,
    string Status,
    string? ScopeKind,
    string? ProfessionId,
    bool Native,
    bool Member,
    bool ViaParent,
    int ChildFolders,
    int Files);

public sealed record LibraryMaterialFileDto(
    string Id, string Title, string Status, string? SubtestCode, string Kind, bool Member, bool ViaFolder);

public sealed record LibraryMaterialsDto(
    IReadOnlyList<LibraryPathItemDto> Path,
    IReadOnlyList<LibraryMaterialFolderDto> Folders,
    IReadOnlyList<LibraryMaterialFileDto> Files);

public sealed class LibraryAdminService(LearnerDbContext db)
{
    private static readonly Dictionary<string, (string Label, string ProfessionId)> Libraries =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [VideoVisibilityScopes.FullPhysiotherapy] = ("Physiotherapy", "physiotherapy"),
            [VideoVisibilityScopes.FullDentistry] = ("Dentistry", "dentistry"),
            [VideoVisibilityScopes.FullDietetics] = ("Dietetics", "dietetics"),
            [VideoVisibilityScopes.FullOccupationalTherapy] = ("Occupational Therapy", "occupational-therapy"),
            [VideoVisibilityScopes.FullOptometry] = ("Optometry", "optometry"),
            [VideoVisibilityScopes.FullPodiatry] = ("Podiatry", "podiatry"),
            [VideoVisibilityScopes.FullRadiography] = ("Radiography", "radiography"),
            [VideoVisibilityScopes.FullSpeechPathology] = ("Speech Pathology", "speech-pathology"),
            [VideoVisibilityScopes.FullVeterinary] = ("Veterinary Science", "veterinary"),
            // The three core professions can hold shared items too (16 Dec 2026): "All professions" is all twelve.
            [VideoVisibilityScopes.FullMedicine] = ("Medicine", "medicine"),
            [VideoVisibilityScopes.FullNursing] = ("Nursing", "nursing"),
            [VideoVisibilityScopes.FullPharmacy] = ("Pharmacy", "pharmacy"),
        };

    public static string RequireLibrary(string? scope)
    {
        var s = scope?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s) || !Libraries.ContainsKey(s))
        {
            throw ApiException.Validation("invalid_library_scope",
                "Unknown library. Supported: " + string.Join(", ", Libraries.Keys) + ".");
        }
        return s;
    }

    /// <summary>The libraries a multi-library request targets: all twelve professions for "All professions", the nine independent
    /// libraries for "All independent libraries", otherwise the named scopes (each validated, duplicates dropped). At least one is required.</summary>
    internal static List<string> ResolveTargets(string[]? scopes, bool? allProfessions, bool? allIndependentLibraries = null)
    {
        if (allProfessions == true) return Libraries.Keys.Select(k => k.ToUpperInvariant()).ToList();
        if (allIndependentLibraries == true)
        {
            return Libraries.Keys.Where(VideoVisibilityScopes.IsLibraryScope).Select(k => k.ToUpperInvariant()).ToList();
        }
        var named = (scopes ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(RequireLibrary)
            .Distinct(StringComparer.Ordinal).ToList();
        if (named.Count == 0)
        {
            throw ApiException.Validation("library_target_required",
                "Choose at least one profession library, or All professions.");
        }
        return named;
    }

    private static string NormaliseKind(string? kind)
    {
        foreach (var known in LibraryMembership.Kinds)
        {
            if (string.Equals(known, kind?.Trim(), StringComparison.OrdinalIgnoreCase)) return known;
        }
        throw ApiException.Validation("invalid_library_item_kind",
            "Kind must be video, collection, materialFolder or materialFile.");
    }

    // Reads

    public async Task<IReadOnlyList<LibrarySummaryDto>> ListLibrariesAsync(CancellationToken ct)
    {
        var result = new List<LibrarySummaryDto>();
        foreach (var (scope, info) in Libraries)
        {
            result.Add(new LibrarySummaryDto(scope.ToUpperInvariant(), info.Label, info.ProfessionId,
                await CountsAsync(scope.ToUpperInvariant(), ct)));
        }
        return result;
    }

    public async Task<LibrarySummaryDto> GetSummaryAsync(string scopeRaw, CancellationToken ct)
    {
        var scope = RequireLibrary(scopeRaw);
        var info = Libraries[scope];
        return new LibrarySummaryDto(scope, info.Label, info.ProfessionId, await CountsAsync(scope, ct));
    }

    private async Task<LibraryCountsDto> CountsAsync(string scope, CancellationToken ct)
    {
        var counts = await db.LibraryMemberships.AsNoTracking()
            .Where(m => m.LibraryScope == scope)
            .GroupBy(m => m.ItemKind)
            .Select(g => new { Kind = g.Key, N = g.Count() })
            .ToListAsync(ct);
        int Of(string kind) => counts.FirstOrDefault(c => c.Kind == kind)?.N ?? 0;

        var nativePublished = await db.LibraryVideos.AsNoTracking()
            .CountAsync(v => v.VisibilityScope != null && v.VisibilityScope.ToUpper() == scope
                && v.Status == ContentStatus.Published, ct);
        var nativeOther = await db.LibraryVideos.AsNoTracking()
            .CountAsync(v => v.VisibilityScope != null && v.VisibilityScope.ToUpper() == scope
                && v.Status != ContentStatus.Published && v.Status != ContentStatus.Archived, ct);

        return new LibraryCountsDto(
            Of(LibraryMembership.KindCollection), Of(LibraryMembership.KindVideo),
            Of(LibraryMembership.KindMaterialFolder), Of(LibraryMembership.KindMaterialFile),
            nativePublished, nativeOther);
    }

    public async Task<IReadOnlyList<LibraryCollectionDto>> ListCollectionsAsync(string scopeRaw, CancellationToken ct)
    {
        var scope = RequireLibrary(scopeRaw);
        var categories = await db.VideoCategories.AsNoTracking()
            .Where(c => c.Status != ContentStatus.Archived)
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.Title)
            .ToListAsync(ct);
        var items = await db.VideoCategoryItems.AsNoTracking()
            .Select(i => new { i.CategoryId, i.VideoId }).ToListAsync(ct);
        var videos = (await db.LibraryVideos.AsNoTracking()
                .Select(v => new { v.Id, v.VisibilityScope, v.Status }).ToListAsync(ct))
            .ToDictionary(v => v.Id, StringComparer.Ordinal);
        var members = await db.LibraryMemberships.AsNoTracking()
            .Where(m => m.LibraryScope == scope
                && (m.ItemKind == LibraryMembership.KindCollection || m.ItemKind == LibraryMembership.KindVideo))
            .Select(m => new { m.ItemKind, m.ItemId }).ToListAsync(ct);
        var memberCollections = members.Where(m => m.ItemKind == LibraryMembership.KindCollection)
            .Select(m => m.ItemId).ToHashSet(StringComparer.Ordinal);
        var memberVideos = members.Where(m => m.ItemKind == LibraryMembership.KindVideo)
            .Select(m => m.ItemId).ToHashSet(StringComparer.Ordinal);

        return categories.Select(c =>
        {
            var ids = items.Where(i => i.CategoryId == c.Id).Select(i => i.VideoId).Distinct().ToList();
            var inCollection = ids.Where(videos.ContainsKey).Select(id => videos[id]).ToList();
            return new LibraryCollectionDto(
                c.Id, c.Title, StatusLabel(c.Status),
                inCollection.Count,
                inCollection.Count(v => v.Status == ContentStatus.Published),
                inCollection.Count(v => IsNative(v.VisibilityScope, scope)),
                ids.Count(memberVideos.Contains),
                memberCollections.Contains(c.Id));
        }).ToList();
    }

    public async Task<LibraryVideoPageDto> ListVideosAsync(
        string scopeRaw, string? q, string? subtest, string? collectionId, string? filter,
        int page, int pageSize, CancellationToken ct)
    {
        var scope = RequireLibrary(scopeRaw);
        var query = db.LibraryVideos.AsNoTracking().Where(v => v.Status != ContentStatus.Archived);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var needle = q.Trim().ToLower();
            query = query.Where(v => v.Title.ToLower().Contains(needle));
        }
        if (!string.IsNullOrWhiteSpace(subtest))
        {
            var code = subtest.Trim().ToLower();
            query = query.Where(v => v.SubtestCode == code);
        }
        if (!string.IsNullOrWhiteSpace(collectionId))
        {
            var inCollection = db.VideoCategoryItems.AsNoTracking()
                .Where(i => i.CategoryId == collectionId).Select(i => i.VideoId);
            query = query.Where(v => inCollection.Contains(v.Id));
        }

        var members = (await db.LibraryMemberships.AsNoTracking()
                .Where(m => m.LibraryScope == scope && m.ItemKind == LibraryMembership.KindVideo)
                .Select(m => m.ItemId).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var videos = await query.OrderBy(v => v.Title).ToListAsync(ct);
        var rows = videos
            .Select(v => (Video: v, Native: IsNative(v.VisibilityScope, scope), Member: members.Contains(v.Id)))
            .Where(r => (filter?.Trim().ToLowerInvariant()) switch
            {
                "member" => r.Member,
                "native" => r.Native,
                "in" => r.Member || r.Native,
                "out" => !r.Member && !r.Native,
                _ => true,
            })
            .ToList();

        var size = pageSize is < 1 or > 200 ? 50 : pageSize;
        var pageNumber = Math.Max(1, page);
        var slice = rows.Skip((pageNumber - 1) * size).Take(size).ToList();

        var sliceIds = slice.Select(r => r.Video.Id).ToList();
        var titles = await (
            from item in db.VideoCategoryItems.AsNoTracking()
            join category in db.VideoCategories.AsNoTracking() on item.CategoryId equals category.Id
            where sliceIds.Contains(item.VideoId)
            select new { item.VideoId, category.Title }).ToListAsync(ct);
        var titlesByVideo = titles.GroupBy(t => t.VideoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(t => t.Title).Distinct().ToList(), StringComparer.Ordinal);

        return new LibraryVideoPageDto(rows.Count, pageNumber, size, slice.Select(r => new LibraryVideoDto(
            r.Video.Id, r.Video.Title, StatusLabel(r.Video.Status), r.Video.SubtestCode, r.Video.VisibilityScope,
            VideoLibraryAdminService.ParseProfessionIds(r.Video.ProfessionIdsJson),
            r.Native, r.Member,
            titlesByVideo.TryGetValue(r.Video.Id, out var t) ? t : [])).ToList());
    }

    public async Task<LibraryMaterialsDto> BrowseMaterialsAsync(string scopeRaw, string? folderId, CancellationToken ct)
    {
        var scope = RequireLibrary(scopeRaw);
        var professionId = Libraries[scope].ProfessionId;
        var folders = await db.MaterialFolders.AsNoTracking()
            .Where(f => f.Status != ContentStatus.Archived)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name)
            .ToListAsync(ct);
        var byId = folders.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var members = await db.LibraryMemberships.AsNoTracking()
            .Where(m => m.LibraryScope == scope
                && (m.ItemKind == LibraryMembership.KindMaterialFolder || m.ItemKind == LibraryMembership.KindMaterialFile))
            .Select(m => new { m.ItemKind, m.ItemId }).ToListAsync(ct);
        var memberFolders = members.Where(m => m.ItemKind == LibraryMembership.KindMaterialFolder)
            .Select(m => m.ItemId).ToHashSet(StringComparer.Ordinal);
        var memberFiles = members.Where(m => m.ItemKind == LibraryMembership.KindMaterialFile)
            .Select(m => m.ItemId).ToHashSet(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(folderId) && !byId.ContainsKey(folderId))
        {
            throw ApiException.NotFound("material_folder_not_found", "Materials folder not found.");
        }

        // Native = the folder's own profession, inherited from its nearest scoped ancestor or its profession-named root
        // (the same resolution the learner Materials page and the download gate use).
        bool IsNativeFolder(MaterialFolder folder)
        {
            var (kind, profession) = CourseContentMatrix.ResolveMaterialScope(folder, byId);
            return string.Equals(kind, MaterialScopeKinds.Profession, StringComparison.OrdinalIgnoreCase)
                && string.Equals(profession, professionId, StringComparison.OrdinalIgnoreCase);
        }

        bool ViaParent(MaterialFolder folder)
        {
            var current = folder;
            var guard = 0;
            while (current.ParentFolderId is not null && guard++ < 64 && byId.TryGetValue(current.ParentFolderId, out var parent))
            {
                if (memberFolders.Contains(parent.Id)) return true;
                current = parent;
            }
            return false;
        }

        var fileCounts = (await db.MaterialFiles.AsNoTracking()
                .Where(f => f.FolderId != null && f.Status != ContentStatus.Archived)
                .GroupBy(f => f.FolderId!)
                .Select(g => new { FolderId = g.Key, N = g.Count() })
                .ToListAsync(ct))
            .ToDictionary(g => g.FolderId, g => g.N, StringComparer.Ordinal);

        var children = folders
            .Where(f => string.IsNullOrWhiteSpace(folderId) ? f.ParentFolderId is null : f.ParentFolderId == folderId)
            .Select(f => new LibraryMaterialFolderDto(
                f.Id, f.Name, StatusLabel(f.Status), f.ScopeKind, f.ProfessionId,
                IsNativeFolder(f),
                memberFolders.Contains(f.Id),
                ViaParent(f),
                folders.Count(c => c.ParentFolderId == f.Id),
                fileCounts.TryGetValue(f.Id, out var n) ? n : 0))
            .ToList();

        var files = new List<LibraryMaterialFileDto>();
        var path = new List<LibraryPathItemDto>();
        if (!string.IsNullOrWhiteSpace(folderId))
        {
            var current = byId[folderId];
            var viaFolder = memberFolders.Contains(current.Id) || ViaParent(current);
            files = (await db.MaterialFiles.AsNoTracking()
                    .Where(f => f.FolderId == folderId && f.Status != ContentStatus.Archived)
                    .OrderBy(f => f.SortOrder).ThenBy(f => f.Title)
                    .ToListAsync(ct))
                .Select(f => new LibraryMaterialFileDto(
                    f.Id, f.Title, StatusLabel(f.Status), f.SubtestCode, f.Kind, memberFiles.Contains(f.Id), viaFolder))
                .ToList();

            var guard = 0;
            while (guard++ < 64)
            {
                path.Insert(0, new LibraryPathItemDto(current.Id, current.Name));
                if (current.ParentFolderId is null || !byId.TryGetValue(current.ParentFolderId, out var parent)) break;
                current = parent;
            }
        }

        return new LibraryMaterialsDto(path, children, files);
    }

    // Writes

    /// <summary>
    /// Bulk copy of one library's published videos (and optionally named materials folders) into a library. Idempotent: rows that
    /// already exist are counted, never duplicated, and a second run adds nothing. A video in an EXCLUDED collection is never
    /// copied, even when another selected collection also lists it (so an excluded folder's videos stay out of the library, and
    /// their direct links answer 404). The default is a preview; the caller must say dryRun=false to write.
    /// </summary>
    public async Task<LibraryCopyResult> CopyAsync(
        string adminId, string adminName, string scopeRaw, LibraryCopyRequest request, CancellationToken ct)
    {
        var library = RequireLibrary(scopeRaw);
        var source = (request.SourceScope ?? VideoVisibilityScopes.FullMedicine).Trim().ToUpperInvariant();
        if (!VideoVisibilityScopes.All.Contains(source)
            || string.Equals(source, library, StringComparison.Ordinal)
            || string.Equals(source, VideoVisibilityScopes.Shared, StringComparison.Ordinal)
            || IsLockedToOwnCourse(source))
        {
            throw ApiException.Validation("invalid_source_scope",
                "The source must be another course scope such as FULL_MEDICINE. Nursing G9 and independent library videos stay with their own course.");
        }

        var subtest = string.IsNullOrWhiteSpace(request.Subtest) ? null : request.Subtest.Trim().ToLowerInvariant();
        var dryRun = request.DryRun ?? true;
        var excludedIds = Clean(request.ExcludeCollectionIds);
        var explicitIds = Clean(request.CollectionIds);
        var folderIds = Clean(request.MaterialFolderIds);

        if (folderIds.Count > 0)
        {
            var folderIdList = folderIds.ToList();
            var found = (await db.MaterialFolders.AsNoTracking()
                    .Where(f => folderIdList.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            var missing = folderIds.Where(id => !found.Contains(id)).ToList();
            if (missing.Count > 0)
            {
                throw ApiException.Validation("material_folder_not_found",
                    $"Materials folder not found: {string.Join(", ", missing)}.");
            }
        }

        var categories = await db.VideoCategories.AsNoTracking().ToListAsync(ct);
        var items = await db.VideoCategoryItems.AsNoTracking()
            .Select(i => new { i.CategoryId, i.VideoId }).ToListAsync(ct);
        var sourceVideos = (await db.LibraryVideos.AsNoTracking()
                .Where(v => v.Status == ContentStatus.Published
                    && v.VisibilityScope != null && v.VisibilityScope.ToUpper() == source)
                .Select(v => new { v.Id, v.SubtestCode }).ToListAsync(ct))
            .Where(v => subtest is null || string.Equals(v.SubtestCode, subtest, StringComparison.OrdinalIgnoreCase))
            .Select(v => v.Id)
            .ToHashSet(StringComparer.Ordinal);

        var excludedVideoIds = items.Where(i => excludedIds.Contains(i.CategoryId))
            .Select(i => i.VideoId).ToHashSet(StringComparer.Ordinal);

        var candidates = categories
            .Where(c => c.Status == ContentStatus.Published && !excludedIds.Contains(c.Id))
            .Where(c => explicitIds.Count == 0 || explicitIds.Contains(c.Id))
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.Title)
            .ToList();
        var selected = new List<(VideoCategory Category, List<string> VideoIds)>();
        foreach (var category in candidates)
        {
            var ids = items
                .Where(i => i.CategoryId == category.Id
                    && sourceVideos.Contains(i.VideoId) && !excludedVideoIds.Contains(i.VideoId))
                .Select(i => i.VideoId).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Count > 0) selected.Add((category, ids));
        }
        var copyVideoIds = selected.SelectMany(s => s.VideoIds).ToHashSet(StringComparer.Ordinal);
        var videosExcluded = sourceVideos.Count(excludedVideoIds.Contains);

        var existing = await db.LibraryMemberships.AsNoTracking()
            .Where(m => m.LibraryScope == library)
            .Select(m => new { m.ItemKind, m.ItemId }).ToListAsync(ct);
        HashSet<string> Existing(string kind) => existing.Where(e => e.ItemKind == kind)
            .Select(e => e.ItemId).ToHashSet(StringComparer.Ordinal);
        var existingCollections = Existing(LibraryMembership.KindCollection);
        var existingVideos = Existing(LibraryMembership.KindVideo);
        var existingFolders = Existing(LibraryMembership.KindMaterialFolder);

        var lines = selected.Select(s => new LibraryCopyCollectionLine(
            s.Category.Id, s.Category.Title, s.VideoIds.Count,
            existingCollections.Contains(s.Category.Id) && s.VideoIds.All(existingVideos.Contains) ? "already" : "add"))
            .ToList();
        var excludedTitles = categories.Where(c => excludedIds.Contains(c.Id)).Select(c => c.Title).ToList();

        var collectionsAdded = selected.Count(s => !existingCollections.Contains(s.Category.Id));
        var videosAdded = copyVideoIds.Count(id => !existingVideos.Contains(id));
        var foldersAdded = folderIds.Count(id => !existingFolders.Contains(id));

        if (!dryRun)
        {
            await AddRowsAsync(library, LibraryMembership.KindCollection, selected.Select(s => s.Category.Id),
                LibraryMembership.SourceCopy, adminId, ct);
            await AddRowsAsync(library, LibraryMembership.KindVideo, copyVideoIds,
                LibraryMembership.SourceCopy, adminId, ct);
            await AddRowsAsync(library, LibraryMembership.KindMaterialFolder, folderIds,
                LibraryMembership.SourceCopy, adminId, ct);
            Audit(adminId, adminName, "video_library.library_copy", library, new
            {
                source, subtest,
                collections = selected.Count, collectionsAdded,
                videos = copyVideoIds.Count, videosAdded, videosExcluded,
                materialFolders = folderIds.Count, foldersAdded,
                excludedCollections = excludedIds,
            });
            await SaveAsync(ct);
        }

        return new LibraryCopyResult(
            dryRun, library, source,
            selected.Count, collectionsAdded, selected.Count - collectionsAdded,
            copyVideoIds.Count, videosAdded, copyVideoIds.Count - videosAdded, videosExcluded,
            foldersAdded, folderIds.Count - foldersAdded,
            lines, excludedTitles);
    }

    /// <summary>Add ONE item to the library. A collection brings the collection's videos with it (the videos can be removed one by one afterwards).</summary>
    public async Task<LibraryItemResult> AddItemAsync(
        string adminId, string adminName, string scopeRaw, LibraryItemRequest request, CancellationToken ct)
    {
        var library = RequireLibrary(scopeRaw);
        var kind = NormaliseKind(request.Kind);
        var itemId = RequireItemId(request.ItemId);
        var videoIds = await RequireItemAsync(library, kind, itemId, ct);
        if (kind == LibraryMembership.KindVideo && (await ShareableVideoIdsAsync(new List<string> { itemId }, ct)).Count == 0)
        {
            throw ApiException.Validation("library_item_locked",
                "This video stays with its own course (Nursing G9 or an independent library), so learners of another library would not see it.");
        }
        if (videoIds.Count > 0) videoIds = await ShareableVideoIdsAsync(videoIds, ct);

        var added = await AddRowsAsync(library, kind, [itemId], LibraryMembership.SourceManual, adminId, ct);
        if (kind == LibraryMembership.KindCollection)
        {
            added += await AddRowsAsync(library, LibraryMembership.KindVideo, videoIds,
                LibraryMembership.SourceManual, adminId, ct);
        }
        if (added > 0)
        {
            Audit(adminId, adminName, "video_library.library_add", library, new { kind, itemId, videos = videoIds.Count });
            await SaveAsync(ct);
        }
        return new LibraryItemResult(kind, itemId, true, added > 0, videoIds.Count);
    }

    /// <summary>Remove ONE item from the library. Removing a collection also removes its videos, except those another member collection still lists.</summary>
    public async Task<LibraryItemResult> RemoveItemAsync(
        string adminId, string adminName, string scopeRaw, LibraryItemRequest request, CancellationToken ct)
    {
        var library = RequireLibrary(scopeRaw);
        var kind = NormaliseKind(request.Kind);
        var itemId = RequireItemId(request.ItemId);
        var videoIds = await RequireItemAsync(library, kind, itemId, ct);

        var removeVideos = new List<string>();
        if (kind == LibraryMembership.KindCollection && (request.IncludeContents ?? true))
        {
            var otherMemberCollections = (await db.LibraryMemberships.AsNoTracking()
                    .Where(m => m.LibraryScope == library && m.ItemKind == LibraryMembership.KindCollection
                        && m.ItemId != itemId)
                    .Select(m => m.ItemId).ToListAsync(ct))
                .ToList();
            var keep = otherMemberCollections.Count == 0
                ? new HashSet<string>(StringComparer.Ordinal)
                : (await db.VideoCategoryItems.AsNoTracking()
                        .Where(i => otherMemberCollections.Contains(i.CategoryId))
                        .Select(i => i.VideoId).ToListAsync(ct))
                    .ToHashSet(StringComparer.Ordinal);
            removeVideos = videoIds.Where(id => !keep.Contains(id)).ToList();
        }

        var rows = await db.LibraryMemberships
            .Where(m => m.LibraryScope == library
                && ((m.ItemKind == kind && m.ItemId == itemId)
                    || (m.ItemKind == LibraryMembership.KindVideo && removeVideos.Contains(m.ItemId))))
            .ToListAsync(ct);
        if (rows.Count > 0)
        {
            db.LibraryMemberships.RemoveRange(rows);
            Audit(adminId, adminName, "video_library.library_remove", library,
                new { kind, itemId, videosRemoved = rows.Count(r => r.ItemKind == LibraryMembership.KindVideo) });
            await SaveAsync(ct);
        }
        return new LibraryItemResult(kind, itemId, false, rows.Count > 0, removeVideos.Count);
    }

    // Several libraries at once. Each library is processed and audited on its own (so every change stays attributable per
    // profession), and every step is idempotent: if one library fails, run it again and only what is missing is added.

    public async Task<LibraryMultiResult<LibraryCopyResult>> CopyManyAsync(
        string adminId, string adminName, LibraryMultiCopyRequest request, CancellationToken ct)
    {
        var lines = new List<LibraryMultiLine<LibraryCopyResult>>();
        var source = (request.SourceScope ?? VideoVisibilityScopes.FullMedicine).Trim().ToUpperInvariant();
        foreach (var scope in ResolveTargets(request.Scopes, request.AllProfessions, request.AllIndependentLibraries))
        {
            // A library never copies from itself: its own videos are already native to it.
            if (string.Equals(scope, source, StringComparison.Ordinal)) continue;
            var one = new LibraryCopyRequest(
                request.SourceScope, request.Subtest, request.CollectionIds, request.ExcludeCollectionIds,
                request.MaterialFolderIds, request.DryRun);
            lines.Add(new(scope, Libraries[scope].Label, await CopyAsync(adminId, adminName, scope, one, ct)));
        }
        return new(lines);
    }

    public async Task<LibraryMultiResult<LibraryItemResult>> AddItemManyAsync(
        string adminId, string adminName, LibraryMultiItemRequest request, CancellationToken ct)
    {
        var lines = new List<LibraryMultiLine<LibraryItemResult>>();
        foreach (var scope in ResolveTargets(request.Scopes, request.AllProfessions, request.AllIndependentLibraries))
        {
            var one = new LibraryItemRequest(request.Kind, request.ItemId, request.IncludeContents);
            lines.Add(new(scope, Libraries[scope].Label, await NativeAwareAsync(request.Kind, request.ItemId,
                () => AddItemAsync(adminId, adminName, scope, one, ct))));
        }
        return new(lines);
    }

    public async Task<LibraryMultiResult<LibraryItemResult>> RemoveItemManyAsync(
        string adminId, string adminName, LibraryMultiItemRequest request, CancellationToken ct)
    {
        var lines = new List<LibraryMultiLine<LibraryItemResult>>();
        foreach (var scope in ResolveTargets(request.Scopes, request.AllProfessions, request.AllIndependentLibraries))
        {
            var one = new LibraryItemRequest(request.Kind, request.ItemId, request.IncludeContents);
            lines.Add(new(scope, Libraries[scope].Label, await NativeAwareAsync(request.Kind, request.ItemId,
                () => RemoveItemAsync(adminId, adminName, scope, one, ct))));
        }
        return new(lines);
    }

    /// <summary>Replace one shared item by another in each chosen library that holds it: the new one is put in and the old one is
    /// taken out (a collection takes its videos with it unless another member collection lists them), with no re-upload and no new
    /// video id.</summary>
    public async Task<LibraryMultiResult<LibraryItemResult>> ReplaceItemManyAsync(
        string adminId, string adminName, LibraryMultiReplaceRequest request, CancellationToken ct)
    {
        var targets = ResolveTargets(request.Scopes, request.AllProfessions, request.AllIndependentLibraries);
        var kind = NormaliseKind(request.Kind);
        var removeId = RequireItemId(request.RemoveItemId);
        var addId = RequireItemId(request.AddItemId);
        if (string.Equals(removeId, addId, StringComparison.Ordinal))
        {
            throw ApiException.Validation("invalid_library_item", "The replacement must be a different item.");
        }

        var lines = new List<LibraryMultiLine<LibraryItemResult>>();
        foreach (var scope in targets)
        {
            // A library that already holds either item natively has nothing to replace: it keeps both as they are.
            if (await IsNativeItemAsync(scope, kind, removeId, ct) || await IsNativeItemAsync(scope, kind, addId, ct))
            {
                lines.Add(new(scope, Libraries[scope].Label, new LibraryItemResult(kind, addId, true, false, 0)));
                continue;
            }
            // Validates both items for this library before anything changes in it.
            await RequireItemAsync(scope, kind, removeId, ct);
            await RequireItemAsync(scope, kind, addId, ct);
            // Only a library that holds the old item gets the new one: replacing must not widen who sees it.
            if (!await db.LibraryMemberships.AsNoTracking()
                    .AnyAsync(m => m.LibraryScope == scope && m.ItemKind == kind && m.ItemId == removeId, ct))
            {
                lines.Add(new(scope, Libraries[scope].Label, new LibraryItemResult(kind, addId, false, false, 0)));
                continue;
            }
            // Add first: a refusal or failure then leaves the old item where it was, and a re-run finishes the job.
            var added = await AddItemAsync(adminId, adminName, scope, new LibraryItemRequest(kind, addId, request.IncludeContents), ct);
            var removed = await RemoveItemAsync(adminId, adminName, scope,
                new LibraryItemRequest(kind, removeId, request.IncludeContents), ct);
            lines.Add(new(scope, Libraries[scope].Label,
                new LibraryItemResult(kind, addId, true, removed.Changed || added.Changed, added.VideosAffected)));
        }
        return new(lines);
    }

    /// <summary>For the several-library operations: a library that already holds the video natively (a Medicine video, in the Medicine
    /// library) has nothing to add or remove, so it answers "included, unchanged" instead of failing the whole batch.</summary>
    private static async Task<LibraryItemResult> NativeAwareAsync(
        string? kind, string? itemId, Func<Task<LibraryItemResult>> run)
    {
        try
        {
            return await run();
        }
        catch (ApiException ex) when (ex.Code == "library_item_native")
        {
            return new LibraryItemResult(NormaliseKind(kind), itemId!.Trim(), true, false, 0);
        }
    }

    private async Task<bool> IsNativeItemAsync(string library, string kind, string itemId, CancellationToken ct)
    {
        if (kind != LibraryMembership.KindVideo) return false;
        var scope = await db.LibraryVideos.AsNoTracking()
            .Where(v => v.Id == itemId).Select(v => v.VisibilityScope).FirstOrDefaultAsync(ct);
        return IsNative(scope, library);
    }

    private static string RequireItemId(string? itemId)
    {
        var id = itemId?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            throw ApiException.Validation("invalid_library_item", "An item id is required.");
        }
        return id;
    }

    /// <summary>Checks the item exists (and is not native to the library); returns the videos a collection holds (empty otherwise).</summary>
    private async Task<List<string>> RequireItemAsync(string library, string kind, string itemId, CancellationToken ct)
    {
        switch (kind)
        {
            case LibraryMembership.KindVideo:
            {
                var video = await db.LibraryVideos.AsNoTracking()
                    .Where(v => v.Id == itemId).Select(v => new { v.VisibilityScope }).FirstOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("video_not_found", "Video not found.");
                if (IsNative(video.VisibilityScope, library))
                {
                    throw ApiException.Validation("library_item_native",
                        "This video already belongs to the library itself; there is nothing to add or remove.");
                }
                return [];
            }
            case LibraryMembership.KindCollection:
            {
                if (!await db.VideoCategories.AsNoTracking().AnyAsync(c => c.Id == itemId, ct))
                {
                    throw ApiException.NotFound("collection_not_found", "Collection not found.");
                }
                var inCollection = await db.VideoCategoryItems.AsNoTracking()
                    .Where(i => i.CategoryId == itemId).Select(i => i.VideoId).ToListAsync(ct);
                return await db.LibraryVideos.AsNoTracking()
                    .Where(v => inCollection.Contains(v.Id) && v.Status != ContentStatus.Archived
                        && (v.VisibilityScope == null || v.VisibilityScope.ToUpper() != library))
                    .Select(v => v.Id).ToListAsync(ct);
            }
            case LibraryMembership.KindMaterialFolder:
                if (!await db.MaterialFolders.AsNoTracking().AnyAsync(f => f.Id == itemId, ct))
                {
                    throw ApiException.NotFound("material_folder_not_found", "Materials folder not found.");
                }
                return [];
            default:
                if (!await db.MaterialFiles.AsNoTracking().AnyAsync(f => f.Id == itemId, ct))
                {
                    throw ApiException.NotFound("material_file_not_found", "Materials file not found.");
                }
                return [];
        }
    }

    private async Task<int> AddRowsAsync(
        string library, string kind, IEnumerable<string> ids, string source, string adminId, CancellationToken ct)
    {
        var wanted = ids.Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return 0;

        var existing = (await db.LibraryMemberships.AsNoTracking()
                .Where(m => m.LibraryScope == library && m.ItemKind == kind && wanted.Contains(m.ItemId))
                .Select(m => m.ItemId).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var now = DateTimeOffset.UtcNow;
        var added = 0;
        foreach (var id in wanted)
        {
            if (existing.Contains(id)) continue;
            db.LibraryMemberships.Add(new LibraryMembership
            {
                Id = "lm_" + Guid.NewGuid().ToString("N"),
                LibraryScope = library,
                ItemKind = kind,
                ItemId = id,
                Source = source,
                AddedByAdminId = adminId,
                AddedAt = now,
            });
            added++;
        }
        return added;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two admins changed the same item at once (unique index); nothing was half-written.
            db.ChangeTracker.Clear();
            throw ApiException.Conflict("library_changed_concurrently",
                "The library changed while you were saving. Refresh and try again.");
        }
    }

    private void Audit(string adminId, string adminName, string action, string library, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = adminId,
            ActorName = adminName,
            Action = action,
            ResourceType = "video_library",
            ResourceId = library,
            Details = JsonSerializer.Serialize(details),
            OccurredAt = DateTimeOffset.UtcNow,
        });

    private static HashSet<string> Clean(string[]? ids)
        => (ids ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
            .ToHashSet(StringComparer.Ordinal);

    private static bool IsNative(string? visibilityScope, string library)
        => string.Equals(visibilityScope?.Trim(), library, StringComparison.OrdinalIgnoreCase);

    /// <summary>VideoEntitlementService keeps these locked to their own course, so a membership row elsewhere would show nothing.</summary>
    private static bool IsLockedToOwnCourse(string? visibilityScope)
        => VideoVisibilityScopes.IsNursingG9(visibilityScope) || VideoVisibilityScopes.IsLibraryScope(visibilityScope);

    private async Task<List<string>> ShareableVideoIdsAsync(List<string> videoIds, CancellationToken ct)
    {
        var videos = await db.LibraryVideos.AsNoTracking()
            .Where(v => videoIds.Contains(v.Id))
            .Select(v => new { v.Id, v.VisibilityScope })
            .ToListAsync(ct);
        return videos.Where(v => !IsLockedToOwnCourse(v.VisibilityScope)).Select(v => v.Id).ToList();
    }

    private static string StatusLabel(ContentStatus status) => VideoLibraryAdminService.StatusLabel(status);
}
