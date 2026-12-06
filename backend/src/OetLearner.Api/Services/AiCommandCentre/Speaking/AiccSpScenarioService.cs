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

/// <summary>A Speaking generation request. Profession and card type are optional: blank (or <c>auto</c> for the card type) means "use the default" and "work it out from the idea".
/// <c>Idea</c> is the owner's short description of the patient problem and is required by the one-click Generate.
/// <c>ConfirmSpend</c> = the person answered yes to "This will cost about $X. Continue?" (needed only when the estimate is above the admin's confirmation limit).
/// <c>EstimatedCostUsd</c> is kept for old callers; the estimate recorded on a job is the server's own (owner cost brief, 2 Dec 2026).</summary>
public sealed record AiccSpGenerateRequest(
    string? Profession, string? CardType, string? Topic, string? Setting, string? Difficulty, string? ClinicalCore, string[]? Objectives, string? Persona,
    string? Challenge, string? Title, int? Count, decimal? SpendCapUsd, decimal? EstimatedCostUsd, string? BundleId, bool? RequiresSecondApproval, string? AssetId,
    string? Idea = null, string? BatchKey = null, bool? ConfirmSpend = null, bool? Batch = null);

public sealed record AiccSpVariantRow(
    string AssetId, string VersionId, int VersionNumber, string Title, string Status, string EmotionalStance, string ClinicalCoreHash, bool DeclaredVariant, bool SameClinicalCore);

public sealed record AiccSpReadiness(
    bool GenerationEnabled, bool ReviewEnabled, IReadOnlyList<string> AllowedProviders, double DailyCapUsd, decimal SpentTodayUsd,
    string AgentActivation, IReadOnlyList<string> AgentMissingDependencies, int SimulationTurns, int SimulationCallsPerRun, int CardTestMaxTurns,
    int BatchMaxScenarios, string TunablesPage, IReadOnlyList<string> Professions, IReadOnlyList<string> SettingOptions, IReadOnlyList<AiccSpCardTypeOption> CardTypes,
    decimal EstimatedCostPerScenarioUsd = 0m, string? EstimateBasis = null, decimal ConfirmAboveUsd = 0m);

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

    /// <summary>One click: checks the Speaking Factory is set up (refusing with the exact reasons, creating nothing), queues the card job(s) and asks the ai-worker to run them.</summary>
    Task<AiccSpGenerateNowResult> GenerateNowAsync(AiccSpGenerateRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccJobDetail> QueueVariantJobAsync(string sourceVersionId, string personaBrief, string? title, string? bundleId, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> AssignVoiceAsync(string versionId, string presetId, AiccActor actor, CancellationToken ct);
    Task<AiccSpReadiness> ReadinessAsync(CancellationToken ct);
}

public sealed class AiccSpScenarioService(
    LearnerDbContext db, IAiccJobService jobs, IAiccAssetService assets, IAiccSpVoiceService voices, IAiccSpendGuard spendGuard, IAiccSetupService setup) : IAiccSpScenarioService
{
    private static readonly Regex CardTypePattern = new(@"^[a-z0-9_\-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex BatchKeyPattern = new(@"^[A-Za-z0-9_\-]{1,48}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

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
        => (await QueueAsync(r, actor, ct)).Views;

    public async Task<AiccSpGenerateNowResult> GenerateNowAsync(AiccSpGenerateRequest r, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating scenarios needs the Content Editor role.");
        if ((r.Idea ?? string.Empty).Trim().Length < 10)
            throw ApiException.Validation("aicc_idea_required", "Describe the patient problem in a sentence or two (for example: an anxious patient with shortness of breath is reluctant to undergo investigations).");

        // Nothing is created while the factory cannot run: the owner gets the exact reasons at once, not a queued job that can never start.
        await setup.EnsureReadyAsync(AiccSetupFactories.Speaking, ct);

        var queued = await QueueAsync(r, actor, ct);
        var items = new List<AiccJobDetail>();
        foreach (var view in queued.Views)
        {
            // Only a job still waiting is asked to run; a repeated click never starts one twice.
            items.Add(view.Status == AiccJobStatuses.Queued ? await jobs.RequestRunAsync(view.Id, actor, ct) : await jobs.GetAsync(view.Id, ct));
        }

        return new AiccSpGenerateNowResult(queued.Batch, queued.Info, items);
    }

    private sealed record Queued(string Batch, IReadOnlyList<AiccJobView> Views, AiccSpResolvedRequest Info);

    private async Task<Queued> QueueAsync(AiccSpGenerateRequest r, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating scenarios needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        var count = r.Count ?? 1;
        var max = Tunables.AiccSpBatchMaxScenarios.Value;
        if (count < 1 || count > max) problems.Add(new ApiFieldError("count", "invalid", $"A batch holds 1 to {max} scenarios (Tunables: Scenarios in one generation batch)."));

        // Blank means "use the default" (profession) or "work it out from the description" (card type and setting). The choice and its reasons are returned.
        var reasons = new List<string>();
        var idea = (r.Idea ?? string.Empty).Trim();
        var ideaMax = Tunables.AiccSpIdeaMaxChars.Value;
        if (idea.Length > ideaMax) idea = idea[..ideaMax];
        var ideaAndHints = string.Join(' ', new[] { idea, r.Topic, r.ClinicalCore, r.Persona, r.Challenge }.Where(s => !string.IsNullOrWhiteSpace(s)));
        string profession;
        if (string.IsNullOrWhiteSpace(r.Profession) || string.Equals(r.Profession.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            // The profession is worked out from the description when it names one; never a silent default (owner, 6 Dec 2026).
            var found = AiccSpAutoFill.FindProfession(ideaAndHints, Tunables.AiccSpProfessions.Value);
            profession = found.Profession ?? "";
            if (found.Profession is not null) reasons.Add(found.Reason);
            else problems.Add(new ApiFieldError("profession", "required", "Choose a profession. The description does not name one, and no profession is used by default."));
        }
        else
        {
            profession = r.Profession.Trim();
        }

        if (profession.Length > 0)
        {
            try
            {
                _ = AiccGrounding.For(AiccSkills.Speaking, profession);
            }
            catch (ApiException ex)
            {
                problems.Add(new ApiFieldError("profession", "unknown", ex.Message));
            }
        }

        var cardTypeAuto = string.IsNullOrWhiteSpace(r.CardType) || string.Equals(r.CardType.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
        string cardType;
        if (cardTypeAuto)
        {
            var guess = AiccSpAutoFill.SuggestCardType(ideaAndHints);
            cardType = guess.Code;
            reasons.AddRange(guess.Reasons);
        }
        else
        {
            cardType = AiccSpText.Normalize(r.CardType).Replace(' ', '_');
        }

        var settingAuto = string.IsNullOrWhiteSpace(r.Setting);
        var setting = settingAuto ? AiccSpAutoFill.FindSetting(ideaAndHints) : r.Setting!.Trim();
        if (settingAuto) reasons.Add(setting is not null ? $"The setting \"{setting}\" was taken from your description." : "No setting was named, so it will be chosen to fit your description.");
        if (!CardTypePattern.IsMatch(cardType)) problems.Add(new ApiFieldError("cardType", "invalid", "A card type is one short token, for example first_visit or breaking_bad_news."));
        var difficulty = (r.Difficulty ?? "core").Trim().ToLowerInvariant();
        if (difficulty is not ("core" or "extension" or "exam")) problems.Add(new ApiFieldError("difficulty", "invalid", "The difficulty must be core, extension or exam."));
        if (!string.IsNullOrWhiteSpace(r.AssetId) && count > 1) problems.Add(new ApiFieldError("assetId", "invalid", "Adding a version to an existing scenario takes a count of 1."));
        if ((r.Topic?.Length ?? 0) > 256 || (r.Setting?.Length ?? 0) > 256 || (r.Title?.Length ?? 0) > 256 || (r.Persona?.Length ?? 0) > 1000
            || (r.Challenge?.Length ?? 0) > 1000 || (r.ClinicalCore?.Length ?? 0) > 6000)
            problems.Add(new ApiFieldError("parameters", "too_long", "A parameter is too long (topic, setting and title 256 characters; persona and challenge 1000; clinical core 6000)."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_sp_generate_invalid", "The generation request is not valid.", problems);

        // The same batch key always names the same jobs, so a repeated request (a double click, a retry after a timeout) never queues a second paid generation.
        var batch = string.IsNullOrWhiteSpace(r.BatchKey) ? Guid.NewGuid().ToString("N")[..12] : r.BatchKey.Trim();
        if (!BatchKeyPattern.IsMatch(batch)) throw ApiException.Validation("aicc_batch_key_invalid", "The batch key may use letters, digits, - and _ only (at most 48 characters).");

        // Spend controls (owner cost brief, 2 Dec 2026). Nothing has been created yet: the request is refused when the spend already recorded plus this
        // estimate would pass the daily or the monthly dollar limit, and an estimate above the confirmation limit needs the person's explicit yes.
        // A repeated request with a batch key whose jobs already exist only returns those jobs, so it is not asked again.
        var estimate = await EstimatePerScenarioAsync(ct);
        var firstKey = "sp-gen-" + batch + "-1";
        if (!await db.AiccJobs.AsNoTracking().AnyAsync(j => j.IdempotencyKey == firstKey, ct))
        {
            var total = estimate.PerScenarioUsd * count;
            var block = await spendGuard.BudgetBlockAsync(total, ct);
            if (block is not null) throw ApiException.Conflict(block.Code, block.Message);
            AiccSpend.RequireConfirmation(total, r.ConfirmSpend ?? false,
                "generating " + count + " Speaking scenario(s), about $" + AiccSpend.Usd(estimate.PerScenarioUsd) + " each");
        }

        var views = new List<AiccJobView>();
        for (var index = 1; index <= count; index++)
        {
            var input = JsonSupport.Serialize(new
            {
                profession, cardType, idea = idea.Length == 0 ? null : idea, topic = r.Topic?.Trim(), setting, difficulty, clinicalCore = r.ClinicalCore?.Trim(),
                objectives = r.Objectives ?? Array.Empty<string>(), persona = r.Persona?.Trim(), challenge = r.Challenge?.Trim(), title = count == 1 ? r.Title?.Trim() : null,
                assetId = string.IsNullOrWhiteSpace(r.AssetId) ? null : r.AssetId.Trim(), requiresSecondApproval = r.RequiresSecondApproval ?? false, batch, index,
            });
            // Batch (provider batch processing, about half price, up to 24 h) is chosen per request; the job layer decides whether it is available.
            var detail = await jobs.CreateAsync(new AiccCreateJobRequest(
                AiccAgentTypes.SpeakingFactory, GenerationKind, $"sp-gen-{batch}-{index}", input, [AiccSp.StepScenario], r.BundleId, estimate.PerScenarioUsd, r.SpendCapUsd,
                Batch: r.Batch ?? false), actor, ct);
            views.Add(detail.Job);
        }

        var info = new AiccSpResolvedRequest(profession, cardType, AiccSpAutoFill.LabelOf(cardType), cardTypeAuto, setting, settingAuto, reasons);
        return new Queued(batch, views, info);
    }

    private const string GenerationKind = "speaking.scenario";

    /// <summary>Fewer completed jobs than this is not a fair average, so the admin default is used instead.</summary>
    private const int EstimateMinJobs = 3;

    /// <summary>What one generated scenario is expected to cost: the average recorded cost of the most recent completed Speaking generation jobs in the Command
    /// Centre ledger, or the admin default while there are too few. Database reads only. An estimate, never a quote.</summary>
    private async Task<(decimal PerScenarioUsd, string Basis)> EstimatePerScenarioAsync(CancellationToken ct)
    {
        var sample = Tunables.AiccSpendEstimateSample.Value;
        var jobIds = await db.AiccJobs.AsNoTracking()
            .Where(j => j.AgentId == AiccAgentTypes.SpeakingFactory && j.Kind == GenerationKind && j.Status == AiccJobStatuses.Completed)
            .OrderByDescending(j => j.CreatedAt).Take(sample).Select(j => j.Id).ToListAsync(ct);
        if (jobIds.Count >= EstimateMinJobs)
        {
            var rows = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.JobId != null && jobIds.Contains(l.JobId))
                .Select(l => new { l.JobId, l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
            var perJob = rows.GroupBy(l => l.JobId!).Select(g => g.Sum(x => x.ActualChargeUsd ?? x.EstimatedCostUsd)).Where(cost => cost > 0m).ToList();
            if (perJob.Count >= EstimateMinJobs)
                return (decimal.Round(perJob.Average(), 4), "Average of " + perJob.Count + " recent completed Speaking generation jobs in the ledger.");
        }

        return ((decimal)Tunables.AiccSpeakingEstimatedCostPerScenarioUsd.Value,
            "Default from the settings (Tunables: Estimated cost of one generated Speaking scenario): fewer than " + EstimateMinJobs
            + " completed Speaking generation jobs are recorded yet.");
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
        var estimate = await EstimatePerScenarioAsync(ct);
        return new AiccSpReadiness(
            Tunables.AiccGenerationEnabled.Value, Tunables.AiccReviewEnabled.Value, Tunables.AiccReviewAllowedProviders.Value, Tunables.AiccDailySpendCapUsd.Value,
            await spendGuard.SpentTodayAsync(ct), agent?.Activation ?? AiccActivation.Planned, missing, turns, AiccSpBehaviours.All.Length * (turns * 2 + 1),
            Tunables.AiccSpCardTestMaxTurns.Value, Tunables.AiccSpBatchMaxScenarios.Value, "/admin/settings/tunables",
            Tunables.AiccSpProfessions.Value, Tunables.AiccSpSettingOptions.Value, AiccSpAutoFill.CardTypes,
            estimate.PerScenarioUsd, estimate.Basis, (decimal)Tunables.AiccSpendConfirmAboveUsd.Value);
    }
}
