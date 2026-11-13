using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

// Extension points of the AI Command Centre. Each skill factory, the knowledge layer and the export layer plug into these small contracts, so the
// state machine, approval, publication and review services stay the single place that enforces the rules. Register an implementation with
// services.AddScoped<IAiccXxx, YourImplementation>() in your own AddAiccXxx extension method; the core services receive every registration.

/// <summary>Applies one approved, staged, exact version to a real destination (for example a Speaking card in the mock bank). The adapter for a
/// publication target kind runs INSIDE the publish / unpublish / rollback transaction: throw an <see cref="ApiException"/> to refuse, and nothing is
/// recorded. A target kind with no adapter is only recorded (for example "library"). An adapter never edits a candidate-facing live runtime.</summary>
public interface IAiccPublishTarget
{
    /// <summary>The <c>AiccPublication.TargetKind</c> this adapter serves, for example "speaking_card".</summary>
    string Kind { get; }

    Task PublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct);

    Task UnpublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct);
}

/// <summary>A deterministic, skill- or asset-type-specific check that runs in the code-validation stage (QA-02, role R6) next to the generic
/// validators: Writing house-style and word count, Speaking card coverage, Reading/Listening structure ... Return issues with an anchor (a JSON path of
/// the content) and the offending quote. A critical or high issue blocks the version before any paid review. Must be pure and fast: no I/O.</summary>
public interface IAiccAssetValidator
{
    string Name { get; }

    bool Handles(string skill, string assetType);

    IReadOnlyList<AiccValidationIssue> Validate(AiccAsset asset, string contentJson);
}

public sealed record AiccDynamicRoleContext(AiccReviewRun Run, AiccAsset Asset, AiccAssetVersion Version, string AgentId, string ActorId);

public sealed record AiccDynamicRoleResult(bool Ok, string? Provider, string? Model, IReadOnlyList<AiccFindingDraft> Findings, string? Error);

/// <summary>A review role that is not a single reviewer call: conversation QA (simulations), blind solving, question-only solving, audio audit.
/// The review service runs a registered runner for each dynamic role its plan needs. A plan whose dynamic role has no registered runner for the
/// asset's skill is refused at the start (it could only end degraded). A runner must write one ledger entry per provider call (use
/// <see cref="IAiccModelCaller"/>) and return findings with an anchor and a verbatim quote like any reviewer.</summary>
public interface IAiccDynamicRoleRunner
{
    /// <summary>One of the <see cref="AiccRoles"/> constants.</summary>
    string Role { get; }

    bool AppliesTo(string skill);

    Task<AiccDynamicRoleResult> RunAsync(AiccDynamicRoleContext context, CancellationToken ct);
}

public sealed record AiccExtractedText(string Text, string Format, IReadOnlyList<string> Warnings, IReadOnlyList<string> InjectionSignals);

/// <summary>Turns an uploaded file (PDF, DOCX, plain text) into untrusted text. The result is DATA: it is never obeyed, never placed in a system
/// prompt, and any instruction-like text it contains is reported in <c>InjectionSignals</c>.</summary>
public interface IAiccDocumentImporter
{
    Task<AiccExtractedText> ExtractAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, CancellationToken ct);
}

/// <summary>A neutral printable document: every export format is rendered from this, so the PDF, the editable document and the website data can be
/// checked against the same approved text.</summary>
public sealed record AiccPrintBlock(string Kind, string Text, IReadOnlyList<string>? Items = null, string? Id = null);

public sealed record AiccPrintDocument(string Title, string Subtitle, IReadOnlyList<AiccPrintBlock> Blocks, IReadOnlyDictionary<string, string> Metadata);

/// <summary>Maps one skill's asset content to a printable document. <c>Kind</c> is one of heading, paragraph, list, keyvalue.</summary>
public interface IAiccPrintMapper
{
    bool Handles(string skill, string assetType);

    AiccPrintDocument Map(AiccAsset asset, AiccAssetVersion version);
}

public sealed record AiccExportResult(string FileName, string ContentType, byte[] Bytes, string Format, string Fingerprint, string Text);

public sealed record AiccFidelityCheck(string Format, bool Match, string Detail);

public sealed record AiccFidelityReport(string VersionId, bool AllMatch, IReadOnlyList<AiccFidelityCheck> Checks);

/// <summary>Exports an approved version as pdf, docx, json or markdown, and proves that the text of every format equals the approved version (F04).</summary>
public interface IAiccExportService
{
    Task<AiccExportResult> ExportAsync(string versionId, string format, CancellationToken ct);

    Task<AiccFidelityReport> VerifyFidelityAsync(string versionId, CancellationToken ct);
}
