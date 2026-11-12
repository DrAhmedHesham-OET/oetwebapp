using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccLedgerRow(
    string Key, int Calls, long InputUnits, long OutputUnits, long CachedUnits, double AudioSeconds,
    decimal EstimatedCostUsd, decimal? ActualChargeUsd, int Failures, int Retries, double AverageLatencyMs);

public sealed record AiccLedgerReport(
    string GroupBy, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<AiccLedgerRow> Rows, AiccLedgerRow Total, bool Truncated, string ReconciliationNote);

/// <summary>The Command Centre's own per-call ledger (spec section 12): one logical entry per generation / review / audio call, with
/// the job, step, provider, the model the provider reported, reasoning setting, units, retries, latency, status and cost. The
/// gateway's <c>AiUsageRecord</c> stays the source of truth for the bill; this ledger adds the job, asset and reviewer attribution.</summary>
public interface IAiccLedgerService
{
    Task<AiccLedgerEntry> RecordAsync(AiccLedgerEntry entry, CancellationToken ct);
    Task<decimal> SumJobCostAsync(string jobId, CancellationToken ct);
    Task<decimal> SumRunCostAsync(string reviewRunId, CancellationToken ct);
    Task<AiccLedgerReport> ReportAsync(DateTimeOffset since, DateTimeOffset until, string groupBy, CancellationToken ct);
}

public sealed class AiccLedgerService(LearnerDbContext db) : IAiccLedgerService
{
    public static readonly string[] GroupKeys = ["day", "provider", "model", "agent", "asset", "job", "kind", "user", "reviewer"];

    /// <summary>Safety bound for one report; the report says so when it was reached.</summary>
    private const int MaxRows = 20_000;

    public async Task<AiccLedgerEntry> RecordAsync(AiccLedgerEntry entry, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entry.Id)) entry.Id = Guid.NewGuid().ToString("N");
        if (entry.CreatedAt == default) entry.CreatedAt = DateTimeOffset.UtcNow;
        db.AiccLedgerEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<decimal> SumJobCostAsync(string jobId, CancellationToken ct)
    {
        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.JobId == jobId)
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);
        // The provider's own charge wins over the estimate whenever it was reported.
        return rows.Sum(r => r.ActualChargeUsd ?? r.EstimatedCostUsd);
    }

    public async Task<decimal> SumRunCostAsync(string reviewRunId, CancellationToken ct)
    {
        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.ReviewRunId == reviewRunId)
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);
        return rows.Sum(r => r.ActualChargeUsd ?? r.EstimatedCostUsd);
    }

    public async Task<AiccLedgerReport> ReportAsync(DateTimeOffset since, DateTimeOffset until, string groupBy, CancellationToken ct)
    {
        if (!GroupKeys.Contains(groupBy, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_group_invalid", $"Group by one of: {string.Join(", ", GroupKeys)}.");
        if (until < since) throw ApiException.Validation("aicc_range_invalid", "The end of the range is before its start.");
        // Npgsql accepts only UTC offsets for timestamptz.
        since = since.ToUniversalTime();
        until = until.ToUniversalTime();

        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.CreatedAt >= since && l.CreatedAt <= until)
            .OrderBy(l => l.CreatedAt)
            .Take(MaxRows + 1)
            .ToListAsync(ct);
        var truncated = rows.Count > MaxRows;
        if (truncated) rows = rows.Take(MaxRows).ToList();

        Dictionary<string, string>? reviewerRoles = null;
        if (groupBy == "reviewer")
        {
            var ids = rows.Select(r => r.Id).ToList();
            reviewerRoles = await db.AiccReviewerInputSnapshots.AsNoTracking()
                .Where(s => s.LedgerEntryId != null && ids.Contains(s.LedgerEntryId))
                .ToDictionaryAsync(s => s.LedgerEntryId!, s => s.Role, ct);
        }

        string KeyOf(AiccLedgerEntry l) => groupBy switch
        {
            "day" => l.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            "provider" => l.Provider,
            "model" => l.Model ?? "(unreported)",
            "agent" => l.AgentId ?? "(none)",
            "asset" => l.AssetVersionId ?? "(none)",
            "job" => l.JobId ?? "(none)",
            "kind" => l.Kind,
            "user" => l.ActorId ?? "(system)",
            _ => reviewerRoles is not null && reviewerRoles.TryGetValue(l.Id, out var role) ? role : "(not a reviewer call)",
        };

        var grouped = rows.GroupBy(KeyOf, StringComparer.Ordinal)
            .Select(g => Summarise(g.Key, g.ToList()))
            .OrderBy(r => r.Key, StringComparer.Ordinal)
            .ToList();

        return new AiccLedgerReport(groupBy, since, until, grouped, Summarise("total", rows), truncated,
            "Estimated cost is the platform's calculation. Actual charge is shown only where a provider reported one. " +
            "Reconcile the totals against each provider's own dashboard statement; a chat or app subscription is never API usage.");
    }

    private static AiccLedgerRow Summarise(string key, List<AiccLedgerEntry> items)
    {
        var withActual = items.Where(i => i.ActualChargeUsd.HasValue).ToList();
        return new AiccLedgerRow(
            key,
            items.Count,
            items.Sum(i => i.InputUnits),
            items.Sum(i => i.OutputUnits),
            items.Sum(i => i.CachedUnits),
            items.Sum(i => i.AudioSeconds),
            items.Sum(i => i.EstimatedCostUsd),
            withActual.Count == 0 ? null : withActual.Sum(i => i.ActualChargeUsd!.Value),
            items.Count(i => i.Status != "ok"),
            items.Sum(i => i.Retries),
            items.Count == 0 ? 0 : items.Average(i => (double)i.LatencyMs));
    }
}
