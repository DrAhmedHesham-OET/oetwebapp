using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>How a balance was derived. The Console figure is the only provider-confirmed number we can hold.</summary>
public static class AiCreditBasis
{
    /// <summary>Grant minus the platform's own priced usage (an estimate, never provider-verified).</summary>
    public const string LedgerEstimate = "ledger_estimate";

    /// <summary>An operator-entered Claude Console balance, minus the ledger's usage since that reading.</summary>
    public const string ConsoleAnchored = "console_anchored";
}

/// <summary>
/// One grant's effective, mutually exclusive time window. A grant covers usage from <see cref="Start"/> up to
/// <see cref="End"/> (exclusive): the earlier of its own expiry and the start of the next grant on the same provider.
/// </summary>
public sealed record AiCreditWindow(
    AiCreditGrant Grant,
    DateTimeOffset Start,
    DateTimeOffset? End,
    bool Superseded,
    bool Expired,
    bool Current);

/// <summary>One grant window priced against the usage ledger. Every usage row falls in at most one window.</summary>
public sealed record AiCreditBalance(
    AiCreditWindow Window,
    DateTimeOffset AsOf,
    decimal SpentUsd,
    decimal CoveredUsd,
    decimal UncoveredUsd,
    decimal RemainingUsd,
    decimal ForfeitedUsd,
    string Basis,
    decimal? ConsoleBalanceUsd,
    DateTimeOffset? ConsoleBalanceAt,
    decimal? ConsoleDeltaUsd)
{
    public AiCreditGrant Grant => Window.Grant;
}

/// <summary>
/// THE one grant-and-usage calculator (Anthropic credit audit, 10 Dec 2026). The admin balance, the credit guard, the daily
/// email, PDF and CSV, the Command Centre balance and the funding label all read their numbers here, so they cannot disagree.
///
/// <para>The defect it removes: every consumer summed priced usage from each grant's own <c>StartsAt</c> with no upper
/// bound, so when a renewed grant overlapped an older one the same calls were counted against both. Here a newer grant on
/// the same provider takes over at its own start (the credit left on the older one is forfeited, never carried forward),
/// a grant never covers usage after its expiry, and spend outside every window is uncovered, payable cost.</para>
/// </summary>
public static class AiCreditCalculator
{
    /// <summary>Builds the windows of ONE provider's grants of one kind (the caller filters).</summary>
    public static List<AiCreditWindow> Windows(IEnumerable<AiCreditGrant> grants, DateTimeOffset asOf)
    {
        var ordered = grants
            .OrderBy(g => g.StartsAt)
            .ThenBy(g => g.CreatedAt)
            .ThenBy(g => g.Id, StringComparer.Ordinal)
            .ToList();
        var windows = new List<AiCreditWindow>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var g = ordered[i];
            DateTimeOffset? next = i + 1 < ordered.Count ? ordered[i + 1].StartsAt : null;
            var superseded = next is { } n && (g.ExpiresAt is null || n < g.ExpiresAt);
            DateTimeOffset? end = (g.ExpiresAt, next) switch
            {
                ({ } e, { } n2) => e < n2 ? e : n2,
                ({ } e, null) => e,
                (null, { } n3) => n3,
                _ => null,
            };
            if (end is { } e2 && e2 < g.StartsAt) end = g.StartsAt;
            var expired = !superseded && g.ExpiresAt is { } exp && exp <= asOf;
            var current = g.StartsAt <= asOf && (end is null || asOf < end);
            windows.Add(new AiCreditWindow(g, g.StartsAt, end, superseded, expired, current));
        }

        return windows;
    }

    /// <summary>Every provider's windows and balances of one grant kind as of <paramref name="asOf"/>.</summary>
    public static async Task<List<AiCreditBalance>> ComputeAsync(
        LearnerDbContext db, string kind, DateTimeOffset asOf, CancellationToken ct)
    {
        var grants = await db.AiCreditGrants.AsNoTracking().Where(g => g.Kind == kind).ToListAsync(ct);
        var result = new List<AiCreditBalance>(grants.Count);
        foreach (var byProvider in grants.GroupBy(g => g.ProviderCode, StringComparer.OrdinalIgnoreCase))
        {
            // Only API credits are consumed by tracked API usage: a Cloud Session Credit is a separate balance and is never
            // reduced by it (owner directive 2026-10-15).
            foreach (var window in Windows(byProvider, asOf))
                result.Add(await PriceAsync(db, window, asOf, kind == AiCreditGrantKinds.ApiCredit, ct));
        }

        return result;
    }

    /// <summary>A masked fingerprint of the stored production key ("key" + 12 hex of its SHA-256), never the key itself.
    /// Null when the key cannot be read, so a missing fingerprint is shown as unknown rather than invented.</summary>
    public static async Task<string?> KeyFingerprintAsync(
        OetLearner.Api.Services.Rulebook.IAiProviderRegistry? registry, string providerCode, CancellationToken ct)
    {
        if (registry is null) return null;
        try
        {
            var key = await registry.GetPlatformKeyAsync(providerCode, ct);
            return string.IsNullOrEmpty(key) ? null : "key " + OetLearner.Api.Services.AiCommandCentre.AiccHash.Sha256Hex(key)[..12];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The latest grant that has started on or before <paramref name="asOf"/> for one provider (expired or not).</summary>
    public static async Task<AiCreditBalance?> LatestAsync(
        LearnerDbContext db, string providerCode, DateTimeOffset asOf, CancellationToken ct)
    {
        var grants = await db.AiCreditGrants.AsNoTracking()
            .Where(g => g.ProviderCode == providerCode && g.Kind == AiCreditGrantKinds.ApiCredit)
            .ToListAsync(ct);
        var latest = Windows(grants, asOf).LastOrDefault(w => w.Start <= asOf);
        return latest is null ? null : await PriceAsync(db, latest, asOf, true, ct);
    }

    private static Task<AiCreditBalance> PriceAsync(
        LearnerDbContext db, AiCreditWindow w, DateTimeOffset asOf, bool consumedByUsage, CancellationToken ct)
        => PriceCoreAsync(w, asOf, consumedByUsage,
            (since, until) => AiUsageLedger.SpendUsdAsync(db, w.Grant.ProviderCode, since, until, ct));

    /// <summary>
    /// The one pricing arithmetic. <paramref name="spendBetween"/> answers "what did the platform spend between these two instants"
    /// (null = open end): production passes the usage ledger, the credit scenario self-check passes fixture rows, so a scenario is
    /// proven through exactly the code that prices real grants.
    /// </summary>
    internal static async Task<AiCreditBalance> PriceCoreAsync(
        AiCreditWindow w, DateTimeOffset asOf, bool consumedByUsage,
        Func<DateTimeOffset?, DateTimeOffset?, Task<decimal>> spendBetween)
    {
        var g = w.Grant;
        var started = w.Start <= asOf;
        var spent = consumedByUsage && started
            ? await spendBetween(w.Start, w.End)
            : 0m;
        var covered = Math.Min(spent, g.GrantUsd);
        var uncovered = Math.Max(0m, spent - g.GrantUsd);

        var remaining = Math.Max(0m, g.GrantUsd - spent);
        var basis = AiCreditBasis.LedgerEstimate;
        decimal? consoleDelta = null;
        var anchorUsable = g.ConsoleBalanceUsd is not null && g.ConsoleBalanceAt is { } at
            && at >= w.Start && (w.End is null || at < w.End) && at <= asOf;
        if (anchorUsable && consumedByUsage)
        {
            // Anchor on the provider-confirmed reading and take only the usage recorded since it.
            var since = await spendBetween(g.ConsoleBalanceAt, w.End);
            remaining = Math.Max(0m, g.ConsoleBalanceUsd!.Value - since);
            basis = AiCreditBasis.ConsoleAnchored;
            // How far the ledger-only figure sits from the Console reading, measured at the reading's own instant.
            var spentAtReading = await spendBetween(w.Start, g.ConsoleBalanceAt);
            consoleDelta = Math.Round(Math.Max(0m, g.GrantUsd - spentAtReading) - g.ConsoleBalanceUsd.Value, 4);
        }

        // Credit left on a window that is no longer the live one is forfeited, never carried into the next cycle.
        var live = w.Current && !w.Expired;
        var forfeited = live ? 0m : remaining;
        if (!live) remaining = 0m;
        return new AiCreditBalance(w, asOf, Math.Round(spent, 4), Math.Round(covered, 4), Math.Round(uncovered, 4),
            Math.Round(remaining, 4), Math.Round(forfeited, 4), basis, g.ConsoleBalanceUsd, g.ConsoleBalanceAt, consoleDelta);
    }

    /// <summary>
    /// Of <paramref name="providerCode"/>'s usage between <paramref name="start"/> and <paramref name="end"/>, how much a grant
    /// pays for. Each grant covers only the usage inside its own window, up to the credit it still had when the period began.
    /// </summary>
    public static async Task<decimal> CoveredInPeriodAsync(
        LearnerDbContext db, IEnumerable<AiCreditGrant> providerGrants, string providerCode,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var covered = 0m;
        foreach (var w in Windows(providerGrants, end))
        {
            var from = w.Start > start ? w.Start : start;
            var to = w.End is { } e && e < end ? e : end;
            if (to <= from) continue;
            var before = w.Start < start ? await AiUsageLedger.SpendUsdAsync(db, providerCode, w.Start, start, ct) : 0m;
            var available = Math.Max(0m, w.Grant.GrantUsd - before);
            if (available <= 0m) continue;
            covered += Math.Min(await AiUsageLedger.SpendUsdAsync(db, providerCode, from, to, ct), available);
        }

        return covered;
    }
}
