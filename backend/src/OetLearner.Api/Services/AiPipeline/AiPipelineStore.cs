using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>A refused pipeline write. Status/code map straight to the HTTP answer.</summary>
public sealed class AiPipelineException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed record AiPipelineHopInput(
    string Provider,
    string? Model,
    bool Enabled,
    int Attempts,
    int BudgetSeconds,
    string? BenchmarkRunId,
    /// <param name="Effort">The reasoning effort of a grading stage (owner directive 2026-10-21). Null/blank =
    /// the default depth. The stage's effort is saved on every hop and applied to every hop of that stage.</param>
    string? Effort = null);

public sealed record AiPipelineSaveRequest(
    string StageKey,
    bool StageEnabled,
    IReadOnlyList<AiPipelineHopInput> Hops,
    int ExpectedVersion,
    string? Reason,
    string? Confirmation);

public sealed record AiPipelineActor(string Id, string Name);

public sealed record AiPipelineRevisionInfo(
    int Version,
    string Kind,
    bool StageEnabled,
    IReadOnlyList<AiPipelineHop> Hops,
    string? Reason,
    string? ChangedBy,
    DateTimeOffset At);

/// <summary>
/// Reads and writes the saved provider order of each AI pipeline stage (owner directive 2026-10-09).
///
/// Persistence rules: the saved row is authoritative; a read is ONE uncached indexed lookup per run, so every
/// API slot and the worker see a change on their next run; if the database cannot be read the last version this
/// process read successfully is used; the built-in default only creates a missing row (insert-only) or serves the
/// very first read of a process that has never seen the row. No environment variable, boot task or health probe
/// writes to these rows; the only writer is <see cref="SaveAsync"/> / <see cref="RollbackAsync"/>, reached from the
/// audited admin endpoint.
/// </summary>
public interface IAiPipelineStore
{
    /// <summary>Creates any missing stage row from the built-in default (insert-only). <paramref name="liveVoiceOrder"/> is the
    /// environment order in force at first setup, so creating the live voice row never flips today’s order.</summary>
    Task EnsureSeededAsync(IReadOnlyList<string>? liveVoiceOrder, CancellationToken ct);
    Task<AiPipelineStageConfig> ReadAsync(string stageKey, CancellationToken ct);
    Task<AiPipelinePlan> ResolvePlanAsync(string stageKey, CancellationToken ct);
    Task<AiPipelineStageConfig> SaveAsync(AiPipelineSaveRequest request, AiPipelineActor actor, CancellationToken ct);
    Task<AiPipelineStageConfig> RollbackAsync(string stageKey, int toVersion, int expectedVersion, string? reason, AiPipelineActor actor, CancellationToken ct);
    /// <summary>Owner action "Restore built-in order" (for example Max first). Saved as a new version; the previous order stays in history.</summary>
    Task<AiPipelineStageConfig> RestoreDefaultAsync(string stageKey, int expectedVersion, string? reason, AiPipelineActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiPipelineRevisionInfo>> HistoryAsync(string stageKey, int take, CancellationToken ct);

    /// <summary>
    /// Applies every pending scheduled change that has fallen due (one stage, or every stage when null) as an ordinary new
    /// saved version. Idempotent and safe to call from several processes at once: each change is claimed atomically.
    /// Never throws for a scheduling problem (a failed change is recorded on the change itself).
    /// </summary>
    Task ApplyDueSchedulesAsync(string? stageKey, CancellationToken ct);
    Task<IReadOnlyList<AiPipelineScheduleInfo>> ListSchedulesAsync(CancellationToken ct);
    Task<AiPipelineScheduleInfo> CreateScheduleAsync(AiPipelineScheduleRequest request, AiPipelineActor actor, CancellationToken ct);
    Task CancelScheduleAsync(string id, AiPipelineActor actor, CancellationToken ct);
}

public static class AiPipelineScheduleStatus
{
    public const string Pending = "pending";
    public const string Applying = "applying";
    public const string Applied = "applied";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";
}

public sealed record AiPipelineScheduleRequest(
    string StageKey,
    DateTimeOffset EffectiveAt,
    bool StageEnabled,
    IReadOnlyList<AiPipelineHopInput> Hops,
    string? Title,
    string? Reason,
    string? Confirmation);

public sealed record AiPipelineScheduleInfo(
    string Id,
    string StageKey,
    DateTimeOffset EffectiveAt,
    string Status,
    string? Title,
    string? Reason,
    string? Outcome,
    int? AppliedVersion,
    DateTimeOffset? AppliedAt,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    bool StageEnabled,
    IReadOnlyList<AiPipelineHop> Hops);

public sealed class AiPipelineStore(
    LearnerDbContext db,
    IAiProviderRegistry registry,
    IAiProviderRouteApprovalService routeApproval,
    ILogger<AiPipelineStore> logger) : IAiPipelineStore
{
    public const string DisableMaxConfirmation = "DISABLE CLAUDE MAX";

    // Last version this process read successfully, per stage. Used only when the database cannot be read.
    private static readonly ConcurrentDictionary<string, AiPipelineStageConfig> LastKnownGood = new();

    public async Task EnsureSeededAsync(IReadOnlyList<string>? liveVoiceOrder, CancellationToken ct)
    {
        await SeedOwnerSchedulesAsync(ct);
        var existing = await db.AiPipelineStages.AsNoTracking().Select(s => s.StageKey).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var added = false;
        foreach (var key in AiPipelineStageKeys.All.Where(k => !existing.Contains(k)))
        {
            var hops = key == AiPipelineStageKeys.LiveVoice && liveVoiceOrder is { Count: > 0 }
                ? liveVoiceOrder.Select(p => new AiPipelineHop(p, null, true, 1, 0)).ToList()
                : AiPipelineDefaults.For(key);
            db.AiPipelineStages.Add(new AiPipelineStage
            {
                Id = Guid.NewGuid().ToString("N"),
                StageKey = key,
                ChainJson = AiPipelineJson.Serialize(hops),
                StageEnabled = true,
                Version = 1,
                CreatedAt = now,
                UpdatedAt = now,
            });
            db.AiPipelineStageRevisions.Add(new AiPipelineStageRevision
            {
                Id = Guid.NewGuid().ToString("N"),
                StageKey = key,
                Version = 1,
                ChainJson = AiPipelineJson.Serialize(hops),
                StageEnabled = true,
                Kind = "create",
                Reason = "Initial setup from the built-in default order.",
                ChangedByName = "system",
                CreatedAt = now,
            });
            added = true;
        }

        if (!added) return;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Another process seeded first (unique StageKey): nothing to do, and never an overwrite.
            logger.LogInformation("AI pipeline seeding raced with another process ({Type}).", ex.GetType().Name);
            db.ChangeTracker.Clear();
        }
    }

    public async Task<AiPipelineStageConfig> ReadAsync(string stageKey, CancellationToken ct)
    {
        try
        {
            var row = await db.AiPipelineStages.AsNoTracking().FirstOrDefaultAsync(s => s.StageKey == stageKey, ct);
            if (row is null)
            {
                return LastKnownGood.TryGetValue(stageKey, out var known)
                    ? known with { Source = AiPipelineSource.LastKnownGood }
                    : new AiPipelineStageConfig(stageKey, true, 0, AiPipelineDefaults.For(stageKey), AiPipelineSource.InitialDefault);
            }

            var config = new AiPipelineStageConfig(stageKey, row.StageEnabled, row.Version, AiPipelineJson.Parse(row.ChainJson), AiPipelineSource.Saved);
            LastKnownGood[stageKey] = config;
            return config;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError("AI pipeline stage {Stage} could not be read ({Type}); using the last known good version.", stageKey, ex.GetType().Name);
            return LastKnownGood.TryGetValue(stageKey, out var known)
                ? known with { Source = AiPipelineSource.LastKnownGood }
                : new AiPipelineStageConfig(stageKey, true, 0, AiPipelineDefaults.For(stageKey), AiPipelineSource.InitialDefault);
        }
    }

    public async Task<AiPipelinePlan> ResolvePlanAsync(string stageKey, CancellationToken ct)
    {
        var config = await ReadAsync(stageKey, ct);
        var resolved = new List<AiPipelineResolvedHop>();
        var skipped = new List<string>();

        // ONE effort for the whole grading stage (owner directive 2026-10-21): the first enabled hop's
        // saved effort, applied to EVERY hop of that stage. The same candidate is then never graded at a
        // different depth depending on which route served the run - the paid API hop and the Claude Max
        // sidecar hop both run at this one effort (the sidecar honours the effort in the request).
        // It is resolved BEFORE the credit guard and the account pool reorder or drop hops, so a hop that
        // becomes the first one still runs at the stage's depth.
        var stageEffort = AiPipelineStageKeys.IsGrading(stageKey)
            ? AiPipelineEffort.Normalise(config.Hops.FirstOrDefault(h => h.Enabled)?.Effort)
            : null;

        for (var i = 0; i < config.Hops.Count; i++)
        {
            var hop = config.Hops[i];
            if (!hop.Enabled)
            {
                skipped.Add($"{hop.Provider}: disabled");
                continue;
            }

            // One Claude Max account only (owner acceptance of 15 Dec 2026): a retired code never runs, whatever the saved order says.
            if (AiPipelineDefaults.IsRetired(hop.Provider))
            {
                skipped.Add($"{hop.Provider}: retired (one Claude Max account only)");
                continue;
            }

            var effort = stageEffort ?? AiPipelineEffort.Normalise(hop.Effort);

            if (!AiPipelineStageKeys.UsesProviderRegistry(stageKey))
            {
                resolved.Add(new AiPipelineResolvedHop(i, hop.Provider, hop.Model ?? string.Empty, hop.Attempts, hop.BudgetSeconds, effort));
                continue;
            }

            AiProvider? row;
            string? key;
            try
            {
                row = await registry.FindByCodeAsync(hop.Provider, ct);
                key = row is null ? null : await registry.GetPlatformKeyAsync(hop.Provider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The registry could not be read: keep the hop and let the gateway decide, rather than silently dropping a provider.
                logger.LogWarning("AI pipeline provider check for {Provider} failed ({Type}); keeping the hop.", hop.Provider, ex.GetType().Name);
                resolved.Add(new AiPipelineResolvedHop(i, hop.Provider, hop.Model ?? string.Empty, hop.Attempts, hop.BudgetSeconds, effort));
                continue;
            }

            if (row is null) { skipped.Add($"{hop.Provider}: provider record inactive or missing"); continue; }
            if (string.IsNullOrWhiteSpace(key)) { skipped.Add($"{hop.Provider}: no credential"); continue; }

            // A blank model means "the approved model of this route", not "whatever the provider row defaults to":
            // the anthropic row defaults to a Sonnet-class model while the approved grading and review model is
            // claude-opus-5-5 (owner directive 2026-10-10). An explicit saved model is never overridden here.
            var model = !string.IsNullOrWhiteSpace(hop.Model)
                ? hop.Model!
                : string.Equals(hop.Provider, AiPipelineDefaults.ClaudeApiProvider, StringComparison.OrdinalIgnoreCase)
                    ? AiPipelineDefaults.ClaudeModel
                    : row.DefaultModel;
            resolved.Add(new AiPipelineResolvedHop(i, hop.Provider, model, hop.Attempts, hop.BudgetSeconds, effort));
        }

        return new AiPipelinePlan(stageKey, config.StageEnabled, config.Version, config.Source, resolved, skipped);
    }

    public async Task<AiPipelineStageConfig> SaveAsync(AiPipelineSaveRequest request, AiPipelineActor actor, CancellationToken ct)
    {
        var key = request.StageKey;
        if (!AiPipelineStageKeys.IsKnown(key))
            throw new AiPipelineException(404, "ai_pipeline_stage_unknown", "Unknown pipeline stage.");

        var row = await db.AiPipelineStages.FirstOrDefaultAsync(s => s.StageKey == key, ct)
                  ?? throw new AiPipelineException(409, "ai_pipeline_not_initialised", "The stage has not been set up yet. Reload and try again.");
        if (request.ExpectedVersion != row.Version)
            throw new AiPipelineException(409, "ai_pipeline_version_conflict", "Someone else changed this stage. Reload to see the latest order.");

        var before = AiPipelineJson.Parse(row.ChainJson);
        var after = Normalise(request.Hops);
        await ValidateAsync(key, request.StageEnabled, after, ct);
        EnforceMaxConfirmation(key, before, row.StageEnabled, after, request.StageEnabled, request.Confirmation);
        await EnforceBenchmarkGateAsync(key, before, row.StageEnabled, request, after, ct);
        return await WriteAsync(row, after, request.StageEnabled, "update", request.Reason, actor, ct);
    }

    public async Task<AiPipelineStageConfig> RollbackAsync(
        string stageKey, int toVersion, int expectedVersion, string? reason, AiPipelineActor actor, CancellationToken ct)
    {
        if (!AiPipelineStageKeys.IsKnown(stageKey))
            throw new AiPipelineException(404, "ai_pipeline_stage_unknown", "Unknown pipeline stage.");
        var row = await db.AiPipelineStages.FirstOrDefaultAsync(s => s.StageKey == stageKey, ct)
                  ?? throw new AiPipelineException(409, "ai_pipeline_not_initialised", "The stage has not been set up yet.");
        if (expectedVersion != row.Version)
            throw new AiPipelineException(409, "ai_pipeline_version_conflict", "Someone else changed this stage. Reload to see the latest order.");
        var target = await db.AiPipelineStageRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.StageKey == stageKey && r.Version == toVersion, ct)
            ?? throw new AiPipelineException(404, "ai_pipeline_revision_unknown", "That version does not exist.");

        var hops = AiPipelineJson.Parse(target.ChainJson);
        await ValidateAsync(stageKey, target.StageEnabled, hops, ct);
        return await WriteAsync(row, hops, target.StageEnabled, "rollback",
            string.IsNullOrWhiteSpace(reason) ? $"Restored version {toVersion}." : reason, actor, ct);
    }

    public async Task<AiPipelineStageConfig> RestoreDefaultAsync(
        string stageKey, int expectedVersion, string? reason, AiPipelineActor actor, CancellationToken ct)
    {
        if (!AiPipelineStageKeys.IsKnown(stageKey))
            throw new AiPipelineException(404, "ai_pipeline_stage_unknown", "Unknown pipeline stage.");
        var row = await db.AiPipelineStages.FirstOrDefaultAsync(s => s.StageKey == stageKey, ct)
                  ?? throw new AiPipelineException(409, "ai_pipeline_not_initialised", "The stage has not been set up yet.");
        if (expectedVersion != row.Version)
            throw new AiPipelineException(409, "ai_pipeline_version_conflict", "Someone else changed this stage. Reload to see the latest order.");
        var hops = AiPipelineDefaults.For(stageKey);
        await ValidateAsync(stageKey, true, hops, ct);
        return await WriteAsync(row, hops, true, "restore",
            string.IsNullOrWhiteSpace(reason) ? "Restored the built-in order." : reason, actor, ct);
    }

    public async Task<IReadOnlyList<AiPipelineRevisionInfo>> HistoryAsync(string stageKey, int take, CancellationToken ct)
    {
        var rows = await db.AiPipelineStageRevisions.AsNoTracking()
            .Where(r => r.StageKey == stageKey)
            .OrderByDescending(r => r.Version)
            .Take(Math.Clamp(take, 1, 100))
            .ToListAsync(ct);
        return rows.Select(r => new AiPipelineRevisionInfo(
            r.Version, r.Kind, r.StageEnabled, AiPipelineJson.Parse(r.ChainJson), r.Reason, r.ChangedByName, r.CreatedAt)).ToList();
    }

    private static readonly AiPipelineActor ScheduleActor = new("system", "Scheduled change");

    // A change that cannot be applied yet (for example its provider row is not seeded for a few seconds after a deploy)
    // is retried for this long before it is recorded as failed.
    private static TimeSpan ScheduleRetryWindow => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftScheduleRetryWindowMinutes.Value);

    private async Task SeedOwnerSchedulesAsync(CancellationToken ct)
    {
        try
        {
            // Cancel the retired 2026-10-25 "max-first" reversal wherever it still exists and is still pending
            // (owner directive 2026-10-15: the permanent order is Anthropic API first). The seed is gone from
            // AiPipelineOwnerSchedules, but the row may already exist — seeds are insert-only by fixed id, so
            // removing the seed alone would leave it to flip the permanent order on 25 Oct 2026.
            var retired = AiPipelineOwnerSchedules.RetiredIds;
            if (retired.Count > 0)
            {
                await db.AiPipelineScheduledChanges
                    .Where(c => retired.Contains(c.Id) && c.Status == AiPipelineScheduleStatus.Pending)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.Status, AiPipelineScheduleStatus.Cancelled)
                        .SetProperty(c => c.Outcome, "Cancelled by owner directive 2026-10-15: the permanent order is Anthropic API first, then the Claude Max pool, then Gemini."),
                        ct);
            }

            var wanted = AiPipelineOwnerSchedules.All;
            var ids = wanted.Select(w => w.Id).ToList();
            var have = await db.AiPipelineScheduledChanges.AsNoTracking()
                .Where(c => ids.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            var added = false;
            foreach (var seed in wanted.Where(w => !have.Contains(w.Id)))
            {
                db.AiPipelineScheduledChanges.Add(new AiPipelineScheduledChange
                {
                    Id = seed.Id,
                    StageKey = seed.StageKey,
                    EffectiveAt = seed.EffectiveAt,
                    ChainJson = AiPipelineJson.Serialize(seed.Hops),
                    StageEnabled = true,
                    Status = AiPipelineScheduleStatus.Pending,
                    Title = seed.Title,
                    Reason = seed.Reason,
                    CreatedByAdminId = "system",
                    CreatedByName = "Owner order 2026-10-15",
                    CreatedAt = now,
                });
                added = true;
            }

            if (added) await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Another process seeded first (fixed id), or the table is not migrated yet: never block stage seeding.
            logger.LogInformation("AI pipeline scheduled-change seeding skipped ({Type}).", ex.GetType().Name);
            db.ChangeTracker.Clear();
        }
    }

    public async Task ApplyDueSchedulesAsync(string? stageKey, CancellationToken ct)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var due = await db.AiPipelineScheduledChanges.AsNoTracking()
                .Where(c => c.Status == AiPipelineScheduleStatus.Pending
                            && c.EffectiveAt <= now
                            && (stageKey == null || c.StageKey == stageKey))
                .OrderBy(c => c.EffectiveAt)
                .ThenBy(c => c.CreatedAt)
                .ToListAsync(ct);

            foreach (var change in due)
            {
                // One process wins the claim; every other process (and every later tick) skips this change.
                var claimed = await db.AiPipelineScheduledChanges
                    .Where(c => c.Id == change.Id && c.Status == AiPipelineScheduleStatus.Pending)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, AiPipelineScheduleStatus.Applying), ct);
                if (claimed == 0) continue;
                await ApplyOneScheduleAsync(change, ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Scheduling must never take a grade or an admin page down; the next tick tries again.
            logger.LogWarning("AI pipeline scheduled changes could not be applied ({Type}).", ex.GetType().Name);
            db.ChangeTracker.Clear();
        }
    }

    private async Task ApplyOneScheduleAsync(AiPipelineScheduledChange change, CancellationToken ct)
    {
        try
        {
            var row = await db.AiPipelineStages.FirstOrDefaultAsync(s => s.StageKey == change.StageKey, ct)
                      ?? throw new AiPipelineException(409, "ai_pipeline_not_initialised", "The stage has not been set up yet.");
            var current = AiPipelineJson.Parse(row.ChainJson);
            // The schedule decides ORDER and ON/OFF. A provider that is already in the stage keeps its saved model,
            // attempts and time limit, so tuning done since the schedule was made is never silently reverted.
            var target = AiPipelineJson.Parse(change.ChainJson)
                .Select(t => current.FirstOrDefault(x => string.Equals(x.Provider, t.Provider, StringComparison.OrdinalIgnoreCase)) is { } existing
                    ? existing with { Enabled = t.Enabled }
                    : t)
                .ToList();
            await ValidateAsync(change.StageKey, change.StageEnabled, target, ct);
            var saved = await WriteAsync(
                row, target, change.StageEnabled, "scheduled",
                $"Scheduled change: {change.Title ?? change.Id}", ScheduleActor, ct);
            await FinishScheduleAsync(
                change.Id, AiPipelineScheduleStatus.Applied, $"Applied as version {saved.Version}.", saved.Version, ct);
            logger.LogInformation(
                "AI pipeline scheduled change {ChangeId} applied to {Stage} as version {Version}.",
                change.Id, change.StageKey, saved.Version);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            db.ChangeTracker.Clear();
            var message = ex is AiPipelineException ? ex.Message : $"Could not be applied ({ex.GetType().Name}).";
            var reference = change.EffectiveAt > change.CreatedAt ? change.EffectiveAt : change.CreatedAt;
            if (DateTimeOffset.UtcNow - reference < ScheduleRetryWindow)
            {
                await FinishScheduleAsync(change.Id, AiPipelineScheduleStatus.Pending, $"Will retry: {message}", null, ct);
            }
            else
            {
                await FinishScheduleAsync(change.Id, AiPipelineScheduleStatus.Failed, message, null, ct);
                logger.LogWarning(
                    "AI pipeline scheduled change {ChangeId} for {Stage} failed: {Message}",
                    change.Id, change.StageKey, message);
            }
        }
    }

    private Task<int> FinishScheduleAsync(string id, string status, string outcome, int? version, CancellationToken ct)
    {
        var text = outcome.Length > 512 ? outcome[..512] : outcome;
        var appliedAt = status == AiPipelineScheduleStatus.Applied ? DateTimeOffset.UtcNow : (DateTimeOffset?)null;
        return db.AiPipelineScheduledChanges
            .Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, status)
                .SetProperty(c => c.Outcome, text)
                .SetProperty(c => c.AppliedVersion, version)
                .SetProperty(c => c.AppliedAt, appliedAt),
                ct);
    }

    public async Task<IReadOnlyList<AiPipelineScheduleInfo>> ListSchedulesAsync(CancellationToken ct)
    {
        try
        {
            var rows = await db.AiPipelineScheduledChanges.AsNoTracking()
                .OrderByDescending(c => c.EffectiveAt)
                .Take(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftScheduleListMax.Value)
                .ToListAsync(ct);
            return rows.Select(ToScheduleInfo).ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The pipelines page must still open if the table is unreachable (for example before its migration ran).
            logger.LogWarning("AI pipeline scheduled changes could not be listed ({Type}).", ex.GetType().Name);
            db.ChangeTracker.Clear();
            return [];
        }
    }

    public async Task<AiPipelineScheduleInfo> CreateScheduleAsync(
        AiPipelineScheduleRequest request, AiPipelineActor actor, CancellationToken ct)
    {
        var key = request.StageKey;
        if (!AiPipelineStageKeys.IsKnown(key))
            throw new AiPipelineException(404, "ai_pipeline_stage_unknown", "Unknown pipeline stage.");

        var now = DateTimeOffset.UtcNow;
        if (request.EffectiveAt <= now.AddMinutes(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftScheduleMinLeadMinutes.Value))
            throw new AiPipelineException(400, "ai_pipeline_schedule_past", "Choose a time in the future. To change the order now, use Save order.");
        if (request.EffectiveAt > now.AddYears(1))
            throw new AiPipelineException(400, "ai_pipeline_schedule_far", "A scheduled change can be at most one year ahead.");

        var row = await db.AiPipelineStages.AsNoTracking().FirstOrDefaultAsync(s => s.StageKey == key, ct)
                  ?? throw new AiPipelineException(409, "ai_pipeline_not_initialised", "The stage has not been set up yet. Reload and try again.");
        var pending = await db.AiPipelineScheduledChanges
            .CountAsync(c => c.StageKey == key && c.Status == AiPipelineScheduleStatus.Pending, ct);
        if (pending >= 10)
            throw new AiPipelineException(400, "ai_pipeline_schedule_limit", "A stage can have at most 10 pending scheduled changes. Cancel one first.");

        // The same rules as a manual save: structure, Max confirmation and the benchmark gate for a model that leaves Claude.
        var before = AiPipelineJson.Parse(row.ChainJson);
        var after = Normalise(request.Hops);
        await ValidateAsync(key, request.StageEnabled, after, ct);
        EnforceMaxConfirmation(key, before, row.StageEnabled, after, request.StageEnabled, request.Confirmation);
        await EnforceBenchmarkGateAsync(
            key, before, row.StageEnabled,
            new AiPipelineSaveRequest(key, request.StageEnabled, request.Hops, row.Version, request.Reason, request.Confirmation),
            after, ct);

        var title = string.IsNullOrWhiteSpace(request.Title) ? null : request.Title.Trim();
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var entity = new AiPipelineScheduledChange
        {
            Id = Guid.NewGuid().ToString("N"),
            StageKey = key,
            EffectiveAt = request.EffectiveAt.ToUniversalTime(),
            ChainJson = AiPipelineJson.Serialize(after),
            StageEnabled = request.StageEnabled,
            Status = AiPipelineScheduleStatus.Pending,
            Title = title is { Length: > 256 } ? title[..256] : title,
            Reason = reason is { Length: > 512 } ? reason[..512] : reason,
            CreatedByAdminId = actor.Id,
            CreatedByName = actor.Name.Length > 128 ? actor.Name[..128] : actor.Name,
            CreatedAt = now,
        };
        db.AiPipelineScheduledChanges.Add(entity);
        db.AuditEvents.Add(ScheduleAudit("AiPipelineScheduleCreated", entity, actor, now));
        await db.SaveChangesAsync(ct);
        return ToScheduleInfo(entity);
    }

    public async Task CancelScheduleAsync(string id, AiPipelineActor actor, CancellationToken ct)
    {
        var entity = await db.AiPipelineScheduledChanges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct)
                     ?? throw new AiPipelineException(404, "ai_pipeline_schedule_unknown", "That scheduled change does not exist.");
        if (entity.Status != AiPipelineScheduleStatus.Pending)
            throw new AiPipelineException(409, "ai_pipeline_schedule_not_pending", "Only a pending scheduled change can be cancelled.");

        // Atomic against a concurrent apply: whoever flips Pending first wins.
        var outcome = "Cancelled by " + (actor.Name.Length > 64 ? actor.Name[..64] : actor.Name) + ".";
        var cancelled = await db.AiPipelineScheduledChanges
            .Where(c => c.Id == id && c.Status == AiPipelineScheduleStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, AiPipelineScheduleStatus.Cancelled)
                .SetProperty(c => c.Outcome, outcome),
                ct);
        if (cancelled == 0)
            throw new AiPipelineException(409, "ai_pipeline_schedule_not_pending", "That change has just been applied or cancelled.");

        db.AuditEvents.Add(ScheduleAudit("AiPipelineScheduleCancelled", entity, actor, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
    }

    private static AuditEvent ScheduleAudit(string action, AiPipelineScheduledChange c, AiPipelineActor actor, DateTimeOffset at)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = at,
            ActorId = actor.Id,
            ActorName = actor.Name,
            Action = action,
            ResourceType = "AiConfig",
            ResourceId = c.StageKey,
            Details = JsonSerializer.Serialize(new
            {
                scheduleId = c.Id,
                stage = c.StageKey,
                effectiveAt = c.EffectiveAt,
                title = c.Title,
                reason = c.Reason,
                order = AiPipelineJson.Parse(c.ChainJson).Select(h => new { h.Provider, h.Model, h.Enabled }),
            }, AiPipelineJson.Options),
        };

    private static AiPipelineScheduleInfo ToScheduleInfo(AiPipelineScheduledChange c) => new(
        c.Id, c.StageKey, c.EffectiveAt, c.Status, c.Title, c.Reason, c.Outcome, c.AppliedVersion, c.AppliedAt,
        c.CreatedByName, c.CreatedAt, c.StageEnabled, AiPipelineJson.Parse(c.ChainJson));

    private static IReadOnlyList<AiPipelineHop> Normalise(IReadOnlyList<AiPipelineHopInput> input)
        => input.Select(h => new AiPipelineHop(
            (h.Provider ?? string.Empty).Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(h.Model) ? null : h.Model.Trim(),
            h.Enabled,
            h.Attempts,
            h.BudgetSeconds,
            // Kept as typed (lower-cased, blank -> null) so ValidateAsync can REJECT an unusable value
            // with a clear error instead of silently dropping it.
            string.IsNullOrWhiteSpace(h.Effort) ? null : h.Effort.Trim().ToLowerInvariant())).ToList();

    private async Task ValidateAsync(string key, bool stageEnabled, IReadOnlyList<AiPipelineHop> hops, CancellationToken ct)
    {
        if (hops.Count is < 1 or > 8)
            throw new AiPipelineException(400, "ai_pipeline_hops_invalid", "A stage needs between 1 and 8 steps.");
        if (hops.Any(h => string.IsNullOrWhiteSpace(h.Provider)))
            throw new AiPipelineException(400, "ai_pipeline_provider_required", "Every step needs a provider.");
        if (hops.Select(h => h.Provider).Distinct().Count() != hops.Count)
            throw new AiPipelineException(400, "ai_pipeline_duplicate_provider", "A provider can appear only once in a stage.");

        var live = key == AiPipelineStageKeys.LiveVoice;
        foreach (var h in hops)
        {
            if (live)
            {
                if (h.Provider is not ("openai" or "gemini"))
                    throw new AiPipelineException(400, "ai_pipeline_live_provider_invalid", "Live voice supports openai and gemini only.");
                continue;
            }

            if (h.Attempts is < 1 or > 4)
                throw new AiPipelineException(400, "ai_pipeline_attempts_invalid", "Attempts must be between 1 and 4.");
            if (h.BudgetSeconds is < 10 or > 1500)
                throw new AiPipelineException(400, "ai_pipeline_budget_invalid", "The time limit per attempt must be between 10 and 1500 seconds.");
            if (h.Effort is not null && !AiPipelineEffort.IsValid(h.Effort))
                throw new AiPipelineException(400, "ai_pipeline_effort_invalid",
                    $"'{h.Effort}' is not a reasoning effort. Use one of: {string.Join(", ", AiPipelineEffort.Allowed)}.");
        }

        if (!live)
        {
            var codes = hops.Select(h => h.Provider).ToList();
            var rows = await db.AiProviders.AsNoTracking().Where(p => codes.Contains(p.Code)).ToListAsync(ct);
            foreach (var h in hops)
            {
                var p = rows.FirstOrDefault(r => r.Code == h.Provider);
                if (p is null)
                    throw new AiPipelineException(400, "ai_pipeline_provider_unknown", $"Provider '{h.Provider}' is not set up. Add it under Providers and keys first.");
                if (p.Category != AiProviderCategory.TextChat)
                    throw new AiPipelineException(400, "ai_pipeline_provider_category", $"Provider '{h.Provider}' is not a text model provider.");
            }
        }

        var anyEnabled = hops.Any(h => h.Enabled);
        if (AiPipelineStageKeys.IsGrading(key) && !stageEnabled)
            throw new AiPipelineException(400, "ai_pipeline_grading_required", "A grading stage cannot be switched off.");
        if ((AiPipelineStageKeys.IsGrading(key) || live || stageEnabled) && !anyEnabled)
            throw new AiPipelineException(400, "ai_pipeline_one_enabled", live
                ? "At least one live voice provider must stay enabled."
                : "At least one working alternative must stay enabled.");
    }

    // Choice B (owner, 2026-10-09): Claude Max may be disabled in a grading stage, with a typed confirmation.
    private static void EnforceMaxConfirmation(
        string key, IReadOnlyList<AiPipelineHop> before, bool beforeEnabled,
        IReadOnlyList<AiPipelineHop> after, bool afterEnabled, string? confirmation)
    {
        if (!AiPipelineStageKeys.IsGrading(key)) return;
        var wasOn = before.Any(h => h.Provider == AiPipelineDefaults.MaxProvider && h.Enabled);
        var isOn = after.Any(h => h.Provider == AiPipelineDefaults.MaxProvider && h.Enabled);
        if (wasOn && !isOn && !string.Equals(confirmation?.Trim(), DisableMaxConfirmation, StringComparison.Ordinal))
            throw new AiPipelineException(400, "ai_pipeline_disable_max_confirmation",
                $"Type \"{DisableMaxConfirmation}\" to confirm switching Claude Max off in this stage.");
    }

    // Owner decision D2: a model that leaves Claude must pass the benchmark before it can be enabled in a scoring stage.
    private async Task EnforceBenchmarkGateAsync(
        string key, IReadOnlyList<AiPipelineHop> before, bool beforeEnabled,
        AiPipelineSaveRequest request, IReadOnlyList<AiPipelineHop> after, CancellationToken ct)
    {
        if (key == AiPipelineStageKeys.LiveVoice) return;
        for (var i = 0; i < after.Count; i++)
        {
            var h = after[i];
            if (!h.Enabled) continue;
            var already = before.Any(b => b.Enabled && b.Provider == h.Provider && string.Equals(b.Model, h.Model, StringComparison.OrdinalIgnoreCase));
            if (already) continue;
            try
            {
                await routeApproval.EnsureSwitchAllowedAsync(
                    new AiRouteSwitchRequest(key, h.Provider, h.Model, request.Hops[i].BenchmarkRunId, null, null, null), ct);
            }
            catch (AiProviderRouteRefusedException ex)
            {
                throw new AiPipelineException(409, "ai_route_switch_refused", ex.Message);
            }
        }
    }

    private async Task<AiPipelineStageConfig> WriteAsync(
        AiPipelineStage row, IReadOnlyList<AiPipelineHop> after, bool stageEnabled,
        string kind, string? reason, AiPipelineActor actor, CancellationToken ct)
    {
        var before = AiPipelineJson.Parse(row.ChainJson);
        var fromVersion = row.Version;
        var now = DateTimeOffset.UtcNow;
        row.ChainJson = AiPipelineJson.Serialize(after);
        row.StageEnabled = stageEnabled;
        row.Version = fromVersion + 1;
        row.UpdatedAt = now;
        row.UpdatedByAdminId = actor.Id;

        db.AiPipelineStageRevisions.Add(new AiPipelineStageRevision
        {
            Id = Guid.NewGuid().ToString("N"),
            StageKey = row.StageKey,
            Version = row.Version,
            ChainJson = row.ChainJson,
            StageEnabled = stageEnabled,
            Kind = kind,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : (reason.Length > 512 ? reason[..512] : reason),
            ChangedByAdminId = actor.Id,
            ChangedByName = actor.Name,
            CreatedAt = now,
        });

        // Provider codes, models and flags only: never key material or key hints.
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = actor.Id,
            ActorName = actor.Name,
            Action = kind switch
            {
                "rollback" => "AiPipelineStageRolledBack",
                "scheduled" => "AiPipelineStageScheduledChangeApplied",
                _ => "AiPipelineStageUpdated",
            },
            ResourceType = "AiConfig",
            ResourceId = row.StageKey,
            Details = JsonSerializer.Serialize(new
            {
                stage = row.StageKey,
                fromVersion,
                toVersion = row.Version,
                before = before.Select(h => new { h.Provider, h.Model, h.Enabled }),
                after = after.Select(h => new { h.Provider, h.Model, h.Enabled }),
                reason,
            }, AiPipelineJson.Options),
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AiPipelineException(409, "ai_pipeline_version_conflict", "Someone else changed this stage. Reload to see the latest order.");
        }

        var config = new AiPipelineStageConfig(row.StageKey, stageEnabled, row.Version, after, AiPipelineSource.Saved);
        LastKnownGood[row.StageKey] = config;
        return config;
    }
}
