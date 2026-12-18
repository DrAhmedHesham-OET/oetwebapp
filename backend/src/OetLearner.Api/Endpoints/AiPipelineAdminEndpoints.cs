using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// AI Pipeline Control Center admin surface (owner directive 2026-10-09): the saved provider order, per-step on/off and
/// history of the five pipeline stages, plus the on-demand self-check. Same permission as the other AI admin pages
/// (<c>ai_config</c>). The ONLY writers of the saved order are <see cref="AiPipelineStore.SaveAsync"/>,
/// <see cref="AiPipelineStore.RollbackAsync"/> and <see cref="AiPipelineStore.RestoreDefaultAsync"/>, reached from here.
/// </summary>
public static class AiPipelineAdminEndpoints
{
    // Usage rows can lag a run that resolved its plan just before a change; a call this long after a change is a violation.
    private static readonly TimeSpan InFlightGrace = TimeSpan.FromMinutes(25);

    public static IEndpointRouteBuilder MapAiPipelineAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai/pipelines")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("", async (IAiPipelineStore store, LearnerDbContext db, IAiCreditGuard creditGuard, IAiProviderRegistry registry, CancellationToken ct) =>
        {
            await store.EnsureSeededAsync(null, ct);
            // Opening the page applies any scheduled change that has fallen due, so the screen is never a tick behind.
            await store.ApplyDueSchedulesAsync(null, ct);
            var providerRows = await db.AiProviders.AsNoTracking()
                // The Voyage AI row is a TextChat row but embeddings-only: it must never be offered as a pipeline hop.
                .Where(p => p.Category == AiProviderCategory.TextChat
                            && p.Code != OetLearner.Api.Services.Seeding.VoyageProviderDefaults.ProviderCode)
                .OrderBy(p => p.Name)
                .Select(p => new { p.Code, p.Name, p.Dialect, p.DefaultModel, p.IsActive, p.EncryptedApiKey, p.LastTestStatus, p.LastTestedAt })
                .ToListAsync(ct);
            var providers = new List<ProviderOption>();
            foreach (var p in providerRows)
            {
                // A row that runs on a key shared with live voice (Gemini text grading, the OpenAI audio judge)
                // has no key of its own, so the registry decides whether a usable key exists.
                var hasKey = !string.IsNullOrEmpty(p.EncryptedApiKey);
                if (!hasKey && p.IsActive) hasKey = await registry.GetPlatformKeyAsync(p.Code, ct) is not null;
                providers.Add(new ProviderOption(
                    p.Code, p.Name, p.Dialect.ToString(), p.DefaultModel, p.IsActive,
                    hasKey, p.LastTestStatus, p.LastTestedAt,
                    p.EncryptedApiKey == OetLearner.Api.Services.Seeding.WritingSubscriptionProviderDefaults.MarkerKey));
            }
            var schedules = await store.ListSchedulesAsync(ct);

            var stages = new List<object>();
            foreach (var key in AiPipelineStageKeys.All)
            {
                var plan = await store.ResolvePlanAsync(key, ct);
                var config = await store.ReadAsync(key, ct);
                var latest = (await store.HistoryAsync(key, 1, ct)).FirstOrDefault();
                var usableIndexes = plan.Hops.Select(h => h.Index).ToHashSet();
                var hops = config.Hops.Select((h, i) => new
                {
                    h.Provider,
                    h.Model,
                    h.Enabled,
                    h.Attempts,
                    h.BudgetSeconds,
                    h.Effort,
                    status = !h.Enabled ? "disabled"
                        : usableIndexes.Contains(i) ? "ready"
                        : (plan.Skipped.FirstOrDefault(s => s.StartsWith(h.Provider + ":", StringComparison.Ordinal)) ?? "unavailable"),
                }).ToList();

                object? lastServed = null;
                if (key != AiPipelineStageKeys.LiveVoice)
                {
                    lastServed = await db.AiUsageRecords.AsNoTracking()
                        .Where(u => u.FeatureCode == key && u.Outcome == AiCallOutcome.Success)
                        .OrderByDescending(u => u.CreatedAt)
                        .Select(u => new { u.ProviderId, u.Model, u.CreatedAt })
                        .FirstOrDefaultAsync(ct);
                }

                // What each route ACTUALLY sent over the last 7 days (the model column of the usage rows is the model
                // id the provider received), so "verify the production configuration" never rests on a display name.
                object? recentModels = null;
                if (key != AiPipelineStageKeys.LiveVoice)
                {
                    var modelsSince = DateTimeOffset.UtcNow.AddDays(-7);
                    recentModels = (await db.AiUsageRecords.AsNoTracking()
                            .Where(u => u.FeatureCode == key && u.CreatedAt >= modelsSince && u.ProviderId != null)
                            .GroupBy(u => new { u.ProviderId, u.Model })
                            .Select(g => new
                            {
                                Provider = g.Key.ProviderId,
                                Model = g.Key.Model,
                                Calls = g.Count(),
                                Succeeded = g.Count(x => x.Outcome == AiCallOutcome.Success),
                                LastAt = g.Max(x => x.CreatedAt),
                            })
                            .ToListAsync(ct))
                        .OrderByDescending(x => x.Calls)
                        .ToList();
                }

                // The depth this stage grades at. ONE effort for the whole stage (owner directive 2026-10-21):
                // the API sends it to every hop, and the Claude Max sidecar honours the effort in the request,
                // so the same candidate is never graded at a different depth depending on which route served
                // the run.
                var stageEffort = config.Hops.FirstOrDefault(h => h.Enabled)?.Effort;
                var effortNote = key switch
                {
                    AiPipelineStageKeys.SpeakingGrade or AiPipelineStageKeys.WritingGrade =>
                        $"Every step of this stage grades at effort {stageEffort ?? AiPipelineEffort.Default}. The Claude API and the Claude Max sidecar both run at that effort, so a candidate is never graded at a different depth depending on which route served the run.",
                    _ => null,
                };

                var firstEnabled = config.Hops.FirstOrDefault(h => h.Enabled);
                stages.Add(new
                {
                    approvedClaudeModel = AiPipelineDefaults.ClaudeModel,
                    effortNote,
                    recentModels,
                    stageKey = key,
                    label = AiPipelineStageKeys.Label(key),
                    kind = AiPipelineStageKeys.IsGrading(key) ? "grading" : AiPipelineStageKeys.IsReviewer(key) ? "reviewer" : "voice",
                    stageEnabled = config.StageEnabled,
                    version = config.Version,
                    source = config.Source.ToString(),
                    hops,
                    nextRunStartsOn = plan.Hops.FirstOrDefault()?.Provider,
                    lastServed,
                    // The permanent order (owner directive 2026-10-15) is Anthropic API first, with a Claude Max hop
                    // present and enabled. apiNotFirst flags a grading stage whose first enabled hop is not the paid
                    // API; maxDisabled is the hard error (Max must never be off).
                    apiNotFirst = AiPipelineStageKeys.IsGrading(key) && (firstEnabled is null || firstEnabled.Provider != AiPipelineDefaults.ClaudeApiProvider),
                    maxDisabled = AiPipelineStageKeys.IsGrading(key) && !config.Hops.Any(h => h.Provider == AiPipelineDefaults.MaxProvider && h.Enabled),
                    lastChange = latest is null ? null : new { latest.Version, latest.Kind, latest.ChangedBy, latest.Reason, latest.At },
                });
            }

            var guardSnapshot = await creditGuardState(creditGuard, ct);
            return Results.Ok(new
            {
                stages,
                providers,
                disableMaxConfirmation = AiPipelineStore.DisableMaxConfirmation,
                creditGuard = guardSnapshot,
                schedules,
                serverNow = DateTimeOffset.UtcNow,
            });
        });

        // Owner-authored scheduled order changes (owner directive 2026-10-11). Creating one runs the same checks as a
        // manual save; applying it is done by AiPipelineStore when it falls due, as a normal new saved version.
        group.MapPost("/schedules", async (
            CreateScheduleDto dto,
            IAiPipelineStore store,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                var created = await store.CreateScheduleAsync(
                    new AiPipelineScheduleRequest(
                        dto.StageKey, dto.EffectiveAt, dto.StageEnabled, dto.Hops, dto.Title, dto.Reason, dto.Confirmation),
                    Actor(http), ct);
                return Results.Ok(created);
            }
            catch (AiPipelineException ex)
            {
                return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/schedules/{id}", async (
            string id,
            IAiPipelineStore store,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                await store.CancelScheduleAsync(id, Actor(http), ct);
                return Results.NoContent();
            }
            catch (AiPipelineException ex)
            {
                return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/{stageKey}", async (
            string stageKey,
            SaveStageDto dto,
            IAiPipelineStore store,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                var saved = await store.SaveAsync(
                    new AiPipelineSaveRequest(
                        stageKey, dto.StageEnabled, dto.Hops, dto.ExpectedVersion, dto.Reason, dto.Confirmation),
                    Actor(http), ct);
                return Results.Ok(new { saved.StageKey, saved.Version });
            }
            catch (AiPipelineException ex)
            {
                return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapGet("/{stageKey}/history", async (string stageKey, IAiPipelineStore store, CancellationToken ct) =>
            AiPipelineStageKeys.IsKnown(stageKey)
                ? Results.Ok(await store.HistoryAsync(stageKey, 50, ct))
                : Results.NotFound());

        group.MapPost("/{stageKey}/rollback", async (
            string stageKey,
            RollbackDto dto,
            IAiPipelineStore store,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                var saved = await store.RollbackAsync(stageKey, dto.ToVersion, dto.ExpectedVersion, dto.Reason, Actor(http), ct);
                return Results.Ok(new { saved.StageKey, saved.Version });
            }
            catch (AiPipelineException ex)
            {
                return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/{stageKey}/restore-default", async (
            string stageKey,
            RestoreDto dto,
            IAiPipelineStore store,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                var saved = await store.RestoreDefaultAsync(stageKey, dto.ExpectedVersion, dto.Reason, Actor(http), ct);
                return Results.Ok(new { saved.StageKey, saved.Version });
            }
            catch (AiPipelineException ex)
            {
                return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        // Credit scenario self-check (owner decision register 10 Dec 2026, section B): invented grants and usage through the
        // real pricing, guard and alert code. Admin click only; reads four tunables, writes nothing, calls no provider.
        group.MapPost("/credit-self-check", async () => Results.Ok(await AiCreditScenarioSelfCheck.RunAsync()))
            .RequireRateLimiting("PerUserWrite");

        // On-demand production evidence (owner-confirmed carve-out, 2026-10-09): never part of CI. Costs nothing unless
        // live=true, which runs the cheap connection probe once per enabled step (the same probe as the provider Test button).
        group.MapPost("/self-check", async (
            IAiPipelineStore store,
            LearnerDbContext db,
            IAiProviderConnectionTester tester,
            IAiCreditGuard creditGuard,
            bool? live,
            CancellationToken ct) =>
        {
            var guardState = await creditGuard.GetStateAsync(ct);
            await store.ApplyDueSchedulesAsync(null, ct);
            var allSchedules = await store.ListSchedulesAsync(ct);
            var results = new List<object>();
            foreach (var key in AiPipelineStageKeys.All)
            {
                var config = await store.ReadAsync(key, ct);
                var plan = await store.ResolvePlanAsync(key, ct);
                var checks = new List<object>();

                // 1. The plan contains no disabled step and follows the saved order.
                var planProviders = plan.Hops.Select(h => h.Provider).ToList();
                var expected = config.Hops.Where(h => h.Enabled).Select(h => h.Provider).Where(planProviders.Contains).ToList();
                checks.Add(new
                {
                    name = "plan_follows_saved_order",
                    ok = planProviders.SequenceEqual(expected) && !config.Hops.Any(h => !h.Enabled && planProviders.Contains(h.Provider)),
                    detail = $"saved v{config.Version} ({config.Source}); next run: {string.Join(" > ", planProviders)}",
                });

                // 2. Disabled steps were never called after the change (the real production evidence).
                var revisions = await store.HistoryAsync(key, 100, ct);
                var violations = new List<Violation>();
                if (key != AiPipelineStageKeys.LiveVoice)
                {
                    foreach (var hop in config.Hops.Where(h => !h.Enabled))
                    {
                        // The moment the step last became (and stayed) disabled.
                        DateTimeOffset? since = null;
                        foreach (var r in revisions)
                        {
                            var inRev = r.Hops.FirstOrDefault(h => h.Provider == hop.Provider);
                            if (inRev is { Enabled: false }) since = r.At; else break;
                        }

                        if (since is null) continue;
                        var cutoff = since.Value + InFlightGrace;
                        var late = await db.AiUsageRecords.AsNoTracking()
                            .CountAsync(u => u.FeatureCode == key && u.ProviderId == hop.Provider && u.CreatedAt > cutoff, ct);
                        var early = await db.AiUsageRecords.AsNoTracking()
                            .CountAsync(u => u.FeatureCode == key && u.ProviderId == hop.Provider && u.CreatedAt > since.Value && u.CreatedAt <= cutoff, ct);
                        violations.Add(new Violation(hop.Provider, since, late, early));
                    }
                }

                checks.Add(new
                {
                    name = "disabled_steps_never_called",
                    ok = violations.All(v => v.CallsAfterGrace == 0),
                    detail = violations.Count == 0 ? "no disabled step with history" : null,
                    violations,
                });

                // 3. What actually served since the last change (proves API-first / Max-first as selected).
                if (key != AiPipelineStageKeys.LiveVoice && revisions.Count > 0)
                {
                    var changedAt = revisions[0].At;
                    var served = await db.AiUsageRecords.AsNoTracking()
                        .Where(u => u.FeatureCode == key && u.CreatedAt > changedAt)
                        .GroupBy(u => new { u.ProviderId, u.Outcome })
                        .Select(g => new { g.Key.ProviderId, g.Key.Outcome, calls = g.Count() })
                        .ToListAsync(ct);
                    var servedView = served.Select(x => new { x.ProviderId, outcome = x.Outcome.ToString(), x.calls }).ToList();
                    checks.Add(new { name = "served_since_last_change", ok = true, since = changedAt, served = servedView });
                }

                // 4. Optional live connection probe of every enabled step.
                if (live == true && key != AiPipelineStageKeys.LiveVoice)
                {
                    var probes = new List<object>();
                    foreach (var hop in plan.Hops)
                    {
                        var t = await tester.TestProviderAsync(hop.Provider, ct);
                        probes.Add(new { hop.Provider, t.Status, t.LatencyMs, t.ErrorMessage });
                    }

                    checks.Add(new { name = "live_probe", ok = probes.Count > 0, probes });
                }

                // 5. Promotional-credit guard: whether the paid API hop will run where the saved order
                // puts it on the next run, and the ledger balance behind that decision.
                if (AiPipelineStageKeys.IsGrading(key))
                {
                    var guardHits = guardState.Active &&
                        config.Hops.Any(h => string.Equals(h.Provider, guardState.ProviderCode, StringComparison.Ordinal) && h.Enabled) &&
                        !AiCreditGuard.MaxPrecedesApi(plan, guardState.ProviderCode);
                    checks.Add(new
                    {
                        name = "credit_guard",
                        ok = true,
                        mode = guardState.Mode.ToString().ToLowerInvariant(),
                        applies = guardHits,
                        provider = guardState.ProviderCode,
                        remainingUsd = guardState.RemainingUsd,
                        reserveUsd = guardState.ReserveUsd,
                        floorUsd = guardState.FloorUsd,
                    });
                }

                // 6. Scheduled order changes: what is queued for this stage and whether any failed to apply.
                var stageSchedules = allSchedules.Where(s => s.StageKey == key).ToList();
                var nextChange = stageSchedules
                    .Where(s => s.Status == AiPipelineScheduleStatus.Pending)
                    .OrderBy(s => s.EffectiveAt)
                    .FirstOrDefault();
                checks.Add(new
                {
                    name = "scheduled_changes",
                    ok = stageSchedules.All(s => s.Status != AiPipelineScheduleStatus.Failed),
                    detail = nextChange is null
                        ? "no pending scheduled change"
                        : $"next: {nextChange.Title ?? nextChange.Id} at {nextChange.EffectiveAt:u}",
                });

                results.Add(new { stageKey = key, label = AiPipelineStageKeys.Label(key), version = config.Version, checks });
            }

            return Results.Ok(new { ranAt = DateTimeOffset.UtcNow, live = live == true, results });
        }).RequireRateLimiting("PerUserWrite");

        // Phase 2 (owner directive 2026-10-09): usage/cost + subscription + credit payload behind the
        // dashboard sections of the same page. Internally tracked figures only — see
        // AiPipelineOverviewService. Cached server-side for 60s per window.
        group.MapGet("/overview", async (IAiPipelineOverviewService overview, string? window, CancellationToken ct) =>
            Results.Ok(await overview.BuildAsync(window, ct)));

        // Writing and Speaking cost by processing stage (owner directive 2026-10-10): Writing grading + reviewer,
        // Speaking live voice + grading + reviewer (+ the audio model), per-unit averages, promotional-credit
        // accounting, and the same headline figures for Today / 7 days / 30 days / all time. Read-only.
        group.MapGet("/cost-breakdown", async (ICostBreakdownService breakdown, string? window, CancellationToken ct) =>
            Results.Ok(await breakdown.BuildAsync(window, ct)));

        // On-demand reconciliation evidence (admin-only, nothing written, never scheduled): recomputes the figures
        // through independent paths and compares them with each other and with the domain records they describe.
        group.MapGet("/cost-breakdown/reconciliation", async (ICostBreakdownService breakdown, string? window, CancellationToken ct) =>
            Results.Ok(await breakdown.ReconcileAsync(window, ct)));

        // Cache effectiveness (cache programme 2026-10-24): prompt-cache hits against writes per feature, route and model,
        // repeated identical requests and result-cache savings for today / 7d / 30d / all. Read-only evidence from the usage
        // ledger: it writes no usage row and feeds no budget, credit, quota, credit guard or account rotation.
        group.MapGet("/cache-report", async (
            string? window,
            OetLearner.Api.Services.AiReporting.IAiMonitoringService monitoring,
            CancellationToken ct) =>
        {
            var (start, end, label) = OetLearner.Api.Services.AiReporting.MonitoringWindows.Resolve(window, DateTimeOffset.UtcNow);
            return Results.Ok(await monitoring.BuildCacheAsync(label, start, end, ct));
        });

        // The operator's per-minute live voice rate (the realtime audio never passes through this API, so live
        // voice is metered in connected minutes). Audited like every other pipeline control; never writes the
        // saved provider order.
        group.MapPut("/live-voice-rates", async (
            LiveVoiceRateDto dto,
            LearnerDbContext db,
            HttpContext http,
            ICostBreakdownService breakdown,
            CancellationToken ct) =>
        {
            var provider = (dto.Provider ?? string.Empty).Trim().ToLowerInvariant();
            if (provider is not ("openai" or "gemini"))
                return new ApiErrorResult(400, "live_voice_rate_provider_invalid", "Provider must be openai or gemini.");
            if (dto.PerMinuteUsd < 0m || dto.PerMinuteUsd > 100m)
                return new ApiErrorResult(400, "live_voice_rate_invalid", "The rate must be between 0 and 100 USD per minute.");
            if ((dto.InputPerMillionUsd is { } inRate && (inRate < 0m || inRate > 100_000m))
                || (dto.OutputPerMillionUsd is { } outRate && (outRate < 0m || outRate > 100_000m))
                || (dto.InputPerMillionUsd is null) != (dto.OutputPerMillionUsd is null))
                return new ApiErrorResult(400, "live_voice_token_rate_invalid",
                    "Token rates need BOTH an input and an output rate, each between 0 and 100000 USD per million tokens (or leave both blank).");

            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            var key = AiCostBreakdownService.LiveVoiceRateFlagPrefix + provider;
            var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
            if (flag is null)
            {
                flag = new FeatureFlag
                {
                    Id = $"FLG-{Guid.NewGuid():N}"[..12],
                    Name = $"Live voice rate: {provider}",
                    Key = key,
                    FlagType = FeatureFlagType.Operational,
                    CreatedAt = now,
                };
                db.FeatureFlags.Add(flag);
            }

            flag.Enabled = true;
            flag.RolloutPercentage = 0;
            flag.Owner = actor.Name.Length > 128 ? actor.Name[..128] : actor.Name;
            flag.Description = AiCostBreakdownService.FormatRateDescription(
                dto.PerMinuteUsd, provider, dto.InputPerMillionUsd, dto.OutputPerMillionUsd);
            flag.UpdatedAt = now;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "AiLiveVoiceRateUpdated",
                ResourceType = "AiConfig",
                ResourceId = key,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider,
                    perMinuteUsd = dto.PerMinuteUsd,
                    inputPerMillionUsd = dto.InputPerMillionUsd,
                    outputPerMillionUsd = dto.OutputPerMillionUsd,
                    reason = dto.Reason,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            breakdown.InvalidateCache();
            return Results.Ok(new { provider, perMinuteUsd = dto.PerMinuteUsd });
        }).RequireRateLimiting("PerUserWrite");

        // Subscription-account rotation (owner directive 2026-10-10): per-account state + the audited
        // controls (switch threshold, per-account drain). Neither control may write the saved order.
        group.MapGet("/accounts", (ISubscriptionAccountPool pool) =>
        {
            var policy = pool.Policy;
            return Results.Ok(new
            {
                policy = new
                {
                    switchPercent = policy.SwitchPercent,
                    cooldownFloorMinutes = (int)policy.CooldownFloor.TotalMinutes,
                    refreshSeconds = (int)policy.RefreshTtl.TotalSeconds,
                },
                lastRefreshedAt = pool.LastRefreshedAt,
                accounts = pool.Accounts.Select(a => new
                {
                    a.ProviderCode,
                    a.Group,
                    a.Name,
                    standing = a.Standing.ToString().ToLowerInvariant(),
                    a.StandingReason,
                    windows = a.Windows.Select(w => new
                    {
                        w.Label,
                        w.UsedTokens,
                        w.Cap,
                        usedPct = w.UsedPct is { } pct ? Math.Round(pct * 100.0, 1) : (double?)null,
                        w.ResetsAt,
                        w.WindowStartedAt,
                    }),
                    a.LastQuotaErrorAt,
                    a.LastQuotaErrorKind,
                    a.CooldownUntil,
                    a.SampledAt,
                    a.Reachable,
                }),
            });
        });

        group.MapPut("/accounts/threshold", async (
            ThresholdDto dto,
            LearnerDbContext db,
            HttpContext http,
            ISubscriptionAccountPool pool,
            OetLearner.Api.Services.AiPipeline.ISubscriptionAccountStateProvider accountState,
            CancellationToken ct) =>
        {
            var percent = Math.Clamp(dto.SwitchPercent, 50, 100);
            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            // Stored on the switch-percent flag's RolloutPercentage: an absent or disabled row keeps 95.
            var flag = await db.FeatureFlags.FirstOrDefaultAsync(
                f => f.Key == OetLearner.Api.Services.AiPipeline.SubscriptionAccountStateProvider.SwitchPercentFlagKey, ct);
            if (flag is null)
            {
                flag = new FeatureFlag
                {
                    Id = $"FLG-{Guid.NewGuid():N}"[..12],
                    Name = "Subscription account rotation switch threshold",
                    Key = OetLearner.Api.Services.AiPipeline.SubscriptionAccountStateProvider.SwitchPercentFlagKey,
                    FlagType = FeatureFlagType.Operational,
                    Owner = "Owner",
                    CreatedAt = now,
                };
                db.FeatureFlags.Add(flag);
            }

            flag.Enabled = true;
            flag.RolloutPercentage = (int)percent;
            flag.Description = "Percent of a subscription account's rolling 5-hour or weekly cap at which the runtime prefers another account of the same engine group.";
            flag.UpdatedAt = now;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "SubscriptionPoolThresholdUpdated",
                ResourceType = "AiConfig",
                ResourceId = "subscription-pool",
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    switchPercent = percent,
                    reason = dto.Reason,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            await pool.RefreshAsync(accountState, ct);
            return Results.Ok(new { policy = new { switchPercent = pool.Policy.SwitchPercent } });
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/accounts/drain", async (
            DrainAccountDto dto,
            LearnerDbContext db,
            HttpContext http,
            ISubscriptionAccountPool pool,
            CancellationToken ct) =>
        {
            var code = (dto.ProviderCode ?? string.Empty).Trim().ToLowerInvariant();
            if (OetLearner.Api.Services.AiPipeline.SubscriptionAccountGroups.GroupOf(code) is null)
                return new ApiErrorResult(400, "subscription_account_unknown", $"'{code}' is not a subscription account of a known engine group.");

            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            var key = OetLearner.Api.Services.AiPipeline.SubscriptionAccountStateProvider.DrainFlagPrefix + code;
            var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
            if (flag is null)
            {
                flag = new FeatureFlag
                {
                    Id = $"FLG-{Guid.NewGuid():N}"[..12],
                    Name = $"Drain subscription account {code}",
                    Key = key,
                    FlagType = FeatureFlagType.Operational,
                    Owner = "Owner",
                    CreatedAt = now,
                };
                db.FeatureFlags.Add(flag);
            }

            flag.Enabled = dto.Drain;
            flag.RolloutPercentage = 0;
            flag.Description = "Drained accounts are parked at the end of their engine group: grading and reviews prefer the healthy accounts first, and a drained account is only used once the others fail.";
            flag.UpdatedAt = now;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = dto.Drain ? "SubscriptionAccountDrained" : "SubscriptionAccountUndrained",
                ResourceType = "AiConfig",
                ResourceId = code,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider = code,
                    drained = dto.Drain,
                    reason = dto.Reason,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            var state = http.RequestServices.GetRequiredService<OetLearner.Api.Services.AiPipeline.ISubscriptionAccountStateProvider>();
            await pool.RefreshAsync(state, ct);
            return Results.Ok(new { providerCode = code, drained = dto.Drain, standing = pool.Accounts.FirstOrDefault(a => a.ProviderCode == code)?.Standing });
        }).RequireRateLimiting("PerUserWrite");

        // Codex access tokens (owner directive 2026-10-21). An admin pastes a ChatGPT Business "Codex access token" for one
        // of the three Codex accounts; it is checked against that account's sidecar FIRST (nothing is saved unless it
        // authenticated a real call), then stored encrypted and sent on each call to that account. The token never comes back
        // out of the API. None of this writes the saved order, the rotation state or the Max record.
        group.MapPut("/accounts/{providerCode}/access-token", async (
            string providerCode,
            AccessTokenDto dto,
            ICodexAccessTokenStore tokens,
            ICodexSidecarCredentialChecker checker,
            IAiPipelineOverviewService overview,
            HttpContext http,
            CancellationToken ct) =>
        {
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            if (!CodexAccessTokenStore.IsCodexAccount(code))
                return new ApiErrorResult(400, "codex_account_unknown", $"'{code}' is not a Codex subscription account.");

            var token = CodexAccessTokenFormat.Clean(dto.Token, out var tokenError);
            if (token is null)
                return new ApiErrorResult(400, "access_token_invalid", tokenError ?? "That is not a usable access token.");

            // A JWT-shaped token states its own expiry; otherwise the admin enters the date shown when the token was
            // created. A token can only be saved with an expiry (or an explicit "no expiration") so the dashboard can
            // warn before it runs out.
            var now = DateTimeOffset.UtcNow;
            var fromToken = CodexAccessTokenFormat.TryReadJwtExpiry(token);
            var expiresAt = dto.ExpiresAt;
            if (fromToken is { } jwtExpiry) expiresAt = expiresAt is { } given && given < jwtExpiry ? given : jwtExpiry;
            var noExpiry = dto.NoExpiry && fromToken is null;
            if (expiresAt is null && !noExpiry)
                return new ApiErrorResult(400, "access_token_expiry_required",
                    "Enter the expiry date shown when you created the token, or tick No expiration if the token has none.");
            if (expiresAt is { } at && at <= now)
                return new ApiErrorResult(400, "access_token_expired", "That token has already expired. Create a new one.");

            var check = await checker.CheckAsync(code, token, ct);
            if (!check.Accepted)
                return new ApiErrorResult(422, $"access_token_{check.Status}", check.Message ?? "The token could not be verified.");

            var actor = Actor(http);
            await tokens.SaveAsync(code, token, expiresAt, noExpiry, actor.Id, actor.Name, dto.Reason, check, ct);
            overview.InvalidateCache();
            return Results.Ok(new { status = await tokens.GetStatusAsync(code, ct), check = CheckView(check) });
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/accounts/{providerCode}/access-token/verify", async (
            string providerCode,
            ICodexAccessTokenStore tokens,
            ICodexSidecarCredentialChecker checker,
            IAiPipelineOverviewService overview,
            HttpContext http,
            CancellationToken ct) =>
        {
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            if (!CodexAccessTokenStore.IsCodexAccount(code))
                return new ApiErrorResult(400, "codex_account_unknown", $"'{code}' is not a Codex subscription account.");

            var saved = await tokens.GetStatusAsync(code, ct);
            if (!saved.HasToken)
                return new ApiErrorResult(404, "access_token_missing", "No access token is saved for this account.");
            var token = await tokens.GetActiveTokenAsync(code, ct);
            if (token is null)
                return new ApiErrorResult(409, "access_token_expired", "The saved token has expired. Paste a new one.");

            var check = await checker.CheckAsync(code, token, ct);
            // Only a real answer about the token is recorded; a busy lane, a restarting sidecar or an old image must not
            // flip a good token to "unverified".
            if (check.Status is "ok" or "quota" or "rejected")
            {
                var actor = Actor(http);
                await tokens.RecordCheckAsync(code, check, actor.Id, actor.Name, ct);
                overview.InvalidateCache();
            }

            return Results.Ok(new { status = await tokens.GetStatusAsync(code, ct), check = CheckView(check) });
        }).RequireRateLimiting("PerUserWrite");

        // The same tiny call, but through the dispatch path a live grade uses (the registry attaches the saved token), so
        // it proves the production route sends and the sidecar accepts the token, not only that the token is valid.
        group.MapPost("/accounts/{providerCode}/access-token/verify-route", async (
            string providerCode,
            ICodexAccessTokenStore tokens,
            ICodexSidecarCredentialChecker checker,
            IAiPipelineOverviewService overview,
            HttpContext http,
            CancellationToken ct) =>
        {
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            if (!CodexAccessTokenStore.IsCodexAccount(code))
                return new ApiErrorResult(400, "codex_account_unknown", $"'{code}' is not a Codex subscription account.");

            var saved = await tokens.GetStatusAsync(code, ct);
            if (!saved.HasToken)
                return new ApiErrorResult(404, "access_token_missing", "No access token is saved for this account.");
            if (await tokens.GetActiveTokenAsync(code, ct) is null)
                return new ApiErrorResult(409, "access_token_expired", "The saved token has expired. Paste a new one.");

            var check = await checker.CheckViaRouteAsync(code, ct);
            var actor = Actor(http);
            if (check.Status == "ok")
            {
                await tokens.RecordCheckAsync(code, check, actor.Id, actor.Name, ct);
                await tokens.NoteServedAsync(code, ct, force: true);
            }
            else if (check.Status == "fell_back")
            {
                // The route reached the sidecar but the token was refused: the same standing as a refused token.
                await tokens.RecordCheckAsync(code, check with { Status = "rejected" }, actor.Id, actor.Name, ct);
            }

            overview.InvalidateCache();
            return Results.Ok(new { status = await tokens.GetStatusAsync(code, ct), check = CheckView(check) });
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/accounts/{providerCode}/access-token", async (
            string providerCode,
            string? reason,
            ICodexAccessTokenStore tokens,
            IAiPipelineOverviewService overview,
            HttpContext http,
            CancellationToken ct) =>
        {
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            if (!CodexAccessTokenStore.IsCodexAccount(code))
                return new ApiErrorResult(400, "codex_account_unknown", $"'{code}' is not a Codex subscription account.");
            var actor = Actor(http);
            if (!await tokens.RemoveAsync(code, actor.Id, actor.Name, reason, ct))
                return new ApiErrorResult(404, "access_token_missing", "No access token is saved for this account.");
            overview.InvalidateCache();
            return Results.Ok(new { status = await tokens.GetStatusAsync(code, ct) });
        }).RequireRateLimiting("PerUserWrite");

        // Claude Max model probe (owner directive 2026-10-21). ONE tiny real call on ONE model id at ONE
        // effort, straight to the account's sidecar, so the owner can prove that a model (for example
        // claude-haiku-5-5) is really served by that account's subscription before it is saved as a hop.
        // Admin click only: it never runs on a schedule, never in CI, and writes nothing.
        group.MapPost("/accounts/{providerCode}/probe-model", async (
            string providerCode,
            ProbeModelDto dto,
            IClaudeSidecarModelProbe probe,
            CancellationToken ct) =>
        {
            var code = (providerCode ?? string.Empty).Trim().ToLowerInvariant();
            var check = await probe.CheckAsync(code, dto.Model ?? string.Empty, dto.Effort, ct);
            return Results.Ok(ProbeView(check));
        }).RequireRateLimiting("PerUserWrite");

        group.MapGet("/credit-grants", async (IAiPipelineOverviewService overview, CancellationToken ct) =>
            Results.Ok(new { credits = (await overview.BuildAsync(null, ct)).Credits }));

        group.MapPost("/credit-grants", async (
            CreditGrantDto dto,
            LearnerDbContext db,
            HttpContext http,
            IAiPipelineOverviewService overview,
            ICostBreakdownService costBreakdown,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.ProviderCode))
                return new ApiErrorResult(400, "ai_credit_provider_required", "Provider is required.");
            if (dto.GrantUsd <= 0)
                return new ApiErrorResult(400, "ai_credit_amount_invalid", "The credit amount must be positive.");
            if (dto.Kind is not null && !AiCreditGrantKinds.IsKnown(dto.Kind))
                return new ApiErrorResult(400, "ai_credit_kind_invalid", "Credit kind must be 'api_credit' or 'session_credit'.");
            if (dto.RenewalMonths is <= 0)
                return new ApiErrorResult(400, "ai_credit_renewal_invalid", "The renewal cadence must be a positive number of months.");
            if (dto.ExpiresAt is { } exp && dto.StartsAt is { } start && exp <= start)
                return new ApiErrorResult(400, "ai_credit_expiry_invalid", "The expiry date must be after the start date.");
            if (dto.ConsoleBalanceUsd is < 0)
                return new ApiErrorResult(400, "ai_credit_console_balance_invalid", "The Console balance cannot be negative.");
            if (dto.ConsoleBalanceUsd is not null && dto.ConsoleBalanceAt is null)
                return new ApiErrorResult(400, "ai_credit_console_time_required", "Say when the Console balance was read.");

            var providerCode = dto.ProviderCode.Trim().ToLowerInvariant();
            if (!await db.AiProviders.AsNoTracking().AnyAsync(p => p.Code == providerCode, ct))
                return new ApiErrorResult(400, "ai_credit_provider_unknown", $"Provider '{providerCode}' does not exist. Add it under Providers and keys first.");

            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            var grant = new AiCreditGrant
            {
                Id = Guid.NewGuid().ToString("N"),
                ProviderCode = providerCode,
                Kind = dto.Kind ?? AiCreditGrantKinds.ApiCredit,
                GrantUsd = dto.GrantUsd,
                StartsAt = dto.StartsAt ?? now,
                ExpiresAt = dto.ExpiresAt,
                RenewalMonths = dto.RenewalMonths,
                ConsoleOrganization = Clip(dto.ConsoleOrganization, 128),
                ConsoleProject = Clip(dto.ConsoleProject, 128),
                ConsoleGrantRef = Clip(dto.ConsoleGrantRef, 128),
                ConsoleBalanceUsd = dto.ConsoleBalanceUsd,
                ConsoleBalanceAt = dto.ConsoleBalanceUsd is null ? null : dto.ConsoleBalanceAt,
                Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note!.Trim()[..Math.Min(512, dto.Note!.Trim().Length)],
                CreatedByAdminId = actor.Id,
                CreatedByAdminName = actor.Name,
                CreatedAt = now,
            };
            // A reading that cannot anchor the new grant's live window would be ignored by the balance without a word: refuse it before saving.
            if (grant.Kind == AiCreditGrantKinds.ApiCredit && grant.ConsoleBalanceUsd is not null && grant.ConsoleBalanceAt is { } readingAt)
            {
                var providerGrants = await db.AiCreditGrants.AsNoTracking()
                    .Where(g => g.ProviderCode == providerCode && g.Kind == AiCreditGrantKinds.ApiCredit)
                    .ToListAsync(ct);
                providerGrants.Add(grant);
                if (AiCreditGuard.ReadingWindowProblem(providerGrants, grant.Id, readingAt, now) is { } windowProblem)
                    return new ApiErrorResult(409, "ai_credit_console_not_live_window", windowProblem);
            }

            db.AiCreditGrants.Add(grant);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "AiCreditGrantCreated",
                ResourceType = "AiConfig",
                ResourceId = grant.Id,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider = grant.ProviderCode,
                    kind = grant.Kind,
                    grantUsd = grant.GrantUsd,
                    startsAt = grant.StartsAt,
                    expiresAt = grant.ExpiresAt,
                    renewalMonths = grant.RenewalMonths,
                    note = grant.Note,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);

            // Drop the 60s cache so the panel shows the new grant immediately.
            overview.InvalidateCache();
            costBreakdown.InvalidateCache();
            AiCreditGuard.InvalidateCache();
            return Results.Ok(new { grant.Id, grant.ProviderCode, grant.Kind, grant.GrantUsd, grant.StartsAt, grant.ExpiresAt, grant.RenewalMonths });
        }).RequireRateLimiting("PerUserWrite");

        // Records a balance read in the Claude Console against one grant (Anthropic credit audit, 10 Dec 2026). The grant's
        // remaining balance is then that reading minus the usage recorded since it. Audited; never changes routing.
        group.MapPost("/credit-grants/{id}/console-reading", async (
            string id,
            ConsoleReadingDto dto,
            LearnerDbContext db,
            HttpContext http,
            IAiPipelineOverviewService overview,
            ICostBreakdownService costBreakdown,
            CancellationToken ct) =>
        {
            if (dto.BalanceUsd < 0)
                return new ApiErrorResult(400, "ai_credit_console_balance_invalid", "The Console balance cannot be negative.");
            var grant = await db.AiCreditGrants.FirstOrDefaultAsync(g => g.Id == id, ct);
            if (grant is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            var readAt = dto.ReadAt ?? now;
            if (readAt > now.AddMinutes(5))
                return new ApiErrorResult(400, "ai_credit_console_time_future", "The reading time cannot be in the future.");
            if (readAt < grant.StartsAt)
                return new ApiErrorResult(400, "ai_credit_console_time_before_grant", "The reading predates this grant's start.");
            // An API-credit reading only counts when it falls inside the live window of this grant: otherwise the balance would
            // ignore it and keep showing the ledger estimate. Refuse it before anything is saved.
            var isApiCredit = grant.Kind == AiCreditGrantKinds.ApiCredit;
            if (isApiCredit)
            {
                var providerGrants = await db.AiCreditGrants.AsNoTracking()
                    .Where(g => g.ProviderCode == grant.ProviderCode && g.Kind == AiCreditGrantKinds.ApiCredit)
                    .ToListAsync(ct);
                if (AiCreditGuard.ReadingWindowProblem(providerGrants, grant.Id, readAt, now) is { } windowProblem)
                    return new ApiErrorResult(409, "ai_credit_console_not_live_window", windowProblem);
            }

            var actor = Actor(http);
            var before = new { grant.ConsoleBalanceUsd, grant.ConsoleBalanceAt, grant.ConsoleOrganization, grant.ConsoleProject, grant.ConsoleGrantRef };
            grant.ConsoleBalanceUsd = dto.BalanceUsd;
            grant.ConsoleBalanceAt = readAt;
            if (!string.IsNullOrWhiteSpace(dto.Organization)) grant.ConsoleOrganization = Clip(dto.Organization, 128);
            if (!string.IsNullOrWhiteSpace(dto.Project)) grant.ConsoleProject = Clip(dto.Project, 128);
            if (!string.IsNullOrWhiteSpace(dto.GrantRef)) grant.ConsoleGrantRef = Clip(dto.GrantRef, 128);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "AiCreditGrantConsoleReading",
                ResourceType = "AiConfig",
                ResourceId = grant.Id,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider = grant.ProviderCode,
                    before,
                    balanceUsd = grant.ConsoleBalanceUsd,
                    readAt = grant.ConsoleBalanceAt,
                    organization = grant.ConsoleOrganization,
                    project = grant.ConsoleProject,
                    grantRef = grant.ConsoleGrantRef,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            overview.InvalidateCache();
            costBreakdown.InvalidateCache();
            AiCreditGuard.InvalidateCache();

            // What the balance and the guard make of the reading now, so the admin sees at once whether it anchored.
            var balance = isApiCredit ? await AiCreditCalculator.LatestAsync(db, grant.ProviderCode, now, ct) : null;
            var guarded = string.Equals(grant.ProviderCode,
                OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardProviderCode.Value, StringComparison.OrdinalIgnoreCase);
            var guardState = balance is not null && guarded ? AiCreditGuard.StateOf(balance, now) : null;
            return Results.Ok(new
            {
                grant.Id, grant.ConsoleBalanceUsd, grant.ConsoleBalanceAt, grant.ConsoleOrganization, grant.ConsoleProject, grant.ConsoleGrantRef,
                readAt = grant.ConsoleBalanceAt,
                basis = balance?.Basis,
                anchorUsed = balance is not null && balance.Grant.Id == grant.Id && balance.Basis == AiCreditBasis.ConsoleAnchored,
                remainingUsd = guardState?.RemainingUsd ?? balance?.RemainingUsd,
                guardMode = guardState?.Mode.ToString().ToLowerInvariant(),
            });
        }).RequireRateLimiting("PerUserWrite");

        // Corrects a grant's exact issue/expiry instants (owner decision A3, 10 Dec 2026): a grant window is a timestamp, never a
        // date, so a date-only entry (midnight) is replaced by the Console's real instants. Audited with before/after and a
        // reason; never touches the amount, the usage ledger, routing or the saved pipeline order.
        group.MapPut("/credit-grants/{id}/window", async (
            string id,
            GrantWindowDto dto,
            LearnerDbContext db,
            HttpContext http,
            IAiPipelineOverviewService overview,
            ICostBreakdownService costBreakdown,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Reason))
                return new ApiErrorResult(400, "ai_credit_window_reason_required", "Say why the window is being corrected.");
            if (dto.ExpiresAt is { } expiry && expiry <= dto.StartsAt)
                return new ApiErrorResult(400, "ai_credit_expiry_invalid", "The expiry must be after the start.");
            var grant = await db.AiCreditGrants.FirstOrDefaultAsync(g => g.Id == id, ct);
            if (grant is null) return Results.NotFound();
            if (grant.ConsoleBalanceAt is { } readAt && readAt < dto.StartsAt)
                return new ApiErrorResult(400, "ai_credit_window_before_console_reading", "The Console reading on this grant predates the new start; record the reading again after correcting the window.");
            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            var before = new { grant.StartsAt, grant.ExpiresAt };
            grant.StartsAt = dto.StartsAt;
            grant.ExpiresAt = dto.ExpiresAt;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "AiCreditGrantWindowCorrected",
                ResourceType = "AiConfig",
                ResourceId = grant.Id,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider = grant.ProviderCode,
                    before,
                    after = new { grant.StartsAt, grant.ExpiresAt },
                    reason = Clip(dto.Reason, 256),
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            overview.InvalidateCache();
            costBreakdown.InvalidateCache();
            AiCreditGuard.InvalidateCache();
            return Results.Ok(new { grant.Id, grant.ProviderCode, grant.StartsAt, grant.ExpiresAt });
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/credit-grants/{id}", async (
            string id,
            LearnerDbContext db,
            HttpContext http,
            IAiPipelineOverviewService overview,
            ICostBreakdownService costBreakdown,
            CancellationToken ct) =>
        {
            var grant = await db.AiCreditGrants.FirstOrDefaultAsync(g => g.Id == id, ct);
            if (grant is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            var actor = Actor(http);
            db.AiCreditGrants.Remove(grant);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actor.Id,
                ActorName = actor.Name,
                Action = "AiCreditGrantDeleted",
                ResourceType = "AiConfig",
                ResourceId = grant.Id,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    provider = grant.ProviderCode,
                    grantUsd = grant.GrantUsd,
                    startsAt = grant.StartsAt,
                }, AiPipelineJson.Options),
            });
            await db.SaveChangesAsync(ct);
            overview.InvalidateCache();
            costBreakdown.InvalidateCache();
            AiCreditGuard.InvalidateCache();
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // Read-only evidence for the Anthropic credit audit (10 Dec 2026): canonical grant windows, how much the previous
        // per-grant method double-counted, a day x workflow x actor matrix and the 20 most expensive jobs. Never writes,
        // never calls a provider, never returns a prompt, a learner or a key (masked fingerprint only).
        group.MapGet("/credit-audit", async (
            string? provider,
            DateTimeOffset? from,
            DateTimeOffset? to,
            bool? calls,
            LearnerDbContext db,
            OetLearner.Api.Services.Rulebook.IAiProviderRegistry registry,
            CancellationToken ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var code = string.IsNullOrWhiteSpace(provider)
                ? OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardProviderCode.Value
                : provider.Trim().ToLowerInvariant();
            var end = to ?? now;
            var start = from ?? end.AddDays(-30);
            if (start >= end)
                return new ApiErrorResult(400, "ai_credit_audit_range_invalid", "'from' must be before 'to'.");
            // calls=true adds the per-call list (id, instant, feature, route, priced cost, ledger balance around it, implied guard mode,
            // reviewer run) and the Console reading history: ids, instants and dollars only, still read-only.
            return Results.Ok(await AiCreditAudit.BuildAsync(db, registry, code, start, end, now, ct, calls ?? false));
        });

        // Best-effort Anthropic credit availability check (owner directive 2026-10-15). Anthropic publishes no
        // balance API, so this can only report available / exhausted / unknown — never an amount, and never as
        // provider-verified. Pass ?force=true to bypass the cache. Dashboard-only, never the run path.
        group.MapPost("/credit-probe", async (
            bool? force,
            IAnthropicCreditProbe probe,
            CancellationToken ct) =>
        {
            var result = await probe.ProbeAsync(force ?? false, ct);
            return Results.Ok(new
            {
                // The enum name (e.g. "Available"); the overview serializes the same enum identically.
                status = result.Status,
                creditAvailable = result.CreditAvailable,
                httpStatus = result.HttpStatus,
                detail = result.Detail,
                checkedAt = result.CheckedAt,
                model = result.Model,
            });
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private static string? Clip(string? value, int max)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed[..Math.Min(max, trimmed.Length)];
    }

    private static AiPipelineActor Actor(HttpContext http)
    {
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        return new AiPipelineActor(id, http.User.FindFirstValue(ClaimTypes.Name) ?? id);
    }

    /// <summary>The runtime credit-guard snapshot: what the guard would do to the API hops of the next
    /// grading run and the ledger balance behind that decision. Dashboard-only, never the run path.</summary>
    private static async Task<object> creditGuardState(IAiCreditGuard guard, CancellationToken ct)
    {
        var s = await guard.GetStateAsync(ct);
        return new
        {
            active = s.Active,
            mode = s.Mode.ToString().ToLowerInvariant(),
            s.ProviderCode,
            s.GrantId,
            s.GrantUsd,
            spentUsd = s.SpentUsd,
            remainingUsd = s.RemainingUsd,
            s.ReserveUsd,
            s.FloorUsd,
            s.GrantStartsAt,
            grantExpiresAt = s.GrantExpiresAt,
            renewalMonths = s.RenewalMonths,
            s.CheckedAt,
            s.Basis,
            consoleBalanceUsd = s.ConsoleBalanceUsd,
            consoleBalanceAt = s.ConsoleBalanceAt,
            consoleAgeHours = s.ConsoleAgeHours,
            consoleStale = s.ConsoleStale,
        };
    }

    private sealed record Violation(string Provider, DateTimeOffset? DisabledAt, int CallsAfterGrace, int CallsInsideGrace);

    public sealed record ProviderOption(
        string Code, string Name, string Dialect, string DefaultModel, bool IsActive,
        bool HasKey, string? LastTestStatus, DateTimeOffset? LastTestedAt, bool IsSubscriptionBridge);

    public sealed record SaveStageDto(
        bool StageEnabled,
        IReadOnlyList<AiPipelineHopInput> Hops,
        int ExpectedVersion,
        string? Reason,
        string? Confirmation);

    public sealed record CreateScheduleDto(
        string StageKey,
        DateTimeOffset EffectiveAt,
        bool StageEnabled,
        IReadOnlyList<AiPipelineHopInput> Hops,
        string? Title,
        string? Reason,
        string? Confirmation);

    public sealed record RollbackDto(int ToVersion, int ExpectedVersion, string? Reason);

    public sealed record RestoreDto(int ExpectedVersion, string? Reason);

    // Kind: api_credit (default) | session_credit — never mixed in the dashboard or the guard.
    public sealed record CreditGrantDto(
        string ProviderCode,
        decimal GrantUsd,
        DateTimeOffset? StartsAt,
        string? Note,
        string? Kind = null,
        DateTimeOffset? ExpiresAt = null,
        int? RenewalMonths = null,
        string? ConsoleOrganization = null,
        string? ConsoleProject = null,
        string? ConsoleGrantRef = null,
        decimal? ConsoleBalanceUsd = null,
        DateTimeOffset? ConsoleBalanceAt = null);

    /// <summary>A balance an operator read in the Claude Console, recorded against one grant.</summary>
    public sealed record ConsoleReadingDto(
        decimal BalanceUsd,
        DateTimeOffset? ReadAt,
        string? Organization,
        string? Project,
        string? GrantRef);

    /// <summary>The exact instants of a grant window (UTC), and why they are being corrected.</summary>
    public sealed record GrantWindowDto(DateTimeOffset StartsAt, DateTimeOffset? ExpiresAt, string? Reason);

    public sealed record DrainAccountDto(string ProviderCode, bool Drain, string? Reason);

    /// <summary>The pasted Codex access token and its expiry (a date, or <c>NoExpiry</c>). Never echoed back.</summary>
    public sealed record AccessTokenDto(string? Token, DateTimeOffset? ExpiresAt, bool NoExpiry, string? Reason);

    private static object CheckView(CodexTokenCheckResult check) => new
    {
        status = check.Status,
        accepted = check.Accepted,
        message = check.Message,
        credential = check.Credential,
        model = check.Model,
        durationMs = check.DurationMs,
    };

    /// <summary>The model id (and the effort) to test on one subscription account. A blank model means the
    /// account's own default model.</summary>
    public sealed record ProbeModelDto(string? Model, string? Effort);

    private static object ProbeView(ClaudeModelProbeResult probe) => new
    {
        status = probe.Status,
        accepted = probe.Accepted,
        message = probe.Message,
        model = probe.Model,
        servedModel = probe.ServedModel,
        effort = probe.Effort,
        durationMs = probe.DurationMs,
        reply = probe.Reply,
    };

    public sealed record LiveVoiceRateDto(
        string Provider,
        decimal PerMinuteUsd,
        string? Reason,
        decimal? InputPerMillionUsd = null,
        decimal? OutputPerMillionUsd = null);

    public sealed record ThresholdDto(double SwitchPercent, string? Reason);
}
