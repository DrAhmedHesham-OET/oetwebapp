using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// One admin-set value of a registered backend tunable (owner directive 2026-10-23: every backend tunable is editable from
/// the admin panel). A row exists only while an admin has overridden the built-in default; deleting it ("reset") returns the
/// tunable to the default declared in code (<c>Services/Tunables</c>). The value is stored as invariant text and validated
/// against the tunable's definition on write and again on read.
/// </summary>
public class AdminTunable
{
    [Key]
    [MaxLength(128)]
    public string Key { get; set; } = default!;

    public string ValueJson { get; set; } = default!;

    [MaxLength(128)]
    public string? UpdatedBy { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
