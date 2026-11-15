using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrVersionAnalysis(
    string VersionId, string AssetId, string AssetTitle, string? Profession, int VersionNumber, string Status, string ContentHash, bool HashVerified,
    string Origin, string ContentJson, AiccWrEvidenceReport Evidence, IReadOnlyList<AiccWrIssueView> Issues, IReadOnlyDictionary<string, int> IssueCounts,
    AiccWrRelevanceReport? Relevance, IReadOnlyList<AiccWrEditPreview> Previews, string RuleClassNote, AiccWrEngineCheckInfo EngineCheck);

public sealed record AiccWrAssetRow(
    string Id, string Title, string? Profession, string? Topic, string? Difficulty, string? CurrentVersionId, int? CurrentVersionNumber, string? CurrentStatus,
    string? PublishedVersionId, bool RequiresSecondApproval, DateTimeOffset UpdatedAt);

/// <summary>Read side of the Writing studio: the library of Writing assets, and one version's full analysis (the same deterministic validators the
/// code-validation stage runs, the evidence map, the blind-relevance report and the pending edit previews). Nothing here writes.</summary>
public interface IAiccWrAnalysisService
{
    Task<IReadOnlyList<AiccWrAssetRow>> ListAssetsAsync(string? status, string? search, int take, CancellationToken ct);
    Task<AiccWrVersionAnalysis> AnalyseAsync(string versionId, CancellationToken ct);
}

public sealed class AiccWrAnalysisService(LearnerDbContext db, IAiccWrEditService edits, AiccWrRulebookCheck rulebook) : IAiccWrAnalysisService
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
        var views = AiccWrRulebookCheck.Merge(analysis.Issues, engineIssues).Select(AiccWrAnalyser.ToView).ToList();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var severity in AiccSeverities.All) counts[severity] = views.Count(v => v.Severity == severity);

        var relevanceDoc = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccWrConstants.DocRelevanceReport && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        var relevance = relevanceDoc is null ? null : JsonSupport.Deserialize<AiccWrRelevanceReport?>(relevanceDoc.BodyJson, null);
        var previews = await edits.ListPreviewsAsync(versionId, ct);

        return new AiccWrVersionAnalysis(
            version.Id, asset.Id, asset.Title, asset.Profession, version.VersionNumber, version.Status, version.ContentHash,
            AiccHash.Sha256Hex(version.ContentJson) == version.ContentHash, analysis.Content.Origin, version.ContentJson, analysis.Evidence, views, counts,
            relevance, previews, RuleClassNote, rulebook.Info(analysis.Content, engineIssues.Count));
    }
}
