using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre;

public static class AiccSetupFactories
{
    public const string Writing = "writing";
    public const string Speaking = "speaking";
    public const string Assess = "assess";

    public static string? Normalise(string? value)
        => (value ?? string.Empty).Trim().ToLowerInvariant() switch { Writing => Writing, Speaking => Speaking, Assess => Assess, _ => null };
}

/// <summary>What can be done about a blocked item: <c>auto</c> = the Fix setup button applies it (Super Admin), <c>link</c> = open the page, <c>owner</c> = a decision or
/// a secret only the owner can supply.</summary>
public sealed record AiccSetupFix(string Kind, string Label, string? Href, bool SuperAdminOnly)
{
    public static AiccSetupFix Auto(string label) => new("auto", label, null, true);
    public static AiccSetupFix Link(string label, string href) => new("link", label, href, false);
    public static AiccSetupFix Owner(string label) => new("owner", label, null, false);
}

public sealed record AiccSetupItem(string Id, string Title, string Status, string Reason, bool Required, AiccSetupFix? Fix);

/// <summary>What Fix setup will use, shown BEFORE anything is changed.</summary>
public sealed record AiccSetupPlan(string? Provider, string? Model, string? Effort, IReadOnlyList<string> AllowedProviders, IReadOnlyList<string> ReviewerProviders, double DailyCapUsd);

public sealed record AiccSetupReport(string Factory, bool Ready, string Summary, IReadOnlyList<AiccSetupItem> Items, int AutoFixable, AiccSetupPlan Plan, decimal SpentTodayUsd);

public sealed record AiccSetupApplied(string Id, string Title, string Detail);

public sealed record AiccSetupSkipped(string Id, string Reason);

public sealed record AiccSetupApplyRequest(string Factory, string[]? Items, string Reason);

public sealed record AiccSetupApplyResult(IReadOnlyList<AiccSetupApplied> Applied, IReadOnlyList<AiccSetupSkipped> Skipped, AiccSetupReport Report);

/// <summary>
/// The single Readiness / Fix setup checklist (owner brief 17 Nov 2026, section 04 A). One list per factory with the EXACT reason every blocked item is blocked, so a
/// "PLANNED" badge or a greyed-out button always has an explanation. A Super Admin can apply the safe fixes in one click: switch on the Command Centre's own
/// controls, allow the providers that already hold a key, set a protective daily limit, create the factory bundle (model, prompt, reviewer policy and rulebook
/// reference) and activate the agent. A fix never calls a paid provider, never touches candidate marking or the live runtimes, and is audited with a reason.
/// </summary>
public interface IAiccSetupService
{
    Task<AiccSetupReport> ReportAsync(string factory, CancellationToken ct);
    Task<AiccSetupApplyResult> ApplyAsync(AiccSetupApplyRequest request, AiccActor actor, CancellationToken ct);

    /// <summary>Throws a plain 409 listing every blocking reason when the factory cannot run yet.</summary>
    Task EnsureReadyAsync(string factory, CancellationToken ct);
}

public sealed class AiccSetupService(
    LearnerDbContext db,
    IAiccRegistryService registry,
    IAiccSpendGuard guard,
    IAiProviderRegistry providers,
    IAiGatewayService gateway,
    IWritingPaperVisionReader vision,
    IOptions<LiveVoiceOptions> liveVoice,
    ITunableStore tunableStore,
    IAiccTransaction tx,
    IAiccAuditService audit,
    ILogger<AiccSetupService> logger) : IAiccSetupService
{
    private const string ProvidersPage = "/admin/ai-providers";
    private const string TunablesPage = "/admin/settings/tunables";

    private static readonly string[] WritingRoles = [AiccRoles.Clinical, AiccRoles.Blueprint, AiccRoles.Language];
    private static readonly string[] SpeakingRoles = [AiccRoles.Clinical, AiccRoles.Blueprint, AiccRoles.Language, AiccRoles.ConversationQa];

    // The order the fixes are applied in: switches and providers first, then activation, then the bundle (a staged bundle can only be replaced once the agent is active).
    private static readonly string[] FixOrder = ["generation_switch", "review_switch", "writing_paid", "providers_allowed", "daily_cap", "agent_active", "bundle", "review_policy"];

    private sealed record Keyed(string Code, string Model);

    private sealed record Ctx(
        string Factory, string AgentId, AiccAgentView Agent, AiccReleaseBundle? Bundle, AiccWrModelConfig? BundleModel, IReadOnlySet<string> PolicyRoles,
        IReadOnlyList<string> PolicyProviders, IReadOnlySet<string> Allowed, IReadOnlyList<Keyed> Keyed, AiccSetupPlan Plan, decimal Spent, double Cap,
        string? RulebookVersion, string? RulebookProblem);

    // ── Report ──────────────────────────────────────────────────────────────

    public async Task<AiccSetupReport> ReportAsync(string factory, CancellationToken ct)
    {
        var f = AiccSetupFactories.Normalise(factory) ?? throw ApiException.Validation("aicc_setup_factory_invalid", "Choose writing, speaking or assess.");
        var c = await GatherAsync(f, ct);
        var items = new List<AiccSetupItem>();
        var name = f == AiccSetupFactories.Speaking ? "Speaking Factory" : "Writing Factory";
        var needsGeneration = f != AiccSetupFactories.Assess;
        var needsReview = f == AiccSetupFactories.Assess;

        // 1. Provider keys (nothing else can work without one).
        items.Add(c.Plan.Provider is not null
            ? Ok("provider_key", "A provider with an API key", $"{c.Plan.Provider} is active and holds a key; its default model is {c.Plan.Model}.")
            : Blocked("provider_key", "A provider with an API key", true,
                $"None of the providers Fix setup may use ({string.Join(", ", Tunables.AiccSetupPreferredProviders.Value)}) is active with an API key. Add a key on the AI Providers page, then refresh.",
                AiccSetupFix.Link("Open AI Providers", ProvidersPage)));

        // 2. The Command Centre's own spend switches.
        if (needsGeneration)
            items.Add(Tunables.AiccGenerationEnabled.Value
                ? Ok("generation_switch", "Paid content generation", "Switched on: the factory may call the allowed providers to write content.")
                : Blocked("generation_switch", "Paid content generation", true, "Switched off ('Run paid content generation'), so nothing can be generated.", AiccSetupFix.Auto("Switch on")));
        items.Add(Tunables.AiccReviewEnabled.Value
            ? Ok("review_switch", "Independent model reviews", "Switched on.")
            : needsReview
                ? Blocked("review_switch", "Independent model reviews", true, "Switched off ('Run independent model reviews'). Reading a letter photo and assessing a letter without case notes follow the review switch.", AiccSetupFix.Auto("Switch on"))
                : Warn("review_switch", "Independent model reviews", "Switched off ('Run independent model reviews'). Content can be generated, but a draft cannot get its independent review until this is on.", AiccSetupFix.Auto("Switch on")));
        if (f != AiccSetupFactories.Speaking)
            items.Add(Tunables.AiccWritingPaidCallsAllowed.Value
                ? Ok("writing_paid", "Paid calls for Writing content", "Allowed (the $0 Writing rule is lifted for the Command Centre only; candidate grading is untouched).")
                : Blocked("writing_paid", "Paid calls for Writing content", true, "Off (the $0 Writing rule). Writing generation, letter reading and letter-only assessment need your decision to lift it for the Command Centre.", AiccSetupFix.Auto("Allow")));

        // 3. Providers allowed and the spend limit.
        var missingAllowed = c.Plan.AllowedProviders.Where(p => !c.Allowed.Contains(p)).ToList();
        if (c.Plan.Provider is null) items.Add(Blocked("providers_allowed", "Providers the Command Centre may call", true, "Cannot be set until a provider holds a key (see the first item).", AiccSetupFix.Link("Open AI Providers", ProvidersPage)));
        else if (missingAllowed.Count == 0 && c.Allowed.Count > 0) items.Add(Ok("providers_allowed", "Providers the Command Centre may call", $"Allowed: {string.Join(", ", c.Allowed.Order())}."));
        else items.Add(Blocked("providers_allowed", "Providers the Command Centre may call", true,
            c.Allowed.Count == 0 ? "No provider is allowed yet, so every paid call is refused." : $"These providers are not allowed yet: {string.Join(", ", missingAllowed)}.", AiccSetupFix.Auto("Allow these providers")));

        if (c.Cap > 0 && c.Spent >= (decimal)c.Cap)
            items.Add(Blocked("daily_cap", "Daily spend limit", true, $"Today's recorded spend ({c.Spent:0.####} USD) has reached the daily limit of {c.Cap:0.####} USD. Raise it or wait for the next UTC day.", AiccSetupFix.Link("Open the settings", TunablesPage)));
        else if (c.Cap > 0) items.Add(Ok("daily_cap", "Daily spend limit", $"A limit of {c.Cap:0.####} USD per day is set; {c.Spent:0.####} USD spent today."));
        else items.Add(Warn("daily_cap", "Daily spend limit", $"No daily limit is set, so nothing caps the spend. Fix setup applies a protective limit of {Tunables.AiccSetupProtectiveDailyCapUsd.Value:0.####} USD.", AiccSetupFix.Auto("Set a protective limit")));

        // 4. The agent, its bundle and the reviewer policy.
        var activationOpen = c.Agent.Activation != AiccActivation.Active;
        var ownerOrBuild = c.Agent.MissingDependencies.Where(m => m.StartsWith("owner:", StringComparison.OrdinalIgnoreCase) || m.StartsWith("build:", StringComparison.OrdinalIgnoreCase)).ToList();
        if (!activationOpen) items.Add(Ok("agent_active", $"{name} agent", "ACTIVE."));
        else if (ownerOrBuild.Count > 0) items.Add(Blocked("agent_active", $"{name} agent", true, $"The agent is {c.Agent.Activation.ToUpperInvariant()} and cannot be activated until: {string.Join("; ", ownerOrBuild)}.", AiccSetupFix.Owner("Needs the owner")));
        else items.Add(Blocked("agent_active", $"{name} agent", true, $"The agent is {c.Agent.Activation.ToUpperInvariant()}: it cannot run jobs until a Super Admin activates it.", AiccSetupFix.Auto("Activate")));

        if (c.Bundle is null) items.Add(Blocked("bundle", $"{name} bundle (model, prompt, rulebook)", true, "The agent has no bundle yet, so there is no model to run.", c.Plan.Provider is null ? AiccSetupFix.Link("Open AI Providers", ProvidersPage) : AiccSetupFix.Auto("Create the bundle")));
        else if (c.BundleModel is null) items.Add(Blocked("bundle", $"{name} bundle (model, prompt, rulebook)", true, $"Bundle {c.Bundle.Number} does not name a provider and a model.", c.Plan.Provider is null ? AiccSetupFix.Link("Open AI Providers", ProvidersPage) : AiccSetupFix.Auto("Create a corrected bundle")));
        else items.Add(Ok("bundle", $"{name} bundle (model, prompt, rulebook)", $"Bundle {c.Bundle.Number} runs on {c.BundleModel.Provider} / {c.BundleModel.Model}" + (string.IsNullOrWhiteSpace(c.Bundle.RulebookVersion) ? "." : $", rulebook {c.Bundle.RulebookVersion}.")));

        if (f != AiccSetupFactories.Assess)
        {
            var needed = f == AiccSetupFactories.Speaking ? SpeakingRoles : WritingRoles;
            var missingRoles = needed.Where(r => !c.PolicyRoles.Contains(r)).ToList();
            if (c.Bundle is null) items.Add(Warn("review_policy", "Independent reviewers", "Set with the bundle.", c.Plan.Provider is null ? null : AiccSetupFix.Auto("Create with the bundle")));
            else if (missingRoles.Count > 0) items.Add(Warn("review_policy", "Independent reviewers", $"The bundle's review policy has no reviewer for: {string.Join(", ", missingRoles)}, so a model review cannot start.", c.Plan.Provider is null ? null : AiccSetupFix.Auto("Add the reviewers in a new bundle")));
            else if (c.PolicyProviders.Count < 2) items.Add(Warn("review_policy", "Independent reviewers", $"Every reviewer uses {string.Join(", ", c.PolicyProviders)}. Light reviews work, but Standard and Deep reviews need two different providers.", c.Plan.ReviewerProviders.Count > 1 ? AiccSetupFix.Auto("Use two providers in a new bundle") : AiccSetupFix.Link("Add a second provider key", ProvidersPage)));
            else items.Add(Ok("review_policy", "Independent reviewers", $"Reviewers are set on {string.Join(" and ", c.PolicyProviders)}."));
        }

        // 5. Rulebook grounding.
        items.Add(c.RulebookProblem is null
            ? Ok("rulebook", "Approved rulebook", $"The {(f == AiccSetupFactories.Speaking ? "Speaking" : "Writing")} rulebook grounds every call (version {c.RulebookVersion}).")
            : Blocked("rulebook", "Approved rulebook", true, $"No approved rulebook can ground the calls: {c.RulebookProblem}", AiccSetupFix.Owner("Needs an approved rulebook")));

        // 6. Evidence the model works (never blocks).
        if (c.BundleModel is not null || c.Plan.Provider is not null)
        {
            var provider = c.BundleModel?.Provider ?? c.Plan.Provider!;
            var model = c.BundleModel?.Model ?? c.Plan.Model!;
            var cap = await providers.FindCapabilityAsync(provider, model, ct);
            // The probe says "ok" only when streaming, tools, JSON mode AND images all work; any gap is "partial". The Command Centre never asks the Anthropic API
            // for JSON mode (see AiccModelCaller), so a partial answer from it is the normal, proven result: the model answered the live call. A provider that is
            // asked for JSON mode (Gemini and the others) must have shown it. "partial" with nothing shown, a failure or no probe at all is still a warning.
            var probedOk = cap is not null && string.Equals(cap.ProbeStatus, "ok", StringComparison.OrdinalIgnoreCase);
            var probedPartial = cap is not null && cap.ProbedAtUtc is not null && string.Equals(cap.ProbeStatus, "partial", StringComparison.OrdinalIgnoreCase)
                && (string.Equals(provider, "anthropic", StringComparison.OrdinalIgnoreCase)
                    ? cap.SupportsStreaming || cap.SupportsTools || cap.SupportsVision || cap.SupportsJsonMode
                    : cap.SupportsJsonMode);
            if (cap is not null && probedOk)
                items.Add(Ok("capability_probe", "Model capability probe", $"{provider} / {model} was live-probed on {cap.ProbedAtUtc?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "an earlier date"}."));
            else if (cap is not null && probedPartial)
            {
                var notShown = new List<string>();
                if (!cap.SupportsStreaming) notShown.Add("streaming");
                if (!cap.SupportsTools) notShown.Add("tools");
                if (!cap.SupportsJsonMode) notShown.Add("JSON mode");
                if (!cap.SupportsVision) notShown.Add("images");
                items.Add(Ok("capability_probe", "Model capability probe",
                    $"{provider} / {model} was live-probed on {cap.ProbedAtUtc?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "an earlier date"} and answered the live call. "
                    + (notShown.Count == 0 ? string.Empty : $"Abilities it did not show: {string.Join(", ", notShown)}. The Command Centre does not rely on them for this model.")));
            }
            else
                items.Add(Warn("capability_probe", "Model capability probe", $"{provider} / {model} has not been live-probed (status: {cap?.ProbeStatus ?? "never run"}). Run the probe on AI Providers once; it costs a few cents and proves what the model supports.", AiccSetupFix.Link("Open AI Providers", ProvidersPage)));
        }

        // 7. Factory-specific.
        if (f == AiccSetupFactories.Assess)
        {
            var mistral = !string.IsNullOrWhiteSpace(await providers.GetPlatformKeyAsync(MistralOcrClient.ProviderCode, ct));
            var visionReady = await vision.IsConfiguredAsync(ct);
            items.Add(visionReady || mistral
                ? Ok("reader", "Handwriting and photo reader", visionReady ? "The handwriting reader (provider " + vision.ProviderCode + ") is keyed, so photos of a handwritten letter are read and printed booklet lines are removed." : "Photos are read by Mistral OCR. The handwriting reader (" + vision.ProviderCode + ") has no key, so printed booklet lines are removed by wording only.")
                : Warn("reader", "Handwriting and photo reader", $"Neither the handwriting reader ({vision.ProviderCode}) nor Mistral OCR has a key, so photos cannot be read. A pasted or Word/text letter still works.", AiccSetupFix.Link("Open AI Providers", ProvidersPage)));
        }

        if (f == AiccSetupFactories.Speaking)
        {
            var live = liveVoice.Value;
            items.Add(live.IsOpenAiConfigured && live.IsOpenAiModelSupported
                ? Ok("live_voice", "Live voice for the spoken card test", "The live voice provider (OpenAI GPT-Live) is configured, so the real-audio card test can start.")
                : Warn("live_voice", "Live voice for the spoken card test", live.IsOpenAiConfigured ? LiveVoiceOptions.OpenAiModelSupportNote : "The OpenAI realtime voice provider is not configured for this environment, so the real-audio card test cannot start. The text card test still works.", AiccSetupFix.Link("Open AI Pipelines", "/admin/ai-pipelines")));
        }

        var blocking = items.Where(i => i.Status == "blocked" && i.Required).ToList();
        var autoFixable = items.Count(i => i.Status != "ok" && i.Fix is { Kind: "auto" });
        var label = f == AiccSetupFactories.Assess ? "Letter assessment" : name;
        var summary = blocking.Count == 0
            ? $"{label} is ready. Each paid call is written to the usage ledger and stays inside the daily limit."
            : $"{label} cannot run yet: {blocking.Count} required item(s) need fixing ({string.Join("; ", blocking.Select(i => i.Title))})." + (autoFixable > 0 ? $" {autoFixable} can be fixed by a Super Admin in one click." : string.Empty);
        return new AiccSetupReport(f, blocking.Count == 0, summary, items, autoFixable, c.Plan, c.Spent);
    }

    public async Task EnsureReadyAsync(string factory, CancellationToken ct)
    {
        var report = await ReportAsync(factory, ct);
        if (report.Ready) return;
        var reasons = report.Items.Where(i => i.Status == "blocked" && i.Required).Select(i => $"{i.Title}: {i.Reason}");
        throw ApiException.Conflict("aicc_factory_not_ready", $"{report.Summary} " + string.Join(" ", reasons) + " A Super Admin can fix this with Fix setup in the readiness checklist.");
    }

    private static AiccSetupItem Ok(string id, string title, string reason) => new(id, title, "ok", reason, false, null);

    private static AiccSetupItem Blocked(string id, string title, bool required, string reason, AiccSetupFix? fix) => new(id, title, "blocked", reason, required, fix);

    private static AiccSetupItem Warn(string id, string title, string reason, AiccSetupFix? fix) => new(id, title, "warning", reason, false, fix);

    // ── Gather ──────────────────────────────────────────────────────────────

    private async Task<Ctx> GatherAsync(string factory, CancellationToken ct)
    {
        var agentId = factory == AiccSetupFactories.Speaking ? AiccAgentTypes.SpeakingFactory : AiccAgentTypes.WritingGenerator;
        var agent = (await registry.GetAgentAsync(agentId, ct)).Agent;
        var bundle = await registry.ResolveBundleAsync(agentId, AiccEnvironments.Staging, ct) ?? await registry.ResolveBundleAsync(agentId, AiccEnvironments.Draft, ct);
        var bundleModel = bundle is null ? null : AiccWrStepSupport.ConfigOf(bundle);
        var (roles, policyProviders) = ReadPolicy(bundle?.ReviewPolicyJson);
        var allowed = Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);

        // Providers Fix setup may use: preferred, active, text chat, holding a key.
        var rows = (await providers.ListActiveAsync(ct)).Where(r => r.Category == AiProviderCategory.TextChat).ToList();
        var keyed = new List<Keyed>();
        foreach (var code in Tunables.AiccSetupPreferredProviders.Value.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct())
        {
            var row = rows.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase));
            if (row is null || string.IsNullOrWhiteSpace(row.DefaultModel)) continue;
            if (string.IsNullOrWhiteSpace(await providers.GetPlatformKeyAsync(row.Code, ct))) continue;
            keyed.Add(new Keyed(row.Code.ToLowerInvariant(), row.DefaultModel.Trim()));
        }

        var provider = keyed.FirstOrDefault();
        var reviewers = keyed.Take(2).Select(k => k.Code).ToList();
        var effort = provider is not null && IsAnthropic(provider.Code) && !string.IsNullOrWhiteSpace(Tunables.AiccSetupDefaultEffort.Value) ? Tunables.AiccSetupDefaultEffort.Value.Trim() : null;
        var cap = Tunables.AiccDailySpendCapUsd.Value;
        var plan = new AiccSetupPlan(provider?.Code, provider?.Model, effort, reviewers, reviewers, cap > 0 ? cap : Tunables.AiccSetupProtectiveDailyCapUsd.Value);
        var (rulebookVersion, rulebookProblem) = CheckRulebook(factory);
        return new Ctx(factory, agentId, agent, bundle, bundleModel, roles, policyProviders, allowed, keyed, plan, await guard.SpentTodayAsync(ct), cap, rulebookVersion, rulebookProblem);
    }

    private (string? Version, string? Problem) CheckRulebook(string factory)
    {
        try
        {
            var context = factory == AiccSetupFactories.Speaking
                ? new AiGroundingContext { Kind = RuleKind.Speaking, Profession = ExamProfession.Medicine, CardType = "first_visit", Task = AiTaskMode.GenerateAssetContent }
                : new AiGroundingContext { Kind = RuleKind.Writing, Profession = ExamProfession.Medicine, LetterType = WritingLetterTypeTaxonomy.RoutineReferral, Task = AiTaskMode.GenerateAssetContent };
            return (gateway.BuildGroundedPrompt(context).Metadata.RulebookVersion, null);
        }
        catch (Exception ex) when (ex is PromptNotGroundedException or RulebookNotFoundException)
        {
            return (null, ex.Message);
        }
    }

    private static bool IsAnthropic(string code) => code.Contains("anthropic", StringComparison.OrdinalIgnoreCase) || code.Contains("claude", StringComparison.OrdinalIgnoreCase);

    private static (HashSet<string> Roles, List<string> Providers) ReadPolicy(string? json)
    {
        var roles = new HashSet<string>(StringComparer.Ordinal);
        var providerCodes = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("reviewers", out var list) && list.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in list.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Object) continue;
                    var p = entry.Value.TryGetProperty("provider", out var pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString() : null;
                    var m = entry.Value.TryGetProperty("model", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString() : null;
                    if (string.IsNullOrWhiteSpace(p) || string.IsNullOrWhiteSpace(m)) continue;
                    roles.Add(entry.Name);
                    providerCodes.Add(p.Trim().ToLowerInvariant());
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable policy simply has no reviewers.
        }

        return (roles, providerCodes.Distinct().ToList());
    }

    // ── Apply ───────────────────────────────────────────────────────────────

    public async Task<AiccSetupApplyResult> ApplyAsync(AiccSetupApplyRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can apply setup fixes: they switch on paid calls and activate a factory.");
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required (it is recorded in the audit log).");
        var factory = AiccSetupFactories.Normalise(request.Factory) ?? throw ApiException.Validation("aicc_setup_factory_invalid", "Choose writing, speaking or assess.");
        var wanted = request.Items is { Length: > 0 } ? request.Items.Select(i => i.Trim()).ToHashSet(StringComparer.Ordinal) : null;
        // The letter assessment shares the Writing Factory's agent and bundle, so its fixes are the Writing Factory's.
        var target = factory == AiccSetupFactories.Assess ? AiccSetupFactories.Writing : factory;

        var report = await ReportAsync(factory, ct);
        var todo = report.Items.Where(i => i.Status != "ok" && i.Fix is { Kind: "auto" } && (wanted is null || wanted.Contains(i.Id)))
            .OrderBy(i => Array.IndexOf(FixOrder, i.Id)).ToList();
        var applied = new List<AiccSetupApplied>();
        var skipped = new List<AiccSetupSkipped>();
        var bundleCreated = false;
        foreach (var item in todo)
        {
            try
            {
                string detail;
                if (item.Id == "review_policy" && bundleCreated) detail = "Included in the new bundle.";
                else detail = await ApplyOneAsync(target, item.Id, report.Plan, reason, actor, ct);
                if (item.Id is "bundle" or "review_policy") bundleCreated = true;
                applied.Add(new AiccSetupApplied(item.Id, item.Title, detail));
            }
            catch (ApiException ex)
            {
                skipped.Add(new AiccSetupSkipped(item.Id, ex.Message));
            }
        }

        foreach (var id in wanted ?? [])
        {
            if (!todo.Any(t => t.Id == id)) skipped.Add(new AiccSetupSkipped(id, "Nothing to fix, or it cannot be fixed automatically."));
        }

        return new AiccSetupApplyResult(applied, skipped, await ReportAsync(factory, ct));
    }

    private async Task<string> ApplyOneAsync(string factory, string id, AiccSetupPlan plan, string reason, AiccActor actor, CancellationToken ct)
    {
        switch (id)
        {
            case "generation_switch":
                await SetTunableAsync(Tunables.AiccGenerationEnabled.Key, "true", actor, reason, ct);
                return "Paid content generation is now on.";
            case "review_switch":
                await SetTunableAsync(Tunables.AiccReviewEnabled.Key, "true", actor, reason, ct);
                return "Independent model reviews are now on.";
            case "writing_paid":
                await SetTunableAsync(Tunables.AiccWritingPaidCallsAllowed.Key, "true", actor, reason, ct);
                return "Paid calls for Writing content are now allowed for the Command Centre. Candidate grading is untouched.";
            case "providers_allowed":
            {
                if (plan.AllowedProviders.Count == 0) throw ApiException.Conflict("aicc_setup_no_provider", "No provider holds a key yet, so there is nothing to allow.");
                var current = Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0);
                var union = current.Concat(plan.AllowedProviders).Distinct().ToList();
                await SetTunableAsync(Tunables.AiccReviewAllowedProviders.Key, string.Join(",", union), actor, reason, ct);
                return $"Allowed providers are now: {string.Join(", ", union)}.";
            }
            case "daily_cap":
            {
                var cap = Tunables.AiccSetupProtectiveDailyCapUsd.Value;
                await SetTunableAsync(Tunables.AiccDailySpendCapUsd.Key, cap.ToString(CultureInfo.InvariantCulture), actor, reason, ct);
                return $"The daily spend limit is now {cap:0.####} USD.";
            }
            case "bundle":
            case "review_policy":
                return await CreateBundleAsync(factory, plan, reason, actor, ct);
            case "agent_active":
            {
                var agentId = factory == AiccSetupFactories.Speaking ? AiccAgentTypes.SpeakingFactory : AiccAgentTypes.WritingGenerator;
                var agent = await registry.SetActivationAsync(agentId, AiccActivation.Active, reason, actor, ct);
                return $"{agent.DisplayName} is now {agent.Activation.ToUpperInvariant()}.";
            }
            default:
                throw ApiException.Conflict("aicc_setup_unknown_item", $"'{id}' is not something Fix setup can change.");
        }
    }

    /// <summary>Creates the factory bundle (or a successor that adds the reviewer policy to an existing one): model, owner guidance, reviewer policy and the rulebook version.
    /// A bundle is immutable and never edited: an existing one is left exactly as it is.</summary>
    private async Task<string> CreateBundleAsync(string factory, AiccSetupPlan plan, string reason, AiccActor actor, CancellationToken ct)
    {
        if (plan.Provider is null || plan.Model is null) throw ApiException.Conflict("aicc_setup_no_provider", "No provider holds a key yet, so there is no model to put in a bundle.");
        var c = await GatherAsync(factory, ct);
        string modelConfig;
        if (c.Bundle is not null && c.BundleModel is not null) modelConfig = c.Bundle.ModelConfigJson;
        else
        {
            var modelNode = new JsonObject { ["provider"] = plan.Provider, ["model"] = plan.Model };
            if (!string.IsNullOrWhiteSpace(plan.Effort)) modelNode["reasoningEffort"] = plan.Effort;
            modelConfig = modelNode.ToJsonString();
        }

        var prompt = c.Bundle?.PromptText;
        if (string.IsNullOrWhiteSpace(prompt)) prompt = DefaultPrompt(factory);
        var label = c.Bundle is null ? "Fix setup default" : $"Fix setup: reviewers added to bundle {c.Bundle.Number}";
        var created = await registry.CreateBundleAsync(c.AgentId, new AiccCreateBundleRequest(
            label, modelConfig, prompt, c.Bundle?.RulebookVersion ?? c.RulebookVersion, PolicyJson(factory, c), c.Bundle?.OutputSchemaJson, c.Bundle?.KnowledgeSourcesJson,
            $"Created by Fix setup (owner brief 17 Nov 2026): generator {plan.Provider} / {plan.Model}, reviewers on {string.Join(" and ", plan.ReviewerProviders)}."), actor, ct);
        var detail = $"Bundle {created.Number} was created and is the draft bundle ({plan.Provider} / {plan.Model}).";
        // Jobs and reviews use the STAGED bundle before the draft one, so a staged bundle would keep shadowing the new one: replace it (the agent is active by now).
        if (await registry.ResolveBundleAsync(c.AgentId, AiccEnvironments.Staging, ct) is not null)
        {
            try
            {
                await registry.PromoteAsync(c.AgentId, created.Id, AiccEnvironments.Staging, reason, actor, ct);
                detail += " It also replaced the staged bundle, which jobs use first.";
            }
            catch (ApiException ex)
            {
                detail += $" A staged bundle still takes priority over it and could not be replaced: {ex.Message}";
            }
        }

        return detail;
    }

    private static string DefaultPrompt(string factory)
        => factory == AiccSetupFactories.Speaking
            ? "Owner guidance (preferences, never rules). Write original, realistic OET Speaking role-plays in British English with fictitious patients. Follow the platform Speaking rulebook exactly and never invent a rule."
            : "Owner guidance (preferences, never rules). Write original, realistic OET Writing material in British English with fictitious patients. Follow the platform Writing rulebook and house style exactly and never invent a rule.";

    private string PolicyJson(string factory, Ctx c)
    {
        var codes = c.Plan.ReviewerProviders;
        var primary = codes[0];
        var secondary = codes.Count > 1 ? codes[1] : codes[0];
        JsonObject Cfg(string provider, string? fallbackProvider)
        {
            var model = c.Keyed.First(k => k.Code == provider).Model;
            var o = new JsonObject { ["provider"] = provider, ["model"] = model };
            if (IsAnthropic(provider) && !string.IsNullOrWhiteSpace(c.Plan.Effort)) o["effort"] = c.Plan.Effort;
            if (fallbackProvider is not null && fallbackProvider != provider)
                o["fallback"] = new JsonObject { ["provider"] = fallbackProvider, ["model"] = c.Keyed.First(k => k.Code == fallbackProvider).Model };
            return o;
        }

        var other = secondary != primary ? secondary : null;
        var otherBack = secondary != primary ? primary : null;
        var reviewers = new JsonObject
        {
            [AiccRoles.Clinical] = Cfg(primary, other),
            [AiccRoles.Language] = Cfg(primary, other),
            [AiccRoles.Blueprint] = Cfg(secondary, otherBack),
            [AiccRoles.Adversarial] = Cfg(secondary, otherBack),
            // A second, independent clinical opinion: a different provider from the first clinical reviewer whenever two are available.
            [AiccRoles.ClinicalSecond] = Cfg(secondary, otherBack),
        };
        if (factory == AiccSetupFactories.Speaking) reviewers[AiccRoles.ConversationQa] = Cfg(primary, other);
        return new JsonObject { ["reviewers"] = reviewers }.ToJsonString();
    }

    // ── Tunable writes (the same rules as Admin > Settings > All backend tunables) ──

    private async Task SetTunableAsync(string key, string value, AiccActor actor, string reason, CancellationToken ct)
    {
        var definition = TunableRegistry.Find(key) ?? throw ApiException.Conflict("tunable_not_found", $"The setting '{key}' does not exist.");
        var problem = definition.Validate(value);
        if (problem is not null) throw ApiException.Validation("tunable_invalid", $"{definition.Label}: {problem}");
        await tx.RunAsync(async () =>
        {
            var row = await db.AdminTunables.FirstOrDefaultAsync(x => x.Key == key, ct);
            var previous = row?.ValueJson;
            var now = DateTimeOffset.UtcNow;
            if (row is null)
            {
                row = new AdminTunable { Key = key };
                db.AdminTunables.Add(row);
            }

            row.ValueJson = value;
            row.UpdatedBy = actor.Name;
            row.UpdatedAt = now;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"), ActorId = actor.Id, ActorName = actor.Name, Action = "TunableUpdated", ResourceType = "Tunable",
                ResourceId = key.Length <= 64 ? key : key[..64], Details = JsonSupport.Serialize(new { key, previous, value, via = "ai-command-centre fix setup" }), OccurredAt = now,
            });
            await audit.AppendAsync(actor, "setup.setting_changed", "tunable", key.Length <= 64 ? key : key[..64], new { previous }, new { value }, reason, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        await tunableStore.RefreshAsync(ct);
        logger.LogInformation("Fix setup changed {Key} by {Actor}.", key, actor.Id);
    }
}
