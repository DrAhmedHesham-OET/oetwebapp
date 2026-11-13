using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

internal static class AiccQaTargets
{
    public static AiccQaThresholds Current()
        => new(Tunables.AiccQaSensitivityTargetPct.Value, Tunables.AiccQaMaxFalseAlarmPct.Value, Tunables.AiccQaMinPlantedSample.Value, Tunables.AiccQaMinCleanSample.Value);
}

/// <summary>Reviewer performance measurement (spec section 05, AT-W3, AT-G7, AT-X7, AT-X10): runs golden and regression cases through the REAL validators and
/// the REAL review engine, then scores what the reviewers found against what was planted. Starting a run only creates the QA assets, validates them and queues
/// their reviews; the paid reviewer calls happen in the ai-worker, and the metrics are computed live and read-only from the finished reviews.</summary>
public interface IAiccQaEvaluationService
{
    Task<AiccQaEvaluationPreview> PreviewAsync(AiccQaEvaluationRequest request, CancellationToken ct);
    Task<AiccQaEvaluationDetail> StartAsync(AiccQaEvaluationRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccQaEvaluationSummary>> ListAsync(int take, CancellationToken ct);
    Task<AiccQaEvaluationDetail> GetAsync(string id, CancellationToken ct);

    /// <summary>Archives the QA assets of a run whose reviews are finished (the version status moves to archived; findings and review runs stay).</summary>
    Task<AiccQaArchiveOutcome> ArchiveCasesAsync(string id, AiccActor actor, CancellationToken ct);

    Task<AiccQaOverview> OverviewAsync(CancellationToken ct);
    Task<IReadOnlyList<AiccQaCaseHistoryItem>> CaseHistoryAsync(string caseId, CancellationToken ct);

    /// <summary>"Convert to regression case" from a defect a run missed (F13, AT-X10).</summary>
    Task<AiccQaRegressionDetail> RegressionFromMissedAsync(AiccQaFromMissedRequest request, AiccActor actor, CancellationToken ct);
}

public sealed class AiccQaEvaluationService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccAssetService assets,
    IAiccReviewService reviews,
    IAiccQaCaseService cases,
    IAiccSpendGuard spend,
    IEnumerable<IAiccDynamicRoleRunner> dynamicRunners) : IAiccQaEvaluationService
{
    private static readonly TimeSpan InterruptedAfter = TimeSpan.FromMinutes(5);

    private sealed record PlannedEntry(
        string CaseId, string CaseKind, string Variant, string Name, string Skill, string? Profession, string ContentJson, bool IsClean, bool IsCanary,
        IReadOnlyList<AiccQaDefect> Defects);

    private sealed record RolePlan(string? Problem, IReadOnlyList<string> Roles);

    private sealed record Plan(
        string Profile, string? BundleId, IReadOnlyList<PlannedEntry> Entries, IReadOnlyList<AiccQaPreviewRow> Rows, IReadOnlyList<string> Blockers,
        int ModelCalls, int CaseCount, decimal SpentToday, double DailyCap);

    private sealed record RunFacts(
        AiccDocument Doc, AiccQaEvalBody Body, IReadOnlyList<AiccQaEntryFacts> Entries, IReadOnlyList<AiccQaCostFact> Costs, IReadOnlyList<AiccQaBundleRef> Bundles);

    private sealed record FindingRow(string Id, string AssetVersionId, string Role, string? Provider, string? Model, string Severity, string Category, string Anchor, string Status);

    private sealed record LedgerRow(string Id, string ReviewRunId, string Provider, string? Model, decimal Estimated, decimal? Actual, int LatencyMs, string Status);

    // ── Preview and start ───────────────────────────────────────────────────

    public async Task<AiccQaEvaluationPreview> PreviewAsync(AiccQaEvaluationRequest request, CancellationToken ct)
    {
        var plan = await BuildPlanAsync(request, ct);
        var notes = new List<string>
        {
            "Model calls are counted one per reviewer role for each entry. A reviewer whose answer cannot be read is asked once more, and a fallback model adds a call, so the real count can be higher.",
            "No dollar figure is guessed here: the cost of a run is read from the ledger after it runs and shown with the results. The daily dollar limit is checked before every single paid call.",
        };
        return new AiccQaEvaluationPreview(
            plan.Profile, plan.CaseCount, plan.Entries.Count, plan.ModelCalls, plan.Rows, plan.SpentToday, plan.DailyCap,
            Tunables.AiccReviewEnabled.Value, Tunables.AiccReviewAllowedProviders.Value, plan.Blockers, notes);
    }

    public async Task<AiccQaEvaluationDetail> StartAsync(AiccQaEvaluationRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Starting an evaluation needs the Content Editor role.");
        var plan = await BuildPlanAsync(request, ct);
        if (plan.Blockers.Count > 0) throw ApiException.Conflict("aicc_qa_evaluation_blocked", string.Join(" ", plan.Blockers));

        var name = AiccQaDocs.Clip(AiccQaDocs.Blank(request.Name) ?? $"Evaluation {DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC", 160);
        var body = new AiccQaEvalBody
        {
            Name = name, Profile = plan.Profile, BundleId = plan.BundleId, StartedBy = actor.Id, StartedByName = actor.Name, Notes = AiccQaDocs.Blank(request.Notes),
            ExpectedModelCalls = plan.ModelCalls,
            Entries = plan.Entries.Select(planned => new AiccQaEvalEntry
            {
                CaseId = planned.CaseId, CaseKind = planned.CaseKind, Variant = planned.Variant, Name = planned.Name, Skill = planned.Skill,
                IsClean = planned.IsClean, IsCanary = planned.IsCanary, Defects = planned.Defects.ToList(),
            }).ToList(),
        };

        // The run is recorded first and updated after every case, so a request that dies half way leaves an honest, visible record.
        var doc = AiccQaDocs.New(AiccQaKinds.EvaluationRun, plan.BundleId, AiccQaStates.Starting, body, actor);
        db.AiccDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var docId = doc.Id;

        for (var i = 0; i < plan.Entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var planned = plan.Entries[i];
            var entry = body.Entries[i];
            try
            {
                var created = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
                    planned.Skill, planned.Profession, AiccQaConstants.QaAssetType, $"qa-lab:{docId}", null,
                    AiccQaDocs.Clip(AiccQaConstants.TitlePrefix + planned.Name, 256), planned.ContentJson, body.BundleId, null, false), actor, ct);
                var versionId = created.Asset.CurrentVersionId
                                ?? throw ApiException.Conflict("aicc_qa_no_version", "The QA asset was created without a version.");
                entry.AssetId = created.Asset.Id;
                entry.VersionId = versionId;
                await SaveProgressAsync(docId, body, ct);

                var validation = await reviews.ValidateAsync(versionId, actor, ct);
                entry.ValidatorStatus = validation.Status;
                if (validation.Status == AiccAssetStatuses.CodeValidated)
                {
                    var run = await reviews.StartReviewAsync(versionId, body.Profile, body.BundleId, actor, ct);
                    entry.ReviewRunId = run.Id;
                }
            }
            catch (ApiException ex)
            {
                // One case that cannot start (for example a missing reviewer role in the bundle) never stops the others.
                entry.StartError = AiccQaDocs.Clip(ex.Message, 500);
                db.ChangeTracker.Clear();
            }

            await SaveProgressAsync(docId, body, ct);
        }

        var queued = body.Entries.Count(item => item.ReviewRunId is not null);
        var validatorBlocked = body.Entries.Count(item => item.ValidatorStatus == AiccAssetStatuses.Blocked);
        var errors = body.Entries.Count(item => item.StartError is not null);
        await tx.RunAsync(async () =>
        {
            var tracked = await db.AiccDocuments.FirstAsync(row => row.Id == docId, ct);
            AiccQaDocs.Write(tracked, body);
            tracked.Status = AiccQaStates.Started;
            await audit.AppendAsync(actor, "qa.evaluation_started", "qa_evaluation", docId, null,
                new { body.Name, body.Profile, body.BundleId, entries = body.Entries.Count, queued, validatorBlocked, errors, body.ExpectedModelCalls }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return await GetAsync(docId, ct);
    }

    private async Task SaveProgressAsync(string docId, AiccQaEvalBody body, CancellationToken ct)
    {
        var json = JsonSupport.Serialize(body);
        var now = DateTimeOffset.UtcNow;
        await db.AiccDocuments.Where(row => row.Id == docId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.BodyJson, json).SetProperty(row => row.UpdatedAt, now), ct);
    }

    private static List<string> CleanIds(IReadOnlyList<string>? ids)
        => (ids ?? Array.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToList();

    private RolePlan PlanRoles(string profile, string skill)
    {
        var plan = AiccReviewPolicies.PlanFor(profile, skill);
        var missing = plan.DynamicRoles.Where(role => !dynamicRunners.Any(runner => runner.Role == role && runner.AppliesTo(skill))).ToList();
        var problem = missing.Count == 0
            ? null
            : $"A {profile} review of {skill} content also needs {string.Join(", ", missing.Select(AiccRoles.Label))}, which do not exist yet, so it could only end degraded. Use the Light profile until they are built.";
        return new RolePlan(problem, plan.ModelRoles);
    }

    private async Task<Plan> BuildPlanAsync(AiccQaEvaluationRequest request, CancellationToken ct)
    {
        var profile = (request.Profile ?? AiccReviewProfiles.Standard).Trim().ToLowerInvariant();
        if (!AiccReviewProfiles.All.Contains(profile, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_profile_invalid", "The review profile must be light, standard or deep.");
        var goldenIds = CleanIds(request.CaseIds);
        var regressionIds = CleanIds(request.RegressionIds);
        var total = goldenIds.Count + regressionIds.Count;
        if (total == 0) throw ApiException.Validation("aicc_qa_no_cases", "Choose at least one golden or regression case.");
        var maxCases = Tunables.AiccQaMaxCasesPerRun.Value;
        if (total > maxCases)
            throw ApiException.Validation("aicc_qa_too_many_cases", $"One evaluation run may include at most {maxCases} cases (Tunables: Most cases in one evaluation run). You chose {total}.");

        var bundleId = AiccQaDocs.Blank(request.BundleId);
        if (bundleId is not null && !await db.AiccReleaseBundles.AsNoTracking().AnyAsync(b => b.Id == bundleId, ct))
            throw ApiException.NotFound("aicc_bundle_not_found", "That bundle does not exist.");

        var goldenDocs = goldenIds.Count == 0
            ? new List<AiccDocument>()
            : await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.GoldenCase && goldenIds.Contains(row.Id)).ToListAsync(ct);
        var regressionDocs = regressionIds.Count == 0
            ? new List<AiccDocument>()
            : await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.RegressionCase && regressionIds.Contains(row.Id)).ToListAsync(ct);
        var missing = goldenIds.Except(goldenDocs.Select(found => found.Id), StringComparer.Ordinal)
            .Concat(regressionIds.Except(regressionDocs.Select(found => found.Id), StringComparer.Ordinal)).ToList();
        if (missing.Count > 0) throw ApiException.NotFound("aicc_qa_case_not_found", $"These cases do not exist: {string.Join(", ", missing)}.");

        var entries = new List<PlannedEntry>();
        var rows = new List<AiccQaPreviewRow>();
        var blockers = new List<string>();
        var modelCalls = 0;
        var anyWriting = false;

        foreach (var id in goldenIds)
        {
            var source = goldenDocs.First(found => found.Id == id);
            var body = AiccQaDocs.Read<AiccQaCaseBody>(source);
            var rolePlan = PlanRoles(profile, body.Skill);
            var problem = source.Status != AiccQaStates.Active ? "This case is archived." : rolePlan.Problem;
            anyWriting |= body.Skill == AiccSkills.Writing;
            entries.Add(new PlannedEntry(id, AiccQaCaseKinds.Golden, AiccQaVariants.Case, body.Name, body.Skill, body.Profession, body.ContentJson, body.IsClean, body.IsCanary, body.ExpectedDefects));
            modelCalls += rolePlan.Roles.Count;
            rows.Add(new AiccQaPreviewRow(id, AiccQaCaseKinds.Golden, body.Name, body.Skill, body.IsClean, rolePlan.Roles.Count, rolePlan.Roles, problem));
            if (problem is not null) blockers.Add($"\"{body.Name}\": {problem}");
        }

        foreach (var id in regressionIds)
        {
            var source = regressionDocs.First(found => found.Id == id);
            var body = AiccQaDocs.Read<AiccQaRegressionBody>(source);
            var rolePlan = PlanRoles(profile, body.Skill);
            var problem = source.Status != AiccQaStates.Active ? "This regression case is archived." : rolePlan.Problem;
            anyWriting |= body.Skill == AiccSkills.Writing;
            entries.Add(new PlannedEntry(id, AiccQaCaseKinds.Regression, AiccQaVariants.Defective, $"{body.Name} (defective version)", body.Skill, body.Profession,
                body.ContentJson, false, false, body.ExpectedDefects));
            var variants = 1;
            if (!string.IsNullOrWhiteSpace(body.CorrectedContentJson))
            {
                entries.Add(new PlannedEntry(id, AiccQaCaseKinds.Regression, AiccQaVariants.Corrected, $"{body.Name} (corrected version)", body.Skill, body.Profession,
                    body.CorrectedContentJson, true, false, []));
                variants = 2;
            }

            modelCalls += rolePlan.Roles.Count * variants;
            rows.Add(new AiccQaPreviewRow(id, AiccQaCaseKinds.Regression, body.Name, body.Skill, false, rolePlan.Roles.Count * variants, rolePlan.Roles, problem));
            if (problem is not null) blockers.Add($"\"{body.Name}\": {problem}");
        }

        if (!Tunables.AiccReviewEnabled.Value)
            blockers.Insert(0, "Model reviews are switched off. Turn on 'Run independent model reviews' on the Tunables page when you want them.");
        if (Tunables.AiccReviewAllowedProviders.Value.Count == 0)
            blockers.Add("No provider is allowed yet. Add one under 'Providers the Command Centre may call' on the Tunables page.");
        if (anyWriting && !Tunables.AiccWritingPaidCallsAllowed.Value)
            blockers.Add("Paid model reviews of Writing content are off (the $0 Writing rule). Turn on 'Allow paid provider calls for Writing content' only if you decide to.");
        var spent = await spend.SpentTodayAsync(ct);
        var cap = Tunables.AiccDailySpendCapUsd.Value;
        if (cap > 0 && (double)spent >= cap)
            blockers.Add($"Today's recorded spend ({spent:0.####} USD) has reached the daily limit of {cap:0.####} USD.");

        return new Plan(profile, bundleId, entries, rows, blockers, modelCalls, total, spent, cap);
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AiccQaEvaluationSummary>> ListAsync(int take, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.EvaluationRun)
            .OrderByDescending(row => row.CreatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return docs.Select(row => ToSummary(row, AiccQaDocs.Read<AiccQaEvalBody>(row))).ToList();
    }

    public async Task<AiccQaEvaluationDetail> GetAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.EvaluationRun, ct)
                  ?? throw ApiException.NotFound("aicc_qa_evaluation_not_found", "That evaluation does not exist.");
        var facts = (await LoadFactsAsync(new[] { doc }, ct))[0];
        var scored = AiccQaScoring.Evaluate(facts.Entries, facts.Costs, AiccQaTargets.Current());

        var views = new List<AiccQaEntryView>(facts.Entries.Count);
        for (var i = 0; i < facts.Entries.Count; i++)
        {
            var fact = facts.Entries[i];
            var stored = facts.Body.Entries[i];
            var outcome = scored.Outcomes[i];
            views.Add(new AiccQaEntryView(
                fact.CaseId, fact.CaseKind, fact.Variant, stored.Name, fact.IsClean, fact.IsCanary, fact.State, stored.StartError, stored.ValidatorStatus,
                stored.AssetId, stored.VersionId, stored.ReviewRunId, fact.FinalResult, fact.Degraded, fact.Findings.Count,
                fact.Findings.Count(finding => AiccQaScoring.IsBlockingSeverity(finding.Severity)), outcome.Defects, outcome.FalseAlarm));
        }

        var interrupted = doc.Status == AiccQaStates.Starting && DateTimeOffset.UtcNow - doc.UpdatedAt > InterruptedAfter;
        var inProgress = scored.Metrics.Pending > 0 || (doc.Status == AiccQaStates.Starting && !interrupted);
        return new AiccQaEvaluationDetail(ToSummary(doc, facts.Body), facts.Bundles, views, scored.Metrics, inProgress, interrupted, facts.Body.Notes,
            facts.Body.ExpectedModelCalls, AiccQaMatching.RuleText);
    }

    public async Task<AiccQaOverview> OverviewAsync(CancellationToken ct)
    {
        var goldenRows = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.GoldenCase)
            .Select(row => new { row.Status, row.BodyJson }).ToListAsync(ct);
        int active = 0, archived = 0, planted = 0, clean = 0, canary = 0;
        foreach (var row in goldenRows)
        {
            if (row.Status == AiccQaStates.Archived)
            {
                archived++;
                continue;
            }

            var body = JsonSupport.Deserialize(row.BodyJson, new AiccQaCaseBody());
            active++;
            if (body.IsClean) clean++;
            else planted++;
            if (body.IsCanary) canary++;
        }

        var regressions = await db.AiccDocuments.AsNoTracking().CountAsync(row => row.Kind == AiccQaKinds.RegressionCase && row.Status == AiccQaStates.Active, ct);
        var runCount = await db.AiccDocuments.AsNoTracking().CountAsync(row => row.Kind == AiccQaKinds.EvaluationRun, ct);
        var reported = await db.AiccDocuments.AsNoTracking().CountAsync(row => row.Kind == AiccQaKinds.ReleaseIncident && row.Status == AiccQaStates.Reported, ct);
        var confirmed = await db.AiccDocuments.AsNoTracking().CountAsync(row => row.Kind == AiccQaKinds.ReleaseIncident && row.Status == AiccQaStates.Confirmed, ct);
        var samplingBodies = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.SamplingRecord && row.Status == AiccQaStates.Pending)
            .Select(row => row.BodyJson).ToListAsync(ct);
        var pendingItems = samplingBodies.Sum(json => JsonSupport.Deserialize(json, new AiccQaSamplingBody()).Items.Count(item => item.HumanStatus == AiccQaStates.Pending));

        var recentDocs = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.EvaluationRun)
            .OrderByDescending(row => row.CreatedAt).Take(Tunables.AiccQaOverviewRuns.Value).ToListAsync(ct);
        var targets = AiccQaTargets.Current();
        var trend = new List<AiccQaTrendPoint>();
        foreach (var facts in await LoadFactsAsync(recentDocs, ct))
        {
            var scored = AiccQaScoring.Evaluate(facts.Entries, facts.Costs, targets);
            var m = scored.Metrics;
            trend.Add(new AiccQaTrendPoint(
                facts.Doc.Id, facts.Body.Name, facts.Body.Profile, facts.Doc.CreatedAt, facts.Bundles.Select(b => $"{b.AgentId} #{b.Number}").ToList(),
                m.Finished, m.Pending, m.PlantedCriticalHigh, m.PlantedCriticalHighDetected, m.Sensitivity, m.CleanCases, m.FalseAlarms, m.FalseAlarmRate,
                m.Target.Verdict, m.CanaryCriticalHighDefects, m.CanaryDetected, m.TotalCostUsd,
                m.ByModel.Select(g => new AiccQaModelPoint(g.Key, g.PlantedCriticalHigh, g.Detected, g.Sensitivity, g.CleanCases, g.FalseAlarms)).ToList()));
        }

        var lastPerProfile = trend.Where(point => point.Finished > 0).GroupBy(point => point.Profile, StringComparer.Ordinal)
            .Select(byProfile => byProfile.OrderByDescending(point => point.CreatedAt).First()).OrderBy(point => point.Profile, StringComparer.Ordinal).ToList();

        var spentToday = await spend.SpentTodayAsync(ct);
        return new AiccQaOverview(
            active, archived, planted, clean, canary, regressions, runCount, reported, confirmed, pendingItems,
            Tunables.AiccReviewEnabled.Value, Tunables.AiccWritingPaidCallsAllowed.Value, Tunables.AiccReviewAllowedProviders.Value, spentToday,
            Tunables.AiccDailySpendCapUsd.Value, trend, lastPerProfile, targets, AiccQaMatching.RuleText);
    }

    public async Task<IReadOnlyList<AiccQaCaseHistoryItem>> CaseHistoryAsync(string caseId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(caseId) || caseId.Length > 64) throw ApiException.Validation("aicc_qa_case_invalid", "A case id is required.");
        var docs = await db.AiccDocuments.AsNoTracking()
            .Where(row => row.Kind == AiccQaKinds.EvaluationRun && row.BodyJson.Contains(caseId))
            .OrderByDescending(row => row.CreatedAt).Take(100).ToListAsync(ct);
        var targets = AiccQaTargets.Current();
        var items = new List<AiccQaCaseHistoryItem>();
        foreach (var facts in await LoadFactsAsync(docs, ct))
        {
            var scored = AiccQaScoring.Evaluate(facts.Entries, facts.Costs, targets);
            for (var i = 0; i < facts.Entries.Count; i++)
            {
                var entry = facts.Entries[i];
                if (entry.CaseId != caseId) continue;
                var outcome = scored.Outcomes[i];
                items.Add(new AiccQaCaseHistoryItem(
                    facts.Doc.Id, facts.Body.Name, facts.Body.Profile, facts.Doc.CreatedAt, entry.Variant, entry.State, entry.FinalResult,
                    outcome.Defects.Count, outcome.Defects.Count(result => result.Detected), outcome.FalseAlarm,
                    outcome.Defects.Where(result => !result.Detected && !(entry.ValidatorBlocked && !result.Defect.MachineCheckable))
                        .Select(result => result.Defect.Description).ToList()));
            }
        }

        return items;
    }

    // ── Cleanup and conversion ──────────────────────────────────────────────

    public async Task<AiccQaArchiveOutcome> ArchiveCasesAsync(string id, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Archiving the QA assets of a run needs the Content Editor role.");
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.EvaluationRun, ct)
                  ?? throw ApiException.NotFound("aicc_qa_evaluation_not_found", "That evaluation does not exist.");
        var body = AiccQaDocs.Read<AiccQaEvalBody>(doc);
        var versionIds = body.Entries.Where(entry => entry.VersionId is not null).Select(entry => entry.VersionId!).Distinct(StringComparer.Ordinal).ToList();
        var statuses = versionIds.Count == 0
            ? new Dictionary<string, string>()
            : await db.AiccAssetVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).Select(v => new { v.Id, v.Status }).ToDictionaryAsync(v => v.Id, v => v.Status, ct);

        int done = 0, already = 0, running = 0, failed = 0;
        var messages = new List<string>();
        foreach (var versionId in versionIds)
        {
            if (!statuses.TryGetValue(versionId, out var status)) continue;
            if (status == AiccAssetStatuses.Archived)
            {
                already++;
                continue;
            }

            if (status == AiccAssetStatuses.InReview)
            {
                running++;
                continue;
            }

            if (!AiccStateMachine.CanTransition(status, AiccAssetStatuses.Archived) || AiccStateMachine.IsApprovedOrLater(status))
            {
                failed++;
                messages.Add($"A version in status '{status}' cannot be archived from the lab.");
                continue;
            }

            try
            {
                await assets.TransitionAsync(versionId, AiccAssetStatuses.Archived, actor, "QA lab evaluation finished", ct);
                done++;
            }
            catch (ApiException ex)
            {
                failed++;
                messages.Add(AiccQaDocs.Clip(ex.Message, 300));
                db.ChangeTracker.Clear();
            }
        }

        await tx.RunAsync(async () =>
        {
            var tracked = await db.AiccDocuments.FirstAsync(row => row.Id == id, ct);
            var current = AiccQaDocs.Read<AiccQaEvalBody>(tracked);
            if (running == 0 && failed == 0)
            {
                current.CasesArchived = true;
                current.CasesArchivedAt = DateTimeOffset.UtcNow;
                AiccQaDocs.Write(tracked, current);
            }

            await audit.AppendAsync(actor, "qa.evaluation_cases_archived", "qa_evaluation", id, null, new { archived = done, already, stillRunning = running, failed }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return new AiccQaArchiveOutcome(done, already, running, failed, messages);
    }

    public async Task<AiccQaRegressionDetail> RegressionFromMissedAsync(AiccQaFromMissedRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Converting a missed defect needs the Content Editor role.");
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == request.EvaluationId && row.Kind == AiccQaKinds.EvaluationRun, ct)
                  ?? throw ApiException.NotFound("aicc_qa_evaluation_not_found", "That evaluation does not exist.");
        var run = (await LoadFactsAsync(new[] { doc }, ct))[0];
        var scored = AiccQaScoring.Evaluate(run.Entries, run.Costs, AiccQaTargets.Current());

        var index = -1;
        for (var i = 0; i < run.Entries.Count; i++)
        {
            var candidate = run.Entries[i];
            if (candidate.CaseId == request.CaseId && candidate.CaseKind == AiccQaCaseKinds.Golden && !candidate.IsClean)
            {
                index = i;
                break;
            }
        }

        if (index < 0) throw ApiException.NotFound("aicc_qa_entry_not_found", "That planted case is not part of this evaluation.");
        var entry = run.Entries[index];
        if (entry.State != AiccQaEntryState.Finished)
            throw ApiException.Conflict("aicc_qa_entry_not_finished", "That case's review has not finished yet, so nothing can be called missed.");

        var wanted = CleanIds(request.DefectIds);
        var missed = scored.Outcomes[index].Defects
            .Where(result => !result.Detected && !(entry.ValidatorBlocked && !result.Defect.MachineCheckable)
                             && (wanted.Count == 0 || wanted.Contains(result.Defect.Id, StringComparer.Ordinal)))
            .Select(result => result.Defect).ToList();
        if (missed.Count == 0)
            throw ApiException.Conflict("aicc_qa_nothing_missed", "That case had no missed defect in this run, so there is nothing to convert.");

        var caseDoc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == request.CaseId && row.Kind == AiccQaKinds.GoldenCase, ct)
                      ?? throw ApiException.NotFound("aicc_qa_case_not_found", "The golden case no longer exists.");
        var caseBody = AiccQaDocs.Read<AiccQaCaseBody>(caseDoc);
        var missedBy = entry.Participants
            .Select(part => new AiccQaReviewerRef { Role = part.Role, Provider = part.Provider, Model = part.Model })
            .ToList();

        var input = new AiccQaRegressionInput(
            Name: AiccQaDocs.Clip(AiccQaDocs.Blank(request.Name) ?? $"Missed in {run.Body.Name}: {caseBody.Name}", 200),
            Skill: caseBody.Skill,
            Profession: caseBody.Profession,
            AssetType: caseBody.AssetType,
            ContentJson: caseBody.ContentJson,
            CorrectedContentJson: AiccQaDocs.Blank(request.CorrectedContentJson),
            ExpectedDefects: missed.Select(defect => new AiccQaDefectInput(defect.Id, defect.Category, defect.Severity, defect.Anchor, defect.Description, defect.MachineCheckable)).ToList(),
            SourceKind: "missed_defect",
            SourceRef: $"{request.EvaluationId}:{request.CaseId}",
            SourceVersionId: run.Body.Entries[index].VersionId,
            MissedBy: missedBy,
            ReviewProfile: run.Body.Profile,
            BundleId: run.Body.BundleId ?? run.Bundles.FirstOrDefault()?.Id,
            Notes: AiccQaDocs.Clip($"Created from evaluation '{run.Body.Name}'. Missed defect(s): {string.Join("; ", missed.Select(defect => defect.Description))}", 2000));
        return await cases.CreateRegressionAsync(input, actor, ct);
    }

    // ── Facts ───────────────────────────────────────────────────────────────

    private static string EntryKey(AiccQaEvalEntry entry) => $"{entry.CaseKind}:{entry.CaseId}:{entry.Variant}";

    private static AiccQaEvaluationSummary ToSummary(AiccDocument doc, AiccQaEvalBody body)
        => new(doc.Id, body.Name, body.Profile, body.BundleId, doc.Status ?? "", body.Entries.Count, body.Entries.Count(entry => entry.StartError is not null),
            body.StartedBy, body.StartedByName, doc.CreatedAt, body.CasesArchived);

    private static (string State, string? FinalResult, bool Degraded, bool ValidatorBlocked) Classify(AiccQaEvalEntry entry, AiccReviewRun? review)
    {
        if (entry.StartError is not null || entry.VersionId is null) return (AiccQaEntryState.NotStarted, null, false, false);
        if (entry.ValidatorStatus == AiccAssetStatuses.Blocked) return (AiccQaEntryState.Finished, AiccAssetStatuses.Blocked, false, true);
        if (review is null) return (AiccQaEntryState.NotStarted, null, false, false);
        if (review.Status is "queued" or "running") return (AiccQaEntryState.Pending, null, false, false);
        return (AiccQaEntryState.Finished, review.Result, review.Degraded || review.Status == "failed", false);
    }

    /// <summary>Reads, in five queries for any number of runs, everything the scorer needs: review runs, findings, the reviewer snapshots that tell which
    /// role made which paid call, and the ledger entries.</summary>
    private async Task<IReadOnlyList<RunFacts>> LoadFactsAsync(IReadOnlyList<AiccDocument> docs, CancellationToken ct)
    {
        var bodies = docs.Select(row => AiccQaDocs.Read<AiccQaEvalBody>(row)).ToList();
        var allEntries = bodies.SelectMany(b => b.Entries).ToList();
        var versionIds = allEntries.Where(entry => entry.VersionId is not null).Select(entry => entry.VersionId!).Distinct(StringComparer.Ordinal).ToList();
        var reviewRunIds = allEntries.Where(entry => entry.ReviewRunId is not null).Select(entry => entry.ReviewRunId!).Distinct(StringComparer.Ordinal).ToList();

        var runs = versionIds.Count == 0
            ? new List<AiccReviewRun>()
            : await db.AiccReviewRuns.AsNoTracking().Where(r => versionIds.Contains(r.AssetVersionId)).ToListAsync(ct);
        var findings = versionIds.Count == 0
            ? new List<FindingRow>()
            : await db.AiccFindings.AsNoTracking().Where(f => versionIds.Contains(f.AssetVersionId))
                .Select(f => new FindingRow(f.Id, f.AssetVersionId, f.ReviewerRole, f.Provider, f.Model, f.Severity, f.Category, f.LocationSpan, f.Status)).ToListAsync(ct);
        var ledger = reviewRunIds.Count == 0
            ? new List<LedgerRow>()
            : await db.AiccLedgerEntries.AsNoTracking().Where(l => l.ReviewRunId != null && reviewRunIds.Contains(l.ReviewRunId))
                .Select(l => new LedgerRow(l.Id, l.ReviewRunId!, l.Provider, l.Model, l.EstimatedCostUsd, l.ActualChargeUsd, l.LatencyMs, l.Status)).ToListAsync(ct);
        var roleByLedger = reviewRunIds.Count == 0
            ? new Dictionary<string, string>()
            : await db.AiccReviewerInputSnapshots.AsNoTracking().Where(s => s.LedgerEntryId != null && reviewRunIds.Contains(s.ReviewRunId))
                .ToDictionaryAsync(s => s.LedgerEntryId!, s => s.Role, ct);

        var bundleIds = runs.Select(r => AiccQaReports.BundleIdOf(r.RequiredRolesJson)).Where(bundle => bundle is not null).Select(bundle => bundle!)
            .Concat(bodies.Where(b => b.BundleId is not null).Select(b => b.BundleId!)).Distinct(StringComparer.Ordinal).ToList();
        var bundleMap = bundleIds.Count == 0
            ? new Dictionary<string, AiccQaBundleRef>()
            : (await db.AiccReleaseBundles.AsNoTracking().Where(b => bundleIds.Contains(b.Id)).Select(b => new AiccQaBundleRef(b.Id, b.AgentId, b.Number, b.Label)).ToListAsync(ct))
                .ToDictionary(b => b.Id, StringComparer.Ordinal);

        var runById = runs.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var findingsByVersion = findings.ToLookup(f => f.AssetVersionId, StringComparer.Ordinal);
        var ledgerByRun = ledger.ToLookup(l => l.ReviewRunId, StringComparer.Ordinal);

        var result = new List<RunFacts>(docs.Count);
        for (var index = 0; index < docs.Count; index++)
        {
            var body = bodies[index];
            var entryFacts = new List<AiccQaEntryFacts>(body.Entries.Count);
            var costFacts = new List<AiccQaCostFact>();
            var usedBundles = new Dictionary<string, AiccQaBundleRef>(StringComparer.Ordinal);
            if (body.BundleId is not null && bundleMap.TryGetValue(body.BundleId, out var requested)) usedBundles[requested.Id] = requested;

            foreach (var entry in body.Entries)
            {
                var key = EntryKey(entry);
                AiccReviewRun? review = null;
                if (entry.ReviewRunId is not null) runById.TryGetValue(entry.ReviewRunId, out review);
                var (state, finalResult, degraded, validatorBlocked) = Classify(entry, review);

                var participants = new List<AiccQaParticipant>();
                if (state == AiccQaEntryState.Finished)
                {
                    participants.Add(new AiccQaParticipant(AiccRoles.CodeValidator, null, null));
                    if (!validatorBlocked && review is not null) participants.AddRange(AiccQaReports.ParseRolesCompleted(review.ReportJson));
                }

                var facts = entry.VersionId is null
                    ? new List<AiccQaFindingFact>()
                    : findingsByVersion[entry.VersionId]
                        .Select(f => new AiccQaFindingFact(f.Id, f.Role, f.Provider, f.Model, f.Severity, f.Category, f.Anchor, f.Status)).ToList();

                if (entry.ReviewRunId is not null)
                {
                    foreach (var call in ledgerByRun[entry.ReviewRunId])
                    {
                        roleByLedger.TryGetValue(call.Id, out var callRole);
                        costFacts.Add(new AiccQaCostFact(key, callRole, call.Provider, call.Model ?? "(unreported)", call.Actual ?? call.Estimated, call.LatencyMs, call.Status != "ok"));
                    }
                }

                if (review is not null)
                {
                    var bundleId = AiccQaReports.BundleIdOf(review.RequiredRolesJson);
                    if (bundleId is not null && bundleMap.TryGetValue(bundleId, out var usedBundle)) usedBundles[usedBundle.Id] = usedBundle;
                }

                entryFacts.Add(new AiccQaEntryFacts(
                    key, entry.CaseId, entry.Name, entry.CaseKind, entry.Variant, entry.IsClean, entry.IsCanary, state, entry.StartError, finalResult, degraded,
                    validatorBlocked, entry.Defects, facts, participants));
            }

            result.Add(new RunFacts(docs[index], body, entryFacts, costFacts, usedBundles.Values.OrderBy(b => b.Number).ToList()));
        }

        return result;
    }
}
