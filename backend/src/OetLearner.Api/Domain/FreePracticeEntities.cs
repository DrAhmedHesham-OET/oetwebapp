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

/// <summary>
/// Values of <see cref="FreePracticePolicyVersion.Period"/> (brief of 5 Dec 2026, requirement 2): how long one allowance lasts.
/// <see cref="Day"/>, <see cref="Week"/> and <see cref="Month"/> are rolling windows from the learner's own first use: the next window opens exactly
/// one day, one week or one calendar month later in the learner's own time zone (a Tuesday first use returns the following Tuesday; 12 Oct returns 12 Nov).
/// <see cref="Hours"/> is the earlier fixed-length rule (a window of <c>WindowHours</c> whose cooldown starts at the debit that used the allowance up);
/// it is only ever read, never offered, so a window already open under it finishes exactly as it started.
/// </summary>
public static class FreePracticePeriod
{
    public const string Hours = "hours";
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";

    /// <summary>The three periods an administrator may choose.</summary>
    public static bool IsAdminChoice(string? value) => value is Day or Week or Month;

    /// <summary>The stored <c>WindowHours</c> for a period: exact for a day and a week, a nominal 30 days for a month (the real end is calendar based).</summary>
    public static int NominalHours(string period, int fixedHours) => period switch
    {
        Day => 24,
        Week => 168,
        Month => 720,
        _ => fixedHours,
    };
}

/// <summary>
/// Values of <see cref="FreePracticePolicyVersion.Cohort"/> (requirement 3). A learner belongs to exactly one cohort of a campaign by one rule:
/// accounts created BEFORE the campaign's activation timestamp are <see cref="Existing"/>, accounts created at or after it are <see cref="New"/>.
/// <see cref="Both"/> is the campaign's default policy, used for any cohort that has no policy of its own.
/// </summary>
public static class FreePracticeCohort
{
    public const string Both = "BOTH";
    public const string New = "NEW";
    public const string Existing = "EXISTING";

    public static bool IsValid(string? value) => value is Both or New or Existing;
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

    /// <summary>The window length in hours: exact for <c>hours</c>, <c>day</c> and <c>week</c>, a nominal 720 for <c>month</c> (see <see cref="FreePracticePeriod"/>).</summary>
    public int WindowHours { get; set; }

    /// <summary><see cref="FreePracticePeriod"/>. Rows written before the period existed read as <c>hours</c>, so they behave exactly as they always did.</summary>
    [MaxLength(8)]
    public string Period { get; set; } = FreePracticePeriod.Hours;

    /// <summary>
    /// <see cref="FreePracticeCohort"/>: who this policy is for. BOTH is the campaign's default (<see cref="FreePracticeCampaign.CurrentPolicyVersion"/>);
    /// NEW or EXISTING is that cohort's own policy, newest version wins. The learner's cohort is derived on every check, never stored.
    /// </summary>
    [MaxLength(8)]
    public string Cohort { get; set; } = FreePracticeCohort.Both;

    /// <summary>Set when an administrator removed this cohort's own policy: its learners fall back to the default for NEW windows (open windows finish as they began).</summary>
    public DateTimeOffset? RetiredAt { get; set; }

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

/// <summary>
/// One learner an administrator has blocked from ONE campaign (brief of 5 Dec 2026, requirement 1). It stops the campaign's free allowance
/// for that account and nothing else: the account can still sign in and use everything it has paid for, and the learner's past usage rows,
/// window and enrolment are never touched. Removing the row restores access at once. At most one row per campaign and account.
/// </summary>
public class FreePracticeExclusion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = FreePracticeCampaignIds.Default;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>The learner's email when the block was added, so the list still reads if the address later changes. Admin-only.</summary>
    [MaxLength(256)]
    public string? Email { get; set; }

    /// <summary>Optional admin note (why, which ticket). Admin-only.</summary>
    [MaxLength(400)]
    public string? Note { get; set; }

    [MaxLength(64)]
    public string AddedBy { get; set; } = default!;

    [MaxLength(128)]
    public string AddedByName { get; set; } = default!;

    public DateTimeOffset AddedAt { get; set; }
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
