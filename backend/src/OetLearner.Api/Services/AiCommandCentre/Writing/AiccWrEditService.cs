using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrEditSpan(string Id, string ParagraphRole, string? CurrentText, string? ProposedText, string Change);

public sealed record AiccWrEditPreview(
    string Id, string VersionId, string Status, string Instruction, string InterpretationEnglish, string Operation,
    IReadOnlyList<AiccWrEditSpan> Spans, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, int WordsBefore, int WordsAfter,
    string BaseContentHash, string Provider, string Model, string? AppliedVersionId, string CreatedBy, DateTimeOffset CreatedAt);

public sealed record AiccWrEditApplyResult(
    AiccAssetVersionView Version, string PatchId, IReadOnlyList<AiccWrDiffLine> Diff, int UntouchedSentences, bool UntouchedIdentical,
    int WordsBefore, int WordsAfter, string NextStep);

/// <summary>Scoped editing with an interpretation preview (spec section 06, F03, AT-W4). An editor writes an instruction in Arabic or English; the
/// model restates it in English and names the exact sentences and new wording; the plan is checked deterministically and stored; nothing changes until
/// a person confirms that exact plan. Applying it creates a NEW version in which every untouched sentence is byte-identical (asserted, and shown),
/// records a correction patch with the diff, and leaves the new version as a draft that must go through validation and review again. It is never
/// approved automatically, and the earlier version never changes.</summary>
public interface IAiccWrEditService
{
    Task<AiccWrEditPreview> PreviewAsync(string versionId, string instruction, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccWrEditPreview>> ListPreviewsAsync(string versionId, CancellationToken ct);
    Task<AiccWrEditApplyResult> ApplyAsync(string versionId, string previewId, bool confirmed, AiccActor actor, CancellationToken ct);

    /// <summary>"Apply this correction": one of the version's exact corrections (<see cref="AiccWrCorrections"/>) saved as a NEW draft version through the same
    /// scoped-edit path (every other sentence byte-identical). Free (no model call) and audited. Refused when a newer version exists.</summary>
    Task<AiccWrEditApplyResult> ApplyCorrectionAsync(string versionId, string correctionId, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrEditService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccAssetService assets,
    IAiccRegistryService registry,
    IAiccModelCaller caller) : IAiccWrEditService
{
    private sealed class PreviewBody
    {
        public AiccWrEditPreview? View { get; set; }
        public AiccWrEditPlan? Plan { get; set; }
    }

    private async Task<(AiccAsset Asset, AiccAssetVersion Version, AiccWrContent Content)> LoadAsync(string versionId, bool tracked, CancellationToken ct)
    {
        var versions = tracked ? db.AiccAssetVersions.AsQueryable() : db.AiccAssetVersions.AsNoTracking();
        var version = await versions.FirstOrDefaultAsync(v => v.Id == versionId, ct) ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
        return (asset, version, AiccWrContentReader.Read(version.ContentJson));
    }

    private async Task<(AiccWrModelConfig Config, AiccReleaseBundle Bundle)> ModelAsync(CancellationToken ct)
    {
        var agent = (await registry.GetAgentAsync(AiccAgentTypes.WritingGenerator, ct)).Agent;
        if (agent.Activation != AiccActivation.Active)
            throw ApiException.Conflict("aicc_agent_not_active", $"{agent.DisplayName} is {agent.Activation.ToUpperInvariant()}: a Super Admin must activate it before it can call a model.");
        var bundle = await registry.ResolveBundleAsync(AiccAgentTypes.WritingGenerator, AiccEnvironments.Staging, ct)
                     ?? await registry.ResolveBundleAsync(AiccAgentTypes.WritingGenerator, AiccEnvironments.Draft, ct)
                     ?? throw ApiException.Conflict("aicc_no_bundle", "The Writing Factory agent has no bundle yet. Create a draft bundle first.");
        var cfg = AiccWrStepSupport.ConfigOf(bundle)
                  ?? throw ApiException.Conflict("aicc_bundle_no_model", "The pinned bundle does not name a provider and a model.");
        return (cfg, bundle);
    }

    public async Task<AiccWrEditPreview> PreviewAsync(string versionId, string instruction, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Editing needs the Content Editor role.");
        var text = (instruction ?? "").Trim();
        var maxChars = Tunables.AiccWrEditMaxInstructionChars.Value;
        if (text.Length == 0 || text.Length > maxChars)
            throw ApiException.Validation("aicc_instruction_invalid", $"Write an instruction of 1 to {maxChars} characters, in Arabic or English.");

        var (asset, version, content) = await LoadAsync(versionId, tracked: false, ct);
        if (content.ModelAnswer is not { Sentences.Count: > 0 } letter)
            throw ApiException.Conflict("aicc_edit_no_sentences", "This version has no model answer sentences to edit.");
        // The model is grounded in the rulebook of this profession and letter type: neither may be guessed (a blank profession would silently become Medicine).
        var profession = AiccWrContentReader.CanonicalProfession(asset.Profession ?? content.Profession)
                         ?? throw ApiException.Conflict("aicc_profession_unknown", "This version's profession is not one the platform rulebooks know. Correct it first.");
        if (!WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(content.LetterType))
            throw ApiException.Conflict("aicc_letter_type_invalid", "This version's letter type is not a catalogue code (LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT), so a model cannot be grounded in the right rules. Correct it first.");
        var letterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType);
        var (cfg, bundle) = await ModelAsync(ct);

        var sentencesJson = JsonSupport.Serialize(letter.Sentences.Select(s => new { s.Id, s.ParagraphRole, s.Text, s.SourceRefs }));
        var notesJson = JsonSupport.Serialize(content.Notes.Select(n => new { n.N, n.Text }));
        var prompt = AiccWrPrompts.EditPlan(text, sentencesJson, notesJson, AiccWrEditApplier.MaxNewSentences);

        var maxRepairs = Tunables.AiccWrMaxRepairCalls.Value;
        var userInput = prompt.Text;
        AiccWrEditPlan? plan = null;
        IReadOnlyList<string> problems = [];
        string provider = cfg.Provider;
        string model = cfg.Model;
        var callNumber = 0;
        // The best valid plan so far and how far outside the word band it leaves the letter. A valid plan that leaves the body outside the band (by either counter)
        // gets ONE repair that is told the exact counts; a repair that comes back invalid, or worse, never throws the earlier valid plan away.
        AiccWrEditPlan? validPlan = null;
        var validOutside = int.MaxValue;
        var outsideBefore = AiccWrWordCount.Measure(letter).Outside;
        const string ScopeNote = "Change only sentences you already target: never widen the edit to other sentences just to fix the count, and keep the instruction's meaning. If the band cannot be reached that way, keep your plan as it is.";
        for (var attempt = 0; ; attempt++)
        {
            callNumber++;
            var call = await caller.CallAsync(new AiccModelCallRequest(
                AiccPurposes.Generation, AiccAgentTypes.WritingGenerator, AiccSkills.Writing, profession, letterType, null, "wr_edit",
                cfg.Provider, cfg.Model, cfg.Effort, userInput, actor.Id, versionId, null, null, versionId, callNumber,
                UserCachePrefixChars: prompt.StableChars, Operation: "edit"), ct);
            provider = call.Provider;
            model = call.Model;
            var json = AiccWrStepSupport.ExtractJson(call.Completion);
            if (json is null)
            {
                plan = null;
                problems = ["The reply was not a single JSON object."];
            }
            else
            {
                using var doc = JsonDocument.Parse(json);
                plan = AiccWrEditApplier.ReadPlan(doc.RootElement);
                problems = AiccWrEditApplier.Validate(content, plan);
            }

            if (problems.Count == 0 && plan is not null)
            {
                var afterLetter = AiccWrContentReader.Read(AiccWrEditApplier.Apply(version.ContentJson, plan).NewContentJson).ModelAnswer;
                var outside = AiccWrWordCount.Measure(afterLetter).Outside;
                if (outside < validOutside)
                {
                    validPlan = plan;
                    validOutside = outside;
                }

                // Inside the band, or the edit made it better, or no repair is left: this plan stands.
                if (outside == 0 || outside < outsideBefore || attempt >= maxRepairs || afterLetter is null) break;
                var hint = AiccWrWordCount.RepairHint(afterLetter, ScopeNote);
                if (hint is null) break;
                userInput = AiccWrPrompts.Repair(prompt.Text, json, [hint]);
                continue;
            }

            if (attempt >= maxRepairs) break;
            userInput = AiccWrPrompts.Repair(prompt.Text, json ?? call.Completion, problems);
        }

        if (validPlan is not null)
        {
            plan = validPlan;
            problems = [];
        }

        var spans = new List<AiccWrEditSpan>();
        var warnings = new List<string>();
        var wordsBefore = AiccWrWordCount.BodyWords(letter);
        var wordsAfter = wordsBefore;
        if (plan is not null && problems.Count == 0)
        {
            var outcome = AiccWrEditApplier.Apply(version.ContentJson, plan);
            var byId = letter.Sentences.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var d in outcome.Diff)
            {
                var role = byId.TryGetValue(d.Id, out var original) ? original.ParagraphRole : plan.NewSentences.FirstOrDefault()?.ParagraphRole ?? AiccWrConstants.RoleOther;
                spans.Add(new AiccWrEditSpan(d.Id, role, d.Before, d.After, d.Change));
            }

            wordsAfter = AiccWrWordCount.BodyWords(AiccWrContentReader.Read(outcome.NewContentJson).ModelAnswer);
            var band = AiccWrWordCount.Report(wordsAfter);
            if (!band.WithinBand) warnings.Add($"After this edit the body is {wordsAfter} words, outside the {band.Min} to {band.Max} target. You can still apply it; the validator will flag the length.");
            if (!outcome.UntouchedIdentical || !outcome.OtherContentIdentical)
                problems = [.. problems, "The plan would change something it did not name, so it cannot be applied."];
        }

        var status = problems.Count == 0 ? AiccWrConstants.PreviewPending : AiccWrConstants.PreviewInvalid;
        var id = Guid.NewGuid().ToString("N");
        var view = new AiccWrEditPreview(
            id, versionId, status, text, plan?.InterpretationEnglish ?? "", plan?.Operation ?? "", spans, problems, warnings, wordsBefore, wordsAfter,
            version.ContentHash, provider, model, null, actor.Id, AiccHash.NowMicros());
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = id, Kind = AiccWrConstants.DocEditPreview, RefId = versionId, Status = status,
                BodyJson = JsonSupport.Serialize(new PreviewBody { View = view, Plan = plan }), CreatedBy = actor.Id, CreatedAt = view.CreatedAt, UpdatedAt = view.CreatedAt,
            });
            await audit.AppendAsync(actor, "writing.edit_previewed", "asset_version", versionId, null,
                new { previewId = id, status, view.Operation, targets = spans.Select(s => s.Id).ToArray(), bundleId = bundle.Id }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return view;
    }

    public async Task<IReadOnlyList<AiccWrEditPreview>> ListPreviewsAsync(string versionId, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccWrConstants.DocEditPreview && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).Take(20).ToListAsync(ct);
        return rows.Select(d => JsonSupport.Deserialize(d.BodyJson, new PreviewBody()).View)
            .Where(v => v is not null).Select(v => v!).ToList();
    }

    public async Task<AiccWrEditApplyResult> ApplyAsync(string versionId, string previewId, bool confirmed, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Editing needs the Content Editor role.");
        if (!confirmed)
            throw ApiException.Validation("aicc_confirmation_required", "Confirm the previewed edit to apply it. Nothing changes until you do.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == previewId && d.Kind == AiccWrConstants.DocEditPreview && d.RefId == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_preview_not_found", "That edit preview does not exist for this version.");
            if (doc.Status != AiccWrConstants.PreviewPending)
                throw ApiException.Conflict("aicc_preview_not_pending", $"This preview is {doc.Status}; only a pending, valid preview can be applied.");
            var body = JsonSupport.Deserialize(doc.BodyJson, new PreviewBody());
            if (body.Plan is null || body.View is null) throw ApiException.Conflict("aicc_preview_unreadable", "The stored preview could not be read.");

            var (asset, version, content) = await LoadAsync(versionId, tracked: false, ct);
            if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash || version.ContentHash != body.View.BaseContentHash)
                throw ApiException.Conflict("aicc_content_tampered", "The version no longer matches the content this preview was made from.");
            var problems = AiccWrEditApplier.Validate(content, body.Plan);
            if (problems.Count > 0) throw ApiException.Conflict("aicc_preview_invalid", "The plan no longer fits the version: " + string.Join(" ", problems.Take(3)));

            var outcome = AiccWrEditApplier.Apply(version.ContentJson, body.Plan);
            if (!outcome.UntouchedIdentical || !outcome.OtherContentIdentical)
                throw ApiException.Conflict("aicc_edit_scope_violation", "The edit would change something it did not name, so it was not applied.");

            var newVersion = await assets.AddVersionAsync(asset.Id, outcome.NewContentJson, versionId, version.SourceBundleId, version.RulebookVersion, actor, ct);
            var wordsBefore = AiccWrWordCount.BodyWords(content.ModelAnswer);
            var wordsAfter = AiccWrWordCount.BodyWords(AiccWrContentReader.Read(outcome.NewContentJson).ModelAnswer);
            var now = AiccHash.NowMicros();
            var patchId = Guid.NewGuid().ToString("N");

            // The correction record of spec section 17: findings, target spans, original hash, patch text, new version, diff, re-run results, actor.
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = patchId, Kind = AiccDocumentKinds.CorrectionPatch, RefId = newVersion.Id, Status = "applied",
                BodyJson = JsonSupport.Serialize(new
                {
                    findingIds = Array.Empty<string>(), targetSpanIds = body.Plan.TargetSentenceIds, originalHash = version.ContentHash,
                    patchText = body.View.Instruction, interpretationEnglish = body.Plan.InterpretationEnglish, operation = body.Plan.Operation,
                    previewId, originalVersionId = versionId, newVersionId = newVersion.Id, diff = outcome.Diff, rerunResults = (object?)null,
                    untouchedSentences = outcome.UntouchedSentences, untouchedIdentical = outcome.UntouchedIdentical, actor = actor.Id,
                }),
                CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            });

            doc.Status = AiccWrConstants.PreviewApplied;
            body.View = body.View with { Status = AiccWrConstants.PreviewApplied, AppliedVersionId = newVersion.Id };
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, "writing.edit_applied", "asset_version", newVersion.Id, new { fromVersionId = versionId, fromHash = version.ContentHash },
                new { newVersionId = newVersion.Id, newVersion.ContentHash, patchId, previewId, body.Plan.Operation, targets = body.Plan.TargetSentenceIds }, body.View.Instruction.Length <= 900 ? body.View.Instruction : body.View.Instruction[..900], ct);
            await db.SaveChangesAsync(ct);
            return new AiccWrEditApplyResult(
                newVersion, patchId, outcome.Diff, outcome.UntouchedSentences, outcome.UntouchedIdentical, wordsBefore, wordsAfter,
                "The new version is a draft. Validate it and run the review again: an edit never carries an earlier approval over.");
        }, ct);
    }

    public async Task<AiccWrEditApplyResult> ApplyCorrectionAsync(string versionId, string correctionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Editing needs the Content Editor role.");
        var id = (correctionId ?? "").Trim();
        if (id.Length == 0 || id.Length > 128) throw ApiException.Validation("aicc_correction_invalid", "Choose a correction to apply.");

        return await tx.RunAsync(async () =>
        {
            var (asset, version, content) = await LoadAsync(versionId, tracked: false, ct);
            if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
                throw ApiException.Conflict("aicc_content_tampered", "The stored version does not match its content hash, so it cannot be corrected.");
            if (await db.AiccAssetVersions.AsNoTracking().AnyAsync(v => v.AssetId == asset.Id && v.VersionNumber > version.VersionNumber, ct))
                throw ApiException.Conflict("aicc_version_not_latest", "A newer version of this task exists. Open the newest version and apply the correction there.");
            var correction = AiccWrCorrections.Find(content).FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal))
                             ?? throw ApiException.Conflict("aicc_correction_not_found", "That correction no longer applies to this version. Refresh the analysis.");

            // The correction goes through the scoped-edit applier, so the same proof holds: only the named sentences change.
            var plan = new AiccWrEditPlan(
                correction.Label, AiccWrEditApplier.OpReplace, correction.Edits.Select(e => e.SentenceId).ToList(),
                // A repeated sentence id is refused by Validate below ("listed twice"), not thrown here.
                correction.Edits.GroupBy(e => e.SentenceId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().After, StringComparer.Ordinal), null, []);
            var problems = AiccWrEditApplier.Validate(content, plan);
            if (problems.Count > 0) throw ApiException.Conflict("aicc_correction_invalid", "The correction does not fit the version: " + string.Join(" ", problems.Take(3)));
            var outcome = AiccWrEditApplier.Apply(version.ContentJson, plan);
            if (!outcome.UntouchedIdentical || !outcome.OtherContentIdentical)
                throw ApiException.Conflict("aicc_edit_scope_violation", "The correction would change something it did not name, so it was not applied.");

            var newVersion = await assets.AddVersionAsync(asset.Id, outcome.NewContentJson, versionId, version.SourceBundleId, version.RulebookVersion, actor, ct);
            var wordsBefore = AiccWrWordCount.BodyWords(content.ModelAnswer);
            var wordsAfter = AiccWrWordCount.BodyWords(AiccWrContentReader.Read(outcome.NewContentJson).ModelAnswer);
            var now = AiccHash.NowMicros();
            var patchId = Guid.NewGuid().ToString("N");
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = patchId, Kind = AiccDocumentKinds.CorrectionPatch, RefId = newVersion.Id, Status = "applied",
                BodyJson = JsonSupport.Serialize(new
                {
                    findingIds = new[] { correction.Id }, ruleId = correction.RuleId, targetSpanIds = plan.TargetSentenceIds, originalHash = version.ContentHash,
                    patchText = correction.Label, operation = plan.Operation, originalVersionId = versionId, newVersionId = newVersion.Id, diff = outcome.Diff,
                    rerunResults = (object?)null, untouchedSentences = outcome.UntouchedSentences, untouchedIdentical = outcome.UntouchedIdentical, actor = actor.Id,
                    modelCall = false,
                }),
                CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            });
            await audit.AppendAsync(actor, "writing.correction_applied", "asset_version", newVersion.Id, new { fromVersionId = versionId, fromHash = version.ContentHash },
                new { newVersionId = newVersion.Id, newVersion.ContentHash, patchId, correctionId = correction.Id, correction.RuleId, targets = plan.TargetSentenceIds },
                correction.Label.Length <= 900 ? correction.Label : correction.Label[..900], ct);
            await db.SaveChangesAsync(ct);
            return new AiccWrEditApplyResult(
                newVersion, patchId, outcome.Diff, outcome.UntouchedSentences, outcome.UntouchedIdentical, wordsBefore, wordsAfter,
                "The correction was saved as a new draft version. Validate it and run the review again: the earlier version and its approval are unchanged.");
        }, ct);
    }
}
