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
    IReadOnlyList<string> RequiredRoles, string? ReportJson, string StartedBy, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt,
    decimal? CostUsd = null, bool FallbackWithheld = false, DateTimeOffset? BatchSubmittedAt = null);

/// <summary>What one reviewer of a planned review is expected to cost: the average of its recent successful calls in the ledger, or the admin default when there are none.</summary>
public sealed record AiccReviewRoleEstimate(string Role, string Provider, string Model, decimal PerCallUsd, int SampleSize, string? FallbackModel, decimal? FallbackUsd);

/// <summary>The estimate shown before "Start review" (owner cost brief, 2 Dec 2026). <see cref="TotalUsd"/> is one call per reviewer on its first-choice model;
/// <see cref="FallbackExtraUsd"/> is what the fallback models would add if every first choice failed. An estimate, never a quote.
/// <see cref="ResumedRoles"/> = reviewers of a stopped run of this version that already answered: the next start resumes that run and does not pay for them again.
/// <see cref="WithFallbackUsd"/> = the estimate when the fallback models are approved (null = <see cref="TotalUsd"/> + <see cref="FallbackExtraUsd"/>).
/// <see cref="Batch"/> = priced at the Anthropic batch price where a reviewer is on the anthropic API row.</summary>
public sealed record AiccReviewEstimate(
    string Profile, int Reviewers, decimal TotalUsd, decimal FallbackExtraUsd, int DynamicRolesNotEstimated, string Basis, IReadOnlyList<AiccReviewRoleEstimate> Roles,
    int ResumedRoles = 0, decimal? WithFallbackUsd = null, bool Batch = false);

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
    /// <summary><paramref name="confirmSpend"/>: null = an internal caller that does not use the "this will cost about $X" confirmation; false = refuse with
    /// <c>aicc_confirm_spend</c> when the estimate is above the admin's limit; true = the person confirmed. <paramref name="allowFallback"/> = the person approved
    /// the reviewers' fallback models for this one review (only needed while 'Ask before a reviewer's fallback model is used' is on). <paramref name="batch"/> = send the
    /// reviewers' anthropic calls as Anthropic Message Batches (about half price, up to 24 h; only while aicc.batch.enabled is on). When the latest review of the version
    /// stopped because a fallback was not approved, the SAME run is resumed: the reviewers that already answered are kept and not paid again.</summary>
    Task<AiccReviewRunView> StartReviewAsync(
        string versionId, string profile, string? bundleId, AiccActor actor, CancellationToken ct, bool? confirmSpend = null, bool allowFallback = false, bool batch = false,
        bool reReview = false);

    /// <summary>The estimated cost of reviewing a version with a profile. Database reads only: it never calls a provider.</summary>
    Task<AiccReviewEstimate> EstimateReviewAsync(string versionId, string profile, string? bundleId, CancellationToken ct, bool batch = false);

    /// <summary>Stops the queued or running review of a version that is IN REVIEW (for example one orphaned by a restart of the worker) and returns the version to
    /// CODE VALIDATED, so a review can be started again at once. The stopped run is kept, marked as stopped by the person and the reason; nothing it might still
    /// produce is saved. Needs the Content Editor role.</summary>
    Task<AiccReviewRunView> StopReviewAsync(string versionId, string? reason, AiccActor actor, CancellationToken ct);

    /// <summary>Returns a version that a review BLOCKED for a technical reason (a provider error, a time-out, a worker restart: the run ended "failed" and
    /// blocked the version itself) to CODE VALIDATED, so the same review can be started again; it resumes that run, keeping the reviewers that already
    /// answered. Refused for a version blocked by its content, its checks or a person. Changes no finding and starts no paid call. Content Editor role.</summary>
    Task ReleaseFailedReviewAsync(string versionId, AiccActor actor, CancellationToken ct);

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
    IServiceScopeFactory scopes,
    ILogger<AiccReviewService> logger) : IAiccReviewService
{
    /// <summary>The profile of an automatic-checks run (not a model review). Read by the approval status too.</summary>
    internal const string ValidatorsProfile = "validators";
    private const int MaxAssetChars = 150_000;
    private const int ReviewerMaxTokens = 16_000;

    /// <summary>Thinking tokens count against max_tokens, and a small cap once truncated graded JSON; give extended thinking the same room grading gets.</summary>
    private const int ThinkingMaxTokens = 64_000;

    private sealed record ReviewerCfg(string Provider, string Model, string? Effort, ReviewerCfg? Fallback);

    /// <summary>The recorded reason of a reviewer whose first-choice model failed while its fallback was not approved. A run ended this way starts with it.</summary>
    public const string FallbackNotApproved = "Primary reviewer unavailable; fallback not approved";

    /// <summary><paramref name="FallbackServed"/> = a fallback model answered; <paramref name="FallbackWithheld"/> = the first choice failed and the fallback was not approved.</summary>
    private sealed record RoleOutcome(
        string Role, string? Provider, string? Model, bool Ok, IReadOnlyList<AiccFindingDraft> Drafts, string? Error, bool FallbackServed = false, bool FallbackWithheld = false);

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

    public async Task<AiccReviewEstimate> EstimateReviewAsync(string versionId, string profile, string? bundleId, CancellationToken ct, bool batch = false)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var plan = AiccReviewPolicies.PlanFor(profile, asset.Skill);
        var bundle = await ResolveBundleAsync(asset, version, bundleId, ct);
        var (reviewers, _) = ParsePolicy(bundle.ReviewPolicyJson);
        var resumable = await LatestWithheldRunAsync(versionId, profile, bundle.Id, track: false, ct);
        var done = resumable is null ? new HashSet<string>(StringComparer.Ordinal) : await SavedRoleNamesAsync(resumable.Id, ct);
        var withheld = resumable is null ? new HashSet<string>(StringComparer.Ordinal) : JsonStrings(resumable.ReportJson, "fallbackWithheld");
        return await EstimateAsync(plan, reviewers, ct, done, withheld, batch && AiccBatch.Enabled);
    }

    /// <summary>One call per model reviewer, each priced at the average of its recent successful calls of the same role and model in the ledger, or at the admin default
    /// when there is no such call yet. Dynamic roles (simulations) are counted but not priced: their cost depends on how long the simulated conversation runs.
    /// <paramref name="done"/> = reviewers of a resumed run that already answered (not priced: they are not run again); <paramref name="withheld"/> = reviewers whose
    /// first choice already failed (with the fallback approved only their fallback runs); <paramref name="batch"/> = anthropic reviewers at the batch price.</summary>
    private async Task<AiccReviewEstimate> EstimateAsync(
        AiccReviewPlan plan, Dictionary<string, ReviewerCfg> reviewers, CancellationToken ct,
        HashSet<string>? done = null, HashSet<string>? withheld = null, bool batch = false)
    {
        var sample = Tunables.AiccSpendEstimateSample.Value;
        var unmeasured = (decimal)Tunables.AiccReviewEstimatedCostPerCallUsd.Value;
        decimal Price(decimal usd, string provider) => batch && AiccBatch.IsBatchProvider(provider) ? AiccBatch.Discount(usd) : usd;
        var roles = new List<AiccReviewRoleEstimate>();
        decimal total = 0m;
        decimal fallbackExtra = 0m;
        decimal withFallback = 0m;
        var resumed = 0;
        foreach (var role in plan.ModelRoles)
        {
            if (!reviewers.TryGetValue(role, out var cfg)) continue;
            if (done?.Contains(role) == true)
            {
                resumed++;
                continue;
            }

            var primary = await AverageCallCostAsync(role, cfg, plan.Skill, sample, ct);
            var perCall = Price(primary.Average ?? unmeasured, cfg.Provider);
            total += perCall;
            decimal? fallbackUsd = null;
            if (cfg.Fallback is { } fallback)
            {
                fallbackUsd = Price((await AverageCallCostAsync(role, fallback, plan.Skill, sample, ct)).Average ?? unmeasured, fallback.Provider);
                fallbackExtra += fallbackUsd.Value;
            }

            withFallback += withheld?.Contains(role) == true && fallbackUsd is { } onlyFallback ? onlyFallback : perCall + (fallbackUsd ?? 0m);
            roles.Add(new AiccReviewRoleEstimate(role, cfg.Provider, cfg.Model, decimal.Round(perCall, 4), primary.Sample, cfg.Fallback?.Model,
                fallbackUsd is null ? null : decimal.Round(fallbackUsd.Value, 4)));
        }

        var measured = roles.Count(r => r.SampleSize > 0);
        var basis = "Estimate only: one call per reviewer, priced from earlier reviews in the same factory. " + measured + " of " + roles.Count + " reviewer(s) are priced from their last successful calls in the ledger (up to "
            + sample + " each); the rest use the default of $" + AiccSpend.Usd(unmeasured) + " per call (Tunables: Estimated cost of one reviewer call). A repair call adds to it."
            + (plan.DynamicRoles.Count > 0 ? " " + plan.DynamicRoles.Count + " simulation role(s) of this profile are not priced here." : "")
            + (resumed > 0 ? " The last review stopped part-way: starting again resumes it, keeps the " + resumed + " reviewer(s) that already answered and does not pay for them again." : "")
            + (batch ? " Reviewers on the anthropic API row are priced at the batch price (" + AiccBatch.DiscountPercent.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "% off)." : "");
        return new AiccReviewEstimate(plan.Profile, roles.Count, decimal.Round(total, 4), decimal.Round(fallbackExtra, 4), plan.DynamicRoles.Count, basis, roles,
            resumed, decimal.Round(withFallback, 4), batch);
    }

    // ── Resuming a review that stopped for an unapproved fallback (owner audit round 2, item 3) ──

    /// <summary>The document kind that keeps one reviewer's successful answer (its findings) for its run, so a resumed or restarted run never pays for it again.</summary>
    private const string RoleOutcomeKind = "aicc_review_role";

    internal sealed record SavedRoleOutcome(string Role, string? Provider, string? Model, bool FallbackServed, IReadOnlyList<AiccFindingDraft>? Drafts);

    private static string RoleOutcomeId(string runId, string role) => "rr_" + (runId.Length <= 32 ? runId : AiccHash.Sha256Hex(runId)[..32]) + "_" + AiccHash.Sha256Hex(role)[..16];

    /// <summary>The latest model review of the version when it is a run that stopped because a reviewer's fallback was not approved, or one that failed for a technical
    /// reason (the BLOCKED result FailRunAsync records), with the same profile and bundle. Such a run is resumed instead of a new one being started. A run a person
    /// stopped (failed, no result) is not resumed.</summary>
    private async Task<AiccReviewRun?> LatestWithheldRunAsync(string versionId, string profile, string bundleId, bool track, CancellationToken ct)
    {
        var query = db.AiccReviewRuns.Where(r => r.AssetVersionId == versionId && r.Profile != ValidatorsProfile).OrderByDescending(r => r.StartedAt);
        var latest = track ? await query.FirstOrDefaultAsync(ct) : await query.AsNoTracking().FirstOrDefaultAsync(ct);
        if (latest is null || latest.Profile != profile || latest.Status != "failed") return null;
        var withheld = latest.Result is null && (latest.DegradedReason ?? "").StartsWith(FallbackNotApproved, StringComparison.Ordinal);
        if (!withheld && latest.Result != AiccAssetStatuses.Blocked) return null;
        return string.Equals(AiccJson.GetString(latest.RequiredRolesJson, "bundleId"), bundleId, StringComparison.Ordinal) ? latest : null;
    }

    private async Task<HashSet<string>> SavedRoleNamesAsync(string runId, CancellationToken ct)
        => (await SavedRolesAsync(runId, ct)).Keys.ToHashSet(StringComparer.Ordinal);

    private async Task<Dictionary<string, RoleOutcome>> SavedRolesAsync(string runId, CancellationToken ct)
    {
        var bodies = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == RoleOutcomeKind && d.RefId == runId && d.Status == "ok").Select(d => d.BodyJson).ToListAsync(ct);
        var map = new Dictionary<string, RoleOutcome>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            var saved = JsonSupport.Deserialize<SavedRoleOutcome?>(body, null);
            if (saved is null || string.IsNullOrWhiteSpace(saved.Role)) continue;
            map[saved.Role] = new RoleOutcome(saved.Role, saved.Provider, saved.Model, true, saved.Drafts ?? Array.Empty<AiccFindingDraft>(), null,
                FallbackServed: saved.FallbackServed);
        }

        return map;
    }

    private async Task SaveRoleOutcomeAsync(AiccReviewRun run, RoleOutcome outcome, CancellationToken ct)
    {
        var id = RoleOutcomeId(run.Id, outcome.Role);
        if (await db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Id == id, ct)) return;
        var now = AiccHash.NowMicros();
        db.AiccDocuments.Add(new AiccDocument
        {
            Id = id, Kind = RoleOutcomeKind, RefId = run.Id, Status = "ok",
            BodyJson = JsonSupport.Serialize(new SavedRoleOutcome(outcome.Role, outcome.Provider, outcome.Model, outcome.FallbackServed, outcome.Drafts)),
            CreatedBy = Clip(run.StartedBy, 64), CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Settles the calls an earlier pass of this run began and never finished (a hard stop between the provider call and the durable save). Each gets its own
    /// ledger row with no cost recorded and the status <c>interrupted</c>, so the interruption is visible and the call is never repeated automatically
    /// (<see cref="AiccReviewRecovery"/>). A call whose batch is still waiting at Anthropic is not interrupted: its batch is polled again.</summary>
    private async Task SettleInterruptedCallsAsync(string runId, CancellationToken ct)
    {
        if (await AiccBatch.HasWaitingAsync(db, runId, ct)) return;
        var orphans = await db.AiccReviewerInputSnapshots.Where(s => s.ReviewRunId == runId && s.Status == "running" && s.LedgerEntryId == null).ToListAsync(ct);
        if (orphans.Count == 0) return;
        var run = await db.AiccReviewRuns.AsNoTracking().FirstAsync(r => r.Id == runId, ct);
        var version = await db.AiccAssetVersions.AsNoTracking().FirstAsync(v => v.Id == run.AssetVersionId, ct);
        var bundleId = AiccJson.GetString(run.RequiredRolesJson, "bundleId");
        var agentId = await db.AiccReleaseBundles.AsNoTracking().Where(b => b.Id == bundleId).Select(b => b.AgentId).FirstOrDefaultAsync(ct) ?? "";
        foreach (var s in orphans)
        {
            var entry = await ledger.RecordAsync(NewLedger(run, version, agentId, s.Role, s.Provider, s.Model, new ReviewerCfg(s.Provider, s.Model, s.ReasoningEffort, null),
                null, 0, 0, "error", AiccReviewRecovery.InterruptedStatus, null, s.CreatedAt, 0, false, AiccReviewRecovery.InterruptedReason), ct);
            s.Status = AiccReviewRecovery.InterruptedStatus;
            s.ErrorMessage = Clip(AiccReviewRecovery.InterruptedReason, 1000);
            s.LedgerEntryId = entry.Id;
        }

        await db.SaveChangesAsync(ct);
        await audit.AppendAsync(AiccActor.System(), "review.call_interrupted", "review_run", runId, null, new { calls = orphans.Count }, AiccReviewRecovery.InterruptedReason, ct);
        await db.SaveChangesAsync(ct);
    }

    private static HashSet<string> JsonStrings(string? json, string property)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(property, out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } item) set.Add(item);
        }
        catch (JsonException)
        {
            // An unreadable report only means nothing is known to be withheld.
        }

        return set;
    }

    private async Task<(decimal? Average, int Sample)> AverageCallCostAsync(string role, ReviewerCfg cfg, string skill, int sample, CancellationToken ct)
    {
        var provider = cfg.Provider;
        var model = cfg.Model;
        // Same factory only: a Writing reviewer reads case notes and a letter (about 22k characters) and costs several times a Speaking card review (about 8k),
        // so a mixed average made the Writing estimate about a third of the real cost (bulk review test, 8 Dec 2026).
        // The snapshot keeps the model the provider reported, which may be a dated form of the model that was asked for.
        var ids = await (
                from s in db.AiccReviewerInputSnapshots.AsNoTracking()
                join r in db.AiccReviewRuns.AsNoTracking() on s.ReviewRunId equals r.Id
                join v in db.AiccAssetVersions.AsNoTracking() on r.AssetVersionId equals v.Id
                join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                where a.Skill == skill && s.Role == role && s.Status == "ok" && s.LedgerEntryId != null && s.Provider == provider
                      && (s.Model == model || s.Model.StartsWith(model))
                orderby s.CreatedAt descending
                select s.LedgerEntryId!)
            .Take(sample).ToListAsync(ct);
        if (ids.Count == 0) return (null, 0);
        var costs = await db.AiccLedgerEntries.AsNoTracking().Where(l => ids.Contains(l.Id))
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
        if (costs.Count == 0) return (null, 0);
        return (costs.Average(c => c.ActualChargeUsd ?? c.EstimatedCostUsd), costs.Count);
    }

    public async Task<AiccReviewRunView> StartReviewAsync(
        string versionId, string profile, string? bundleId, AiccActor actor, CancellationToken ct, bool? confirmSpend = null, bool allowFallback = false, bool batch = false,
        bool reReview = false)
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

            // A review that stopped because a reviewer's fallback was not approved is resumed, not started again (owner audit round 2, item 3): the reviewers that
            // already answered are kept and never paid for twice; with the fallback approved, the withheld reviewers go straight to their fallback model.
            var useBatch = batch && AiccBatch.Enabled;
            var resumable = await LatestWithheldRunAsync(versionId, profile, bundle.Id, track: true, ct);
            var done = resumable is null ? new HashSet<string>(StringComparer.Ordinal) : await SavedRoleNamesAsync(resumable.Id, ct);
            var withheld = resumable is null ? new HashSet<string>(StringComparer.Ordinal) : JsonStrings(resumable.ReportJson, "fallbackWithheld");

            // Owner cost directive 7 Dec 2026 (lower cost per operation; no duplicate or repeat calls): a version is immutable, so a review that
            // already completed on it covered exactly this text. Starting another one pays the same reviewers again for the same answer, so it is
            // refused unless the person explicitly asks for a re-review (for example after changing the bundle or its review policy). A stopped or
            // withheld run is not "completed", so resuming and restarting after a stop still work.
            if (!reReview && profile != ValidatorsProfile)
            {
                var completed = await db.AiccReviewRuns.AsNoTracking()
                    .Where(r => r.AssetVersionId == versionId && r.Profile == profile && r.Status == "completed")
                    .OrderByDescending(r => r.CompletedAt)
                    .Select(r => new { r.Id, r.Result })
                    .FirstOrDefaultAsync(ct);
                if (completed is not null)
                    throw ApiException.Conflict("aicc_review_unchanged",
                        $"This version already has a completed {profile} review ({(completed.Result ?? "result recorded")}) and its content has not changed since. "
                        + "Reviewing it again would pay the same reviewers twice for the same text. Read that review's findings, or ask for a re-review if you changed the bundle or its review policy.");
            }

            // Spend controls (owner cost brief, 2 Dec 2026): the dollar limits are checked against what is already spent PLUS this review's estimate, and an
            // estimate above the admin's confirmation limit needs the person's explicit yes. Nothing has been queued or paid for yet.
            var estimate = await EstimateAsync(plan, reviewers, ct, done, withheld, useBatch);
            var fallbackAllowed = AiccSpendDecision.FallbackAllowed(allowFallback, Tunables.AiccReviewFallbackRequiresApproval.Value);
            var planned = fallbackAllowed ? estimate.WithFallbackUsd ?? estimate.TotalUsd + estimate.FallbackExtraUsd : estimate.TotalUsd;
            await spend.EnsureCanSpendAsync(asset.Skill, AiccPurposes.Review, planned, ct);
            if (confirmSpend is { } confirmed)
                AiccSpend.RequireConfirmation(planned, confirmed,
                    (resumable is null ? "a " : "resuming a ") + profile + " review by " + estimate.Reviewers + " reviewer(s)"
                    + (fallbackAllowed && estimate.FallbackExtraUsd > 0 ? ", fallback models included" : "") + (useBatch ? ", batch price" : ""));

            var now = AiccHash.NowMicros();
            if (resumable is not null)
            {
                resumable.Status = "queued";
                resumable.Result = null;
                resumable.Degraded = false;
                resumable.DegradedReason = null;
                resumable.CompletedAt = null;
                resumable.StartedAt = now;
                resumable.RequiredRolesJson = JsonSupport.Serialize(new
                {
                    roles = plan.AllRoles, bundleId = bundle.Id, loops = policyLoops, allowFallback, batch = useBatch, fallbackOnly = withheld.ToArray(),
                });
                await assets.TransitionAsync(versionId, AiccAssetStatuses.InReview, AiccActor.System(), $"Review resumed by {actor.Name}", ct);
                await audit.AppendAsync(actor, "review.resumed", "review_run", resumable.Id, null,
                    new { versionId, profile, kept = done.ToArray(), withheld = withheld.ToArray(), allowFallback, batch = useBatch, estimateUsd = planned }, null, ct);
                await db.SaveChangesAsync(ct);
                return ToRunView(resumable);
            }

            var round = await RoundForAsync(version, ct);
            var run = new AiccReviewRun
            {
                Id = Guid.NewGuid().ToString("N"), AssetVersionId = versionId, Profile = profile, Round = round, Status = "queued",
                RequiredRolesJson = JsonSupport.Serialize(new { roles = plan.AllRoles, bundleId = bundle.Id, loops = policyLoops, allowFallback, batch = useBatch }),
                StartedBy = actor.Id, StartedAt = now,
            };
            db.AiccReviewRuns.Add(run);
            await assets.TransitionAsync(versionId, AiccAssetStatuses.InReview, AiccActor.System(), $"Review requested by {actor.Name}", ct);
            await audit.AppendAsync(actor, "review.queued", "review_run", run.Id, null,
                new { versionId, profile, round, bundleId = bundle.Id, roles = plan.AllRoles, allowFallback, batch = useBatch, estimateUsd = planned }, null, ct);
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

    /// <summary>True when the version is BLOCKED only because its latest model review failed for a technical reason (FailRunAsync: run failed with a BLOCKED result,
    /// and the version changed at or after the run ended). The one rule behind both the Retry action shown on the version screen and the release itself.</summary>
    public static bool FailedForTechnicalReason(string versionStatus, DateTimeOffset versionUpdatedAt, AiccReviewRun? latestModelRun)
        => versionStatus == AiccAssetStatuses.Blocked && latestModelRun is { Status: "failed", CompletedAt: not null }
           && latestModelRun.Result == AiccAssetStatuses.Blocked && versionUpdatedAt >= latestModelRun.CompletedAt;

    public async Task ReleaseFailedReviewAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman || !actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Retrying a review needs the Content Editor role.");

        await tx.RunAsync(async () =>
        {
            var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
            var run = await db.AiccReviewRuns.AsNoTracking()
                .Where(r => r.AssetVersionId == versionId && r.Profile != ValidatorsProfile).OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
            // FailRunAsync records the run's end BEFORE it blocks the version, so a version blocked by the failure changed at or after that moment; one a person
            // blocked while the review was still running changed before it, and keeps its block.
            if (!FailedForTechnicalReason(version.Status, version.UpdatedAt, run))
                throw ApiException.Conflict("aicc_retry_not_technical",
                    "Only a version whose review stopped for a technical reason can be retried. This one was blocked by its content, its checks or a person: open it, correct it and check it again.");

            await assets.TransitionAsync(versionId, AiccAssetStatuses.CodeValidated, AiccActor.System(), $"Review that failed for a technical reason released for a retry by {actor.Name}", ct);
            await audit.AppendAsync(actor, "review.retry_released", "review_run", run.Id, new { versionStatus = AiccAssetStatuses.Blocked },
                new { versionId, versionStatus = AiccAssetStatuses.CodeValidated }, run.DegradedReason, ct);
            await db.SaveChangesAsync(ct);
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
            // The worker is shutting down (a deploy restarts it): hand the run back to the queue so the next worker resumes it at once, keeping the
            // reviewers that already answered, instead of leaving it looking busy until the stale limit fails it (bulk review test, 8 Dec 2026).
            await db.AiccReviewRuns.Where(r => r.Id == id && r.Status == "running")
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "queued"), CancellationToken.None);
            throw;
        }
        catch (ReviewStoppedException)
        {
            // A person stopped the run while a reviewer's batch was waiting; the batch was cancelled and the run is already ended.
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
        // A run waiting on an Anthropic batch is alive while its batch record moves (every status check touches it). Without batches this is the old query.
        var stale = await db.AiccReviewRuns.AsNoTracking()
            .Where(r => r.Status == "running" && r.StartedAt < cutoff
                        && !db.AiccDocuments.Any(d => d.Kind == AiccBatch.DocumentKind && d.RefId == r.Id && d.UpdatedAt >= cutoff))
            .Select(r => r.Id).Take(5).ToListAsync(ct);
        foreach (var id in stale)
        {
            if (await AiccBatch.HasWaitingAsync(db, id, ct))
            {
                // The worker stopped while a batch was still running at Anthropic: queue the run again. It keeps the reviewers that answered and polls the
                // same batch, so nothing is paid twice.
                var now = AiccHash.NowMicros();
                await db.AiccReviewRuns.Where(r => r.Id == id && r.Status == "running")
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "queued").SetProperty(r => r.StartedAt, now), ct);
                continue;
            }

            try
            {
                await SettleInterruptedCallsAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not settle the interrupted calls of AI Command Centre review run {RunId}.", id);
                db.ChangeTracker.Clear();
            }

            await FailRunAsync(id, "The review run did not finish in time and was stopped.");
        }
    }

    /// <summary>Thrown when a reviewer's batch was cancelled because a person stopped the run: no further reviewer is called.</summary>
    private sealed class ReviewStoppedException : Exception
    {
        public ReviewStoppedException() : base("The review was stopped while a reviewer's batch was waiting.")
        {
        }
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
        var fallbackApproved = false;
        var batchRequested = false;
        using (var doc = JsonDocument.Parse(run.RequiredRolesJson))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("bundleId", out var b) && b.ValueKind == JsonValueKind.String) bundleId = b.GetString();
                if (doc.RootElement.TryGetProperty("loops", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out var n)) policyLoops = n;
                if (doc.RootElement.TryGetProperty("allowFallback", out var f) && f.ValueKind == JsonValueKind.True) fallbackApproved = true;
                if (doc.RootElement.TryGetProperty("batch", out var bt) && bt.ValueKind == JsonValueKind.True) batchRequested = true;
            }
        }

        // No unapproved paid fallback (owner cost brief, 2 Dec 2026): a reviewer's fallback model runs only when the person approved it for this review,
        // or when the admin switched the approval rule off.
        var allowFallback = AiccSpendDecision.FallbackAllowed(fallbackApproved, Tunables.AiccReviewFallbackRequiresApproval.Value);
        // Reviewers whose first choice failed in an earlier pass of this (resumed) run go straight to their fallback once it is allowed.
        var fallbackOnly = allowFallback ? JsonStrings(run.RequiredRolesJson, "fallbackOnly") : new HashSet<string>(StringComparer.Ordinal);
        var useBatch = batchRequested && AiccBatch.Enabled;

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
        await SettleInterruptedCallsAsync(run.Id, ct);
        // Reviewers that already answered in an earlier pass of this run (a resumed run, or one queued again after the worker stopped) are kept: never paid twice.
        var saved = await SavedRolesAsync(run.Id, ct);
        // Every physical call stored a snapshot first, so numbering from their count keeps each call's gateway operation slot new across passes.
        var callNo = await db.AiccReviewerInputSnapshots.CountAsync(s => s.ReviewRunId == run.Id, ct);
        foreach (var role in plan.ModelRoles)
        {
            ct.ThrowIfCancellationRequested();
            if (saved.TryGetValue(role, out var kept))
            {
                outcomes.Add(kept);
                continue;
            }

            if (!reviewers.TryGetValue(role, out var cfg))
            {
                outcomes.Add(new RoleOutcome(role, null, null, false, [], "The bundle has no reviewer for this role."));
                continue;
            }

            var outcome = await RunRoleAsync(run, version, bundle.AgentId, asset.Skill, role, cfg, lines, rendered, ground, () => ++callNo, allowFallback,
                fallbackOnly.Contains(role), useBatch, ct);
            outcomes.Add(outcome);
            if (outcome.Ok) await SaveRoleOutcomeAsync(run, outcome, ct);
            if (outcome.FallbackWithheld)
            {
                // Stop before the remaining reviewers are paid for: without this reviewer the review could only end degraded.
                await EndWithoutFallbackAsync(run, version.Id, outcome, outcomes, ct);
                return;
            }
        }

        foreach (var dynamicRole in plan.DynamicRoles)
        {
            ct.ThrowIfCancellationRequested();
            if (saved.TryGetValue(dynamicRole, out var keptDynamic))
            {
                outcomes.Add(keptDynamic);
                continue;
            }

            var runner = dynamicRunners.FirstOrDefault(x => x.Role == dynamicRole && x.AppliesTo(asset.Skill));
            if (runner is null)
            {
                outcomes.Add(new RoleOutcome(dynamicRole, null, null, false, [], "No runner exists for this role yet."));
                continue;
            }

            try
            {
                var dyn = await runner.RunAsync(new AiccDynamicRoleContext(run, asset, version, bundle.AgentId, run.StartedBy), ct);
                var dynOutcome = new RoleOutcome(dynamicRole, dyn.Provider, dyn.Model, dyn.Ok, dyn.Findings, dyn.Error);
                outcomes.Add(dynOutcome);
                if (dynOutcome.Ok) await SaveRoleOutcomeAsync(run, dynOutcome, ct);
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

        var open = await db.AiccFindings.AsNoTracking()
            .Where(f => f.AssetVersionId == version.Id && f.Status == AiccFindingStatuses.Open).Select(f => new { f.Severity, f.Category }).ToListAsync(ct);
        var openSeverities = open.Select(f => f.Severity).ToList();
        // Length notes are information (WA-08): they are shown at approval and never use up the low-comment limit.
        var lengthNotes = open.Count(f => f.Severity == AiccSeverities.Low && f.Category == AiccFindingCategories.LengthGuide);
        var maxLoops = policyLoops ?? Tunables.AiccReviewMaxCorrectionLoops.Value;
        var verdict = AiccReviewVerdicts.Compute(openSeverities, degraded, run.Round, maxLoops, Tunables.AiccReviewMinorFindingsLimit.Value + lengthNotes);
        reasons.AddRange(verdict.Reasons);

        var cost = await ledger.SumRunCostAsync(run.Id, ct);
        var reportJson = JsonSupport.Serialize(new
        {
            reasons,
            rolesCompleted = ok.Select(o => new { o.Role, o.Provider, o.Model, Fallback = o.FallbackServed }),
            fallbackServed = ok.Where(o => o.FallbackServed).Select(o => o.Role),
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

    /// <summary>Ends a run whose reviewer needed a fallback model that was not approved. Like a run a person stopped, it carries no verdict and saves no findings,
    /// and the version returns to CODE VALIDATED, so the review can be started again at once (with the fallback, if the person approves it). A BLOCKED verdict
    /// could not be reviewed again. The calls already made stay in the ledger and in the run's report.</summary>
    private async Task EndWithoutFallbackAsync(AiccReviewRun run, string versionId, RoleOutcome withheld, IReadOnlyList<RoleOutcome> outcomes, CancellationToken ct)
    {
        var reason = FallbackNotApproved + " (" + AiccRoles.Label(withheld.Role) + "). No verdict was reached yet. Start the review again (with the fallback model if you "
            + "approve it): it resumes this run, keeps the reviewers that already answered and runs only the remaining ones.";
        var cost = await ledger.SumRunCostAsync(run.Id, ct);
        var reportJson = JsonSupport.Serialize(new
        {
            reasons = new[] { reason },
            rolesCompleted = outcomes.Where(o => o.Ok).Select(o => new { o.Role, o.Provider, o.Model, Fallback = o.FallbackServed }),
            rolesFailed = outcomes.Where(o => !o.Ok).Select(o => new { o.Role, o.Error }),
            fallbackWithheld = new[] { withheld.Role },
            round = run.Round,
            estimatedCostUsd = cost,
        });
        await tx.RunAsync(async () =>
        {
            // The reaper or a person may have ended this run meanwhile: if so, nothing here may overwrite that.
            await db.Entry(run).ReloadAsync(ct);
            if (run.Status != "running") return;
            run.Status = "failed";
            run.Result = null;
            run.Degraded = true;
            run.DegradedReason = Clip(reason, 512);
            run.CompletedAt = AiccHash.NowMicros();
            run.ReportJson = reportJson;
            await assets.TransitionAsync(versionId, AiccAssetStatuses.CodeValidated, AiccActor.System(), Clip(reason, 200), ct);
            await audit.AppendAsync(AiccActor.System(), "review.fallback_withheld", "review_run", run.Id, null,
                new { versionId, role = withheld.Role, versionStatus = AiccAssetStatuses.CodeValidated }, reason, ct);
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
        IReadOnlyList<KeyValuePair<string, string>> lines, string rendered, Grounding ground, Func<int> nextCall, bool allowFallback, bool skipPrimary, bool batch,
        CancellationToken ct)
    {
        string? lastError = null;
        var hop = 0;
        foreach (var c in Chain(cfg))
        {
            var hopIndex = hop;
            var isFallback = hop++ > 0;
            if (!isFallback && skipPrimary)
            {
                // Resumed with the fallback approved: the first choice already failed in the earlier pass and is not paid for again.
                lastError = "The first-choice model failed in the earlier pass of this review.";
                continue;
            }

            if (isFallback && !allowFallback)
                return new RoleOutcome(role, null, null, false, [], FallbackNotApproved + ". First choice: " + (lastError ?? "no answer") + ".", FallbackWithheld: true);
            try
            {
                var userInput = AiccReviewerPrompts.Build(role, skill, rendered);
                var first = await CallProviderAsync(run, version, agentId, role, c, ground, userInput, nextCall(), isFallback, hopIndex, false, batch, ct);
                var parsed = AiccFindingParser.Parse(first.Completion);
                if (!parsed.Ok)
                {
                    // MODEL-03: one bounded repair attempt, then a clear failure (never prose treated as data).
                    var repairInput = userInput + "\n\n" + AiccReviewerPrompts.RepairInstruction + "\n\nYour previous reply:\n" + Clip(first.Completion, 4000);
                    var second = await CallProviderAsync(run, version, agentId, role, c, ground, repairInput, nextCall(), isFallback, hopIndex, true, batch, ct);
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
                return new RoleOutcome(role, first.Provider, first.Model, true, drafts, null, FallbackServed: isFallback);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ReviewStoppedException)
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
        AiccReviewRun run, AiccAssetVersion version, string agentId, string role, ReviewerCfg cfg, Grounding ground, string userInput, int callNo, bool fallback,
        int hop, bool repair, bool batch, CancellationToken ct)
    {
        // The ambient routing override and the light-model routing (owner audit round 2) may replace the provider and model; the ledger keeps what the policy asked for.
        var requestedModel = cfg.Model;
        var (routedProvider, routedModel) = AiccModelCaller.LightRoute(
            AiccPurposes.Review, AiccRoutingOverride.ProviderOr(cfg.Provider), AiccRoutingOverride.ModelOr(cfg.Model), "review");

        var grounded = gateway.BuildGroundedPrompt(new AiGroundingContext
        {
            Kind = ground.Kind, Profession = ground.Profession, LetterType = ground.LetterType, CardType = ground.CardType, Task = AiTaskMode.ReviewContent,
        });
        var inputText = $"[system: rulebook-grounded prompt sha256:{AiccHash.Sha256Hex(grounded.SystemPrompt)[..16]}; rulebook {grounded.Metadata.RulebookVersion}; {grounded.Metadata.AppliedRulesCount} rules; {ground.Kind}/{ground.Profession}]\n{userInput}";
        var inputHash = AiccHash.Sha256Hex(inputText);

        // Settle once, fail closed (final engineer handoff, 10 Dec 2026): when an earlier pass of this run already made this exact call, its saved answer is used (no second
        // provider charge); a call interrupted before its answer was saved is never repeated automatically. Checked before any spend rule: it spends nothing.
        var earlier = (await db.AiccReviewerInputSnapshots.AsNoTracking()
                .Where(s => s.ReviewRunId == run.Id && s.Role == role && s.InputHash == inputHash && s.Provider == routedProvider)
                .Select(s => new { s.Status, s.Model, s.OutputText }).ToListAsync(ct))
            .Where(s => AiccReviewRecovery.SameModel(s.Model, routedModel)).ToList();
        switch (AiccReviewRecovery.Decide(earlier.Select(s => (s.Status, !string.IsNullOrEmpty(s.OutputText)))))
        {
            case AiccCallSettlement.UseStored:
                var kept = earlier.First(s => s.Status == "ok" && !string.IsNullOrEmpty(s.OutputText));
                return new ProviderAnswer(kept.OutputText!, routedProvider, kept.Model);
            case AiccCallSettlement.FailClosed:
                throw ApiException.Conflict("aicc_review_call_interrupted", AiccReviewRecovery.InterruptedReason);
        }

        // Switches and the daily dollar limit are checked before every single paid call, not only when the review starts.
        await spend.EnsureCanSpendAsync(ground.Kind.ToString().ToLowerInvariant(), AiccPurposes.Review, ct);
        if (!AllowedProviders().Contains(routedProvider.ToLowerInvariant()))
            throw ApiException.Conflict("aicc_provider_not_allowed", $"The provider '{routedProvider}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
        // A-01 (owner brief 5 Dec 2026): every reviewer call, fallback hops included, needs verified API-credit funding or the owner's authorisation.
        await ledger.EnsureFundedAsync(routedProvider, ct);
        cfg = cfg with { Provider = routedProvider, Model = routedModel };

        // Anthropic Message Batches (owner audit round 2): a review started with "Run as batch" sends each anthropic-row call as a one-request batch. The key names
        // the call (run, role, hop, repair), so a run queued again after a worker restart polls the same batch instead of paying twice.
        AiccBatchTransport? transport = null;
        var generation = 0;
        string? batchNote = null;
        if (batch)
        {
            if (AiccBatch.IsBatchProvider(cfg.Provider))
                (transport, generation) = await AiccBatchTransport.BeginAsync(
                    scopes, $"review:{run.Id}:{role}:{hop}:{(repair ? 1 : 0)}", null, run.Id, run.StartedBy, ct);
            else
                batchNote = AiccBatch.NotBatchedNote(cfg.Provider);
        }

        var anthropic = cfg.Provider.Contains("anthropic", StringComparison.OrdinalIgnoreCase) || cfg.Provider.Contains("claude", StringComparison.OrdinalIgnoreCase);
        var snapshot = new AiccReviewerInputSnapshot
        {
            Id = Guid.NewGuid().ToString("N"), ReviewRunId = run.Id, Role = role, Provider = cfg.Provider, Model = cfg.Model, ReasoningEffort = cfg.Effort,
            InputText = inputText, InputHash = inputHash, Status = "running", CreatedAt = AiccHash.NowMicros(),
        };
        db.AiccReviewerInputSnapshots.Add(snapshot);
        await db.SaveChangesAsync(ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(transport is not null ? AiccBatch.CallTimeout : TimeSpan.FromSeconds(Tunables.AiccReviewCallTimeoutSeconds.Value));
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
                // A restarted batched call gets a new operation slot (the earlier one may still look in flight after a worker restart).
                ResourceVersion = callNo + 10_000 * generation,
                DisablePromptCache = AiccRoutingOverride.PromptCacheDisabled,
                Batch = transport,
            }, cts.Token);

            var provider = string.IsNullOrWhiteSpace(result.ResolvedProvider) ? cfg.Provider : result.ResolvedProvider;
            var model = string.IsNullOrWhiteSpace(result.ResolvedModel) ? cfg.Model : result.ResolvedModel;
            if (transport is not null && !result.Batched)
                batchNote = "Asked to run as a batch, but the gateway sent it normally (only a single, tool-free call on the platform key of the anthropic API row is batched).";
            var entry = await ledger.RecordAsync(NewLedger(run, version, agentId, role, provider, model, cfg, result.Usage, result.EstimatedCostUsd,
                result.LatencyMs, "ok", null, result.UsageRecordId, started, result.RetryCount, fallback, null, requestedModel, result.Batched, result.StopReason, batchNote), ct);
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
            var code = transport is { Stopped: true } ? "batch_cancelled" : timedOut ? "timeout" : ex.GetType().Name;
            var reason = transport is null ? AiccLedgerDetail.SafeFailureReason(ex, timedOut) : AiccModelCaller.BatchFailureReason(ex, transport, timedOut);
            var entry = await ledger.RecordAsync(NewLedger(run, version, agentId, role, cfg.Provider, cfg.Model, cfg, null, 0, latency, "error", code, null,
                started, 0, fallback, reason, requestedModel, transport is not null, null, batchNote), CancellationToken.None);
            snapshot.Status = "error";
            snapshot.ErrorMessage = Clip(transport is not null ? reason : timedOut ? "The reviewer did not answer in time." : ex.Message, 1000);
            snapshot.LatencyMs = latency;
            snapshot.LedgerEntryId = entry.Id;
            await db.SaveChangesAsync(CancellationToken.None);
            if (transport is { Stopped: true }) throw new ReviewStoppedException();
            throw;
        }
    }

    /// <summary>One ledger row for one physical reviewer call. <paramref name="fallback"/> = the call went to the reviewer's fallback model, which the row records
    /// (a provider other than the one configured answering counts as a fallback too).</summary>
    private static AiccLedgerEntry NewLedger(
        AiccReviewRun run, AiccAssetVersion version, string agentId, string role, string provider, string model, ReviewerCfg cfg,
        AiUsage? usage, decimal cost, int latencyMs, string status, string? errorCode, string? usageRecordId,
        DateTimeOffset started, int retries, bool fallback, string? failureReason,
        string? requestedModel = null, bool batch = false, string? stopReason = null, string? batchNote = null)
    {
        var finished = DateTimeOffset.UtcNow;
        var asked = requestedModel ?? cfg.Model;
        return new AiccLedgerEntry
        {
            Id = Guid.NewGuid().ToString("N"), ReviewRunId = run.Id, AgentId = agentId, AssetVersionId = version.Id, Kind = "review",
            Provider = provider, Model = model, ReasoningEffort = cfg.Effort,
            InputUnits = usage?.PromptTokens ?? 0, OutputUnits = usage?.CompletionTokens ?? 0, CachedUnits = usage?.CacheReadTokens ?? 0,
            Retries = Math.Max(0, retries), LatencyMs = latencyMs, Status = status, ErrorCode = errorCode, EstimatedCostUsd = cost, UsageRecordId = usageRecordId,
            ActorId = run.StartedBy, CreatedAt = finished,
            DetailJson = new AiccLedgerDetail(
                Operation: "review", Role: role, AssetId: version.AssetId, CacheWriteTokens: usage?.CacheWriteTokens ?? 0, StartedAt: started, FinishedAt: finished,
                Outcome: status, FailureReason: failureReason,
                FallbackServed: fallback || !string.Equals(provider, cfg.Provider, StringComparison.OrdinalIgnoreCase),
                RequestedModel: string.Equals(model, asked, StringComparison.OrdinalIgnoreCase) ? null : asked,
                CorrelationId: AiccRoutingOverride.Current?.CorrelationId ?? run.Id,
                Batch: batch, StopReason: stopReason is null ? null : AiccModelCaller.FitColumn(stopReason, 40), BatchNote: batchNote).ToJson(),
        };
    }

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

        // What each run actually cost, from the ledger (the provider's own charge where it reported one, otherwise the platform's estimate).
        var allRunIds = runs.Select(r => r.Id).ToList();
        var costRows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.ReviewRunId != null && allRunIds.Contains(l.ReviewRunId))
            .Select(l => new { l.ReviewRunId, l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
        var costs = costRows.GroupBy(c => c.ReviewRunId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.ActualChargeUsd ?? c.EstimatedCostUsd), StringComparer.Ordinal);
        // A queued or running review whose reviewer waits on an Anthropic batch shows when that batch was submitted.
        var waiting = await AiccBatch.WaitingSinceAsync(db, runs.Where(r => r.Status is "queued" or "running").Select(r => r.Id), ct);

        return new AiccReviewDetail(
            runs.Select(r => ToRunView(r, costs.TryGetValue(r.Id, out var cost) ? cost : (decimal?)null,
                waiting.TryGetValue(r.Id, out var since) ? since : (DateTimeOffset?)null)).ToList(),
            findings.Select(ToFindingView).ToList(), snapshots);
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

    private static AiccReviewRunView ToRunView(AiccReviewRun r, decimal? costUsd = null, DateTimeOffset? batchSubmittedAt = null)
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
            r.StartedBy, r.StartedAt, r.CompletedAt, costUsd,
            r.Status == "failed" && r.Result is null && (r.DegradedReason ?? "").StartsWith(FallbackNotApproved, StringComparison.Ordinal), batchSubmittedAt);
    }
}

/// <summary>Picks up queued reviews in the ai-worker (cost-bearing, so it runs only there). Idle while the review switch is off. Up to
/// <c>aicc.review.parallel_runs</c> lanes work at once (bulk review, 8 Dec 2026); each claim is atomic (queued to running), so two lanes never take the same run.</summary>
public sealed class AiccReviewWorker(IServiceScopeFactory scopes, ILogger<AiccReviewWorker> logger) : BackgroundService
{
    private const int MaxLanes = 4;

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(Enumerable.Range(0, MaxLanes).Select(lane => LaneAsync(lane, stoppingToken)));

    private async Task LaneAsync(int lane, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                // A lane above the admin's setting idles; lowering the setting takes effect once that lane's current run ends.
                if (Tunables.AiccReviewEnabled.Value && lane < Tunables.AiccReviewParallelRuns.Value)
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
