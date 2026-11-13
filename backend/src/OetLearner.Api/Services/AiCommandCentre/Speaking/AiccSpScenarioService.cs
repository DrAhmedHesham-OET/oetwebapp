using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

public sealed record AiccSpIssueView(string Severity, string Category, string Anchor, string Quote, string Explanation);

public sealed record AiccSpPlatformPreview(string? ProfessionSlug, string? PrimaryCategory, string HiddenInformation, string PatientBackground, IReadOnlyList<string> Warnings);

/// <summary>What the editor shows for a scenario: the paired cards rendered from the one record, the coverage report, every validator issue and how the
/// scenario maps onto the platform's role-play card. Nothing here is a candidate-facing projection.</summary>
public sealed record AiccSpAnalysis(
    bool Readable, string? Problem, AiccSpCardPair? Cards, IReadOnlyList<AiccSpIssueView> Issues, int Blocking, string ClinicalCoreHash, AiccSpPlatformPreview? Platform);

public sealed record AiccSpGenerateRequest(
    string Profession, string CardType, string? Topic, string? Setting, string? Difficulty, string? ClinicalCore, string[]? Objectives, string? Persona,
    string? Challenge, string? Title, int? Count, decimal? SpendCapUsd, decimal? EstimatedCostUsd, string? BundleId, bool? RequiresSecondApproval, string? AssetId);

public sealed record AiccSpVariantRow(
    string AssetId, string VersionId, int VersionNumber, string Title, string Status, string EmotionalStance, string ClinicalCoreHash, bool DeclaredVariant, bool SameClinicalCore);

public sealed record AiccSpReadiness(
    bool GenerationEnabled, bool ReviewEnabled, IReadOnlyList<string> AllowedProviders, double DailyCapUsd, decimal SpentTodayUsd,
    string AgentActivation, IReadOnlyList<string> AgentMissingDependencies, int SimulationTurns, int SimulationCallsPerRun, int CardTestMaxTurns,
    int BatchMaxScenarios, string TunablesPage);

public interface IAiccSpVariantService
{
    Task<AiccAssetDetail> CreateVariantAsync(string sourceVersionId, string patchJson, string? title, AiccActor actor, CancellationToken ct, string? bundleId = null);
    Task<IReadOnlyList<AiccSpVariantRow>> ListVariantsAsync(string versionId, CancellationToken ct);
}

/// <summary>Persona variants (F18, F17). Kept apart from the scenario service so the variant job step can depend on it without a cycle through the job service.</summary>
public sealed class AiccSpVariantService(LearnerDbContext db, IAiccAssetService assets, IAiccTransaction tx, IAiccAuditService audit) : IAiccSpVariantService
{
    public async Task<AiccAssetDetail> CreateVariantAsync(string sourceVersionId, string patchJson, string? title, AiccActor actor, CancellationToken ct, string? bundleId = null)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Creating a variant needs the Content Editor role.");
        var (asset, version, _) = await AiccSpDocs.LoadScenarioAsync(db, sourceVersionId, ct);
        var built = AiccSpVariantBuilder.Build(version.ContentJson, patchJson, title, asset.Id, version.Id);
        var shortTitle = built.Title.Length <= 256 ? built.Title : built.Title[..256];
        var created = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
            AiccSkills.Speaking, asset.Profession, AiccSp.AssetType, asset.Topic, asset.Difficulty, shortTitle, built.ContentJson,
            bundleId ?? version.SourceBundleId, version.RulebookVersion, asset.RequiresSecondApproval), actor, ct);
        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, "speaking.variant_created", "asset", created.Asset.Id, null,
                new { sourceAssetId = asset.Id, sourceVersionId = version.Id, clinicalCoreHash = built.ClinicalCoreHash }, "A persona variant of an approved clinical core.", ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return created;
    }

    public async Task<IReadOnlyList<AiccSpVariantRow>> ListVariantsAsync(string versionId, CancellationToken ct)
    {
        var (_, version, _) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        var coreHash = AiccSpClinicalCore.Hash(version.ContentJson);
        var rows = await (from a in db.AiccAssets.AsNoTracking()
                          join v in db.AiccAssetVersions.AsNoTracking() on a.CurrentVersionId equals v.Id
                          where a.Skill == AiccSkills.Speaking && a.AssetType == AiccSp.AssetType && !a.IsArchived
                          orderby v.UpdatedAt descending
                          select new { AssetId = a.Id, a.Title, VersionId = v.Id, v.VersionNumber, v.Status, v.ContentJson }).Take(300).ToListAsync(ct);

        var result = new List<AiccSpVariantRow>();
        foreach (var row in rows)
        {
            if (row.VersionId == version.Id) continue;
            var hash = AiccSpClinicalCore.Hash(row.ContentJson);
            var declared = false;
            try
            {
                var node = JsonNode.Parse(row.ContentJson) as JsonObject;
                declared = node?["variantOf"] is JsonObject of && of["versionId"] is JsonValue sourceValue && sourceValue.TryGetValue<string>(out var sourceId) && sourceId == version.Id;
            }
            catch (System.Text.Json.JsonException)
            {
                declared = false;
            }

            var same = string.Equals(hash, coreHash, StringComparison.Ordinal);
            if (!declared && !same) continue;
            var parsed = AiccSpParser.Parse(row.ContentJson);
            result.Add(new AiccSpVariantRow(row.AssetId, row.VersionId, row.VersionNumber, row.Title, row.Status,
                parsed.Scenario?.Persona.EmotionalStance ?? "", hash, declared, same));
        }

        return result;
    }
}

public interface IAiccSpScenarioService
{
    Task<AiccSpAnalysis> AnalyseAsync(string versionId, CancellationToken ct);
    AiccSpAnalysis AnalyseContent(string? assetProfession, string contentJson);
    Task<IReadOnlyList<AiccJobView>> QueueGenerationAsync(AiccSpGenerateRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccJobDetail> QueueVariantJobAsync(string sourceVersionId, string personaBrief, string? title, string? bundleId, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> AssignVoiceAsync(string versionId, string presetId, AiccActor actor, CancellationToken ct);
    Task<AiccSpReadiness> ReadinessAsync(CancellationToken ct);
}

public sealed class AiccSpScenarioService(
    LearnerDbContext db, IAiccJobService jobs, IAiccAssetService assets, IAiccSpVoiceService voices, IAiccSpendGuard spendGuard) : IAiccSpScenarioService
{
    private static readonly Regex CardTypePattern = new(@"^[a-z0-9_\-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public async Task<AiccSpAnalysis> AnalyseAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Speaking || asset.AssetType != AiccSp.AssetType)
            throw ApiException.Validation("aicc_sp_not_scenario", "That version is not a Speaking scenario.");
        return AnalyseContent(asset.Profession, version.ContentJson);
    }

    public AiccSpAnalysis AnalyseContent(string? assetProfession, string contentJson)
    {
        var hash = AiccSpClinicalCore.Hash(contentJson);
        var parsed = AiccSpParser.Parse(contentJson);
        if (parsed.Scenario is null) return new AiccSpAnalysis(false, parsed.Problem, null, [], 1, hash, null);

        var s = parsed.Scenario;
        var issues = AiccSpChecks.Run(assetProfession, contentJson).Concat(AiccCodeValidators.Code(contentJson))
            .Select(i => new AiccSpIssueView(i.Severity, i.Category, i.Anchor, i.Quote, i.Explanation)).ToList();
        var blocking = issues.Count(i => i.Severity is AiccSeverities.Critical or AiccSeverities.High);

        AiccSpPlatformPreview? platform;
        try
        {
            var mapping = AiccSpPlatformMapper.Map(s, assetProfession);
            platform = new AiccSpPlatformPreview(mapping.Card.ProfessionId, mapping.Card.PrimaryCategory, mapping.HiddenInformation, mapping.PatientBackground, mapping.Warnings);
        }
        catch (ApiException ex)
        {
            platform = new AiccSpPlatformPreview(null, null, "", "", [ex.Message]);
        }

        return new AiccSpAnalysis(true, null, AiccSpCardTemplate.Render(s, hash), issues, blocking, hash, platform);
    }

    public async Task<IReadOnlyList<AiccJobView>> QueueGenerationAsync(AiccSpGenerateRequest r, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating scenarios needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        var count = r.Count ?? 1;
        var max = Tunables.AiccSpBatchMaxScenarios.Value;
        if (count < 1 || count > max) problems.Add(new ApiFieldError("count", "invalid", $"A batch holds 1 to {max} scenarios (Tunables: Scenarios in one generation batch)."));
        if (string.IsNullOrWhiteSpace(r.Profession)) problems.Add(new ApiFieldError("profession", "required", "A profession is required."));
        else
        {
            try
            {
                _ = AiccGrounding.For(AiccSkills.Speaking, r.Profession);
            }
            catch (ApiException ex)
            {
                problems.Add(new ApiFieldError("profession", "unknown", ex.Message));
            }
        }

        var cardType = AiccSpText.Normalize(r.CardType).Replace(' ', '_');
        if (!CardTypePattern.IsMatch(cardType)) problems.Add(new ApiFieldError("cardType", "invalid", "A card type is one short token, for example first_visit or breaking_bad_news."));
        var difficulty = (r.Difficulty ?? "core").Trim().ToLowerInvariant();
        if (difficulty is not ("core" or "extension" or "exam")) problems.Add(new ApiFieldError("difficulty", "invalid", "The difficulty must be core, extension or exam."));
        if (!string.IsNullOrWhiteSpace(r.AssetId) && count > 1) problems.Add(new ApiFieldError("assetId", "invalid", "Adding a version to an existing scenario takes a count of 1."));
        if ((r.Topic?.Length ?? 0) > 256 || (r.Setting?.Length ?? 0) > 256 || (r.Title?.Length ?? 0) > 256 || (r.Persona?.Length ?? 0) > 1000
            || (r.Challenge?.Length ?? 0) > 1000 || (r.ClinicalCore?.Length ?? 0) > 6000)
            problems.Add(new ApiFieldError("parameters", "too_long", "A parameter is too long (topic, setting and title 256 characters; persona and challenge 1000; clinical core 6000)."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_sp_generate_invalid", "The generation request is not valid.", problems);

        var batch = Guid.NewGuid().ToString("N")[..12];
        var views = new List<AiccJobView>();
        for (var index = 1; index <= count; index++)
        {
            var input = JsonSupport.Serialize(new
            {
                profession = r.Profession.Trim(), cardType, topic = r.Topic?.Trim(), setting = r.Setting?.Trim(), difficulty, clinicalCore = r.ClinicalCore?.Trim(),
                objectives = r.Objectives ?? Array.Empty<string>(), persona = r.Persona?.Trim(), challenge = r.Challenge?.Trim(), title = count == 1 ? r.Title?.Trim() : null,
                assetId = string.IsNullOrWhiteSpace(r.AssetId) ? null : r.AssetId.Trim(), requiresSecondApproval = r.RequiresSecondApproval ?? false, batch, index,
            });
            var detail = await jobs.CreateAsync(new AiccCreateJobRequest(
                AiccAgentTypes.SpeakingFactory, "speaking.scenario", $"sp-gen-{batch}-{index}", input, [AiccSp.StepScenario], r.BundleId, r.EstimatedCostUsd, r.SpendCapUsd), actor, ct);
            views.Add(detail.Job);
        }

        return views;
    }

    public async Task<AiccJobDetail> QueueVariantJobAsync(string sourceVersionId, string personaBrief, string? title, string? bundleId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating a variant needs the Content Editor role.");
        var brief = (personaBrief ?? "").Trim();
        if (brief.Length < 5 || brief.Length > 1000) throw ApiException.Validation("aicc_sp_brief_invalid", "Describe the new persona in 5 to 1000 characters.");
        _ = await AiccSpDocs.LoadScenarioAsync(db, sourceVersionId, ct);
        var input = JsonSupport.Serialize(new { sourceVersionId, personaBrief = brief, title = string.IsNullOrWhiteSpace(title) ? null : title.Trim() });
        return await jobs.CreateAsync(new AiccCreateJobRequest(
            AiccAgentTypes.SpeakingFactory, "speaking.variant", $"sp-var-{Guid.NewGuid():N}", input, [AiccSp.StepVariant], bundleId, null, null), actor, ct);
    }

    public async Task<AiccAssetVersionView> AssignVoiceAsync(string versionId, string presetId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Assigning a voice needs the Content Editor role.");
        var (asset, version, _) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        var permission = await voices.CheckPresetPermittedAsync((presetId ?? "").Trim(), ct);
        if (!permission.Exists) throw ApiException.NotFound("aicc_voice_preset_not_found", permission.Reason);
        if (!permission.Permitted) throw ApiException.Conflict("aicc_voice_not_permitted", permission.Reason);

        var root = JsonNode.Parse(version.ContentJson) as JsonObject ?? throw ApiException.Validation("aicc_sp_unreadable", "The scenario is not a JSON object.");
        if (root["voice"] is not JsonObject voice)
        {
            voice = new JsonObject();
            root["voice"] = voice;
        }

        voice["presetId"] = presetId.Trim();
        voice["presetName"] = permission.PresetName ?? "";
        // Versions are immutable: assigning a voice is a new version that goes through validation and review again.
        return await assets.AddVersionAsync(asset.Id, root.ToJsonString(), version.Id, version.SourceBundleId, version.RulebookVersion, actor, ct);
    }

    public async Task<AiccSpReadiness> ReadinessAsync(CancellationToken ct)
    {
        var agent = await db.AiccAgents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == AiccAgentTypes.SpeakingFactory, ct);
        var missing = agent is null ? new List<string>() : JsonSupport.Deserialize(agent.MissingDependenciesJson, new List<string>());
        var turns = Tunables.AiccSpSimMaxTurns.Value;
        return new AiccSpReadiness(
            Tunables.AiccGenerationEnabled.Value, Tunables.AiccReviewEnabled.Value, Tunables.AiccReviewAllowedProviders.Value, Tunables.AiccDailySpendCapUsd.Value,
            await spendGuard.SpentTodayAsync(ct), agent?.Activation ?? AiccActivation.Planned, missing, turns, AiccSpBehaviours.All.Length * (turns * 2 + 1),
            Tunables.AiccSpCardTestMaxTurns.Value, Tunables.AiccSpBatchMaxScenarios.Value, "/admin/settings/tunables");
    }
}
