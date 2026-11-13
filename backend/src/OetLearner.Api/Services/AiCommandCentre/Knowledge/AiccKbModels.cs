using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

// Knowledge centre vocabularies, stored bodies and API views (owner specification v2.1, section 10). Everything is persisted as AiccDocument rows:
//   knowledge_source        one row per source VERSION (RefId = source id, Status = draft | approved | retired, BodyJson = metadata without the text)
//   knowledge_source_text   the text of that version (RefId = the version row id), kept apart so listing and filtering never load document text
//   rule_classification     one row per rule classification (RefId = rule key, Status = draft | active | superseded | discarded)

public static class AiccKbDocKinds
{
    /// <summary>The text of one knowledge version. Its RefId is the id of the knowledge_source row it belongs to.</summary>
    public const string SourceText = "knowledge_source_text";
}

public static class AiccKbSourceKinds
{
    public const string Rulebook = "rulebook";
    public const string Blueprint = "blueprint";
    public const string ExpertExample = "expert_example";
    public const string CorrectionHistory = "correction_history";
    public const string PronunciationReference = "pronunciation_reference";
    public const string QaFixture = "qa_fixture";
    public const string Other = "other";

    public static readonly string[] All = [Rulebook, Blueprint, ExpertExample, CorrectionHistory, PronunciationReference, QaFixture, Other];

    /// <summary>The kinds shown as future slots (a source of kind "other" has no slot).</summary>
    public static readonly string[] SlotKinds = [Rulebook, Blueprint, ExpertExample, CorrectionHistory, PronunciationReference, QaFixture];

    public static string Label(string kind) => kind switch
    {
        Rulebook => "Approved rulebook",
        Blueprint => "Examination blueprint",
        ExpertExample => "Expert-authored examples",
        CorrectionHistory => "Correction history",
        PronunciationReference => "Pronunciation references",
        QaFixture => "QA fixtures",
        _ => "Other",
    };
}

public static class AiccKbSkills
{
    public const string General = "general";
    public static readonly string[] All = [General, AiccSkills.Writing, AiccSkills.Speaking, AiccSkills.Reading, AiccSkills.Listening];
}

public static class AiccKbStatuses
{
    public const string Draft = "draft";
    public const string Approved = "approved";
    public const string Retired = "retired";
    public static readonly string[] All = [Draft, Approved, Retired];
}

/// <summary>The three classes of a rule (spec section 06). Only an active OFFICIAL_CRITERION or HOUSE_STYLE classification can govern production.</summary>
public static class AiccKbRuleClasses
{
    public const string OfficialCriterion = "OFFICIAL_CRITERION";
    public const string HouseStyle = "HOUSE_STYLE";
    public const string Unverified = "UNVERIFIED";
    public static readonly string[] All = [OfficialCriterion, HouseStyle, Unverified];

    public static bool IsKnown(string? value) => value is not null && All.Contains(value, StringComparer.Ordinal);

    /// <summary>True only for an ACTIVE row of a governing class. An UNVERIFIED rule never governs, whatever its status, and a draft never governs.</summary>
    public static bool IsGoverning(string ruleClass, string status)
        => status == AiccKbRuleStatuses.Active && ruleClass is OfficialCriterion or HouseStyle;

    /// <summary>What a rule of this class may do to a candidate. House style is a model-answer preference and never a candidate penalty on its own.</summary>
    public static string CandidateEffect(string ruleClass) => ruleClass switch
    {
        OfficialCriterion => "May affect a candidate only through the official OET criterion it documents.",
        HouseStyle => "Model-answer generation preference only. It never becomes a candidate penalty.",
        _ => "No effect: an unverified rule is excluded from production until it is classified and activated.",
    };

    /// <summary>Maps a rulebook authority tag onto a SUGGESTED class. OET_OFFICIAL is official, the owner's own authority tags are house
    /// style, and everything else (general English, profession resources, source facts, anything unknown) is unverified until a person decides.</summary>
    public static string FromAuthority(string? authority)
    {
        var tag = (authority ?? "").Trim().ToUpperInvariant();
        return tag switch
        {
            "OET_OFFICIAL" => OfficialCriterion,
            "DR_HESHAM_DIRECT" or "OWNER_MODEL_ANSWER_CANONICAL" or "PREFERRED_STYLE" => HouseStyle,
            _ => Unverified,
        };
    }
}

public static class AiccKbRuleStatuses
{
    public const string Draft = "draft";
    public const string Active = "active";
    public const string Superseded = "superseded";
    public const string Discarded = "discarded";
}

/// <summary>Whether a future source slot has anything behind it. Nothing pending is ever shown as uploaded or approved.</summary>
public static class AiccKbSlotStatus
{
    public const string NotSupplied = "NOT SUPPLIED";
    public const string DraftOnly = "DRAFT ONLY - NOT APPROVED";
    public const string Approved = "APPROVED";

    public static string For(int approvedSources, int draftSources)
        => approvedSources > 0 ? Approved : draftSources > 0 ? DraftOnly : NotSupplied;
}

// ── Stored bodies ───────────────────────────────────────────────────────────

public sealed record AiccKbProvenance(
    string SuppliedBy, DateTimeOffset? SuppliedAt, string? Origin, string? FileName, string? Format,
    List<string> ImportWarnings, List<string> InjectionSignals);

public sealed record AiccKbApprovalRecord(
    string ApprovedBy, string ApprovedByName, DateTimeOffset ApprovedAt, string Reason, bool AcknowledgedInjectionSignals, bool IsRollback, int? RolledBackToVersion);

/// <summary>Metadata of one knowledge version (the text lives in its own row). The text hash binds approval to the exact words.</summary>
public sealed record AiccKbVersionBody(
    string SourceId, int VersionNumber, string? VersionLabel, string Title, string Kind, string Skill, string? Profession,
    List<string> Tags, AiccKbProvenance Provenance, string Sha256, int CharCount, string TextDocumentId,
    int? ParentVersionNumber, AiccKbApprovalRecord? Approval, string? RetiredReason, DateTimeOffset? RetiredAt);

public sealed record AiccKbTextBody(string Text);

public sealed record AiccKbRuleBody(
    string RuleId, string Skill, string? Profession, string Class, string? Title, string Rationale, string? SourceReference, string Origin,
    string? SuggestedAuthority, string? GoldenSetRunRef, string? ActivatedBy, string? ActivatedByName, DateTimeOffset? ActivatedAt,
    DateTimeOffset? SupersededAt, string? DiscardedReason);

// ── API views and requests ──────────────────────────────────────────────────

public sealed record AiccKbVersionView(
    string SourceId, int VersionNumber, string DocumentId, string Status, string? VersionLabel, string Title, string Kind, string Skill, string? Profession,
    IReadOnlyList<string> Tags, AiccKbProvenance Provenance, string Sha256, int CharCount, int? ParentVersionNumber, AiccKbApprovalRecord? Approval,
    string Reference, DateTimeOffset CreatedAt, string CreatedBy, string? RetiredReason, string? Text);

public sealed record AiccKbSourceSummary(
    string SourceId, string Title, string Kind, string Skill, string? Profession, IReadOnlyList<string> Tags, string? VersionLabel,
    int VersionCount, int LatestVersion, string LatestStatus, int? ApprovedVersion, int InjectionSignals, DateTimeOffset UpdatedAt);

public sealed record AiccKbSourceDetail(AiccKbSourceSummary Summary, IReadOnlyList<AiccKbVersionView> Versions);

public sealed record AiccKbSourceQuery(string? Skill, string? Profession, string? Status, string? Kind, string? Tag, string? Search, int Take);

/// <summary>Create (every required field) or add a version (omitted fields are copied from the latest version).</summary>
public sealed record AiccKbSourceInput(
    string? Title, string? Kind, string? Skill, string? Profession, IReadOnlyList<string>? Tags, string? VersionLabel,
    string? SuppliedBy, string? Origin, DateTimeOffset? SuppliedAt, string? Text);

public sealed record AiccKbImportInput(
    string? SourceId, string? Title, string? Kind, string? Skill, string? Profession, IReadOnlyList<string>? Tags, string? VersionLabel,
    string? SuppliedBy, string? Origin);

public sealed record AiccKbImportResult(AiccKbVersionView Version, string Format, IReadOnlyList<string> Warnings, IReadOnlyList<string> InjectionSignals, bool IsDraft);

public sealed record AiccKbDiffReport(AiccKbVersionView From, AiccKbVersionView To, AiccKbDiffResult Diff, bool SameText);

public sealed record AiccKbSlot(string Skill, string Kind, string Label, string Status, int ApprovedSources, int DraftSources, IReadOnlyList<string> DependsOn);

public sealed record AiccKbSlotGroup(
    string Skill, string? AgentId, string? AgentActivation, IReadOnlyList<string> MissingDependencies, IReadOnlyList<AiccKbSlot> Slots, string Notice);

public sealed record AiccKbSlotReport(IReadOnlyList<AiccKbSlotGroup> Groups);

public sealed record AiccKbRuleView(
    string Id, string RuleKey, string RuleId, string Skill, string? Profession, string Class, string? Title, string Rationale, string? SourceReference,
    string Status, string Origin, string? SuggestedAuthority, string? GoldenSetRunRef, string? ActivatedBy, DateTimeOffset? ActivatedAt,
    bool ProductionGoverning, string CandidateEffect, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccKbRuleInput(string? RuleId, string? Skill, string? Profession, string? Class, string? Title, string? Rationale, string? SourceReference);

public sealed record AiccKbRuleQuery(string? Skill, string? Profession, string? Class, string? Status, string? Search, int Take);

public sealed record AiccKbRuleFieldChange(string Field, string? From, string? To);

public sealed record AiccKbRuleDiff(AiccKbRuleView Proposed, AiccKbRuleView? CurrentActive, IReadOnlyList<AiccKbRuleFieldChange> Changes);

public sealed record AiccKbGoverningReport(IReadOnlyList<AiccKbRuleView> Rules, int ExcludedUnverified, int ExcludedDrafts, string Notice);

public sealed record AiccKbRuleImportResult(
    bool DryRun, string Skill, string? Profession, string? RulebookVersion, int RulesRead, int Created, int AlreadyClassified, int SkippedByLimit,
    IReadOnlyDictionary<string, int> ByClass, IReadOnlyList<AiccKbRuleView> Sample);
