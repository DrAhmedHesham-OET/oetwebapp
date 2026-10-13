using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// SAMI query bank (13 Oct 2026): one navigation / intent resolution, for the
/// admin "what are candidates asking and did Sami get it right" view.
///
/// <para>
/// Records, per resolved turn: the canonical intent, the resource and route that
/// were linked, the entitlement result, success or failure, and (through the
/// feedback table, joined on <see cref="MessageId"/>) the learner's verdict.
/// </para>
///
/// <para>
/// PII-minimal by construction. The learner's question is stored (truncated and
/// PII-screened) ONLY for turns the registry could not resolve, because that is
/// the one case an admin needs the wording to add a mapping. Resolved turns carry
/// ids only.
/// </para>
/// </summary>
public class SamiNavigationEvent
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string? ThreadId { get; set; }

    /// <summary>The assistant message that carried the answer (joins feedback).</summary>
    [MaxLength(64)]
    public string? MessageId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>deterministic | assisted | unmatched</summary>
    [MaxLength(16)]
    public string Source { get; set; } = "deterministic";

    /// <summary>
    /// How the intent was found: exact (the fixed vocabulary) | embedding | model |
    /// unresolved. Null on rows written before hybrid matching.
    /// </summary>
    [MaxLength(12)]
    public string? MatchMethod { get; set; }

    /// <summary>True when a remembered wording supplied the intent (no embedding or model call).</summary>
    public bool MatchCached { get; set; }

    [MaxLength(64)]
    public string? IntentId { get; set; }

    /// <summary>Position in the owner's 200-question bank.</summary>
    public int? IntentNumber { get; set; }

    public double Score { get; set; }

    public double Margin { get; set; }

    [MaxLength(64)]
    public string? ResourceId { get; set; }

    /// <summary>The web-relative route that was linked, when one was.</summary>
    [MaxLength(256)]
    public string? Route { get; set; }

    /// <summary>answered | locked | unverified | refused | fact | hint | unresolved</summary>
    [MaxLength(24)]
    public string Outcome { get; set; } = "answered";

    /// <summary>The entitlement / resolution reason: allowed, module_not_entitled, route_unverified ...</summary>
    [MaxLength(48)]
    public string? Reason { get; set; }

    /// <summary>en | ar | mixed</summary>
    [MaxLength(8)]
    public string Language { get; set; } = "en";

    /// <summary>Truncated, PII-screened question text. Only for unresolved or hint turns.</summary>
    [MaxLength(300)]
    public string? QueryText { get; set; }

    /// <summary>Hash of the normalised question, to group repeats.</summary>
    [MaxLength(64)]
    public string? QueryHash { get; set; }
}

/// <summary>
/// An admin correction to the canonical registry that does not need a deploy or
/// a prompt edit (query bank, definition of done: "Admin can ... correct a
/// canonical mapping without changing model prompts").
///
/// <para>
/// Two kinds. <c>resource_route</c>: <see cref="Key"/> is a resource id and
/// <see cref="Value"/> the corrected web-relative route (an empty value is a
/// verification stamp only). <c>intent_variant</c>: <see cref="Key"/> is an
/// intent id and <see cref="Value"/> a wording that must resolve to it.
/// </para>
/// </summary>
public class SamiMappingOverride
{
    public const string KindResourceRoute = "resource_route";
    public const string KindIntentVariant = "intent_variant";

    [Key]
    public Guid Id { get; set; }

    [MaxLength(24)]
    public string Kind { get; set; } = default!;

    [MaxLength(64)]
    public string Key { get; set; } = default!;

    [MaxLength(300)]
    public string Value { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? Note { get; set; }

    public bool Active { get; set; } = true;

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When the route was last confirmed against the deployed web build.</summary>
    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>The build / route-manifest id the confirmation was made against.</summary>
    [MaxLength(64)]
    public string? VerifiedBuild { get; set; }
}
