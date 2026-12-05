using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>
/// Shared engine of the Reading and Listening dynamic review roles that need a model: the blind solver (R4) and the question-only solver (R9).
/// They run ONLY inside a review of a Reading or Listening asset (the review service refuses to plan a review whose dynamic role has no runner), never
/// from a screen of their own, and never while the matching factory is PLANNED and has nothing to review. Every call goes through
/// <see cref="IAiccModelCaller"/> (grounded, provider-pinned, ledgered, refused when a switch is off or the daily limit is reached). The provider and model
/// come from the bundle's review policy: <c>reviewers.&lt;role&gt;.{provider, model, effort, fallback}</c>. Each call stores its exact input and output as a
/// reviewer snapshot for the Super Admin audit (SIGN-04).
/// NO EXPERT-CONTENT TEST HAS BEEN VALIDATED for these roles: the owner's Reading and Listening rulebooks, blueprints and exemplar exams are PENDING SOURCE.
/// </summary>
public abstract class AiccFdSolverRunnerBase(LearnerDbContext db, IAiccModelCaller caller, ILogger logger) : IAiccDynamicRoleRunner
{
    // FallbackFrom = the provider of the first hop when this hop is its fallback (A-01: recorded in the ledger).
    private sealed record Hop(string Provider, string Model, string? Effort, string? FallbackFrom = null);

    private sealed record Answer(string Completion, string Provider, string Model);

    public abstract string Role { get; }

    public bool AppliesTo(string skill) => skill is AiccSkills.Reading or AiccSkills.Listening;

    protected abstract string BuildPrompt(string skill, AiccFdSolvePart part);

    protected abstract AiccFdCompareResult Compare(AiccFdSolvePart part, IReadOnlyList<AiccFdAnswer> answers, IReadOnlyList<KeyValuePair<string, string>> lines, string? provider, string? model);

    private static AiccDynamicRoleResult Fail(string message) => new(false, null, null, new List<AiccFindingDraft>(), message);

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    public async Task<AiccDynamicRoleResult> RunAsync(AiccDynamicRoleContext context, CancellationToken ct)
    {
        var skill = context.Asset.Skill;
        var set = AiccFdSolver.BuildSet(skill, context.Version.ContentJson);
        if (set is null || set.Parts.Count == 0)
            return Fail($"The {AiccRoles.Label(Role)} reads the neutral {skill} exam schema ({(skill == AiccSkills.Reading ? AiccFdConstants.ReadingSchemaVersion : AiccFdConstants.ListeningSchemaVersion)}), and this asset is not in it, so it cannot run. No expert-content test is validated for this role (PENDING SOURCE).");

        var (hops, resolveError) = await ResolveChainAsync(context, ct);
        if (resolveError is not null) return Fail(resolveError);

        var lines = AiccAssetText.Flatten(context.Version.ContentJson);
        var maxChars = Tunables.AiccFdSolverMaxInputChars.Value;
        var findings = new List<AiccFindingDraft>();
        var failures = new List<string>();
        string? servedProvider = null;
        string? servedModel = null;
        var call = 0;

        foreach (var part in set.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var prompt = BuildPrompt(skill, part);
            if (prompt.Length > maxChars)
            {
                failures.Add($"Part {part.Code} is too long to send ({prompt.Length} characters; the limit is {maxChars}).");
                continue;
            }

            string? lastError = null;
            AiccFdCompareResult? compared = null;
            foreach (var hop in hops)
            {
                try
                {
                    var first = await AskAsync(context, hop, part, prompt, ++call, ct);
                    var parsed = AiccFdSolver.ParseAnswers(first.Completion);
                    var used = first;
                    if (!parsed.Ok)
                    {
                        // One bounded repair attempt, then a clear failure (a reply that is prose is never treated as data).
                        var repair = prompt + "\n\n" + AiccFdSolver.RepairInstruction + "\n\nYour previous reply:\n" + Clip(first.Completion, 4000);
                        used = await AskAsync(context, hop, part, repair, ++call, ct);
                        parsed = AiccFdSolver.ParseAnswers(used.Completion);
                    }

                    if (!parsed.Ok)
                    {
                        lastError = parsed.Error;
                        continue;
                    }

                    compared = Compare(part, parsed.Answers, lines, used.Provider, used.Model);
                    servedProvider ??= used.Provider;
                    servedModel ??= used.Model;
                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex is ApiException api ? api.Message : $"{ex.GetType().Name}: {Clip(ex.Message, 200)}";
                    logger.LogWarning(ex, "AI Command Centre {Role} on {Provider} failed for part {Part}.", Role, hop.Provider, part.Code);
                }
            }

            if (compared is null)
            {
                failures.Add($"Part {part.Code}: {lastError ?? "no reviewer answered"}");
                continue;
            }

            if (compared.Unanswered > 0)
            {
                failures.Add($"Part {part.Code}: the solver left {compared.Unanswered} item(s) unanswered, so this is not a complete {AiccRoles.Label(Role)} run.");
                continue;
            }

            findings.AddRange(compared.Findings);
        }

        // A partial run is a missing role: the review is degraded and can never be a PASS.
        return failures.Count > 0
            ? new AiccDynamicRoleResult(false, servedProvider, servedModel, new List<AiccFindingDraft>(), string.Join(" ", failures))
            : new AiccDynamicRoleResult(true, servedProvider, servedModel, findings, null);
    }

    private async Task<(List<Hop> Hops, string? Error)> ResolveChainAsync(AiccDynamicRoleContext context, CancellationToken ct)
    {
        string? bundleId = null;
        try
        {
            using var doc = JsonDocument.Parse(context.Run.RequiredRolesJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("bundleId", out var idElement) && idElement.ValueKind == JsonValueKind.String)
                bundleId = idElement.GetString();
        }
        catch (JsonException)
        {
            // An unreadable roles blob means the bundle cannot be found; reported below.
        }

        if (bundleId is null) return (new List<Hop>(), "The review run does not say which bundle it was queued with.");
        var policy = await db.AiccReleaseBundles.AsNoTracking().Where(x => x.Id == bundleId).Select(x => x.ReviewPolicyJson).FirstOrDefaultAsync(ct);
        if (policy is null) return (new List<Hop>(), "The bundle this review was queued with no longer exists.");

        var hops = ParseHops(policy, Role);
        if (hops.Count == 0)
            return (hops, $"The bundle's review policy has no reviewer for the role '{Role}'. Add reviewers.{Role} with a provider, model and effort to the policy in a new bundle.");
        return (hops, null);
    }

    private static string? Str(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<Hop> ParseHops(string policyJson, string role)
    {
        var hops = new List<Hop>();
        try
        {
            using var doc = JsonDocument.Parse(policyJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("reviewers", out var reviewers) || reviewers.ValueKind != JsonValueKind.Object
                || !reviewers.TryGetProperty(role, out var node))
                return hops;

            for (var depth = 0; depth <= 2 && node.ValueKind == JsonValueKind.Object; depth++)
            {
                var provider = Str(node, "provider");
                var model = Str(node, "model");
                var effort = Str(node, "effort");
                if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model)) break;
                hops.Add(new Hop(provider.Trim(), model.Trim(), string.IsNullOrWhiteSpace(effort) ? null : effort.Trim(), hops.Count == 0 ? null : hops[0].Provider));
                // A-01 (owner brief 5 Dec 2026): the fallback hop is used only while the admin allows provider fallback.
                if (!Tunables.AiccAllowProviderFallback.Value || !node.TryGetProperty("fallback", out var next)) break;
                node = next;
            }
        }
        catch (JsonException)
        {
            // An unreadable policy yields no hops; the caller reports that no reviewer is configured.
        }

        return hops;
    }

    /// <summary>One physical solver call: its exact input and output are stored for the Super Admin, and one ledger row is written by the model caller.</summary>
    private async Task<Answer> AskAsync(AiccDynamicRoleContext context, Hop hop, AiccFdSolvePart part, string userInput, int callNumber, CancellationToken ct)
    {
        var inputText = $"[{Role} / {context.Asset.Skill} part {part.Code}]\n{userInput}";
        var snapshot = new AiccReviewerInputSnapshot
        {
            Id = Guid.NewGuid().ToString("N"), ReviewRunId = context.Run.Id, Role = Role, Provider = hop.Provider, Model = hop.Model, ReasoningEffort = hop.Effort,
            InputText = inputText, InputHash = AiccHash.Sha256Hex(inputText), Status = "running", CreatedAt = AiccHash.NowMicros(),
        };
        db.AiccReviewerInputSnapshots.Add(snapshot);
        await db.SaveChangesAsync(ct);

        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await caller.CallAsync(new AiccModelCallRequest(
                AiccPurposes.Review, context.AgentId, context.Asset.Skill, context.Asset.Profession, null, null, Role, hop.Provider, hop.Model, hop.Effort,
                userInput, context.ActorId, $"{context.Run.Id}:{Role}:{part.Code}", AssetVersionId: context.Version.Id, CallNumber: callNumber,
                FallbackFrom: hop.FallbackFrom), ct);
            snapshot.Status = "ok";
            snapshot.OutputText = result.Completion;
            snapshot.LatencyMs = result.LatencyMs;
            snapshot.LedgerEntryId = result.LedgerEntryId;
            snapshot.Provider = result.Provider;
            snapshot.Model = result.Model;
            await db.SaveChangesAsync(ct);
            await TagLedgerAsync(result.LedgerEntryId, context.Run.Id);
            return new Answer(result.Completion, result.Provider, result.Model);
        }
        catch (Exception ex)
        {
            snapshot.Status = "error";
            snapshot.ErrorMessage = Clip(ex is OperationCanceledException ? "The solver did not answer in time." : ex.Message, 1000);
            snapshot.LatencyMs = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception inner)
            {
                logger.LogWarning(inner, "Could not record the failed {Role} call snapshot.", Role);
            }

            throw;
        }
    }

    /// <summary>The model caller does not know the review run, so the ledger row is tagged with it afterwards: the run's cost and the reviewer grouping then include this call.</summary>
    private async Task TagLedgerAsync(string ledgerEntryId, string runId)
    {
        try
        {
            await db.AiccLedgerEntries.Where(l => l.Id == ledgerEntryId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ReviewRunId, runId), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not attach ledger entry {Entry} to review run {Run}.", ledgerEntryId, runId);
        }
    }
}

/// <summary>R4: answers every question from the source WITHOUT the key, with a supporting quotation, then compares with the key (READ-04).</summary>
public sealed class AiccFdBlindSolverRunner(LearnerDbContext db, IAiccModelCaller caller, ILogger<AiccFdBlindSolverRunner> logger)
    : AiccFdSolverRunnerBase(db, caller, logger)
{
    public override string Role => AiccRoles.BlindSolver;

    protected override string BuildPrompt(string skill, AiccFdSolvePart part) => AiccFdSolver.BuildBlindPrompt(skill, part);

    protected override AiccFdCompareResult Compare(AiccFdSolvePart part, IReadOnlyList<AiccFdAnswer> answers, IReadOnlyList<KeyValuePair<string, string>> lines, string? provider, string? model)
        => AiccFdSolver.CompareBlind(part, answers, lines, Role, provider, model);
}

/// <summary>R9: answers from the question and options alone, WITHOUT the source, to expose stem and option leakage (READ-05).</summary>
public sealed class AiccFdQuestionOnlyRunner(LearnerDbContext db, IAiccModelCaller caller, ILogger<AiccFdQuestionOnlyRunner> logger)
    : AiccFdSolverRunnerBase(db, caller, logger)
{
    public override string Role => AiccRoles.QuestionOnly;

    protected override string BuildPrompt(string skill, AiccFdSolvePart part) => AiccFdSolver.BuildQuestionOnlyPrompt(skill, part);

    protected override AiccFdCompareResult Compare(AiccFdSolvePart part, IReadOnlyList<AiccFdAnswer> answers, IReadOnlyList<KeyValuePair<string, string>> lines, string? provider, string? model)
        => AiccFdSolver.CompareQuestionOnly(part, answers, lines, Role, provider, model, Tunables.AiccFdQuestionOnlyMinConfidence.Value,
            new AiccFdLeakSettings(Tunables.AiccFdLeakLongestMarginPercent.Value, Tunables.AiccFdLeakPositionRun.Value));
}
