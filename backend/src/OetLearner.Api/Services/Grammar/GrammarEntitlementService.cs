using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Grammar;

/// <summary>
/// Grammar entitlement gating. Business rules (v1):
///
///   - Unauthenticated / anonymous: blocked entirely at the middleware layer.
///   - Authenticated with no active subscription: 3 lesson completions per
///     rolling 7-day window.
///   - Authenticated with <see cref="SubscriptionStatus.Active"/> or
///     <see cref="SubscriptionStatus.Trial"/>: unlimited.
///   - Sponsor-seat learners inherit their sponsor's plan.
///
/// The entitlement is evaluated on:
///   1. Learner page render (GET /v1/grammar/entitlement) to show a paywall.
///   2. Server-side submit (already server-authoritative) — the submit
///      endpoint should call <see cref="CheckAsync"/> and refuse (403) when
///      the quota is exhausted.
/// </summary>
public interface IGrammarEntitlementService
{
    Task<GrammarEntitlement> CheckAsync(string? userId, CancellationToken ct);
}

public sealed record GrammarEntitlement(
    bool Allowed,
    string Tier,
    int Remaining,
    int LimitPerWindow,
    int WindowDays,
    DateTimeOffset? ResetAt,
    string Reason);

public sealed class GrammarEntitlementService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlementResolver) : IGrammarEntitlementService
{
    // Admin tunables billing.free_grammar_lessons_per_window (3) and billing.free_grammar_window_days (7).
    public static int FreeTierWeeklyLimit => OetLearner.Api.Services.TunableConfig.Tunables.BillingFreeGrammarLessonsPerWindow.Value;
    public static int WindowDays => OetLearner.Api.Services.TunableConfig.Tunables.BillingFreeGrammarWindowDays.Value;

    public async Task<GrammarEntitlement> CheckAsync(string? userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return new GrammarEntitlement(
                Allowed: false,
                Tier: "anonymous",
                Remaining: 0,
                LimitPerWindow: 0,
                WindowDays: WindowDays,
                ResetAt: null,
                Reason: "Sign in to practise grammar.");
        }

        var now = DateTimeOffset.UtcNow;

        var entitlement = await entitlementResolver.ResolveAsync(userId, ct);
        if (entitlement.HasEligibleSubscription)
        {
            return new GrammarEntitlement(
                Allowed: true,
                Tier: entitlement.IsTrial ? "trial" : "paid",
                Remaining: int.MaxValue,
                LimitPerWindow: int.MaxValue,
                WindowDays: WindowDays,
                ResetAt: null,
                Reason: "Active subscription — unlimited grammar lessons.");
        }

        var windowStart = now - TimeSpan.FromDays(WindowDays);
        var completionsInWindow = await db.Set<LearnerGrammarProgress>()
            .Where(p => p.UserId == userId
                && p.Status == "completed"
                && p.CompletedAt != null
                && p.CompletedAt >= windowStart)
            .CountAsync(ct);

        var remaining = Math.Max(0, FreeTierWeeklyLimit - completionsInWindow);
        var earliestCompletion = await db.Set<LearnerGrammarProgress>()
            .Where(p => p.UserId == userId
                && p.Status == "completed"
                && p.CompletedAt != null
                && p.CompletedAt >= windowStart)
            .OrderBy(p => p.CompletedAt)
            .Select(p => p.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var resetAt = earliestCompletion.HasValue
            ? earliestCompletion.Value + TimeSpan.FromDays(WindowDays)
            : (DateTimeOffset?)null;

        if (remaining <= 0)
        {
            return new GrammarEntitlement(
                Allowed: false,
                Tier: "free",
                Remaining: 0,
                LimitPerWindow: FreeTierWeeklyLimit,
                WindowDays: WindowDays,
                ResetAt: resetAt,
                Reason: $"Free tier allows {FreeTierWeeklyLimit} grammar lessons every {WindowDays} days. Upgrade for unlimited practice.");
        }

        return new GrammarEntitlement(
            Allowed: true,
            Tier: "free",
            Remaining: remaining,
            LimitPerWindow: FreeTierWeeklyLimit,
            WindowDays: WindowDays,
            ResetAt: resetAt,
            Reason: $"{remaining} of {FreeTierWeeklyLimit} free grammar lessons remaining this week.");
    }
}
