using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrVersionAnalysis(
    string VersionId, string AssetId, string AssetTitle, string? Profession, int VersionNumber, string Status, string ContentHash, bool HashVerified,
    string Origin, string ContentJson, AiccWrEvidenceReport Evidence, IReadOnlyList<AiccWrIssueView> Issues, IReadOnlyDictionary<string, int> IssueCounts,
    AiccWrRelevanceReport? Relevance, IReadOnlyList<AiccWrEditPreview> Previews, string RuleClassNote, AiccWrEngineCheckInfo EngineCheck,
    IReadOnlyList<AiccWrRelevanceDecision>? RelevanceDecisions = null,
    // Findings with one exact wording that "Apply this correction" can save as a new draft version (added 2 Dec 2026).
    IReadOnlyList<AiccWrCorrection>? Corrections = null);

public sealed record AiccWrAssetRow(
    string Id, string Title, string? Profession, string? Topic, string? Difficulty, string? CurrentVersionId, int? CurrentVersionNumber, string? CurrentStatus,
    string? PublishedVersionId, bool RequiresSecondApproval, DateTimeOffset UpdatedAt);

/// <summary>Read side of the Writing studio: the library of Writing assets, and one version's full analysis (the same deterministic validators the
/// code-validation stage runs, the evidence map, the blind-relevance report and the pending edit previews). The one write is a person's recorded
/// decision on a blind-relevance disagreement: a record beside the version, never a change to its content, hash or status.</summary>
public interface IAiccWrAnalysisService
{
    Task<IReadOnlyList<AiccWrAssetRow>> ListAssetsAsync(string? status, string? search, int take, CancellationToken ct);
    Task<AiccWrVersionAnalysis> AnalyseAsync(string versionId, CancellationToken ct);

    /// <summary>Records keep_author or accept_reviewer for one disagreement line of the version's blind relevance comparison (audited). It approves nothing
    /// and changes no label: accepting the reviewer still needs the label changed in the case-note editor, which creates a new version. Returns the fresh analysis.</summary>
    Task<AiccWrVersionAnalysis> RecordRelevanceDecisionAsync(string versionId, int line, string? decision, string? note, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrAnalysisService(LearnerDbContext db, IAiccWrEditService edits, AiccWrRulebookCheck rulebook, IAiccTransaction tx, IAiccAuditService audit) : IAiccWrAnalysisService
{
    public const string RuleClassNote =
        "OFFICIAL_CRITERION findings check accuracy and layout against the official criteria. HOUSE_STYLE findings are Dr Hesham's model-answer preferences: they guide generation and review and are never a penalty for a candidate. AUTHORING_INTEGRITY findings are engine checks on the generated data.";

    public async Task<IReadOnlyList<AiccWrAssetRow>> ListAssetsAsync(string? status, string? search, int take, CancellationToken ct)
    {
        var query = db.AiccAssets.AsNoTracking().Where(a => a.Skill == AiccSkills.Writing && a.AssetType == AiccWrConstants.AssetType && !a.IsArchived);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(a => db.AiccAssetVersions.Any(v => v.Id == a.CurrentVersionId && v.Status == status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(a => a.Title.ToLower().Contains(term) || (a.Topic != null && a.Topic.ToLower().Contains(term)));
        }

        var assets = await query.OrderByDescending(a => a.UpdatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var versionIds = assets.Where(a => a.CurrentVersionId != null).Select(a => a.CurrentVersionId!).ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        return assets.Select(a =>
        {
            AiccAssetVersion? current = null;
            if (a.CurrentVersionId is not null) versions.TryGetValue(a.CurrentVersionId, out current);
            return new AiccWrAssetRow(a.Id, a.Title, a.Profession, a.Topic, a.Difficulty, a.CurrentVersionId, current?.VersionNumber, current?.Status,
                a.PublishedVersionId, a.RequiresSecondApproval, a.UpdatedAt);
        }).ToList();
    }

    public async Task<AiccWrVersionAnalysis> AnalyseAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");

        var analysis = AiccWrAnalyser.Analyse(version.ContentJson);
        var engineIssues = rulebook.Check(analysis.Content);
        var relevance = await LoadRelevanceAsync(versionId, ct);
        var decisions = await LoadDecisionsAsync(versionId, ct);
        var views = AiccWrRulebookCheck.Merge(analysis.Issues, engineIssues)
            .Concat(OpenDisagreements(analysis.Content, relevance, decisions))
            .Select(AiccWrAnalyser.ToView).ToList();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var severity in AiccSeverities.All) counts[severity] = views.Count(v => v.Severity == severity);
        var previews = await edits.ListPreviewsAsync(versionId, ct);

        return new AiccWrVersionAnalysis(
            version.Id, asset.Id, asset.Title, asset.Profession, version.VersionNumber, version.Status, version.ContentHash,
            AiccHash.Sha256Hex(version.ContentJson) == version.ContentHash, analysis.Content.Origin, version.ContentJson, analysis.Evidence, views, counts,
            relevance, previews, RuleClassNote, rulebook.Info(analysis.Content, engineIssues.Count), decisions, AiccWrCorrections.Find(analysis.Content));
    }

    public async Task<AiccWrVersionAnalysis> RecordRelevanceDecisionAsync(string versionId, int line, string? decision, string? note, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Recording a relevance decision needs the Content Editor role.");
        var choice = (decision ?? "").Trim().ToLowerInvariant();
        if (choice != AiccWrRelevance.DecisionKeepAuthor && choice != AiccWrRelevance.DecisionAcceptReviewer)
            throw ApiException.Validation("aicc_relevance_decision_invalid", "Choose keep_author or accept_reviewer.");
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
        var disagreement = (await LoadRelevanceAsync(versionId, ct))?.Disagreements.FirstOrDefault(d => d.N == line)
                           ?? throw ApiException.Validation("aicc_relevance_line_invalid", "That line is not a disagreement line of this version's blind relevance comparison.");

        var text = (note ?? "").Trim();
        if (text.Length > AiccWrConstants.MaxFieldChars) text = text[..AiccWrConstants.MaxFieldChars];
        var now = AiccHash.NowMicros();
        var entry = new AiccWrRelevanceDecision(line, choice, text.Length == 0 ? null : text, actor.Id, actor.Name, now);
        await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccWrConstants.DocRelevanceDecisions && d.RefId == versionId, ct);
            var list = doc is null
                ? new List<AiccWrRelevanceDecision>()
                : JsonSupport.Deserialize<List<AiccWrRelevanceDecision>?>(doc.BodyJson, null) ?? new List<AiccWrRelevanceDecision>();
            var before = list.FirstOrDefault(d => d.Line == line);
            list.RemoveAll(d => d.Line == line);
            list.Add(entry);
            var body = JsonSupport.Serialize(list.OrderBy(d => d.Line).ToList());
            if (doc is null)
            {
                db.AiccDocuments.Add(new AiccDocument
                {
                    Id = Guid.NewGuid().ToString("N"), Kind = AiccWrConstants.DocRelevanceDecisions, RefId = versionId, Status = "recorded",
                    BodyJson = body, CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
                });
            }
            else
            {
                doc.BodyJson = body;
                doc.UpdatedAt = now;
            }

            await audit.AppendAsync(actor, "writing.relevance_decision_recorded", "asset_version", versionId,
                before is null ? (object?)null : new { line = before.Line, decision = before.Decision, note = before.Note, decidedBy = before.DecidedBy },
                new { line, decision = choice, note = entry.Note, authored = disagreement.Authored, blind = disagreement.Blind, level = disagreement.Level }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await AnalyseAsync(versionId, ct);
    }

    private async Task<AiccWrRelevanceReport?> LoadRelevanceAsync(string versionId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccWrConstants.DocRelevanceReport && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        return doc is null ? null : JsonSupport.Deserialize<AiccWrRelevanceReport?>(doc.BodyJson, null);
    }

    private async Task<IReadOnlyList<AiccWrRelevanceDecision>> LoadDecisionsAsync(string versionId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccWrConstants.DocRelevanceDecisions && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        if (doc is null) return new List<AiccWrRelevanceDecision>();
        return JsonSupport.Deserialize<List<AiccWrRelevanceDecision>?>(doc.BodyJson, null) ?? new List<AiccWrRelevanceDecision>();
    }

    /// <summary>One Medium authoring-integrity issue per MAJOR blind-relevance disagreement (author and blind reviewer two or more steps apart) that no person
    /// has decided yet; a recorded decision on the line removes it. It lives here, not in the pure analyser, because the report and the decisions are stored
    /// beside the version, so it shows on the analysis screen and the internal review pack and is not part of the code-validation record.</summary>
    internal static IReadOnlyList<AiccValidationIssue> OpenDisagreements(
        AiccWrContent content, AiccWrRelevanceReport? relevance, IReadOnlyList<AiccWrRelevanceDecision> decisions)
    {
        var issues = new List<AiccValidationIssue>();
        if (relevance is null) return issues;
        var decided = decisions.Select(d => d.Line).ToHashSet();
        foreach (var d in relevance.Disagreements)
        {
            if (d.Level != AiccWrRelevance.LevelMajor || decided.Contains(d.N)) continue;
            var index = -1;
            for (var i = 0; i < content.Notes.Count && index < 0; i++)
                if (content.Notes[i].N == d.N) index = i;
            var quote = index < 0 ? "" : content.Notes[index].Text;
            if (quote.Length > 160) quote = quote[..160];
            issues.Add(new AiccValidationIssue(
                AiccSeverities.Medium, "inconsistency", index < 0 ? "caseNotes" : "caseNotes[" + index + "].relevance", quote,
                AiccWrConstants.Tag(AiccWrConstants.ClassIntegrity,
                    "Case-note line " + d.N + ": the author labelled it " + d.Authored + " and the blind reviewer labelled it " + d.Blind
                    + ", two or more steps apart. A person must record a decision on this line (keep the author's label or accept the reviewer's).")));
        }

        return issues;
    }
}
