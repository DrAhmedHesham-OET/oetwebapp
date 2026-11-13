using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// Publication of an approved Speaking scenario (spec section 07, "Publication to Live Agent and Speaking Mock Bank"). The destination adapters create and
// publish the platform's EXISTING RolePlayCard and InterlocutorScript through the EXISTING admin services (so the platform's own publish gate decides), and
// optionally place the card in a DRAFT speaking mock set. Hidden information goes only into the interlocutor script. Nothing here changes a live runtime,
// a prompt, the voice logic or any learner DTO: once a card is published the live runtime reads it exactly as it reads any other card.

public sealed record AiccSpMockPlacement(string MockSetId, int Slot, string PreviousContentId, string TargetRef);

public sealed record AiccSpCardLink(
    string VersionId, string AssetId, string ContentHash, string CardId, string ContentItemId, string ScriptId, string PreparedBy, DateTimeOffset PreparedAt,
    List<AiccSpMockPlacement> MockPlacements);

internal static class AiccSpLinks
{
    public const string Prepared = "prepared";
    public const string Published = "published";
    public const string Archived = "archived";

    /// <summary>The link between a scenario version and the platform card made from it (tracked, so a change is saved with the publication).</summary>
    public static Task<AiccDocument?> FindAsync(LearnerDbContext db, string versionId, CancellationToken ct)
        => db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccSp.DocCardLink && d.RefId == versionId, ct);

    public static AiccSpCardLink Read(AiccDocument doc)
        => JsonSerializer.Deserialize<AiccSpCardLink>(doc.BodyJson, JsonSupport.Options)
           ?? throw ApiException.Conflict("aicc_sp_link_unreadable", "The record linking this version to its platform card cannot be read.");

    public static void Write(AiccDocument doc, AiccSpCardLink link, string status)
    {
        doc.BodyJson = JsonSupport.Serialize(link);
        doc.Status = status;
        doc.UpdatedAt = AiccHash.NowMicros();
    }
}

public sealed record AiccSpMockSetOption(string Id, string Title, string ProfessionId, string Slot1ContentId, string Slot1Title, string Slot2ContentId, string Slot2Title);

public sealed record AiccSpPublishTargetView(string Kind, string Ref, string Label, string WhereUsed);

public sealed record AiccSpPublishPlan(
    string VersionId, string Status, string? CardId, string? CardStatus, bool GatesPass, string? GateRefusal, IReadOnlyList<string> MappingWarnings,
    IReadOnlyList<AiccSpMockSetOption> MockSets, IReadOnlyList<AiccSpPublishTargetView> Targets, string Note);

public interface IAiccSpPublishService
{
    Task<AiccSpDocView> PrepareCardAsync(string versionId, AiccActor actor, CancellationToken ct);
    Task<AiccSpPublishPlan> PlanAsync(string versionId, CancellationToken ct);
}

public sealed class AiccSpPublishService(
    LearnerDbContext db, IServiceProvider services, AiccSpPublishGate gate, IAiccTransaction tx, IAiccAuditService audit) : IAiccSpPublishService
{
    // Resolved on use: the platform's admin service is a large graph that a review in the ai-worker never needs.
    private AdminService admin => services.GetRequiredService<AdminService>();

    /// <summary>Creates the DRAFT platform card and interlocutor script for an approved version. The card is not visible to any learner until the
    /// publication is made; its id is then the publication's target reference. Idempotent: a version that already has a card returns it.</summary>
    public async Task<AiccSpDocView> PrepareCardAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can prepare the platform card.");
        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (version.Status is not (AiccAssetStatuses.Approved or AiccAssetStatuses.Staged))
            throw ApiException.Conflict("aicc_sp_prepare_state", $"The platform card is prepared from an approved or staged version; this one is {version.Status}.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
        var blocking = AiccSpChecks.Run(asset.Profession, version.ContentJson).Where(i => i.Severity is AiccSeverities.Critical or AiccSeverities.High).ToList();
        if (blocking.Count > 0)
            throw ApiException.Conflict("aicc_sp_prepare_issues",
                $"The scenario still has {blocking.Count} blocking issue(s), for example: {blocking[0].Explanation} Fix them in a new version first.");

        return await tx.RunAsync(async () =>
        {
            var existing = await AiccSpLinks.FindAsync(db, version.Id, ct);
            if (existing is not null) return AiccSpDocs.View(existing);

            var mapping = AiccSpPlatformMapper.Map(scenario, asset.Profession);
            if (mapping.Warnings.Count > 0)
                throw ApiException.Conflict("aicc_sp_prepare_fit", $"The scenario does not fit the platform card: {string.Join(" ", mapping.Warnings)}");

            var card = await admin.CreateSpeakingRolePlayCardAsync(actor.Id, actor.Name, mapping.Card, ct);
            var script = await admin.UpsertInterlocutorScriptAsync(actor.Id, actor.Name, card.CardId, mapping.Script, ct);
            var item = await db.ContentItems.FirstOrDefaultAsync(c => c.Id == card.ContentItemId, ct);
            if (item is not null)
            {
                item.DetailJson = mapping.MockDetailJson;
                item.UpdatedAt = DateTimeOffset.UtcNow;
            }

            var link = new AiccSpCardLink(version.Id, asset.Id, version.ContentHash, card.CardId, card.ContentItemId, script.ScriptId, actor.Id, DateTimeOffset.UtcNow, []);
            var doc = AiccSpDocs.NewDoc(AiccSp.DocCardLink, version.Id, AiccSpLinks.Prepared, link, actor.Id);
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.card_prepared", "asset_version", version.Id, null,
                new { cardId = card.CardId, contentItemId = card.ContentItemId, scriptId = script.ScriptId, version.ContentHash }, "A draft platform card was created from the approved version.", ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<AiccSpPublishPlan> PlanAsync(string versionId, CancellationToken ct)
    {
        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        var linkDoc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccSp.DocCardLink && d.RefId == versionId, ct);
        AiccSpCardLink? link = linkDoc is null ? null : AiccSpLinks.Read(linkDoc);
        string? cardStatus = null;
        if (link is not null)
        {
            var card = await db.RolePlayCards.AsNoTracking().Where(c => c.Id == link.CardId).Select(c => new { c.Status }).FirstOrDefaultAsync(ct);
            cardStatus = card?.Status.ToString().ToLowerInvariant();
        }

        var warnings = new List<string>();
        string? professionSlug = null;
        try
        {
            var mapping = AiccSpPlatformMapper.Map(scenario, asset.Profession);
            warnings.AddRange(mapping.Warnings);
            professionSlug = mapping.Card.ProfessionId;
        }
        catch (ApiException ex)
        {
            warnings.Add(ex.Message);
        }

        var refusal = await gate.CheckAsync(asset, version, ct);
        var mockSets = new List<AiccSpMockSetOption>();
        if (professionSlug is not null)
        {
            var sets = await db.SpeakingMockSets.AsNoTracking()
                .Where(m => m.Status == SpeakingMockSetStatus.Draft && m.ProfessionId == professionSlug).OrderBy(m => m.Title).Take(100).ToListAsync(ct);
            var contentIds = sets.SelectMany(m => new[] { m.RolePlay1ContentId, m.RolePlay2ContentId }).Distinct().ToList();
            var titles = await db.ContentItems.AsNoTracking().Where(c => contentIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
            string TitleOf(string id) => titles.TryGetValue(id, out var title) ? title : "(missing)";
            mockSets.AddRange(sets.Select(m => new AiccSpMockSetOption(m.Id, m.Title, m.ProfessionId, m.RolePlay1ContentId, TitleOf(m.RolePlay1ContentId),
                m.RolePlay2ContentId, TitleOf(m.RolePlay2ContentId))));
        }

        var targets = new List<AiccSpPublishTargetView>();
        if (link is not null)
        {
            targets.Add(new AiccSpPublishTargetView(AiccSp.TargetCard, link.CardId, "Platform role-play card",
                "Learners see the card in the Speaking catalogue and the Live Virtual Patient uses it from the next session."));
            targets.Add(new AiccSpPublishTargetView(AiccSp.TargetPractice, AiccSp.PracticeLivePatient, "Live Virtual Patient practice",
                "Records that the card is verified ready for the Live Virtual Patient. A published card is already available to it."));
        }

        return new AiccSpPublishPlan(version.Id, version.Status, link?.CardId, cardStatus, refusal is null, refusal, warnings, mockSets, targets,
            "Choose the platform card first, then optionally a draft mock set and slot. Only a draft mock set is ever edited from here: publish the set on the Speaking Mock Sets page afterwards. "
            + "A session already running keeps the card it started with; a new session uses the newly published card.");
    }
}

/// <summary>Publication target "speaking_card": publishes (and unpublishes) the platform role-play card made from the version. The reference is the card id
/// returned by the prepare step. The platform's own publish gate (interlocutor script, background, at least three tasks) decides; its refusal stops the
/// whole publication and nothing is recorded.</summary>
public sealed class AiccSpCardPublishTarget(LearnerDbContext db, IServiceProvider services) : IAiccPublishTarget
{
    private AdminService admin => services.GetRequiredService<AdminService>();

    public string Kind => AiccSp.TargetCard;

    public async Task PublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        var doc = await AiccSpLinks.FindAsync(db, version.Id, ct)
                  ?? throw ApiException.Conflict("aicc_sp_card_not_prepared", "Prepare the platform card for this version first. Its card id is the target reference.");
        var link = AiccSpLinks.Read(doc);
        if (!string.Equals(link.CardId, targetRef, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_sp_card_ref_mismatch", "The target reference is not the card prepared for this version.");
        if (!string.Equals(link.ContentHash, version.ContentHash, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_sp_card_stale", "The prepared card was made from different content than this version.");

        // The existing service runs the platform's own publish gate (EvaluatePublishGate) and refuses with its own message.
        await admin.PublishSpeakingRolePlayCardAsync(actor.Id, actor.Name, link.CardId, ct);
        AiccSpLinks.Write(doc, link, AiccSpLinks.Published);
        await db.SaveChangesAsync(ct);
    }

    public async Task UnpublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        await admin.ArchiveSpeakingRolePlayCardAsync(actor.Id, actor.Name, targetRef, ct);
        var doc = await AiccSpLinks.FindAsync(db, version.Id, ct);
        if (doc is not null)
        {
            AiccSpLinks.Write(doc, AiccSpLinks.Read(doc), AiccSpLinks.Archived);
            await db.SaveChangesAsync(ct);
        }
    }
}

/// <summary>Publication target "mock_set": places the published card in one slot (1 or 2) of a DRAFT speaking mock set. The reference is
/// "{mockSetId}:{slot}". Only a draft set is edited: a published set may have learners mid-exam, so it is never changed from here. List the speaking_card
/// target first so the card is already published. Unpublishing puts the previous content back when the slot still holds this card.</summary>
public sealed class AiccSpMockSetPublishTarget(LearnerDbContext db, IServiceProvider services) : IAiccPublishTarget
{
    private AdminService admin => services.GetRequiredService<AdminService>();

    public string Kind => AiccSp.TargetMockSet;

    private static (string MockSetId, int Slot) ParseRef(string targetRef)
    {
        var parts = targetRef.Split(':');
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || !int.TryParse(parts[1], out var slot) || slot is not (1 or 2))
            throw ApiException.Validation("aicc_sp_mock_ref", "A mock set target is written {mockSetId}:{slot}, with the slot 1 or 2.");
        return (parts[0].Trim(), slot);
    }

    public async Task PublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        var (mockSetId, slot) = ParseRef(targetRef);
        var doc = await AiccSpLinks.FindAsync(db, version.Id, ct)
                  ?? throw ApiException.Conflict("aicc_sp_card_not_prepared", "Prepare the platform card for this version first.");
        var link = AiccSpLinks.Read(doc);
        var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == link.CardId, ct)
                   ?? throw ApiException.Conflict("aicc_sp_card_missing", "The platform card no longer exists.");
        if (card.Status != ContentStatus.Published)
            throw ApiException.Conflict("aicc_sp_mock_card_unpublished", "List the speaking_card target before the mock_set target, so the card is published first.");

        var set = await db.SpeakingMockSets.FirstOrDefaultAsync(m => m.Id == mockSetId, ct)
                  ?? throw ApiException.NotFound("speaking_mock_set_not_found", "That speaking mock set does not exist.");
        if (set.Status != SpeakingMockSetStatus.Draft)
            throw ApiException.Conflict("aicc_sp_mock_not_draft",
                "Only a draft mock set can be edited from here: a published set may have learners mid-exam. Unpublish it or create a draft set on the Speaking Mock Sets page.");
        if (!string.Equals(set.ProfessionId, card.ProfessionId, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("aicc_sp_mock_profession", $"The mock set is for {set.ProfessionId}; the card is for {card.ProfessionId}.");

        var previous = slot == 1 ? set.RolePlay1ContentId : set.RolePlay2ContentId;
        if (!string.Equals(previous, card.ContentItemId, StringComparison.Ordinal))
        {
            // The platform's own mock-set service validates both role-plays (speaking, published, revisioned, sourced, complete).
            await admin.UpdateSpeakingMockSetAsync(actor.Id, actor.Name, mockSetId,
                new AdminSpeakingMockSetUpdateRequest(
                    RolePlay1ContentId: slot == 1 ? card.ContentItemId : null,
                    RolePlay2ContentId: slot == 2 ? card.ContentItemId : null), ct);
        }

        link.MockPlacements.RemoveAll(p => p.TargetRef == targetRef);
        link.MockPlacements.Add(new AiccSpMockPlacement(mockSetId, slot, previous, targetRef));
        AiccSpLinks.Write(doc, link, doc.Status ?? AiccSpLinks.Published);
        await db.SaveChangesAsync(ct);
    }

    public async Task UnpublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        var (mockSetId, slot) = ParseRef(targetRef);
        var doc = await AiccSpLinks.FindAsync(db, version.Id, ct);
        if (doc is null) return;
        var link = AiccSpLinks.Read(doc);
        var placement = link.MockPlacements.FirstOrDefault(p => p.TargetRef == targetRef);
        var set = await db.SpeakingMockSets.FirstOrDefaultAsync(m => m.Id == mockSetId, ct);
        if (placement is null || set is null || string.IsNullOrWhiteSpace(placement.PreviousContentId)) return;
        var current = slot == 1 ? set.RolePlay1ContentId : set.RolePlay2ContentId;
        // Someone changed the slot since: leave their choice alone.
        if (!string.Equals(current, link.ContentItemId, StringComparison.Ordinal)) return;
        if (slot == 1) set.RolePlay1ContentId = placement.PreviousContentId;
        else set.RolePlay2ContentId = placement.PreviousContentId;
        set.UpdatedAt = DateTimeOffset.UtcNow;
        link.MockPlacements.RemoveAll(p => p.TargetRef == targetRef);
        AiccSpLinks.Write(doc, link, doc.Status ?? AiccSpLinks.Archived);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Publication target "practice" (reference "live_patient"): checks that the published card is ready for the Live Virtual Patient, using the same
/// read-only readiness rule the live runtime uses. It changes nothing: a published card with an authored interlocutor script is available to the live
/// patient practice automatically, and the live runtime is never touched.</summary>
public sealed class AiccSpPracticePublishTarget(LearnerDbContext db) : IAiccPublishTarget
{
    public string Kind => AiccSp.TargetPractice;

    public async Task PublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        if (!string.Equals(targetRef, AiccSp.PracticeLivePatient, StringComparison.Ordinal))
            throw ApiException.Validation("aicc_sp_practice_ref", "The only practice target is live_patient.");
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccSp.DocCardLink && d.RefId == version.Id, ct)
                  ?? throw ApiException.Conflict("aicc_sp_card_not_prepared", "Prepare the platform card for this version first.");
        var link = AiccSpLinks.Read(doc);
        var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == link.CardId, ct)
                   ?? throw ApiException.Conflict("aicc_sp_card_missing", "The platform card no longer exists.");
        if (card.Status != ContentStatus.Published)
            throw ApiException.Conflict("aicc_sp_practice_unpublished", "List the speaking_card target first so the card is published.");
        var script = await db.InterlocutorScripts.AsNoTracking().FirstOrDefaultAsync(s => s.RolePlayCardId == card.Id, ct);
        var readiness = LiveVoiceContentReadinessService.TryResolveExisting(card, script);
        if (readiness is null || readiness.NeedsOwnerInput)
            throw ApiException.Conflict("aicc_sp_practice_not_ready", "The card's interlocutor script is not ready for the Live Virtual Patient.");
    }

    public Task UnpublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct) => Task.CompletedTask;
}
