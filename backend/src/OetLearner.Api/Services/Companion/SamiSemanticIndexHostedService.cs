using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// Keeps the semantic matching index complete, and promotes learner wordings that
/// have earned a place in the registry.
///
/// <para>
/// <b>It never blocks boot and never fails a turn.</b> It waits for migrations and
/// the tool seeder, then every cycle it only does work when something is missing:
/// a stored vector exists for every canonical wording, so a steady state costs one
/// status read. With no semantic embedding provider it does nothing but check again
/// later; it never stores hash vectors.
/// </para>
///
/// <para>
/// <b>Cost.</b> A full first build embeds about two thousand short wordings, a few
/// hundredths of a US cent at current embedding prices, once. Each later cycle
/// embeds only the wordings an admin added or the registry promoted.
/// </para>
/// </summary>
public sealed class SamiSemanticIndexHostedService(
    IServiceProvider services,
    ISamiSemanticIndex index,
    ILogger<SamiSemanticIndexHostedService> logger) : BackgroundService
{
    // Admin tunables (area Sami, keys sami.index_*); the cycle intervals are read each round so a change applies live.
    private static TimeSpan StartupDelay => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SamiIndexStartupDelaySeconds.Value);
    private static TimeSpan Interval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiIndexCycleMinutes.Value);
    private static TimeSpan NoProviderInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiIndexIdleCycleMinutes.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                var wait = NoProviderInterval;
                try
                {
                    wait = await RunOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Sami semantic index cycle failed; it will retry.");
                }

                await Task.Delay(wait, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutting down.
        }
    }

    private async Task<TimeSpan> RunOnceAsync(CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        if (!db.Database.IsNpgsql()) return NoProviderInterval;

        // One process runs this cycle (two API slots and the ai-worker all host this service): without a leader each
        // of them picked the same pending rows and embedded them again.
        await using var leader = await OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingMaintenanceLock
            .TryAcquireAsync(db, OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingMaintenanceLock.SamiCycle, logger, ct);
        if (leader is null) return Interval;

        // The Sami matcher index, the companion knowledge repair and wording promotion are companion
        // features; the other embedding stores below (admin code search, Writing scenarios,
        // recordings) are not, so they run whatever the companion flag says.
        var flags = scope.ServiceProvider.GetRequiredService<ICompanionFeatureFlags>();
        var companionEnabled = await flags.IsEnabledAsync(ct);

        // Admin tunable ai.background_embedding_enabled: the pause switch for every background embedding job.
        var repairEnabled = OetLearner.Api.Services.TunableConfig.Tunables.AiBackgroundEmbeddingEnabled.Value
            && !await OetLearner.Api.Services.AiAssistant.Indexing.BackgroundEmbeddingBudget.IsPausedAsync(db, ct);
        var now = DateTimeOffset.UtcNow;
        var wait = Interval;

        if (companionEnabled)
        {
            var status = await index.GetStatusAsync(ct);
            if (!status.ProviderConfigured)
            {
                logger.LogInformation(
                    "Sami semantic matching is inactive: no semantic embedding provider is configured. "
                    + "Fixed matching and the model fallback still run.");
                wait = NoProviderInterval;
            }
            else if (status.Missing > 0)
            {
                var built = await index.BuildAsync(full: false, ct);
                logger.LogInformation(
                    "Sami semantic index: {Wordings} wordings over {Intents} intents, {Missing} missing, model {Model}.",
                    built.Wordings, built.Intents, built.Missing, built.ModelId);
            }

            // Knowledge-corpus vectors: re-embed (in bounded batches per cycle) any chunk whose
            // vector is not a verified semantic one. Cheap when nothing is pending.
            if (repairEnabled && OetLearner.Api.Services.AiAssistant.Indexing.BackgroundEmbeddingGate.IsDue("companion.repair", now))
            {
                var repair = scope.ServiceProvider.GetRequiredService<ICompanionVectorRepair>();
                var repaired = await repair.RepairAsync(maxBatches: 30, ct);
                OetLearner.Api.Services.AiAssistant.Indexing.BackgroundEmbeddingGate.Record("companion.repair", repaired.Repaired, repaired.Remaining, repaired.Error is not null, now);
                if (repaired.Repaired > 0 || repaired.Error is not null)
                {
                    logger.LogInformation(
                        "Companion vector repair: {Repaired} chunk(s) re-embedded, {Remaining} remaining{Error}.",
                        repaired.Repaired, repaired.Remaining,
                        repaired.Error is null ? string.Empty : "; " + repaired.Error);
                }
            }
        }
        else
        {
            wait = NoProviderInterval;
        }

        // The other embedding stores (codebase index, Writing scenario exemplars, recording
        // chunks): same rule, bounded per cycle.
        if (repairEnabled && OetLearner.Api.Services.AiAssistant.Indexing.BackgroundEmbeddingGate.IsDue("stored.repair", now))
        {
            var stored = scope.ServiceProvider
                .GetRequiredService<OetLearner.Api.Services.AiAssistant.Indexing.IStoredEmbeddingRepair>();
            var storedResult = await stored.RepairAsync(maxBatches: 20, ct);
            var storedRepaired = storedResult.Codebase + storedResult.WritingScenarios + storedResult.Recordings;
            OetLearner.Api.Services.AiAssistant.Indexing.BackgroundEmbeddingGate.Record("stored.repair", storedRepaired, storedResult.Remaining, storedResult.Error is not null, now);
            if (storedRepaired > 0 || storedResult.Error is not null)
            {
                logger.LogInformation(
                    "Stored embedding repair: {Codebase} codebase chunk(s), {Scenarios} Writing scenario(s), "
                    + "{Recordings} recording chunk(s) re-embedded, {Remaining} remaining{Error}.",
                    storedResult.Codebase, storedResult.WritingScenarios, storedResult.Recordings,
                    storedResult.Remaining,
                    storedResult.Error is null ? string.Empty : "; " + storedResult.Error);
            }
        }

        if (companionEnabled)
        {
            var wordings = scope.ServiceProvider.GetRequiredService<ISamiWordingCache>();
            var promoted = await wordings.PromoteEligibleAsync(ct);
            if (promoted > 0)
            {
                logger.LogInformation("Sami promoted {Count} learner wording(s) to the registry.", promoted);
            }
        }

        return wait;
    }
}
