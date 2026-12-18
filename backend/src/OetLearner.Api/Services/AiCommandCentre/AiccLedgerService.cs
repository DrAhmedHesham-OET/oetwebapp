using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccLedgerRow(
    string Key, int Calls, long InputUnits, long OutputUnits, long CachedUnits, double AudioSeconds,
    decimal EstimatedCostUsd, decimal? ActualChargeUsd, int Failures, int Retries, double AverageLatencyMs,
    // Per call: the charge the provider reported, else the platform's estimate. The same figure the dollar caps and a job's "spent so far" add up.
    decimal CostUsd = 0m);

public sealed record AiccLedgerReport(
    string GroupBy, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<AiccLedgerRow> Rows, AiccLedgerRow Total, bool Truncated, string ReconciliationNote);

/// <summary>The per-call detail kept as JSON in <see cref="AiccLedgerEntry.DetailJson"/> (owner cost brief, 2 Dec 2026). The callers fill what only they know
/// (operation, role, cache-write tokens, start and finish, a safe failure reason, the fallback flag, the correlation id); <see cref="AiccLedgerService.RecordAsync"/>
/// adds the asset id, the billing account label and the funding source. Never a key, never a provider's raw error body.</summary>
public sealed record AiccLedgerDetail(
    string? Operation = null, string? Role = null, string? AssetId = null, long CacheWriteTokens = 0, int OcrPages = 0,
    DateTimeOffset? StartedAt = null, DateTimeOffset? FinishedAt = null, string? BillingAccount = null, string? Funding = null,
    string? Outcome = null, string? FailureReason = null, bool FallbackServed = false, string? RequestedModel = null, string? CorrelationId = null,
    // Sent as an Anthropic Message Batch (about half price, answered within 24 h); the provider's stop reason (end_turn, max_tokens, ...); and why a call asked to run
    // as a batch ran normally instead (for example another provider than the anthropic API row).
    bool Batch = false, string? StopReason = null, string? BatchNote = null,
    // A-01 (owner brief 5 Dec 2026): the provider the caller asked for when another one served the call, the kind of credential that was used (platform_api_key,
    // subscription_account or no_key_found; never the key) and why a fallback served it.
    string? RequestedProvider = null, string? Credential = null, string? FallbackReason = null)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a stored detail. A row written before the column existed, or an unreadable value, reads as "nothing recorded".</summary>
    public static AiccLedgerDetail Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AiccLedgerDetail();
        try
        {
            return JsonSerializer.Deserialize<AiccLedgerDetail>(json, Options) ?? new AiccLedgerDetail();
        }
        catch (JsonException)
        {
            return new AiccLedgerDetail();
        }
    }

    /// <summary>A failure reason the platform writes itself. A provider's own error text is never copied here: it can echo part of a request or a key.</summary>
    public static string SafeFailureReason(Exception ex, bool timedOut)
    {
        if (timedOut) return "The provider did not answer within the time limit.";
        if (ex is HttpRequestException http && http.StatusCode is { } status) return "The provider answered HTTP " + (int)status + " (" + status + ").";
        return "The call failed (" + ex.GetType().Name + ").";
    }
}

/// <summary>One physical call with every recorded field, for the per-call list and the CSV export.</summary>
public sealed record AiccLedgerCall(
    string Id, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, string? JobId, string? StepId, string? StepName, string? ReviewRunId,
    string? AgentId, string? AssetId, string? AssetVersionId, string Kind, string Operation, string? ReviewerRole, string Provider, string? Model, string? RequestedModel,
    string? ReasoningEffort, long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, long OcrPages, double AudioSeconds, int Retries, int LatencyMs,
    decimal EstimatedCostUsd, decimal? ActualChargeUsd, string BillingAccount, string Funding, string Outcome, string? ErrorCode, string? FailureReason, bool FallbackServed,
    string? CorrelationId, string? UsageRecordId, string? ActorId, bool Batch = false, string? StopReason = null, string? BatchNote = null,
    string? RequestedProvider = null, string? Credential = null, string? FallbackReason = null);

public sealed record AiccLedgerCallPage(DateTimeOffset From, DateTimeOffset To, int Total, int Skip, int Take, IReadOnlyList<AiccLedgerCall> Items);

/// <summary>One provider on a route of several (the live grading order) and the funding gate's reading of it. <c>Why</c> is null when the provider may serve a paid run,
/// otherwise one clause saying what keeps it out (6 Dec 2026 QA: a route is read provider by provider, never as one invented label).</summary>
public sealed record AiccRouteHop(string Provider, string Funding, string? Why);

/// <summary>The Command Centre's own per-call ledger (spec section 12): one logical entry per generation / review / audio call, with
/// the job, step, provider, the model the provider reported, reasoning setting, units, retries, latency, status and cost. The
/// gateway's <c>AiUsageRecord</c> stays the source of truth for the bill; this ledger adds the job, asset and reviewer attribution.</summary>
public interface IAiccLedgerService
{
    Task<AiccLedgerEntry> RecordAsync(AiccLedgerEntry entry, CancellationToken ct);
    Task<decimal> SumJobCostAsync(string jobId, CancellationToken ct);
    Task<decimal> SumRunCostAsync(string reviewRunId, CancellationToken ct);
    Task<AiccLedgerReport> ReportAsync(DateTimeOffset since, DateTimeOffset until, string groupBy, CancellationToken ct);

    /// <summary>One page of the calls in a range, newest first, each with every recorded field.</summary>
    Task<AiccLedgerCallPage> CallsAsync(DateTimeOffset since, DateTimeOffset until, int skip, int take, CancellationToken ct);

    /// <summary>Streams every call in a range as CSV (oldest first), in batches, so a long range never sits in memory.</summary>
    Task WriteCsvAsync(Stream output, DateTimeOffset since, DateTimeOffset until, CancellationToken ct);

    /// <summary>The label of the account a provider row bills: the row code plus the first 12 hex characters of the SHA-256 of its key (never the key), and the
    /// platform's best reading of what funds it (api_credit, cash, subscription or unverified).</summary>
    Task<(string Label, string Funding)> BillingAccountAsync(string providerCode, CancellationToken ct);

    /// <summary>A-01 (owner brief 5 Dec 2026): refuses, before anything is sent, a paid call on a provider whose funding is not verified API credit (no grant on
    /// record, a spent or expired grant, or a subscription account) unless the owner authorised that provider. Does nothing while the switch is off.</summary>
    Task EnsureFundedAsync(string providerCode, CancellationToken ct);

    /// <summary>The same gate for a route of several providers: each distinct provider on it is read on its own, so a caller can run only on those that pass. Reads only.</summary>
    Task<IReadOnlyList<AiccRouteHop>> CheckRouteAsync(IEnumerable<string> providerCodes, CancellationToken ct);
}

public sealed class AiccLedgerService(LearnerDbContext db, IAiProviderRegistry registry) : IAiccLedgerService
{
    public static readonly string[] GroupKeys =
        ["day", "month", "provider", "model", "agent", "asset", "job", "step", "job_step", "kind", "operation", "funding", "account", "user", "reviewer"];

    public const string FundingApiCredit = "api_credit";
    public const string FundingCash = "cash";
    public const string FundingSubscription = "subscription";
    public const string FundingUnverified = "unverified";
    public const string FingerprintUnavailable = "fingerprint unavailable";

    /// <summary>Safety bound for one report; the report says so when it was reached.</summary>
    private const int MaxRows = 20_000;
    private const int CsvBatch = 1_000;

    /// <summary>A reviewer run makes several calls in a row: the account label and funding reading of one provider row are reused for a minute.</summary>
    private static readonly ConcurrentDictionary<string, (DateTimeOffset At, string Label, string Funding)> Accounts = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AiccLedgerEntry> RecordAsync(AiccLedgerEntry entry, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entry.Id)) entry.Id = Guid.NewGuid().ToString("N");
        if (entry.CreatedAt == default) entry.CreatedAt = DateTimeOffset.UtcNow;
        try
        {
            entry.DetailJson = await CompleteDetailAsync(entry, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The detail is extra: a problem reading the provider row or the credit ledger must never lose the ledger row of a paid call.
            entry.DetailJson ??= new AiccLedgerDetail(Operation: entry.Kind, Outcome: entry.Status, Funding: FundingUnverified).ToJson();
        }

        db.AiccLedgerEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    private async Task<string> CompleteDetailAsync(AiccLedgerEntry entry, CancellationToken ct)
    {
        var detail = AiccLedgerDetail.Parse(entry.DetailJson);
        var assetId = detail.AssetId;
        if (assetId is null && entry.AssetVersionId is { } versionId)
            assetId = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => v.AssetId).FirstOrDefaultAsync(ct);
        var account = await BillingAccountAsync(entry.Provider, ct);
        return (detail with
        {
            Operation = detail.Operation ?? entry.Kind,
            AssetId = assetId,
            OcrPages = entry.Kind == "ocr" && detail.OcrPages == 0 ? (int)Math.Min(int.MaxValue, entry.InputUnits) : detail.OcrPages,
            StartedAt = detail.StartedAt ?? entry.CreatedAt.AddMilliseconds(-entry.LatencyMs),
            FinishedAt = detail.FinishedAt ?? entry.CreatedAt,
            BillingAccount = account.Label,
            Funding = account.Funding,
            Credential = CredentialOf(account.Label, account.Funding),
            Outcome = detail.Outcome ?? entry.Status,
            CorrelationId = detail.CorrelationId ?? entry.JobId ?? entry.ReviewRunId ?? entry.Id,
        }).ToJson();
    }

    /// <summary>The kind of credential a call used, from the account label (never the key itself).</summary>
    public static string CredentialOf(string label, string funding)
        => funding == FundingSubscription ? "subscription_account"
            : label.EndsWith(FingerprintUnavailable, StringComparison.Ordinal) ? "no_key_found"
            : "platform_api_key";

    /// <summary>The refusal text of <see cref="EnsureFundedAsync"/>, or null when the call may run. Pure, so the self-check can run it.</summary>
    public static string? FundingRefusal(string providerCode, string funding, bool required, IReadOnlyList<string> authorised)
    {
        if (!required || funding == FundingApiCredit) return null;
        var code = (providerCode ?? "").Trim();
        if (authorised.Any(a => string.Equals(a.Trim(), code, StringComparison.OrdinalIgnoreCase))) return null;
        return "Paused before anything was sent: the provider '" + code + "' is not verified as funded by API credit (" + FundingReason(funding) + "). Record its API credit grant, "
               + "or add it to 'Providers authorised without verified API credit' (aicc.billing.authorised_providers) on the Tunables page if you accept this funding. Nothing was charged.";
    }

    /// <summary>Why a funding class is not verified API credit, in plain words. Pure.</summary>
    public static string FundingReason(string funding) => funding switch
    {
        FundingCash => "its recorded API credit is spent or expired, so the call would be paid API usage",
        FundingSubscription => "it is a subscription account, which is used only where the owner has confirmed the vendor permits it",
        _ => "no API credit grant is recorded for it, so the platform cannot tell what would pay for the call",
    };

    /// <summary>One provider of a route: null when it may serve a paid run (verified API credit, or authorised by the owner by its own code), else "provider: reason". Pure.</summary>
    public static string? RouteWhy(string providerCode, string funding, bool required, IReadOnlyList<string> authorised)
        => FundingRefusal(providerCode, funding, required, authorised) is null ? null : providerCode + ": " + FundingReason(funding);

    public async Task EnsureFundedAsync(string providerCode, CancellationToken ct)
    {
        if (!Tunables.AiccRequireVerifiedFunding.Value) return;
        var (_, funding) = await BillingAccountAsync(providerCode, ct);
        if (FundingRefusal(providerCode, funding, true, Tunables.AiccFundingAuthorisedProviders.Value) is { } refusal)
            throw ApiException.Conflict("aicc_funding_unverified", refusal);
    }

    public async Task<IReadOnlyList<AiccRouteHop>> CheckRouteAsync(IEnumerable<string> providerCodes, CancellationToken ct)
    {
        var required = Tunables.AiccRequireVerifiedFunding.Value;
        var authorised = Tunables.AiccFundingAuthorisedProviders.Value;
        var hops = new List<AiccRouteHop>();
        foreach (var code in providerCodes.Select(c => (c ?? "").Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (_, funding) = await BillingAccountAsync(code, ct);
            hops.Add(new AiccRouteHop(code, funding, RouteWhy(code, funding, required, authorised)));
        }

        return hops;
    }

    public async Task<(string Label, string Funding)> BillingAccountAsync(string providerCode, CancellationToken ct)
    {
        var code = (providerCode ?? "").Trim();
        var now = DateTimeOffset.UtcNow;
        if (Accounts.TryGetValue(code, out var cached) && now - cached.At < TimeSpan.FromMinutes(1)) return (cached.Label, cached.Funding);

        string label;
        string funding;
        if (SubscriptionAccountGroups.GroupOf(code) is not null)
        {
            // A subscription sidecar row holds a marker, not an API key: there is nothing to fingerprint and no per-call charge.
            label = code + " / subscription account (no API key)";
            funding = FundingSubscription;
        }
        else
        {
            // The decrypted key is used only to compute its fingerprint here; it is never stored, logged or returned.
            var key = await registry.GetPlatformKeyAsync(code, ct);
            label = code + " / " + (string.IsNullOrEmpty(key) ? FingerprintUnavailable : "key " + AiccHash.Sha256Hex(key)[..12]);
            funding = await FundingOfAsync(code, now, ct);
        }

        Accounts[code] = (now, label, funding);
        return (label, funding);
    }

    /// <summary>The platform's reading of what pays for an API provider's calls, from the credit grants an admin entered (the same rule the pipeline credit guard uses):
    /// a grant with credit left = api_credit, a spent or expired grant = cash, no grant on record = unverified. The provider's own billing console decides the truth.</summary>
    private async Task<string> FundingOfAsync(string code, DateTimeOffset now, CancellationToken ct)
    {
        // The same canonical calculator as the credit guard and the admin balance.
        var balance = await AiCreditCalculator.LatestAsync(db, code, now, ct);
        if (balance is null) return FundingUnverified;
        if (balance.Window.Expired) return FundingCash;
        if (!string.Equals(code, Tunables.AiCreditGuardProviderCode.Value, StringComparison.OrdinalIgnoreCase))
            return balance.RemainingUsd > 0 ? FundingApiCredit : FundingCash;

        // The guarded API provider: the same decision the grading guard makes (credit floor, expiry, stale-balance rule), so this label
        // never says "api credit" for a balance the guard has already stopped using. "Any dollar left" was the old, looser test.
        return AiCreditGuard.StateOf(balance, now).Mode switch
        {
            AiCreditGuardMode.Skipped => FundingCash,
            AiCreditGuardMode.Unverified => FundingUnverified,
            _ => FundingApiCredit,
        };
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
        (since, until) = Range(since, until);

        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.CreatedAt >= since && l.CreatedAt <= until)
            .OrderBy(l => l.CreatedAt)
            .Take(MaxRows + 1)
            .ToListAsync(ct);
        var truncated = rows.Count > MaxRows;
        if (truncated) rows = rows.Take(MaxRows).ToList();

        Dictionary<string, string>? reviewerRoles = null;
        if (groupBy == "reviewer") reviewerRoles = await ReviewerRolesAsync(rows, ct);
        Dictionary<string, string>? stepNames = null;
        if (groupBy is "step" or "job_step") stepNames = await StepNamesAsync(rows, ct);
        var details = groupBy is "operation" or "funding" or "account" or "reviewer"
            ? rows.ToDictionary(r => r.Id, r => AiccLedgerDetail.Parse(r.DetailJson), StringComparer.Ordinal)
            : null;

        string StepOf(AiccLedgerEntry l) => l.StepId is null ? "(no step)" : stepNames!.GetValueOrDefault(l.StepId, "(step removed)");

        string KeyOf(AiccLedgerEntry l) => groupBy switch
        {
            "day" => l.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "month" => l.CreatedAt.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            "provider" => l.Provider,
            "model" => l.Model ?? "(unreported)",
            "agent" => l.AgentId ?? "(none)",
            "asset" => l.AssetVersionId ?? "(none)",
            "job" => l.JobId ?? "(none)",
            "step" => StepOf(l),
            // The job id, a separator the screen splits on, then the step: the per-step breakdown of each job.
            "job_step" => (l.JobId ?? "(none)") + " | " + StepOf(l),
            "kind" => l.Kind,
            "operation" => details![l.Id].Operation ?? l.Kind,
            "funding" => details![l.Id].Funding ?? "(not recorded)",
            "account" => details![l.Id].BillingAccount ?? l.Provider + " / (not recorded)",
            "user" => l.ActorId ?? "(system)",
            _ => details![l.Id].Role is { } recorded && l.Kind == "review" ? recorded
                : reviewerRoles is not null && reviewerRoles.TryGetValue(l.Id, out var role) ? role : "(not a reviewer call)",
        };

        var grouped = rows.GroupBy(KeyOf, StringComparer.Ordinal)
            .Select(g => Summarise(g.Key, g.ToList()))
            .OrderBy(r => r.Key, StringComparer.Ordinal)
            .ToList();

        return new AiccLedgerReport(groupBy, since, until, grouped, Summarise("total", rows), truncated,
            "Estimated cost is the platform's calculation. Actual charge is shown only where a provider reported one. " +
            "Reconcile the totals against each provider's own dashboard statement; a chat or app subscription is never API usage.");
    }

    public async Task<AiccLedgerCallPage> CallsAsync(DateTimeOffset since, DateTimeOffset until, int skip, int take, CancellationToken ct)
    {
        (since, until) = Range(since, until);
        var offset = Math.Max(0, skip);
        var size = Math.Clamp(take, 1, 200);
        var query = db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since && l.CreatedAt <= until);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id).Skip(offset).Take(size).ToListAsync(ct);
        return new AiccLedgerCallPage(since, until, total, offset, size, await ToCallsAsync(rows, ct));
    }

    public async Task WriteCsvAsync(Stream output, DateTimeOffset since, DateTimeOffset until, CancellationToken ct)
    {
        (since, until) = Range(since, until);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false), 16 * 1024, leaveOpen: true);
        await writer.WriteLineAsync(string.Join(",", CsvColumns));
        for (var done = 0; ; done += CsvBatch)
        {
            var rows = await db.AiccLedgerEntries.AsNoTracking()
                .Where(l => l.CreatedAt >= since && l.CreatedAt <= until)
                .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
                .Skip(done).Take(CsvBatch)
                .ToListAsync(ct);
            foreach (var call in await ToCallsAsync(rows, ct)) await writer.WriteLineAsync(CsvLine(call));
            await writer.FlushAsync();
            if (rows.Count < CsvBatch) break;
        }
    }

    // internals

    private static (DateTimeOffset Since, DateTimeOffset Until) Range(DateTimeOffset since, DateTimeOffset until)
    {
        if (until < since) throw ApiException.Validation("aicc_range_invalid", "The end of the range is before its start.");
        // Npgsql accepts only UTC offsets for timestamptz.
        return (since.ToUniversalTime(), until.ToUniversalTime());
    }

    private async Task<Dictionary<string, string>> ReviewerRolesAsync(List<AiccLedgerEntry> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.Kind == "review").Select(r => r.Id).ToList();
        if (ids.Count == 0) return new Dictionary<string, string>(StringComparer.Ordinal);
        return await db.AiccReviewerInputSnapshots.AsNoTracking()
            .Where(s => s.LedgerEntryId != null && ids.Contains(s.LedgerEntryId))
            .ToDictionaryAsync(s => s.LedgerEntryId!, s => s.Role, ct);
    }

    private async Task<Dictionary<string, string>> StepNamesAsync(List<AiccLedgerEntry> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.StepId != null).Select(r => r.StepId!).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, string>(StringComparer.Ordinal);
        var steps = await db.AiccJobSteps.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Ordinal, s.Name }).ToListAsync(ct);
        return steps.ToDictionary(s => s.Id, s => s.Ordinal.ToString(CultureInfo.InvariantCulture) + ". " + s.Name, StringComparer.Ordinal);
    }

    private async Task<IReadOnlyList<AiccLedgerCall>> ToCallsAsync(List<AiccLedgerEntry> rows, CancellationToken ct)
    {
        var steps = await StepNamesAsync(rows, ct);
        var roles = await ReviewerRolesAsync(rows, ct);
        return rows.Select(l =>
        {
            var d = AiccLedgerDetail.Parse(l.DetailJson);
            var ocr = l.Kind == "ocr";
            var role = d.Role ?? (roles.TryGetValue(l.Id, out var snapshotRole) ? snapshotRole : null);
            return new AiccLedgerCall(
                l.Id, l.CreatedAt, d.StartedAt, d.FinishedAt, l.JobId, l.StepId, l.StepId is null ? null : steps.GetValueOrDefault(l.StepId), l.ReviewRunId,
                l.AgentId, d.AssetId, l.AssetVersionId, l.Kind, d.Operation ?? l.Kind, role, l.Provider, l.Model, d.RequestedModel,
                l.ReasoningEffort, ocr ? 0 : l.InputUnits, l.OutputUnits, l.CachedUnits, d.CacheWriteTokens, ocr ? Math.Max(d.OcrPages, l.InputUnits) : d.OcrPages,
                l.AudioSeconds, l.Retries, l.LatencyMs, l.EstimatedCostUsd, l.ActualChargeUsd,
                d.BillingAccount ?? l.Provider + " / (not recorded)", d.Funding ?? "(not recorded)", d.Outcome ?? l.Status, l.ErrorCode, d.FailureReason, d.FallbackServed,
                d.CorrelationId, l.UsageRecordId, l.ActorId, d.Batch, d.StopReason, d.BatchNote, d.RequestedProvider, d.Credential, d.FallbackReason);
        }).ToList();
    }

    private static readonly string[] CsvColumns =
    [
        "id", "created_at_utc", "started_at_utc", "finished_at_utc", "job_id", "step_id", "step_name", "review_run_id", "agent_id", "asset_id", "asset_version_id",
        "kind", "operation", "reviewer_role", "provider", "model", "requested_model", "reasoning_effort", "input_tokens", "output_tokens", "cache_read_tokens",
        "cache_write_tokens", "ocr_pages", "audio_seconds", "retries", "latency_ms", "estimated_cost_usd", "actual_charge_usd", "billing_account", "funding_source",
        "outcome", "error_code", "failure_reason", "fallback_served", "correlation_id", "usage_record_id", "actor_id", "batch", "stop_reason", "batch_note",
        "requested_provider", "credential_type", "fallback_reason",
    ];

    private static string CsvLine(AiccLedgerCall c)
    {
        var inv = CultureInfo.InvariantCulture;
        string Time(DateTimeOffset? t) => t is null ? "" : t.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", inv);
        return string.Join(",",
            Cell(c.Id), Time(c.CreatedAt), Time(c.StartedAt), Time(c.FinishedAt), Cell(c.JobId), Cell(c.StepId), Cell(c.StepName), Cell(c.ReviewRunId), Cell(c.AgentId),
            Cell(c.AssetId), Cell(c.AssetVersionId), Cell(c.Kind), Cell(c.Operation), Cell(c.ReviewerRole), Cell(c.Provider), Cell(c.Model), Cell(c.RequestedModel),
            Cell(c.ReasoningEffort), c.InputTokens.ToString(inv), c.OutputTokens.ToString(inv), c.CacheReadTokens.ToString(inv), c.CacheWriteTokens.ToString(inv),
            c.OcrPages.ToString(inv), c.AudioSeconds.ToString("0.###", inv), c.Retries.ToString(inv), c.LatencyMs.ToString(inv), c.EstimatedCostUsd.ToString("0.######", inv),
            c.ActualChargeUsd is null ? "" : c.ActualChargeUsd.Value.ToString("0.######", inv), Cell(c.BillingAccount), Cell(c.Funding), Cell(c.Outcome), Cell(c.ErrorCode),
            Cell(c.FailureReason), c.FallbackServed ? "yes" : "no", Cell(c.CorrelationId), Cell(c.UsageRecordId), Cell(c.ActorId),
            c.Batch ? "yes" : "no", Cell(c.StopReason), Cell(c.BatchNote), Cell(c.RequestedProvider), Cell(c.Credential), Cell(c.FallbackReason));
    }

    /// <summary>One CSV text cell. A value that a spreadsheet would read as a formula (it starts with = + - @, a tab or a carriage return) gets a leading single quote,
    /// so it stays text.</summary>
    private static string Cell(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r')) v = "'" + v;
        return v.IndexOfAny(['"', ',', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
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
            items.Count == 0 ? 0 : items.Average(i => (double)i.LatencyMs),
            items.Sum(i => i.ActualChargeUsd ?? i.EstimatedCostUsd));
    }
}
