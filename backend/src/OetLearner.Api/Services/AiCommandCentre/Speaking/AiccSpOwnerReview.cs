using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

/// <summary>
/// "Owner reviewed - ready for audio testing" (owner request, 10 Dec 2026). The owner prepares and reviews Speaking cards outside the
/// platform, so a card whose free automatic checks passed (status code_validated, no open critical or high finding) may be marked by a
/// person as reviewed for ONE purpose: unlocking "Test this card" (text and real-audio). It runs no model and costs nothing, it never
/// moves the version status, and it never approves, stages or publishes. The mark is bound to the exact version id and content hash;
/// an edit saves a new version (new id and hash), so the mark does not carry over. The independent AI review stays available.
/// </summary>
public sealed record AiccSpOwnerReviewView(bool Marked, bool CanMark, string? Reason, string? MarkedBy, DateTimeOffset? MarkedAt);

public interface IAiccSpOwnerReviewService
{
    Task<AiccSpOwnerReviewView> GetAsync(string versionId, CancellationToken ct);
    Task<AiccSpOwnerReviewView> MarkAsync(string versionId, AiccActor actor, CancellationToken ct);
}

public sealed class AiccSpOwnerReviewService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccSpOwnerReviewService
{
    internal const string Kind = "owner_review";

    private sealed record Body(string VersionId, string ContentHash, string MarkedById, string MarkedByName);

    /// <summary>True when this exact version (id and content hash) carries an owner mark. Used by both audio-test gates.</summary>
    internal static async Task<bool> IsMarkedAsync(LearnerDbContext db, AiccAssetVersion version, CancellationToken ct)
        => await FindAsync(db, version, ct) is not null;

    private static async Task<AiccDocument?> FindAsync(LearnerDbContext db, AiccAssetVersion version, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.Where(d => d.Kind == Kind && d.RefId == version.Id && d.Status == AiccSp.StatusActive).ToListAsync(ct);
        foreach (var d in docs)
        {
            try
            {
                var b = System.Text.Json.JsonSerializer.Deserialize<Body>(d.BodyJson, JsonSupport.Options);
                if (b is not null && b.ContentHash == version.ContentHash) return d;
            }
            catch (System.Text.Json.JsonException) { /* an unreadable mark never unlocks anything */ }
        }
        return null;
    }

    private async Task<string?> RefusalAsync(AiccAssetVersion version, CancellationToken ct)
    {
        if (AiccSpCardTestService.TestableStatuses.Contains(version.Status)) return "This version already passed the independent review, so it can already be tested.";
        if (version.Status != AiccAssetStatuses.CodeValidated)
            return $"The free automatic checks must pass first; this version is {version.Status.Replace('_', ' ')}. Run the automatic checks.";
        var blocking = await db.AiccFindings.AnyAsync(f => f.AssetVersionId == version.Id && f.Status == AiccFindingStatuses.Open
            && (f.Severity == AiccSeverities.Critical || f.Severity == AiccSeverities.High), ct);
        return blocking ? "This version has an unresolved critical or high finding. Resolve it first." : null;
    }

    public async Task<AiccSpOwnerReviewView> GetAsync(string versionId, CancellationToken ct)
    {
        var (_, version, _) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        var doc = await FindAsync(db, version, ct);
        if (doc is not null)
        {
            var b = System.Text.Json.JsonSerializer.Deserialize<Body>(doc.BodyJson, JsonSupport.Options)!;
            return new AiccSpOwnerReviewView(true, false, null, b.MarkedByName, doc.CreatedAt);
        }
        var reason = await RefusalAsync(version, ct);
        return new AiccSpOwnerReviewView(false, reason is null, reason, null, null);
    }

    public async Task<AiccSpOwnerReviewView> MarkAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Marking a card as owner reviewed needs the Content Editor role.");
        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (await FindAsync(db, version, ct) is not null) return await GetAsync(versionId, ct);
        var refusal = await RefusalAsync(version, ct);
        if (refusal is not null) throw ApiException.Conflict("aicc_sp_owner_review_state", refusal);

        var doc = AiccSpDocs.NewDoc(Kind, version.Id, AiccSp.StatusActive, new Body(version.Id, version.ContentHash, actor.Id, actor.Name), actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.owner_reviewed_for_audio_test", "asset_version", version.Id, null,
                new { version.ContentHash, scenario = scenario.Title, assetId = asset.Id, unlocks = "audio testing only; approval and publishing are separate" }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return new AiccSpOwnerReviewView(true, false, null, actor.Name, doc.CreatedAt);
    }
}
