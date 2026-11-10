using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

// Free Practice Campaign (Black Friday 2026, brief of 10 Nov 2026). A promotional allowance that sits BESIDE the billing
// system: it never touches a paid balance, an expiry, a discount or a mentor counter. See docs/FREE-PRACTICE-CAMPAIGN-2026-11-10.md.

public static class FreePracticeCampaignIds
{
    /// <summary>The one campaign row. The tables carry a campaign id so a later campaign can reuse them.</summary>
    public const string Default = "free-practice";
}

/// <summary>Values of <see cref="FreePracticeActivationWave.AudienceMode"/>.</summary>
public static class FreePracticeAudience
{
    /// <summary>The first-ever ON: every registered account plus anyone who registers while the wave is on.</summary>
    public const string FirstAll = "FIRST_ALL";

    /// <summary>Every later ON: only accounts created after that ON.</summary>
    public const string LaterNewOnly = "LATER_NEW_ONLY";
}

/// <summary>Values of <see cref="FreePracticeUsage.FundingSource"/>. Only PROMO rows ever touch an allowance window.</summary>
public static class FreePracticeFunding
{
    public const string Promo = "PROMO";

    /// <summary>The attempt was paid for by the account's own entitlement (credits, a package or unlimited access).</summary>
    public const string Paid = "PAID";

    /// <summary>The attempt is a permanently free sample, which stays free under its original rules.</summary>
    public const string PermanentFree = "PERMANENT_FREE";
}

/// <summary>Values of <see cref="FreePracticeUsage.Outcome"/>.</summary>
public static class FreePracticeOutcomes
{
    public const string Committed = "committed";
    public const string Reversed = "reversed";
}

/// <summary>The switch. <see cref="CurrentActivationId"/> is set only while the campaign is ON.</summary>
public class FreePracticeCampaign
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = FreePracticeCampaignIds.Default;

    public bool Enabled { get; set; }

    /// <summary>Set once, by the first-ever ON; it is what makes that ON the only one that covers existing accounts.</summary>
    public DateTimeOffset? FirstActivatedAt { get; set; }

    [MaxLength(64)]
    public string? CurrentActivationId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedBy { get; set; }
}

/// <summary>One ON. Immutable apart from the single OFF stamp.</summary>
public class FreePracticeActivationWave
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    public int SequenceNumber { get; set; }

    public DateTimeOffset ActivatedAt { get; set; }

    public DateTimeOffset? DeactivatedAt { get; set; }

    /// <summary><see cref="FreePracticeAudience"/></summary>
    [MaxLength(16)]
    public string AudienceMode { get; set; } = FreePracticeAudience.LaterNewOnly;

    [MaxLength(64)]
    public string ActivatedBy { get; set; } = default!;

    [MaxLength(64)]
    public string? DeactivatedBy { get; set; }

    /// <summary>Accounts enrolled by the first-activation cohort migration (0 for every later wave).</summary>
    public int CohortEnrolled { get; set; }
}

/// <summary>An account's single enrolment in the campaign. Never reissued for the same campaign and account.</summary>
public class FreePracticeEnrolment
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string FirstWaveId { get; set; } = default!;

    public DateTimeOffset EnrolledAt { get; set; }
}

/// <summary>An account's allowance window. Calculated only on the server, in UTC.</summary>
public class FreePracticeWindow
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>The first free attempt of this window; the window refreshes 24 hours after it unless it was exhausted.</summary>
    public DateTimeOffset WindowStartedAt { get; set; }

    public int UsedCount { get; set; }

    public DateTimeOffset? EighthUsedAt { get; set; }

    /// <summary>Set the moment the allowance is used up; ends exactly one window (24 h) after that use.</summary>
    public DateTimeOffset? CooldownUntil { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// The promotional ledger and the attempt funding record: one row per attempt the campaign paid for, unique per campaign and
/// attempt key (the stable key makes a retry, resume or second device reuse the same row). Holds no assessment content.
/// </summary>
public class FreePracticeUsage
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    [MaxLength(64)]
    public string WaveId { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>The stable attempt reference (attempt id, session id or ledger reference) the unit was spent on.</summary>
    [MaxLength(200)]
    public string AttemptKey { get; set; } = default!;

    /// <summary>listening | reading | writing | speaking</summary>
    [MaxLength(16)]
    public string Skill { get; set; } = default!;

    [MaxLength(32)]
    public string Mode { get; set; } = default!;

    /// <summary><see cref="FreePracticeFunding"/></summary>
    [MaxLength(16)]
    public string FundingSource { get; set; } = FreePracticeFunding.Promo;

    /// <summary><see cref="FreePracticeOutcomes"/></summary>
    [MaxLength(16)]
    public string Outcome { get; set; } = FreePracticeOutcomes.Committed;

    [MaxLength(200)]
    public string? OutcomeReason { get; set; }

    /// <summary>How many times the unit was given back because the attempt could not be created.</summary>
    public int Reversals { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReversedAt { get; set; }
}
