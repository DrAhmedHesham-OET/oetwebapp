using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccFindingView(
    string Id, string ReviewRunId, string AssetVersionId, string ReviewerRole, string? Provider, string? Model, string Severity, string Category,
    string LocationSpan, string EvidenceQuote, string? SourceRef, string? RuleId, string Explanation, string? SuggestedFix, double Confidence,
    bool QuoteVerified, string Status, string? DuplicateOfId, DateTimeOffset CreatedAt);

public sealed record AiccReviewRunView(
    string Id, string AssetVersionId, string Profile, int Round, string Status, string? Result, bool Degraded, string? DegradedReason,
    IReadOnlyList<string> RequiredRoles, string? ReportJson, string StartedBy, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt);

public sealed record AiccSnapshotView(
    string Id, string ReviewRunId, string Role, string Provider, string Model, string? ReasoningEffort, string InputText, string InputHash,
    string? OutputText, string Status, string? ErrorMessage, int LatencyMs, DateTimeOffset CreatedAt);

public sealed record AiccReviewDetail(IReadOnlyList<AiccReviewRunView> Runs, IReadOnlyList<AiccFindingView> Findings, IReadOnlyList<AiccSnapshotView>? Snapshots);

public sealed record AiccInboxItem(string AssetId, string Title, string Skill, string VersionId, int VersionNumber, string Status, int Critical, int High, int Medium, int Low);

public sealed record AiccValidationOutcome(string Status, int Issues, IReadOnlyList<AiccFindingView> Findings);

/// <summary>Validators, independent multi-review, finding adjudication and the review inbox (spec section 05, QA-01 to QA-07).</summary>
public interface IAiccReviewService
{
    Task<AiccValidationOutcome> ValidateAsync(string versionId, AiccActor actor, CancellationToken ct);
    Task<AiccReviewRunView> StartReviewAsync(string versionId, string profile, string? bundleId, AiccActor actor, CancellationToken ct);

    /// <summary>Stops the queued or running review of a version that is IN REVIEW (for example one orphaned by a restart of the worker) and returns the version to
    /// CODE VALIDATED, so a review can be started again at once. The stopped run is kept, marked as stopped by the person and the reason; nothing it might still
    /// produce is saved. Needs the Content Editor role.</summary>
    Task<AiccReviewRunView> StopReviewAsync(string versionId, string? reason, AiccActor actor, CancellationToken ct);

    Task<AiccReviewDetail> GetReviewsAsync(string versionId, bool includeSnapshots, CancellationToken ct);
    Task<AiccFindingView> AdjudicateAsync(string findingId, string decision, string reason, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccInboxItem>> InboxAsync(CancellationToken ct);

    /// <summary>Worker entry: stops stuck runs, then claims and executes the oldest queued run. True when a run was handled.</summary>
    Task<bool> ProcessNextQueuedAsync(CancellationToken ct);
}

public sealed class AiccReviewService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccAssetService assets,
    IAiccLedgerService ledger,
    IAiccSpendGuard spend,
    IAiGatewayService gateway,
    IEnumerable<IAiccDynamicRoleRunner> dynamicRunners,
    IEnumerable<IAiccAssetValidator> validators,
    ILogger<AiccReviewService> logger) : IAiccReviewService
{
    private const string ValidatorsProfile = "validators";
    private const int MaxAssetChars = 150_000;
    private const int ReviewerMaxTokens = 16_000;

    /// <summary>Thinking tokens count against max_tokens, and a small cap once truncated graded JSON; give extended thinking the same room grading gets.</summary>
    private const int ThinkingMaxTokens = 64_000;

    private sealed record ReviewerCfg(string Provider, string Model, string? Effort, ReviewerCfg? Fallback);

    private sealed record RoleOutcome(string Role, string? Provider, string? Model, bool Ok, IReadOnlyList<AiccFindingDraft> Drafts, string? Error);

    // ── Validators (QA-01, QA-02) ───────────────────────────────────────────

    public async Task<AiccValidationOutcome> ValidateAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Validating a version needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
            if (version.Status != AiccAssetStatuses.Draft)
                throw ApiException.Conflict("aicc_validate_state", $"Only a draft version can be validated; this one is {version.Status}.");
            if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
                throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
            var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);

            var system = AiccActor.System();
            var why = $"Validation requested by {actor.Name}";
            var now = AiccHash.NowMicros();
            var run = new AiccReviewRun
            {
                Id = Guid.NewGuid().ToString("N"), AssetVersionId = versionId, Profile = ValidatorsProfile, Round = 0, Status = "running",
                RequiredRolesJson = JsonSupport.Serialize(new[] { AiccRoles.CodeValidator }), StartedBy = actor.Id, StartedAt = now,
            };
            db.AiccReviewRuns.Add(run);
            await db.SaveChangesAsync(ct);

            await assets.TransitionAsync(versionId, AiccAssetStatuses.Generated, system, why, ct);

            var issues = new List<AiccValidationIssue>();
            var schema = AiccCodeValidators.Schema(version.ContentJson);
            issues.AddRange(schema);
            var finalStatus = AiccAssetStatuses.SchemaValidated;
            if (schema.Any(i => IsBlocking(i.Severity)))
            {
                finalStatus = AiccAssetStatuses.Blocked;
            }
            else
            {
                await assets.TransitionAsync(versionId, AiccAssetStatuses.SchemaValidated, system, why, ct);
                var code = new List<AiccValidationIssue>(AiccCodeValidators.Code(version.ContentJson));
                foreach (var validator in validators.Where(v => v.Handles(asset.Skill, asset.AssetType)))
                    code.AddRange(validator.Validate(asset, version.ContentJson));
                issues.AddRange(code);
                finalStatus = code.Any(i => IsBlocking(i.Severity)) ? AiccAssetStatuses.Blocked : AiccAssetStatuses.CodeValidated;
            }

            await assets.TransitionAsync(versionId, finalStatus, system, why, ct);

            var findings = new List<AiccFinding>();
            foreach (var issue in issues)
            {
                findings.Add(new AiccFinding
                {
                    Id = Guid.NewGuid().ToString("N"), ReviewRunId = run.Id, AssetVersionId = versionId, ReviewerRole = AiccRoles.CodeValidator,
                    Severity = issue.Severity, Category = issue.Category, LocationSpan = Clip(issue.Anchor, 256), EvidenceQuote = issue.Quote,
                    Explanation = issue.Explanation, Confidence = 1, QuoteVerified = true, Status = AiccFindingStatuses.Open, CreatedAt = now,
                });
            }

            db.AiccFindings.AddRange(findings);
            run.Status = "completed";
            run.Result = finalStatus;
            run.CompletedAt = now;
            run.ReportJson = JsonSupport.Serialize(new
            {
                validators = new[] { "schema", "placeholder_text", "duplicate_ids" }.Concat(validators.Where(v => v.Handles(asset.Skill, asset.AssetType)).Select(v => v.Name)),
                issues = issues.Count,
            });
            await audit.AppendAsync(actor, "version.validated", "asset_version", versionId, null, new { finalStatus, issues = issues.Count }, null, ct);
            await db.SaveChangesAsync(ct);
            return new AiccValidationOutcome(finalStatus, issues.Count, findings.Select(ToFindingView).ToList());
        }, ct);
    }

    private static bool IsBlocking(string severity) => severity is AiccSeverities.Critical or AiccSeverities.High;

    // ── Review start (QA-03) ────────────────────────────────────────────────

    public async Task<AiccReviewRunView> StartReviewAsync(string versionId, string profile, string? bundleId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman) throw ApiException.Forbidden("aicc_forbidden", "A review is started by a person.");
        if (!Tunables.AiccReviewEnabled.Value)
            throw ApiException.Conflict("aicc_review_disabled",
                "Model reviews are switched off. Turn on 'Run independent model reviews' (and allow a provider) on the Tunables page when you want them.");

        return await tx.RunAsync(async () =>
        {
            var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
            var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
            if (version.Status != AiccAssetStatuses.CodeValidated)
                throw ApiException.Conflict("aicc_review_state", $"Only a version that passed the validators can be reviewed; this one is {version.Status}.");

            var plan = AiccReviewPolicies.PlanFor(profile, asset.Skill);
            var missingDynamic = plan.DynamicRoles.Where(r => !dynamicRunners.Any(x => x.Role == r && x.AppliesTo(asset.Skill))).ToList();
            if (missingDynamic.Count > 0)
                throw ApiException.Conflict("aicc_dynamic_roles_missing",
                    $"A {profile} review of {asset.Skill} content also needs {string.Join(", ", missingDynamic.Select(AiccRoles.Label))}, which do not exist yet, so it could only end degraded. Use the Light profile until they are built.");
            RequireGroundingFields(asset.Skill, version.ContentJson);
            if (asset.Skill == AiccSkills.Writing && !Tunables.AiccWritingPaidCallsAllowed.Value)
                throw ApiException.Conflict("aicc_writing_paid_off",
                    "Paid model reviews of Writing content are off (the $0 Writing rule). Turn on 'Allow paid provider calls for Writing content' only if you decide to.");

            var bundle = await ResolveBundleAsync(asset, version, bundleId, ct);
            var (reviewers, policyLoops) = ParsePolicy(bundle.ReviewPolicyJson);
            var allowed = AllowedProviders();
            // Every role the plan runs (model reviewers and dynamic roles that call a model) needs its own provider and model in the policy.
            foreach (var role in plan.AllRoles)
            {
                if (!reviewers.TryGetValue(role, out var cfg))
                    throw ApiException.Conflict("aicc_no_reviewer", $"Bundle {bundle.Number}'s review policy has no reviewer for the role '{role}'. Add it to the policy in a new bundle.");
                foreach (var c in Chain(cfg))
                {
                    if (!allowed.Contains(c.Provider.ToLowerInvariant()))
                        throw ApiException.Conflict("aicc_provider_not_allowed",
                            $"The provider '{c.Provider}' for role '{role}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
                }
            }

            if (plan.MinProviders > 1 && plan.AllRoles.Select(anyRole => reviewers[anyRole].Provider.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Count() < plan.MinProviders)
                throw ApiException.Conflict("aicc_providers_not_diverse",
                    $"A {profile} review needs reviewers on at least {plan.MinProviders} different providers; this bundle's review policy uses fewer. Add a second provider to the policy in a new bundle.");

            // Prove the reviewers can be grounded in an approved rulebook before anything is queued or paid for.
            var ground = BuildGrounding(asset, version);
            try
            {
                gateway.BuildGroundedPrompt(new AiGroundingContext { Kind = ground.Kind, Profession = ground.Profession, LetterType = ground.LetterType, CardType = ground.CardType, Task = AiTaskMode.ReviewContent });
            }
            catch (Exception ex) when (ex is RulebookNotFoundException or PromptNotGroundedException)
            {
                throw ApiException.Conflict("aicc_no_rulebook", $"No approved rulebook can ground a {asset.Skill} review for {ground.Profession}: {ex.Message}");
            }

            var round = await RoundForAsync(version, ct);
            var now = AiccHash.NowMicros();
            var run = new AiccReviewRun
            {
                Id = Guid.NewGuid().ToString("N"), AssetVersionId = versionId, Profile = profile, Round = round, Status = "queued",
                RequiredRolesJson = JsonSupport.Serialize(new { roles = plan.AllRoles, bundleId = bundle.Id, loops = policyLoops }),
                StartedBy = actor.Id, StartedAt = now,
            };
            db.AiccReviewRuns.Add(run);
            await assets.TransitionAsync(versionId, AiccAssetStatuses.InReview, AiccActor.System(), $"Review requested by {actor.Name}", ct);
            await audit.AppendAsync(actor, "review.queued", "review_run", run.Id, null, new { versionId, profile, round, bundleId = bundle.Id, roles = plan.AllRoles }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToRunView(run);
        }, ct);
    }

    // ── Stop a review (22 Nov 2026) ─────────────────────────────────────────

    public async Task<AiccReviewRunView> StopReviewAsync(string versionId, string? reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman || !actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Stopping a review needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
            if (version.Status != AiccAssetStatuses.InReview)
                throw ApiException.Conflict("aicc_stop_state", $"Only a version that is in review can have its review stopped; this one is {version.Status}.");
            var run = await db.AiccReviewRuns
                          .Where(r => r.AssetVersionId == versionId && r.Profile != ValidatorsProfile && (r.Status == "queued" || r.Status == "running"))
                          .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct)
                      ?? throw ApiException.Conflict("aicc_stop_no_run", "No queued or running review was found for this version, so there is nothing to stop.");

            var why = string.IsNullOrWhiteSpace(reason) ? "no reason given" : Clip(reason.Trim(), 200);
            var previous = run.Status;
            // A run a person stopped is "failed" with NO result (a run the reaper or an error ended carries the BLOCKED result), so the review rounds can leave it
            // out: a review that never produced anything does not use up a correction loop.
            run.Status = "failed";
            run.Result = null;
            run.Degraded = true;
            run.DegradedReason = Clip($"Stopped by {actor.Name}: {why}", 512);
            run.CompletedAt = AiccHash.NowMicros();
            await assets.TransitionAsync(versionId, AiccAssetStatuses.CodeValidated, AiccActor.System(), $"Review stopped by {actor.Name}: {why}", ct);
            await audit.AppendAsync(actor, "review.stopped", "review_run", run.Id, new { status = previous }, new { status = run.Status, versionStatus = AiccAssetStatuses.CodeValidated }, why, ct);
            await db.SaveChangesAsync(ct);
            return ToRunView(run);
        }, ct);
    }

    private static HashSet<string> AllowedProviders()
        => Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);

    private static void RequireGroundingFields(string skill, string contentJson)
    {
        var field = skill == AiccSkills.Writing ? "letterType" : skill == AiccSkills.Speaking ? "cardType" : null;
        if (field is null) return;
        if (string.IsNullOrWhiteSpace(AiccJson.GetString(contentJson, field)))
            throw ApiException.Validation("aicc_grounding_field_missing",
                $"A {skill} asset must carry a '{field}' at the top level of its content so the reviewers are grounded in the right rules.");
    }

    private static IEnumerable<ReviewerCfg> Chain(ReviewerCfg cfg)
    {
        for (var c = cfg; c is not null; c = c.Fallback) yield return c;
    }

    private async Task<AiccReleaseBundle> ResolveBundleAsync(AiccAsset asset, AiccAssetVersion version, string? bundleId, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(bundleId) ? version.SourceBundleId : bundleId;
        if (!string.IsNullOrWhiteSpace(id))
        {
            return await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct)
                   ?? throw ApiException.NotFound("aicc_bundle_not_found", "That bundle does not exist.");
        }

        var agentId = asset.Skill switch
        {
            AiccSkills.Writing => AiccAgentTypes.WritingGenerator,
            AiccSkills.Speaking => AiccAgentTypes.SpeakingFactory,
            AiccSkills.Reading => AiccAgentTypes.ReadingFactory,
            _ => AiccAgentTypes.ListeningFactory,
        };
        var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == agentId).ToListAsync(ct);
        var pointer = pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Staging) ?? pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Draft);
        if (pointer is null)
            throw ApiException.Conflict("aicc_no_review_policy", $"There is no bundle with a review policy for {agentId}. Create a draft bundle first, or pass a bundle id.");
        return await db.AiccReleaseBundles.AsNoTracking().FirstAsync(b => b.Id == pointer.BundleId, ct);
    }

    private static (Dictionary<string, ReviewerCfg> Reviewers, int? Loops) ParsePolicy(string reviewPolicyJson)
    {
        var reviewers = new Dictionary<string, ReviewerCfg>(StringComparer.Ordinal);
        int? loops = null;
        using var doc = JsonDocument.Parse(reviewPolicyJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return (reviewers, loops);
        if (root.TryGetProperty("correctionLoops", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var n) && n is >= 0 and <= 3) loops = n;
        if (root.TryGetProperty("reviewers", out var r) && r.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in r.EnumerateObject())
            {
                var cfg = ParseCfg(prop.Value, 0);
                if (cfg is not null) reviewers[prop.Name] = cfg;
            }
        }

        return (reviewers, loops);
    }

    private static ReviewerCfg? ParseCfg(JsonElement el, int depth)
    {
        if (el.ValueKind != JsonValueKind.Object || depth > 2) return null;
        var provider = el.TryGetProperty("provider", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        var model = el.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model)) return null;
        var effort = el.TryGetProperty("effort", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var fallback = el.TryGetProperty("fallback", out var f) ? ParseCfg(f, depth + 1) : null;
        return new ReviewerCfg(provider.Trim(), model.Trim(), string.IsNullOrWhiteSpace(effort) ? null : effort.Trim(), fallback);
    }

    /// <summary>1 for the first review of a lineage; each later version of the same asset that was reviewed adds one (the correction loops).</summary>
    private async Task<int> RoundForAsync(AiccAssetVersion version, CancellationToken ct)
    {
        var ids = new List<string> { version.Id };
        var parent = version.ParentVersionId;
        for (var i = 0; i < 20 && parent is not null; i++)
        {
            ids.Add(parent);
            var p = parent;
            parent = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == p).Select(v => v.ParentVersionId).FirstOrDefaultAsync(ct);
        }

        // A review a person stopped before it produced anything (failed, no result) does not use up a correction loop.
        var reviewed = await db.AiccReviewRuns.AsNoTracking()
            .CountAsync(r => ids.Contains(r.AssetVersionId) && r.Profile != ValidatorsProfile && !(r.Status == "failed" && r.Result == null), ct);
        return reviewed + 1;
    }

    // ── Worker side (QA-03, QA-05, QA-06) ───────────────────────────────────

    public async Task<bool> ProcessNextQueuedAsync(CancellationToken ct)
    {
        await ReapStaleAsync(ct);
        var id = await db.AiccReviewRuns.AsNoTracking().Where(r => r.Status == "queued").OrderBy(r => r.StartedAt).Select(r => r.Id).FirstOrDefaultAsync(ct);
        if (id is null) return false;

        var now = AiccHash.NowMicros();
        var claimed = await db.AiccReviewRuns.Where(r => r.Id == id && r.Status == "queued")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running").SetProperty(r => r.StartedAt, now), ct);
        if (claimed == 0) return true;

        try
        {
            await ExecuteRunAsync(id, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI Command Centre review run {RunId} failed.", id);
            await FailRunAsync(id, $"The review run failed ({ex.GetType().Name}).");
        }

        return true;
    }

    private async Task ReapStaleAsync(CancellationToken ct)
    {
        var cutoff = AiccHash.NowMicros().AddMinutes(-Tunables.AiccReviewStaleMinutes.Value);
        var stale = await db.AiccReviewRuns.AsNoTracking().Where(r => r.Status == "running" && r.StartedAt < cutoff).Select(r => r.Id).Take(5).ToListAsync(ct);
        foreach (var id in stale) await FailRunAsync(id, "The review run did not finish in time and was stopped.");
    }

    private async Task FailRunAsync(string runId, string message)
    {
        try
        {
            db.ChangeTracker.Clear();
            var none = CancellationToken.None;
            await tx.RunAsync(async () =>
            {
                var run = await db.AiccReviewRuns.FirstOrDefaultAsync(r => r.Id == runId, none);
                if (run is null || run.Status is "completed" or "failed") return;
                run.Status = "failed";
                run.Result = AiccAssetStatuses.Blocked;
                run.Degraded = true;
                run.DegradedReason = Clip(message, 512);
                run.CompletedAt = AiccHash.NowMicros();
                var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == run.AssetVersionId, none);
                if (version is not null && version.Status == AiccAssetStatuses.InReview)
                    await assets.TransitionAsync(version.Id, AiccAssetStatuses.Blocked, AiccActor.System(), message, none);
                await audit.AppendAsync(AiccActor.System(), "review.failed", "review_run", runId, null, new { message }, message, none);
                await db.SaveChangesAsync(none);
            }, none);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not record the failure of AI Command Centre review run {RunId}.", runId);
        }
    }

    private async Task ExecuteRunAsync(string runId, CancellationToken ct)
    {
        var run = await db.AiccReviewRuns.FirstAsync(r => r.Id == runId, ct);
        var version = await db.AiccAssetVersions.FirstAsync(v => v.Id == run.AssetVersionId, ct);
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var plan = AiccReviewPolicies.PlanFor(run.Profile, asset.Skill);
        if (version.Status != AiccAssetStatuses.InReview)
        {
            await FailRunAsync(runId, "The version is no longer in review, so this review was stopped before any provider call.");
            return;
        }

        string? bundleId = null;
        int? policyLoops = null;
        using (var doc = JsonDocument.Parse(run.RequiredRolesJson))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("bundleId", out var b) && b.ValueKind == JsonValueKind.String) bundleId = b.GetString();
                if (doc.RootElement.TryGetProperty("loops", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var n)) policyLoops = n;
            }
        }

        var bundle = await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bundleId, ct)
                     ?? throw new InvalidOperationException("The bundle this review was queued with no longer exists.");
        var (reviewers, _) = ParsePolicy(bundle.ReviewPolicyJson);

        // The switches may have been turned off, or a provider removed, since the review was queued.
        var allowedNow = AllowedProviders();
        var stillAllowed = Tunables.AiccReviewEnabled.Value
            && (asset.Skill != AiccSkills.Writing || Tunables.AiccWritingPaidCallsAllowed.Value)
            && plan.ModelRoles.All(needed => reviewers.TryGetValue(needed, out var neededCfg) && Chain(neededCfg).All(hop => allowedNow.Contains(hop.Provider.ToLowerInvariant())));
        if (!stillAllowed)
        {
            await FailRunAsync(runId, "Model reviews, the Writing paid-call switch or a provider was turned off after this review was queued.");
            return;
        }

        var lines = AiccAssetText.Flatten(version.ContentJson);
        var rendered = AiccAssetText.Render(lines);
        if (rendered.Length > MaxAssetChars)
        {
            await FailRunAsync(runId, "The asset is too large to review in one piece. Split it into smaller assets.");
            return;
        }

        var ground = BuildGrounding(asset, version);
        var outcomes = new List<RoleOutcome>();
        var callNo = 0;
        foreach (var role in plan.ModelRoles)
        {
            ct.ThrowIfCancellationRequested();
            if (!reviewers.TryGetValue(role, out var cfg))
            {
                outcomes.Add(new RoleOutcome(role, null, null, false, [], "The bundle has no reviewer for this role."));
                continue;
            }

            outcomes.Add(await RunRoleAsync(run, version, bundle.AgentId, asset.Skill, role, cfg, lines, rendered, ground, () => ++callNo, ct));
        }

        foreach (var dynamicRole in plan.DynamicRoles)
        {
            ct.ThrowIfCancellationRequested();
            var runner = dynamicRunners.FirstOrDefault(x => x.Role == dynamicRole && x.AppliesTo(asset.Skill));
            if (runner is null)
            {
                outcomes.Add(new RoleOutcome(dynamicRole, null, null, false, [], "No runner exists for this role yet."));
                continue;
            }

            try
            {
                var dyn = await runner.RunAsync(new AiccDynamicRoleContext(run, asset, version, bundle.AgentId, run.StartedBy), ct);
                outcomes.Add(new RoleOutcome(dynamicRole, dyn.Provider, dyn.Model, dyn.Ok, dyn.Findings, dyn.Error));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "AI Command Centre dynamic role {Role} failed.", dynamicRole);
                outcomes.Add(new RoleOutcome(dynamicRole, null, null, false, [], ex is ApiException api ? api.Message : $"{ex.GetType().Name}: {Clip(ex.Message, 200)}"));
            }
        }

        // A person (or the reaper) may have stopped this run while the reviewers were busy: then nothing from it, not even its findings, may be saved.
        await db.Entry(run).ReloadAsync(ct);
        if (run.Status != "running") return;

        var ok = outcomes.Where(o => o.Ok).ToList();
        var missing = AiccReviewPolicies.MissingRoles(plan, ok.Select(o => o.Role).ToList());
        var diversityLost = AiccReviewVerdicts.DiversityLost(plan, ok.Where(o => o.Provider is not null).Select(o => o.Provider!));
        var degraded = missing.Count > 0 || diversityLost;
        var reasons = new List<string>();
        if (missing.Count > 0) reasons.Add($"Required reviewer(s) did not complete: {string.Join(", ", missing.Select(AiccRoles.Label))}.");
        if (diversityLost) reasons.Add($"Fewer than {plan.MinProviders} different providers answered, so independence across providers was lost.");

        var drafts = ok.SelectMany(o => o.Drafts).ToList();
        var merged = AiccAdjudicator.Merge(drafts);
        var now = AiccHash.NowMicros();
        var ids = merged.Select(_ => Guid.NewGuid().ToString("N")).ToList();
        for (var i = 0; i < merged.Count; i++)
        {
            var d = merged[i].Draft;
            db.AiccFindings.Add(new AiccFinding
            {
                Id = ids[i], ReviewRunId = run.Id, AssetVersionId = version.Id, ReviewerRole = d.Role, Provider = d.Provider, Model = d.Model,
                Severity = d.Severity, Category = d.Category, LocationSpan = Clip(d.Anchor, 256), EvidenceQuote = d.Quote, SourceRef = d.SourceRef,
                RuleId = d.RuleId, Explanation = d.Explanation, SuggestedFix = d.SuggestedFix, Confidence = d.Confidence, QuoteVerified = d.QuoteVerified,
                Status = merged[i].DuplicateOfIndex is null ? AiccFindingStatuses.Open : AiccFindingStatuses.Duplicate,
                DuplicateOfId = merged[i].DuplicateOfIndex is int primary ? ids[primary] : null, CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(ct);

        var openSeverities = await db.AiccFindings.AsNoTracking()
            .Where(f => f.AssetVersionId == version.Id && f.Status == AiccFindingStatuses.Open).Select(f => f.Severity).ToListAsync(ct);
        var maxLoops = policyLoops ?? Tunables.AiccReviewMaxCorrectionLoops.Value;
        var verdict = AiccReviewVerdicts.Compute(openSeverities, degraded, run.Round, maxLoops, Tunables.AiccReviewMinorFindingsLimit.Value);
        reasons.AddRange(verdict.Reasons);

        var cost = await ledger.SumRunCostAsync(run.Id, ct);
        var reportJson = JsonSupport.Serialize(new
        {
            reasons,
            rolesCompleted = ok.Select(o => new { o.Role, o.Provider, o.Model }),
            rolesFailed = outcomes.Where(o => !o.Ok).Select(o => new { o.Role, o.Error }),
            rolesMissing = missing,
            providers = ok.Where(o => o.Provider is not null).Select(o => o.Provider).Distinct(),
            diversityLost,
            findings = drafts.Count,
            duplicatesMerged = merged.Count(m => m.DuplicateOfIndex is not null),
            severityDisagreements = merged.Count(m => m.DuplicateOfIndex is null && m.SeverityDisagreement),
            round = run.Round,
            maxLoops,
            estimatedCostUsd = cost,
        });
        var degradedReason = degraded ? Clip(string.Join(" ", reasons.Take(2)), 512) : null;
        await tx.RunAsync(async () =>
        {
            // The reaper or a person may have ended this run while the reviewers were busy: if so, nothing here may overwrite that.
            await db.Entry(run).ReloadAsync(ct);
            if (run.Status != "running") return;
            run.Status = "completed";
            run.Result = verdict.Status;
            run.Degraded = degraded;
            run.DegradedReason = degradedReason;
            run.CompletedAt = AiccHash.NowMicros();
            run.ReportJson = reportJson;
            // The transition joins this transaction and saves the run with it: either both happen or neither does. When the transition is
            // refused (the version is no longer in review) the transaction rolls back and the run is failed by the caller.
            await assets.TransitionAsync(version.Id, verdict.Status, AiccActor.System(), string.Join(" ", reasons.Take(2)), ct);
            await audit.AppendAsync(AiccActor.System(), "review.completed", "review_run", run.Id, null,
                new { versionId = version.Id, verdict.Status, degraded, run.Round, findings = drafts.Count }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    private sealed record Grounding(RuleKind Kind, ExamProfession Profession, string? LetterType, string? CardType);

    private static Grounding BuildGrounding(AiccAsset asset, AiccAssetVersion version)
    {
        var kind = asset.Skill switch
        {
            AiccSkills.Writing => RuleKind.Writing,
            AiccSkills.Speaking => RuleKind.Speaking,
            AiccSkills.Reading => RuleKind.Reading,
            _ => RuleKind.Listening,
        };
        var profession = ExamProfession.Medicine;
        if (!string.IsNullOrWhiteSpace(asset.Profession))
        {
            var key = asset.Profession.Replace(" ", "").Replace("-", "");
            var name = Enum.GetNames<ExamProfession>().FirstOrDefault(n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
            if (name is null)
                throw ApiException.Conflict("aicc_profession_unknown",
                    $"'{asset.Profession}' is not a profession the rulebooks know (for example Medicine, Nursing, Pharmacy, Physiotherapy, Dentistry). Correct the asset's profession.");
            profession = Enum.Parse<ExamProfession>(name);
        }
        return new Grounding(kind, profession, AiccJson.GetString(version.ContentJson, "letterType"), AiccJson.GetString(version.ContentJson, "cardType"));
    }

    private async Task<RoleOutcome> RunRoleAsync(
        AiccReviewRun run, AiccAssetVersion version, string agentId, string skill, string role, ReviewerCfg cfg,
        IReadOnlyList<KeyValuePair<string, string>> lines, string rendered, Grounding ground, Func<int> nextCall, CancellationToken ct)
    {
        string? lastError = null;
        foreach (var c in Chain(cfg))
        {
            try
            {
                var userInput = AiccReviewerPrompts.Build(role, skill, rendered);
                var first = await CallProviderAsync(run, version, agentId, role, c, ground, userInput, nextCall(), ct);
                var parsed = AiccFindingParser.Parse(first.Completion);
                if (!parsed.Ok)
                {
                    // MODEL-03: one bounded repair attempt, then a clear failure (never prose treated as data).
                    var repairInput = userInput + "\n\n" + AiccReviewerPrompts.RepairInstruction + "\n\nYour previous reply:\n" + Clip(first.Completion, 4000);
                    var second = await CallProviderAsync(run, version, agentId, role, c, ground, repairInput, nextCall(), ct);
                    parsed = AiccFindingParser.Parse(second.Completion);
                    first = second;
                }

                if (!parsed.Ok)
                {
                    lastError = parsed.Error;
                    continue;
                }

                var drafts = parsed.Findings.Select(f => new AiccFindingDraft(
                    role, first.Provider, first.Model, f.Severity, f.Category, f.Anchor, f.Quote, f.SourceRef, f.RuleId, f.Explanation, f.SuggestedFix,
                    f.Confidence, AiccQuoteVerifier.Verify(lines, f.Anchor, f.Quote))).ToList();
                return new RoleOutcome(role, first.Provider, first.Model, true, drafts, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex is ApiException api ? api.Message : $"{ex.GetType().Name}: {Clip(ex.Message, 200)}";
                logger.LogWarning(ex, "AI Command Centre reviewer {Role} on {Provider} failed.", role, c.Provider);
            }
        }

        return new RoleOutcome(role, null, null, false, [], lastError);
    }

    private sealed record ProviderAnswer(string Completion, string Provider, string Model);

    /// <summary>One physical reviewer call: the exact visible input and the output are stored for the Super Admin, and one ledger row is written whether it worked or not.</summary>
    private async Task<ProviderAnswer> CallProviderAsync(
        AiccReviewRun run, AiccAssetVersion version, string agentId, string role, ReviewerCfg cfg, Grounding ground, string userInput, int callNo, CancellationToken ct)
    {
        // Switches and the daily dollar limit are checked before every single paid call, not only when the review starts.
        await spend.EnsureCanSpendAsync(ground.Kind.ToString().ToLowerInvariant(), AiccPurposes.Review, ct);
        var grounded = gateway.BuildGroundedPrompt(new AiGroundingContext
        {
            Kind = ground.Kind, Profession = ground.Profession, LetterType = ground.LetterType, CardType = ground.CardType, Task = AiTaskMode.ReviewContent,
        });
        var anthropic = cfg.Provider.Contains("anthropic", StringComparison.OrdinalIgnoreCase) || cfg.Provider.Contains("claude", StringComparison.OrdinalIgnoreCase);
        var inputText = $"[system: rulebook-grounded prompt sha256:{AiccHash.Sha256Hex(grounded.SystemPrompt)[..16]}; rulebook {grounded.Metadata.RulebookVersion}; {grounded.Metadata.AppliedRulesCount} rules; {ground.Kind}/{ground.Profession}]\n{userInput}";
        var snapshot = new AiccReviewerInputSnapshot
        {
            Id = Guid.NewGuid().ToString("N"), ReviewRunId = run.Id, Role = role, Provider = cfg.Provider, Model = cfg.Model, ReasoningEffort = cfg.Effort,
            InputText = inputText, InputHash = AiccHash.Sha256Hex(inputText), Status = "running", CreatedAt = AiccHash.NowMicros(),
        };
        db.AiccReviewerInputSnapshots.Add(snapshot);
        await db.SaveChangesAsync(ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Tunables.AiccReviewCallTimeoutSeconds.Value));
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = grounded,
                UserInput = userInput,
                Provider = cfg.Provider,
                Model = cfg.Model,
                Temperature = 0,
                MaxTokens = anthropic && cfg.Effort is not null ? ThinkingMaxTokens : ReviewerMaxTokens,
                EnableExtendedThinking = anthropic && cfg.Effort is not null,
                ThinkingEffort = anthropic ? cfg.Effort : null,
                ResponseFormatJson = anthropic ? null : "json_object",
                FeatureCode = AiFeatureCodes.AiccReview,
                PromptTemplateId = $"aicc.review.{role}.v1",
                ResourceType = "aicc_review",
                ResourceId = $"{run.Id}:{role}",
                ResourceVersion = callNo,
            }, cts.Token);

            var provider = string.IsNullOrWhiteSpace(result.ResolvedProvider) ? cfg.Provider : result.ResolvedProvider;
            var model = string.IsNullOrWhiteSpace(result.ResolvedModel) ? cfg.Model : result.ResolvedModel;
            var entry = await ledger.RecordAsync(NewLedger(run, version, agentId, role, provider, model, cfg.Effort, result.Usage, result.EstimatedCostUsd,
                result.LatencyMs, "ok", null, result.UsageRecordId), ct);
            snapshot.Status = "ok";
            snapshot.OutputText = result.Completion;
            snapshot.LatencyMs = result.LatencyMs;
            snapshot.LedgerEntryId = entry.Id;
            snapshot.Provider = provider;
            snapshot.Model = model;
            await db.SaveChangesAsync(ct);
            return new ProviderAnswer(result.Completion, provider, model);
        }
        catch (Exception ex)
        {
            var timedOut = ex is OperationCanceledException && !ct.IsCancellationRequested;
            var latency = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            var code = timedOut ? "timeout" : ex.GetType().Name;
            var entry = await ledger.RecordAsync(NewLedger(run, version, agentId, role, cfg.Provider, cfg.Model, cfg.Effort, null, 0, latency, "error", code, null), CancellationToken.None);
            snapshot.Status = "error";
            snapshot.ErrorMessage = Clip(timedOut ? "The reviewer did not answer in time." : ex.Message, 1000);
            snapshot.LatencyMs = latency;
            snapshot.LedgerEntryId = entry.Id;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    private static AiccLedgerEntry NewLedger(
        AiccReviewRun run, AiccAssetVersion version, string agentId, string role, string provider, string model, string? effort,
        AiUsage? usage, decimal cost, int latencyMs, string status, string? errorCode, string? usageRecordId)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"), ReviewRunId = run.Id, AgentId = agentId, AssetVersionId = version.Id, Kind = "review",
            Provider = provider, Model = model, ReasoningEffort = effort,
            InputUnits = usage?.PromptTokens ?? 0, OutputUnits = usage?.CompletionTokens ?? 0, CachedUnits = usage?.CacheReadTokens ?? 0,
            LatencyMs = latencyMs, Status = status, ErrorCode = errorCode, EstimatedCostUsd = cost, UsageRecordId = usageRecordId,
            ActorId = run.StartedBy, CreatedAt = DateTimeOffset.UtcNow,
        };

    // ── Reading the results ─────────────────────────────────────────────────

    public async Task<AiccReviewDetail> GetReviewsAsync(string versionId, bool includeSnapshots, CancellationToken ct)
    {
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => r.AssetVersionId == versionId).OrderByDescending(r => r.StartedAt).ToListAsync(ct);
        var findings = await db.AiccFindings.AsNoTracking().Where(f => f.AssetVersionId == versionId).OrderBy(f => f.CreatedAt).ToListAsync(ct);
        IReadOnlyList<AiccSnapshotView>? snapshots = null;
        if (includeSnapshots)
        {
            var runIds = runs.Select(r => r.Id).ToList();
            var rows = await db.AiccReviewerInputSnapshots.AsNoTracking().Where(s => runIds.Contains(s.ReviewRunId)).OrderBy(s => s.CreatedAt).ToListAsync(ct);
            snapshots = rows.Select(s => new AiccSnapshotView(s.Id, s.ReviewRunId, s.Role, s.Provider, s.Model, s.ReasoningEffort, s.InputText, s.InputHash,
                s.OutputText, s.Status, s.ErrorMessage, s.LatencyMs, s.CreatedAt)).ToList();
        }

        return new AiccReviewDetail(runs.Select(ToRunView).ToList(), findings.Select(ToFindingView).ToList(), snapshots);
    }

    public async Task<IReadOnlyList<AiccInboxItem>> InboxAsync(CancellationToken ct)
    {
        var inbox = new[]
        {
            AiccAssetStatuses.Draft, AiccAssetStatuses.CodeValidated, AiccAssetStatuses.InReview, AiccAssetStatuses.NeedsRevision, AiccAssetStatuses.Blocked,
            AiccAssetStatuses.Pass, AiccAssetStatuses.PassWithMinorFindings, AiccAssetStatuses.Approved,
        };
        var rows = await (from a in db.AiccAssets.AsNoTracking()
                          join v in db.AiccAssetVersions.AsNoTracking() on a.CurrentVersionId equals v.Id
                          where !a.IsArchived && a.AssetType != "qa_case" && inbox.Contains(v.Status)
                          orderby v.UpdatedAt descending
                          select new { a.Id, a.Title, a.Skill, VersionId = v.Id, v.VersionNumber, v.Status }).Take(200).ToListAsync(ct);
        var versionIds = rows.Select(r => r.VersionId).ToList();
        var open = await db.AiccFindings.AsNoTracking()
            .Where(f => versionIds.Contains(f.AssetVersionId) && f.Status == AiccFindingStatuses.Open)
            .Select(f => new { f.AssetVersionId, f.Severity }).ToListAsync(ct);
        return rows.Select(r =>
        {
            var mine = open.Where(f => f.AssetVersionId == r.VersionId).ToList();
            return new AiccInboxItem(r.Id, r.Title, r.Skill, r.VersionId, r.VersionNumber, r.Status,
                mine.Count(f => f.Severity == AiccSeverities.Critical), mine.Count(f => f.Severity == AiccSeverities.High),
                mine.Count(f => f.Severity == AiccSeverities.Medium), mine.Count(f => f.Severity == AiccSeverities.Low));
        }).ToList();
    }

    // ── Human adjudication (QA-05) ──────────────────────────────────────────

    public async Task<AiccFindingView> AdjudicateAsync(string findingId, string decision, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman) throw ApiException.Forbidden("aicc_forbidden", "A finding is decided by a person.");
        if (decision is not ("upheld" or "dismissed" or "resolved"))
            throw ApiException.Validation("aicc_decision_invalid", "The decision must be upheld, dismissed or resolved.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 10 || reason.Length > 2000)
            throw ApiException.Validation("aicc_reason_required", "A reason of 10 to 2000 characters is required.");
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Deciding a finding needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var finding = await db.AiccFindings.FirstOrDefaultAsync(f => f.Id == findingId, ct)
                          ?? throw ApiException.NotFound("aicc_finding_not_found", "That finding does not exist.");
            if (finding.Status != AiccFindingStatuses.Open)
                throw ApiException.Conflict("aicc_finding_closed", $"That finding is already {finding.Status}.");

            if (decision == "upheld" && await db.AiccAdjudications.AsNoTracking().AnyAsync(a => a.FindingId == findingId && a.Decision == "upheld", ct))
                throw ApiException.Conflict("aicc_already_upheld", "That finding has already been upheld.");

            var blocking = IsBlocking(finding.Severity);
            var isOverride = false;
            if ((decision == "dismissed" || decision == "resolved") && blocking)
            {
                // A supported critical or high finding can never be quietly cancelled (dismissed, or marked resolved on the same immutable version): only a Super Admin, in writing, and never when it is a
                // clinical error, wrong key, leaked hidden fact or missing evidence that the quotation actually supports.
                if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can dismiss a critical or high finding.");
                if (reason.Trim().Length < 20) throw ApiException.Validation("aicc_reason_required", "Dismissing a critical or high finding needs a reason of at least 20 characters.");
                if (finding.QuoteVerified && AiccFindingCategories.NeverOverridable.Contains(finding.Category))
                    throw ApiException.Conflict("aicc_dismiss_forbidden", "A supported clinical error, wrong key, leaked hidden fact or missing evidence can never be dismissed. Fix the version and review it again.");
                isOverride = finding.QuoteVerified;
            }

            var before = new { finding.Status };
            if (decision == "dismissed") finding.Status = AiccFindingStatuses.Dismissed;
            else if (decision == "resolved") finding.Status = AiccFindingStatuses.Resolved;
            db.AiccAdjudications.Add(new AiccAdjudication
            {
                Id = Guid.NewGuid().ToString("N"), FindingId = findingId, Decision = decision, Reason = reason.Trim(), ActorKind = "human",
                Actor = actor.Id, IsOverride = isOverride, CreatedAt = AiccHash.NowMicros(),
            });
            await audit.AppendAsync(actor, "finding.adjudicated", "finding", findingId, before, new { decision, finding.Severity, finding.Category, isOverride }, reason, ct);
            await db.SaveChangesAsync(ct);
            return ToFindingView(finding);
        }, ct);
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static AiccFindingView ToFindingView(AiccFinding f)
        => new(f.Id, f.ReviewRunId, f.AssetVersionId, f.ReviewerRole, f.Provider, f.Model, f.Severity, f.Category, f.LocationSpan, f.EvidenceQuote,
            f.SourceRef, f.RuleId, f.Explanation, f.SuggestedFix, f.Confidence, f.QuoteVerified, f.Status, f.DuplicateOfId, f.CreatedAt);

    private static AiccReviewRunView ToRunView(AiccReviewRun r)
    {
        var roles = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(r.RequiredRolesJson);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                : doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("roles", out var x) ? x : default;
            if (arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { } s) roles.Add(s);
        }
        catch (JsonException)
        {
            // An unreadable roles blob only hides the role list.
        }

        return new AiccReviewRunView(r.Id, r.AssetVersionId, r.Profile, r.Round, r.Status, r.Result, r.Degraded, r.DegradedReason, roles, r.ReportJson,
            r.StartedBy, r.StartedAt, r.CompletedAt);
    }
}

/// <summary>Picks up queued reviews in the ai-worker (cost-bearing, so it runs only there). Idle while the review switch is off.</summary>
public sealed class AiccReviewWorker(IServiceScopeFactory scopes, ILogger<AiccReviewWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                if (Tunables.AiccReviewEnabled.Value)
                {
                    using var scope = scopes.CreateScope();
                    var reviews = scope.ServiceProvider.GetRequiredService<IAiccReviewService>();
                    worked = await reviews.ProcessNextQueuedAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "AI Command Centre review worker cycle failed.");
            }

            if (worked) continue;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.AiccReviewPollSeconds.Value), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
