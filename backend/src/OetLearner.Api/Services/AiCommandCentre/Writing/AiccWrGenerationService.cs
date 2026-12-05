using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>A generation request. Profession and letter type are optional: blank or <c>auto</c> means "work it out from the case idea in <c>Brief</c>". Setting is never required.
/// <c>ConfirmSpend</c> = the person answered yes to "This will cost about $X. Continue?" (needed only when the estimate is above the admin's confirmation limit).</summary>
public sealed record AiccWrGenerateRequest(
    string? Profession, string? LetterType, string? Speciality, string? Setting, string? PatientProfile, string? Recipient,
    string? Complexity, string? Difficulty, string? Purpose, string? Topic, int Count, string? BatchKey, decimal? ItemSpendCapUsd,
    string? Mode, string? SourceVersionId, string? Brief = null, bool? ConfirmSpend = null,
    // Run the jobs through the provider's batch service (about half price, results within the batch window). Honoured only while batching is switched on.
    bool? Batch = null);

/// <summary>What the platform decided for the fields the owner left on Auto, and why.</summary>
public sealed record AiccWrResolvedRequest(
    string Profession, bool ProfessionAuto, string LetterType, string LetterTypeLabel, bool LetterTypeAuto, double LetterTypeConfidence, IReadOnlyList<string> Reasons);

/// <summary>The jobs of one click of Generate Case Notes: they are created AND already asked to run (the ai-worker performs them).</summary>
public sealed record AiccWrGenerateNowResult(string BatchKey, AiccWrResolvedRequest Resolved, AiccWrEstimate Estimate, IReadOnlyList<AiccJobDetail> Jobs);

public sealed record AiccWrOption(string Code, string Label);

public sealed record AiccWrEstimate(
    int Count, decimal PerItemUsd, string Basis, int SampleSize, decimal TotalUsd, decimal ItemCapUsd, decimal DailyCapUsd, decimal SpentTodayUsd,
    bool WouldExceedDailyCap, int MinModelCallsPerItem, int MaxModelCallsPerItem, IReadOnlyList<string> Warnings,
    // What Auto would choose for this request (W-01: the suggestions are shown, and can be changed, before any paid call).
    AiccWrResolvedRequest? Resolved = null);

public sealed record AiccWrReadiness(
    bool CanGenerate, IReadOnlyList<string> Blockers, bool GenerationEnabled, bool ReviewEnabled, bool WritingPaidCallsAllowed,
    IReadOnlyList<string> AllowedProviders, decimal DailyCapUsd, decimal SpentTodayUsd, string AgentActivation, IReadOnlyList<string> MissingDependencies,
    int? BundleNumber, string? BundleEnvironment, string? Provider, string? Model, string? ReasoningEffort, bool ImporterAvailable,
    bool BlindRelevanceEnabled, int MaxBatchSize, decimal EstimatedCostPerItemUsd, decimal ItemSpendCapUsd,
    IReadOnlyList<string> Professions, IReadOnlyList<AiccWrOption> LetterTypes, string TunablesPage,
    int LetterMaxPages, int LetterMaxFileMb, IReadOnlyList<string> LetterFormats);

public sealed record AiccWrGenerateResult(string BatchKey, AiccWrEstimate Estimate, IReadOnlyList<AiccJobDetail> Jobs);

/// <summary>Submitting a generation request (spec section 06): one or a controlled batch, each item its own idempotent job with its own asset and
/// cost record, a pre-run estimate from the usage ledger, and a per-item spend cap. Nothing is generated until a person runs the jobs, and the paid
/// calls themselves are refused unless every switch the Command Centre owns is on.</summary>
public interface IAiccWrGenerationService
{
    Task<AiccWrReadiness> ReadinessAsync(CancellationToken ct);
    Task<AiccWrEstimate> EstimateAsync(AiccWrGenerateRequest request, CancellationToken ct);
    Task<AiccWrGenerateResult> GenerateAsync(AiccWrGenerateRequest request, AiccActor actor, CancellationToken ct);

    /// <summary>One click: checks the factory is set up (refusing with the exact reasons, creating nothing), creates the job(s) and asks the ai-worker to run them.</summary>
    Task<AiccWrGenerateNowResult> GenerateNowAsync(AiccWrGenerateRequest request, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrGenerationService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccJobService jobs,
    IAiccRegistryService registry,
    IAiccSpendGuard spend,
    IEnumerable<IAiccDocumentImporter> importers) : IAiccWrGenerationService
{
    /// <summary>The model calls a job of this kind makes before the optional blind-relevance check: a full job three (skeleton, case notes, model answer),
    /// Case Notes Only two, a model answer for a saved case one. A job with fewer stopped early and is not a fair sample for the estimate.</summary>
    private static int CallsOf(string kind) => kind switch
    {
        AiccWrConstants.JobKindModelAnswerOnly => 1,
        AiccWrConstants.JobKindCaseNotesOnly => 2,
        _ => 3,
    };

    private static readonly Regex SafeKey = new(@"^[A-Za-z0-9_\-]{1,48}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static readonly IReadOnlyList<AiccWrOption> LetterTypeOptions =
    [
        new(WritingLetterTypeTaxonomy.RoutineReferral, "Routine referral"),
        new(WritingLetterTypeTaxonomy.UrgentReferral, "Urgent referral"),
        new(WritingLetterTypeTaxonomy.Discharge, "Discharge"),
        new(WritingLetterTypeTaxonomy.Transfer, "Transfer"),
        new(WritingLetterTypeTaxonomy.NonMedical, "Non-medical"),
        new(WritingLetterTypeTaxonomy.OtherLetters, "Other letters"),
    ];

    private async Task<AiccReleaseBundle?> BundleAsync(CancellationToken ct)
        => await registry.ResolveBundleAsync(AiccAgentTypes.WritingGenerator, AiccEnvironments.Staging, ct)
           ?? await registry.ResolveBundleAsync(AiccAgentTypes.WritingGenerator, AiccEnvironments.Draft, ct);

    public async Task<AiccWrReadiness> ReadinessAsync(CancellationToken ct)
    {
        var agent = (await registry.GetAgentAsync(AiccAgentTypes.WritingGenerator, ct)).Agent;
        var bundle = await BundleAsync(ct);
        var cfg = bundle is null ? null : AiccWrStepSupport.ConfigOf(bundle);
        var environment = bundle is null ? null : agent.Pointers.FirstOrDefault(p => p.BundleId == bundle.Id)?.Environment;
        var allowed = Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToList();
        var dailyCap = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        var spent = await spend.SpentTodayAsync(ct);

        var blockers = new List<string>();
        if (!Tunables.AiccGenerationEnabled.Value) blockers.Add("Paid content generation is switched off ('Run paid content generation').");
        if (!Tunables.AiccWritingPaidCallsAllowed.Value) blockers.Add("Paid provider calls for Writing content are off (the $0 Writing rule): your decision to lift.");
        if (allowed.Count == 0) blockers.Add("No provider is allowed yet ('Providers the Command Centre may call').");
        if (agent.Activation != AiccActivation.Active) blockers.Add($"The Writing Factory agent is {agent.Activation.ToUpperInvariant()}: a Super Admin must activate it first.");
        if (bundle is null) blockers.Add("The Writing Factory agent has no bundle yet: create a draft bundle first.");
        else if (cfg is null) blockers.Add($"Bundle {bundle.Number} does not name a provider and a model.");
        else if (allowed.Count > 0 && !allowed.Contains(cfg.Provider.ToLowerInvariant())) blockers.Add($"Bundle {bundle.Number} uses the provider '{cfg.Provider}', which is not in the allowed list.");
        if (dailyCap > 0 && spent >= dailyCap) blockers.Add($"Today's spend ({spent:0.####} USD) has reached the daily limit ({dailyCap:0.####} USD).");

        return new AiccWrReadiness(
            blockers.Count == 0, blockers, Tunables.AiccGenerationEnabled.Value, Tunables.AiccReviewEnabled.Value, Tunables.AiccWritingPaidCallsAllowed.Value,
            allowed, dailyCap, spent, agent.Activation, agent.MissingDependencies, bundle?.Number, environment, cfg?.Provider, cfg?.Model, cfg?.Effort,
            importers.Any(), Tunables.AiccWrBlindRelevanceEnabled.Value, Tunables.AiccWrMaxBatchSize.Value,
            (decimal)Tunables.AiccWrEstimatedCostPerItemUsd.Value, (decimal)Tunables.AiccWrItemSpendCapUsd.Value,
            Tunables.AiccWrProfessions.Value, LetterTypeOptions, "/admin/settings/tunables",
            Tunables.AiccWrLetterMaxPages.Value, Tunables.AiccWrLetterMaxFileMb.Value, AiccWrLetterReader.Formats);
    }

    private string? CanonicalProfession(string? value)
    {
        var canonical = AiccWrContentReader.CanonicalProfession(value);
        if (canonical is null) return null;
        return Tunables.AiccWrProfessions.Value.Any(p => string.Equals(AiccWrContentReader.CanonicalProfession(p), canonical, StringComparison.OrdinalIgnoreCase)) ? canonical : null;
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= AiccWrConstants.MaxFieldChars ? v : v[..AiccWrConstants.MaxFieldChars];
    }

    private sealed record Resolved(
        string Mode, string Profession, string LetterType, int Count, string? AssetId, string? SourceVersionId, AiccWrResolvedRequest Info);

    private async Task<Resolved> ResolveAsync(AiccWrGenerateRequest r, CancellationToken ct)
    {
        var max = Tunables.AiccWrMaxBatchSize.Value;
        if (r.Count < 1 || r.Count > max)
            throw ApiException.Validation("aicc_batch_size_invalid", $"Ask for 1 to {max} items at a time (the limit is a setting on the Tunables page).");

        var mode = AiccWrConstants.JobKindOf(r.Mode);
        if (mode == AiccWrConstants.JobKindModelAnswerOnly)
        {
            if (string.IsNullOrWhiteSpace(r.SourceVersionId))
                throw ApiException.Validation("aicc_source_version_required", "Choose the version whose case notes the model answer should answer.");
            if (r.Count != 1) throw ApiException.Validation("aicc_batch_size_invalid", "A model answer for existing notes is one item.");
            var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == r.SourceVersionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
            var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
            if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
                throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
            var content = AiccWrContentReader.Read(version.ContentJson);
            if (content.Notes.Count == 0) throw ApiException.Conflict("aicc_source_no_notes", "That version has no case notes to answer.");
            var profession = AiccWrContentReader.CanonicalProfession(asset.Profession ?? content.Profession)
                             ?? throw ApiException.Conflict("aicc_profession_unknown", "The asset's profession is not one the rulebooks know.");
            var letterType = WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(content.LetterType)
                ? WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType)
                : throw ApiException.Conflict("aicc_letter_type_invalid", "The asset's letter type is not a catalogue code.");
            return new Resolved(mode, profession, letterType, 1, asset.Id, version.Id,
                new AiccWrResolvedRequest(profession, false, letterType, AiccWrLetterTypeDetector.LabelOf(letterType), false, 1.0,
                    ["The profession and letter type come from the existing case notes."]));
        }

        // Blank or "auto" = work it out from the owner's idea (and any optional hints). The choice and its reasons are returned, so the screen can show them.
        var allowedProfessions = Tunables.AiccWrProfessions.Value;
        var ideaText = string.Join(' ', new[] { r.Brief, r.Topic, r.Purpose, r.Recipient, r.Speciality, r.PatientProfile, r.Setting }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var detection = AiccWrLetterTypeDetector.Detect(ideaText, null, null, allowedProfessions, WritingLetterTypeTaxonomy.RoutineReferral);
        var reasons = new List<string>();

        var professionAuto = AiccWrAssess.IsAuto(r.Profession);
        string canonical;
        if (professionAuto)
        {
            var guess = detection.Profession.Value;
            // W-04 (owner brief 5 Dec 2026): never a silent default. With no signal and more than one profession on the list, the person is asked.
            var pick = guess ?? (allowedProfessions.Count == 1 ? allowedProfessions[0] : null)
                       ?? throw ApiException.Validation("aicc_profession_unclear",
                           "Your idea does not say which profession writes the letter. Name the writer (for example 'a physiotherapist referring ...') or choose the profession: "
                           + string.Join(", ", allowedProfessions) + ".");
            canonical = CanonicalProfession(pick)
                        ?? throw ApiException.Validation("aicc_profession_invalid", $"Choose one of: {string.Join(", ", allowedProfessions)}.");
            reasons.Add(guess is not null
                ? $"Profession suggested from your idea: {canonical} ({detection.Profession.Level} confidence). " + string.Join(' ', detection.Profession.Reasons)
                : $"{canonical} is the only profession on the list.");
        }
        else
        {
            canonical = CanonicalProfession(r.Profession)
                        ?? throw ApiException.Validation("aicc_profession_invalid", $"Choose one of: {string.Join(", ", allowedProfessions)}.");
        }

        var typeAuto = AiccWrAssess.IsAuto(r.LetterType);
        string code;
        var confidence = 1.0;
        if (typeAuto)
        {
            code = detection.LetterType.Code;
            confidence = detection.LetterType.Confidence;
            reasons.AddRange(detection.LetterType.Reasons);
            if (detection.LetterType.Level == "low")
                reasons.Add($"Your idea gave no clear signal, so {detection.LetterType.Label} was used. Choose the letter type yourself if that is not what you want.");
        }
        else if (WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(r.LetterType))
        {
            code = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(r.LetterType);
        }
        else
        {
            throw ApiException.Validation("aicc_letter_type_invalid", "Choose a letter type: LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT, or leave it on Auto.");
        }

        return new Resolved(mode, canonical, code, r.Count, null, null,
            new AiccWrResolvedRequest(canonical, professionAuto, code, AiccWrLetterTypeDetector.LabelOf(code), typeAuto, confidence, reasons));
    }

    public async Task<AiccWrEstimate> EstimateAsync(AiccWrGenerateRequest request, CancellationToken ct)
    {
        var resolved = await ResolveAsync(request, ct);
        return (await EstimateForAsync(resolved.Count, resolved.Mode, request.ItemSpendCapUsd, ct)) with { Resolved = resolved.Info };
    }

    private async Task<AiccWrEstimate> EstimateForAsync(int count, string mode, decimal? itemCap, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-Tunables.AiccWrEstimateHistoryDays.Value);
        // Only jobs of the same kind are averaged (W-01): a Case Notes Only job makes no model-answer call, so a full job's cost would overstate it.
        var rows = await (from l in db.AiccLedgerEntries.AsNoTracking()
                          join j in db.AiccJobs.AsNoTracking() on l.JobId equals j.Id
                          where l.AgentId == AiccAgentTypes.WritingGenerator && l.CreatedAt >= since && j.Kind == mode
                          select new { l.JobId, l.EstimatedCostUsd, l.ActualChargeUsd })
            .Take(20_000).ToListAsync(ct);
        var relevanceCall = Tunables.AiccWrBlindRelevanceEnabled.Value ? 1 : 0;
        var minCalls = CallsOf(mode) + relevanceCall;
        // A job counts toward the average only when it made its calls, so a job that stopped at its first step does not drag it down.
        var perJob = rows.GroupBy(r => r.JobId!).Where(g => g.Count() >= CallsOf(mode)).Select(g => g.Sum(x => x.ActualChargeUsd ?? x.EstimatedCostUsd)).ToList();
        var measured = perJob.Count >= Tunables.AiccWrEstimateMinSample.Value;
        var perItem = measured ? perJob.Average() : (decimal)Tunables.AiccWrEstimatedCostPerItemUsd.Value;
        // The setting is the cost of a full item; with no measured history a shorter job is estimated in proportion to its calls.
        if (!measured && mode != AiccWrConstants.JobKindFull)
            perItem = perItem * minCalls / (CallsOf(AiccWrConstants.JobKindFull) + relevanceCall);

        var cap = itemCap ?? (decimal)Tunables.AiccWrItemSpendCapUsd.Value;
        var dailyCap = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        var spent = await spend.SpentTodayAsync(ct);
        var total = perItem * count;
        var repairs = Tunables.AiccWrMaxRepairCalls.Value;
        var warnings = new List<string>();
        if (!measured) warnings.Add("There is not enough recorded Writing generation history yet, so the estimate is the default in the settings, not a measured average.");
        if (cap > 0 && perItem > cap) warnings.Add($"The estimate per item ({perItem:0.####} USD) is above the item spend cap ({cap:0.####} USD): items will probably stop as blocked.");
        var exceeds = dailyCap > 0 && spent + total > dailyCap;
        if (exceeds) warnings.Add($"Spent today ({spent:0.####} USD) plus this request ({total:0.####} USD) would pass the daily limit ({dailyCap:0.####} USD).");

        return new AiccWrEstimate(
            count, decimal.Round(perItem, 4), measured ? $"Average of {perJob.Count} recent Writing generation jobs in the ledger" : "Default from the Writing Factory settings",
            perJob.Count, decimal.Round(total, 4), cap, dailyCap, spent, exceeds, minCalls, minCalls * (1 + repairs), warnings);
    }

    public async Task<AiccWrGenerateResult> GenerateAsync(AiccWrGenerateRequest request, AiccActor actor, CancellationToken ct)
        => (await CreateJobsAsync(request, actor, ct)).Result;

    public async Task<AiccWrGenerateNowResult> GenerateNowAsync(AiccWrGenerateRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating content needs the Content Editor role.");
        var isModelAnswer = string.Equals(request.Mode, AiccWrConstants.JobKindModelAnswerOnly, StringComparison.Ordinal);
        if (!isModelAnswer && (request.Brief ?? string.Empty).Trim().Length < 10)
            throw ApiException.Validation("aicc_idea_required", "Describe the case or patient problem in a sentence or two (for example: a patient with eczema being referred to a dermatologist).");

        // Nothing is created while the factory cannot run: the owner gets the exact reasons at once, not a queued job that can never start.
        var readiness = await ReadinessAsync(ct);
        if (!readiness.CanGenerate)
            throw ApiException.Conflict("aicc_factory_not_ready",
                "The Writing Factory cannot generate yet. " + string.Join(" ", readiness.Blockers) + " A Super Admin can fix this with Fix setup in the readiness checklist.");

        var (created, resolved) = await CreateJobsAsync(request, actor, ct);
        var running = new List<AiccJobDetail>();
        foreach (var job in created.Jobs)
        {
            // A repeated click with the same batch key returns the jobs that already exist: only a job still waiting is asked to run.
            running.Add(job.Job.Status == AiccJobStatuses.Queued ? await jobs.RequestRunAsync(job.Job.Id, actor, ct) : job);
        }

        return new AiccWrGenerateNowResult(created.BatchKey, resolved.Info, created.Estimate, running);
    }

    private async Task<(AiccWrGenerateResult Result, Resolved Resolved)> CreateJobsAsync(AiccWrGenerateRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Generating content needs the Content Editor role.");
        var resolved = await ResolveAsync(request, ct);
        var batchKey = string.IsNullOrWhiteSpace(request.BatchKey) ? Guid.NewGuid().ToString("N")[..24] : request.BatchKey.Trim();
        if (!SafeKey.IsMatch(batchKey))
            throw ApiException.Validation("aicc_batch_key_invalid", "The batch key may use letters, digits, - and _ only (at most 48 characters).");
        if (request.ItemSpendCapUsd is < 0) throw ApiException.Validation("aicc_cap_invalid", "The spend cap cannot be negative.");

        var estimate = await EstimateForAsync(resolved.Count, resolved.Mode, request.ItemSpendCapUsd, ct);

        // Spend controls (owner cost brief, 2 Dec 2026). Nothing has been created yet: the request is refused when the spend already recorded plus this
        // estimate would pass the daily or the monthly dollar limit, and an estimate above the confirmation limit needs the person's explicit yes.
        // A repeated request with a batch key whose jobs already exist only returns those jobs, so it is not asked again.
        var firstKey = "wr:" + batchKey + ":1";
        if (!await db.AiccJobs.AsNoTracking().AnyAsync(j => j.IdempotencyKey == firstKey, ct))
        {
            var block = await spend.BudgetBlockAsync(estimate.TotalUsd, ct);
            if (block is not null) throw ApiException.Conflict(block.Code, block.Message);
            AiccSpend.RequireConfirmation(estimate.TotalUsd, request.ConfirmSpend ?? false,
                "generating " + resolved.Count + " Writing item(s), about $" + AiccSpend.Usd(estimate.PerItemUsd) + " each");
        }

        var steps = AiccWrConstants.StepsOf(resolved.Mode);
        var results = new List<AiccJobDetail>();
        for (var index = 1; index <= resolved.Count; index++)
        {
            var input = JsonSupport.Serialize(new
            {
                mode = resolved.Mode, profession = resolved.Profession, letterType = resolved.LetterType,
                speciality = Clean(request.Speciality), setting = Clean(request.Setting), patientProfile = Clean(request.PatientProfile),
                recipient = Clean(request.Recipient), complexity = Clean(request.Complexity), difficulty = Clean(request.Difficulty),
                purpose = Clean(request.Purpose), topic = Clean(request.Topic), brief = AiccWrPrompts.ClipBrief(request.Brief), index, count = resolved.Count,
                sourceVersionId = resolved.SourceVersionId, assetId = resolved.AssetId,
            });
            // The same batch key and index always name the same job, so a repeated request never creates a second one.
            var key = $"wr:{batchKey}:{index}";
            results.Add(await jobs.CreateAsync(new AiccCreateJobRequest(
                AiccAgentTypes.WritingGenerator, resolved.Mode, key, input, steps, null, estimate.PerItemUsd, estimate.ItemCapUsd, Batch: request.Batch ?? false), actor, ct));
        }

        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, "writing.generation_requested", "batch", batchKey, null,
                new { resolved.Mode, resolved.Profession, resolved.LetterType, resolved.Count, estimate.PerItemUsd, estimate.TotalUsd, estimate.ItemCapUsd, jobIds = results.Select(j => j.Job.Id).ToArray() }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return (new AiccWrGenerateResult(batchKey, estimate with { Resolved = resolved.Info }, results), resolved);
    }
}
