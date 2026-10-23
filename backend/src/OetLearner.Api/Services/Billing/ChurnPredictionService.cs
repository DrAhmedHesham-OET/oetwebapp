using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Heuristic-AI churn-risk scorer. Combines billing + engagement + AI-usage
/// signals into a 0.0–1.0 risk score per user. Re-runs daily via
/// <see cref="ChurnPredictionWorker"/>.
///
/// Feature weights are configured at the top of the class and tuned offline
/// using historical cancellations. The function is intentionally interpretable
/// (no opaque model artifact) so admins can answer "why is this user flagged?"
/// from the FactorsJson breakdown.
/// </summary>
public interface IChurnPredictionService
{
    Task<ChurnRiskSnapshot> ScoreUserAsync(string userId, CancellationToken ct);
    Task<int> RollupAllUsersAsync(CancellationToken ct);
}

public sealed class ChurnPredictionService : IChurnPredictionService
{
    private readonly LearnerDbContext _db;
    private readonly ILogger<ChurnPredictionService> _logger;

    // ── Feature weights (sum need not = 1; final score is sigmoid-normalised) ──
    // Every weight, cap, window and band is an admin tunable (Admin > Settings > All backend tunables, area Billing).
    private static decimal WeightInactivityDays => (decimal)Tunables.BillingChurnWeightInactivity.Value;    // per day since last login
    private static decimal WeightFailedPayments => (decimal)Tunables.BillingChurnWeightFailedPayment.Value; // per failed payment in the window
    private static decimal WeightDunningActive => (decimal)Tunables.BillingChurnWeightDunning.Value;        // active dunning campaign
    private static decimal WeightCancelIntent => (decimal)Tunables.BillingChurnWeightCancelIntent.Value;    // any prior cancellation intent
    private static decimal WeightTrialEndingSoon => (decimal)Tunables.BillingChurnWeightTrialEnding.Value;  // trial ends soon
    private static decimal WeightShortTenure => (decimal)Tunables.BillingChurnWeightShortTenure.Value;      // short tenure
    private static decimal WeightAiUsageDeclining => (decimal)Tunables.BillingChurnWeightAiDecline.Value;   // AI calls last week / prior week below the ratio
    private static decimal WeightRefundRequested => (decimal)Tunables.BillingChurnWeightRefund.Value;       // any refund in the window

    public ChurnPredictionService(LearnerDbContext db, ILogger<ChurnPredictionService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<ChurnRiskSnapshot> ScoreUserAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var snapshotDate = DateOnly.FromDateTime(now.UtcDateTime);

        var account = await _db.AccountsForUser(userId).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"User not found: {userId}");

        var subscription = await _db.Subscriptions.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var dunning = await _db.DunningCampaigns
            .Where(d => d.UserId == userId && d.Status == "active")
            .CountAsync(ct);
        var intents = await _db.CancellationIntents
            .Where(i => i.UserId == userId)
            .CountAsync(ct);

        var thirtyDaysAgo = now.AddDays(-Tunables.BillingChurnFailedPaymentWindowDays.Value);
        var sixtyDaysAgo = now.AddDays(-Tunables.BillingChurnRefundWindowDays.Value);
        var sevenDaysAgo = now.AddDays(-OetLearner.Api.Services.TunableConfig.Tunables.BillingLeftChurnAiDeclineRecentDays.Value);
        var fourteenDaysAgo = now.AddDays(-2 * OetLearner.Api.Services.TunableConfig.Tunables.BillingLeftChurnAiDeclineRecentDays.Value);

        var failedPayments = await _db.PaymentTransactions
            .Where(p => p.LearnerUserId == userId && p.Status == "failed" && p.CreatedAt >= thirtyDaysAgo)
            .CountAsync(ct);

        var refundCount = await _db.PaymentTransactions
            .Where(p => p.LearnerUserId == userId && p.Status == "refunded" && p.CreatedAt >= sixtyDaysAgo)
            .CountAsync(ct);

        // AI usage trend: last 7d calls vs prior 7d. Platform-only Jev rows are excluded:
        // they are not learner activity and the learner is served this snapshot.
        var aiCalls = _db.AiUsageRecords
            .Where(r => r.UserId == userId
                && !r.FeatureCode.StartsWith(AiUsageAnalyticsService.PlatformOnlyFeaturePrefix));
        var aiCallsRecent = await aiCalls
            .Where(r => r.CreatedAt >= sevenDaysAgo)
            .CountAsync(ct);
        var aiCallsPrior = await aiCalls
            .Where(r => r.CreatedAt >= fourteenDaysAgo && r.CreatedAt < sevenDaysAgo)
            .CountAsync(ct);

        var lastLogin = account.LastLoginAt ?? account.CreatedAt;
        var inactivityDays = Math.Max(0, (decimal)(now - lastLogin).TotalDays);
        var tenureDays = Math.Max(0, (decimal)(now - account.CreatedAt).TotalDays);

        var factors = new Dictionary<string, decimal>();
        decimal score = 0m;

        var inactivityGraceDays = Tunables.BillingChurnInactivityGraceDays.Value;
        if (inactivityDays > inactivityGraceDays)
        {
            var contribution = Math.Min((decimal)Tunables.BillingChurnCapInactivity.Value, WeightInactivityDays * (inactivityDays - inactivityGraceDays));
            score += contribution;
            factors["inactivity_days"] = contribution;
        }
        if (failedPayments > 0)
        {
            var c = Math.Min((decimal)Tunables.BillingChurnCapFailedPayments.Value, WeightFailedPayments * failedPayments);
            score += c;
            factors["failed_payments_30d"] = c;
        }
        if (dunning > 0)
        {
            score += WeightDunningActive;
            factors["dunning_active"] = WeightDunningActive;
        }
        if (intents > 0)
        {
            var c = Math.Min((decimal)Tunables.BillingChurnCapCancelIntent.Value, WeightCancelIntent * intents);
            score += c;
            factors["cancel_intents"] = c;
        }
        if (subscription is { Status: SubscriptionStatus.Trial })
        {
            var daysToTrialEnd = (decimal)(subscription.NextRenewalAt - now).TotalDays;
            if (daysToTrialEnd <= Tunables.BillingChurnTrialEndingDays.Value)
            {
                score += WeightTrialEndingSoon;
                factors["trial_ending_soon"] = WeightTrialEndingSoon;
            }
        }
        if (tenureDays < Tunables.BillingChurnShortTenureDays.Value)
        {
            score += WeightShortTenure;
            factors["short_tenure"] = WeightShortTenure;
        }
        if (aiCallsPrior >= Tunables.BillingChurnAiDeclineMinPriorCalls.Value
            && aiCallsRecent < aiCallsPrior * (decimal)Tunables.BillingChurnAiDeclineRatio.Value)
        {
            score += WeightAiUsageDeclining;
            factors["ai_usage_declining"] = WeightAiUsageDeclining;
        }
        if (refundCount > 0)
        {
            score += WeightRefundRequested;
            factors["refund_60d"] = WeightRefundRequested;
        }

        // Sigmoid-style cap to [0,1].
        var normalized = score / (1m + score);

        var bandMedium = (decimal)Tunables.BillingChurnBandMedium.Value;
        var bandHigh = (decimal)Tunables.BillingChurnBandHigh.Value;
        var band = normalized < bandMedium ? "low"
            : normalized < bandHigh ? "medium"
            : "high";

        var recommendedAction = band switch
        {
            "high" when dunning > 0 => "expedite_dunning_winback",
            "high" when subscription?.Status == SubscriptionStatus.Trial => "trial_extension_offer",
            "high" => "send_winback_coupon",
            "medium" => "schedule_check_in_email",
            _ => null,
        };

        // Upsert snapshot for today.
        var existing = await _db.ChurnRiskSnapshots
            .FirstOrDefaultAsync(s => s.UserId == userId && s.SnapshotDate == snapshotDate, ct);

        if (existing is null)
        {
            existing = new ChurnRiskSnapshot
            {
                Id = Guid.NewGuid().ToString("N"),
                UserId = userId,
                SnapshotDate = snapshotDate,
                RiskScore = decimal.Round(normalized, 4),
                RiskBand = band,
                FactorsJson = JsonSerializer.Serialize(factors),
                RecommendedAction = recommendedAction,
                ActionDispatched = false,
                ComputedAt = now,
            };
            _db.ChurnRiskSnapshots.Add(existing);
        }
        else
        {
            existing.RiskScore = decimal.Round(normalized, 4);
            existing.RiskBand = band;
            existing.FactorsJson = JsonSerializer.Serialize(factors);
            existing.RecommendedAction = recommendedAction;
            existing.ComputedAt = now;
        }

        await _db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<int> RollupAllUsersAsync(CancellationToken ct)
    {
        // Score active learners only (excludes cancelled / expired older than 90d).
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Tunables.BillingChurnRollupLookbackDays.Value);
        var activeUserIds = await _db.Subscriptions
            .Where(s => s.Status != SubscriptionStatus.Expired || s.ChangedAt > cutoff)
            .Select(s => s.UserId)
            .Distinct()
            .ToListAsync(ct);

        // Subscriptions can outlive their user account (hard-deleted learners,
        // mock/seed ids). Drop ids with no live account so a stale row cannot
        // abort its own scoring with "User not found".
        var existingUserIds = await _db.ApplicationUserAccounts
            .Where(a => activeUserIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToHashSetAsync(ct);

        int scored = 0;
        int skipped = 0;
        foreach (var userId in activeUserIds)
        {
            if (!existingUserIds.Contains(userId))
            {
                skipped++;
                continue;
            }

            try
            {
                await ScoreUserAsync(userId, ct);
                scored++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ChurnPredictionService failed for user {UserId}", userId);
            }
        }

        if (skipped > 0)
        {
            _logger.LogDebug(
                "Churn rollup skipped {Skipped} subscription(s) with no matching user account.", skipped);
        }

        return scored;
    }
}

/// <summary>Background worker — daily churn rollup.</summary>
public sealed class ChurnPredictionWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<ChurnPredictionWorker> _logger;

    public ChurnPredictionWorker(IServiceProvider services, ILogger<ChurnPredictionWorker> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Stagger start by 30s so it doesn't compete with metrics rollup.
        try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftChurnStartDelaySeconds.Value), stoppingToken); } catch { }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _services.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<IChurnPredictionService>();
                var n = await svc.RollupAllUsersAsync(stoppingToken);
                _logger.LogInformation("Churn rollup scored {N} users.", n);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ChurnPredictionWorker iteration failed.");
            }

            try { await Task.Delay(TimeSpan.FromHours(Tunables.BillingChurnWorkerHours.Value), stoppingToken); } catch { }
        }
    }
}
