using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <param name="Batch">Run the job's anthropic-row calls as Anthropic Message Batches (about half price, each answer up to 24 h). Ignored while
/// aicc.batch.enabled is off. The service does not discount <paramref name="EstimatedCostUsd"/>: a caller that wants the batch price shown uses
/// <see cref="AiccBatch.Discount"/> on the anthropic part of its own estimate.</param>
public sealed record AiccCreateJobRequest(
    string AgentId, string Kind, string IdempotencyKey, string? InputJson, string[]? Steps, string? BundleId,
    decimal? EstimatedCostUsd, decimal? SpendCapUsd, bool Batch = false);

public sealed record AiccJobView(
    string Id, string AgentId, string BundleId, string Kind, string Status, string? ErrorCode, string? ErrorMessage,
    decimal EstimatedCostUsd, decimal SpendCapUsd, string? ResultAssetVersionId, string CreatedBy,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt);

/// <summary><paramref name="CostUsd"/> = the recorded cost of this step's calls in the ledger (null when it made none).</summary>
public sealed record AiccJobStepView(
    string Id, int Ordinal, string Name, string Status, int AttemptCount, int MaxAttempts, string? ErrorMessage,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, decimal? CostUsd = null);

/// <summary><paramref name="BatchWaitingSince"/> = while the job runs and one of its calls waits on an Anthropic batch: when that batch was submitted.</summary>
public sealed record AiccJobDetail(AiccJobView Job, IReadOnlyList<AiccJobStepView> Steps, decimal SpentUsd, DateTimeOffset? BatchWaitingSince = null);

/// <summary>What a step handler sees. The bundle is the exact one the job was pinned to when it was created.</summary>
public sealed record AiccStepContext(AiccJob Job, AiccJobStep Step, AiccReleaseBundle Bundle, string? PreviousOutputJson);

public sealed record AiccStepResult(bool Succeeded, string? OutputJson = null, string? Error = null, bool Retryable = true, string? ResultAssetVersionId = null);

/// <summary>One executable step of a job, found by step name. Handlers must be idempotent: a retry of the same step key must not
/// duplicate assets or ledger entries.</summary>
public interface IAiccStepHandler
{
    string StepName { get; }
    Task<AiccStepResult> ExecuteAsync(AiccStepContext context, CancellationToken ct);
}

/// <summary>Does nothing and succeeds. Lets an operator prove a job's wiring (create, run, resume) without any provider call.</summary>
public sealed class AiccNoopStepHandler : IAiccStepHandler
{
    public string StepName => "noop";

    public Task<AiccStepResult> ExecuteAsync(AiccStepContext context, CancellationToken ct)
        => Task.FromResult(new AiccStepResult(true, "{\"noop\":true}"));
}

/// <summary>Ordered, resumable, idempotent jobs with bounded retries, partial re-runs and cancellation (ARCH-03, AT-G7, AT-X7).</summary>
public interface IAiccJobService
{
    Task<AiccJobDetail> CreateAsync(AiccCreateJobRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccJobView>> ListAsync(string? status, string? agentId, int take, CancellationToken ct);
    Task<AiccJobDetail> GetAsync(string jobId, CancellationToken ct);
    Task<AiccJobDetail> RunAsync(string jobId, AiccActor actor, CancellationToken ct);
    Task<AiccJobDetail> ResumeAsync(string jobId, AiccActor actor, CancellationToken ct, bool wait = false);

    /// <summary>Asks for a queued job to be run by the ai-worker and returns at once. This is how the admin screens run jobs.</summary>
    Task<AiccJobDetail> RequestRunAsync(string jobId, AiccActor actor, CancellationToken ct);

    /// <summary>Worker entry: stops jobs left running by a crashed worker, then runs the oldest requested job. True when one was handled.</summary>
    Task<bool> ProcessNextRequestedAsync(CancellationToken ct);
    Task<AiccJobDetail> CancelAsync(string jobId, AiccActor actor, CancellationToken ct);
}

public sealed class AiccJobService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccLedgerService ledger,
    IEnumerable<IAiccStepHandler> handlers) : IAiccJobService
{
    private const int MaxSteps = 50;

    /// <summary>The job error code of a run stopped because the Command Centre's daily or monthly dollar limit is reached (owner cost brief, 2 Dec 2026).</summary>
    public const string BudgetCapReached = "budget_cap_reached";

    public async Task<AiccJobDetail> CreateAsync(AiccCreateJobRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Creating a job needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            throw ApiException.Validation("aicc_idempotency_required", "An idempotency key of 1 to 128 characters is required.");
        if (string.IsNullOrWhiteSpace(request.Kind) || request.Kind.Length > 48)
            throw ApiException.Validation("aicc_job_kind_invalid", "A job kind of 1 to 48 characters is required.");
        var stepNames = (request.Steps ?? new[] { "noop" }).Select(s => s?.Trim() ?? "").ToArray();
        if (stepNames.Length is 0 or > MaxSteps || stepNames.Any(s => s.Length is 0 or > 64))
            throw ApiException.Validation("aicc_steps_invalid", $"A job needs 1 to {MaxSteps} steps with names of 1 to 64 characters.");
        var input = string.IsNullOrWhiteSpace(request.InputJson) ? "{}" : request.InputJson.Trim();
        if (!AiccJson.IsValid(input, allowArray: true))
            throw ApiException.Validation("aicc_input_invalid", "The job input must be valid JSON.");

        var existing = await db.AiccJobs.AsNoTracking().FirstOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null) return await GetAsync(existing.Id, ct);

        return await tx.RunAsync(async () =>
        {
            // Re-check under the lock: a concurrent request with the same key may have created the job since the first look.
            var raced = await db.AiccJobs.AsNoTracking().Where(j => j.IdempotencyKey == request.IdempotencyKey).Select(j => j.Id).FirstOrDefaultAsync(ct);
            if (raced is not null) return await GetAsync(raced, ct);

            var agent = await db.AiccAgents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == request.AgentId, ct)
                        ?? throw ApiException.NotFound("aicc_agent_not_found", "That agent does not exist.");
            if (agent.Activation != AiccActivation.Active)
                throw ApiException.Conflict("aicc_agent_not_active",
                    $"{agent.DisplayName} is {agent.Activation.ToUpperInvariant()}: it cannot run jobs until its dependencies are met and it is activated.");

            // A job pins the exact bundle it starts with: the one named, else the agent's staging pointer, else its draft pointer.
            var bundleId = request.BundleId;
            if (string.IsNullOrWhiteSpace(bundleId))
            {
                var pointers = await db.AiccEnvironmentPointers.AsNoTracking().Where(p => p.AgentId == agent.Id).ToListAsync(ct);
                bundleId = (pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Staging)
                            ?? pointers.FirstOrDefault(p => p.Environment == AiccEnvironments.Draft))?.BundleId;
            }

            if (string.IsNullOrWhiteSpace(bundleId))
                throw ApiException.Conflict("aicc_no_bundle", "The agent has no bundle yet. Create a draft bundle first.");
            var bundleExists = await db.AiccReleaseBundles.AsNoTracking().AnyAsync(b => b.Id == bundleId && b.AgentId == agent.Id && !b.IsRetired, ct);
            if (!bundleExists) throw ApiException.NotFound("aicc_bundle_not_found", "That bundle does not exist for this agent or is retired.");

            var now = DateTimeOffset.UtcNow;
            var cap = request.SpendCapUsd ?? (decimal)Tunables.AiccJobDefaultSpendCapUsd.Value;
            if (cap < 0) throw ApiException.Validation("aicc_cap_invalid", "The spend cap cannot be negative.");
            if (cap > 1_000_000m || (request.EstimatedCostUsd ?? 0m) > 1_000_000m)
                throw ApiException.Validation("aicc_cost_invalid", "Cost figures may not exceed 1,000,000 USD.");
            var job = new AiccJob
            {
                Id = Guid.NewGuid().ToString("N"), AgentId = agent.Id, BundleId = bundleId, Kind = request.Kind.Trim(),
                Status = AiccJobStatuses.Queued, IdempotencyKey = request.IdempotencyKey, InputJson = input,
                EstimatedCostUsd = Math.Max(0, request.EstimatedCostUsd ?? 0), SpendCapUsd = cap,
                CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccJobs.Add(job);
            // "Run as batch" (owner audit round 2): recorded beside the job, only while the batch switch is on; the model caller reads it for every step.
            var batch = request.Batch && AiccBatch.Enabled;
            if (batch) db.AiccDocuments.Add(AiccBatch.JobFlag(job.Id, actor.Id, now));

            var maxAttempts = Tunables.AiccJobMaxStepAttempts.Value;
            for (var i = 0; i < stepNames.Length; i++)
            {
                db.AiccJobSteps.Add(new AiccJobStep
                {
                    Id = Guid.NewGuid().ToString("N"), JobId = job.Id, Ordinal = i + 1, Name = stepNames[i],
                    IdempotencyKey = $"{job.Id}:{i + 1}:{stepNames[i]}", MaxAttempts = maxAttempts,
                });
            }

            await audit.AppendAsync(actor, "job.created", "job", job.Id, null,
                new { job.AgentId, job.BundleId, job.Kind, steps = stepNames, job.EstimatedCostUsd, job.SpendCapUsd, batch }, null, ct);
            await db.SaveChangesAsync(ct);
            return await GetAsync(job.Id, ct);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccJobView>> ListAsync(string? status, string? agentId, int take, CancellationToken ct)
    {
        var query = db.AiccJobs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(j => j.Status == status);
        if (!string.IsNullOrWhiteSpace(agentId)) query = query.Where(j => j.AgentId == agentId);
        var rows = await query.OrderByDescending(j => j.CreatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<AiccJobDetail> GetAsync(string jobId, CancellationToken ct)
    {
        var job = await db.AiccJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct)
                  ?? throw ApiException.NotFound("aicc_job_not_found", "That job does not exist.");
        var steps = await db.AiccJobSteps.AsNoTracking().Where(s => s.JobId == jobId).OrderBy(s => s.Ordinal).ToListAsync(ct);
        var spent = await ledger.SumJobCostAsync(jobId, ct);
        // The actual cost of each step, from the ledger rows its calls wrote.
        var stepRows = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.JobId == jobId && l.StepId != null)
            .Select(l => new { l.StepId, l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
        var stepCost = stepRows.GroupBy(l => l.StepId!).ToDictionary(g => g.Key, g => g.Sum(l => l.ActualChargeUsd ?? l.EstimatedCostUsd));
        var waiting = job.Status == AiccJobStatuses.Running
            ? await AiccBatch.WaitingSinceAsync(db, new[] { jobId }, ct)
            : new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        return new AiccJobDetail(
            ToView(job),
            steps.Select(s => ToStepView(s) with { CostUsd = stepCost.TryGetValue(s.Id, out var cost) ? cost : (decimal?)null }).ToList(),
            spent,
            waiting.TryGetValue(jobId, out var since) ? since : (DateTimeOffset?)null);
    }

    public async Task<AiccJobDetail> RunAsync(string jobId, AiccActor actor, CancellationToken ct)
    {
        if (actor.IsHuman && !actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Running a job needs the Content Editor role.");
        // A batch job's answers can take up to 24 hours: a person's "run and wait" becomes a request the ai-worker performs.
        if (actor.IsHuman && AiccBatch.Enabled && await AiccBatch.IsJobBatchedAsync(db, jobId, ct)) return await RequestRunAsync(jobId, actor, ct);
        var job = await ClaimAsync(jobId, [AiccJobStatuses.Queued, AiccJobStatuses.RunRequested], actor, ct);
        try
        {
            await ExecuteStepsAsync(job, actor, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A cancel (or another admin action, or a handler's own entity) lost a write race while a step ran. ParkAsync clears the
            // poisoned tracker and re-reads the job: a real cancel stays cancelled, anything still Running is parked for a resume.
            await ParkAsync(jobId, actor);
        }
        catch (Exception)
        {
            // Any other failure mid-run (the request ended, the database refused a write, a read timed out): park the job so it can be
            // resumed instead of staying Running forever, then let the error reach the caller.
            await ParkAsync(jobId, actor);
            throw;
        }

        return await GetAsync(jobId, ct);
    }

    private async Task ExecuteStepsAsync(AiccJob job, AiccActor actor, CancellationToken ct)
    {
        var jobId = job.Id;
        var bundle = await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == job.BundleId, ct)
                     ?? throw ApiException.Conflict("aicc_bundle_missing", "The bundle this job was pinned to no longer exists.");
        var steps = await db.AiccJobSteps.Where(s => s.JobId == jobId).OrderBy(s => s.Ordinal).ToListAsync(ct);
        string? previousOutput = steps.LastOrDefault(s => s.Status == AiccStepStatuses.Succeeded)?.OutputJson;

        foreach (var step in steps)
        {
            if (step.Status is AiccStepStatuses.Succeeded or AiccStepStatuses.Skipped)
            {
                previousOutput = step.OutputJson ?? previousOutput;
                continue;
            }

            // Re-read the job between steps so a cancel request or a spend cap stops the run before the next (possibly paid) step.
            await db.Entry(job).ReloadAsync(ct);
            if (job.Status == AiccJobStatuses.Cancelled) return;
            if (job.SpendCapUsd > 0)
            {
                var spent = await ledger.SumJobCostAsync(job.Id, ct);
                if (AiccSpendDecision.Decide(0m, 0m, 0m, 0m, 0m, spent, job.SpendCapUsd, 0m, null) == AiccSpendVerdict.StopJobCap)
                {
                    await FinishAsync(job, AiccJobStatuses.Blocked, actor, "spend_cap_reached",
                        $"The recorded cost ({spent:0.####} USD) reached the cap of {job.SpendCapUsd:0.####} USD.", ct);
                    return;
                }
            }

            var handler = handlers.FirstOrDefault(h => string.Equals(h.StepName, step.Name, StringComparison.Ordinal));
            var succeeded = false;
            AiccBudgetBlock? budget = null;
            while (step.AttemptCount < step.MaxAttempts)
            {
                step.AttemptCount++;
                step.Status = AiccStepStatuses.Running;
                step.StartedAt ??= DateTimeOffset.UtcNow;
                step.ErrorMessage = null;
                await db.SaveChangesAsync(ct);

                AiccStepResult result;
                try
                {
                    result = handler is null
                        ? new AiccStepResult(false, null, $"No handler is registered for step '{step.Name}'.", Retryable: false)
                        : await handler.ExecuteAsync(new AiccStepContext(job, step, bundle, previousOutput), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result = new AiccStepResult(false, null, ex is ApiException api ? api.Message : $"The step failed ({ex.GetType().Name}).", Retryable: true);
                }

                if (result.Succeeded)
                {
                    step.Status = AiccStepStatuses.Succeeded;
                    step.OutputJson = result.OutputJson;
                    step.CompletedAt = DateTimeOffset.UtcNow;
                    if (!string.IsNullOrWhiteSpace(result.ResultAssetVersionId)) job.ResultAssetVersionId = result.ResultAssetVersionId;
                    previousOutput = result.OutputJson ?? previousOutput;
                    await db.SaveChangesAsync(ct);
                    succeeded = true;
                    break;
                }

                step.Status = AiccStepStatuses.Failed;
                step.ErrorMessage = Clip(result.Error ?? "The step failed.", 1000);
                await db.SaveChangesAsync(ct);
                // A step refused because the daily or monthly dollar limit is reached is not retried: every further paid call would be refused too. Only a real
                // refusal by a limit is reported as one (owner audit round 2, item 4): any other failure keeps its own reason, even when a limit is also near.
                budget = AiccSpendGuard.IsCapRefusal(result.Error) ? new AiccBudgetBlock(BudgetCapReached, result.Error!) : null;
                if (budget is not null || !result.Retryable) break;
                // A job cancelled while the step ran (for example while it waited on a batch) is not retried.
                await db.Entry(job).ReloadAsync(ct);
                if (job.Status == AiccJobStatuses.Cancelled) return;
            }

            if (!succeeded)
            {
                if (budget is not null)
                    await FinishAsync(job, AiccJobStatuses.Blocked, actor, BudgetCapReached,
                        "Blocked for budget at step " + step.Ordinal + " (" + step.Name + "). " + budget.Message + " Resume the job once the limit allows it.", ct);
                else
                    await FinishAsync(job, AiccJobStatuses.Failed, actor, "step_failed", $"Step {step.Ordinal} ({step.Name}) failed: {step.ErrorMessage}", ct);
                return;
            }
        }

        await db.Entry(job).ReloadAsync(ct);
        if (job.Status == AiccJobStatuses.Running) await FinishAsync(job, AiccJobStatuses.Completed, actor, null, null, ct);
    }

    /// <summary>Best effort: marks a job that was left Running by an interrupted run as Paused. Resume then restarts from the interrupted step.</summary>
    private async Task ParkAsync(string jobId, AiccActor actor)
    {
        try
        {
            db.ChangeTracker.Clear();
            var none = CancellationToken.None;
            var job = await db.AiccJobs.FirstOrDefaultAsync(j => j.Id == jobId, none);
            if (job is null || job.Status != AiccJobStatuses.Running) return;
            await FinishAsync(job, AiccJobStatuses.Paused, actor, "interrupted",
                "The run was interrupted before it finished. Resume it to continue from the interrupted step.", none);
        }
        catch
        {
            // The job stays Running; an admin can still cancel it. Nothing more can safely be done here.
        }
    }

    public async Task<bool> ProcessNextRequestedAsync(CancellationToken ct)
    {
        var cutoff = AiccHash.NowMicros().AddMinutes(-Tunables.AiccJobStaleMinutes.Value);
        var stale = await db.AiccJobs.AsNoTracking().Where(j => j.Status == AiccJobStatuses.Running && j.UpdatedAt < cutoff).Select(j => j.Id).Take(5).ToListAsync(ct);
        foreach (var staleId in stale) await ParkAsync(staleId, AiccActor.System());

        var id = await db.AiccJobs.AsNoTracking().Where(j => j.Status == AiccJobStatuses.RunRequested).OrderBy(j => j.UpdatedAt).Select(j => j.Id).FirstOrDefaultAsync(ct);
        if (id is null) return false;
        try
        {
            await RunAsync(id, AiccActor.System(), ct);
        }
        catch (ApiException)
        {
            // Another worker claimed it, or it is no longer runnable: nothing to do.
        }

        return true;
    }

    public async Task<AiccJobDetail> RequestRunAsync(string jobId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Running a job needs the Content Editor role.");
        await tx.RunAsync(async () =>
        {
            var job = await db.AiccJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
                      ?? throw ApiException.NotFound("aicc_job_not_found", "That job does not exist.");
            if (job.Status == AiccJobStatuses.RunRequested || job.Status == AiccJobStatuses.Running) return;
            if (job.Status != AiccJobStatuses.Queued)
                throw ApiException.Conflict("aicc_job_not_runnable", $"A {job.Status} job cannot be started. Resume it if it failed or paused.");
            var before = new { job.Status };
            job.Status = AiccJobStatuses.RunRequested;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            job.Version++;
            await audit.AppendAsync(actor, "job.run_requested", "job", job.Id, before, new { job.Status }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(jobId, ct);
    }

    public async Task<AiccJobDetail> ResumeAsync(string jobId, AiccActor actor, CancellationToken ct, bool wait = false)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Resuming a job needs the Content Editor role.");
        await tx.RunAsync(async () =>
        {
            var job = await db.AiccJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
                      ?? throw ApiException.NotFound("aicc_job_not_found", "That job does not exist.");
            if (job.Status is not (AiccJobStatuses.Failed or AiccJobStatuses.Paused or AiccJobStatuses.Blocked))
                throw ApiException.Conflict("aicc_job_not_resumable", $"A {job.Status} job cannot be resumed.");
            if (job.Kind == ReadingFactory.AiccRd.WriteJob)
            {
                var recovered = ReadingFactory.AiccRdService.RecoveryId(job.Id);
                if (await db.AiccDocuments.AnyAsync(d => d.Kind == ReadingFactory.AiccRdService.EditKind && d.Id == recovered, ct))
                    throw ApiException.Conflict("aicc_job_not_resumable", "The saved passages already have an editorial draft. Open that draft for review.");
            }

            // Only the failed step is reset: steps that already succeeded are never repeated, so no duplicate asset or ledger entry appears.
            var failed = await db.AiccJobSteps.Where(s => s.JobId == jobId && (s.Status == AiccStepStatuses.Failed || s.Status == AiccStepStatuses.Running)).ToListAsync(ct);
            foreach (var step in failed)
            {
                step.Status = AiccStepStatuses.Pending;
                step.AttemptCount = 0;
                step.MaxAttempts = Tunables.AiccJobMaxStepAttempts.Value;
                step.ErrorMessage = null;
                step.CompletedAt = null;
            }

            var before = new { job.Status, job.ErrorCode };
            job.Status = AiccJobStatuses.Queued;
            job.ErrorCode = null;
            job.ErrorMessage = null;
            job.CompletedAt = null;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            job.Version++;
            await audit.AppendAsync(actor, "job.resumed", "job", job.Id, before, new { job.Status, resetSteps = failed.Count }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return wait ? await RunAsync(jobId, actor, ct) : await RequestRunAsync(jobId, actor, ct);
    }

    public async Task<AiccJobDetail> CancelAsync(string jobId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Cancelling a job needs the Content Editor role.");
        await tx.RunAsync(async () =>
        {
            var job = await db.AiccJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
                      ?? throw ApiException.NotFound("aicc_job_not_found", "That job does not exist.");
            if (job.Status is AiccJobStatuses.Completed or AiccJobStatuses.Cancelled)
                throw ApiException.Conflict("aicc_job_finished", $"A {job.Status} job cannot be cancelled.");

            var before = new { job.Status };
            job.Status = AiccJobStatuses.Cancelled;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.UpdatedAt = job.CompletedAt.Value;
            job.Version++;
            await audit.AppendAsync(actor, "job.cancelled", "job", job.Id, before, new { job.Status }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(jobId, ct);
    }

    // internals

    /// <summary>Moves a job to running. The concurrency token makes two simultaneous runners impossible: the second one loses.</summary>
    private async Task<AiccJob> ClaimAsync(string jobId, string[] allowedFrom, AiccActor actor, CancellationToken ct)
    {
        try
        {
            return await tx.RunAsync(async () =>
            {
                var job = await db.AiccJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct)
                          ?? throw ApiException.NotFound("aicc_job_not_found", "That job does not exist.");
                if (!allowedFrom.Contains(job.Status, StringComparer.Ordinal))
                    throw ApiException.Conflict("aicc_job_not_runnable", $"A {job.Status} job cannot be started. Resume it if it failed or paused.");
                var before = new { job.Status };
                job.Status = AiccJobStatuses.Running;
                job.StartedAt ??= DateTimeOffset.UtcNow;
                job.UpdatedAt = DateTimeOffset.UtcNow;
                job.Version++;
                await audit.AppendAsync(actor, "job.started", "job", job.Id, before, new { job.Status }, null, ct);
                await db.SaveChangesAsync(ct);
                return job;
            }, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ApiException.Conflict("aicc_job_busy", "Another worker just picked this job up.");
        }
    }

    private async Task FinishAsync(AiccJob job, string status, AiccActor actor, string? errorCode, string? errorMessage, CancellationToken ct)
    {
        await tx.RunAsync(async () =>
        {
            var before = new { job.Status };
            job.Status = status;
            job.ErrorCode = errorCode;
            job.ErrorMessage = errorMessage is null ? null : Clip(errorMessage, 1000);
            job.CompletedAt = status == AiccJobStatuses.Completed ? DateTimeOffset.UtcNow : job.CompletedAt;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            job.Version++;
            await audit.AppendAsync(actor, $"job.{status}", "job", job.Id, before, new { job.Status, job.ErrorCode, job.ResultAssetVersionId }, errorMessage, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static AiccJobView ToView(AiccJob j)
        => new(j.Id, j.AgentId, j.BundleId, j.Kind, j.Status, j.ErrorCode, j.ErrorMessage, j.EstimatedCostUsd, j.SpendCapUsd,
            j.ResultAssetVersionId, j.CreatedBy, j.CreatedAt, j.UpdatedAt, j.StartedAt, j.CompletedAt);

    private static AiccJobStepView ToStepView(AiccJobStep s)
        => new(s.Id, s.Ordinal, s.Name, s.Status, s.AttemptCount, s.MaxAttempts, s.ErrorMessage, s.StartedAt, s.CompletedAt);
}
