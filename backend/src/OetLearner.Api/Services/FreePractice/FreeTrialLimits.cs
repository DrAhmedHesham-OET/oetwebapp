using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// The optional switches, usage limits and spend caps of the one-time Free Practice Trial (owner directive of 9 Dec 2026, sections 03 and 06).
/// Everything here only DEFERS or pauses a free start: it never deducts or removes credits, never touches a paid user, a paid entitlement or an
/// ordinary paid operation, and never permanently denies an otherwise eligible learner (a limit or cap ends at the next reset). The limit and
/// cap decisions read the counted spend under the global <c>free-trial-budget</c> advisory lock (always taken AFTER the per-account lock, so
/// two requests can never both pass a cap), and the reservation that consumes the budget is committed in the same transaction.
/// </summary>
public static class FreeTrialLimits
{
    public enum Scope { Daily, Monthly }

    /// <summary>Counted starts and counted cost (USD) of one skill inside one period.</summary>
    public sealed record SkillUse(int Count, decimal Cost);

    /// <summary>The limits and caps that apply to one skill in one period (0 = not set).</summary>
    public sealed record LimitConfig(int StartsAll, int StartsSkill, decimal CapAll, decimal CapSkill);

    internal const string BudgetLockKey = "free-trial-budget";

    // ── Per-skill settings ───────────────────────────────────────────────────────────────────────────────────

    public static bool SkillEnabled(string skill) => skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialSkillListeningEnabled.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialSkillReadingEnabled.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialSkillWritingEnabled.Value,
        FreePracticeSkills.Speaking => Tunables.FreeTrialSkillSpeakingEnabled.Value,
        _ => false,
    };

    public static int AttemptMax(string skill) => skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialMaxAttemptsListening.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialMaxAttemptsReading.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialMaxAttemptsWriting.Value,
        FreePracticeSkills.Speaking => Tunables.FreeTrialMaxAttemptsSpeaking.Value,
        _ => 0,
    };

    /// <summary>The planning estimate of one attempt's provider cost in USD (replaced by reconciled provider usage when that is larger).</summary>
    public static decimal Estimate(string skill) => Money(skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialEstListeningUsd.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialEstReadingUsd.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialEstWritingUsd.Value,
        FreePracticeSkills.Speaking => Tunables.FreeTrialEstSpeakingUsd.Value,
        _ => 0d,
    });

    private static decimal Money(double value) => value <= 0 || double.IsNaN(value) || double.IsInfinity(value) ? 0m : Math.Round((decimal)value, 4);

    private static int SkillStarts(string skill, Scope scope) => (skill, scope) switch
    {
        (FreePracticeSkills.Listening, Scope.Daily) => Tunables.FreeTrialLimitListeningDaily.Value,
        (FreePracticeSkills.Reading, Scope.Daily) => Tunables.FreeTrialLimitReadingDaily.Value,
        (FreePracticeSkills.Writing, Scope.Daily) => Tunables.FreeTrialLimitWritingDaily.Value,
        (FreePracticeSkills.Speaking, Scope.Daily) => Tunables.FreeTrialLimitSpeakingDaily.Value,
        (FreePracticeSkills.Listening, Scope.Monthly) => Tunables.FreeTrialLimitListeningMonthly.Value,
        (FreePracticeSkills.Reading, Scope.Monthly) => Tunables.FreeTrialLimitReadingMonthly.Value,
        (FreePracticeSkills.Writing, Scope.Monthly) => Tunables.FreeTrialLimitWritingMonthly.Value,
        (FreePracticeSkills.Speaking, Scope.Monthly) => Tunables.FreeTrialLimitSpeakingMonthly.Value,
        _ => 0,
    };

    private static decimal SkillCap(string skill, Scope scope) => Money((skill, scope) switch
    {
        (FreePracticeSkills.Listening, Scope.Daily) => Tunables.FreeTrialCapListeningDailyUsd.Value,
        (FreePracticeSkills.Reading, Scope.Daily) => Tunables.FreeTrialCapReadingDailyUsd.Value,
        (FreePracticeSkills.Writing, Scope.Daily) => Tunables.FreeTrialCapWritingDailyUsd.Value,
        (FreePracticeSkills.Speaking, Scope.Daily) => Tunables.FreeTrialCapSpeakingDailyUsd.Value,
        (FreePracticeSkills.Listening, Scope.Monthly) => Tunables.FreeTrialCapListeningMonthlyUsd.Value,
        (FreePracticeSkills.Reading, Scope.Monthly) => Tunables.FreeTrialCapReadingMonthlyUsd.Value,
        (FreePracticeSkills.Writing, Scope.Monthly) => Tunables.FreeTrialCapWritingMonthlyUsd.Value,
        (FreePracticeSkills.Speaking, Scope.Monthly) => Tunables.FreeTrialCapSpeakingMonthlyUsd.Value,
        _ => 0d,
    });

    public static bool UsageLimitsOn(Scope scope)
        => scope == Scope.Daily ? Tunables.FreeTrialUsageDailyEnabled.Value : Tunables.FreeTrialUsageMonthlyEnabled.Value;

    public static bool CapOn(Scope scope)
        => scope == Scope.Daily ? Tunables.FreeTrialCapDailyEnabled.Value : Tunables.FreeTrialCapMonthlyEnabled.Value;

    public static decimal CapAmount(Scope scope)
        => Money(scope == Scope.Daily ? Tunables.FreeTrialCapDailyUsd.Value : Tunables.FreeTrialCapMonthlyUsd.Value);

    /// <summary>The limits that apply to <paramref name="skill"/> in <paramref name="scope"/>, read from the admin settings.</summary>
    public static LimitConfig ConfigFor(string skill, Scope scope) => new(
        scope == Scope.Daily ? Tunables.FreeTrialLimitStartsDaily.Value : Tunables.FreeTrialLimitStartsMonthly.Value,
        SkillStarts(skill, scope),
        CapAmount(scope),
        SkillCap(skill, scope));

    // ── Periods (Africa/Cairo by default) ────────────────────────────────────────────────────────────────────

    public static TimeZoneInfo Zone()
    {
        var id = Tunables.FreeTrialCapTimeZone.Value?.Trim();
        if (string.IsNullOrEmpty(id)) return TimeZoneInfo.Utc;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    /// <summary>A short label for the time zone shown beside a reset time ("Cairo time").</summary>
    public static string ZoneLabel(TimeZoneInfo zone)
    {
        var id = zone.Id;
        var slash = id.LastIndexOf('/');
        return (slash >= 0 ? id[(slash + 1)..].Replace('_', ' ') : id) + " time";
    }

    /// <summary>The period that contains <paramref name="now"/>: from local midnight (or the first of the month) up to, not including, the next one. Returned in UTC.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) Period(DateTimeOffset now, Scope scope, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var startLocal = scope == Scope.Daily
            ? new DateTime(local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified)
            : new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var endLocal = scope == Scope.Daily ? startLocal.AddDays(1) : startLocal.AddMonths(1);
        return (LocalToUtc(startLocal, zone), LocalToUtc(endLocal, zone));
    }

    private static DateTimeOffset LocalToUtc(DateTime unspecified, TimeZoneInfo zone)
    {
        // A zone whose clocks skip midnight starts the day at the first valid moment after it.
        if (zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified)).ToUniversalTime();
    }

    public static string PeriodKey(DateTimeOffset now, Scope scope, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        return scope == Scope.Daily
            ? local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : local.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    // ── The pure decision ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Which limit or cap would this start pass, or null when it fits. <paramref name="use"/> is what already counts in the period (refunded
    /// attempts excluded); <paramref name="estimate"/> is the new attempt's estimated cost, so the cap decision is made on spend plus the
    /// reservation that is about to be written. Pure: the caller holds the budget lock.
    /// </summary>
    public static string? Breach(bool usageOn, bool capOn, string skill, decimal estimate, IReadOnlyDictionary<string, SkillUse> use, LimitConfig config)
    {
        var totalCount = 0;
        var totalCost = 0m;
        foreach (var u in use.Values)
        {
            totalCount += u.Count;
            totalCost += u.Cost;
        }
        var mine = use.TryGetValue(skill, out var found) ? found : new SkillUse(0, 0m);

        if (usageOn)
        {
            if (config.StartsAll > 0 && totalCount >= config.StartsAll) return "starts";
            if (config.StartsSkill > 0 && mine.Count >= config.StartsSkill) return "skill_starts";
        }
        if (capOn)
        {
            if (config.CapAll > 0 && totalCost + estimate > config.CapAll) return "cap";
            if (config.CapSkill > 0 && mine.Cost + estimate > config.CapSkill) return "skill_cap";
        }
        return null;
    }

    // ── Locking ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The global budget lock. Always taken after the per-account lock (and any device locks), so the two can never deadlock.</summary>
    internal static async Task TakeBudgetLockAsync(LearnerDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is null) return;
        var lockKey = BudgetLockKey;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", ct);
    }

    private static Task<Dictionary<string, SkillUse>> UseInAsync(LearnerDbContext db, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
        => db.FreeTrialReservations.AsNoTracking()
            .Where(r => r.CreatedAt >= start && r.CreatedAt < end && r.Status != FreeTrialReservationStatuses.Refunded)
            .GroupBy(r => r.Skill)
            .Select(g => new { Skill = g.Key, Count = g.Count(), Cost = g.Sum(r => r.CountedCostUsd) })
            .ToDictionaryAsync(x => x.Skill, x => new SkillUse(x.Count, x.Cost), ct);

    // ── The decisions the service applies ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Why a free start must wait or stop, or null. Order: the redemption switch, the skill switch, wallet expiry, the per-learner attempt maxima,
    /// then the daily and monthly usage limits and spend caps. <paramref name="locked"/> takes the budget lock first (the reservation path);
    /// the read gate passes false and is advisory only.
    /// </summary>
    internal static async Task<ApiException?> StartRestrictionAsync(
        LearnerDbContext db, FreeTrialAccount account, string skill, DateTimeOffset now, bool locked, CancellationToken ct)
    {
        if (!Tunables.FreeTrialRedemptionEnabled.Value) return FreeTrialMessages.Create(FreeTrialMessages.Paused);
        if (!SkillEnabled(skill)) return FreeTrialMessages.Create(FreeTrialMessages.SkillPaused);
        if (account.ExpiresAt is { } expires && now >= expires)
            return FreeTrialMessages.Create(FreeTrialMessages.Expired, [new ApiFieldError("expiresAt", "free_trial_expires_at", expires.UtcDateTime.ToString("O"))]);

        var perLearner = Tunables.FreeTrialMaxAttemptsPerUser.Value;
        var perSkill = AttemptMax(skill);
        if (perLearner > 0 || perSkill > 0)
        {
            var counts = await db.FreeTrialReservations.AsNoTracking()
                .Where(r => r.UserId == account.UserId && r.Status != FreeTrialReservationStatuses.Refunded)
                .GroupBy(r => r.Skill)
                .Select(g => new { Skill = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            if (perLearner > 0 && counts.Sum(c => c.Count) >= perLearner) return FreeTrialMessages.Create(FreeTrialMessages.AttemptLimit);
            if (perSkill > 0 && counts.Where(c => c.Skill == skill).Sum(c => c.Count) >= perSkill) return FreeTrialMessages.Create(FreeTrialMessages.AttemptLimit);
        }

        var scopes = new[] { Scope.Daily, Scope.Monthly }.Where(s => UsageLimitsOn(s) || CapOn(s)).ToList();
        if (scopes.Count == 0) return null;
        if (locked) await TakeBudgetLockAsync(db, ct);

        var zone = Zone();
        var estimate = Estimate(skill);
        foreach (var scope in scopes)
        {
            var (start, end) = Period(now, scope, zone);
            var use = await UseInAsync(db, start, end, ct);
            if (Breach(UsageLimitsOn(scope), CapOn(scope), skill, estimate, use, ConfigFor(skill, scope)) is not null)
                return FreeTrialMessages.DeferredUntil(end);
        }
        return null;
    }

    /// <summary>Why a learner's own claim must wait (grants paused, or a daily/monthly claim limit reached), or null. A refusal is never stored: the learner can claim after the reset.</summary>
    internal static async Task<ApiException?> ClaimRestrictionAsync(LearnerDbContext db, DateTimeOffset now, bool locked, CancellationToken ct)
    {
        if (!Tunables.FreeTrialGrantsEnabled.Value) return FreeTrialMessages.Create(FreeTrialMessages.GrantsPaused);
        var scopes = new[] { Scope.Daily, Scope.Monthly }
            .Where(s => UsageLimitsOn(s) && (s == Scope.Daily ? Tunables.FreeTrialLimitClaimsDaily.Value : Tunables.FreeTrialLimitClaimsMonthly.Value) > 0)
            .ToList();
        if (scopes.Count == 0) return null;
        if (locked) await TakeBudgetLockAsync(db, ct);

        var zone = Zone();
        foreach (var scope in scopes)
        {
            var limit = scope == Scope.Daily ? Tunables.FreeTrialLimitClaimsDaily.Value : Tunables.FreeTrialLimitClaimsMonthly.Value;
            var (start, end) = Period(now, scope, zone);
            var claims = await db.FreeTrialAccounts.AsNoTracking()
                .CountAsync(a => a.GrantedAt != null && a.GrantedAt >= start && a.GrantedAt < end && a.GrantSource == FreeTrialGrantSources.Auto, ct);
            if (claims >= limit) return FreeTrialMessages.DeferredUntil(end);
        }
        return null;
    }

    // ── Alerts (recorded for the Super Admin panel; they never impose a cap) ─────────────────────────────────

    internal const string AlertEventKind = "cap_alert";

    /// <summary>Records one alert per cap, period and configured percentage level the counted spend has reached. Runs in the reservation transaction, under the budget lock.</summary>
    internal static async Task RecordCapAlertsAsync(LearnerDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var levels = Tunables.FreeTrialCapAlertPercents.Value
            .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Where(n => n > 0).Distinct().OrderBy(n => n).ToList();
        if (levels.Count == 0) return;

        var zone = Zone();
        var wrote = false;
        foreach (var scope in new[] { Scope.Daily, Scope.Monthly })
        {
            var amount = CapAmount(scope);
            if (!CapOn(scope) || amount <= 0) continue;
            var (start, end) = Period(now, scope, zone);
            var total = await db.FreeTrialReservations.AsNoTracking()
                .Where(r => r.CreatedAt >= start && r.CreatedAt < end && r.Status != FreeTrialReservationStatuses.Refunded)
                .SumAsync(r => (decimal?)r.CountedCostUsd, ct) ?? 0m;
            var percent = total / amount * 100m;
            var key = $"{scope.ToString().ToLowerInvariant()}:{PeriodKey(now, scope, zone)}";
            foreach (var level in levels.Where(l => percent >= l))
            {
                var prefix = $"{key}:{level}|";
                if (await db.FreeTrialEvents.AnyAsync(e => e.Kind == AlertEventKind && e.Detail != null && e.Detail.StartsWith(prefix), ct)) continue;
                FreeTrialService.AddEvent(db, null, AlertEventKind,
                    prefix + total.ToString("0.00", CultureInfo.InvariantCulture) + "/" + amount.ToString("0.00", CultureInfo.InvariantCulture), null, null, now);
                wrote = true;
            }
        }
        if (wrote) await db.SaveChangesAsync(ct);
    }

    internal const string AnomalyAlertEventKind = "anomaly_alert";

    /// <summary>
    /// Records an alert (once per kind per clock hour) when the learner claims granted in the last hour, or the claims refused in the last hour, reach the
    /// admin-set levels. Alert only: nothing is stopped, refused or changed. Returns the number of alerts written.
    /// </summary>
    internal static async Task<int> RecordAnomalyAlertsAsync(LearnerDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var grantsLevel = Tunables.FreeTrialAlertGrantsPerHour.Value;
        var denialsLevel = Tunables.FreeTrialAlertDenialsPerHour.Value;
        if (grantsLevel <= 0 && denialsLevel <= 0) return 0;

        var since = now.AddHours(-1);
        var bucket = now.UtcDateTime.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);
        var wrote = 0;

        async Task AlertAsync(string kind, int count, int level, string text)
        {
            if (level <= 0 || count < level) return;
            var prefix = $"{kind}:{bucket}|";
            if (await db.FreeTrialEvents.AnyAsync(e => e.Kind == AnomalyAlertEventKind && e.Detail != null && e.Detail.StartsWith(prefix), ct)) return;
            FreeTrialService.AddEvent(db, null, AnomalyAlertEventKind, $"{prefix}{count} {text} in the last hour (alert level {level})", null, null, now);
            wrote++;
        }

        if (grantsLevel > 0)
        {
            var grants = await db.FreeTrialAccounts.AsNoTracking()
                .CountAsync(a => a.GrantedAt != null && a.GrantedAt >= since && a.GrantSource == FreeTrialGrantSources.Auto, ct);
            await AlertAsync("grant_velocity", grants, grantsLevel, "learner claims were granted");
        }
        if (denialsLevel > 0)
        {
            var denied = await db.FreeTrialEvents.AsNoTracking().CountAsync(e => e.Kind == "claim_denied" && e.CreatedAt >= since, ct);
            await AlertAsync("repeated_claims", denied, denialsLevel, "claims were refused (duplicate mailbox, device, linked account or network)");
        }
        if (wrote > 0) await db.SaveChangesAsync(ct);
        return wrote;
    }

    // ── Cost reconciliation ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds up the provider usage of finished Writing and Speaking attempts once the late work (review, retries) has had time to land, and counts
    /// the larger of estimate and actual from then on. Usage is attributed by learner, time window (the attempt's start to the reconcile delay
    /// after it settled, never past the learner's next attempt) and skill family, because a wallet holds one active attempt at a time. Listening
    /// and Reading are lightweight and stay at their estimate. Returns the number of attempts reconciled.
    /// </summary>
    internal static async Task<int> ReconcileCostsAsync(LearnerDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var delay = Tunables.FreeTrialCostReconcileMinutes.Value;
        var cutoff = now.AddMinutes(-delay);
        var rows = await db.FreeTrialReservations
            .Where(r => r.Status == FreeTrialReservationStatuses.Settled && r.CostReconciledAt == null && r.SettledAt != null && r.SettledAt <= cutoff
                        && (r.Skill == FreePracticeSkills.Writing || r.Skill == FreePracticeSkills.Speaking))
            .OrderBy(r => r.SettledAt)
            .Take(100)
            .ToListAsync(ct);
        if (rows.Count == 0) return 0;

        foreach (var row in rows)
        {
            var next = await db.FreeTrialReservations.AsNoTracking()
                .Where(o => o.UserId == row.UserId && o.CreatedAt > row.CreatedAt)
                .OrderBy(o => o.CreatedAt)
                .Select(o => (DateTimeOffset?)o.CreatedAt)
                .FirstOrDefaultAsync(ct);
            var end = row.SettledAt!.Value.AddMinutes(delay);
            if (next is { } n && n < end) end = n;
            var family = row.Skill == FreePracticeSkills.Writing ? "writing" : "speaking";
            var actual = await db.AiUsageRecords.AsNoTracking()
                .Where(u => u.UserId == row.UserId && u.CreatedAt >= row.CreatedAt && u.CreatedAt <= end && u.FeatureCode.Contains(family))
                .SumAsync(u => (decimal?)u.CostEstimateUsd, ct) ?? 0m;
            row.ActualCostUsd = Math.Round(actual, 4);
            row.CountedCostUsd = Math.Max(row.EstimatedCostUsd, row.ActualCostUsd.Value);
            row.CostReconciledAt = now;
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}
