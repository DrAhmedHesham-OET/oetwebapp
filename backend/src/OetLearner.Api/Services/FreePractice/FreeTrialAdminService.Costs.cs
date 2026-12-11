using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <param name="ExpiresAt">A UTC date-time ending the wallet's validity; blank or null clears it (no expiry).</param>
public sealed record FreeTrialExpiryRequest(string? ExpiresAt, string? Reason, bool Confirm);

/// <summary>
/// Cost and spend-cap monitoring and the per-wallet expiry of the one-time Free Practice Trial (owner directive of 9 Dec 2026, sections 03, 06
/// and 07). Read-only except <see cref="SetExpiryAsync"/>: the dashboard counts what the caps count (the estimate at reservation, then the larger
/// of estimate and reconciled provider usage; refunded attempts excluded), shows outstanding reservations, daily and monthly totals, grants,
/// per-skill consumption, the refund rate and the recorded cap alerts, and never changes a limit, a cap, a wallet or a paid record.
/// </summary>
public sealed partial class FreeTrialAdminService
{
    private sealed record CostRow(string Skill, string Status, DateTimeOffset CreatedAt, decimal Estimated, decimal Counted, decimal? Actual);

    public async Task<object> GetCostsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var zone = FreeTrialLimits.Zone();
        var daily = FreeTrialLimits.Period(now, FreeTrialLimits.Scope.Daily, zone);
        var monthly = FreeTrialLimits.Period(now, FreeTrialLimits.Scope.Monthly, zone);
        var since = new[] { now.AddDays(-30), monthly.Start, daily.Start }.Min();

        var res = (await db.FreeTrialReservations.AsNoTracking()
                .Where(r => r.CreatedAt >= since || r.Status == FreeTrialReservationStatuses.Reserved)
                .Select(r => new { r.Skill, r.Status, r.CreatedAt, r.EstimatedCostUsd, r.CountedCostUsd, r.ActualCostUsd })
                .ToListAsync(ct))
            .Select(r => new CostRow(r.Skill, r.Status, r.CreatedAt, r.EstimatedCostUsd, r.CountedCostUsd, r.ActualCostUsd))
            .ToList();

        var grants = await db.FreeTrialAccounts.AsNoTracking()
            .Where(a => a.GrantedAt != null && a.GrantedAt >= monthly.Start)
            .Select(a => new { a.GrantedAt, a.GrantSource })
            .ToListAsync(ct);
        var grantsEver = await db.FreeTrialAccounts.AsNoTracking().CountAsync(a => a.Allocated > 0, ct);

        object Period(FreeTrialLimits.Scope scope, (DateTimeOffset Start, DateTimeOffset End) window)
        {
            var counted = res.Where(r => r.CreatedAt >= window.Start && r.CreatedAt < window.End && r.Status != FreeTrialReservationStatuses.Refunded).ToList();
            var cap = FreeTrialLimits.CapAmount(scope);
            var total = counted.Sum(r => r.Counted);
            var claims = grants.Count(g => g.GrantedAt >= window.Start && g.GrantedAt < window.End);
            return new
            {
                scope = scope.ToString().ToLowerInvariant(),
                key = FreeTrialLimits.PeriodKey(now, scope, zone),
                start = window.Start,
                resetsAt = window.End,
                usageLimitsEnabled = FreeTrialLimits.UsageLimitsOn(scope),
                capEnabled = FreeTrialLimits.CapOn(scope),
                capUsd = cap,
                startsLimit = scope == FreeTrialLimits.Scope.Daily ? Tunables.FreeTrialLimitStartsDaily.Value : Tunables.FreeTrialLimitStartsMonthly.Value,
                claimsLimit = scope == FreeTrialLimits.Scope.Daily ? Tunables.FreeTrialLimitClaimsDaily.Value : Tunables.FreeTrialLimitClaimsMonthly.Value,
                claims,
                attempts = counted.Count,
                countedUsd = Math.Round(total, 4),
                percentOfCap = cap > 0 ? Math.Round(total / cap * 100m, 1) : (decimal?)null,
                bySkill = FreeTrialMode.Skills.Select(skill =>
                {
                    var mine = counted.Where(r => r.Skill == skill).ToList();
                    var config = FreeTrialLimits.ConfigFor(skill, scope);
                    return new
                    {
                        skill,
                        attempts = mine.Count,
                        countedUsd = Math.Round(mine.Sum(r => r.Counted), 4),
                        estimatedUsd = Math.Round(mine.Sum(r => r.Estimated), 4),
                        actualUsd = Math.Round(mine.Sum(r => r.Actual ?? 0m), 4),
                        reconciled = mine.Count(r => r.Actual is not null),
                        capUsd = config.CapSkill,
                        startsLimit = config.StartsSkill,
                    };
                }).ToList(),
            };
        }

        var recent = res.Where(r => r.CreatedAt >= now.AddDays(-30)).ToList();
        var refunded = recent.Count(r => r.Status == FreeTrialReservationStatuses.Refunded);
        var keep = recent.Where(r => r.Status != FreeTrialReservationStatuses.Refunded).ToList();
        var open = res.Where(r => r.Status == FreeTrialReservationStatuses.Reserved).ToList();

        var alerts = await db.FreeTrialEvents.AsNoTracking()
            .Where(e => e.Kind == FreeTrialLimits.AlertEventKind || e.Kind == FreeTrialLimits.AnomalyAlertEventKind)
            .OrderByDescending(e => e.CreatedAt)
            .Take(50)
            .Select(e => new { e.CreatedAt, e.Detail })
            .ToListAsync(ct);

        return new
        {
            generatedAt = now,
            timeZone = zone.Id,
            timeZoneLabel = FreeTrialLimits.ZoneLabel(zone),
            alertPercents = Tunables.FreeTrialCapAlertPercents.Value,
            estimates = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialLimits.Estimate),
            switches = new
            {
                grants = Tunables.FreeTrialGrantsEnabled.Value,
                redemption = Tunables.FreeTrialRedemptionEnabled.Value,
                skills = FreeTrialMode.Skills.ToDictionary(s => s, FreeTrialLimits.SkillEnabled),
                validityDays = Tunables.FreeTrialValidityDays.Value,
                maxAttemptsPerUser = Tunables.FreeTrialMaxAttemptsPerUser.Value,
            },
            periods = new[] { Period(FreeTrialLimits.Scope.Daily, daily), Period(FreeTrialLimits.Scope.Monthly, monthly) },
            outstanding = new { reservations = open.Count, countedUsd = Math.Round(open.Sum(r => r.Counted), 4) },
            last30Days = new
            {
                attempts = keep.Count,
                refunded,
                refundRatePercent = recent.Count == 0 ? 0m : Math.Round(refunded * 100m / recent.Count, 1),
                estimatedUsd = Math.Round(keep.Sum(r => r.Estimated), 4),
                actualUsd = Math.Round(keep.Sum(r => r.Actual ?? 0m), 4),
                countedUsd = Math.Round(keep.Sum(r => r.Counted), 4),
                reconciledAttempts = keep.Count(r => r.Actual is not null),
            },
            grants = new
            {
                total = grantsEver,
                thisMonth = grants.Count,
                byAuto = grants.Count(g => g.GrantSource == FreeTrialGrantSources.Auto),
                byAdmin = grants.Count(g => g.GrantSource == FreeTrialGrantSources.Admin),
                byBulk = grants.Count(g => g.GrantSource == FreeTrialGrantSources.Bulk),
            },
            alerts,
            note = "Counted cost = the estimate at reservation, then the larger of the estimate and the provider usage recorded for the attempt (Writing and Speaking, reconciled after the review window). Refunded attempts are not counted. Listening and Reading stay at their estimate. Live audio billed outside the usage ledger is covered by the estimate. Upgrades and conversion are in Analytics.",
        };
    }

    /// <summary>Sets or clears one granted wallet's expiry (audited, reason required). The balance, ledger and paid access are never touched.</summary>
    public async Task<FreeTrialAdminAccountDetail> SetExpiryAsync(string userId, FreeTrialExpiryRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var id = await ResolveUserIdAsync(userId, ct);
        var account = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == id, ct)
            ?? throw ApiException.NotFound("free_trial_account_missing", "This account has no free trial wallet yet.");
        if (account.Allocated <= 0)
            throw ApiException.Validation("free_trial_not_granted", "Only a granted wallet has an expiry.");

        var next = ParseDate(request.ExpiresAt, "expiry");
        var previous = account.ExpiresAt;
        account.ExpiresAt = next;
        account.UpdatedAt = clock.GetUtcNow();
        Audit(actor, "FreeTrialExpirySet", id, new
        {
            previous = previous?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            next = next?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            reason,
        });
        await db.SaveChangesAsync(ct);
        return await GetAccountAsync(id, ct);
    }
}
