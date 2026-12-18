using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>
/// Serialized as a lowercase string, not its ordinal: the dashboard reads this off <c>PipelineOverview</c> and
/// compares it to 'none' | 'demoted' | 'skipped' | 'unverified', so a numeric value would silently mislabel the
/// guard banner.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum AiCreditGuardMode
{
    /// <summary>No active grant or remaining credit above the reserve: the saved order stands.</summary>
    None = 0,
    /// <summary>Remaining credit at or below the reserve: the API hop runs after the Max hop.</summary>
    Demoted = 1,
    /// <summary>Remaining credit at or below the floor, or the grant has expired: the API hop is left out of the plan.</summary>
    Skipped = 2,
    /// <summary>No active API-credit grant, so the balance cannot be verified: the API hop is left out of the plan
    /// rather than assuming the paid API is free (owner directive 2026-10-15; acceptance of 15 Dec 2026: no chargeable
    /// usage while credit is exhausted or unverified). A recorded grant with usable credit restores API-first by itself.</summary>
    Unverified = 3,
}

/// <summary>Runtime snapshot of the promotional-credit guard for one provider grant.</summary>
public sealed record AiCreditGuardState(
    bool Active,
    AiCreditGuardMode Mode,
    string ProviderCode,
    string? GrantId,
    decimal GrantUsd,
    decimal SpentUsd,
    decimal RemainingUsd,
    decimal ReserveUsd,
    decimal FloorUsd,
    DateTimeOffset? GrantStartsAt,
    DateTimeOffset CheckedAt,
    DateTimeOffset? GrantExpiresAt = null,
    int? RenewalMonths = null,
    string Basis = AiCreditBasis.LedgerEstimate,
    decimal UncoveredUsd = 0m,
    decimal? ConsoleBalanceUsd = null,
    DateTimeOffset? ConsoleBalanceAt = null,
    // Hours since the balance was last verified (the anchoring Console reading, else the grant's own entry) and whether that is
    // older than ai.credit_guard_console_max_age_hours. Null / false when there is no live grant.
    double? ConsoleAgeHours = null,
    bool ConsoleStale = false);

/// <summary>
/// Paid-API credit protection (owner directive 2026-10-09; extended 2026-10-15). The permanent grading order
/// runs the paid Anthropic API first, so this guard protects the monthly API credit at runtime:
///
/// <list type="bullet">
/// <item>An operator-entered <c>api_credit</c> grant with meaningful remaining credit: the saved order stands.</item>
/// <item>Remaining at/below the reserve: the API hop is demoted behind the Claude Max subscription for the run.</item>
/// <item>Remaining at/below the floor, or the grant has expired: the API hop is dropped from the plan.</item>
/// <item>No verifiable grant at all: the API hop is left out of the plan — an unverifiable balance is never
/// treated as free credit (set <see cref="AiPipelineCreditGuardOptions.GuardUnverifiedCredit"/> to false to
/// allow a genuine pay-as-you-go provider to stay first).</item>
/// <item>The secondary-reviewer stages are guarded the same way for their paid API fallback: dropped when the credit is
/// exhausted, expired or unverified, never reordered.</item>
/// <item>Automatic return: recording a new grant with usable credit makes the next run API-first again; nothing else
/// (a subscription renewal, a calendar date) is ever assumed to create credit.</item>
/// </list>
///
/// It never writes <see cref="AiPipelineStages"/>: the saved order is untouched; this is a runtime protection
/// layer the dashboard surfaces. Only <see cref="AiCreditGrantKinds.ApiCredit"/> grants are considered — Cloud
/// Session Credits are a separate balance and must never make the paid API look funded.
///
/// The balance is the internal ledger (grant minus usage-row spend), cached for
/// <see cref="AiPipelineCreditGuardOptions.CacheSeconds"/>. It is deliberately NOT the only protection: an
/// actually-exhausted Anthropic account fails with a typed insufficient-credit error, which every grading
/// chain already fails over, so a ledger miss can never block a candidate or cause an unexpected charge.
/// Spending alerts reuse the AI-budget alert ladder (50/75/90/100 %) with their own scope, so billing alerts
/// stay separate.
/// </summary>
public interface IAiCreditGuard
{
    Task<AiCreditGuardState> GetStateAsync(CancellationToken ct);
    Task<AiPipelinePlan> ApplyAsync(AiPipelinePlan plan, ILogger logger, CancellationToken ct);

    /// <summary>True when no call may go to this provider: it is the guarded paid API and its credit is exhausted,
    /// expired or unverified. Covers the features outside the grading and reviewer stages (owner, 17 Dec 2026).</summary>
    Task<bool> BlocksAsync(string providerCode, CancellationToken ct);
}

/// <summary>
/// The credit guard's numbers, all admin tunables (Admin &gt; Settings &gt; All backend tunables, area "AI core", keys
/// <c>ai.credit_guard_*</c>; owner directive 2026-10-23). The values are read at the point of use, so a change applies
/// live. The former <c>AiPipeline:CreditGuard</c> configuration section is no longer read.
/// </summary>
public sealed class AiPipelineCreditGuardOptions
{
    /// <summary>Provider whose grant is guarded.</summary>
    public string ProviderCode => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardProviderCode.Value;

    /// <summary>Subscription hop the API hop is demoted behind (the Claude Max group's primary).</summary>
    public string PromoteProviderCode => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardPromoteProviderCode.Value;

    /// <summary>Remaining USD at or below which the API hop is demoted behind Max. Default $5 (owner decision A1,
    /// 10 Dec 2026; it was $20) keeps the last few dollars of promo credit unspent by grading.</summary>
    public decimal ReserveUsd => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardReserveUsd.Value;

    /// <summary>Remaining USD at or below which the API hop is left out of the plan entirely.</summary>
    public decimal FloorUsd => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardFloorUsd.Value;

    /// <summary>
    /// When true (default, owner directive 2026-10-15) and no active API-credit grant exists for the provider,
    /// the API hop is left out of the run instead of running first: an unverifiable balance must never be treated
    /// as free credit. Set false only when the provider is genuinely pay-as-you-go and the paid API should stay
    /// first with no grant recorded.
    /// </summary>
    public bool GuardUnverifiedCredit => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardUnverifiedGuard.Value;

    public int CacheSeconds => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardCacheSeconds.Value;

    /// <summary>Hours a verified balance stays current before it is stale (0 = never stale). Default 24.</summary>
    public int ConsoleMaxAgeHours => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardConsoleMaxAgeHours.Value;

    /// <summary>True when a stale balance is also treated as unverified (the API hop is left out). Default false: alert only.</summary>
    public bool StaleMeansUnverified => string.Equals(
        OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardStaleAction.Value, "unverified", StringComparison.OrdinalIgnoreCase);

    /// <summary>Alert ladder on the grant's consumption (percent). Same values as the AI-budget ladder.</summary>
    public int[] AlertLadderPct => OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardAlertLadderPct.Value
        .Select(s => int.TryParse(s, out var pct) && pct is > 0 and <= 1000 ? pct : 0)
        .Where(pct => pct > 0)
        .ToArray();
}

public sealed class AiCreditGuard(
    LearnerDbContext db,
    TimeProvider clock,
    ILogger<AiCreditGuard> logger,
    OetLearner.Api.Services.NotificationService? notifications = null) : IAiCreditGuard
{
    public const string AlertScope = "ai_credit_grant";

    /// <summary>Remaining-dollar alerts (early / urgent); the alert row's threshold column holds the level in cents.</summary>
    public const string RemainingAlertScope = "ai_credit_remaining_usd";

    /// <summary>Stale-balance alerts; the alert row's threshold column holds the whole 24-hour age bucket.</summary>
    public const string StaleAlertScope = "ai_credit_console_stale";

    // Admin tunables read at the point of use (see AiPipelineCreditGuardOptions).
    private static readonly AiPipelineCreditGuardOptions Options = new();

    // AiBudgetAlerts.PeriodKey is varchar(16); a 32-character grant id does not fit, so the alert key is cut to the column width.
    private const int AlertKeyMax = 16;

    private static readonly object CacheGate = new();
    private static AiCreditGuardState? Cached;
    private static DateTimeOffset CachedAt;

    // The last state this process computed. Survives InvalidateCache, so a read error can still use it (see GetStateAsync).
    private static AiCreditGuardState? LastKnown;

    internal static AiCreditGuardMode ResolveMode(decimal remainingUsd, decimal reserveUsd, decimal floorUsd)
        => remainingUsd <= floorUsd ? AiCreditGuardMode.Skipped
           : remainingUsd <= reserveUsd ? AiCreditGuardMode.Demoted
           : AiCreditGuardMode.None;

    /// <summary>
    /// The guard's decision for one priced grant window: the remaining credit it acts on and the resulting mode. An expired grant
    /// is exhausted whatever the ledger says; a Console-anchored balance is the reading minus usage since it; otherwise the grant
    /// minus the usage counted inside its own window. Shared by the runtime guard and the credit scenario self-check.
    /// </summary>
    internal static (decimal Remaining, AiCreditGuardMode Mode) Decide(AiCreditBalance balance, decimal reserveUsd, decimal floorUsd)
    {
        if (balance.Window.Expired) return (0m, AiCreditGuardMode.Skipped);
        var remaining = balance.Basis == AiCreditBasis.ConsoleAnchored
            ? balance.RemainingUsd
            : balance.Grant.GrantUsd - balance.SpentUsd;
        return (remaining, ResolveMode(remaining, reserveUsd, floorUsd));
    }

    /// <summary>
    /// When the balance was last verified and how old that is: the Console reading when it anchors the live window, otherwise the
    /// moment the grant was entered (a reading outside the window verifies nothing). Stale = at least
    /// <paramref name="maxAgeHours"/> old; 0 never goes stale. Shared by the guard, the admin credits card and the daily report.
    /// </summary>
    internal static (DateTimeOffset VerifiedAt, double AgeHours, bool Stale) ReadingAge(
        string basis, DateTimeOffset? consoleBalanceAt, DateTimeOffset grantCreatedAt, DateTimeOffset now, int maxAgeHours)
    {
        var verifiedAt = basis == AiCreditBasis.ConsoleAnchored && consoleBalanceAt is { } at ? at : grantCreatedAt;
        var age = Math.Max(0d, (now - verifiedAt).TotalHours);
        return (verifiedAt, age, maxAgeHours > 0 && age >= maxAgeHours);
    }

    /// <summary>
    /// The guard state one priced balance produces right now, with the live reserve, floor and stale rules. The runtime guard and the
    /// Console-reading endpoint both build it here, so the figure an admin sees after saving is the one the next run acts on.
    /// With the stale action set to unverified, a stale live balance counts as unverified; an exhausted or expired one stays skipped.
    /// </summary>
    internal static AiCreditGuardState StateOf(AiCreditBalance balance, DateTimeOffset now)
    {
        var o = Options;
        var grant = balance.Grant;
        var (remaining, mode) = Decide(balance, o.ReserveUsd, o.FloorUsd);
        var live = balance.Window.Current && !balance.Window.Expired;
        var (_, age, stale) = ReadingAge(balance.Basis, grant.ConsoleBalanceAt, grant.CreatedAt, now, o.ConsoleMaxAgeHours);
        stale &= live;
        if (stale && o.StaleMeansUnverified && mode != AiCreditGuardMode.Skipped) mode = AiCreditGuardMode.Unverified;
        return new AiCreditGuardState(mode != AiCreditGuardMode.None, mode, o.ProviderCode,
            grant.Id, grant.GrantUsd, balance.SpentUsd, remaining, o.ReserveUsd, o.FloorUsd, grant.StartsAt, now,
            grant.ExpiresAt, grant.RenewalMonths,
            balance.Basis, balance.UncoveredUsd, grant.ConsoleBalanceUsd, grant.ConsoleBalanceAt, age, stale);
    }

    /// <summary>
    /// Why a Console reading taken at <paramref name="readAt"/> would NOT anchor the live window of grant <paramref name="grantId"/> (the
    /// pricing rule: the reading must fall inside the window of a grant that is live now), or null when it would. A reading that cannot
    /// anchor is silently ignored by the balance, so the endpoints refuse it before saving. Ids only in the text.
    /// </summary>
    internal static string? ReadingWindowProblem(
        IEnumerable<AiCreditGrant> providerGrants, string grantId, DateTimeOffset readAt, DateTimeOffset now)
    {
        var windows = AiCreditCalculator.Windows(providerGrants, now);
        var window = windows.FirstOrDefault(w => w.Grant.Id == grantId);
        var liveGrantId = windows.LastOrDefault(w => w.Current && !w.Expired)?.Grant.Id;
        var liveText = liveGrantId is null ? "No grant of this provider is live; add a renewal grant first" : $"The live grant is {liveGrantId}";
        if (window is null || !window.Current || window.Expired)
            return $"This grant is not the live one, so a reading on it would not count toward the balance. {liveText}.";
        if (readAt < window.Start || (window.End is { } end && readAt >= end))
            return $"The reading time is outside this grant's window ({window.Start.UtcDateTime:yyyy-MM-dd HH:mm} UTC to "
                + $"{(window.End is { } e2 ? e2.UtcDateTime.ToString("yyyy-MM-dd HH:mm") + " UTC" : "no end")}), so it would not count toward the balance.";
        return null;
    }

    /// <summary>The remaining-dollar alert levels (early / urgent) a balance has reached, highest level first. A level of 0 is off.</summary>
    internal static IReadOnlyList<(decimal Usd, string Label)> AlertLevelsReached(decimal remaining, decimal earlyUsd, decimal urgentUsd)
        => new[] { (Usd: earlyUsd, Label: "EARLY WARNING"), (Usd: urgentUsd, Label: "URGENT") }
            .Where(l => l.Usd > 0m && remaining <= l.Usd)
            .OrderByDescending(l => l.Usd)
            .ToList();

    public async Task<AiCreditGuardState> GetStateAsync(CancellationToken ct)
    {
        var ttl = TimeSpan.FromSeconds(Math.Max(5, Options.CacheSeconds));
        lock (CacheGate)
        {
            if (Cached is { } hit && clock.GetUtcNow() - CachedAt < ttl) return hit;
        }

        AiCreditGuardState state;
        try
        {
            state = await ComputeStateAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A read error keeps the last state this process computed, so a guard that was blocking stays blocking. With none
            // on record the error reaches the caller as before: BlocksAsync fails open, the plan transform surfaces it.
            AiCreditGuardState? last;
            lock (CacheGate) last = LastKnown;
            if (last is null) throw;
            logger.LogWarning("Credit guard state could not be read ({ErrorType}); using the state computed at {CheckedAt}.",
                ex.GetType().Name, last.CheckedAt);
            // The reused state keeps its own check time, so its age keeps growing while reads fail. Once it passes the reading age
            // limit and the owner chose 'unverified' for old readings, it is treated as unverified (fail closed), as a fresh read would.
            // LastKnown itself is left as it was: the next successful read replaces it with the real state.
            var reused = last;
            // The reading was already (last.ConsoleAgeHours) old when that state was computed, so its age now is that plus the time since.
            var readingAge = (last.ConsoleAgeHours ?? 0d) + (clock.GetUtcNow() - last.CheckedAt).TotalHours;
            if (Options.ConsoleMaxAgeHours > 0 && readingAge >= Options.ConsoleMaxAgeHours && Options.StaleMeansUnverified
                && last.GrantId is not null && last.Mode is AiCreditGuardMode.None or AiCreditGuardMode.Demoted)
            {
                reused = last with { Mode = AiCreditGuardMode.Unverified, Active = true, ConsoleStale = true, ConsoleAgeHours = readingAge };
            }
            lock (CacheGate)
            {
                Cached = reused;
                CachedAt = clock.GetUtcNow();
            }
            return reused;
        }

        lock (CacheGate)
        {
            Cached = state;
            CachedAt = clock.GetUtcNow();
            LastKnown = state;
        }
        return state;
    }

    public async Task<bool> BlocksAsync(string providerCode, CancellationToken ct)
    {
        if (!OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardAllFeatures.Value
            || !string.Equals(providerCode, Options.ProviderCode, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return (await GetStateAsync(ct)).Mode is AiCreditGuardMode.Skipped or AiCreditGuardMode.Unverified;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable guard never switches a feature off; the API's own credit error still fails over.
            logger.LogWarning(ex, "Credit guard state could not be read for {Provider}; the call goes ahead.", providerCode);
            return false;
        }
    }

    /// <summary>Drops the cached snapshot (used after an admin edits grants).</summary>
    internal static void InvalidateCache()
    {
        lock (CacheGate) Cached = null;
    }

    private async Task<AiCreditGuardState> ComputeStateAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var o = Options;
        // Only API credits drive the guard: Cloud Session Credits are a separate balance and must never make the
        // paid API look funded (owner directive 2026-10-15).
        var balance = await AiCreditCalculator.LatestAsync(db, o.ProviderCode, now, ct);
        if (balance is null)
        {
            // No verifiable balance: fail over safely instead of assuming the API is free (owner directive 2026-10-15).
            var unverifiedMode = o.GuardUnverifiedCredit ? AiCreditGuardMode.Unverified : AiCreditGuardMode.None;
            return new AiCreditGuardState(unverifiedMode != AiCreditGuardMode.None, unverifiedMode, o.ProviderCode,
                null, 0m, 0m, 0m, o.ReserveUsd, o.FloorUsd, null, now);
        }

        // The one canonical calculator (AiCreditCalculator): model-aware and cache-aware (AiUsageLedger), counted only
        // inside this grant's own window, so an overlapping older grant can never count the same call twice and the guard,
        // the admin balance and the daily report always show the same figure.
        var state = StateOf(balance, now);
        if (!balance.Window.Expired)
        {
            await EvaluateAlertsAsync(balance.Grant, state.SpentUsd, state.RemainingUsd, ct);
            if (state.ConsoleStale) await EvaluateStaleAlertAsync(balance.Grant, state, ct);
        }

        return state;
    }

    /// <summary>
    /// Stale-balance alert: one admin notification per whole 24-hour bucket of age since the balance was last verified; a fresh
    /// Console reading starts a new count. It notifies only: whether routing changes is the separate stale-action setting.
    /// </summary>
    private async Task EvaluateStaleAlertAsync(AiCreditGrant grant, AiCreditGuardState state, CancellationToken ct)
    {
        try
        {
            var age = state.ConsoleAgeHours ?? 0d;
            var bucket = (int)Math.Floor(age / 24d);
            var verifiedAt = state.Basis == AiCreditBasis.ConsoleAnchored && state.ConsoleBalanceAt is { } at ? at : grant.CreatedAt;
            // The key names the reading itself (grant prefix + its instant in whole seconds, 14 characters), so a new reading
            // opens a new set of buckets.
            var key = $"{grant.Id[..Math.Min(4, grant.Id.Length)]}{verifiedAt.ToUnixTimeSeconds()}";
            if (!await InsertAlertIfNewAsync(StaleAlertScope, key, bucket, ct)) return;
            var message = $"STALE BALANCE: the Anthropic API credit was last verified {verifiedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC "
                + $"({age:0} h ago, limit {Options.ConsoleMaxAgeHours} h; "
                + $"{(state.Basis == AiCreditBasis.ConsoleAnchored ? "Console reading" : "grant entry, no Console reading anchors the balance")}). "
                + "Read the balance in the Claude Console and record it on AI Pipelines > Credit grants. "
                + (Options.StaleMeansUnverified
                    ? "Until then the paid API is left out of AI runs. "
                    : "Routing is unchanged. ")
                + "Nothing was purchased.";
            logger.LogWarning("Credit guard stale-balance alert fired for grant {GrantId}: verified {AgeHours:0} h ago.", grant.Id, age);
            if (notifications is not null)
            {
                await notifications.CreateForAdminsAsync(
                    NotificationEventKey.AdminAiBudgetAlert,
                    StaleAlertScope,
                    grant.Id,
                    $"{verifiedAt.ToUnixTimeSeconds()}-{bucket}",
                    new Dictionary<string, object?>
                    {
                        ["scope"] = StaleAlertScope,
                        ["periodKey"] = grant.Id,
                        ["message"] = message,
                        ["occupancyUsd"] = state.RemainingUsd,
                        ["limitUsd"] = state.ReserveUsd,
                    },
                    ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Credit-guard stale-balance alert evaluation failed for grant {GrantId}; alerts are best-effort.", grant.Id);
        }
    }

    /// <summary>One indexed pass, then the same deduplicated ladder the budget alerts use:
    /// an AiBudgetAlerts row per (scope, grant, threshold) plus one admin notification per new row.</summary>
    private async Task EvaluateAlertsAsync(AiCreditGrant grant, decimal spent, decimal remaining, CancellationToken ct)
    {
        await EvaluateRemainingAlertsAsync(grant, remaining, ct);
        try
        {
            if (grant.GrantUsd <= 0m) return;
            var pct = decimal.Round(spent / grant.GrantUsd * 100m, 2, MidpointRounding.AwayFromZero);
            foreach (var threshold in Options.AlertLadderPct)
            {
                if (pct < threshold) continue;
                var inserted = await InsertAlertIfNewAsync(grant.Id, threshold, ct);
                if (!inserted) continue;
                logger.LogWarning(
                    "Promotional credit {Pct}% threshold fired for grant {GrantId} (spent {Spent} of {Grant} USD).",
                    threshold, grant.Id, spent, grant.GrantUsd);
                if (notifications is not null)
                {
                    await notifications.CreateForAdminsAsync(
                        NotificationEventKey.AdminAiBudgetAlert,
                        AlertScope,
                        grant.Id,
                        $"{threshold}",
                        new Dictionary<string, object?>
                        {
                            ["scope"] = AlertScope,
                            ["periodKey"] = grant.Id,
                            ["thresholdPct"] = threshold,
                            ["occupancyUsd"] = spent,
                            ["limitUsd"] = grant.GrantUsd,
                        },
                        ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Credit-guard alert evaluation failed for grant {GrantId}; alerts are best-effort.", grant.Id);
        }
    }

    /// <summary>
    /// Remaining-dollar alerts (early warning and urgent), fired once per grant and level from the reconciled active grant
    /// only. They notify the admins and nothing else: no purchase, no auto-reload and no routing change happens here — the
    /// guard's own approved reserve/floor fallback is unchanged, and any other switch to the subscription is the owner's call.
    /// The threshold is stored in cents in the alert row's <c>ThresholdPct</c> column under its own scope.
    /// </summary>
    private async Task EvaluateRemainingAlertsAsync(AiCreditGrant grant, decimal remaining, CancellationToken ct)
    {
        try
        {
            var early = (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardAlertEarlyUsd.Value;
            var urgent = (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardAlertUrgentUsd.Value;
            foreach (var (usd, label) in AlertLevelsReached(remaining, early, urgent))
            {
                var cents = (int)Math.Round(usd * 100m, MidpointRounding.AwayFromZero);
                if (!await InsertAlertIfNewAsync(RemainingAlertScope, grant.Id, cents, ct)) continue;
                var message = $"{label}: the Anthropic API credit has ${remaining:0.00} left (alert level ${usd:0.##}). "
                    + $"Grant {grant.Id}{(grant.ConsoleBalanceUsd is null ? ", ledger estimate (not Console-confirmed)" : ", anchored on the Console reading")}. "
                    + "Nothing was purchased and auto-reload stays off; confirm the Console balance and decide whether to switch grading to the subscription.";
                logger.LogWarning("Credit guard remaining-balance alert {Label} fired for grant {GrantId}: {Remaining} USD left.", label, grant.Id, remaining);
                if (notifications is not null)
                {
                    await notifications.CreateForAdminsAsync(
                        NotificationEventKey.AdminAiBudgetAlert,
                        RemainingAlertScope,
                        grant.Id,
                        $"{cents}",
                        new Dictionary<string, object?>
                        {
                            ["scope"] = RemainingAlertScope,
                            ["periodKey"] = grant.Id,
                            ["message"] = message,
                            ["occupancyUsd"] = remaining,
                            ["limitUsd"] = usd,
                        },
                        ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Credit-guard remaining-balance alert evaluation failed for grant {GrantId}; alerts are best-effort.", grant.Id);
        }
    }

    private Task<bool> InsertAlertIfNewAsync(string grantId, int thresholdPct, CancellationToken ct)
        => InsertAlertIfNewAsync(AlertScope, grantId, thresholdPct, ct);

    private async Task<bool> InsertAlertIfNewAsync(string scope, string grantId, int thresholdPct, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var periodKey = grantId.Length > AlertKeyMax ? grantId[..AlertKeyMax] : grantId;
        var affected = await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "AiBudgetAlerts"
                ("Id", "Scope", "PeriodKey", "ThresholdPct", "FiredAt")
            VALUES
                ({0}, {1}, {2}, {3}, NOW())
            ON CONFLICT ("Scope", "PeriodKey", "ThresholdPct") DO NOTHING
            """,
            id, scope, periodKey, thresholdPct);
        if (affected > 0) return true;
        if (affected == 0) return false;
        return !await db.AiBudgetAlerts.AsNoTracking()
            .AnyAsync(a => a.Scope == scope && a.PeriodKey == periodKey && a.ThresholdPct == thresholdPct, ct);
    }

    /// <summary>True when a Claude Max subscription hop is placed before the guarded API hop in the plan.</summary>
    internal static bool MaxPrecedesApi(AiPipelinePlan plan, string apiProviderCode)
    {
        var seenMax = false;
        foreach (var hop in plan.Hops)
        {
            if (string.Equals(hop.Provider, apiProviderCode, StringComparison.OrdinalIgnoreCase)) return seenMax;
            if (SubscriptionAccountGroups.GroupOf(hop.Provider) == SubscriptionAccountGroups.ClaudeMax) seenMax = true;
        }

        return false;
    }

    public async Task<AiPipelinePlan> ApplyAsync(AiPipelinePlan plan, ILogger runLogger, CancellationToken ct)
    {
        if (!AiPipelineStageKeys.IsGrading(plan.StageKey) && !AiPipelineStageKeys.IsReviewer(plan.StageKey)) return plan;
        var state = await GetStateAsync(ct);
        return Transform(plan, state, Options.ProviderCode, Options.PromoteProviderCode, runLogger);
    }

    /// <summary>The pure plan transformation behind <see cref="ApplyAsync"/>: what one run's hop order becomes under a guard state.
    /// Shared by the runtime guard and the credit scenario self-check, so a scenario is proven through the code that runs.</summary>
    internal static AiPipelinePlan Transform(
        AiPipelinePlan plan, AiCreditGuardState state, string apiProviderCode, string promoteProviderCode, ILogger runLogger)
    {
        var grading = AiPipelineStageKeys.IsGrading(plan.StageKey);
        var reviewer = AiPipelineStageKeys.IsReviewer(plan.StageKey);
        if (!grading && !reviewer) return plan;
        if (state.Mode == AiCreditGuardMode.None) return plan;

        var o = (ProviderCode: apiProviderCode, PromoteProviderCode: promoteProviderCode);

        // Skipped (credit at/below the floor, or the grant expired) and Unverified (no grant recorded, so the balance cannot be
        // confirmed): the paid API hop is left OUT of the run, wherever it sits and even behind Max (owner acceptance of 15 Dec 2026:
        // never enable chargeable usage while credit is exhausted or unverified). It returns by itself the moment a grant with
        // usable credit is recorded, because this guard re-reads the grant on every run; nothing is written to the saved order.
        if (state.Mode is AiCreditGuardMode.Skipped or AiCreditGuardMode.Unverified)
        {
            var kept = plan.Hops.Where(h => !string.Equals(h.Provider, o.ProviderCode, StringComparison.OrdinalIgnoreCase)).ToList();
            if (kept.Count == plan.Hops.Count) return plan;
            var reason = state.Mode == AiCreditGuardMode.Unverified
                ? $"{o.ProviderCode}: API credit not verified (credit guard)"
                : state.GrantExpiresAt is { } exp && exp <= state.CheckedAt
                    ? $"{o.ProviderCode}: API credit expired (credit guard)"
                    : $"{o.ProviderCode}: API credit exhausted (credit guard)";
            runLogger.LogWarning(
                "Credit guard: API credit {Mode} (remaining {Remaining} USD) — {Provider} hops left out of {Stage} this run.",
                state.Mode, state.RemainingUsd, o.ProviderCode, plan.StageKey);
            return plan with
            {
                Hops = kept,
                Skipped = [.. plan.Skipped, reason],
            };
        }

        // A reviewer stage is never reordered: its API hop is only the last-resort fallback after the Codex seats, so the reserve
        // (Demoted) leaves it where the saved order put it; only the drop above applies to it.
        if (reviewer) return plan;

        // The permanent order (owner directive 2026-10-15) is the paid Anthropic API FIRST, then the Claude Max pool,
        // then Gemini — so this guard ACTS on the grading stages by design: it demotes the API hop behind Max and
        // drops it once the monthly credit runs low or cannot be verified, so an exhausted credit can never cause unexpected
        // paid spending. The demotion stands down only when a Max hop already precedes the API hop (an earlier demotion,
        // or a deliberate admin reorder), so it never fights a saved order that already puts Max first.
        if (MaxPrecedesApi(plan, o.ProviderCode)) return plan;

        // Demoted: move the API hop behind the last Max hop, keeping every other hop in saved order.
        var apiHops = plan.Hops.Where(h => string.Equals(h.Provider, o.ProviderCode, StringComparison.OrdinalIgnoreCase)).ToList();
        if (apiHops.Count == 0) return plan;
        var hasPromote = false;
        foreach (var hop in plan.Hops)
        {
            if (string.Equals(hop.Provider, o.PromoteProviderCode, StringComparison.OrdinalIgnoreCase)) hasPromote = true;
        }
        if (!hasPromote) return plan; // nothing to demote behind; the saved order stands

        var without = plan.Hops.Where(h => !apiHops.Contains(h)).ToList();
        var insertAt = 0;
        for (var i = 0; i < without.Count; i++)
        {
            if (string.Equals(without[i].Provider, o.PromoteProviderCode, StringComparison.OrdinalIgnoreCase)) insertAt = i + 1;
        }
        var result = without.GetRange(0, insertAt);
        result.AddRange(apiHops);
        result.AddRange(without.Skip(insertAt));
        runLogger.LogWarning(
            "Credit guard: API credit at/below the reserve (remaining {Remaining} USD) — {Provider} demoted behind {Promote} for {Stage} this run.",
            state.RemainingUsd, o.ProviderCode, o.PromoteProviderCode, plan.StageKey);
        return result.SequenceEqual(plan.Hops) ? plan : plan with { Hops = result };
    }
}
