using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

// QA Lab (owner specification v2.1, sections 05 reviewer performance measurement, 13 features F10 / F13 / F15 / F24, 15 acceptance tests AT-W3, AT-G7,
// AT-X2, AT-X7, AT-X10, AT-X14). Everything is stored as AiccDocument rows (no new tables): golden cases, regression cases, evaluation runs, release
// incidents and sampling records. The bodies below are mutable classes with defaults so a stored document always reads back, even after a field is added.

public static class AiccQaKinds
{
    public const string GoldenCase = AiccDocumentKinds.GoldenCase;
    public const string RegressionCase = AiccDocumentKinds.RegressionCase;
    public const string EvaluationRun = AiccDocumentKinds.EvaluationRun;
    public const string ReleaseIncident = "release_incident";
    public const string SamplingRecord = "sampling_record";
}

public static class AiccQaStates
{
    public const string Active = "active";
    public const string Archived = "archived";

    // evaluation run
    public const string Starting = "starting";
    public const string Started = "started";

    // release incident
    public const string Reported = "reported";
    public const string Confirmed = "confirmed";
    public const string Dismissed = "dismissed";

    // sampling record and its items
    public const string Pending = "pending";
    public const string Reviewed = "reviewed";
    public const string Complete = "complete";
}

public static class AiccQaConstants
{
    /// <summary>The asset type of every asset the lab creates to run a case through the real review engine. Library and example views should skip it.</summary>
    public const string QaAssetType = "qa_case";

    public const string TitlePrefix = "[QA lab] ";

    /// <summary>The review-run profile the validators use (see AiccReviewService); it is not a model review.</summary>
    public const string ValidatorsProfile = "validators";
}

public static class AiccQaCaseKinds
{
    public const string Golden = "golden";
    public const string Regression = "regression";
}

public static class AiccQaVariants
{
    public const string Case = "case";
    public const string Defective = "defective";
    public const string Corrected = "corrected";
}

// ── Stored bodies ──────────────────────────────────────────────────────────

/// <summary>One planted defect: what is wrong, how serious it is, and (optionally) where. The lab matches reviewer findings against it.</summary>
public sealed class AiccQaDefect
{
    public string Id { get; set; } = "";
    public string Category { get; set; } = "other";
    public string Severity { get; set; } = AiccSeverities.High;
    public string? Anchor { get; set; }
    public string Description { get; set; } = "";

    /// <summary>The owner's declaration that the deterministic code validators must catch this one (AT-W3: all machine-checkable defects caught).</summary>
    public bool MachineCheckable { get; set; }
}

public sealed class AiccQaReviewerRef
{
    public string Role { get; set; } = "";
    public string? Provider { get; set; }
    public string? Model { get; set; }
}

public sealed class AiccQaCaseBody
{
    public string Name { get; set; } = "";
    public string Skill { get; set; } = "";
    public string? Profession { get; set; }

    /// <summary>What the content represents (informational; the lab stores the asset as type qa_case).</summary>
    public string AssetType { get; set; } = "";

    public string ContentJson { get; set; } = "{}";
    public string ContentHash { get; set; } = "";
    public bool IsClean { get; set; }

    /// <summary>F10: a planted defect used to audit live reviewer detection over time. Never candidate-facing.</summary>
    public bool IsCanary { get; set; }

    public string? Notes { get; set; }
    public List<AiccQaDefect> ExpectedDefects { get; set; } = [];
}

public sealed class AiccQaRegressionBody
{
    public string Name { get; set; } = "";
    public string Skill { get; set; } = "";
    public string? Profession { get; set; }
    public string AssetType { get; set; } = "";

    /// <summary>The fixture that held the defect (the version that was missed). A later evaluation must find the defect in it again.</summary>
    public string ContentJson { get; set; } = "{}";

    public string ContentHash { get; set; } = "";

    /// <summary>Optional corrected version. When present the evaluation also runs it as a clean case: it must pass.</summary>
    public string? CorrectedContentJson { get; set; }

    public List<AiccQaDefect> ExpectedDefects { get; set; } = [];

    /// <summary>missed_defect | release_incident | manual.</summary>
    public string SourceKind { get; set; } = "manual";

    public string? SourceRef { get; set; }
    public string? SourceVersionId { get; set; }

    /// <summary>The reviewer set that missed it, kept so the miss stays attributable.</summary>
    public List<AiccQaReviewerRef> MissedBy { get; set; } = [];

    public string? ReviewProfile { get; set; }
    public string? BundleId { get; set; }
    public string? Notes { get; set; }
}

public sealed class AiccQaEvalEntry
{
    public string CaseId { get; set; } = "";

    /// <summary>golden | regression.</summary>
    public string CaseKind { get; set; } = AiccQaCaseKinds.Golden;

    /// <summary>case | defective | corrected.</summary>
    public string Variant { get; set; } = AiccQaVariants.Case;

    public string Name { get; set; } = "";
    public string Skill { get; set; } = "";
    public bool IsClean { get; set; }
    public bool IsCanary { get; set; }
    public string? AssetId { get; set; }
    public string? VersionId { get; set; }
    public string? ReviewRunId { get; set; }

    /// <summary>The status the validators left the version in (code_validated or blocked).</summary>
    public string? ValidatorStatus { get; set; }

    public string? StartError { get; set; }

    /// <summary>A snapshot of the planted defects at the time of the run, so a run stays reproducible.</summary>
    public List<AiccQaDefect> Defects { get; set; } = [];
}

public sealed class AiccQaEvalBody
{
    public string Name { get; set; } = "";
    public string Profile { get; set; } = AiccReviewProfiles.Standard;
    public string? BundleId { get; set; }
    public string StartedBy { get; set; } = "";
    public string StartedByName { get; set; } = "";
    public string? Notes { get; set; }
    public int ExpectedModelCalls { get; set; }
    public List<AiccQaEvalEntry> Entries { get; set; } = [];
    public bool CasesArchived { get; set; }
    public DateTimeOffset? CasesArchivedAt { get; set; }
}

public sealed class AiccQaIncidentBody
{
    public string AssetVersionId { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string AssetTitle { get; set; } = "";
    public string Skill { get; set; } = "";
    public int VersionNumber { get; set; }
    public string Description { get; set; } = "";
    public string Severity { get; set; } = AiccSeverities.High;
    public string Category { get; set; } = "other";
    public string? Anchor { get; set; }
    public string DiscoveredBy { get; set; } = "";
    public DateTimeOffset DiscoveredAt { get; set; }
    public string? Note { get; set; }
    public string? LinkedRegressionId { get; set; }
    public string? StatusChangedBy { get; set; }
    public DateTimeOffset? StatusChangedAt { get; set; }
}

public sealed class AiccQaSampleItem
{
    public string VersionId { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Skill { get; set; } = "";
    public int VersionNumber { get; set; }

    /// <summary>flag (an open critical or high finding: always reviewed) | sample (a passed version picked by the hash).</summary>
    public string Reason { get; set; } = "sample";

    /// <summary>The reproducible score of a sampled pass (below the share = picked). Null for a flag.</summary>
    public double? Score { get; set; }

    /// <summary>pending | reviewed.</summary>
    public string HumanStatus { get; set; } = AiccQaStates.Pending;

    /// <summary>no_issue | issue_found.</summary>
    public string? Outcome { get; set; }

    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? Note { get; set; }
}

public sealed class AiccQaSamplingBody
{
    public string PeriodKey { get; set; } = "";
    public DateTimeOffset From { get; set; }
    public DateTimeOffset Until { get; set; }
    public string? Skill { get; set; }
    public string Seed { get; set; } = "";
    public double BasePercent { get; set; }
    public double StepPercentPerMiss { get; set; }
    public double MaxPercent { get; set; }
    public int LookbackDays { get; set; }
    public int MinPasses { get; set; }
    public int ObservedMisses { get; set; }
    public double SharePercent { get; set; }
    public int CandidatePasses { get; set; }
    public string CandidateDigest { get; set; } = "";

    /// <summary>The passed version ids the sample was picked from, so Verify re-derives from exactly them even if the period's passes change later.</summary>
    public List<string> CandidateVersionIds { get; set; } = [];

    public string CommittedBy { get; set; } = "";
    public string? Note { get; set; }
    public List<AiccQaSampleItem> Items { get; set; } = [];
}

// ── Inputs ─────────────────────────────────────────────────────────────────

public sealed record AiccQaDefectInput(string? Id, string Category, string Severity, string? Anchor, string Description, bool MachineCheckable);

public sealed record AiccQaCaseInput(
    string Name, string Skill, string? Profession, string AssetType, string ContentJson, bool IsClean, bool IsCanary, string? Notes,
    IReadOnlyList<AiccQaDefectInput>? ExpectedDefects);

public sealed record AiccQaRegressionInput(
    string Name, string Skill, string? Profession, string AssetType, string ContentJson, string? CorrectedContentJson,
    IReadOnlyList<AiccQaDefectInput>? ExpectedDefects, string? SourceKind, string? SourceRef, string? SourceVersionId,
    IReadOnlyList<AiccQaReviewerRef>? MissedBy, string? ReviewProfile, string? BundleId, string? Notes);

public sealed record AiccQaEvaluationRequest(string? Name, IReadOnlyList<string>? CaseIds, IReadOnlyList<string>? RegressionIds, string? Profile, string? BundleId, string? Notes);

public sealed record AiccQaFromMissedRequest(string EvaluationId, string CaseId, IReadOnlyList<string>? DefectIds, string? Name, string? CorrectedContentJson);

public sealed record AiccQaIncidentInput(
    string AssetVersionId, string Description, string Severity, string Category, string? Anchor, string DiscoveredBy, DateTimeOffset? DiscoveredAt);

public sealed record AiccQaSamplingRequest(DateTimeOffset From, DateTimeOffset Until, string? Skill, string? Seed, string? Note);

// ── Views ──────────────────────────────────────────────────────────────────

public sealed record AiccQaCaseSummary(
    string Id, string Name, string Skill, string? Profession, string AssetType, bool IsClean, bool IsCanary, int DefectCount, int CriticalHighCount,
    string Status, string CreatedBy, DateTimeOffset CreatedAt);

public sealed record AiccQaCaseDetail(AiccQaCaseSummary Summary, string ContentJson, string ContentHash, string? Notes, IReadOnlyList<AiccQaDefect> ExpectedDefects);

public sealed record AiccQaRegressionSummary(
    string Id, string Name, string Skill, string? Profession, string SourceKind, string? SourceRef, int DefectCount, bool HasCorrectedVersion,
    IReadOnlyList<AiccQaReviewerRef> MissedBy, string Status, string CreatedBy, DateTimeOffset CreatedAt);

public sealed record AiccQaRegressionDetail(
    AiccQaRegressionSummary Summary, string AssetType, string ContentJson, string ContentHash, string? CorrectedContentJson, string? Notes,
    IReadOnlyList<AiccQaDefect> ExpectedDefects, string? ReviewProfile, string? BundleId, string? SourceVersionId);

public sealed record AiccQaBundleRef(string Id, string AgentId, int Number, string? Label);

public sealed record AiccQaEvaluationSummary(
    string Id, string Name, string Profile, string? BundleId, string Status, int Entries, int StartErrors, string StartedBy, string StartedByName,
    DateTimeOffset CreatedAt, bool CasesArchived);

public sealed record AiccQaEntryView(
    string CaseId, string CaseKind, string Variant, string Name, bool IsClean, bool IsCanary, string State, string? StartError, string? ValidatorStatus,
    string? AssetId, string? VersionId, string? ReviewRunId, string? FinalResult, bool Degraded, int FindingCount, int CriticalHighFindings,
    IReadOnlyList<AiccQaDefectOutcome> Defects, bool? FalseAlarm);

public sealed record AiccQaEvaluationDetail(
    AiccQaEvaluationSummary Summary, IReadOnlyList<AiccQaBundleRef> Bundles, IReadOnlyList<AiccQaEntryView> Entries, AiccQaMetrics Metrics,
    bool InProgress, bool LooksInterrupted, string? Notes, int ExpectedModelCalls, string MatchingRule);

public sealed record AiccQaPreviewRow(string CaseId, string CaseKind, string Name, string Skill, bool IsClean, int ModelCalls, IReadOnlyList<string> Roles, string? Problem);

public sealed record AiccQaEvaluationPreview(
    string Profile, int Cases, int Entries, int EstimatedModelCalls, IReadOnlyList<AiccQaPreviewRow> Rows, decimal SpentTodayUsd, double DailyCapUsd,
    bool ReviewEnabled, IReadOnlyList<string> AllowedProviders, IReadOnlyList<string> Blockers, IReadOnlyList<string> Notes);

public sealed record AiccQaArchiveOutcome(int Archived, int AlreadyArchived, int StillRunning, int Failed, IReadOnlyList<string> Messages);

public sealed record AiccQaCaseHistoryItem(
    string EvaluationId, string EvaluationName, string Profile, DateTimeOffset CreatedAt, string Variant, string State, string? FinalResult,
    int DefectsTotal, int DefectsDetected, bool? FalseAlarm, IReadOnlyList<string> MissedDefects);

public sealed record AiccQaTrendPoint(
    string EvaluationId, string Name, string Profile, DateTimeOffset CreatedAt, IReadOnlyList<string> Bundles, int Finished, int Pending,
    int PlantedCriticalHigh, int Detected, double? Sensitivity, int CleanCases, int FalseAlarms, double? FalseAlarmRate, string Verdict,
    int CanaryDefects, int CanaryDetected, decimal CostUsd, IReadOnlyList<AiccQaModelPoint> Models);

public sealed record AiccQaModelPoint(string Key, int PlantedCriticalHigh, int Detected, double? Sensitivity, int CleanCases, int FalseAlarms);

public sealed record AiccQaOverview(
    int GoldenCases, int ArchivedCases, int PlantedCases, int CleanCases, int CanaryCases, int RegressionCases, int EvaluationRuns,
    int IncidentsReported, int IncidentsConfirmed, int SamplingItemsPending, bool ReviewEnabled, bool WritingPaidCallsAllowed,
    IReadOnlyList<string> AllowedProviders, decimal SpentTodayUsd, double DailyCapUsd,
    IReadOnlyList<AiccQaTrendPoint> Trend, IReadOnlyList<AiccQaTrendPoint> LastPerProfile, AiccQaThresholds Targets, string MatchingRule);
