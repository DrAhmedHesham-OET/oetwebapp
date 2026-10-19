using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// THE canonical, admin-editable brand profile Candidate Sami reads (owner order D-016): the one place every approved
/// fact about OET with Dr Ahmed Hesham lives (Dr Hesham, background, teaching approach, platform advantages, the
/// Tutor Book, assessment services, Sami, computer-based practice, verified achievements).
///
/// <para>
/// Sami retrieves these facts through the read-only <c>companion_brand_profile</c> tool at answer time; it never
/// generates promotional facts from memory, and an admin edit is live at once with no prompt change, reindex or
/// deploy. A single row (<see cref="DefaultId"/>); <see cref="Revision"/> is the optimistic-concurrency check on save.
/// A field with no text means "no approved information": Sami says nothing specific about it.
/// </para>
/// </summary>
public class CompanionBrandProfile
{
    public const string DefaultId = "default";

    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = DefaultId;

    /// <summary>The profile document (see <c>BrandProfileDocument</c>). Bounded by the writer, not by the column.</summary>
    public string ProfileJson { get; set; } = "{}";

    /// <summary>Bumped on every save; a PUT must quote the revision it read.</summary>
    public int Revision { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }
}
