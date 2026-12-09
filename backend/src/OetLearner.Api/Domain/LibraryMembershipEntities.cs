using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// "This item is also in that library" (owner brief 9 Dec 2026, Physiotherapy as an independent video library,
/// docs/PHYSIOTHERAPY-VIDEO-LIBRARY-2026-12-09.md). An item keeps its id, its own scope and its own library; a row here
/// adds it to ANOTHER library (<see cref="VideoVisibilityScopes.LibraryScopes"/>), so copying a Medicine video into the
/// physiotherapy library changes neither the video nor what Medicine learners see. One row per (library, kind, item), so a
/// bulk copy is idempotent. Native items of a library need no row: they carry the library's own scope.
/// </summary>
[Index(nameof(LibraryScope), nameof(ItemKind), nameof(ItemId), IsUnique = true)]
[Index(nameof(LibraryScope), nameof(ItemKind))]
public class LibraryMembership
{
    public const string KindVideo = "video";
    public const string KindCollection = "collection";
    public const string KindMaterialFolder = "materialFolder";
    public const string KindMaterialFile = "materialFile";

    public const string SourceCopy = "copy";
    public const string SourceManual = "manual";

    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal)
    {
        KindVideo, KindCollection, KindMaterialFolder, KindMaterialFile,
    };

    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>The library the item is added to (a <see cref="VideoVisibilityScopes.LibraryScopes"/> value).</summary>
    [MaxLength(32)]
    public string LibraryScope { get; set; } = default!;

    /// <summary>video | collection | materialFolder | materialFile.</summary>
    [MaxLength(24)]
    public string ItemKind { get; set; } = default!;

    /// <summary>LibraryVideo.Id, VideoCategory.Id, MaterialFolder.Id or MaterialFile.Id.</summary>
    [MaxLength(64)]
    public string ItemId { get; set; } = default!;

    /// <summary>copy (the bulk Medicine copy) or manual (one item added by an admin).</summary>
    [MaxLength(16)]
    public string Source { get; set; } = SourceManual;

    /// <summary>The admin who added it; null for rows written by the migration.</summary>
    [MaxLength(64)]
    public string? AddedByAdminId { get; set; }

    public DateTimeOffset AddedAt { get; set; }
}
