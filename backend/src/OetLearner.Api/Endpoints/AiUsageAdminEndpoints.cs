using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.AiManagement;
using OetLearner.Api.Services.Pronunciation;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Read + write admin surface for the AI Usage Management subsystem.
/// Usage log is read-only; plans, policy, and user overrides are CRUD.
///
/// Authorisation: requires the <c>ai_config</c> permission (or
/// <c>system_admin</c>), matching the sidebar mapping in
/// <c>lib/admin-permissions.ts</c>.
/// </summary>
public static class AiUsageAdminEndpoints
{
    public static IEndpointRouteBuilder MapAiUsageAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        // ── Paginated usage log ─────────────────────────────────────────────
        group.MapGet("/usage", async (
            LearnerDbContext db,
            CancellationToken ct,
            string? userId,
            string? featureCode,
            string? providerId,
            string? accountId,
            string? outcome,
            string? periodMonthKey,
            string? periodDayKey,
            int? page,
            int? pageSize) =>
        {
            var pageNum = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 50, 1, 500);

            var query = db.AiUsageRecords.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(userId))
                query = query.Where(r => r.UserId == userId);
            if (!string.IsNullOrWhiteSpace(featureCode))
                query = query.Where(r => r.FeatureCode == featureCode);
            if (!string.IsNullOrWhiteSpace(providerId))
                query = query.Where(r => r.ProviderId == providerId);
            if (!string.IsNullOrWhiteSpace(accountId))
                query = query.Where(r => r.AccountId == accountId);
            if (!string.IsNullOrWhiteSpace(periodMonthKey))
                query = query.Where(r => r.PeriodMonthKey == periodMonthKey);
            if (!string.IsNullOrWhiteSpace(periodDayKey))
                query = query.Where(r => r.PeriodDayKey == periodDayKey);
            if (!string.IsNullOrWhiteSpace(outcome)
                && Enum.TryParse<AiCallOutcome>(outcome, ignoreCase: true, out var outcomeEnum))
            {
                query = query.Where(r => r.Outcome == outcomeEnum);
            }

            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(r => r.CreatedAt)
                .Skip((pageNum - 1) * size)
                .Take(size)
                .Select(r => new
                {
                    id = r.Id,
                    userId = r.UserId,
                    authAccountId = r.AuthAccountId,
                    tenantId = r.TenantId,
                    featureCode = r.FeatureCode,
                    providerId = r.ProviderId,
                    accountId = r.AccountId,
                    failoverTrace = r.FailoverTrace,
                    model = r.Model,
                    keySource = r.KeySource.ToString(),
                    rulebookVersion = r.RulebookVersion,
                    promptTemplateId = r.PromptTemplateId,
                    promptTokens = r.PromptTokens,
                    completionTokens = r.CompletionTokens,
                    totalTokens = r.PromptTokens + r.CompletionTokens,
                    costEstimateUsd = r.CostEstimateUsd,
                    outcome = r.Outcome.ToString(),
                    errorCode = r.ErrorCode,
                    errorMessage = r.ErrorMessage,
                    latencyMs = r.LatencyMs,
                    retryCount = r.RetryCount,
                    policyTrace = r.PolicyTrace,
                    createdAt = r.CreatedAt,
                    periodMonthKey = r.PeriodMonthKey,
                    periodDayKey = r.PeriodDayKey,
                })
                .ToListAsync(ct);

            return Results.Ok(new
            {
                page = pageNum,
                pageSize = size,
                total,
                rows,
            });
        });

        // ── Summary by feature ──────────────────────────────────────────────
        group.MapGet("/usage/summary", async (
            LearnerDbContext db,
            CancellationToken ct,
            string? periodMonthKey,
            string? groupBy) =>
        {
            // periodMonthKey defaults to current month (UTC)
            var monthKey = string.IsNullOrWhiteSpace(periodMonthKey)
                ? DateTimeOffset.UtcNow.ToString("yyyy-MM")
                : periodMonthKey;

            var query = db.AiUsageRecords.AsNoTracking()
                .Where(r => r.PeriodMonthKey == monthKey);

            var key = (groupBy ?? "feature").ToLowerInvariant();
            object result = key switch
            {
                "provider" => await query
                    .GroupBy(r => r.ProviderId ?? "(none)")
                    .Select(g => new
                    {
                        key = g.Key,
                        calls = g.Count(),
                        promptTokens = g.Sum(x => x.PromptTokens),
                        completionTokens = g.Sum(x => x.CompletionTokens),
                        totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                        costEstimateUsd = g.Sum(x => x.CostEstimateUsd),
                        successes = g.Count(x => x.Outcome == AiCallOutcome.Success),
                        failures = g.Count(x => x.Outcome != AiCallOutcome.Success),
                    })
                    .OrderByDescending(r => r.totalTokens)
                    .ToListAsync(ct),

                "account" => await query
                    .Where(r => r.AccountId != null)
                    .GroupBy(r => new { ProviderId = r.ProviderId ?? "(none)", AccountId = r.AccountId! })
                    .Select(g => new
                    {
                        key = g.Key.AccountId,
                        providerId = g.Key.ProviderId,
                        calls = g.Count(),
                        promptTokens = g.Sum(x => x.PromptTokens),
                        completionTokens = g.Sum(x => x.CompletionTokens),
                        totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                        costEstimateUsd = g.Sum(x => x.CostEstimateUsd),
                        successes = g.Count(x => x.Outcome == AiCallOutcome.Success),
                        failures = g.Count(x => x.Outcome != AiCallOutcome.Success),
                        failovers = g.Count(x => x.FailoverTrace != null),
                    })
                    .OrderByDescending(r => r.totalTokens)
                    .ToListAsync(ct),

                "outcome" => await query
                    .GroupBy(r => r.Outcome)
                    .Select(g => new
                    {
                        key = g.Key.ToString(),
                        calls = g.Count(),
                        totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                    })
                    .OrderByDescending(r => r.calls)
                    .ToListAsync(ct),

                "user" => await query
                    .Where(r => r.UserId != null)
                    .GroupBy(r => r.UserId!)
                    .Select(g => new
                    {
                        key = g.Key,
                        calls = g.Count(),
                        totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                        costEstimateUsd = g.Sum(x => x.CostEstimateUsd),
                    })
                    .OrderByDescending(r => r.totalTokens)
                    .Take(100)
                    .ToListAsync(ct),

                _ /* feature */ => await query
                    .GroupBy(r => r.FeatureCode)
                    .Select(g => new
                    {
                        key = g.Key,
                        calls = g.Count(),
                        promptTokens = g.Sum(x => x.PromptTokens),
                        completionTokens = g.Sum(x => x.CompletionTokens),
                        totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                        costEstimateUsd = g.Sum(x => x.CostEstimateUsd),
                        successes = g.Count(x => x.Outcome == AiCallOutcome.Success),
                        failures = g.Count(x => x.Outcome != AiCallOutcome.Success),
                    })
                    .OrderByDescending(r => r.totalTokens)
                    .ToListAsync(ct),
            };

            return Results.Ok(new
            {
                periodMonthKey = monthKey,
                groupBy = key,
                rows = result,
            });
        });

        // ═══ Shared reviewer queue (Writing + Speaking, GPT-6.1 Sol / Codex) ═══
        // Live read-only view of the one capacity gate both assessment types share: configured limits, per-type
        // queue depth and in-flight Codex jobs, Codex success/failure/quota counts, API fallback counts and the
        // last fallback reason. In-process counters; the durable per-call record stays in AiUsageRecords.
        group.MapGet("/reviewer-queue", () =>
        {
            var snapshot = OetLearner.Api.Services.Ai.Review.ReviewerQueueMetrics.Instance.Snapshot();
            var options = OetLearner.Api.Services.Ai.Review.SharedReviewerOptions.Current;
            return Results.Ok(new
            {
                maxConcurrency = OetLearner.Api.Services.Ai.Review.CodexReviewerGate.Default.Capacity,
                maxQueueWaitSeconds = OetLearner.Api.Services.Ai.Review.CodexReviewerGate.Default.MaxQueueWaitSeconds,
                codexProvider = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.Codex,
                codexModel = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.CodexModel,
                apiFallbackProvider = options.ApiFallbackProvider,
                apiFallbackModel = options.ApiFallbackModel,
                codexAttemptSeconds = options.CodexAttemptSeconds,
                codexBudgetSeconds = options.CodexBudgetSeconds,
                apiAttemptSeconds = options.ApiAttemptSeconds,
                types = snapshot.Items.Select(i => new
                {
                    assessmentType = i.AssessmentType,
                    arrived = i.Arrived,
                    queued = i.Queued,
                    waiting = i.Waiting,
                    inFlight = i.InFlight,
                    gateTimeouts = i.GateTimeouts,
                    codexTotal = i.CodexTotal,
                    codexSuccess = i.CodexSuccess,
                    codexQuota = i.CodexQuota,
                    codexTimeout = i.CodexTimeout,
                    codexUnavailable = i.CodexUnavailable,
                    codexOtherFailure = i.CodexOtherFailure,
                    apiFallbacks = i.ApiFallbacks,
                    completed = i.TotalCompleted,
                    fallbackCompleted = i.FallbackCompleted,
                    avgQueueWaitMs = i.AvgQueueWaitMs,
                    avgTotalDurationMs = i.AvgTotalDurationMs,
                    lastFallbackReason = i.LastFallbackReason,
                }),
            });
        });

        // ═══ Writing AI subscription provider (owner directive 2026-09-29) ════
        // Read model for the /admin/writing-ai page: mode, thresholds, quota
        // snapshot, current primary, and per-provider counters for the six
        // writing feature codes.
        group.MapGet("/writing-provider", async (
            LearnerDbContext db,
            OetLearner.Api.Services.Writing.IWritingSubscriptionQuotaService quota,
            OetLearner.Api.Services.Settings.IRuntimeSettingsProvider settings,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var row = await settings.GetRawAsync(ct);
            var snapshot = await quota.GetSnapshotAsync(ct);
            var now = clock.GetUtcNow();
            var todayKey = now.ToString("yyyy-MM-dd");
            var weekAgo = now.AddDays(-7);

            var claude = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.Claude;
            var claudeApi = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.ClaudeApi;
            var codex = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.Codex;

            // Count the whole 3-level chain (subscription + Claude API + Codex).
            // The secondary reviewer also lands on the Codex provider row; it is reported separately below so it is
            // never counted as a grading fallback or as grading tokens.
            var reviewCode = AiFeatureCodes.WritingGradeReview;
            var usage = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.ProviderId == claude || r.ProviderId == claudeApi || r.ProviderId == codex)
                .Where(r => r.FeatureCode != reviewCode)
                .Where(r => r.CreatedAt >= weekAgo)
                .GroupBy(r => r.ProviderId)
                .Select(g => new
                {
                    provider = g.Key,
                    callsWeek = g.Count(),
                    successesWeek = g.Count(x => x.Outcome == AiCallOutcome.Success),
                    tokensWeek = g.Sum(x => (long)x.PromptTokens + x.CompletionTokens),
                    costWeek = g.Sum(x => x.CostEstimateUsd),
                })
                .ToListAsync(ct);

            var gradedToday = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.FeatureCode == AiFeatureCodes.WritingGrade
                            && r.PeriodDayKey == todayKey
                            && r.Outcome == AiCallOutcome.Success)
                .CountAsync(ct);
            var gradedWeek = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.FeatureCode == AiFeatureCodes.WritingGrade
                            && r.CreatedAt >= weekAgo
                            && r.Outcome == AiCallOutcome.Success)
                .CountAsync(ct);
            var fallbackCountWeek = await db.AiUsageRecords.AsNoTracking()
                .Where(r => (r.ProviderId == codex || r.ProviderId == claudeApi) && r.CreatedAt >= weekAgo)
                .Where(r => r.FeatureCode != reviewCode)
                .CountAsync(ct);
            var reviewerCallsWeek = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.FeatureCode == reviewCode && r.CreatedAt >= weekAgo)
                .CountAsync(ct);
            var reviewerSuccessesWeek = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.FeatureCode == reviewCode && r.CreatedAt >= weekAgo && r.Outcome == AiCallOutcome.Success)
                .CountAsync(ct);
            // Which route actually ran each review this week: the Codex subscription, or the API reviewer
            // fallback the shared reviewer pipeline routes to when Codex cannot take/complete the review.
            var reviewerByProviderWeek = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.FeatureCode == reviewCode && r.CreatedAt >= weekAgo)
                .GroupBy(r => r.ProviderId)
                .Select(g => new { provider = g.Key, calls = g.Count(), successes = g.Count(x => x.Outcome == AiCallOutcome.Success) })
                .ToListAsync(ct);

            var claudeRow = usage.FirstOrDefault(u => u.provider == claude);
            var claudeApiRow = usage.FirstOrDefault(u => u.provider == claudeApi);
            var codexRow = usage.FirstOrDefault(u => u.provider == codex);

            // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): what the recovery sweep would pick up
            // right now split by lane, and how many runs each lane had (one audit row per run, written by the pipeline).
            // Read-only operational telemetry; nothing here changes an order or a setting.
            var queueSnapshot = await OetLearner.Api.Services.Writing.WritingGradePriority.SnapshotAsync(db, now, ct);
            var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
            var laneRows = await db.AuditEvents.AsNoTracking()
                .Where(a => a.ActorId == OetLearner.Api.Services.Writing.WritingGradePriority.AuditActorId
                            && a.OccurredAt >= weekAgo)
                .GroupBy(a => a.Action)
                .Select(g => new
                {
                    action = g.Key,
                    week = g.Count(),
                    today = g.Count(x => x.OccurredAt >= dayStart),
                })
                .ToListAsync(ct);
            var priorityLaneRow = laneRows.FirstOrDefault(
                r => r.action == OetLearner.Api.Services.Writing.WritingGradePriority.AuditActionPriority);
            var normalLaneRow = laneRows.FirstOrDefault(
                r => r.action == OetLearner.Api.Services.Writing.WritingGradePriority.AuditActionNormal);

            var mode = string.IsNullOrWhiteSpace(row.WritingAiProviderMode)
                ? OetLearner.Api.Services.Writing.WritingSubscriptionProviders.ModeAuto
                : row.WritingAiProviderMode;
            var failoverPct = row.WritingAiFailoverPct
                ?? OetLearner.Api.Services.Writing.WritingSubscriptionProviders.DefaultFailoverPct;
            var warnPct = row.WritingAiWarnPct
                ?? OetLearner.Api.Services.Writing.WritingSubscriptionProviders.DefaultWarnPct;
            var util = snapshot.UtilizationPct;
            // Owner hard rule MAX-ALWAYS-ON (2026-10-02): no marker, mode or
            // threshold ever routes around Claude Max, so there is no failover
            // state to report. The field stays for older clients.
            const bool failoverActive = false;

            return Results.Ok(new
            {
                mode,
                warnPct,
                failoverPct,
                quota = new
                {
                    utilizationPct = util,
                    resetsAt = snapshot.ResetsAt,
                    source = snapshot.Source,
                    weeklyTokensUsed = snapshot.WeeklyTokensUsed,
                    weeklyTokenCap = snapshot.WeeklyTokenCap,
                    sampledAt = snapshot.SampledAt,
                },
                quotaExceededUntil = row.WritingAiClaudeQuotaExceededUntil,
                failoverActive,
                currentPrimary = new
                {
                    // Claude Max is always tried first (MAX-ALWAYS-ON).
                    provider = claude,
                    model = OetLearner.Api.Services.Writing.WritingSubscriptionProviders.ClaudeModel,
                },
                gradedToday,
                gradedWeek,
                fallbackCountWeek,
                reviewerCallsWeek,
                reviewerSuccessesWeek,
                reviewerByProviderWeek = reviewerByProviderWeek.Select(r => new { provider = r.provider, calls = r.calls, successes = r.successes }),
                queue = new
                {
                    enabled = queueSnapshot.Enabled,
                    dueNow = queueSnapshot.DueNow,
                    priorityDue = queueSnapshot.PriorityDue,
                    normalDue = queueSnapshot.NormalDue,
                    oldestDueAgeSeconds = queueSnapshot.OldestDueAgeSeconds,
                },
                lanes = new
                {
                    priorityToday = priorityLaneRow?.today ?? 0,
                    normalToday = normalLaneRow?.today ?? 0,
                    priority7d = priorityLaneRow?.week ?? 0,
                    normal7d = normalLaneRow?.week ?? 0,
                },
                claude = new { callsWeek = claudeRow?.callsWeek ?? 0, tokensWeek = claudeRow?.tokensWeek ?? 0L },
                claudeApi = new
                {
                    callsWeek = claudeApiRow?.callsWeek ?? 0,
                    tokensWeek = claudeApiRow?.tokensWeek ?? 0L,
                    // Real pay-as-you-go spend on the Anthropic API (level 2).
                    costWeekUsd = claudeApiRow?.costWeek ?? 0m,
                },
                codex = new
                {
                    callsWeek = codexRow?.callsWeek ?? 0,
                    tokensWeek = codexRow?.tokensWeek ?? 0L,
                    // Subscription cost is $0 marginal; report the recorded (0.00)
                    // spend and let the UI compute an API-equivalent estimate.
                    recordedCostWeekUsd = codexRow?.costWeek ?? 0m,
                },
            });
        });

        // Update mode + thresholds. Partial: null leaves a field unchanged.
        // MAX-ALWAYS-ON: only auto/claude are accepted (both mean "Max first");
        // thresholds and the quota marker are still stored but inert.
        group.MapPut("/writing-provider", async Task<IResult> (
            WritingAiProviderUpdateRequest request,
            LearnerDbContext db,
            OetLearner.Api.Services.Settings.IRuntimeSettingsProvider settings,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            if (request.Mode is not null)
            {
                var m = request.Mode.Trim().ToLowerInvariant();
                if (m is not ("auto" or "claude"))
                    return MaxAlwaysOn(400);
            }
            if (request.WarnPct is double w && (w <= 0 || w > 100))
                return Results.BadRequest(new { error = "invalid_warn_pct", message = "warnPct must be in (0,100]." });
            if (request.FailoverPct is double f && (f <= 0 || f > 100))
                return Results.BadRequest(new { error = "invalid_failover_pct", message = "failoverPct must be in (0,100]." });

            var row = await db.RuntimeSettings.FirstOrDefaultAsync(r => r.Id == "default", ct);
            if (row is null)
            {
                row = new Domain.RuntimeSettingsRow { Id = "default", UpdatedAt = clock.GetUtcNow() };
                db.RuntimeSettings.Add(row);
            }
            if (request.Mode is not null) row.WritingAiProviderMode = request.Mode.Trim().ToLowerInvariant();
            if (request.WarnPct is double warn) row.WritingAiWarnPct = warn;
            if (request.FailoverPct is double fo) row.WritingAiFailoverPct = fo;
            if (request.ClearQuotaMarker == true) row.WritingAiClaudeQuotaExceededUntil = null;
            await db.SaveChangesAsync(ct);
            settings.Invalidate();
            return Results.Ok(new { ok = true });
        });

        // ═══ Package 32 / OET Mastery priority lane self-check (owner directive 13 Oct 2026) ═══
        // On-demand, admin-only product evidence (owner-confirmed in-app self-check carve-out; never CI, never
        // scheduled). Feeds fixed cases through the REAL ordering, release-window and reviewer-gate code on the server.
        // Writes nothing, reads no database row, calls no AI provider and never touches the production queue or gate.
        group.MapPost("/writing-priority-queue/self-check", async (TimeProvider clock, CancellationToken ct) =>
            Results.Ok(await OetLearner.Api.Services.Writing.WritingPriorityQueueSelfCheck.RunAsync(clock.GetUtcNow(), ct)));

        // ═══ Quota plans ═══════════════════════════════════════════════════
        group.MapGet("/plans", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var plans = await db.AiQuotaPlans.AsNoTracking()
                .OrderBy(p => p.DisplayOrder).ThenBy(p => p.Code)
                .ToListAsync(ct);
            return Results.Ok(plans);
        });

        group.MapPost("/plans", async (AiQuotaPlanUpsertDto dto, LearnerDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Name))
            {
                return new ApiErrorResult(400, "ai_admin_code_name_required", "Code and Name are required.");
            }
            var now = DateTimeOffset.UtcNow;
            var plan = new AiQuotaPlan
            {
                Id = Guid.NewGuid().ToString("N"),
                Code = dto.Code.Trim().ToLowerInvariant(),
                Name = dto.Name.Trim(),
                Description = dto.Description ?? string.Empty,
                Period = dto.Period,
                MonthlyTokenCap = dto.MonthlyTokenCap,
                DailyTokenCap = dto.DailyTokenCap,
                MaxConcurrentRequests = dto.MaxConcurrentRequests,
                RolloverPolicy = dto.RolloverPolicy,
                RolloverCapPct = dto.RolloverCapPct,
                OveragePolicy = dto.OveragePolicy,
                OverageRatePer1kTokens = dto.OverageRatePer1kTokens,
                AutoUpgradeTargetPlanCode = dto.AutoUpgradeTargetPlanCode,
                DegradeModel = dto.DegradeModel,
                AllowedFeaturesCsv = dto.AllowedFeaturesCsv ?? string.Empty,
                AllowedModelsCsv = dto.AllowedModelsCsv ?? string.Empty,
                IsActive = dto.IsActive,
                DisplayOrder = dto.DisplayOrder,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.AiQuotaPlans.Add(plan);
            await SaveWithAuditAsync(db, http, "AiQuotaPlanCreated", plan.Id, plan.Code, ct);
            return Results.Created($"/v1/admin/ai/plans/{plan.Id}", plan);
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/plans/{id}", async (string id, AiQuotaPlanUpsertDto dto, LearnerDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var plan = await db.AiQuotaPlans.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null) return Results.NotFound();
            plan.Name = dto.Name?.Trim() ?? plan.Name;
            plan.Description = dto.Description ?? plan.Description;
            plan.Period = dto.Period;
            plan.MonthlyTokenCap = dto.MonthlyTokenCap;
            plan.DailyTokenCap = dto.DailyTokenCap;
            plan.MaxConcurrentRequests = dto.MaxConcurrentRequests;
            plan.RolloverPolicy = dto.RolloverPolicy;
            plan.RolloverCapPct = dto.RolloverCapPct;
            plan.OveragePolicy = dto.OveragePolicy;
            plan.OverageRatePer1kTokens = dto.OverageRatePer1kTokens;
            plan.AutoUpgradeTargetPlanCode = dto.AutoUpgradeTargetPlanCode;
            plan.DegradeModel = dto.DegradeModel;
            plan.AllowedFeaturesCsv = dto.AllowedFeaturesCsv ?? string.Empty;
            plan.AllowedModelsCsv = dto.AllowedModelsCsv ?? string.Empty;
            plan.IsActive = dto.IsActive;
            plan.DisplayOrder = dto.DisplayOrder;
            plan.UpdatedAt = DateTimeOffset.UtcNow;
            await SaveWithAuditAsync(db, http, "AiQuotaPlanUpdated", plan.Id, plan.Code, ct);
            return Results.Ok(plan);
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/plans/{id}", async (string id, LearnerDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var plan = await db.AiQuotaPlans.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null) return Results.NotFound();
            plan.IsActive = false;
            plan.UpdatedAt = DateTimeOffset.UtcNow;
            await SaveWithAuditAsync(db, http, "AiQuotaPlanDeactivated", plan.Id, plan.Code, ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Global policy / kill-switch / budget ══════════════════════════
        group.MapGet("/global-policy", async (IAiQuotaService quota, CancellationToken ct) =>
        {
            var policy = await quota.GetGlobalPolicyAsync(ct);
            return Results.Ok(policy);
        });

        group.MapPut("/global-policy", async (
            AiGlobalPolicyUpsertDto dto,
            LearnerDbContext db,
            IMemoryCache cache,
            HttpContext http,
            CancellationToken ct) =>
        {
            var row = await db.AiGlobalPolicies.FirstOrDefaultAsync(p => p.Id == "global", ct);
            if (row is null)
            {
                row = new AiGlobalPolicy { Id = "global" };
                db.AiGlobalPolicies.Add(row);
            }
            row.KillSwitchEnabled = dto.KillSwitchEnabled;
            row.KillSwitchScope = dto.KillSwitchScope;
            row.KillSwitchReason = dto.KillSwitchReason;
            row.DisabledFeaturesCsv = NormaliseCsv(dto.DisabledFeaturesCsv);
            row.MonthlyBudgetUsd = dto.MonthlyBudgetUsd;
            row.SoftWarnPct = Math.Clamp(dto.SoftWarnPct, 0, 100);
            row.HardKillPct = Math.Clamp(dto.HardKillPct, 0, 150);
            row.AllowByokOnScoringFeatures = dto.AllowByokOnScoringFeatures;
            row.AllowByokOnNonScoringFeatures = dto.AllowByokOnNonScoringFeatures;
            row.DefaultPlatformProviderId = string.IsNullOrWhiteSpace(dto.DefaultPlatformProviderId)
                ? "digitalocean-serverless" : dto.DefaultPlatformProviderId.Trim();
            row.ByokErrorCooldownHours = Math.Max(0, dto.ByokErrorCooldownHours);
            row.ByokTransientRetryCount = Math.Clamp(dto.ByokTransientRetryCount, 0, 5);
            row.AnomalyDetectionEnabled = dto.AnomalyDetectionEnabled;
            row.AnomalyMultiplierX = Math.Max(2m, dto.AnomalyMultiplierX);
            // Null = a client that predates the switch: keep the stored value.
            row.EnforceSpendCaps = dto.EnforceSpendCaps ?? row.EnforceSpendCaps;
            row.RowVersion += 1;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiGlobalPolicyUpdated", "global",
                $"kill_switch={(row.KillSwitchEnabled ? "on" : "off")} enforce_spend_caps={(row.EnforceSpendCaps ? "on" : "off")}", ct);
            cache.Remove(AiQuotaService.GlobalPolicyCacheKey);
            return Results.Ok(row);
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/kill-switch", async (
            AiKillSwitchDto dto,
            LearnerDbContext db,
            IMemoryCache cache,
            HttpContext http,
            CancellationToken ct) =>
        {
            var row = await db.AiGlobalPolicies.FirstOrDefaultAsync(p => p.Id == "global", ct);
            if (row is null)
            {
                row = new AiGlobalPolicy { Id = "global" };
                db.AiGlobalPolicies.Add(row);
            }
            row.KillSwitchEnabled = dto.Enabled;
            row.KillSwitchScope = dto.Scope;
            row.KillSwitchReason = dto.Reason;
            row.RowVersion += 1;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiKillSwitchToggled", "global",
                $"enabled={dto.Enabled} scope={dto.Scope}", ct);
            cache.Remove(AiQuotaService.GlobalPolicyCacheKey);
            return Results.Ok(row);
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Per-user quota overrides ══════════════════════════════════════
        group.MapGet("/users/{userId}/override", async (string userId, LearnerDbContext db, CancellationToken ct) =>
        {
            var row = await db.AiUserQuotaOverrides.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId, ct);
            return Results.Ok(row);
        });

        group.MapPut("/users/{userId}/override", async (
            string userId,
            AiUserOverrideUpsertDto dto,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var row = await db.AiUserQuotaOverrides.FirstOrDefaultAsync(x => x.UserId == userId, ct);
            if (row is null)
            {
                row = new AiUserQuotaOverride { UserId = userId, CreatedAt = DateTimeOffset.UtcNow };
                db.AiUserQuotaOverrides.Add(row);
            }
            row.MonthlyTokenCapOverride = dto.MonthlyTokenCapOverride;
            row.DailyTokenCapOverride = dto.DailyTokenCapOverride;
            row.ForcePlanCode = dto.ForcePlanCode;
            row.AiDisabled = dto.AiDisabled;
            row.Reason = dto.Reason;
            row.GrantedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            row.ExpiresAt = dto.ExpiresAt;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await SaveWithAuditAsync(db, http, "AiUserOverrideUpserted", userId, dto.Reason, ct);
            return Results.Ok(row);
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/users/{userId}/override", async (string userId, LearnerDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var row = await db.AiUserQuotaOverrides.FirstOrDefaultAsync(x => x.UserId == userId, ct);
            if (row is null) return Results.NotFound();
            db.AiUserQuotaOverrides.Remove(row);
            await SaveWithAuditAsync(db, http, "AiUserOverrideRemoved", userId, null, ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Provider registry (Slice 5) ════════════════════════════════════
        group.MapGet("/providers", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var rows = await db.AiProviders.AsNoTracking()
                .OrderBy(p => p.FailoverPriority).ThenBy(p => p.Code)
                .Select(p => new
                {
                    p.Id, p.Code, p.Name, p.Dialect, p.Category, p.BaseUrl, p.ApiKeyHint,
                    p.DefaultModel, p.ReasoningEffort, p.AllowedModelsCsv,
                    p.PricePer1kPromptTokens, p.PricePer1kCompletionTokens,
                    p.RetryCount, p.CircuitBreakerThreshold, p.CircuitBreakerWindowSeconds,
                    p.FailoverPriority, p.IsActive, p.ParticipatesInAutoSelection,
                    p.LastTestedAt, p.LastTestStatus, p.LastTestError,
                    p.CreatedAt, p.UpdatedAt, p.UpdatedByAdminId,
                })
                .ToListAsync(ct);
            return Results.Ok(rows);
        });

        group.MapPost("/providers", async (
            AiProviderUpsertDto dto,
            LearnerDbContext db,
            IDataProtectionProvider dpProvider,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Name))
                return new ApiErrorResult(400, "ai_admin_code_name_required", "Code and Name are required.");
            if (JudgmentPairingError(dto.Dialect, dto.Category) is { } pairingError)
                return pairingError;
            if (string.IsNullOrWhiteSpace(dto.BaseUrl))
                return new ApiErrorResult(400, "ai_provider_base_url_required", "BaseUrl is required.");
            var baseUrl = dto.BaseUrl.Trim();
            var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
            if (unsafeBaseUrlReason is not null)
                return new ApiErrorResult(400, "ai_provider_base_url_unsafe", unsafeBaseUrlReason);
            if (string.IsNullOrWhiteSpace(dto.ApiKey) || dto.ApiKey.Length < 16)
                return new ApiErrorResult(400, "ai_api_key_too_short", "ApiKey is required and must be at least 16 chars.");
            if (RequiresDefaultModel(dto.IsActive, dto.Category, dto.Dialect)
                && string.IsNullOrWhiteSpace(dto.DefaultModel))
                return new ApiErrorResult(400, "ai_provider_default_model_required", "DefaultModel is required for active text-chat providers.");

            var protector = dpProvider.CreateProtector("AiProvider.PlatformKey.v1");
            var now = DateTimeOffset.UtcNow;
            var row = new AiProvider
            {
                Id = Guid.NewGuid().ToString("N"),
                Code = dto.Code.Trim().ToLowerInvariant(),
                Name = dto.Name.Trim(),
                Dialect = dto.Dialect,
                Category = dto.Category,
                BaseUrl = baseUrl,
                EncryptedApiKey = protector.Protect(dto.ApiKey),
                ApiKeyHint = $"…{dto.ApiKey[^4..]}",
                DefaultModel = dto.DefaultModel ?? string.Empty,
                ReasoningEffort = string.IsNullOrWhiteSpace(dto.ReasoningEffort) ? null : dto.ReasoningEffort!.Trim().ToLowerInvariant(),
                AllowedModelsCsv = dto.AllowedModelsCsv ?? string.Empty,
                PricePer1kPromptTokens = dto.PricePer1kPromptTokens,
                PricePer1kCompletionTokens = dto.PricePer1kCompletionTokens,
                RetryCount = dto.RetryCount,
                CircuitBreakerThreshold = dto.CircuitBreakerThreshold,
                CircuitBreakerWindowSeconds = dto.CircuitBreakerWindowSeconds,
                FailoverPriority = dto.FailoverPriority,
                IsActive = dto.IsActive,
                CreatedAt = now,
                UpdatedAt = now,
                UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier),
            };
            db.AiProviders.Add(row);
            await SaveWithAuditAsync(db, http, "AiProviderCreated", row.Id, row.Code, ct);
            pronunciationCredentials.Invalidate();
            return Results.Created($"/v1/admin/ai/providers/{row.Id}",
                new { row.Id, row.Code, row.ApiKeyHint });
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/providers/{id}", async (
            string id,
            AiProviderUpsertDto dto,
            LearnerDbContext db,
            IDataProtectionProvider dpProvider,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            var row = await db.AiProviders.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (row is null) return Results.NotFound();
            // Owner decision 2026-10-09 (Choice B): the Max row may be switched off. Its marker credential still may not be
            // replaced by a real key, which would turn the subscription row into a default-eligible API row.
            if (!string.IsNullOrWhiteSpace(dto.ApiKey) && row.EncryptedApiKey == OetLearner.Api.Services.Seeding.WritingSubscriptionProviderDefaults.MarkerKey)
                return new ApiErrorResult(400, "ai_provider_subscription_row", "This is a subscription bridge and has no API key. Add a separate provider for an API key.");
            if (JudgmentPairingError(dto.Dialect, dto.Category) is { } pairingError)
                return pairingError;
            row.Name = dto.Name?.Trim() ?? row.Name;
            row.Dialect = dto.Dialect;
            row.Category = dto.Category;
            if (!string.IsNullOrWhiteSpace(dto.BaseUrl))
            {
                var baseUrl = dto.BaseUrl.Trim();
                var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
                if (unsafeBaseUrlReason is not null)
                    return new ApiErrorResult(400, "ai_provider_base_url_unsafe", unsafeBaseUrlReason);
                row.BaseUrl = baseUrl;
            }
            if (!string.IsNullOrWhiteSpace(dto.ApiKey) && dto.ApiKey.Length < 16)
                return new ApiErrorResult(400, "ai_api_key_too_short", "ApiKey must be at least 16 chars.");
            if (!string.IsNullOrWhiteSpace(dto.ApiKey))
            {
                var protector = dpProvider.CreateProtector("AiProvider.PlatformKey.v1");
                row.EncryptedApiKey = protector.Protect(dto.ApiKey);
                row.ApiKeyHint = $"…{dto.ApiKey[^4..]}";
            }
            row.DefaultModel = dto.DefaultModel ?? row.DefaultModel;
            if (dto.ReasoningEffort is not null)
            {
                var effort = string.IsNullOrWhiteSpace(dto.ReasoningEffort)
                    ? null
                    : dto.ReasoningEffort.Trim().ToLowerInvariant();

                // Validate rather than trust (owner directive 2026-10-09). This column was previously
                // stored verbatim, so a typo became a SILENT no-op: the provider kept applying its own
                // default effort and nothing said so. Z.AI in particular uses a different ladder
                // (max/xhigh/high/medium/low/minimal/none), so the only honest allow-list is
                // "OpenAI-style levels, plus whatever this provider's probed models actually accept".
                if (effort is not null)
                {
                    var openAiStyle = new[] { "low", "medium", "high" };
                    var probed = await db.AiProviderModelCapabilities.AsNoTracking()
                        .Where(c => c.ProviderCode == row.Code && c.SupportsThinking)
                        .ToListAsync(ct);
                    var allowed = probed
                        .SelectMany(c => (c.AllowedReasoningEffortsCsv ?? string.Empty)
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        .Select(v => v.ToLowerInvariant())
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    if (!openAiStyle.Contains(effort) && !allowed.Contains(effort))
                    {
                        return new ApiErrorResult(400, "ai_reasoning_effort_invalid",
                            $"'{effort}' is not a reasoning level this provider accepts. Probe its capabilities first, "
                            + "or use one of low / medium / high.");
                    }
                }

                row.ReasoningEffort = effort;
            }
            row.AllowedModelsCsv = dto.AllowedModelsCsv ?? row.AllowedModelsCsv;
            row.PricePer1kPromptTokens = dto.PricePer1kPromptTokens;
            row.PricePer1kCompletionTokens = dto.PricePer1kCompletionTokens;
            row.RetryCount = dto.RetryCount;
            row.CircuitBreakerThreshold = dto.CircuitBreakerThreshold;
            row.CircuitBreakerWindowSeconds = dto.CircuitBreakerWindowSeconds;
            row.FailoverPriority = dto.FailoverPriority;
            row.IsActive = dto.IsActive;
            if (RequiresDefaultModel(row.IsActive, row.Category, row.Dialect)
                && string.IsNullOrWhiteSpace(row.DefaultModel))
                return new ApiErrorResult(400, "ai_provider_default_model_required", "DefaultModel is required for active text-chat providers.");
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiProviderUpdated", row.Id, row.Code, ct);
            pronunciationCredentials.Invalidate();
            return Results.Ok(new { row.Id, row.Code, row.ApiKeyHint });
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/providers/{id}", async (
            string id,
            LearnerDbContext db,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            var row = await db.AiProviders.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (row is null) return Results.NotFound();
            row.IsActive = false;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await SaveWithAuditAsync(db, http, "AiProviderDeactivated", row.Id, row.Code, ct);
            pronunciationCredentials.Invalidate();
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // Phase 4: admin "Test connection" probe. Sends a 1-token chat
        // completion to the provider and persists the classifier outcome
        // (ok / auth / rate_limited / network / unknown) plus a timestamp.
        // Bypasses gateway grounding + quota — see
        // AiProviderConnectionTester XML doc.
        group.MapPost("/providers/{code}/test", async (
            string code,
            IAiProviderConnectionTester tester,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct,
            bool? deep) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();
            var result = await tester.TestProviderAsync(code, ct, deep ?? false);
            // Audit AFTER tester.SaveChanges so the audit row reflects
            // the persisted status. Reload to attach to context for the
            // audit save (tester used its own scope-shared db).
            var tracked = await db.AiProviders.FirstAsync(p => p.Code == code, ct);
            await SaveWithAuditAsync(db, http,
                result.Status == AiProviderTestStatuses.Ok ? "AiProviderTested" : "AiProviderTestFailed",
                tracked.Id,
                $"code={code} status={result.Status} latency={result.LatencyMs}ms", ct);
            return Results.Ok(new
            {
                status = result.Status,
                errorMessage = result.ErrorMessage,
                latencyMs = result.LatencyMs,
                testedAt = result.TestedAt,
            });
        }).RequireRateLimiting("PerUserWrite");

        // ── Capability probe (owner directive 2026-10-09) ──────────────────────────────
        // Probes the LIVE endpoint with the REAL key and stores what each model was OBSERVED to
        // do. Documentation cannot answer this for Z.AI: the OpenAPI schema and the model page
        // contradict each other about response_format, so only a call settles it. Admin-triggered
        // only, never a hosted job and never a CI step.
        group.MapPost("/providers/{code}/probe-capabilities", async (
            string code,
            AiProviderCapabilityProbeRequest request,
            IAiProviderCapabilityProbe probe,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();

            var requested = request?.Models is { Length: > 0 }
                ? request.Models.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()).ToArray()
                : null;

            IReadOnlyList<ModelCapabilityResult> results;
            try
            {
                results = await probe.ProbeAsync(code, requested, ct);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "ai_capability_probe_unavailable", ex.Message);
            }

            var tracked = await db.AiProviders.FirstAsync(p => p.Code == code, ct);
            await SaveWithAuditAsync(db, http, "AiProviderCapabilitiesProbed", tracked.Id,
                $"code={code} models={string.Join(',', results.Select(r => $"{r.Model}:{r.Status}"))}", ct);

            return Results.Ok(new
            {
                providerCode = code,
                probedAt = DateTimeOffset.UtcNow,
                results = results.Select(r => new
                {
                    r.Model,
                    r.SupportsTools,
                    r.SupportsVision,
                    r.SupportsDocuments,
                    r.SupportsJsonMode,
                    r.SupportsEmbeddings,
                    r.SupportsStreaming,
                    r.SupportsThinking,
                    r.ThinkingCanBeDisabled,
                    allowedReasoningEfforts = r.AllowedReasoningEfforts,
                    r.MaxTokensCeiling,
                    r.ContextTokens,
                    r.Status,
                    r.Detail,
                }),
            });
        }).RequireRateLimiting("PerUserWrite");

        // ── Prompt-cache probe (owner approval 2026-10-24) ─────────────────────────────────
        // Sends one stable prefix twice to the chosen provider and model with the row's own key and records
        // what the provider REALLY reports as cached. Admin click only, never a job or CI step. It writes
        // nothing but one audit event, which carries the result and is read back by GET .../prompt-cache.
        group.MapPost("/providers/{code}/probe-prompt-cache", async (
            string code,
            AiProviderPromptCacheProbeRequest? request,
            IAiProviderPromptCacheProbe probe,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();

            PromptCacheProbeResult result;
            try
            {
                result = await probe.ProbeAsync(code, request?.Model, request?.Protocol, request?.PromptTokens, request?.PauseSeconds, ct);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "ai_prompt_cache_probe_unavailable", ex.Message);
            }

            await SaveWithAuditAsync(db, http, "AiProviderPromptCacheProbed", providerRow.Id, result.ToAuditJson(), ct);
            return Results.Ok(result);
        }).RequireRateLimiting("PerUserWrite");

        // Latest saved prompt-cache probe result for one provider (null result = never probed).
        group.MapGet("/providers/{code}/prompt-cache", async (
            string code,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();

            var last = await db.AuditEvents.AsNoTracking()
                .Where(e => e.ResourceType == "AiConfig" && e.ResourceId == providerRow.Id
                            && e.Action == "AiProviderPromptCacheProbed")
                .OrderByDescending(e => e.OccurredAt)
                .Select(e => new { e.OccurredAt, e.Details })
                .FirstOrDefaultAsync(ct);

            System.Text.Json.JsonElement? saved = null;
            if (!string.IsNullOrWhiteSpace(last?.Details))
            {
                try { saved = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(last!.Details!); }
                catch (System.Text.Json.JsonException) { /* an unreadable old row reads as never probed */ }
            }

            return Results.Ok(new { providerCode = code, probedAt = last?.OccurredAt, result = saved });
        }).RequireRateLimiting("PerUser");

        // ── Who wins the implicit-default pick, right now ────────────────────────────────
        // The stored auto-selection flag is only useful if you can see its effect. Without this,
        // flipping the toggle is a leap of faith and "why is my route not being used" has no answer
        // anywhere on the screen.
        group.MapGet("/providers/auto-selection", async (
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var rows = await db.AiProviders.AsNoTracking()
                .Where(p => p.Category == AiProviderCategory.TextChat)
                .OrderBy(p => p.FailoverPriority)
                .ToListAsync(ct);

            var candidates = rows
                .Where(AiProviderDefaultEligibility.IsDefaultEligible)
                .ToList();
            var winner = candidates.FirstOrDefault();

            return Results.Ok(new
            {
                // The row that an unrouted feature would resolve to today. Null means nothing is
                // eligible, in which case such a call falls through to the mock provider.
                winner = winner is null ? null : new
                {
                    winner.Id, winner.Code, winner.Name, winner.Dialect,
                    winner.DefaultModel, winner.FailoverPriority,
                },
                eligible = candidates.Select(r => new { r.Code, r.Name, r.FailoverPriority }),
                all = rows.Select(r => new
                {
                    r.Id, r.Code, r.Name, r.Dialect, r.IsActive, r.FailoverPriority,
                    r.ParticipatesInAutoSelection,
                    hasKey = !string.IsNullOrWhiteSpace(r.EncryptedApiKey),
                    reason = AiProviderDefaultEligibility.IneligibilityReason(r),
                }),
            });
        }).RequireRateLimiting("PerUser");

        // Toggle whether a row may be picked implicitly. Stored state, so a vendor's reachability
        // is an owner decision rather than a hardcoded code list requiring a deploy.
        group.MapPut("/providers/{code}/auto-selection", async (
            string code,
            UpdateAiProviderAutoSelectionDto dto,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var row = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == code, ct);
            if (row is null) return Results.NotFound();

            var previous = row.ParticipatesInAutoSelection;
            row.ParticipatesInAutoSelection = dto.Enabled;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http,
                dto.Enabled ? "AiProviderAutoSelectionEnabled" : "AiProviderAutoSelectionDisabled",
                row.Id, $"code={code} {previous}->{dto.Enabled} priority={row.FailoverPriority}", ct);

            return Results.Ok(new
            {
                row.Id, row.Code,
                row.ParticipatesInAutoSelection,
                row.FailoverPriority,
                reason = AiProviderDefaultEligibility.IneligibilityReason(row),
            });
        }).RequireRateLimiting("PerUserWrite");

        // Stored capabilities for a provider, so the admin screen can render the capability table
        // (and the per-model reasoning dropdown) without re-probing.
        group.MapGet("/providers/{code}/capabilities", async (
            string code,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (!await db.AiProviders.AsNoTracking().AnyAsync(p => p.Code == code, ct))
                return Results.NotFound();

            var rows = await db.AiProviderModelCapabilities.AsNoTracking()
                .Where(c => c.ProviderCode == code)
                .OrderBy(c => c.Model)
                .ToListAsync(ct);

            return Results.Ok(new
            {
                providerCode = code,
                capabilities = rows.Select(c => new
                {
                    c.Model, c.SupportsTools, c.SupportsVision, c.SupportsDocuments,
                    c.SupportsJsonMode, c.SupportsEmbeddings, c.SupportsStreaming,
                    c.SupportsThinking, c.ThinkingCanBeDisabled, c.AllowedReasoningEffortsCsv,
                    c.MaxTokensCeiling, c.ContextTokens, c.ProbeStatus, c.ProbeDetail, c.ProbedAtUtc,
                }),
            });
        }).RequireRateLimiting("PerUser");

        // Feature routes that the chosen provider could NOT serve, with the reason. Turns the
        // capability gate from a silent refusal into a screen an owner can read before routing.
        group.MapGet("/providers/{code}/unsupported-features", async (
            string code,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();

            var capabilities = await db.AiProviderModelCapabilities.AsNoTracking()
                .Where(c => c.ProviderCode == code)
                .ToListAsync(ct);
            var byModel = capabilities.ToDictionary(c => c.Model, StringComparer.OrdinalIgnoreCase);

            var verdicts = AiFeatureRouteResolver.KnownFeatureCodes
                .Select(featureCode =>
                {
                    var model = providerRow.DefaultModel;
                    var capability = byModel.TryGetValue(model, out var c) ? c : null;
                    var verdict = AiFeatureCapabilityRequirements.Evaluate(featureCode, providerRow, capability, model);
                    return new { featureCode, verdict.Allowed, verdict.Reason };
                })
                .ToArray();

            return Results.Ok(new
            {
                providerCode = code,
                evaluatedModel = providerRow.DefaultModel,
                supported = verdicts.Where(v => v.Allowed).Select(v => v.featureCode),
                unsupported = verdicts.Where(v => !v.Allowed).Select(v => new { v.featureCode, v.Reason }),
            });
        }).RequireRateLimiting("PerUser");

        // Discover models from an OpenAI-compatible provider via GET /models.
        // Used by the admin "Discover models" button so the operator can
        // pick a model from a dropdown instead of typing a free-form string.
        // Returns 200 with { models: [] } when the provider has no /models
        // route or returns an unexpected shape; bubbles up 502 for auth /
        // network failures so the UI can surface the cause.
        group.MapGet("/providers/{code}/models", async (
            string code,
            LearnerDbContext db,
            IDataProtectionProvider dpProvider,
            IHttpClientFactory httpFactory,
            CancellationToken ct) =>
        {
            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(providerRow.BaseUrl))
                return new ApiErrorResult(400, "ai_provider_base_url_missing", "Provider has no BaseUrl configured.");
            if (string.IsNullOrWhiteSpace(providerRow.EncryptedApiKey))
                return new ApiErrorResult(400, "ai_provider_api_key_missing", "Provider has no API key configured.");

            string apiKey;
            try
            {
                var protector = dpProvider.CreateProtector("AiProvider.PlatformKey.v1");
                apiKey = protector.Unprotect(providerRow.EncryptedApiKey);
            }
            catch (Exception ex)
            {
                return new ApiErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ai_provider_key_decrypt_failed",
                    "The platform API key could not be decrypted. Re-enter the key and save.") { Exception = ex };
            }

            var client = httpFactory.CreateClient("ai-provider-discovery");
            client.Timeout = TimeSpan.FromSeconds(15);
            var unsafeReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(providerRow.BaseUrl);
            if (unsafeReason is not null) return new ApiErrorResult(400, "ai_provider_base_url_unsafe", unsafeReason);
            var url = providerRow.Dialect == AiProviderDialect.Anthropic
                ? $"{AnthropicProvider.NormalizeBaseUrl(providerRow.BaseUrl)}/v1/models?limit=100"
                : $"{providerRow.BaseUrl.TrimEnd('/')}/models";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (providerRow.Dialect == AiProviderDialect.Anthropic)
            {
                req.Headers.TryAddWithoutValidation(AnthropicProvider.ApiKeyHeaderName, apiKey);
                req.Headers.TryAddWithoutValidation(AnthropicProvider.VersionHeaderName, AnthropicProvider.ApiVersion);
            }
            else req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            try
            {
                using var resp = await client.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                {
                    var redactedBody = AiProviderConnectionTester.RedactSecrets(body, apiKey) ?? string.Empty;
                    // Admin-only diagnostics: the upstream body is already redacted.
                    return new ApiErrorResult(
                        StatusCodes.Status502BadGateway,
                        "ai_provider_models_failed",
                        $"Provider /models call failed ({(int)resp.StatusCode}): {(redactedBody.Length > 500 ? redactedBody[..500] : redactedBody)}");
                }
                var models = new List<string>();
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("data", out var data) &&
                        data.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var el in data.EnumerateArray())
                        {
                            if (el.TryGetProperty("id", out var idProp) &&
                                idProp.ValueKind == System.Text.Json.JsonValueKind.String)
                            {
                                var idVal = idProp.GetString();
                                if (!string.IsNullOrWhiteSpace(idVal)) models.Add(idVal);
                            }
                        }
                    }
                }
                catch
                {
                    // Non-JSON or unexpected shape — return empty list rather than 500.
                }
                models.Sort(StringComparer.OrdinalIgnoreCase);
                return Results.Ok(new { models });
            }
            catch (TaskCanceledException ex)
            {
                return new ApiErrorResult(
                    StatusCodes.Status504GatewayTimeout,
                    "ai_provider_models_timeout",
                    "Provider /models call timed out.") { Exception = ex };
            }
            catch (HttpRequestException ex)
            {
                return new ApiErrorResult(
                    StatusCodes.Status502BadGateway,
                    "ai_provider_models_failed",
                    "Provider /models call failed.") { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // Full-pipeline model test. Unlike the cheap auth probe above, this
        // runs a REAL chat completion through the provider for a specific
        // model, exercising the whole chain (connectivity → auth → model
        // routing → a meaningful completion). Used by the UBAG provider board
        // "Test model" button, which first discovers the facade model list so
        // the operator can pick a specific provider/model and verify it
        // end-to-end. Result is persisted server-side like a normal probe.
        group.MapPost("/providers/{code}/test-model", async (
            string code,
            AiProviderModelTestRequest request,
            IAiProviderConnectionTester tester,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(code))
                return new ApiErrorResult(400, "ai_provider_code_required", "Provider code is required.");
            if (request is null || string.IsNullOrWhiteSpace(request.Model))
                return new ApiErrorResult(400, "ai_provider_model_required", "model is required.");

            var providerRow = await db.AiProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == code, ct);
            if (providerRow is null) return Results.NotFound();

            var result = await tester.TestProviderModelAsync(code, request.Model.Trim(), ct);
            var tracked = await db.AiProviders.FirstAsync(p => p.Code == code, ct);
            await SaveWithAuditAsync(db, http,
                result.Status == AiProviderTestStatuses.Ok ? "AiProviderModelTested" : "AiProviderModelTestFailed",
                tracked.Id,
                $"code={code} model={result.Model} status={result.Status} latency={result.LatencyMs}ms", ct);
            return Results.Ok(new
            {
                status = result.Status,
                errorMessage = result.ErrorMessage,
                latencyMs = result.LatencyMs,
                testedAt = result.TestedAt,
                model = result.Model,
                steps = result.Steps.Select(s => new { step = s.Step, detail = s.Detail, ok = s.Ok }),
            });
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Multi-account pool (Phase 2 Slice 2b) ═══════════════════════════
        // Admin CRUD over AiProviderAccount rows. Used today by the Copilot
        // dialect to spread requests across multiple PATs with auto-failover
        // (see AiProviderAccountRegistry + CopilotAiModelProvider). Other
        // dialects can use it too — the pool is generic.
        group.MapGet("/providers/{providerId}/accounts", async (
            string providerId,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var providerExists = await db.AiProviders.AsNoTracking()
                .AnyAsync(p => p.Id == providerId, ct);
            if (!providerExists) return Results.NotFound();

            var rows = await db.AiProviderAccounts.AsNoTracking()
                .Where(a => a.ProviderId == providerId)
                .OrderBy(a => a.Priority).ThenBy(a => a.Label)
                .Select(a => new
                {
                    a.Id, a.ProviderId, a.Label, a.ApiKeyHint,
                    a.MonthlyRequestCap, a.RequestsUsedThisMonth,
                    a.Priority, a.ExhaustedUntil, a.IsActive,
                    a.PeriodMonthKey,
                    a.LastTestedAt, a.LastTestStatus, a.LastTestError,
                    a.CreatedAt, a.UpdatedAt, a.UpdatedByAdminId,
                })
                .ToListAsync(ct);
            return Results.Ok(rows);
        });

        group.MapPost("/providers/{providerId}/accounts", async (
            string providerId,
            AiProviderAccountUpsertDto dto,
            LearnerDbContext db,
            IDataProtectionProvider dpProvider,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Label))
                return new ApiErrorResult(400, "ai_provider_account_label_required", "Label is required.");
            if (string.IsNullOrWhiteSpace(dto.ApiKey) || dto.ApiKey.Length < 16)
                return new ApiErrorResult(400, "ai_api_key_too_short", "ApiKey is required and must be at least 16 chars.");
            if (dto.MonthlyRequestCap is < 1)
                return new ApiErrorResult(400, "ai_provider_account_cap_invalid", "MonthlyRequestCap must be null or >= 1.");

            var providerExists = await db.AiProviders.AsNoTracking()
                .AnyAsync(p => p.Id == providerId, ct);
            if (!providerExists) return Results.NotFound();

            var protector = dpProvider.CreateProtector("AiProvider.PlatformKey.v1");
            var now = DateTimeOffset.UtcNow;
            var row = new AiProviderAccount
            {
                Id = Guid.NewGuid().ToString("N"),
                ProviderId = providerId,
                Label = dto.Label.Trim(),
                EncryptedApiKey = protector.Protect(dto.ApiKey),
                ApiKeyHint = $"…{dto.ApiKey[^4..]}",
                MonthlyRequestCap = dto.MonthlyRequestCap,
                RequestsUsedThisMonth = 0,
                Priority = dto.Priority,
                ExhaustedUntil = null,
                IsActive = dto.IsActive,
                PeriodMonthKey = now.ToString("yyyy-MM"),
                CreatedAt = now,
                UpdatedAt = now,
                UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier),
            };
            db.AiProviderAccounts.Add(row);
            await SaveWithAuditAsync(db, http, "AiProviderAccountCreated", row.Id,
                $"provider={providerId} label={row.Label}", ct);
            pronunciationCredentials.Invalidate();
            return Results.Created(
                $"/v1/admin/ai/providers/{providerId}/accounts/{row.Id}",
                new { row.Id, row.Label, row.ApiKeyHint });
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/providers/{providerId}/accounts/{accountId}", async (
            string providerId,
            string accountId,
            AiProviderAccountUpsertDto dto,
            LearnerDbContext db,
            IDataProtectionProvider dpProvider,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            var row = await db.AiProviderAccounts
                .FirstOrDefaultAsync(a => a.Id == accountId && a.ProviderId == providerId, ct);
            if (row is null) return Results.NotFound();

            if (!string.IsNullOrWhiteSpace(dto.Label)) row.Label = dto.Label.Trim();
            if (!string.IsNullOrWhiteSpace(dto.ApiKey))
            {
                if (dto.ApiKey.Length < 16)
                    return new ApiErrorResult(400, "ai_api_key_too_short", "ApiKey must be at least 16 chars.");
                var protector = dpProvider.CreateProtector("AiProvider.PlatformKey.v1");
                row.EncryptedApiKey = protector.Protect(dto.ApiKey);
                row.ApiKeyHint = $"…{dto.ApiKey[^4..]}";
            }
            if (dto.MonthlyRequestCap is < 1)
                return new ApiErrorResult(400, "ai_provider_account_cap_invalid", "MonthlyRequestCap must be null or >= 1.");
            row.MonthlyRequestCap = dto.MonthlyRequestCap;
            row.Priority = dto.Priority;
            row.IsActive = dto.IsActive;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);

            await SaveWithAuditAsync(db, http, "AiProviderAccountUpdated", row.Id,
                $"provider={providerId} label={row.Label}", ct);
            pronunciationCredentials.Invalidate();
            return Results.Ok(new { row.Id, row.Label, row.ApiKeyHint });
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/providers/{providerId}/accounts/{accountId}", async (
            string providerId,
            string accountId,
            LearnerDbContext db,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            var row = await db.AiProviderAccounts
                .FirstOrDefaultAsync(a => a.Id == accountId && a.ProviderId == providerId, ct);
            if (row is null) return Results.NotFound();
            row.IsActive = false;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiProviderAccountDeactivated", row.Id,
                $"provider={providerId} label={row.Label}", ct);
            pronunciationCredentials.Invalidate();
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // Manual "release from quarantine + reset counter" — mostly for ops
        // when an account was wrongly 401'd or to test failover. Audited.
        group.MapPost("/providers/{providerId}/accounts/{accountId}/reset", async (
            string providerId,
            string accountId,
            LearnerDbContext db,
            HttpContext http,
            IPronunciationCredentialResolver pronunciationCredentials,
            CancellationToken ct) =>
        {
            var row = await db.AiProviderAccounts
                .FirstOrDefaultAsync(a => a.Id == accountId && a.ProviderId == providerId, ct);
            if (row is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            row.RequestsUsedThisMonth = 0;
            row.ExhaustedUntil = null;
            row.PeriodMonthKey = now.ToString("yyyy-MM");
            row.UpdatedAt = now;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiProviderAccountReset", row.Id,
                $"provider={providerId} label={row.Label}", ct);
            pronunciationCredentials.Invalidate();
            return Results.Ok(new { row.Id, row.RequestsUsedThisMonth, row.ExhaustedUntil });
        }).RequireRateLimiting("PerUserWrite");

        // Phase 4: per-account connectivity probe. Same classifier as the
        // provider-level probe but uses the account's PAT.
        group.MapPost("/providers/{providerId}/accounts/{accountId}/test", async (
            string providerId,
            string accountId,
            IAiProviderConnectionTester tester,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var exists = await db.AiProviderAccounts.AsNoTracking()
                .AnyAsync(a => a.Id == accountId && a.ProviderId == providerId, ct);
            if (!exists) return Results.NotFound();
            var result = await tester.TestAccountAsync(providerId, accountId, ct);
            await SaveWithAuditAsync(db, http,
                result.Status == AiProviderTestStatuses.Ok ? "AiProviderAccountTested" : "AiProviderAccountTestFailed",
                accountId,
                $"provider={providerId} status={result.Status} latency={result.LatencyMs}ms", ct);
            return Results.Ok(new
            {
                status = result.Status,
                errorMessage = result.ErrorMessage,
                latencyMs = result.LatencyMs,
                testedAt = result.TestedAt,
            });
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Per-feature routing overrides (Phase 7) ═══════════════════════
        // GET   /v1/admin/ai/feature-routes              → list all rows + known feature codes
        // POST  /v1/admin/ai/feature-routes              → upsert a single route
        // POST  /v1/admin/ai/feature-routes/bulk-copilot → flip the canonical bulk-route set to copilot
        // DELETE /v1/admin/ai/feature-routes/{featureCode}
        group.MapGet("/feature-routes", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var rows = await db.AiFeatureRoutes.AsNoTracking()
                .OrderBy(r => r.FeatureCode)
                .Select(r => new
                {
                    r.Id, r.FeatureCode, r.ProviderCode, r.Model, r.IsActive,
                    r.CreatedAt, r.UpdatedAt, r.UpdatedByAdminId,
                })
                .ToListAsync(ct);
            return Results.Ok(new
            {
                rows,
                knownFeatureCodes = AiFeatureRouteResolver.KnownFeatureCodes,
                copilotBulkRouteTargets = AiFeatureRouteResolver.CopilotBulkRouteTargets,
            });
        });

        group.MapPost("/feature-routes/{featureCode}/rollback", async (
            string featureCode,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var canonical = AiFeatureRouteResolver.CanonicalFeatureCode(featureCode);
            if (canonical is null) return Results.NotFound();
            var row = await db.AiFeatureRoutes.FirstOrDefaultAsync(r => r.FeatureCode == canonical, ct);
            if (row is null) return Results.NotFound();
            var latest = await db.AiProviderBenchmarkRuns
                .Where(r => r.FeatureCode == canonical && r.RollbackProviderCode != null)
                .OrderByDescending(r => r.RecordedAt)
                .FirstOrDefaultAsync(ct);
            var targetProvider = latest?.RollbackProviderCode ?? "anthropic";
            var targetModel = latest?.RollbackModel;
            var previous = $"{row.ProviderCode}:{row.Model}";
            row.ProviderCode = targetProvider;
            row.Model = targetModel;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            await SaveWithAuditAsync(db, http, "AiFeatureRouteRolledBack", row.Id,
                $"feature={canonical} from={previous} to={targetProvider}:{targetModel} rollbackTarget={latest?.Id ?? "claude-default"}", ct);
            return Results.Ok(new { row.Id, row.FeatureCode, row.ProviderCode, row.Model, rollbackTarget = latest?.Id ?? "claude-default" });
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/feature-routes", async (
            AiFeatureRouteUpsertDto dto,
            LearnerDbContext db,
            IAiFeatureRouteResolver resolver,
            IAiProviderRouteApprovalService approval,
            HttpContext http,
            CancellationToken ct) =>
        {
            var featureCode = AiFeatureRouteResolver.CanonicalFeatureCode(dto.FeatureCode);
            if (featureCode is null || !resolver.IsKnownFeatureCode(featureCode))
                return new ApiErrorResult(400, "ai_feature_code_unknown", "Unknown feature code.");
            if (string.IsNullOrWhiteSpace(dto.ProviderCode))
                return new ApiErrorResult(400, "ai_provider_code_required", "ProviderCode is required.");
            var providerCode = dto.ProviderCode.Trim().ToLowerInvariant();

            var routeProvider = await db.AiProviders.AsNoTracking()
                .Where(p => p.Code == providerCode && p.IsActive)
                .Select(p => new { p.Id, p.Dialect, p.Category, p.DefaultModel })
                .FirstOrDefaultAsync(ct);
            if (routeProvider is null)
                return new ApiErrorResult(400, "ai_provider_inactive", $"Provider '{providerCode}' is not registered or not active.");
            // TypeSafe Jev is a typed-judgment API with no chat adapter: a route onto it
            // would silently fall through to the default provider, so refuse it up front.
            if (routeProvider.Category == AiProviderCategory.Judgment || routeProvider.Dialect == AiProviderDialect.TypeSafeJev)
                return new ApiErrorResult(400, "ai_provider_not_routable", $"Provider '{providerCode}' is a typed-judgment provider and cannot be a feature route target.");

            // Capability gate (owner directive 2026-10-09): a route is only accepted when the target
            // model was OBSERVED to do what the feature needs. Without this, a route onto a model that
            // cannot OCR / stream / emit JSON is accepted here and fails at call time, where the
            // failure looks like a vendor outage rather than a misconfiguration.
            var requestedModel = string.IsNullOrWhiteSpace(dto.Model) ? null : dto.Model.Trim();
            var capability = requestedModel is null
                ? null
                : await db.AiProviderModelCapabilities.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.ProviderCode == providerCode && c.Model == requestedModel, ct);

            var providerForGate = new AiProvider
            {
                Id = routeProvider.Id,
                Code = providerCode,
                Name = providerCode,
                Category = routeProvider.Category,
                Dialect = routeProvider.Dialect,
                DefaultModel = routeProvider.DefaultModel,
            };
            var verdict = AiFeatureCapabilityRequirements.Evaluate(featureCode, providerForGate, capability, requestedModel);
            if (!verdict.Allowed)
                return new ApiErrorResult(400, "ai_provider_capability_mismatch", verdict.Reason);

            var now = DateTimeOffset.UtcNow;
            var row = await db.AiFeatureRoutes.FirstOrDefaultAsync(r => r.FeatureCode == featureCode, ct);
            try
            {
                await approval.EnsureSwitchAllowedAsync(new AiRouteSwitchRequest(
                    featureCode,
                    providerCode,
                    string.IsNullOrWhiteSpace(dto.Model) ? null : dto.Model.Trim(),
                    dto.BenchmarkRunId,
                    row?.Id,
                    row?.ProviderCode,
                    row?.Model), ct);
            }
            catch (AiProviderRouteRefusedException ex)
            {
                return new ApiErrorResult(409, "ai_route_switch_refused", ApiErrorResult.SafeMessage(ex, "The route switch was refused.")) { Exception = ex };
            }

            var auditEvent = row is null ? "AiFeatureRouteCreated" : "AiFeatureRouteUpdated";
            var previousProvider = row?.ProviderCode ?? "anthropic";
            var previousModel = row?.Model;
            if (row is null)
            {
                row = new AiFeatureRoute
                {
                    Id = Guid.NewGuid().ToString("N"),
                    FeatureCode = featureCode,
                    CreatedAt = now,
                };
                db.AiFeatureRoutes.Add(row);
            }
            row.ProviderCode = providerCode;
            row.Model = string.IsNullOrWhiteSpace(dto.Model) ? null : dto.Model.Trim();
            row.IsActive = dto.IsActive;
            row.UpdatedAt = now;
            row.UpdatedByAdminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!string.IsNullOrWhiteSpace(dto.BenchmarkRunId))
            {
                var run = await db.AiProviderBenchmarkRuns.FirstOrDefaultAsync(r => r.Id == dto.BenchmarkRunId, ct);
                if (run is not null)
                {
                    run.RollbackTargetRouteId = row.Id;
                    run.RollbackProviderCode = previousProvider;
                    run.RollbackModel = previousModel;
                }
            }
            await SaveWithAuditAsync(db, http, auditEvent, row.Id,
                $"feature={featureCode} provider={providerCode} active={dto.IsActive} rollbackTarget={previousProvider}:{previousModel} benchmarkRun={dto.BenchmarkRunId}", ct);
            return Results.Ok(new { row.Id, row.FeatureCode, row.ProviderCode, row.Model, row.IsActive, rollbackTarget = $"{previousProvider}:{previousModel}" });
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/feature-routes/{featureCode}", async (
            string featureCode, LearnerDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var canonicalFeatureCode = AiFeatureRouteResolver.CanonicalFeatureCode(featureCode);
            if (canonicalFeatureCode is null) return Results.NotFound();
            var row = await db.AiFeatureRoutes.FirstOrDefaultAsync(r => r.FeatureCode == canonicalFeatureCode, ct);
            if (row is null) return Results.NotFound();
            db.AiFeatureRoutes.Remove(row);
            await SaveWithAuditAsync(db, http, "AiFeatureRouteDeleted", row.Id,
                $"feature={canonicalFeatureCode}", ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // Bulk-route action — flips the canonical set of feature codes to
        // route through the Copilot provider. Refuses when no Copilot row
        // is registered + active so the UI can disable the button.
        group.MapPost("/feature-routes/bulk-copilot", async (
            LearnerDbContext db,
            IAiProviderRouteApprovalService approval,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string copilot = "copilot";
            var copilotActive = await db.AiProviders.AsNoTracking()
                .AnyAsync(p => p.Code == copilot && p.IsActive, ct);
            if (!copilotActive)
                return new ApiErrorResult(400, "ai_provider_inactive", "Copilot provider is not registered or not active.");
            if (!approval.IsClaudeRoute(copilot, null))
            {
                return new ApiErrorResult(
                    409,
                    "ai_bulk_copilot_blocked",
                    "Bulk Copilot routing is blocked until each target has a recorded passing benchmark run. Switch per feature with a BenchmarkRunId.");
            }

            var now = DateTimeOffset.UtcNow;
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var existing = await db.AiFeatureRoutes
                .Where(r => AiFeatureRouteResolver.CopilotBulkRouteTargets.Contains(r.FeatureCode))
                .ToListAsync(ct);
            var existingByCode = existing.ToDictionary(r => r.FeatureCode, StringComparer.OrdinalIgnoreCase);

            var changed = new List<string>();
            foreach (var featureCode in AiFeatureRouteResolver.CopilotBulkRouteTargets)
            {
                if (existingByCode.TryGetValue(featureCode, out var row))
                {
                    if (string.Equals(row.ProviderCode, copilot, StringComparison.OrdinalIgnoreCase)
                        && row.IsActive)
                    {
                        continue;
                    }
                    row.ProviderCode = copilot;
                    row.IsActive = true;
                    row.UpdatedAt = now;
                    row.UpdatedByAdminId = adminId;
                }
                else
                {
                    db.AiFeatureRoutes.Add(new AiFeatureRoute
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        FeatureCode = featureCode,
                        ProviderCode = copilot,
                        Model = null,
                        IsActive = true,
                        CreatedAt = now,
                        UpdatedAt = now,
                        UpdatedByAdminId = adminId,
                    });
                }
                changed.Add(featureCode);
            }

            await SaveWithAuditAsync(db, http, "AiFeatureRoutesBulkCopilot", "*",
                $"changed={string.Join(',', changed)}", ct);
            return Results.Ok(new { changed });
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Credit ledger (Slice 6) ═══════════════════════════════════════
        group.MapGet("/users/{userId}/credits", async (
            string userId, IAiCreditService credits, CancellationToken ct, int? page, int? pageSize) =>
        {
            var balance = await credits.GetBalanceAsync(userId, ct);
            var entries = await credits.ListAsync(userId, page ?? 1, pageSize ?? 50, ct);
            return Results.Ok(new { balance, entries });
        });

        group.MapPost("/users/{userId}/credits/grant", async (
            string userId,
            AiCreditGrantDto dto,
            IAiCreditService credits,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (dto.Tokens <= 0) return new ApiErrorResult(400, "ai_credit_tokens_invalid", "Tokens must be positive.");
            var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var source = dto.Source switch
            {
                "promo" => AiCreditSource.Promo,
                "purchase" => AiCreditSource.Purchase,
                _ => AiCreditSource.AdminAdjustment,
            };
            var entry = await credits.GrantAsync(
                userId, dto.Tokens, dto.CostUsd,
                source, dto.Description, dto.ReferenceId, dto.ExpiresAt, actorId, ct);
            await SaveWithAuditAsync(db, http, "AiCreditGranted", entry.Id,
                $"user={userId} tokens={dto.Tokens}", ct);
            return Results.Ok(entry);
        }).RequireRateLimiting("PerUserWrite");

        // ═══ Analytics — daily trend, anomalies (Slice 7) ══════════════════
        group.MapGet("/usage/trend", async (
            LearnerDbContext db, CancellationToken ct,
            string? fromMonth, string? toMonth) =>
        {
            var now = DateTimeOffset.UtcNow;
            var from = fromMonth ?? now.AddMonths(-2).ToString("yyyy-MM");
            var to = toMonth ?? now.ToString("yyyy-MM");

            var rows = await db.AiUsageRecords.AsNoTracking()
                .Where(r => string.Compare(r.PeriodMonthKey, from) >= 0
                         && string.Compare(r.PeriodMonthKey, to) <= 0)
                .GroupBy(r => r.PeriodDayKey)
                .Select(g => new
                {
                    day = g.Key,
                    calls = g.Count(),
                    promptTokens = g.Sum(x => x.PromptTokens),
                    completionTokens = g.Sum(x => x.CompletionTokens),
                    totalTokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                    costUsd = g.Sum(x => x.CostEstimateUsd),
                    successes = g.Count(x => x.Outcome == AiCallOutcome.Success),
                    failures = g.Count(x => x.Outcome != AiCallOutcome.Success),
                })
                .OrderBy(r => r.day)
                .ToListAsync(ct);

            return Results.Ok(new { fromMonth = from, toMonth = to, rows });
        });

        group.MapGet("/usage/anomalies", async (
            LearnerDbContext db,
            IAiQuotaService quota,
            CancellationToken ct) =>
        {
            var global = await quota.GetGlobalPolicyAsync(ct);
            if (!global.AnomalyDetectionEnabled)
            {
                return Results.Ok(new { enabled = false, rows = Array.Empty<object>() });
            }

            var now = DateTimeOffset.UtcNow;
            var today = now.ToString("yyyy-MM-dd");
            var windowStart = now.AddDays(-8);

            // Per-user daily totals for the last 8 days.
            var byUserDay = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.UserId != null && r.CreatedAt >= windowStart)
                .GroupBy(r => new { r.UserId, r.PeriodDayKey })
                .Select(g => new
                {
                    g.Key.UserId,
                    g.Key.PeriodDayKey,
                    Tokens = g.Sum(x => x.PromptTokens + x.CompletionTokens),
                })
                .ToListAsync(ct);

            var multiplier = (double)global.AnomalyMultiplierX;
            var flagged = byUserDay
                .GroupBy(x => x.UserId!)
                .Select(g =>
                {
                    var todayTokens = g.FirstOrDefault(x => x.PeriodDayKey == today)?.Tokens ?? 0;
                    var past = g.Where(x => x.PeriodDayKey != today).Select(x => (double)x.Tokens).OrderBy(v => v).ToList();
                    double median = past.Count == 0 ? 0 : past[past.Count / 2];
                    return new { UserId = g.Key, TokensToday = todayTokens, Median7d = median };
                })
                .Where(r => r.Median7d > 0 && r.TokensToday >= r.Median7d * multiplier)
                .OrderByDescending(r => r.TokensToday)
                .Take(50)
                .ToList();

            return Results.Ok(new
            {
                enabled = true,
                multiplier = global.AnomalyMultiplierX,
                rows = flagged,
            });
        });

        return app;
    }

    private static async Task SaveWithAuditAsync(
        LearnerDbContext db,
        HttpContext http,
        string action,
        string resourceId,
        string? details,
        CancellationToken ct)
    {
        var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? actorId;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = actorId,
            ActorName = actorName,
            Action = action,
            ResourceType = "AiConfig",
            ResourceId = resourceId,
            Details = details,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Owner hard rule MAX-ALWAYS-ON (2026-10-02): the Claude Max
    /// subscription row can never be switched off or bypassed from admin.</summary>
    private static bool IsMaxSubscriptionRow(AiProvider row)
        => string.Equals(row.Code, OetLearner.Api.Services.Writing.WritingSubscriptionProviders.Claude, StringComparison.OrdinalIgnoreCase);

    private static ApiErrorResult MaxAlwaysOn(int statusCode)
        => new(statusCode, "max_subscription_always_on",
            "The Claude Max subscription route (writing-claude-sub) is always on by owner rule; it cannot be switched off, forced to Codex or bypassed.");

    /// <summary>TypeSafeJev and Judgment only make sense together. A Jev-dialect row saved
    /// as TextChat could be picked as the top default chat row and, having no chat adapter,
    /// block the default provider pick; a Judgment row on a chat dialect is equally
    /// meaningless. Refuse the mismatch at the admin boundary.</summary>
    private static ApiErrorResult? JudgmentPairingError(AiProviderDialect dialect, AiProviderCategory category)
        => (dialect == AiProviderDialect.TypeSafeJev) == (category == AiProviderCategory.Judgment)
            ? null
            : new ApiErrorResult(400, "ai_provider_judgment_pairing",
                "Dialect TypeSafeJev and Category Judgment must be used together.");

    // Chat dialects only. Judgment / TypeSafeJev is deliberately absent: the Jev model pin
    // lives in TypeSafeOptions.Model, so an active Jev row may leave DefaultModel blank.
    private static bool RequiresDefaultModel(bool isActive, AiProviderCategory category, AiProviderDialect dialect)
        => isActive
           && category == AiProviderCategory.TextChat
           && dialect is AiProviderDialect.OpenAiCompatible or AiProviderDialect.Anthropic or AiProviderDialect.Cloudflare or AiProviderDialect.Copilot;

    /// <summary>Trims, lower-cases and de-duplicates a CSV feature list so the
    /// stored value is canonical. Empty / null → empty string.</summary>
    private static string NormaliseCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return string.Empty;
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToLowerInvariant())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return string.Join(',', parts);
    }
}

public sealed record AiQuotaPlanUpsertDto(
    string Code,
    string Name,
    string? Description,
    AiQuotaPeriod Period,
    int MonthlyTokenCap,
    int DailyTokenCap,
    int MaxConcurrentRequests,
    AiQuotaRolloverPolicy RolloverPolicy,
    int RolloverCapPct,
    AiOveragePolicy OveragePolicy,
    decimal? OverageRatePer1kTokens,
    string? AutoUpgradeTargetPlanCode,
    string? DegradeModel,
    string? AllowedFeaturesCsv,
    string? AllowedModelsCsv,
    bool IsActive,
    int DisplayOrder);

public sealed record AiGlobalPolicyUpsertDto(
    bool KillSwitchEnabled,
    AiKillSwitchScope KillSwitchScope,
    string? KillSwitchReason,
    string? DisabledFeaturesCsv,
    decimal MonthlyBudgetUsd,
    int SoftWarnPct,
    int HardKillPct,
    bool AllowByokOnScoringFeatures,
    bool AllowByokOnNonScoringFeatures,
    string DefaultPlatformProviderId,
    int ByokErrorCooldownHours,
    int ByokTransientRetryCount,
    bool AnomalyDetectionEnabled,
    decimal AnomalyMultiplierX,
    bool? EnforceSpendCaps = null);

public sealed record AiKillSwitchDto(bool Enabled, AiKillSwitchScope Scope, string? Reason);

public sealed record AiUserOverrideUpsertDto(
    int? MonthlyTokenCapOverride,
    int? DailyTokenCapOverride,
    string? ForcePlanCode,
    bool AiDisabled,
    string? Reason,
    DateTimeOffset? ExpiresAt);

public sealed record AiProviderUpsertDto(
    string Code,
    string Name,
    AiProviderDialect Dialect,
    AiProviderCategory Category,
    string BaseUrl,
    string? ApiKey,
    string? DefaultModel,
    string? ReasoningEffort,
    string? AllowedModelsCsv,
    decimal PricePer1kPromptTokens,
    decimal PricePer1kCompletionTokens,
    int RetryCount,
    int CircuitBreakerThreshold,
    int CircuitBreakerWindowSeconds,
    int FailoverPriority,
    bool IsActive);

public sealed record AiProviderAccountUpsertDto(
    string Label,
    string? ApiKey,
    int? MonthlyRequestCap,
    int Priority,
    bool IsActive);

/// <summary>Request to test the full pipeline for a single facade model.</summary>
public sealed record AiProviderModelTestRequest(string Model);

public sealed record AiCreditGrantDto(
    int Tokens,
    decimal CostUsd,
    string Source, // "promo" | "purchase" | "admin"
    string? Description,
    string? ReferenceId,
    DateTimeOffset? ExpiresAt);

public sealed record AiFeatureRouteUpsertDto(
    string FeatureCode,
    string ProviderCode,
    string? Model,
    bool IsActive,
    string? BenchmarkRunId = null);

/// <summary>Turn a provider row's participation in implicit ("first active credentialed row")
/// selection on or off. Stored per row so a vendor's reachability is an owner decision from the
/// admin screen rather than a hardcoded code list needing a deploy.</summary>
public sealed record UpdateAiProviderAutoSelectionDto(bool Enabled);

/// <summary>Which models to probe. Omit <see cref="Models"/> to probe the row's default model plus
/// every model in its allow-list. Bound from the BODY explicitly — a bare <c>string[]</c> parameter
/// would bind from the query string and silently ignore the request payload.</summary>
public sealed record AiProviderCapabilityProbeRequest(string[]? Models = null);

/// <summary>Optional inputs of the prompt-cache probe. <see cref="Model"/> blank = the row's default model;
/// <see cref="Protocol"/> is <c>chat</c>, <c>messages</c>, <c>responses</c> or <c>gemini</c> (blank = by the row's
/// dialect); <see cref="PromptTokens"/> and <see cref="PauseSeconds"/> blank = the safe defaults, and are clamped.</summary>
public sealed record AiProviderPromptCacheProbeRequest(
    string? Model = null, string? Protocol = null, int? PromptTokens = null, int? PauseSeconds = null);

/// <summary>Partial update for the Writing AI subscription provider control.
/// Null fields are left unchanged; <see cref="ClearQuotaMarker"/> resets the
/// Claude quota-exhaustion marker (e.g. after the allowance resets early).</summary>
public sealed record WritingAiProviderUpdateRequest(
    string? Mode,
    double? WarnPct,
    double? FailoverPct,
    bool? ClearQuotaMarker = null);
