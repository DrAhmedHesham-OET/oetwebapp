using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin API of the AI Command Centre (owner specification v2.1, 12 Nov 2026). Permission tiers follow the spec's matrix:
/// reading and running reviews = <c>AdminAiccReview</c>; drafting, jobs and rulebook drafts = <c>AdminAiccEdit</c>; approving,
/// publishing, activating bundles and the audit log = <c>AdminSystemAdmin</c> (Super Admin). The services enforce the same rules again,
/// so the API, not the user interface, is the gate. Nothing here touches candidate marking or any candidate-facing runtime.
/// </summary>
public static class AiCommandCentreEndpoints
{
    public sealed record BundleRequest(
        string? Label, string? ModelConfigJson, string? PromptText, string? RulebookVersion, string? ReviewPolicyJson,
        string? OutputSchemaJson, string? KnowledgeSourcesJson, string? ReleaseNotes);

    public sealed record PromoteRequest(string BundleId, string Environment, string Reason);
    public sealed record RollbackPointerRequest(string Environment, string Reason);
    public sealed record ActivationRequest(string Activation, string Reason);
    public sealed record JobRequest(string AgentId, string Kind, string IdempotencyKey, string? InputJson, string[]? Steps, string? BundleId, decimal? EstimatedCostUsd, decimal? SpendCapUsd, bool? Batch = null);
    public sealed record AssetRequest(string Skill, string? Profession, string AssetType, string? Topic, string? Difficulty, string Title, string ContentJson, string? SourceBundleId, string? RulebookVersion, bool RequiresSecondApproval);
    public sealed record VersionRequest(string ContentJson, string? ParentVersionId, string? SourceBundleId, string? RulebookVersion);
    public sealed record TransitionRequest(string To, string? Reason);
    public sealed record ApproveRequest(string? OverrideReason);
    public sealed record PublishRequest(AiccPublishTarget[]? Targets);
    public sealed record UnpublishRequest(bool ConfirmedWhereUsed, string Reason);
    public sealed record AssetRollbackRequest(string TargetVersionId, bool ConfirmedWhereUsed, string Reason);
    /// <summary><c>ConfirmSpend</c> = the person accepted the "this will cost about $X" question; <c>AllowFallback</c> = the person approved the reviewers' fallback models for this one review.</summary>
    public sealed record ReviewRequest(string? Profile, string? BundleId, bool? ConfirmSpend = null, bool? AllowFallback = null, bool? Batch = null, bool? ReReview = null);
    public sealed record StopReviewRequest(string? Reason);
    public sealed record AdjudicateRequest(string Decision, string Reason);

    public static IEndpointRouteBuilder MapAiCommandCentre(this IEndpointRouteBuilder admin)
    {
        var g = admin.MapGroup("/ai-command-centre");

        // ── Overview and vocabulary ─────────────────────────────────────────
        g.MapGet("/overview", async (LearnerDbContext db, IAiccRegistryService registry, CancellationToken ct) =>
            {
                var agents = await registry.ListAgentsAsync(ct);
                var since = DateTimeOffset.UtcNow.AddHours(-24);
                var jobCounts = await db.AiccJobs.AsNoTracking().GroupBy(j => j.Status)
                    .Select(x => new { status = x.Key, count = x.Count() }).ToListAsync(ct);
                var recentDone = await db.AiccJobs.AsNoTracking().CountAsync(j => j.Status == AiccJobStatuses.Completed && j.CompletedAt >= since, ct);
                var assetCounts = await (from a in db.AiccAssets.AsNoTracking()
                                         join v in db.AiccAssetVersions.AsNoTracking() on a.CurrentVersionId equals v.Id
                                         where a.AssetType != "qa_case"
                                         group v by v.Status into grp
                                         select new { status = grp.Key, count = grp.Count() }).ToListAsync(ct);
                var ledgerToday = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since)
                    // The provider's own charge wins over the platform's estimate wherever it was reported (the same rule as the spend limits and the ledger totals).
                    .GroupBy(l => 1).Select(x => new { calls = x.Count(), cost = x.Sum(l => l.ActualChargeUsd ?? l.EstimatedCostUsd), failures = x.Count(l => l.Status != "ok") })
                    .FirstOrDefaultAsync(ct);
                var openCritical = await db.AiccFindings.AsNoTracking().CountAsync(f => f.Status == AiccFindingStatuses.Open
                    && (f.Severity == AiccSeverities.Critical || f.Severity == AiccSeverities.High), ct);

                return Results.Ok(new
                {
                    specVersion = "2.1",
                    agents,
                    jobs = new { byStatus = jobCounts, completedLast24h = recentDone },
                    assets = new { byCurrentStatus = assetCounts, awaitingApproval = assetCounts.Where(a => a.status is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings).Sum(a => a.count) },
                    review = new { openCriticalOrHigh = openCritical },
                    // costUsd = charge where reported, otherwise the estimate. estimatedCostUsd keeps its name for the existing screen and now carries the same figure.
                    ledgerLast24h = new { calls = ledgerToday?.calls ?? 0, costUsd = ledgerToday?.cost ?? 0m, estimatedCostUsd = ledgerToday?.cost ?? 0m, failures = ledgerToday?.failures ?? 0 },
                });
            })
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/state-machine", () => Results.Ok(new
            {
                statuses = AiccStateMachine.AllStatuses,
                transitions = AiccStateMachine.AllStatuses.Select(s => new
                {
                    from = s,
                    to = AiccStateMachine.NextStates(s).Select(t => new { status = t, authority = AiccStateMachine.RequiredAuthority(s, t).ToString().ToLowerInvariant() }),
                }),
                severities = AiccSeverities.All,
                reviewProfiles = AiccReviewProfiles.All,
            }))
            .WithAdminRead("AdminAiccReview");

        // ── Agents, bundles, pointers ───────────────────────────────────────
        g.MapGet("/agents", async (IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(new { items = await registry.ListAgentsAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/agents/{agentId}", async (string agentId, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.GetAgentAsync(agentId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/agents/{agentId}/bundles/{bundleId}", async (string agentId, string bundleId, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.GetBundleAsync(agentId, bundleId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/agents/{agentId}/compare", async (string agentId, string fromBundle, string toBundle, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.CompareAsync(agentId, fromBundle, toBundle, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/agents/{agentId}/bundles", async (string agentId, BundleRequest body, HttpContext http, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.CreateBundleAsync(agentId,
                    new AiccCreateBundleRequest(body.Label, body.ModelConfigJson, body.PromptText, body.RulebookVersion, body.ReviewPolicyJson,
                        body.OutputSchemaJson, body.KnowledgeSourcesJson, body.ReleaseNotes),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/agents/{agentId}/promote", async (string agentId, PromoteRequest body, HttpContext http, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.PromoteAsync(agentId, body.BundleId, body.Environment, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/agents/{agentId}/activation", async (string agentId, ActivationRequest body, HttpContext http, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.SetActivationAsync(agentId, body.Activation, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/agents/{agentId}/rollback", async (string agentId, RollbackPointerRequest body, HttpContext http, IAiccRegistryService registry, CancellationToken ct)
                => Results.Ok(await registry.RollbackAsync(agentId, body.Environment, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Jobs ────────────────────────────────────────────────────────────
        g.MapGet("/jobs", async (string? status, string? agentId, int? take, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(new { items = await jobs.ListAsync(status, agentId, take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/jobs/{jobId}", async (string jobId, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(await jobs.GetAsync(jobId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/jobs", async (JobRequest body, HttpContext http, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(await jobs.CreateAsync(
                    new AiccCreateJobRequest(body.AgentId, body.Kind, body.IdempotencyKey, body.InputJson, body.Steps, body.BundleId, body.EstimatedCostUsd, body.SpendCapUsd,
                        body.Batch ?? false),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // The screens request a run and the ai-worker performs it (model calls take minutes). wait=true runs inside the request: short jobs only.
        g.MapPost("/jobs/{jobId}/run", async (string jobId, bool? wait, HttpContext http, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(wait == true
                    ? await jobs.RunAsync(jobId, AiccActor.FromPrincipal(http.User), ct)
                    : await jobs.RequestRunAsync(jobId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/jobs/{jobId}/resume", async (string jobId, bool? wait, HttpContext http, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(await jobs.ResumeAsync(jobId, AiccActor.FromPrincipal(http.User), ct, wait == true)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/jobs/{jobId}/cancel", async (string jobId, HttpContext http, IAiccJobService jobs, CancellationToken ct)
                => Results.Ok(await jobs.CancelAsync(jobId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // ── Usage ledger ────────────────────────────────────────────────────
        g.MapGet("/ledger", async (string? groupBy, DateTimeOffset? since, DateTimeOffset? until, IAiccLedgerService ledger, CancellationToken ct) =>
            {
                var end = (until ?? DateTimeOffset.UtcNow).ToUniversalTime();
                var start = (since ?? end.AddDays(-7)).ToUniversalTime();
                return Results.Ok(new { groupKeys = AiccLedgerService.GroupKeys, report = await ledger.ReportAsync(start, end, groupBy ?? "day", ct) });
            })
            .WithAdminRead("AdminAiccReview");

        // One page of the calls in a range, newest first, each with every recorded field (never a key).
        g.MapGet("/ledger/calls", async (DateTimeOffset? from, DateTimeOffset? to, int? skip, int? take, IAiccLedgerService ledger, CancellationToken ct) =>
            {
                var range = LedgerRange(from, to);
                return Results.Ok(await ledger.CallsAsync(range.Start, range.End, skip ?? 0, take ?? 50, ct));
            })
            .WithAdminRead("AdminAiccReview");

        // Every call of a range as a CSV file, streamed in batches. Super Admin only. Cells a spreadsheet would read as a formula are written as text; no secret is in it.
        g.MapGet("/ledger/export.csv", (DateTimeOffset? from, DateTimeOffset? to, IAiccLedgerService ledger, CancellationToken ct) =>
            {
                var range = LedgerRange(from, to);
                var name = "aicc-ledger-" + range.Start.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + range.End.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".csv";
                return Results.Stream(stream => ledger.WriteCsvAsync(stream, range.Start, range.End, ct), "text/csv; charset=utf-8", name);
            })
            .WithAdminRead("AdminSystemAdmin");

        // ── Assets and versions ─────────────────────────────────────────────
        g.MapGet("/assets", async (string? skill, string? status, string? search, int? take, string? assetType, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(new { items = await assets.ListAsync(skill, status, search, take ?? 50, ct, assetType) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/assets/{assetId}", async (string assetId, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.GetAsync(assetId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/assets/{assetId}/where-used", async (string assetId, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(new { items = await assets.WhereUsedAsync(assetId, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/versions/{versionId}", async (string versionId, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.GetVersionAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // Everything the one-screen workflow shows about a version: the state in plain words, the exact approval blockers, the checks, every action with the reason it
        // is not allowed now, the recorded approval and the estimated cost of the next paid step. Database reads only: it never starts a model call.
        g.MapGet("/versions/{versionId}/approval-status", async (string versionId, string? profile, bool? batch, HttpContext http, IAiccAssetService assets, IAiccReviewService reviews, CancellationToken ct) =>
            {
                var status = await assets.GetApprovalStatusAsync(versionId, AiccActor.FromPrincipal(http.User), ct);
                try
                {
                    var estimate = await reviews.EstimateReviewAsync(versionId, profile ?? AiccReviewProfiles.Standard, null, ct, batch == true);
                    return Results.Ok(status with { ReviewEstimate = estimate });
                }
                catch (ApiException ex)
                {
                    // No review can be planned for this version as it stands (for example no bundle or no review policy). "Start review" would be refused for the same
                    // reason, so the button says so instead of the whole status failing.
                    var actions = status.Actions
                        .Select(a => a.Key == "start_review" && a.Allowed ? a with { Allowed = false, Reason = ex.Message } : a)
                        .ToList();
                    return Results.Ok(status with { Actions = actions, ReviewEstimateNote = ex.Message });
                }
            })
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/assets", async (AssetRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.CreateAssetAsync(
                    new AiccCreateAssetRequest(body.Skill, body.Profession, body.AssetType, body.Topic, body.Difficulty, body.Title, body.ContentJson,
                        body.SourceBundleId, body.RulebookVersion, body.RequiresSecondApproval),
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/assets/{assetId}/versions", async (string assetId, VersionRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.AddVersionAsync(assetId, body.ContentJson, body.ParentVersionId, body.SourceBundleId, body.RulebookVersion,
                    AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/versions/{versionId}/transition", async (string versionId, TransitionRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.TransitionAsync(versionId, body.To, AiccActor.FromPrincipal(http.User), body.Reason, ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/versions/{versionId}/approve", async (string versionId, ApproveRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.ApproveAsync(versionId, AiccActor.FromPrincipal(http.User), body.OverrideReason, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/versions/{versionId}/stage", async (string versionId, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.StageAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/versions/{versionId}/publish", async (string versionId, PublishRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.PublishAsync(versionId, body.Targets ?? [], AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/versions/{versionId}/unpublish", async (string versionId, UnpublishRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.UnpublishAsync(versionId, body.ConfirmedWhereUsed, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/assets/{assetId}/rollback", async (string assetId, AssetRollbackRequest body, HttpContext http, IAiccAssetService assets, CancellationToken ct)
                => Results.Ok(await assets.RollbackAsync(assetId, body.TargetVersionId, body.ConfirmedWhereUsed, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Validators, independent review, findings (spec section 05) ──────
        g.MapPost("/versions/{versionId}/validate", async (string versionId, HttpContext http, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.ValidateAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/versions/{versionId}/review", async (string versionId, ReviewRequest body, HttpContext http, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.StartReviewAsync(versionId, body.Profile ?? AiccReviewProfiles.Standard, body.BundleId, AiccActor.FromPrincipal(http.User), ct,
                    body.ConfirmSpend ?? false, body.AllowFallback ?? false, body.Batch ?? false, body.ReReview ?? false)))
            .WithAdminWrite("AdminAiccReview");

        // Stops a queued or running review (for example one orphaned by a restart) and returns the version to code-validated so a review can start again.
        g.MapPost("/versions/{versionId}/review/stop", async (string versionId, StopReviewRequest? body, HttpContext http, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.StopReviewAsync(versionId, body?.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Releases a version whose review failed for a technical reason back to code-validated, so Start review resumes the same run (reviewers that already
        // answered are not paid again). Refused for a version blocked by its content, its checks or a person.
        g.MapPost("/versions/{versionId}/review/retry", async (string versionId, HttpContext http, IAiccReviewService reviews, CancellationToken ct) =>
            {
                await reviews.ReleaseFailedReviewAsync(versionId, AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new { versionId, status = AiccAssetStatuses.CodeValidated });
            })
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/versions/{versionId}/reviews", async (string versionId, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.GetReviewsAsync(versionId, includeSnapshots: false, ct)))
            .WithAdminRead("AdminAiccReview");

        // Every reviewer's full visible input and output: Super Admin audit only (SIGN-04).
        g.MapGet("/versions/{versionId}/reviews/snapshots", async (string versionId, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.GetReviewsAsync(versionId, includeSnapshots: true, ct)))
            .WithAdminRead("AdminSystemAdmin");

        g.MapPost("/findings/{findingId}/adjudicate", async (string findingId, AdjudicateRequest body, HttpContext http, IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(await reviews.AdjudicateAsync(findingId, body.Decision, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/review-inbox", async (IAiccReviewService reviews, CancellationToken ct)
                => Results.Ok(new { items = await reviews.InboxAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        // What must be switched on before a model review can run, read from the live tunables (never a secret).
        g.MapGet("/review-readiness", () => Results.Ok(new
            {
                reviewEnabled = Tunables.AiccReviewEnabled.Value,
                allowedProviders = Tunables.AiccReviewAllowedProviders.Value,
                writingPaidCallsAllowed = Tunables.AiccWritingPaidCallsAllowed.Value,
                maxCorrectionLoops = Tunables.AiccReviewMaxCorrectionLoops.Value,
                minorFindingsLimit = Tunables.AiccReviewMinorFindingsLimit.Value,
                tunablesPage = "/admin/settings/tunables",
            }))
            .WithAdminRead("AdminAiccReview");

        // Whether "Run as batch" is offered (Anthropic Message Batches: about half price, answered within the maximum wait). Live tunables only.
        g.MapGet("/batch/status", () => Results.Ok(new
            {
                enabled = AiccBatch.Enabled,
                discountPercent = AiccBatch.DiscountPercent,
                maxWaitHours = Tunables.AiccBatchMaxWaitHours.Value,
            }))
            .WithAdminRead("AdminAiccReview");

        // The single Readiness / Fix setup checklist: exact reasons per factory (writing | speaking | assess). Writes nothing and calls no provider.
        g.MapGet("/setup", async (string? factory, IAiccSetupService setup, CancellationToken ct)
                => Results.Ok(await setup.ReportAsync(factory ?? AiccSetupFactories.Writing, ct)))
            .WithAdminRead("AdminAiccReview");

        // Applies the safe fixes (switches, allowed providers, protective daily limit, bundle with reviewer policy, activation). Super Admin only; audited with a reason.
        // It never calls a paid provider and never touches candidate marking.
        g.MapPost("/setup/apply", async (AiccSetupApplyRequest body, HttpContext http, IAiccSetupService setup, CancellationToken ct)
                => Results.Ok(await setup.ApplyAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // On-demand proof of the engine's own rules through the real pure functions. Writes nothing, calls no provider, never runs in CI.
        g.MapPost("/self-check", () => Results.Ok(AiccSelfCheck.Run()))
            .WithAdminWrite("AdminAiccReview");

        // ── Audit log (Super Admin; append-only, hash-chained) ──────────────
        g.MapGet("/audit", async (string? entityKind, string? entityId, long? beforeSeq, int? take, LearnerDbContext db, CancellationToken ct) =>
            {
                var query = db.AiccAuditEntries.AsNoTracking().AsQueryable();
                if (!string.IsNullOrWhiteSpace(entityKind)) query = query.Where(a => a.EntityKind == entityKind);
                if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(a => a.EntityId == entityId);
                if (beforeSeq is not null) query = query.Where(a => a.Seq < beforeSeq);
                var rows = await query.OrderByDescending(a => a.Seq).Take(Math.Clamp(take ?? 100, 1, 500))
                    .Select(a => new { a.Seq, a.Id, a.Actor, a.ActorName, a.ActorRole, a.Action, a.EntityKind, a.EntityId, a.BeforeJson, a.AfterJson, a.Reason, a.OccurredAt, a.Hash })
                    .ToListAsync(ct);
                return Results.Ok(new { items = rows });
            })
            .WithAdminRead("AdminSystemAdmin");

        g.MapGet("/audit/verify", async (IAiccAuditService audit, CancellationToken ct)
                => Results.Ok(await audit.VerifyChainAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        // ── Modules (each owns its routes and permission tiers) ─────────────
        g.MapAiccQa();
        g.MapAiccPlayground();
        g.MapAiccLibrary();
        g.MapAiccKnowledge();
        g.MapAiccFoundations();
        g.MapAiccWriting();
        g.MapAiccSpeaking();
        g.MapAiccBulk();
        g.MapAiccReading();

        return admin;
    }

    /// <summary>The range of a ledger read: up to now and the seven days before it unless the request says otherwise. Refused before anything is streamed when it runs backwards.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End) LedgerRange(DateTimeOffset? since, DateTimeOffset? until)
    {
        var end = (until ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var start = (since ?? end.AddDays(-7)).ToUniversalTime();
        if (end < start) throw ApiException.Validation("aicc_range_invalid", "The end of the range is before its start.");
        return (start, end);
    }
}
