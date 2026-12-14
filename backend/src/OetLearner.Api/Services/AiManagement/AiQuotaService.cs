using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.AiManagement;

// ═════════════════════════════════════════════════════════════════════════════
// AI Quota Service — enforces docs/AI-USAGE-POLICY.md §3, §4, §7
//
// The gateway calls TryReserveAsync() BEFORE handing the request to the
// provider and CommitAsync() after a successful response. Failures roll the
// reservation back by recording a zero-token commit.
//
// This service is the ONLY place that reads AiQuotaPlan / AiUserQuotaOverride
// / AiGlobalPolicy. Feature code never touches those tables directly.
// ═════════════════════════════════════════════════════════════════════════════

public interface IAiQuotaService
{
    /// <summary>
    /// Evaluate whether the user may make this call. Returns a
    /// <see cref="AiQuotaDecision"/> that the gateway uses to either proceed
    /// or refuse with a specific error code.
    /// </summary>
    Task<AiQuotaDecision> TryReserveAsync(
        string? userId,
        string featureCode,
        AiKeySource prospectiveKeySource,
        CancellationToken ct);

    /// <summary>
    /// Free Mocks: as <see cref="TryReserveAsync(string?, string, AiKeySource, CancellationToken)"/>
    /// but with <paramref name="freeSampleGrant"/> set by server code that verified the
    /// learner's free-sample claim. Only the grading features of the sample
    /// (writing.grade / speaking.grade) skip the plan feature list and token caps;
    /// the kill list, kill switch, global budget and per-user disable still apply.
    /// Default = the metered path, so quota fakes that predate free samples are unaffected.
    /// </summary>
    Task<AiQuotaDecision> TryReserveAsync(
        string? userId,
        string featureCode,
        AiKeySource prospectiveKeySource,
        bool freeSampleGrant,
        CancellationToken ct)
        => TryReserveAsync(userId, featureCode, prospectiveKeySource, ct);

    /// <summary>
    /// After a successful provider call, commit the actual tokens used. Safe
    /// to call with 0 tokens (no-op) on failure paths.
    /// </summary>
    Task CommitAsync(
        string? userId,
        string featureCode,
        int promptTokens,
        int completionTokens,
        decimal costEstimateUsd,
        CancellationToken ct);

    /// <summary>Read the resolved policy for the user, for display on
    /// dashboards. Cached per request.</summary>
    Task<AiUserPolicySnapshot> GetUserPolicyAsync(string userId, CancellationToken ct);

    /// <summary>Read-through accessor for the singleton global policy row.</summary>
    Task<AiGlobalPolicy> GetGlobalPolicyAsync(CancellationToken ct);
}

/// <summary>
/// Outcome of a quota check. Composite so the gateway can record a precise
/// <c>errorCode</c> and <c>policyTrace</c> on refusal.
/// </summary>
public sealed record AiQuotaDecision(
    bool Allowed,
    string? ErrorCode,
    string? ErrorMessage,
    string PolicyTrace,
    AiGlobalPolicy GlobalPolicy,
    AiQuotaPlan? Plan,
    AiUserQuotaOverride? Override,
    int TokensUsedThisPeriod,
    int TokensCapThisPeriod);

/// <summary>
/// Snapshot for `/v1/me/ai/usage`. Learner-facing numbers derived through
/// the quota service so the same logic powers UI and enforcement.
/// </summary>
public sealed record AiUserPolicySnapshot(
    string PlanCode,
    string PlanName,
    int MonthlyTokenCap,
    int DailyTokenCap,
    int TokensUsedThisMonth,
    int TokensUsedToday,
    int RequestsThisMonth,
    decimal CostEstimateUsdThisMonth,
    AiOveragePolicy OveragePolicy,
    bool AiDisabled,
    bool KillSwitchActive,
    AiKillSwitchScope KillSwitchScope);

public sealed class AiQuotaService(
    LearnerDbContext db,
    IMemoryCache cache,
    ILogger<AiQuotaService> logger,
    IEffectiveEntitlementResolver entitlementResolver)
    : IAiQuotaService
{
    private const string DefaultPlanCode = "free";
    private const string PaidFallbackPlanCode = "starter";
    private static readonly TimeSpan GlobalPolicyCacheTtl = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Conservative launch posture (owner directive, 2026-08-28 AI/Cloud API plan,
    /// point 5): "Start with only $10 prepaid API balance... increase it later
    /// after we confirm the real legitimate daily usage." Used both by
    /// <c>SeedData.SeedAiGlobalPolicy</c> and by <see cref="GetGlobalPolicyAsync"/>'s
    /// bootstrap path below, so a fresh database never carries a zero ceiling —
    /// the hard-kill branch in <see cref="TryReserveAsync"/> is a no-op whenever
    /// <c>MonthlyBudgetUsd &lt;= 0</c>. Since the owner directive of 2026-10-02
    /// the ceiling refuses calls only once an admin turns
    /// <see cref="AiGlobalPolicy.EnforceSpendCaps"/> on (new rows default off).
    /// An admin raises this on <c>/admin/ai-usage → Budget</c>.
    /// </summary>
    public const decimal ConservativeDefaultMonthlyBudgetUsd = 10m;

    public Task<AiQuotaDecision> TryReserveAsync(
        string? userId,
        string featureCode,
        AiKeySource prospectiveKeySource,
        CancellationToken ct)
        => TryReserveAsync(userId, featureCode, prospectiveKeySource, freeSampleGrant: false, ct);

    public async Task<AiQuotaDecision> TryReserveAsync(
        string? userId,
        string featureCode,
        AiKeySource prospectiveKeySource,
        bool freeSampleGrant,
        CancellationToken ct)
    {
        var global = await GetGlobalPolicyAsync(ct);

        // Owner directive 2026-09-10: the admin AI Assistant carries no
        // usage or spend restriction of any kind -- exempt from the
        // per-feature kill list, the global kill switch, the platform
        // budget hard-kill, and every plan/token quota below. This is the
        // ONLY feature code exempted; do not widen this set. (Mirrored by
        // the budget-reservation bypass in DirectAiCallRecorder.BeginOperationAsync.)
        if (string.Equals(featureCode, AiFeatureCodes.AiAssistantAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return new AiQuotaDecision(
                Allowed: true,
                ErrorCode: null, ErrorMessage: null,
                PolicyTrace: "ai_assistant.admin.unrestricted",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: int.MaxValue);
        }

        // ── Per-feature kill list ───────────────────────────────────────────
        // Admins can disable specific feature codes without tripping the full
        // kill-switch. Evaluated FIRST so a disabled feature refuses before we
        // ever touch quota, plans or BYOK paths. Applies uniformly to BYOK
        // and platform keys because some features (e.g. scoring-critical) must
        // be turned off wholesale when a rulebook regression is detected.
        if (!string.IsNullOrWhiteSpace(global.DisabledFeaturesCsv)
            && IsFeatureCodeInCsv(global.DisabledFeaturesCsv, featureCode))
        {
            return new AiQuotaDecision(
                Allowed: false,
                ErrorCode: "feature_disabled",
                ErrorMessage: "This feature is temporarily disabled by an administrator.",
                PolicyTrace: $"feature_disabled.{featureCode}",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
        }

        // ── Global kill-switch ───────────────────────────────────────────────
        if (global.KillSwitchEnabled)
        {
            var scopeBlocksThisCall =
                global.KillSwitchScope == AiKillSwitchScope.AllCalls
                || (global.KillSwitchScope == AiKillSwitchScope.PlatformKeysOnly
                    && prospectiveKeySource != AiKeySource.Byok);

            if (scopeBlocksThisCall)
            {
                return new AiQuotaDecision(
                    Allowed: false,
                    ErrorCode: "kill_switch",
                    ErrorMessage: global.KillSwitchReason ?? "This feature is temporarily disabled by an administrator.",
                    PolicyTrace: $"kill_switch.{global.KillSwitchScope}",
                    GlobalPolicy: global, Plan: null, Override: null,
                    TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
            }
        }

        // ── Global budget (platform keys + anonymous/system). BYOK is
        // dollar-exempt and is checked after this block so a learner using
        // their own key is never blocked by our card. Anonymous used to
        // short-circuit BEFORE this check despite the comment claiming
        // otherwise — that leak is closed here.
        // Owner directive 2026-10-02: applies only while the admin switch
        // EnforceSpendCaps is on (default off). Spend is booked either way.
        if (global.EnforceSpendCaps
            && prospectiveKeySource != AiKeySource.Byok
            && global.MonthlyBudgetUsd > 0
            && global.HardKillPct > 0
            && global.CurrentSpendUsd >= global.MonthlyBudgetUsd * (global.HardKillPct / 100m))
        {
            return new AiQuotaDecision(
                Allowed: false,
                ErrorCode: "global_budget_exhausted",
                ErrorMessage: "This feature is temporarily unavailable. Please try again later.",
                PolicyTrace: "global_budget.hard_kill",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
        }

        // ── BYOK bypasses quota — user pays with their own key ───────────────
        if (prospectiveKeySource == AiKeySource.Byok)
        {
            return new AiQuotaDecision(
                Allowed: true,
                ErrorCode: null, ErrorMessage: null,
                PolicyTrace: "byok.unmetered",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: int.MaxValue);
        }

        // Anonymous / system calls (no user) bypass per-user quota. Kill
        // switch (above) and global budget (above) still apply.
        if (string.IsNullOrWhiteSpace(userId))
        {
            return new AiQuotaDecision(
                Allowed: true,
                ErrorCode: null, ErrorMessage: null,
                PolicyTrace: "anonymous.unmetered",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: int.MaxValue);
        }

        // ── Admin-side features bypass the per-user plan ────────────────────
        // Owner directive 2026-09-23: AdminBatch-class features (admin content
        // authoring/drafts, the admin and expert assistants, class-recording
        // pipeline, tutor tooling) carry no usage restriction of any kind —
        // no plan resolution, no feature allow-list, no monthly or daily
        // token cap. The per-feature kill list, the global kill switch and
        // the global budget hard-kill above still govern these calls, and
        // every call is still fully recorded.
        if (AiBudgetClasses.ClassForFeature(featureCode) == AiOperationClass.AdminBatch)
        {
            return new AiQuotaDecision(
                Allowed: true,
                ErrorCode: null, ErrorMessage: null,
                PolicyTrace: "admin_batch.unrestricted",
                GlobalPolicy: global, Plan: null, Override: null,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: int.MaxValue);
        }

        // ── Per-user override: admin-disabled ────────────────────────────────
        var userOverride = await db.AiUserQuotaOverrides.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId, ct);

        if (userOverride is { AiDisabled: true })
        {
            return new AiQuotaDecision(
                Allowed: false,
                ErrorCode: "user_disabled",
                ErrorMessage: userOverride.Reason ?? "Access to this feature has been disabled for this account.",
                PolicyTrace: "override.user_disabled",
                GlobalPolicy: global, Plan: null, Override: userOverride,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
        }

        // ── Free Mocks: the learner's one free AI-graded sample ──────────────
        // Placed AFTER the admin emergency controls above (per-feature kill
        // list, kill switch, global budget, per-user disable) so they still
        // win. The grant is server-derived (verified FreeSampleClaim) and only
        // covers the sample's grading features — never conversation etc. The secondary
        // Writing reviewer rides the same grant (it reviews a grade the learner already
        // paid for), so a plan without that feature code can never hold a letter.
        if (freeSampleGrant
            && (string.Equals(featureCode, AiFeatureCodes.WritingGrade, StringComparison.OrdinalIgnoreCase)
                || string.Equals(featureCode, AiFeatureCodes.WritingGradeReview, StringComparison.OrdinalIgnoreCase)
                || string.Equals(featureCode, AiFeatureCodes.SpeakingGrade, StringComparison.OrdinalIgnoreCase)
                || string.Equals(featureCode, AiFeatureCodes.SpeakingGradeReview, StringComparison.OrdinalIgnoreCase)
                // The acoustic half of the same grade: the audio stage carries the grade's grant, so a funded session must not be
                // refused here and silently fall back to a transcript-only Intelligibility (feature_not_in_plan on a free plan).
                || string.Equals(featureCode, AiFeatureCodes.SpeakingAudioAssess, StringComparison.OrdinalIgnoreCase)
                // The Writing canon check is part of the same paid grade: refused here, its AI-checked rules are silently lost.
                || string.Equals(featureCode, AiFeatureCodes.WritingCanonDetectV1, StringComparison.OrdinalIgnoreCase)))
        {
            return new AiQuotaDecision(
                Allowed: true,
                ErrorCode: null, ErrorMessage: null,
                PolicyTrace: "free_sample.unmetered",
                GlobalPolicy: global, Plan: null, Override: userOverride,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: int.MaxValue);
        }

        // ── Resolve plan ─────────────────────────────────────────────────────
        var plan = await ResolvePlanAsync(userId, userOverride, ct);
        if (plan is null)
        {
            // No plan configured means quota cannot be enforced. Fail closed.
            return new AiQuotaDecision(
                Allowed: false,
                ErrorCode: "no_plan",
                ErrorMessage: "No AI quota plan is configured for this account.",
                PolicyTrace: "plan.missing",
                GlobalPolicy: global, Plan: null, Override: userOverride,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
        }

        // ── Feature allow-list ───────────────────────────────────────────────
        if (!FeatureAllowedByPlan(plan, featureCode))
        {
            return new AiQuotaDecision(
                Allowed: false,
                ErrorCode: "feature_not_in_plan",
                ErrorMessage: "Your plan does not include this feature.",
                PolicyTrace: $"plan.feature_gate.{featureCode}",
                GlobalPolicy: global, Plan: plan, Override: userOverride,
                TokensUsedThisPeriod: 0, TokensCapThisPeriod: 0);
        }

        // ── Period counter check ─────────────────────────────────────────────
        var now = DateTimeOffset.UtcNow;
        var monthKey = $"month:{now:yyyy-MM}";

        var monthCounter = await db.AiQuotaCounters.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && x.PeriodKey == monthKey, ct);

        // Owner directive (12 Oct 2026): there are NO monthly, weekly or daily AI token quotas. The
        // caps on quota plans and per-user overrides are removed from the data and are not read here,
        // so nothing can refuse a call for "tokens used". Usage is still counted (CommitAsync) for
        // reporting, and the controls that are not quotas remain: the per-feature kill list, the
        // global kill switch, the per-user AI disable, the plan feature allow-list, learner credits
        // and attempts, and the admin-owned dollar-spend switch.
        var monthlyUsed = monthCounter?.TokensUsed ?? 0;

        return new AiQuotaDecision(
            Allowed: true,
            ErrorCode: null, ErrorMessage: null,
            PolicyTrace: $"plan.{plan.Code}.ok",
            GlobalPolicy: global, Plan: plan, Override: userOverride,
            TokensUsedThisPeriod: monthlyUsed,
            TokensCapThisPeriod: int.MaxValue);
    }

    public async Task CommitAsync(
        string? userId,
        string featureCode,
        int promptTokens,
        int completionTokens,
        decimal costEstimateUsd,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        var total = promptTokens + completionTokens;
        if (total <= 0 && costEstimateUsd <= 0) return;
        var now = DateTimeOffset.UtcNow;

        // Upsert month + day counters. Retries on concurrency exceptions with
        // a small bounded loop — expected contention is one call per user per
        // ~second, so this keeps simple semantics without a dedicated queue.
        foreach (var periodKey in new[] { $"month:{now:yyyy-MM}", $"day:{now:yyyy-MM-dd}" })
        {
            const int maxAttempts = 4;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    var existing = await db.AiQuotaCounters
                        .FirstOrDefaultAsync(x => x.UserId == userId && x.PeriodKey == periodKey, ct);
                    if (existing is null)
                    {
                        db.AiQuotaCounters.Add(new AiQuotaCounter
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            UserId = userId,
                            PeriodKey = periodKey,
                            TokensUsed = total,
                            RequestsCount = 1,
                            CostAccumulatedUsd = costEstimateUsd,
                            LastUpdatedAt = now,
                            RowVersion = 1,
                        });
                    }
                    else
                    {
                        existing.TokensUsed += total;
                        existing.RequestsCount += 1;
                        existing.CostAccumulatedUsd += costEstimateUsd;
                        existing.LastUpdatedAt = now;
                        existing.RowVersion += 1;
                    }
                    await db.SaveChangesAsync(ct);
                    break;
                }
                catch (DbUpdateConcurrencyException) when (attempt < maxAttempts)
                {
                    // Another concurrent call beat us — detach and retry.
                    foreach (var entry in db.ChangeTracker.Entries<AiQuotaCounter>().ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                    await Task.Delay(20 * attempt, ct);
                }
                catch (DbUpdateException) when (attempt < maxAttempts)
                {
                    // Unique-index collision from a concurrent insert — retry.
                    foreach (var entry in db.ChangeTracker.Entries<AiQuotaCounter>().ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                    await Task.Delay(20 * attempt, ct);
                }
            }
        }

        // Global spend accumulation is best-effort and lock-free. Slight
        // under-count under contention is acceptable; the hard-kill
        // threshold is policy-driven, not cent-precise.
        try
        {
            var globalTracked = await db.AiGlobalPolicies.FirstOrDefaultAsync(ct);
            if (globalTracked is not null && costEstimateUsd > 0)
            {
                globalTracked.CurrentSpendUsd += costEstimateUsd;
                globalTracked.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                cache.Remove(GlobalPolicyCacheKey);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Global spend update failed; counter still accurate.");
        }
    }

    public async Task<AiUserPolicySnapshot> GetUserPolicyAsync(string userId, CancellationToken ct)
    {
        var global = await GetGlobalPolicyAsync(ct);
        var userOverride = await db.AiUserQuotaOverrides.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var plan = await ResolvePlanAsync(userId, userOverride, ct)
            ?? new AiQuotaPlan { Code = DefaultPlanCode, Name = "Default", MonthlyTokenCap = 0 };

        var now = DateTimeOffset.UtcNow;
        var monthKey = $"month:{now:yyyy-MM}";
        var dayKey = $"day:{now:yyyy-MM-dd}";
        var month = await db.AiQuotaCounters.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && x.PeriodKey == monthKey, ct);
        var day = await db.AiQuotaCounters.AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && x.PeriodKey == dayKey, ct);

        return new AiUserPolicySnapshot(
            PlanCode: plan.Code,
            PlanName: plan.Name,
            // 0 = no cap. Token quotas were removed (12 Oct 2026); a stored value is never reported
            // as a limit, so no screen can present a cap that nothing enforces.
            MonthlyTokenCap: 0,
            DailyTokenCap: 0,
            TokensUsedThisMonth: month?.TokensUsed ?? 0,
            TokensUsedToday: day?.TokensUsed ?? 0,
            RequestsThisMonth: month?.RequestsCount ?? 0,
            CostEstimateUsdThisMonth: month?.CostAccumulatedUsd ?? 0m,
            OveragePolicy: plan.OveragePolicy,
            AiDisabled: userOverride?.AiDisabled ?? false,
            KillSwitchActive: global.KillSwitchEnabled,
            KillSwitchScope: global.KillSwitchScope);
    }

    /// <summary>Admin writes to the singleton remove this key so a kill-switch or
    /// spend-cap change applies at once instead of after the 15 s TTL.</summary>
    internal const string GlobalPolicyCacheKey = "ai:global-policy";

    public async Task<AiGlobalPolicy> GetGlobalPolicyAsync(CancellationToken ct)
    {
        if (cache.TryGetValue(GlobalPolicyCacheKey, out AiGlobalPolicy? cached) && cached is not null)
        {
            return cached;
        }

        var row = await db.AiGlobalPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == "global", ct);
        if (row is null)
        {
            // Bootstrap a fresh default row. Kill switch stays off (BYOK/manual
            // admin control remains the primary lever) and EnforceSpendCaps
            // stays at its default (off, owner directive 2026-10-02), so this
            // row never re-enables a spend denial; the $10 budget only takes
            // effect once an admin turns enforcement on.
            // See ConservativeDefaultMonthlyBudgetUsd.
            row = new AiGlobalPolicy
            {
                Id = "global",
                MonthlyBudgetUsd = ConservativeDefaultMonthlyBudgetUsd,
                HardKillPct = 100,
                SoftWarnPct = 80,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.AiGlobalPolicies.Add(row);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Another startup raced us. Re-fetch.
                row = await db.AiGlobalPolicies.AsNoTracking().FirstAsync(x => x.Id == "global", ct);
            }
        }

        cache.Set(GlobalPolicyCacheKey, row, GlobalPolicyCacheTtl);
        return row;
    }

    private async Task<AiQuotaPlan?> ResolvePlanAsync(
        string userId,
        AiUserQuotaOverride? userOverride,
        CancellationToken ct)
    {
        // Precedence: admin force → active subscription → default
        if (!string.IsNullOrWhiteSpace(userOverride?.ForcePlanCode))
        {
            var forcePlanCode = userOverride.ForcePlanCode.Trim().ToLowerInvariant();
            return await db.AiQuotaPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code.ToLower() == forcePlanCode && p.IsActive, ct);
        }

        // Derive from the user's effective Active/Trial subscription if present.
        var entitlement = await entitlementResolver.ResolveAsync(userId, ct);
        if (entitlement.HasEligibleSubscription
            && string.Equals(entitlement.AiQuotaPlanCodeSource, "explicit-invalid", StringComparison.OrdinalIgnoreCase))
        {
            return await ResolveDefaultPlanAsync(ct);
        }

        if (entitlement.HasEligibleSubscription
            && string.Equals(entitlement.AiQuotaPlanCodeSource, "explicit", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(entitlement.AiQuotaPlanCode))
        {
            var mappedPlanCode = entitlement.AiQuotaPlanCode.Trim().ToLowerInvariant();
            var mappedMatch = await db.AiQuotaPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code.ToLower() == mappedPlanCode && p.IsActive, ct);
            if (mappedMatch is not null) return mappedMatch;

            return await ResolveDefaultPlanAsync(ct);
        }

        if (entitlement.HasEligibleSubscription && !string.IsNullOrWhiteSpace(entitlement.PlanCode))
        {
            var match = await db.AiQuotaPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code.ToLower() == entitlement.PlanCode && p.IsActive, ct);
            if (match is not null) return match;
        }

        if (entitlement.HasEligibleSubscription
            && string.Equals(entitlement.AiQuotaPlanCodeSource, "fallback", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(entitlement.AiQuotaPlanCode))
        {
            var mappedPlanCode = entitlement.AiQuotaPlanCode.Trim().ToLowerInvariant();
            var mappedMatch = await db.AiQuotaPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code.ToLower() == mappedPlanCode && p.IsActive, ct);
            if (mappedMatch is not null) return mappedMatch;
        }

        // A learner who holds an eligible package but whose billing plan has no quota-plan mapping
        // (the billing diagnostics listed all 25 paid catalog plans as unmapped) used to fall through
        // to the restrictive free tier and its short feature allow-list, so a paying learner was
        // refused AI features their package includes. Such a learner now resolves to the unrestricted
        // paid tier; only a learner with no eligible package keeps the free tier.
        if (entitlement.HasEligibleSubscription)
        {
            var paid = await db.AiQuotaPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == PaidFallbackPlanCode && p.IsActive, ct);
            if (paid is not null) return paid;
        }

        return await ResolveDefaultPlanAsync(ct);
    }

    private Task<AiQuotaPlan?> ResolveDefaultPlanAsync(CancellationToken ct)
        => db.AiQuotaPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == DefaultPlanCode && p.IsActive, ct);

    private static bool FeatureAllowedByPlan(AiQuotaPlan plan, string featureCode)
    {
        if (string.IsNullOrWhiteSpace(plan.AllowedFeaturesCsv)) return true;
        var allowed = plan.AllowedFeaturesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return allowed.Any(a => string.Equals(a, featureCode, StringComparison.OrdinalIgnoreCase));
    }

    // internal: DirectAiCallRecorder applies the same kill list to Jev features.
    internal static bool IsFeatureCodeInCsv(string csv, string featureCode)
    {
        if (string.IsNullOrWhiteSpace(csv)) return false;
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Any(p => string.Equals(p, featureCode, StringComparison.OrdinalIgnoreCase));
    }

    private static AiQuotaDecision ApplyOveragePolicy(
        AiQuotaPlan plan,
        AiGlobalPolicy global,
        AiUserQuotaOverride? userOverride,
        string scope,
        int used,
        int cap)
    {
        switch (plan.OveragePolicy)
        {
            case AiOveragePolicy.Deny:
                return new AiQuotaDecision(
                    Allowed: false,
                    ErrorCode: "quota_exhausted",
                    ErrorMessage: $"{(scope == "daily" ? "Daily" : "Monthly")} AI credits exhausted on plan {plan.Code}.",
                    PolicyTrace: $"plan.{plan.Code}.{scope}.deny",
                    GlobalPolicy: global, Plan: plan, Override: userOverride,
                    TokensUsedThisPeriod: used, TokensCapThisPeriod: cap);

            case AiOveragePolicy.AllowWithCharge:
                // Pre-consent wiring lands in Slice 6. Until then this
                // degrades to deny with a distinct error code so the UI can
                // surface the upsell path separately from hard denial.
                return new AiQuotaDecision(
                    Allowed: false,
                    ErrorCode: "overage_consent_required",
                    ErrorMessage: "Quota exceeded. Upgrade or top up to continue.",
                    PolicyTrace: $"plan.{plan.Code}.{scope}.allow_with_charge.not_yet_consented",
                    GlobalPolicy: global, Plan: plan, Override: userOverride,
                    TokensUsedThisPeriod: used, TokensCapThisPeriod: cap);

            case AiOveragePolicy.AutoUpgrade:
                // Auto-upgrade workflow requires billing webhook hand-off
                // (Slice 6). Until then, same safe fallback.
                return new AiQuotaDecision(
                    Allowed: false,
                    ErrorCode: "auto_upgrade_pending",
                    ErrorMessage: "Quota exceeded. Auto-upgrade is pending — try again shortly.",
                    PolicyTrace: $"plan.{plan.Code}.{scope}.auto_upgrade.pending",
                    GlobalPolicy: global, Plan: plan, Override: userOverride,
                    TokensUsedThisPeriod: used, TokensCapThisPeriod: cap);

            case AiOveragePolicy.DegradeToSmallerModel:
                // Degrade path is a gateway-level decision carried in the
                // policy trace; the caller switches model when it sees this.
                return new AiQuotaDecision(
                    Allowed: true,
                    ErrorCode: null, ErrorMessage: null,
                    PolicyTrace: $"plan.{plan.Code}.{scope}.degrade.{plan.DegradeModel ?? "(unset)"}",
                    GlobalPolicy: global, Plan: plan, Override: userOverride,
                    TokensUsedThisPeriod: used, TokensCapThisPeriod: cap);

            default:
                return new AiQuotaDecision(
                    Allowed: false,
                    ErrorCode: "quota_exhausted",
                    ErrorMessage: "Quota exceeded.",
                    PolicyTrace: $"plan.{plan.Code}.{scope}.unknown_overage",
                    GlobalPolicy: global, Plan: plan, Override: userOverride,
                    TokensUsedThisPeriod: used, TokensCapThisPeriod: cap);
        }
    }
}

/// <summary>
/// Raised by the gateway when quota enforcement denies a call. Feature code
/// should map this to a user-friendly response (402 Payment Required / 429
/// Too Many Requests depending on the error code).
/// </summary>
public sealed class AiQuotaDeniedException(string errorCode, string message) : InvalidOperationException(message)
{
    public string ErrorCode { get; } = errorCode;
}
