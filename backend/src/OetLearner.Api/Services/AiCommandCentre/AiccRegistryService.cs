using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccPointerView(string Environment, string BundleId, int BundleNumber, string? BundleLabel, string? PreviousBundleId, string UpdatedBy, DateTimeOffset UpdatedAt);

public sealed record AiccAgentView(
    string Id, string AgentType, string Skill, string DisplayName, string Activation, string RuntimeBinding,
    IReadOnlyList<string> MissingDependencies, string? Description, int BundleCount, IReadOnlyList<AiccPointerView> Pointers);

public sealed record AiccBundleView(
    string Id, string AgentId, int Number, string? Label, string PromptVersion, string? RulebookVersion, string? ReleaseNotes,
    string ContentHash, bool IsRetired, string CreatedBy, DateTimeOffset CreatedAt, string EnvironmentStatus);

public sealed record AiccBundleDetail(
    AiccBundleView Summary, string ModelConfigJson, string PromptText, string ReviewPolicyJson, string OutputSchemaJson, string KnowledgeSourcesJson, bool HashVerified);

public sealed record AiccAgentDetail(AiccAgentView Agent, IReadOnlyList<AiccBundleView> Bundles);

public sealed record AiccCreateBundleRequest(
    string? Label, string? ModelConfigJson, string? PromptText, string? RulebookVersion, string? ReviewPolicyJson,
    string? OutputSchemaJson, string? KnowledgeSourcesJson, string? ReleaseNotes);

public sealed record AiccBundleFieldDiff(string Field, bool Changed, string? From, string? To);

public sealed record AiccBundleComparison(
    string AgentId, int FromNumber, int ToNumber, IReadOnlyList<AiccBundleFieldDiff> Fields, int PromptLinesAdded, int PromptLinesRemoved,
    string? FromReleaseNotes, string? ToReleaseNotes);

/// <summary>Agent registry, immutable release bundles and Draft/Staging/Production pointers (ARCH-02, MODEL-08, AT-G2).</summary>
public interface IAiccRegistryService
{
    Task EnsureSeededAsync(CancellationToken ct);
    Task<AiccAgentView> SetActivationAsync(string agentId, string activation, string reason, AiccActor actor, CancellationToken ct, long? restoreFromSeq = null);
    Task<IReadOnlyList<AiccAgentView>> ListAgentsAsync(CancellationToken ct);
    Task<AiccAgentDetail> GetAgentAsync(string agentId, CancellationToken ct);
    Task<AiccBundleDetail> GetBundleAsync(string agentId, string bundleId, CancellationToken ct);
    Task<AiccBundleView> CreateBundleAsync(string agentId, AiccCreateBundleRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccPointerView> PromoteAsync(string agentId, string bundleId, string environment, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccPointerView> RollbackAsync(string agentId, string environment, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccBundleComparison> CompareAsync(string agentId, string fromBundleId, string toBundleId, CancellationToken ct);

    /// <summary>The bundle an environment currently points at, or null. Live runtimes and jobs resolve their pinned bundle here.</summary>
    Task<AiccReleaseBundle?> ResolveBundleAsync(string agentId, string environment, CancellationToken ct);
}

public sealed class AiccRegistryService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccRegistryService
{
    private const int MaxPromptChars = 200_000;

    /// <summary>The agents the specification names. Reading and Listening are seeded PLANNED with their owner-supplied dependencies;
    /// the Writing and Speaking factories are PLANNED until their milestone ships; the two live runtimes are registered but observe-only.</summary>
    private sealed record AgentSeed(string Id, string Skill, string Name, string Activation, string Binding, string[] Missing, string Description);

    private static readonly AgentSeed[] Catalog =
    [
        new(AiccAgentTypes.WritingAssessment, AiccSkills.Writing, "Writing Assessment (live)", AiccActivation.Active, AiccRuntimeBinding.ObserveOnly,
            ["owner: release approval before the live runtime adopts a pinned bundle", "owner: production prompt and validator export for reconciliation (DISC-02)"],
            "The existing candidate-facing Writing Assessment. Registered so its configuration can be versioned and compared; the live runtime keeps using its AI Pipelines order until you adopt a bundle."),
        new(AiccAgentTypes.WritingGenerator, AiccSkills.Writing, "Writing Factory", AiccActivation.Planned, AiccRuntimeBinding.NotApplicable,
            [],
            "Generates original case notes and model answers, reviews them independently, and exports or publishes them. Paid provider calls for Writing here (generation and independent review) run only while the dedicated Writing paid-calls switch is on; it is off by default, spend is capped in dollars, and candidate grading is never touched."),
        new(AiccAgentTypes.SpeakingLive, AiccSkills.Speaking, "Speaking Live Virtual Patient (live)", AiccActivation.Active, AiccRuntimeBinding.ObserveOnly,
            ["owner: release approval before the live runtime adopts a pinned bundle"],
            "The existing Live Virtual Patient runtime. Registered for versioning; it still builds its own instructions per session."),
        new(AiccAgentTypes.SpeakingFactory, AiccSkills.Speaking, "Speaking Factory", AiccActivation.Planned, AiccRuntimeBinding.NotApplicable,
            [],
            "Creates structured Speaking scenarios and paired cards, runs simulations, assigns voices from the current live voices (OpenAI GPT-Live primary, Gemini Live fallback) and publishes to mocks and the Live Virtual Patient. Test this card live is a real spoken conversation with the patient on the live voice provider; it does not touch the live Speaking system or any candidate record."),
        new(AiccAgentTypes.ReadingFactory, AiccSkills.Reading, "Reading Exam Factory", AiccActivation.Planned, AiccRuntimeBinding.NotApplicable,
            [],
            "Supervised drafts of Parts A, B and C, made from the source pack uploaded on the Reading Factory tab. It can be activated only with a complete source pack. Nothing is published or imported into the learner Reading platform."),
        new(AiccAgentTypes.ListeningFactory, AiccSkills.Listening, "Listening Factory and Audio Lab", AiccActivation.Planned, AiccRuntimeBinding.NotApplicable,
            [],
            "Text side only: supervised draft scripts, questions and keys for Parts A, B and C, made from the source pack uploaded on the Listening Factory tab. It can be activated only with a complete source pack. Audio is not produced (the ElevenLabs spend and voices need written approval), and nothing is published or imported into the learner Listening platform."),
    ];

    public async Task EnsureSeededAsync(CancellationToken ct)
    {
        var rows = await db.AiccAgents.AsNoTracking().Select(a => new { a.Id, a.MissingDependenciesJson, a.Description, a.DisplayName }).ToListAsync(ct);
        bool InSync(AgentSeed c)
        {
            var r = rows.FirstOrDefault(x => x.Id == c.Id);
            return r is not null && r.MissingDependenciesJson == JsonSupport.Serialize(c.Missing) && r.Description == c.Description && r.DisplayName == c.Name;
        }

        if (Catalog.All(InSync)) return;

        await tx.RunAsync(async () =>
        {
            var have = await db.AiccAgents.ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var c in Catalog)
            {
                var row = have.FirstOrDefault(a => a.Id == c.Id);
                var missingJson = JsonSupport.Serialize(c.Missing);
                if (row is null)
                {
                    db.AiccAgents.Add(new AiccAgent
                    {
                        Id = c.Id, AgentType = c.Id, Skill = c.Skill, DisplayName = c.Name, Activation = c.Activation,
                        RuntimeBinding = c.Binding, MissingDependenciesJson = missingJson,
                        Description = c.Description, CreatedAt = now, UpdatedAt = now, UpdatedBy = "system",
                    });
                    await audit.AppendAsync(AiccActor.System(), "agent.registered", "agent", c.Id, null,
                        new { c.Id, c.Skill, c.Activation, binding = c.Binding }, "Seeded from the engineering specification v2.1.", ct);
                }
                else if (row.MissingDependenciesJson != missingJson || row.Description != c.Description || row.DisplayName != c.Name)
                {
                    // The catalogue says what is still missing and how the agent is described. It never changes an agent's activation or runtime binding.
                    row.MissingDependenciesJson = missingJson;
                    row.Description = c.Description;
                    row.DisplayName = c.Name;
                    row.UpdatedAt = now;
                    await audit.AppendAsync(AiccActor.System(), "agent.catalogue_updated", "agent", c.Id, null,
                        new { c.Id, missing = c.Missing }, "Catalogue refreshed from the specification.", ct);
                }
            }

            await db.SaveChangesAsync(ct);
        }, ct);
    }

    public async Task<AiccAgentView> SetActivationAsync(string agentId, string activation, string reason, AiccActor actor, CancellationToken ct, long? restoreFromSeq = null)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can activate or deactivate an agent.");
        if (activation is not (AiccActivation.Active or AiccActivation.Planned or AiccActivation.Disabled))
            throw ApiException.Validation("aicc_activation_invalid", "The activation must be active, planned or disabled.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required to change an agent's activation.");
        await EnsureSeededAsync(ct);

        await tx.RunAsync(async () =>
        {
            var agent = await db.AiccAgents.FirstOrDefaultAsync(a => a.Id == agentId, ct)
                        ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");
            if (restoreFromSeq is { } expected)
            {
                var last = await db.AiccAuditEntries.AsNoTracking()
                    .Where(e => e.EntityKind == "agent" && e.EntityId == agentId && e.Action == "agent.activation_changed")
                    .OrderByDescending(e => e.Seq).FirstOrDefaultAsync(ct);
                if (activation != AiccActivation.Planned || agent.Activation != AiccActivation.Active ||
                    last is null || last.Seq != expected || last.Actor != actor.Id ||
                    last.BeforeJson != JsonSupport.Serialize(new { Activation = AiccActivation.Planned }))
                    throw ApiException.Conflict("aicc_activation_changed", "The temporary activation has changed. Check the agent history.");
                if (await db.AiccJobs.AnyAsync(j => j.AgentId == agentId && j.Status != AiccJobStatuses.Completed &&
                    j.Status != AiccJobStatuses.Cancelled && j.Status != AiccJobStatuses.Failed, ct))
                    throw ApiException.Conflict("aicc_agent_busy", "Finish the outstanding jobs before restoring the planned state.");
            }
            if (activation == AiccActivation.Active && agent.Activation != AiccActivation.Active)
            {
                var missing = JsonSupport.Deserialize(agent.MissingDependenciesJson, new List<string>());
                var owner = missing.Where(m => m.StartsWith("owner:", StringComparison.OrdinalIgnoreCase)).ToList();
                var build = missing.Where(m => m.StartsWith("build:", StringComparison.OrdinalIgnoreCase)).ToList();
                if (owner.Count > 0)
                    throw ApiException.Conflict("aicc_owner_dependencies_open",
                        $"{agent.DisplayName} cannot be activated until you have supplied and approved: {string.Join("; ", owner)}.");
                if (build.Count > 0)
                    throw ApiException.Conflict("aicc_build_dependencies_open",
                        $"{agent.DisplayName} still has unbuilt parts and cannot be activated: {string.Join("; ", build)}.");

                // The Reading and Listening factories depend on their uploaded source pack, so it is checked against what is stored now.
                if (agent.Id == AiccAgentTypes.ReadingFactory || agent.Id == AiccAgentTypes.ListeningFactory)
                {
                    var listening = agent.Id == AiccAgentTypes.ListeningFactory;
                    var kind = listening ? ReadingFactory.AiccRd.DocListeningSource : ReadingFactory.AiccRd.DocSource;
                    var files = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == kind).Select(d => d.RefId).ToListAsync(ct);
                    var absent = ReadingFactory.AiccRdFiles.Missing(files);
                    if (absent.Count > 0)
                        throw ApiException.Conflict(listening ? "aicc_listening_source_incomplete" : "aicc_reading_source_incomplete",
                            $"{agent.DisplayName} cannot be activated until its source pack is complete. Upload: {string.Join(", ", absent)}.");
                }
            }

            var before = new { agent.Activation };
            agent.Activation = activation;
            agent.UpdatedBy = actor.Id;
            agent.UpdatedAt = DateTimeOffset.UtcNow;
            await audit.AppendAsync(actor, "agent.activation_changed", "agent", agent.Id, before, new { agent.Activation }, reason, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return (await GetAgentAsync(agentId, ct)).Agent;
    }

    public async Task<IReadOnlyList<AiccAgentView>> ListAgentsAsync(CancellationToken ct)
    {
        await EnsureSeededAsync(ct);
        var agents = await db.AiccAgents.AsNoTracking().OrderBy(a => a.Skill).ThenBy(a => a.Id).ToListAsync(ct);
        var counts = await db.AiccReleaseBundles.AsNoTracking().GroupBy(b => b.AgentId)
            .Select(g => new { AgentId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var pointers = await db.AiccEnvironmentPointers.AsNoTracking().ToListAsync(ct);
        var bundleIds = pointers.Select(p => p.BundleId).Distinct().ToList();
        var bundles = await db.AiccReleaseBundles.AsNoTracking().Where(b => bundleIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);

        return agents.Select(a => ToView(a, counts.FirstOrDefault(c => c.AgentId == a.Id)?.Count ?? 0,
            pointers.Where(p => p.AgentId == a.Id).ToList(), bundles)).ToList();
    }

    public async Task<AiccAgentDetail> GetAgentAsync(string agentId, CancellationToken ct)
    {
        await EnsureSeededAsync(ct);
        var agent = await db.AiccAgents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == agentId, ct)
                    ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");
        var bundles = await db.AiccReleaseBundles.AsNoTracking().Where(b => b.AgentId == agentId).OrderByDescending(b => b.Number).ToListAsync(ct);
        var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == agentId).ToListAsync(ct);
        var byId = bundles.ToDictionary(b => b.Id);
        return new AiccAgentDetail(
            ToView(agent, bundles.Count, pointers, byId),
            bundles.Select(b => ToBundleView(b, pointers)).ToList());
    }

    public async Task<AiccBundleDetail> GetBundleAsync(string agentId, string bundleId, CancellationToken ct)
    {
        var bundle = await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bundleId && b.AgentId == agentId, ct)
                     ?? throw ApiException.NotFound("aicc_bundle_not_found", "That bundle does not exist.");
        var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == agentId).ToListAsync(ct);
        return new AiccBundleDetail(
            ToBundleView(bundle, pointers), bundle.ModelConfigJson, bundle.PromptText, bundle.ReviewPolicyJson,
            bundle.OutputSchemaJson, bundle.KnowledgeSourcesJson, ComputeContentHash(bundle) == bundle.ContentHash);
    }

    public async Task<AiccBundleView> CreateBundleAsync(string agentId, AiccCreateBundleRequest request, AiccActor actor, CancellationToken ct)
    {
        await EnsureSeededAsync(ct);
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Creating a draft bundle needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var agent = await db.AiccAgents.FirstOrDefaultAsync(a => a.Id == agentId, ct)
                        ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");

            var modelConfig = string.IsNullOrWhiteSpace(request.ModelConfigJson) ? "{}" : request.ModelConfigJson.Trim();
            var reviewPolicy = string.IsNullOrWhiteSpace(request.ReviewPolicyJson) ? "{}" : request.ReviewPolicyJson.Trim();
            var outputSchema = string.IsNullOrWhiteSpace(request.OutputSchemaJson) ? "{}" : request.OutputSchemaJson.Trim();
            var knowledge = string.IsNullOrWhiteSpace(request.KnowledgeSourcesJson) ? "[]" : request.KnowledgeSourcesJson.Trim();
            var prompt = request.PromptText ?? "";

            var problems = new List<ApiFieldError>();
            if (!AiccJson.IsValid(modelConfig)) problems.Add(new ApiFieldError("modelConfigJson", "invalid_json", "Model configuration must be a JSON object."));
            if (!AiccJson.IsValid(reviewPolicy)) problems.Add(new ApiFieldError("reviewPolicyJson", "invalid_json", "Review policy must be a JSON object."));
            if (!AiccJson.IsValid(outputSchema)) problems.Add(new ApiFieldError("outputSchemaJson", "invalid_json", "Output schema must be a JSON object."));
            if (!AiccJson.IsValid(knowledge, allowArray: true) || !knowledge.StartsWith('['))
                problems.Add(new ApiFieldError("knowledgeSourcesJson", "invalid_json", "Knowledge sources must be a JSON array."));
            if (prompt.Length > MaxPromptChars) problems.Add(new ApiFieldError("promptText", "too_long", $"The prompt may be at most {MaxPromptChars} characters."));
            if ((request.Label?.Length ?? 0) > 128) problems.Add(new ApiFieldError("label", "too_long", "The label may be at most 128 characters."));
            if ((request.ReleaseNotes?.Length ?? 0) > 2000) problems.Add(new ApiFieldError("releaseNotes", "too_long", "Release notes may be at most 2000 characters."));
            if ((request.RulebookVersion?.Length ?? 0) > 128) problems.Add(new ApiFieldError("rulebookVersion", "too_long", "The rulebook version may be at most 128 characters."));
            if (agent.Activation == AiccActivation.Active && problems.Count == 0)
            {
                if (string.IsNullOrWhiteSpace(AiccJson.GetString(modelConfig, "provider")) || string.IsNullOrWhiteSpace(AiccJson.GetString(modelConfig, "model")))
                    problems.Add(new ApiFieldError("modelConfigJson", "provider_model_required", "An active agent's bundle must name a provider and a model."));
            }

            if (problems.Count > 0) throw ApiException.Validation("aicc_bundle_invalid", "The bundle is not valid.", problems);

            var bundle = new AiccReleaseBundle
            {
                Id = Guid.NewGuid().ToString("N"),
                AgentId = agentId,
                Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
                ModelConfigJson = modelConfig,
                PromptText = prompt,
                PromptVersion = AiccHash.Sha256Hex(prompt)[..16],
                RulebookVersion = string.IsNullOrWhiteSpace(request.RulebookVersion) ? null : request.RulebookVersion.Trim(),
                ReviewPolicyJson = reviewPolicy,
                OutputSchemaJson = outputSchema,
                KnowledgeSourcesJson = knowledge,
                ReleaseNotes = string.IsNullOrWhiteSpace(request.ReleaseNotes) ? null : request.ReleaseNotes.Trim(),
                CreatedBy = actor.Id,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            bundle.ContentHash = ComputeContentHash(bundle);

            var duplicate = await db.AiccReleaseBundles.AsNoTracking()
                .Where(b => b.AgentId == agentId && b.ContentHash == bundle.ContentHash)
                .Select(b => (int?)b.Number).FirstOrDefaultAsync(ct);
            if (duplicate is not null)
                throw ApiException.Conflict("aicc_bundle_duplicate", $"An identical bundle already exists (bundle {duplicate}). Change something first.");

            bundle.Number = (await db.AiccReleaseBundles.Where(b => b.AgentId == agentId).MaxAsync(b => (int?)b.Number, ct) ?? 0) + 1;
            db.AiccReleaseBundles.Add(bundle);
            var draft = await SetPointerAsync(agentId, AiccEnvironments.Draft, bundle.Id, actor, ct);
            await audit.AppendAsync(actor, "bundle.created", "bundle", bundle.Id, null,
                new { bundle.AgentId, bundle.Number, bundle.PromptVersion, bundle.RulebookVersion, bundle.ContentHash, draftPointer = draft.BundleId },
                bundle.ReleaseNotes, ct);
            await db.SaveChangesAsync(ct);

            var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == agentId).ToListAsync(ct);
            return ToBundleView(bundle, pointers);
        }, ct);
    }

    public async Task<AiccPointerView> PromoteAsync(string agentId, string bundleId, string environment, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can activate a release bundle.");
        if (environment is not (AiccEnvironments.Staging or AiccEnvironments.Production))
            throw ApiException.Validation("aicc_environment_invalid", "A bundle can be promoted to staging or production only.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required to promote a bundle.");

        return await tx.RunAsync(async () =>
        {
            var agent = await db.AiccAgents.FirstOrDefaultAsync(a => a.Id == agentId, ct)
                        ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");
            if (agent.Activation != AiccActivation.Active)
                throw ApiException.Conflict("aicc_agent_not_active",
                    $"{agent.DisplayName} is {agent.Activation.ToUpperInvariant()}: it cannot be promoted until its dependencies are met and it is activated.");

            var bundle = await db.AiccReleaseBundles.FirstOrDefaultAsync(b => b.Id == bundleId && b.AgentId == agentId, ct)
                         ?? throw ApiException.NotFound("aicc_bundle_not_found", "That bundle does not exist for this agent.");
            if (bundle.IsRetired) throw ApiException.Conflict("aicc_bundle_retired", "A retired bundle cannot be promoted.");
            if (ComputeContentHash(bundle) != bundle.ContentHash)
                throw ApiException.Conflict("aicc_bundle_tampered", "The bundle content no longer matches its recorded hash; it will not be promoted.");

            if (environment == AiccEnvironments.Production)
            {
                var staging = await db.AiccEnvironmentPointers.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.AgentId == agentId && p.Environment == AiccEnvironments.Staging, ct);
                if (staging is null || staging.BundleId != bundleId)
                    throw ApiException.Conflict("aicc_stage_first", "Promote the bundle to staging first; production accepts only the bundle that is staged.");
            }

            var pointer = await SetPointerAsync(agentId, environment, bundleId, actor, ct);
            await audit.AppendAsync(actor, "pointer.promoted", "pointer", pointer.Id, new { previous = pointer.PreviousBundleId },
                new { bundleId, bundle.Number, environment }, reason, ct);
            await db.SaveChangesAsync(ct);
            return ToPointerView(pointer, bundle);
        }, ct);
    }

    public async Task<AiccPointerView> RollbackAsync(string agentId, string environment, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can roll back a release bundle.");
        if (environment is not (AiccEnvironments.Staging or AiccEnvironments.Production))
            throw ApiException.Validation("aicc_environment_invalid", "Only staging or production can be rolled back.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required to roll back.");

        return await tx.RunAsync(async () =>
        {
            var pointer = await db.AiccEnvironmentPointers.FirstOrDefaultAsync(p => p.AgentId == agentId && p.Environment == environment, ct)
                          ?? throw ApiException.NotFound("aicc_pointer_not_found", $"Nothing is promoted to {environment} yet.");
            if (pointer.PreviousBundleId is null)
                throw ApiException.Conflict("aicc_no_rollback_target", "There is no earlier bundle to roll back to.");

            var target = await db.AiccReleaseBundles.FirstOrDefaultAsync(b => b.Id == pointer.PreviousBundleId && b.AgentId == agentId, ct)
                         ?? throw ApiException.Conflict("aicc_no_rollback_target", "The earlier bundle no longer exists.");
            if (target.IsRetired) throw ApiException.Conflict("aicc_bundle_retired", "The earlier bundle is retired and cannot be restored.");
            if (ComputeContentHash(target) != target.ContentHash)
                throw ApiException.Conflict("aicc_bundle_tampered", "The earlier bundle no longer matches its recorded hash; it will not be restored.");

            var before = new { bundleId = pointer.BundleId, previous = pointer.PreviousBundleId };
            // One action swaps the pointer: the earlier bundle goes live and the replaced one becomes the new rollback target.
            (pointer.BundleId, pointer.PreviousBundleId) = (pointer.PreviousBundleId, pointer.BundleId);
            pointer.UpdatedBy = actor.Id;
            pointer.UpdatedAt = DateTimeOffset.UtcNow;
            pointer.Version++;

            await audit.AppendAsync(actor, "pointer.rolled_back", "pointer", pointer.Id, before,
                new { bundleId = pointer.BundleId, previous = pointer.PreviousBundleId, environment }, reason, ct);
            await db.SaveChangesAsync(ct);
            return ToPointerView(pointer, target);
        }, ct);
    }

    public async Task<AiccBundleComparison> CompareAsync(string agentId, string fromBundleId, string toBundleId, CancellationToken ct)
    {
        var both = await db.AiccReleaseBundles.AsNoTracking()
            .Where(b => b.AgentId == agentId && (b.Id == fromBundleId || b.Id == toBundleId)).ToListAsync(ct);
        var left = both.FirstOrDefault(b => b.Id == fromBundleId);
        var right = both.FirstOrDefault(b => b.Id == toBundleId);
        if (left is null || right is null) throw ApiException.NotFound("aicc_bundle_not_found", "One of the bundles does not exist for this agent.");

        var fields = new List<AiccBundleFieldDiff>
        {
            Diff("Model and provider", left.ModelConfigJson, right.ModelConfigJson),
            Diff("Prompt", left.PromptText, right.PromptText),
            Diff("Rulebook version", left.RulebookVersion, right.RulebookVersion),
            Diff("Review policy", left.ReviewPolicyJson, right.ReviewPolicyJson),
            Diff("Output schema", left.OutputSchemaJson, right.OutputSchemaJson),
            Diff("Knowledge sources", left.KnowledgeSourcesJson, right.KnowledgeSourcesJson),
        };

        var fromLines = left.PromptText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var toLines = right.PromptText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var added = toLines.Except(fromLines, StringComparer.Ordinal).Count();
        var removed = fromLines.Except(toLines, StringComparer.Ordinal).Count();
        return new AiccBundleComparison(agentId, left.Number, right.Number, fields, added, removed, left.ReleaseNotes, right.ReleaseNotes);
    }

    public async Task<AiccReleaseBundle?> ResolveBundleAsync(string agentId, string environment, CancellationToken ct)
    {
        var pointer = await db.AiccEnvironmentPointers.AsNoTracking()
            .FirstOrDefaultAsync(p => p.AgentId == agentId && p.Environment == environment, ct);
        if (pointer is null) return null;
        return await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == pointer.BundleId, ct);
    }

    // internals

    /// <summary>Moves (or creates) one pointer inside the caller's unit of work; the old target becomes the rollback target.</summary>
    private async Task<AiccEnvironmentPointer> SetPointerAsync(string agentId, string environment, string bundleId, AiccActor actor, CancellationToken ct)
    {
        var pointer = await db.AiccEnvironmentPointers.FirstOrDefaultAsync(p => p.AgentId == agentId && p.Environment == environment, ct);
        var now = DateTimeOffset.UtcNow;
        if (pointer is null)
        {
            pointer = new AiccEnvironmentPointer
            {
                Id = Guid.NewGuid().ToString("N"), AgentId = agentId, Environment = environment, BundleId = bundleId,
                UpdatedBy = actor.Id, UpdatedAt = now, Version = 1,
            };
            db.AiccEnvironmentPointers.Add(pointer);
        }
        else if (pointer.BundleId != bundleId)
        {
            pointer.PreviousBundleId = pointer.BundleId;
            pointer.BundleId = bundleId;
            pointer.UpdatedBy = actor.Id;
            pointer.UpdatedAt = now;
            pointer.Version++;
        }

        return pointer;
    }

    public static string ComputeContentHash(AiccReleaseBundle b)
        => AiccHash.Sha256Hex(string.Join('\u001f',
            b.AgentId, b.ModelConfigJson, b.PromptText, b.RulebookVersion ?? "", b.ReviewPolicyJson, b.OutputSchemaJson, b.KnowledgeSourcesJson));

    private static AiccBundleFieldDiff Diff(string field, string? before, string? after)
        => new(field, !string.Equals(before ?? "", after ?? "", StringComparison.Ordinal), before, after);

    private static AiccAgentView ToView(AiccAgent a, int bundleCount, IReadOnlyList<AiccEnvironmentPointer> pointers, IReadOnlyDictionary<string, AiccReleaseBundle> bundles)
    {
        var missing = JsonSupport.Deserialize(a.MissingDependenciesJson, new List<string>());
        var views = pointers
            .Where(p => bundles.ContainsKey(p.BundleId))
            .OrderBy(p => Array.IndexOf(AiccEnvironments.All, p.Environment))
            .Select(p => ToPointerView(p, bundles[p.BundleId])).ToList();
        return new AiccAgentView(a.Id, a.AgentType, a.Skill, a.DisplayName, a.Activation, a.RuntimeBinding, missing, a.Description, bundleCount, views);
    }

    private static AiccPointerView ToPointerView(AiccEnvironmentPointer p, AiccReleaseBundle bundle)
        => new(p.Environment, p.BundleId, bundle.Number, bundle.Label, p.PreviousBundleId, p.UpdatedBy, p.UpdatedAt);

    private static AiccBundleView ToBundleView(AiccReleaseBundle b, IReadOnlyList<AiccEnvironmentPointer> pointers)
    {
        var status = b.IsRetired ? "retired"
            : pointers.Any(p => p.BundleId == b.Id && p.Environment == AiccEnvironments.Production) ? AiccEnvironments.Production
            : pointers.Any(p => p.BundleId == b.Id && p.Environment == AiccEnvironments.Staging) ? AiccEnvironments.Staging
            : AiccEnvironments.Draft;
        return new AiccBundleView(b.Id, b.AgentId, b.Number, b.Label, b.PromptVersion, b.RulebookVersion, b.ReleaseNotes,
            b.ContentHash, b.IsRetired, b.CreatedBy, b.CreatedAt, status);
    }
}
