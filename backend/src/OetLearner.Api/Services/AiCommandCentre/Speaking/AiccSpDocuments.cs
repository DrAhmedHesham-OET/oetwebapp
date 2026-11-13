using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

/// <summary>A governance document of this module, with its body parsed so the API returns it as JSON rather than as an escaped string.</summary>
public sealed record AiccSpDocView(string Id, string Kind, string? RefId, string? Status, JsonElement Body, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public static class AiccSpDocs
{
    public static AiccSpDocView View(AiccDocument d)
    {
        JsonElement body;
        try
        {
            body = JsonSerializer.Deserialize<JsonElement>(d.BodyJson);
        }
        catch (JsonException)
        {
            body = JsonSerializer.Deserialize<JsonElement>("{}");
        }

        return new AiccSpDocView(d.Id, d.Kind, d.RefId, d.Status, body, d.CreatedBy, d.CreatedAt, d.UpdatedAt);
    }

    public static AiccDocument NewDoc(string kind, string? refId, string? status, object body, string createdBy)
    {
        var now = AiccHash.NowMicros();
        return new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = kind, RefId = refId, Status = status, BodyJson = JsonSupport.Serialize(body),
            CreatedBy = createdBy, CreatedAt = now, UpdatedAt = now,
        };
    }

    /// <summary>The scenario asset and version for a version id, refusing anything that is not a Speaking scenario.</summary>
    public static async Task<(AiccAsset Asset, AiccAssetVersion Version, AiccSpScenario Scenario)> LoadScenarioAsync(LearnerDbContext db, string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Speaking || asset.AssetType != AiccSp.AssetType)
            throw ApiException.Validation("aicc_sp_not_scenario", "That version is not a Speaking scenario.");
        var parsed = AiccSpParser.Parse(version.ContentJson);
        if (parsed.Scenario is null) throw ApiException.Validation("aicc_sp_unreadable", parsed.Problem ?? "The scenario cannot be read.");
        return (asset, version, parsed.Scenario);
    }

    public static string ProfessionOf(AiccAsset asset, AiccSpScenario s)
        => string.IsNullOrWhiteSpace(asset.Profession) ? s.Profession : asset.Profession;

    /// <summary>The bundle and the model a version's text tests and replays run on: the bundle the version was generated with, else the Speaking Factory's
    /// staging pointer, else its draft pointer. The model is the bundle's own provider and model (ModelConfigJson).</summary>
    public static async Task<(AiccReleaseBundle Bundle, AiccSpModelRoute Route)> ResolveGenerationBundleAsync(LearnerDbContext db, AiccAssetVersion version, CancellationToken ct)
    {
        AiccReleaseBundle? bundle = null;
        var sourceId = version.SourceBundleId;
        if (!string.IsNullOrWhiteSpace(sourceId))
            bundle = await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == sourceId, ct);
        if (bundle is null)
        {
            var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == AiccAgentTypes.SpeakingFactory).ToListAsync(ct);
            var pointer = pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Staging) ?? pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Draft);
            if (pointer is not null)
                bundle = await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == pointer.BundleId, ct);
        }

        if (bundle is null)
            throw ApiException.Conflict("aicc_sp_no_bundle", "There is no Speaking Factory bundle with a model. Create a draft bundle for the Speaking Factory first.");
        var route = AiccSpModelRoutes.FromModelConfig(bundle.ModelConfigJson)
                    ?? throw ApiException.Conflict("aicc_sp_no_model", "The bundle's model configuration names no provider and model. Add {\"provider\":\"...\",\"model\":\"...\"} in a new bundle.");
        return (bundle, route);
    }
}

public interface IAiccSpSimulationService
{
    Task<IReadOnlyList<AiccSpDocView>> ListTranscriptsAsync(string versionId, CancellationToken ct);
    Task<AiccSpDocView> GetTranscriptAsync(string docId, CancellationToken ct);
    Task<AiccSpDocView> ReplayAsync(string sourceTranscriptId, string targetVersionId, AiccActor actor, CancellationToken ct);
}

/// <summary>Stored simulation transcripts, and F21 (anonymised transcript replay): the mechanism only. The candidate lines of a STORED SIMULATION transcript
/// are replayed against another scenario version to see how its patient behaves. Real candidate transcripts are consent-gated and are never read here.</summary>
public sealed class AiccSpSimulationService(
    LearnerDbContext db, IAiccSpDialogue dialogue, IAiccTransaction tx, IAiccAuditService audit) : IAiccSpSimulationService
{
    public async Task<IReadOnlyList<AiccSpDocView>> ListTranscriptsAsync(string versionId, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking()
            .Where(d => (d.Kind == AiccSp.DocSimulation || d.Kind == AiccSp.DocReplay) && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).Take(100).ToListAsync(ct);
        return rows.Select(AiccSpDocs.View).ToList();
    }

    public async Task<AiccSpDocView> GetTranscriptAsync(string docId, CancellationToken ct)
    {
        var row = await db.AiccDocuments.AsNoTracking()
                      .FirstOrDefaultAsync(d => d.Id == docId && (d.Kind == AiccSp.DocSimulation || d.Kind == AiccSp.DocReplay || d.Kind == AiccSp.DocCardTest), ct)
                  ?? throw ApiException.NotFound("aicc_sp_transcript_not_found", "That transcript does not exist.");
        return AiccSpDocs.View(row);
    }

    public async Task<AiccSpDocView> ReplayAsync(string sourceTranscriptId, string targetVersionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Replaying a transcript needs the Content Editor role.");
        var source = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == sourceTranscriptId && d.Kind == AiccSp.DocSimulation, ct)
                     ?? throw ApiException.NotFound("aicc_sp_transcript_not_found", "Only a stored simulation transcript can be replayed. Real candidate transcripts are never used.");
        if (source.Status != AiccSp.StatusCompleted)
            throw ApiException.Conflict("aicc_sp_transcript_incomplete", "Only a completed simulation transcript can be replayed.");

        var lines = new List<string>();
        using (var body = JsonDocument.Parse(source.BodyJson))
        {
            var turns = AiccSpJson.Arr(body.RootElement, "turns");
            if (turns.ValueKind == JsonValueKind.Array)
            {
                foreach (var turn in turns.EnumerateArray())
                {
                    if (AiccSpJson.Str(turn, "speaker") == "candidate" && AiccSpJson.Str(turn, "text").Length > 0) lines.Add(AiccSpJson.Str(turn, "text"));
                }
            }
        }

        if (lines.Count == 0) throw ApiException.Conflict("aicc_sp_transcript_empty", "That transcript has no candidate lines to replay.");

        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, targetVersionId, ct);
        var (bundle, route) = await AiccSpDocs.ResolveGenerationBundleAsync(db, version, ct);
        // The resource key is at most 64 characters (the platform's operation table) and unique to this replay, so replaying the same lines twice is two operations.
        var scope = new AiccSpCallScope(bundle.AgentId, AiccSpDocs.ProfessionOf(asset, scenario), scenario.CardType, actor.Id, $"replay:{Guid.NewGuid():N}", version.Id);

        var transcript = new List<AiccSpTurn>();
        decimal cost = 0;
        var calls = 0;
        string? provider = null;
        string? model = null;
        for (var n = 1; n <= lines.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            transcript.Add(new AiccSpTurn(n, "candidate", lines[n - 1]));
            var reply = await dialogue.PatientReplyAsync(route, scope, scenario, transcript, ++calls, ct);
            cost += reply.CostUsd;
            provider = reply.Provider;
            model = reply.Model;
            transcript.Add(new AiccSpTurn(n, "patient", reply.Text));
        }

        var behaviour = AiccSpJson.Str(JsonSerializer.Deserialize<JsonElement>(source.BodyJson), "behaviour");
        var trace = AiccSpDisclosureTracer.Trace(scenario, transcript, expectVolunteered: false);
        var doc = AiccSpDocs.NewDoc(AiccSp.DocReplay, version.Id, AiccSp.StatusCompleted, new
        {
            sourceTranscriptId = source.Id, sourceVersionId = source.RefId, targetVersionId = version.Id, contentHash = version.ContentHash,
            behaviour, provider, model, costUsd = cost, turns = transcript, trace = trace.Rows, facts = trace.Facts, coachingTurns = trace.CoachingTurns,
            note = "Replay of a stored simulation transcript. No real candidate data was used.",
        }, actor.Id);

        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.transcript_replayed", "asset_version", version.Id, null,
                new { sourceTranscriptId = source.Id, replayId = doc.Id, turns = lines.Count, costUsd = cost }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return AiccSpDocs.View(doc);
    }
}
