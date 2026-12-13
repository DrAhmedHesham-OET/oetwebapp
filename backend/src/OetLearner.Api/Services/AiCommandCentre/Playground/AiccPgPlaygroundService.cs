using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

public sealed record AiccPgRunRequest(
    string Skill, string? Profession, string? LetterType, string? CardType, string? AgentId, bool IncludeAgentPrompt,
    string Provider, string Model, string? Effort, string Prompt, string? KnowledgeText, string? Constraints,
    string OutputType, string? OutputLanguage, bool DeclaredAnonymised, bool DeclaredCandidateMaterial, string? CompareId, string? Label);

public sealed record AiccPgRunResult(
    string Mode, string? Label, string Provider, string Model, string? Effort, bool EffortSent, bool ModelProbed, string OutputType, string OutputText,
    bool OutputParsed, string? ParseNote, string LedgerEntryId, string? UsageRecordId, decimal CostUsd, int LatencyMs, long InputUnits, long OutputUnits,
    long CachedUnits, string InputSha256, string InstructionLanguage, bool CandidateDataApproved, string? ApprovalId, string? AgentNote, string RetentionNotice,
    bool AuditRecorded, string Skill);

public sealed record AiccPgCompareReviewRequest(
    string Skill, string? Profession, string? LetterType, string? CardType, string Prompt, string? KnowledgeText, string? Constraints,
    string OutputText, string GeneratorProvider, string GeneratorModel, string? ReviewerProvider, string? ReviewerModel, string? ReviewerEffort,
    bool DeclaredAnonymised, bool DeclaredCandidateMaterial, string? CompareId, string? GeneratorLedgerEntryId);

public sealed record AiccPgReviewResult(
    string ReviewerProvider, string ReviewerModel, string? ReviewerEffort, bool SameProviderAsGenerator, bool Parsed, string? ParseNote,
    IReadOnlyDictionary<string, int> Scores, string Verdict, string Summary, IReadOnlyList<AiccPgReviewIssue> Issues, string LedgerEntryId,
    string? RepairLedgerEntryId, int Calls, decimal CostUsd, int LatencyMs, string? RawReply, string Note, bool AuditRecorded);

public sealed record AiccPgSmartRunResult(AiccPgSmartRoute Route, AiccPgRunResult Run);

public sealed record AiccPgSaveDraftRequest(
    string Skill, string? Profession, string? AssetType, string Title, string OutputText, string OutputType, bool Combined, string[]? SourceLedgerEntryIds, string? Note);

public sealed record AiccPgPrivacyRequest(string? Prompt, string? KnowledgeText, string? Constraints, string? ExtraText, bool DeclaredAnonymised, bool DeclaredCandidateMaterial);

public sealed record AiccPgPrivacyPreview(
    AiccPgPrivacyScan Scan, AiccPgPrivacyDecision Decision, string InputSha256, AiccPgApprovalView? Approval, int TotalChars, int MaxChars, string InstructionLanguage);

public sealed record AiccPgAgentOption(string Id, string DisplayName, string Skill, string Activation);

public sealed record AiccPgSmartProfileView(string Tier, string? Provider, string? Model, string? Effort, bool Configured);

public sealed record AiccPgCatalogue(
    IReadOnlyList<AiccPgCatalogueProvider> Providers, IReadOnlyList<string> AllowedProviderCodes, IReadOnlyList<string> UnregisteredProviderCodes,
    IReadOnlyList<string> Skills, IReadOnlyList<string> PlayableSkills, IReadOnlyList<string> EffortValues, IReadOnlyList<AiccPgAgentOption> Agents,
    bool GenerationEnabled, bool ReviewEnabled, bool WritingPaidCallsAllowed, decimal SpentTodayUsd, decimal DailyCapUsd, int CompareMaxConfigs,
    string? CompareReviewer, bool ReviewerMustBeOtherProvider, IReadOnlyList<AiccPgSmartProfileView> SmartProfiles, int MaxInputChars, string Notice);

/// <summary>
/// The Playground (spec section 04, MODEL-04 to MODEL-07, AT-X1 and AT-X6): Manual mode, Compare mode and Smart mode for trying a task on one or more models.
/// Every paid call goes through <see cref="IAiccModelCaller"/> (generation) or <see cref="AiccPgRatingCaller"/> (the Compare review, which follows the same rules but asks the
/// reviewer for quality ratings), so the switches, the allowed providers, the daily dollar limit and the ledger always apply, and every
/// input passes the privacy gate first. Nothing a run produces is kept as a dataset: only the ledger entry and a fingerprint of the input are recorded.
/// </summary>
public interface IAiccPgPlaygroundService
{
    Task<AiccPgCatalogue> GetCatalogueAsync(CancellationToken ct);
    Task<AiccPgPrivacyPreview> PreviewPrivacyAsync(AiccPgPrivacyRequest request, CancellationToken ct);
    Task<AiccPgRunResult> RunAsync(AiccPgRunRequest request, string mode, AiccActor actor, CancellationToken ct);
    Task<AiccPgReviewResult> ReviewAsync(AiccPgCompareReviewRequest request, AiccActor actor, CancellationToken ct);
    AiccPgSmartRoute RouteSmart(AiccPgRunRequest request);
    Task<AiccPgSmartRunResult> RunSmartAsync(AiccPgRunRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccAssetDetail> SaveDraftAsync(AiccPgSaveDraftRequest request, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgPlaygroundService(
    LearnerDbContext db,
    IAiccModelCaller caller,
    IAiccSpendGuard guard,
    IAiccRegistryService agentRegistry,
    IAiProviderRegistry providerRegistry,
    IAiccAssetService assets,
    IAiccPgDataApprovalService approvals,
    IAiccPgOperationsService ops,
    IAiccTransaction tx,
    IAiccAuditService audit,
    AiccPgRatingCaller ratingCaller,
    ILogger<AiccPgPlaygroundService> logger) : IAiccPgPlaygroundService
{
    private static readonly Regex ModelIdPattern = new(@"^[A-Za-z0-9][A-Za-z0-9._:/\-]{0,127}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    /// <summary>The efforts the platform accepts (the same list as the AI pipelines): shown in the screen's picker. A blank choice sends no effort.</summary>
    private static readonly string[] EffortValues = ["low", "medium", "high", "xhigh", "max"];
    /// <summary>What a request may carry: <c>none</c> is still accepted and means "no effort" (it is never sent to a provider as a value).</summary>
    private static readonly string[] AcceptedEffortValues = ["none", "low", "medium", "high", "xhigh", "max"];
    private static readonly Regex CompareIdPattern = new(@"^[A-Za-z0-9_\-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly string[] OutputTypes = ["text", "json"];

    private const string PlaygroundAgentId = "playground";
    private const int MaxOutputChars = 400_000;

    public const string RetentionNotice =
        "This output is shown here only. The Command Centre keeps the call's ledger entry and a fingerprint of the input, never the text. Nothing from the Playground is kept as a training or test example.";

    // ── catalogue and privacy preview ───────────────────────────────────────

    public async Task<AiccPgCatalogue> GetCatalogueAsync(CancellationToken ct)
    {
        var everything = await ops.ModelCatalogueAsync(ct);
        var allowedCodes = AiccPgProviders.Allowed();
        var usable = everything.Where(p => p.AllowedByCommandCentre).ToList();
        var registered = everything.Select(p => p.Code.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var unregistered = allowedCodes.Where(code => !registered.Contains(code)).OrderBy(code => code, StringComparer.Ordinal).ToList();

        var agentRows = await db.AiccAgents.AsNoTracking().OrderBy(a => a.Skill).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.DisplayName, a.Skill, a.Activation })
            .ToListAsync(ct);
        var agentOptions = agentRows.Select(a => new AiccPgAgentOption(a.Id, a.DisplayName, a.Skill, a.Activation)).ToList();
        var playable = new List<string> { AiccSkills.Writing, AiccSkills.Speaking };
        if (agentRows.Any(a => a.Id == AiccAgentTypes.ListeningFactory && a.Activation == AiccActivation.Active)) playable.Add(AiccSkills.Listening);

        var spent = await guard.SpentTodayAsync(ct);
        var profiles = new List<AiccPgSmartProfileView>
        {
            ProfileView(AiccPgSmartRouter.Simple, Tunables.AiccPgSmartSimpleProfile.Value),
            ProfileView(AiccPgSmartRouter.Standard, Tunables.AiccPgSmartStandardProfile.Value),
            ProfileView(AiccPgSmartRouter.Complex, Tunables.AiccPgSmartComplexProfile.Value),
        };

        return new AiccPgCatalogue(
            usable, allowedCodes.OrderBy(code => code, StringComparer.Ordinal).ToList(), unregistered, AiccSkills.All, playable, EffortValues, agentOptions,
            Tunables.AiccGenerationEnabled.Value, Tunables.AiccReviewEnabled.Value, Tunables.AiccWritingPaidCallsAllowed.Value, spent,
            (decimal)Tunables.AiccDailySpendCapUsd.Value, Tunables.AiccPgCompareMaxConfigs.Value, AiccPgText.Blank(Tunables.AiccPgCompareReviewer.Value),
            Tunables.AiccPgReviewerOtherProvider.Value, profiles, Tunables.AiccPgMaxInputChars.Value,
            "Provider and model choices are limited to the providers allowed on the Tunables page. A model that was never live-probed is accepted but marked 'not live-probed'; " +
            "run the capability probe on the AI providers page to learn what it really supports.");
    }

    public async Task<AiccPgPrivacyPreview> PreviewPrivacyAsync(AiccPgPrivacyRequest request, CancellationToken ct)
    {
        var outcome = await EvaluatePrivacyAsync(
            request.Prompt ?? "", request.KnowledgeText, request.Constraints, request.ExtraText, request.DeclaredAnonymised, request.DeclaredCandidateMaterial, ct);
        var total = (request.Prompt?.Length ?? 0) + (request.KnowledgeText?.Length ?? 0) + (request.Constraints?.Length ?? 0) + (request.ExtraText?.Length ?? 0);
        return new AiccPgPrivacyPreview(
            outcome.Scan, outcome.Decision, outcome.InputHash, outcome.Approval, total, Tunables.AiccPgMaxInputChars.Value, AiccPgText.InstructionLanguage(request.Prompt));
    }

    // ── manual run (also the building block of Compare and Smart) ───────────

    public async Task<AiccPgRunResult> RunAsync(AiccPgRunRequest r, string mode, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Using the Playground needs the Content Editor role.");
        ValidateRun(r);
        await EnsureSkillPlayableAsync(r.Skill, ct);
        var compareId = AiccPgText.Blank(r.CompareId);
        if (mode == "compare") await EnsureCompareWithinLimitAsync(compareId, ct);

        var provider = r.Provider.Trim().ToLowerInvariant();
        var model = r.Model.Trim();
        EnsureProviderAllowed(provider);
        var capability = await providerRegistry.FindCapabilityAsync(provider, model, ct);
        var (effort, sentEffort) = ResolveEffort(r.Effort, provider, capability, model);
        var outputLanguage = r.OutputLanguage ?? "en-GB";

        var outcome = await EvaluatePrivacyAsync(r.Prompt, r.KnowledgeText, r.Constraints, null, r.DeclaredAnonymised, r.DeclaredCandidateMaterial, ct);
        if (!outcome.Decision.Allowed) throw ApiException.Conflict(outcome.Decision.Code ?? "aicc_pg_privacy_blocked", outcome.Decision.Message);

        var agent = await ResolveAgentAsync(r.AgentId, r.Skill, r.IncludeAgentPrompt, ct);
        var userInput = AiccPgPrompts.BuildGenerationInput(r.Prompt, r.KnowledgeText, r.Constraints, r.OutputType, outputLanguage, agent.PromptText, agent.BundleNumber);

        // The ledger records exactly what was sent: an effort goes only to an Anthropic-family provider, so any other provider is called (and ledgered) with none.
        var call = await CallProviderAsync(new AiccModelCallRequest(
            Purpose: AiccPurposes.Generation, AgentId: agent.AgentId, Skill: r.Skill, Profession: AiccPgText.Blank(r.Profession),
            LetterType: AiccPgText.Blank(r.LetterType), CardType: AiccPgText.Blank(r.CardType), Role: "playground", Provider: provider, Model: model,
            Effort: sentEffort, UserInput: userInput, ActorId: actor.Id, ResourceKey: $"playground:{outcome.InputHash[..16]}"), caller, ct);

        var entry = await db.AiccLedgerEntries.AsNoTracking().FirstOrDefaultAsync(l => l.Id == call.LedgerEntryId, ct);
        var parsed = AiccPgOutputParser.Parse(call.Completion);
        var modelProbed = capability is not null && (capability.ProbeStatus is "ok" or "partial");

        var audited = await TryAuditAsync(actor, "playground.run", call.LedgerEntryId, new
        {
            mode, r.Skill, provider = call.Provider, model = call.Model, effort = sentEffort, inputSha256 = outcome.InputHash, ledgerEntryId = call.LedgerEntryId,
            costUsd = call.CostUsd, compareId,
            privacy = new
            {
                candidateData = outcome.Decision.CandidateData, declaredAnonymised = r.DeclaredAnonymised,
                hitKinds = outcome.Scan.Hits.Select(h => h.Kind).ToList(), approvalId = outcome.Approval?.Id,
            },
        }, ct);

        return new AiccPgRunResult(
            mode, AiccPgText.Blank(r.Label), call.Provider, call.Model, effort, sentEffort is not null, modelProbed, r.OutputType,
            parsed.Text, parsed.Parsed, parsed.Note, call.LedgerEntryId, call.UsageRecordId, call.CostUsd, call.LatencyMs, entry?.InputUnits ?? 0, entry?.OutputUnits ?? 0,
            entry?.CachedUnits ?? 0, outcome.InputHash, AiccPgText.InstructionLanguage(r.Prompt), outcome.Approval is not null, outcome.Approval?.Id, agent.Note, RetentionNotice,
            audited, r.Skill);
    }

    // ── compare: one independent review of one output ───────────────────────

    public async Task<AiccPgReviewResult> ReviewAsync(AiccPgCompareReviewRequest r, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Using the Playground needs the Content Editor role.");

        var problems = new List<ApiFieldError>();
        if (!AiccSkills.All.Contains(r.Skill ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Choose writing, speaking, reading or listening."));
        if (string.IsNullOrWhiteSpace(r.Prompt)) problems.Add(new ApiFieldError("prompt", "required", "The task is required."));
        if (string.IsNullOrWhiteSpace(r.OutputText)) problems.Add(new ApiFieldError("outputText", "required", "There is no output to review."));
        else if (r.OutputText.Length > MaxOutputChars) problems.Add(new ApiFieldError("outputText", "too_long", "The output is too long to review."));
        if (string.IsNullOrWhiteSpace(r.GeneratorProvider) || string.IsNullOrWhiteSpace(r.GeneratorModel))
            problems.Add(new ApiFieldError("generatorModel", "required", "Say which provider and model wrote the output so independence can be checked."));
        var inputChars = (r.Prompt?.Length ?? 0) + (r.KnowledgeText?.Length ?? 0) + (r.Constraints?.Length ?? 0);
        if (inputChars > Tunables.AiccPgMaxInputChars.Value) problems.Add(new ApiFieldError("prompt", "too_long", $"The task, constraints and source material may total at most {Tunables.AiccPgMaxInputChars.Value:N0} characters."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_pg_invalid", "The review request is not valid.", problems);
        await EnsureSkillPlayableAsync(r.Skill, ct);

        var reviewer = ReviewerFrom(r)
                       ?? throw ApiException.Conflict("aicc_pg_reviewer_not_set",
                           "Choose a reviewer model for the comparison (or set a default on the Tunables page: Default reviewer for Compare mode). The reviewer must be separate from the model that wrote the output.");
        var generatorProvider = r.GeneratorProvider.Trim().ToLowerInvariant();
        var generatorModel = r.GeneratorModel.Trim();
        if (!ModelIdPattern.IsMatch(reviewer.Model))
            throw ApiException.Validation("aicc_pg_invalid", "The reviewer model id is not valid.", [new ApiFieldError("reviewerModel", "invalid", "Enter a model id (letters, digits, dot, dash, colon, slash).")]);
        if (reviewer.Provider == generatorProvider && string.Equals(reviewer.Model, generatorModel, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("aicc_pg_reviewer_not_independent", "A model cannot review its own output. Choose a different reviewer model.");
        var sameProvider = reviewer.Provider == generatorProvider;
        if (sameProvider && Tunables.AiccPgReviewerOtherProvider.Value)
            throw ApiException.Conflict("aicc_pg_reviewer_same_provider", "The reviewer must be from a different provider than the model that wrote the output (Tunables: Compare reviewer must be from another provider).");
        EnsureProviderAllowed(reviewer.Provider);

        var capability = await providerRegistry.FindCapabilityAsync(reviewer.Provider, reviewer.Model, ct);
        var (_, effort) = ResolveEffort(reviewer.Effort, reviewer.Provider, capability, reviewer.Model);

        // The approval of candidate data is bound to the task, constraints and source material only. A model output reviewed under it may repeat data from them, but must not
        // bring in personal or candidate data of its own: that would ride along under an approval that never covered it.
        if (AiccPgPrivacyGate.HasUnseenData(r.OutputText, string.Join("\n", r.Prompt, r.KnowledgeText ?? "", r.Constraints ?? "")))
            throw ApiException.Conflict("aicc_pg_output_new_personal_data",
                "The output to review contains personal or candidate data (an email address, phone number, ID-like number or candidate identifier) that is not in the task, constraints or source material the privacy gate checked. " +
                "Remove it from the output, or put it in the input and run the privacy check again. Nothing was sent to a provider.");

        var outcome = await EvaluatePrivacyAsync(r.Prompt, r.KnowledgeText, r.Constraints, r.OutputText, r.DeclaredAnonymised, r.DeclaredCandidateMaterial, ct);
        if (!outcome.Decision.Allowed) throw ApiException.Conflict(outcome.Decision.Code ?? "aicc_pg_privacy_blocked", outcome.Decision.Message);

        var reviewInput = AiccPgReviewer.BuildPrompt(r.Prompt, r.Constraints, r.KnowledgeText, r.OutputText);
        var resourceKey = $"playground:{outcome.InputHash[..16]}";
        var first = await CallProviderAsync(new AiccModelCallRequest(
            Purpose: AiccPurposes.Review, AgentId: PlaygroundAgentId, Skill: r.Skill, Profession: AiccPgText.Blank(r.Profession), LetterType: AiccPgText.Blank(r.LetterType),
            CardType: AiccPgText.Blank(r.CardType), Role: "playground_compare", Provider: reviewer.Provider, Model: reviewer.Model, Effort: effort,
            UserInput: reviewInput, ActorId: actor.Id, ResourceKey: resourceKey), ratingCaller, ct);

        var parsed = AiccPgReviewer.Parse(first.Completion, r.OutputText);
        var cost = first.CostUsd;
        var latency = first.LatencyMs;
        var calls = 1;
        string? repairLedgerId = null;
        string? rawReply = parsed.Ok ? null : AiccPgText.Clip(first.Completion, 4000);
        var note = parsed.Ok ? "The reviewer answered in the required format." : "The reviewer's first reply was not in the required format.";

        if (!parsed.Ok)
        {
            // MODEL-03: one bounded repair attempt, then a failed review is reported as failed. Prose is never treated as a result.
            try
            {
                var repairInput = reviewInput + "\n\nYOUR PREVIOUS REPLY:\n" + AiccPgText.Clip(first.Completion, 4000) + "\n\n" + AiccPgReviewer.RepairInstruction;
                var second = await CallProviderAsync(new AiccModelCallRequest(
                    Purpose: AiccPurposes.Review, AgentId: PlaygroundAgentId, Skill: r.Skill, Profession: AiccPgText.Blank(r.Profession), LetterType: AiccPgText.Blank(r.LetterType),
                    CardType: AiccPgText.Blank(r.CardType), Role: "playground_compare", Provider: reviewer.Provider, Model: reviewer.Model, Effort: effort,
                    UserInput: repairInput, ActorId: actor.Id, ResourceKey: resourceKey, CallNumber: 2), ratingCaller, ct);
                calls = 2;
                repairLedgerId = second.LedgerEntryId;
                cost += second.CostUsd;
                latency += second.LatencyMs;
                parsed = AiccPgReviewer.Parse(second.Completion, r.OutputText);
                rawReply = parsed.Ok ? null : AiccPgText.Clip(second.Completion, 4000);
                note = parsed.Ok ? "The reviewer's first reply was not in the required format; one repair call produced a readable review." : "The reviewer could not produce a readable review even after one repair call. No score is shown.";
            }
            catch (ApiException ex)
            {
                note = $"The reviewer's first reply was not readable and the repair call was refused ({ex.ErrorCode}).";
            }
        }

        var audited = await TryAuditAsync(actor, "playground.compare_review", first.LedgerEntryId, new
        {
            compareId = AiccPgText.Blank(r.CompareId), generatorLedgerEntryId = AiccPgText.Blank(r.GeneratorLedgerEntryId),
            generator = new { provider = generatorProvider, model = generatorModel }, reviewer = new { provider = first.Provider, model = first.Model, effort },
            inputSha256 = outcome.InputHash, ledgerEntryId = first.LedgerEntryId, repairLedgerEntryId = repairLedgerId, parsed = parsed.Ok, verdict = parsed.Verdict, costUsd = cost,
            privacy = new { candidateData = outcome.Decision.CandidateData, declaredAnonymised = r.DeclaredAnonymised, approvalId = outcome.Approval?.Id },
        }, ct);

        return new AiccPgReviewResult(
            first.Provider, first.Model, effort, sameProvider, parsed.Ok, parsed.Ok ? null : parsed.Error, parsed.Scores, parsed.Verdict, parsed.Summary, parsed.Issues,
            first.LedgerEntryId, repairLedgerId, calls, cost, latency, rawReply,
            note + (sameProvider ? " The reviewer belongs to the same provider as the model that wrote the output, so this review is not provider-diverse." : ""), audited);
    }

    // ── smart mode ──────────────────────────────────────────────────────────

    public AiccPgSmartRoute RouteSmart(AiccPgRunRequest r)
    {
        var (complexity, score, reasons) = AiccPgSmartRouter.Classify(
            r.Prompt ?? "", r.KnowledgeText, r.Constraints, r.OutputType ?? "text", Tunables.AiccPgSmartComplexKeywords.Value,
            Tunables.AiccPgSmartStandardMinChars.Value, Tunables.AiccPgSmartComplexMinChars.Value, Tunables.AiccPgSmartConstraintLines.Value);
        var (provider, model, effort, used) = AiccPgSmartRouter.Resolve(
            complexity, Tunables.AiccPgSmartSimpleProfile.Value, Tunables.AiccPgSmartStandardProfile.Value, Tunables.AiccPgSmartComplexProfile.Value);

        var notes = new List<string>(reasons);
        if (used == "none")
            notes.Add("No Smart-mode profile is configured. Set at least one profile on the Tunables page (area: AI Command Centre: Playground and operations).");
        else if (used != complexity)
            notes.Add($"The {complexity} profile is not configured, so the {used} profile is used.");
        return new AiccPgSmartRoute(complexity, score, notes, provider, model, effort, used, AiccPgSmartRouter.Basis, AiccPgSmartRouter.BasisNotice);
    }

    public async Task<AiccPgSmartRunResult> RunSmartAsync(AiccPgRunRequest request, AiccActor actor, CancellationToken ct)
    {
        var route = RouteSmart(request);
        if (!route.HasRoute)
            throw ApiException.Conflict("aicc_pg_smart_not_configured",
                "Smart mode has no profile to route to. Set the provider, model and effort for at least one profile on the Tunables page (area: AI Command Centre: Playground and operations).");
        var run = await RunAsync(request with { Provider = route.Provider!, Model = route.Model!, Effort = route.Effort }, "smart", actor, ct);
        return new AiccPgSmartRunResult(route, run);
    }

    // ── save a chosen (or combined) output as a draft asset ─────────────────

    public async Task<AiccAssetDetail> SaveDraftAsync(AiccPgSaveDraftRequest r, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Saving a draft asset needs the Content Editor role.");

        var problems = new List<ApiFieldError>();
        if (!AiccSkills.All.Contains(r.Skill ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Choose writing, speaking, reading or listening."));
        var title = (r.Title ?? "").Trim();
        if (title.Length is 0 or > 256) problems.Add(new ApiFieldError("title", "invalid", "A title of 1 to 256 characters is required."));
        var text = (r.OutputText ?? "").Trim();
        if (text.Length == 0) problems.Add(new ApiFieldError("outputText", "required", "There is no text to save."));
        else if (text.Length > MaxOutputChars) problems.Add(new ApiFieldError("outputText", "too_long", "The text is too long to save as one asset."));
        if (!OutputTypes.Contains(r.OutputType ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("outputType", "invalid", "Choose text or json."));
        var assetType = AiccPgText.Blank(r.AssetType) ?? "playground_draft";
        if (assetType.Length > 48) problems.Add(new ApiFieldError("assetType", "too_long", "At most 48 characters."));
        var note = AiccPgText.Blank(r.Note);
        if ((note?.Length ?? 0) > 1000) problems.Add(new ApiFieldError("note", "too_long", "At most 1000 characters."));
        var ledgerIds = (r.SourceLedgerEntryIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (ledgerIds.Count > 10) problems.Add(new ApiFieldError("sourceLedgerEntryIds", "too_many", "At most 10 source calls can be listed."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_pg_invalid", "The draft is not valid.", problems);
        await EnsureSkillPlayableAsync(r.Skill!, ct);

        // Nothing that looks like personal or candidate data is ever saved into the library from the Playground.
        var scan = AiccPgPrivacyGate.ScanAll([title, text, note]);
        if (scan.Incomplete || scan.Hits.Count > 0)
            throw ApiException.Conflict("aicc_pg_save_personal_data",
                "The text looks as if it contains personal or candidate data, so it cannot be saved to the library. Remove it, or save a version without it.");

        if (ledgerIds.Count > 0)
        {
            var known = await db.AiccLedgerEntries.AsNoTracking().CountAsync(l => ledgerIds.Contains(l.Id), ct);
            if (known != ledgerIds.Count)
                throw ApiException.Validation("aicc_pg_source_unknown", "One of the listed source calls is not in the usage ledger.");
        }

        var content = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["text"] = text,
            ["provenance"] = new
            {
                source = "playground", combined = r.Combined, sourceLedgerEntryIds = ledgerIds, note, savedBy = actor.Name, savedAt = DateTimeOffset.UtcNow,
                status = "unreviewed",
            },
        };
        if (r.OutputType == "json" && AiccJson.IsValid(text, allowArray: true))
        {
            using var parsed = JsonDocument.Parse(text);
            content["json"] = parsed.RootElement.Clone();
        }

        return await assets.CreateAssetAsync(new AiccCreateAssetRequest(
            r.Skill!, AiccPgText.Blank(r.Profession), assetType, null, null, title, JsonSupport.Serialize(content), null, null, false), actor, ct);
    }

    // ── internals ───────────────────────────────────────────────────────────

    private sealed record PrivacyOutcome(AiccPgPrivacyScan Scan, AiccPgPrivacyDecision Decision, string InputHash, AiccPgApprovalView? Approval);

    private async Task<PrivacyOutcome> EvaluatePrivacyAsync(
        string prompt, string? knowledge, string? constraints, string? extra, bool declaredAnonymised, bool declaredCandidateMaterial, CancellationToken ct)
    {
        var scan = AiccPgPrivacyGate.ScanAll([prompt, knowledge, constraints, extra]);
        var hash = AiccPgText.InputHash(prompt, knowledge, constraints);
        var candidate = scan.NeedsApproval || declaredCandidateMaterial;
        var approval = candidate ? await approvals.FindApprovedAsync(hash, ct) : null;
        var decision = AiccPgPrivacyGate.Decide(scan, declaredAnonymised, declaredCandidateMaterial, approval is not null);
        return new PrivacyOutcome(scan, decision, hash, approval);
    }

    private static AiccPgSmartProfileView ProfileView(string tier, string value)
    {
        var parsed = AiccPgSmartRouter.ParseProfile(value);
        return new AiccPgSmartProfileView(tier, parsed?.Provider, parsed?.Model, parsed?.Effort, parsed is not null);
    }

    private static void ValidateRun(AiccPgRunRequest r)
    {
        var problems = new List<ApiFieldError>();
        if (!AiccSkills.All.Contains(r.Skill ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Choose writing, speaking, reading or listening."));
        if (string.IsNullOrWhiteSpace(r.Prompt)) problems.Add(new ApiFieldError("prompt", "required", "Write the task you want the model to do."));
        if (string.IsNullOrWhiteSpace(r.Provider)) problems.Add(new ApiFieldError("provider", "required", "Choose a provider."));
        if (!ModelIdPattern.IsMatch((r.Model ?? "").Trim())) problems.Add(new ApiFieldError("model", "invalid", "Enter a model id (letters, digits, dot, dash, colon, slash)."));
        if (!OutputTypes.Contains(r.OutputType ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("outputType", "invalid", "Choose text or json."));
        if (r.OutputLanguage is not (null or "en-GB" or "ar")) problems.Add(new ApiFieldError("outputLanguage", "invalid", "Choose en-GB (British English) or ar (Arabic)."));
        if (!string.IsNullOrWhiteSpace(r.Effort) && !AcceptedEffortValues.Contains(r.Effort.Trim().ToLowerInvariant(), StringComparer.Ordinal))
            problems.Add(new ApiFieldError("effort", "invalid", "Choose low, medium, high, xhigh or max, or leave it blank to send no effort."));
        var total = (r.Prompt?.Length ?? 0) + (r.KnowledgeText?.Length ?? 0) + (r.Constraints?.Length ?? 0);
        if (total > Tunables.AiccPgMaxInputChars.Value)
            problems.Add(new ApiFieldError("prompt", "too_long", $"The task, constraints and source material may total at most {Tunables.AiccPgMaxInputChars.Value:N0} characters (Tunables: Largest Playground input)."));
        if ((r.Label?.Length ?? 0) > 80) problems.Add(new ApiFieldError("label", "too_long", "At most 80 characters."));
        if (!string.IsNullOrWhiteSpace(r.CompareId) && !CompareIdPattern.IsMatch(r.CompareId.Trim()))
            problems.Add(new ApiFieldError("compareId", "invalid", "Up to 64 letters, digits, dash or underscore."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_pg_invalid", "The Playground request is not valid.", problems);
    }

    private static void EnsureProviderAllowed(string provider)
    {
        if (!AiccPgProviders.Allowed().Contains(provider))
            throw ApiException.Conflict("aicc_provider_not_allowed", $"The provider '{provider}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
    }

    /// <summary>The Playground never generates Reading (Part A has its own factory tab). Listening generation is NOT BUILT: its factory is PLANNED until the owner supplies and approves
    /// the rulebook, so the Playground refuses it until the factory agent is activated (which itself needs the owner's dependencies to be cleared).</summary>
    private async Task EnsureSkillPlayableAsync(string skill, CancellationToken ct)
    {
        // An active Reading factory means Part A on its own tab (from its own source pack), never free generation here.
        if (skill == AiccSkills.Reading)
            throw ApiException.Conflict("aicc_pg_skill_planned", "The Playground does not generate Reading. Part A drafts are made on the Reading Factory tab.");
        var factory = skill == AiccSkills.Listening ? AiccAgentTypes.ListeningFactory : null;
        if (factory is null) return;
        var activation = await db.AiccAgents.AsNoTracking().Where(a => a.Id == factory).Select(a => a.Activation).FirstOrDefaultAsync(ct);
        if (activation != AiccActivation.Active)
            throw ApiException.Conflict("aicc_pg_skill_planned",
                "Listening generation is not built: its factory stays PLANNED until you supply and approve its rulebook and source package. The Playground does not generate it.");
    }

    /// <summary>Normalises the requested effort. Returns the effort as requested (null for blank or "none", for display) and the effort that is actually sent: only an
    /// Anthropic-family provider receives one (the model caller turns any effort into extended thinking), so every other provider is called with none. A value the live probe
    /// says the model does not accept is refused, but only when it would really be sent.</summary>
    private static (string? Requested, string? Sent) ResolveEffort(string? requested, string provider, AiProviderModelCapability? capability, string model)
    {
        if (string.IsNullOrWhiteSpace(requested)) return (null, null);
        var effort = requested.Trim().ToLowerInvariant();
        if (effort == "none") return (null, null);
        if (!EffortValues.Contains(effort, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_pg_effort_invalid", "Choose low, medium, high, xhigh or max, or leave it blank to send no effort.");
        if (!IsAnthropicFamily(provider)) return (effort, null);
        if (capability is not null && (capability.ProbeStatus is "ok" or "partial"))
        {
            var accepted = capability.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (accepted.Length > 0 && !accepted.Contains(effort, StringComparer.OrdinalIgnoreCase))
                throw ApiException.Validation("aicc_pg_effort_unsupported", $"The live probe recorded that {model} accepts these effort values: {string.Join(", ", accepted)}.");
        }

        return (effort, effort);
    }

    /// <summary>Mirrors the rule in <see cref="AiccModelCaller"/>: a reasoning effort is sent only to Anthropic-family providers.</summary>
    private static bool IsAnthropicFamily(string provider)
        => provider.Contains("anthropic", StringComparison.OrdinalIgnoreCase) || provider.Contains("claude", StringComparison.OrdinalIgnoreCase);

    /// <summary>A comparison is limited to the configured number of models. The screen stops at the limit, and so does the server: every Compare generation writes a
    /// <c>playground.run</c> audit entry carrying the comparison id, and a new generation is refused once that many exist. (The audit entry is best-effort, so the count can be low
    /// if one failed to write, and a caller can still start a new comparison id: the daily dollar limit is the real money limit.)</summary>
    private async Task EnsureCompareWithinLimitAsync(string? compareId, CancellationToken ct)
    {
        if (compareId is null)
            throw ApiException.Validation("aicc_pg_invalid", "A comparison run needs its comparison id.", [new ApiFieldError("compareId", "required", "A comparison id is required for Compare mode.")]);
        var max = Tunables.AiccPgCompareMaxConfigs.Value;
        var used = await db.AiccAuditEntries.AsNoTracking()
            .CountAsync(e => e.Action == "playground.run" && e.AfterJson != null && e.AfterJson.Contains(compareId), ct);
        if (used >= max)
            throw ApiException.Conflict("aicc_pg_compare_limit",
                $"One comparison may include at most {max} models (Tunables: Models in one comparison). {used} have already run in this comparison. Start a new comparison.");
    }

    private static (string Provider, string Model, string? Effort)? ReviewerFrom(AiccPgCompareReviewRequest r)
    {
        if (!string.IsNullOrWhiteSpace(r.ReviewerProvider) && !string.IsNullOrWhiteSpace(r.ReviewerModel))
            return (r.ReviewerProvider.Trim().ToLowerInvariant(), r.ReviewerModel.Trim(), AiccPgText.Blank(r.ReviewerEffort)?.ToLowerInvariant());
        return AiccPgSmartRouter.ParseProfile(Tunables.AiccPgCompareReviewer.Value);
    }

    private async Task<(string AgentId, string? PromptText, int? BundleNumber, string? Note)> ResolveAgentAsync(string? agentId, string skill, bool includePrompt, CancellationToken ct)
    {
        var id = AiccPgText.Blank(agentId);
        if (id is null) return (PlaygroundAgentId, null, null, null);
        var agent = await db.AiccAgents.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.Skill, a.Activation }).FirstOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");
        // A planned or disabled agent can never generate, and an agent of another skill would pair its instructions with the wrong rulebook.
        if (agent.Activation != AiccActivation.Active)
            throw ApiException.Conflict("aicc_pg_agent_not_active", $"That agent is {agent.Activation}, not active, so the Playground will not use it.");
        if (!string.Equals(agent.Skill, skill, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_pg_agent_skill_mismatch", $"That agent belongs to {agent.Skill}, but the run is for {skill}. Choose an agent of the same skill, or no agent.");
        if (!includePrompt) return (id, null, null, null);

        var bundle = await agentRegistry.ResolveBundleAsync(id, AiccEnvironments.Draft, ct);
        if (bundle is null) return (id, null, null, "The agent has no draft bundle, so no agent instructions were added.");
        return (id, AiccPgText.Clip(bundle.PromptText, 20_000), bundle.Number, $"The prompt of draft bundle {bundle.Number} of this agent was added to the instructions.");
    }

    private async Task<AiccModelCallResult> CallProviderAsync(AiccModelCallRequest request, IAiccModelCaller via, CancellationToken ct)
    {
        try
        {
            return await via.CallAsync(request, ct);
        }
        catch (ApiException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw ApiException.ServiceUnavailable("aicc_pg_timeout",
                $"The {request.Provider} call did not answer in time (Tunables: Time one reviewer call may take). The failed call is in the usage ledger.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A provider's error text can echo parts of a request or a key, so it goes to the server log only: the screen gets the kind of failure, never the message.
            logger.LogWarning(ex, "The AI Command Centre Playground call on {Provider} failed with {ExceptionType}.", request.Provider, ex.GetType().Name);
            throw ApiException.ServiceUnavailable("aicc_pg_call_failed",
                $"The {request.Provider} call failed ({ex.GetType().Name}). The failed call is in the usage ledger and the details are in the server log; check the provider on the Operations tab.");
        }
    }

    /// <summary>Records one audit entry for a paid call and says whether it was written. The call itself is already in the usage ledger, so a failure to audit is logged and shown
    /// on the result (<c>AuditRecorded</c> false) rather than hiding a result the administrator paid for.</summary>
    private async Task<bool> TryAuditAsync(AiccActor actor, string action, string entityId, object after, CancellationToken ct)
    {
        try
        {
            await tx.RunAsync(async () =>
            {
                await audit.AppendAsync(actor, action, "playground_run", entityId, null, after, null, ct);
                await db.SaveChangesAsync(ct);
            }, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The AI Command Centre Playground audit entry {Action} could not be written; the call itself is in the usage ledger.", action);
            return false;
        }
    }
}
