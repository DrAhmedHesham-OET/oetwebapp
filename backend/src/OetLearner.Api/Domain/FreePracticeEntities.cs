using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

// Free Practice Campaign (Black Friday 2026, brief of 10 Nov 2026). A promotional allowance that sits BESIDE the billing
// system: it never touches a paid balance, an expiry, a discount or a mentor counter. See docs/FREE-PRACTICE-CAMPAIGN-2026-11-10.md.

public static class FreePracticeCampaignIds
{
    /// <summary>The one campaign row. The tables carry a campaign id so a later campaign can reuse them.</summary>
    public const string Default = "free-practice";
}

/// <summary>Values of <see cref="FreePracticeActivationWave.AudienceMode"/> and <see cref="FreePracticeCampaign.AudienceChoice"/>.</summary>
public static class FreePracticeAudience
{
    /// <summary>Legacy (Black Friday wave 1): every registered account plus anyone who registers while the wave is on. Same rule as <see cref="Both"/>.</summary>
    public const string FirstAll = "FIRST_ALL";

    /// <summary>Legacy: a later ON of the original switch, only accounts created after that ON. Same rule as <see cref="NewOnly"/>.</summary>
    public const string LaterNewOnly = "LATER_NEW_ONLY";

    /// <summary>Addendum A of the 11 Nov 2026 brief: accounts created at or after the campaign's activation timestamp.</summary>
    public const string NewOnly = "NEW_ONLY";

    /// <summary>Accounts already registered before the campaign's activation timestamp; accounts created later never join.</summary>
    public const string ExistingOnly = "EXISTING_ONLY";

    /// <summary>Every existing account at launch plus every account registered while the campaign is active.</summary>
    public const string Both = "BOTH";

    public static bool IsAdminChoice(string? value)
        => value is NewOnly or ExistingOnly or Both;
}

/// <summary>Values of <see cref="FreePracticeCampaign.State"/> (Addendum A3 of the 11 Nov 2026 brief).</summary>
public static class FreePracticeStates
{
    public const string Draft = "draft";
    public const string Scheduled = "scheduled";
    public const string Active = "active";
    public const string Paused = "paused";
    public const string Ended = "ended";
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

/// <summary>
/// One free-practice campaign. <see cref="State"/> is the authority; <see cref="Enabled"/> mirrors "State is active" so an older
/// API instance during a rolling deploy still reads the right switch. <see cref="CurrentActivationId"/> is the campaign's wave: it is
/// kept while the campaign is paused (a pause never mints a new cohort) and cleared when it ends.
/// </summary>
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

    [MaxLength(120)]
    public string Name { get; set; } = "Free practice campaign";

    /// <summary><see cref="FreePracticeStates"/></summary>
    [MaxLength(16)]
    public string State { get; set; } = FreePracticeStates.Draft;

    /// <summary><see cref="FreePracticeAudience"/> (NEW_ONLY, EXISTING_ONLY or BOTH). Fixed once the campaign is active.</summary>
    [MaxLength(16)]
    public string AudienceChoice { get; set; } = FreePracticeAudience.Both;

    /// <summary>The <see cref="FreePracticePolicyVersion"/> that new allowance windows start under.</summary>
    public int CurrentPolicyVersion { get; set; }

    /// <summary>When a scheduled campaign opens (UTC). Its activation timestamp, and so its audience cut-off, is exactly this moment.</summary>
    public DateTimeOffset? ScheduledStartAt { get; set; }

    /// <summary>Optional automatic end (UTC).</summary>
    public DateTimeOffset? ScheduledEndAt { get; set; }

    /// <summary>The activation timestamp: accounts created before it are "existing", at or after it are "new".</summary>
    public DateTimeOffset? ActivatedAt { get; set; }

    public DateTimeOffset? PausedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    [MaxLength(64)]
    public string? EndedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    [MaxLength(64)]
    public string? CreatedBy { get; set; }
}

/// <summary>
/// An immutable policy version of a campaign: the allowance, the window length and the weighted cost of each activity. Every
/// allowance window is stamped with the version it started under, so a later edit never re-prices or revokes a window already open.
/// </summary>
public class FreePracticePolicyVersion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    public int VersionNumber { get; set; }

    /// <summary>Promotional units per window.</summary>
    public int Allowance { get; set; }

    public int WindowHours { get; set; }

    /// <summary>Units one Listening activity costs from the promotional pool (the same as its website credit cost).</summary>
    public int CostListening { get; set; }

    public int CostReading { get; set; }

    public int CostWriting { get; set; }

    /// <summary>One Speaking card (practice).</summary>
    public int CostSpeakingCard { get; set; }

    /// <summary>One AI Speaking exam (two cards, reserved together at Card A so Card B can never be refused).</summary>
    public int CostSpeakingExam { get; set; }

    /// <summary>From when new windows start under this version.</summary>
    public DateTimeOffset EffectiveFrom { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>admin | migration | billing_price_change | rollback</summary>
    [MaxLength(24)]
    public string Source { get; set; } = "admin";

    [MaxLength(400)]
    public string? Reason { get; set; }

    public int? PreviousVersion { get; set; }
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

    /// <summary>Promotional UNITS used in this window (a Letter or Card is two, a Listening or Reading activity one). Legacy windows count attempts, one each.</summary>
    public int UsedCount { get; set; }

    /// <summary>The moment the allowance was used up (stored under its launch name; it is the cooldown's start for any allowance).</summary>
    public DateTimeOffset? EighthUsedAt { get; set; }

    /// <summary>The <see cref="FreePracticePolicyVersion"/> this window started under: its allowance, length and prices are that version's.</summary>
    public int PolicyVersion { get; set; } = 1;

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

    /// <summary>The promotional units this attempt cost (server-set from the window's policy, never from the client). Given back in full on a reversal.</summary>
    public int Units { get; set; } = 1;

    /// <summary>The policy version the cost was taken under.</summary>
    public int PolicyVersion { get; set; } = 1;

    /// <summary>How many times the unit was given back because the attempt could not be created.</summary>
    public int Reversals { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReversedAt { get; set; }
}
