namespace OetLearner.Api.Services.FreePractice;

// Admin-facing shapes of the Free Practice Campaign manager (owner brief of 11 Nov 2026, section 04 and addendum A).
// Everything here is read by an administrator only: a candidate never sees a number, a ledger or a balance.

public sealed record FreePracticeActor(string Id, string Name);

/// <summary>Units each activity costs from the promotional pool. Read-only: it follows the website billing prices, there is no second price list.</summary>
public sealed record FreePracticeRateCard(int Listening, int Reading, int Writing, int SpeakingCard, int SpeakingExam);

/// <param name="Period">hours (the earlier fixed-length rule), day, week or month.</param>
/// <param name="Cohort">BOTH (the campaign default), NEW or EXISTING: who this policy is for.</param>
/// <param name="Retired">The cohort's own policy was removed; its learners use the default from their next window.</param>
/// <param name="IsCurrent">The version new windows of its cohort start under.</param>
public sealed record FreePracticePolicyView(
    int Version,
    int Allowance,
    int WindowHours,
    string Period,
    string Cohort,
    bool Retired,
    FreePracticeRateCard Costs,
    DateTimeOffset EffectiveFrom,
    string CreatedBy,
    string CreatedByName,
    DateTimeOffset CreatedAt,
    string Source,
    string? Reason,
    int? PreviousVersion,
    bool IsCurrent,
    int OpenWindows);

public sealed record FreePracticeCampaignSummary(
    string Id,
    string Name,
    string State,
    string AudienceChoice,
    DateTimeOffset? ScheduledStartAt,
    DateTimeOffset? ScheduledEndAt,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? PausedAt,
    DateTimeOffset? EndedAt,
    string? EndedBy,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    int CurrentPolicyVersion,
    int Allowance,
    int WindowHours,
    string Period,
    int CohortPolicies,
    string? WaveId,
    int Enrolled);

public sealed record FreePracticeOverview(
    IReadOnlyList<FreePracticeCampaignSummary> Campaigns,
    string? ActiveCampaignId,
    FreePracticeRateCard RateCard,
    int DefaultAllowance,
    string DefaultPeriod,
    int AllowanceMin,
    int AllowanceMax,
    DateTimeOffset ServerNowUtc);

public sealed record FreePracticeWaveView(
    string Id,
    int Sequence,
    string AudienceMode,
    DateTimeOffset ActivatedAt,
    DateTimeOffset? DeactivatedAt,
    string ActivatedBy,
    string? DeactivatedBy,
    int CohortEnrolled,
    int PromoAttempts,
    int UniqueUsers);

public sealed record FreePracticeSkillUnits(string Skill, int Attempts, int Units);

/// <summary>Attempts of the campaign by what paid for them: PROMO, PAID or PERMANENT_FREE.</summary>
public sealed record FreePracticeFundingUnits(string Source, int Attempts, int Units);

public sealed record FreePracticeDayUnits(string Day, int Listening, int Reading, int Writing, int Speaking, int Attempts);

public sealed record FreePracticeDiagnostics(
    int UniqueUsers,
    int TotalEnrolments,
    int ReversedAttempts,
    int ReleasedUnits,
    int ActiveCooldowns,
    DateTimeOffset? EarliestCooldownEnd,
    DateTimeOffset? LatestCooldownEnd,
    int OpenWindows,
    IReadOnlyList<FreePracticeSkillUnits> BySkill,
    IReadOnlyList<FreePracticeFundingUnits> ByFunding,
    IReadOnlyList<FreePracticeDayUnits> ByDay,
    int WritingSpeakingUnitsLast24h,
    int AlertThresholdUnits,
    bool AlertTriggered);

public sealed record FreePracticeRevenue(string Currency, decimal Amount);

/// <summary>Package-button and purchase measurements, aggregated: no account, no assessment content.</summary>
public sealed record FreePracticeCommercial(
    int Impressions,
    int ImpressionUsers,
    int RepeatUsers,
    int Clicks,
    int ClickUsers,
    int CheckoutStarts,
    int Purchasers,
    IReadOnlyList<FreePracticeRevenue> Revenue,
    decimal AiCostUsd,
    decimal AiCostWritingSpeakingUsd);

public sealed record FreePracticeAuditEntry(DateTimeOffset At, string Actor, string Action, string? Details);

/// <summary>The rule that puts a learner in a cohort, and which cohorts the campaign's audience reaches.</summary>
public sealed record FreePracticeCohortRule(
    DateTimeOffset? CutOff,
    bool CutOffFixed,
    string Rule,
    IReadOnlyList<string> Cohorts);

/// <summary>One blocked learner: admin-only, never shown to a candidate.</summary>
public sealed record FreePracticeExclusionView(string UserId, string? Email, string? Note, string AddedByName, DateTimeOffset AddedAt);

public sealed record FreePracticeCampaignDetail(
    FreePracticeCampaignSummary Campaign,
    IReadOnlyList<FreePracticePolicyView> Policies,
    IReadOnlyList<FreePracticeWaveView> Waves,
    FreePracticeDiagnostics Diagnostics,
    FreePracticeCommercial Commercial,
    IReadOnlyList<FreePracticeAuditEntry> Audit,
    FreePracticeCohortRule Cohorts,
    IReadOnlyList<FreePracticeExclusionView> Exclusions,
    DateTimeOffset ServerNowUtc);

public sealed record FreePracticeActivationPreview(
    string CampaignId,
    string Name,
    string AudienceChoice,
    string AudienceExplanation,
    int ExistingLearnersCovered,
    bool NewSignupsQualify,
    int Allowance,
    int WindowHours,
    string Period,
    FreePracticeRateCard Costs,
    DateTimeOffset ActivationTime,
    bool StartsNow,
    string ImmediateEffect,
    string? Conflict,
    bool CanActivate,
    IReadOnlyList<string> Notes);

/// <param name="Cohort">BOTH, NEW or EXISTING: the policy being previewed.</param>
/// <param name="HasOwnPolicy">False for a cohort that has no policy of its own yet: "current" is then the default it falls back to.</param>
public sealed record FreePracticePolicyPreview(
    string Cohort,
    bool HasOwnPolicy,
    int CurrentVersion,
    int CurrentAllowance,
    string CurrentPeriod,
    int CurrentWindowHours,
    int NewAllowance,
    string NewPeriod,
    int NewWindowHours,
    bool Changed,
    DateTimeOffset EffectiveFrom,
    int OpenWindows,
    DateTimeOffset? LastOpenWindowEnds,
    string Treatment,
    IReadOnlyList<string> Warnings);

public sealed record FreePracticeAuditUsage(
    DateTimeOffset At,
    string Skill,
    string Mode,
    string Funding,
    int Units,
    string Outcome,
    string? Reason,
    int PolicyVersion,
    string AttemptKey);

public sealed record FreePracticeAuditCampaign(
    string CampaignId,
    string Name,
    string State,
    bool Eligible,
    bool Enrolled,
    bool Excluded,
    bool PaidTrainingExcluded,
    string? Cohort,
    string? WindowPeriod,
    int? WindowUsedUnits,
    int? WindowAllowance,
    int? WindowRemaining,
    int? WindowPolicyVersion,
    DateTimeOffset? WindowStartedAt,
    DateTimeOffset? CooldownUntil,
    DateTimeOffset? NextEligibleAt,
    IReadOnlyList<FreePracticeAuditUsage> Ledger);

public sealed record FreePracticeAccountAudit(
    string UserId,
    string? Email,
    DateTimeOffset CreatedAt,
    bool IsLearner,
    IReadOnlyList<string> PaidTraining,
    IReadOnlyList<FreePracticeAuditCampaign> Campaigns);

// ── Paid training (owner requirement of 5 Dec 2026) ──

/// <param name="Kind">course (a subscription package) or addon (an add-on package).</param>
/// <param name="Counts">Holding a live one keeps the learner out of the campaign.</param>
/// <param name="ConfirmWithOwner">A judgement call the owner asked to have confirmed against the store.</param>
/// <param name="ActiveHolders">Learners holding a live one right now; null for a package that does not count.</param>
public sealed record FreePracticePaidPackageView(
    string Code,
    string Name,
    string Kind,
    string Category,
    bool Counts,
    string Why,
    bool ConfirmWithOwner,
    bool Visible,
    string Status,
    int? ActiveHolders);

/// <summary>A learner the paid-training rule keeps out of the campaign now, and why. <paramref name="EligibleFrom"/> is null while a package has no end date.</summary>
public sealed record FreePracticePaidLearnerView(string UserId, string? Email, IReadOnlyList<string> Reasons, DateTimeOffset? EligibleFrom);

public sealed record FreePracticePaidTrainingReport(
    IReadOnlyList<FreePracticePaidPackageView> Packages,
    IReadOnlyList<FreePracticePaidLearnerView> Learners,
    int TotalLearners,
    int Skip,
    int Take,
    string Rule,
    DateTimeOffset ServerNowUtc);

public sealed record FreePracticeLedgerRow(string Skill, int PolicyVersion, int Attempts, int Units);

public sealed record FreePracticeReconcileMismatch(string WindowId, int PolicyVersion, int WindowUnits, int LedgerUnits);

/// <summary>What the campaign charged per skill and policy version, and whether every open window's units equal its ledger rows.</summary>
public sealed record FreePracticeLedgerReport(
    IReadOnlyList<FreePracticeLedgerRow> Rows,
    int WindowsChecked,
    int WindowsMismatched,
    IReadOnlyList<FreePracticeReconcileMismatch> Mismatches);

// ── Requests ────────────────────────────────────────────────────────────────

public sealed record FreePracticeCampaignCreate(
    string Name,
    string AudienceChoice,
    int Allowance,
    string? Period,
    DateTimeOffset? ScheduledStartAt,
    DateTimeOffset? ScheduledEndAt);

public sealed record FreePracticeCampaignEdit(
    string? Name,
    string? AudienceChoice,
    DateTimeOffset? ScheduledStartAt,
    bool ClearScheduledStart,
    DateTimeOffset? ScheduledEndAt,
    bool ClearScheduledEnd);

public sealed record FreePracticeActivateRequest(bool Confirm, string ExpectedAudience, bool StartNow);

/// <summary>An allowance / window edit. <paramref name="Period"/> is day, week or month (null keeps the policy's own); <paramref name="Cohort"/> is BOTH (default), NEW or EXISTING.</summary>
public sealed record FreePracticePolicyEdit(int Allowance, string? Period, string? Cohort, string? Reason, bool Confirm);

/// <summary>Removes NEW's or EXISTING's own policy so that cohort uses the campaign default from its next window.</summary>
public sealed record FreePracticePolicyRemove(string Cohort, string? Reason, bool Confirm);

/// <summary>Blocks one learner from the campaign: <paramref name="Identifier"/> is their email address or account id.</summary>
public sealed record FreePracticeExclusionAdd(string Identifier, string? Note);
