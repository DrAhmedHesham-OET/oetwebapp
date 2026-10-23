using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Services.Ai;

public interface IAiBudgetAlertService
{
    Task EvaluateAfterCommitAsync(
        string scope,
        string periodKey,
        decimal reservedUsd,
        decimal committedUsd,
        decimal limitUsd,
        CancellationToken ct);
}

public sealed class AiBudgetAlertService(
    IServiceScopeFactory scopeFactory,
    ILogger<AiBudgetAlertService> logger) : IAiBudgetAlertService
{
    public static int[] Ladder
    {
        get
        {
            var parsed = OetLearner.Api.Services.TunableConfig.Tunables.AiLeftBudgetAlertLadderPct.Value
                .Select(s => int.TryParse(s, out var pct) && pct is > 0 and <= 1000 ? pct : 0)
                .Where(pct => pct > 0)
                .Distinct()
                .OrderBy(pct => pct)
                .ToArray();
            return parsed.Length > 0 ? parsed : new[] { 50, 75, 90, 100 };
        }
    }

    public async Task EvaluateAfterCommitAsync(
        string scope,
        string periodKey,
        decimal reservedUsd,
        decimal committedUsd,
        decimal limitUsd,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(scope) || string.IsNullOrWhiteSpace(periodKey)) return;

        try
        {
            var occupancy = reservedUsd + committedUsd;
            var pct = limitUsd <= 0m
                ? 100m
                : decimal.Round(occupancy / limitUsd * 100m, 2, MidpointRounding.AwayFromZero);

            await using var dbScope = scopeFactory.CreateAsyncScope();
            var db = dbScope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            foreach (var threshold in Ladder)
            {
                if (pct < threshold) continue;

                var inserted = await InsertAlertIfNewAsync(db, scope, periodKey, threshold, ct);
                if (inserted)
                {
                    // Owner directive 2026-10-21: the "AI budget threshold reached" admin
                    // notification/email for the per-class and global daily budgets is switched
                    // off. The ladder row and this log line stay, so the AI usage page still
                    // shows what fired. The promotional-credit guard alert (AiCreditGuard) is a
                    // separate signal and is unchanged.
                    logger.LogWarning(
                        "AI budget threshold {ThresholdPct}% fired for scope {Scope} period {PeriodKey} (occupancy {Occupancy}/{Limit} = {Pct}%); admin notification suppressed.",
                        threshold, scope, periodKey, occupancy, limitUsd, pct);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "AiBudgetAlertService.EvaluateAfterCommitAsync failed for scope {Scope} period {PeriodKey}; alerts are best-effort.",
                scope, periodKey);
        }
    }

    private static async Task<bool> InsertAlertIfNewAsync(
        LearnerDbContext db, string scope, string periodKey, int thresholdPct, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var affected = await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "AiBudgetAlerts"
                ("Id", "Scope", "PeriodKey", "ThresholdPct", "FiredAt")
            VALUES
                ({0}, {1}, {2}, {3}, NOW())
            ON CONFLICT ("Scope", "PeriodKey", "ThresholdPct") DO NOTHING
            """,
            id, scope, periodKey, thresholdPct);

        // ExecuteSqlRawAsync returns -1 on some providers when row counts are
        // unavailable; treat a unique-index miss as "already fired".
        if (affected > 0) return true;
        if (affected == 0) return false;

        var exists = await db.AiBudgetAlerts.AsNoTracking()
            .AnyAsync(a => a.Scope == scope && a.PeriodKey == periodKey && a.ThresholdPct == thresholdPct, ct);
        return !exists;
    }
}
