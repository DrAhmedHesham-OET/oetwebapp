using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// Listening Recalls "Resume Learning" (owner brief 28 Nov 2026): one row per (learner, recall set) holding the saved
/// place. Words are referenced by <see cref="VocabularyTerm.Id"/> only (never a page, scroll position or row number).
/// The row survives a reset (and access expiry) so an older queued write from another device cannot bring a cleared
/// place back.
/// </summary>
[Index(nameof(UserId), nameof(SetCode), IsUnique = true)]
public class RecallStudyProgress
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>Stable lowercase recall-set code (<see cref="RecallSetTag.Code"/>).</summary>
    [MaxLength(64)]
    public string SetCode { get; set; } = default!;

    /// <summary>The last studied (or bookmarked) word: the resume point.</summary>
    [MaxLength(64)]
    public string? LastTermId { get; set; }

    /// <summary>That word's catalogue sort key, so "next" still resolves to the nearest surviving word when it is
    /// deleted, merged, archived, moved out of the set or locked.</summary>
    [MaxLength(128)]
    public string? LastTermSortKey { get; set; }

    /// <summary>When the resume-point word was studied. The "All" view shows the set with the latest value.</summary>
    public DateTimeOffset? LastStudiedAt { get; set; }

    /// <summary>Server time of the newest change to the resume point; an older queued write cannot move it back.</summary>
    public DateTimeOffset? PointerAt { get; set; }

    /// <summary>The device that made that change, with its own save counter: saves from one device are ordered by the
    /// counter, so network delay can never reorder them.</summary>
    [MaxLength(64)]
    public string? PointerDeviceId { get; set; }

    public long PointerDeviceSeq { get; set; }

    /// <summary>Set by "Stop here". Undo is offered only while it is still the resume point.</summary>
    [MaxLength(64)]
    public string? BookmarkTermId { get; set; }

    [MaxLength(64)]
    public string? BookmarkPreviousTermId { get; set; }

    [MaxLength(128)]
    public string? BookmarkPreviousSortKey { get; set; }

    public DateTimeOffset? BookmarkPreviousStudiedAt { get; set; }

    /// <summary>True when the bookmark itself added the studied mark, so undo removes it again.</summary>
    public bool BookmarkAddedStudy { get; set; }

    /// <summary>Last "Reset progress": writes from before this moment are ignored.</summary>
    public DateTimeOffset? ResetAt { get; set; }

    /// <summary>Optimistic-concurrency version; also lets a client ignore an older answer.</summary>
    [ConcurrencyCheck]
    public long Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One unique studied word per (learner, recall set). Replays never add a second row.</summary>
[Index(nameof(UserId), nameof(SetCode), nameof(TermId), IsUnique = true)]
public class RecallStudiedTerm
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string SetCode { get; set; } = default!;

    [MaxLength(64)]
    public string TermId { get; set; } = default!;

    public DateTimeOffset FirstStudiedAt { get; set; }
}
