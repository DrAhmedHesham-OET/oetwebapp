namespace OetLearner.Api.Services.FreePractice;

// Admin-facing shapes of the Free Practice Campaign manager (owner brief of 11 Nov 2026, section 04 and addendum A).
// Everything here is read by an administrator only: a candidate never sees a number, a ledger or a balance.

public sealed record FreePracticeActor(string Id, string Name);

/// <summary>Units each activity costs from the promotional pool. Read-only: it follows the website billing prices, there is no second price list.</summary>
public sealed record FreePracticeRateCard(int Listening, int Reading, int Writing, int SpeakingCard, int SpeakingExam);

public sealed record FreePracticePolicyView(
    int Version,
    int Allowance,
    int WindowHours,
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
    string? WaveId,
    int Enrolled);

public sealed record FreePracticeOverview(
    IReadOnlyList<FreePracticeCampaignSummary> Campaigns,
    string? ActiveCampaignId,
    FreePracticeRateCard RateCard,
    int DefaultAllowance,
    int DefaultWindowHours,
    int AllowanceMin,
    int AllowanceMax,
    int WindowHoursMin,
    int WindowHoursMax,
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

public sealed record FreePracticeCampaignDetail(
    FreePracticeCampaignSummary Campaign,
    IReadOnlyList<FreePracticePolicyView> Policies,
    IReadOnlyList<FreePracticeWaveView> Waves,
    FreePracticeDiagnostics Diagnostics,
    FreePracticeCommercial Commercial,
    IReadOnlyList<FreePracticeAuditEntry> Audit,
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
    FreePracticeRateCard Costs,
    DateTimeOffset ActivationTime,
    bool StartsNow,
    string ImmediateEffect,
    string? Conflict,
    bool CanActivate,
    IReadOnlyList<string> Notes);

public sealed record FreePracticePolicyPreview(
    int CurrentVersion,
    int CurrentAllowance,
    int CurrentWindowHours,
    int NewAllowance,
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
    IReadOnlyList<FreePracticeAuditCampaign> Campaigns);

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
    int? WindowHours,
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

public sealed record FreePracticePolicyEdit(int Allowance, int? WindowHours, string? Reason, bool Confirm);
