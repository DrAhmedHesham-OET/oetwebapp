using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiPipeline;

public sealed record AiCreditAuditWindow(
    string GrantId, string ProviderCode, decimal GrantUsd, DateTimeOffset StartsAt, DateTimeOffset? WindowEnd,
    bool Live, bool Superseded, bool Expired, decimal SpentUsd, decimal CoveredUsd, decimal UncoveredUsd,
    decimal RemainingUsd, decimal ForfeitedUsd, string Basis, decimal? ConsoleBalanceUsd, DateTimeOffset? ConsoleBalanceAt,
    decimal? ConsoleDeltaUsd, string? Organization, string? Project, string? ConsoleGrantRef);

public sealed record AiCreditAuditOverlap(
    string ProviderCode, decimal PreviousMethodConsumedUsd, decimal CanonicalConsumedUsd, decimal DoubleCountedUsd,
    decimal PreviousMethodRemainingUsd, decimal CanonicalRemainingUsd, string Explanation);

public sealed record AiCreditAuditDay(string Day, string Workflow, string ActorType, long Calls, long Failures, long Retries, decimal Usd);

/// <summary><paramref name="UsageIds"/> are the first 25 usage-row ids of the job (the rest are counted in <c>Calls</c>).</summary>
public sealed record AiCreditAuditJob(
    string JobKey, string Workflow, string ActorType, long Calls, long Failures, long Retries,
    DateTimeOffset FirstAt, DateTimeOffset LastAt, decimal Usd, bool RepeatedPrompt, IReadOnlyList<string> UsageIds);

/// <summary>Totals per model and credential source (platform key, BYOK, none): the "model / key totals" the audit asks for.</summary>
public sealed record AiCreditAuditModelTotal(string Model, string KeySource, long Calls, long Failures, long Retries, decimal Usd);

/// <summary>
/// One recorded call of the guarded provider, with the credit the ledger shows before and after it and the guard mode those figures imply
/// (the real <see cref="AiCreditGuard.Decide"/> at the live reserve and floor). Ids, instants, feature codes and dollars only: no learner,
/// prompt or key. <c>Reviewer</c> calls carry the matching reviewer run (by time) and whether it recorded a paid-API fallback.
/// </summary>
public sealed record AiCreditAuditCall(
    string Id, DateTimeOffset CreatedAt, string FeatureCode, string Outcome, string KeySource, bool? ProviderInvoked,
    decimal PricedUsd, string? GrantId, string Basis, decimal? RemainingBeforeUsd, decimal? RemainingAfterUsd,
    string ImpliedModeBefore, string ImpliedModeAfter, bool Reviewer,
    string? ReviewerRunId, bool? ReviewerRunUsedApiFallback, string? ReviewerRunFallbackReason, int ReviewerRunMatches);

/// <summary>One Console reading as the audit log recorded it: when it was saved, what it said and what the grant carried just before.</summary>
public sealed record AiCreditAuditReading(
    string GrantId, DateTimeOffset RecordedAt, decimal? BalanceUsd, DateTimeOffset? ReadAt,
    decimal? BeforeBalanceUsd, DateTimeOffset? BeforeReadAt);

public sealed record AiCreditAuditCallEvidence(
    decimal ReserveUsd, decimal FloorUsd, long CallsTotal, long CallsShown,
    IReadOnlyList<AiCreditAuditCall> Calls, IReadOnlyList<AiCreditAuditReading> Readings, IReadOnlyList<string> Notes);

public sealed record AiCreditAuditReport(
    DateTimeOffset AsOf, string ProviderCode, DateTimeOffset From, DateTimeOffset To, string KeyFingerprint,
    IReadOnlyList<AiCreditAuditWindow> Windows, IReadOnlyList<AiCreditAuditOverlap> Overlap,
    IReadOnlyList<AiCreditAuditDay> DailyMatrix, IReadOnlyList<AiCreditAuditJob> TopJobs,
    decimal PeriodStoredEstimateUsd, long PeriodCalls, long TruncatedAt,
    IReadOnlyList<AiCreditAuditModelTotal> ByModelAndKey, IReadOnlyList<string> Notes,
    // Only with calls=true: the per-call list and the reading history behind it.
    AiCreditAuditCallEvidence? CallEvidence = null);

/// <summary>
/// Read-only evidence for the Anthropic credit audit (10 Dec 2026): the canonical grant windows, how much the previous
/// per-grant method double-counted, a day x workflow x actor-type cost matrix and the 20 most expensive jobs, built only
/// from the platform's own usage rows. It never writes, never calls a provider and never exposes a student, a prompt or a
/// key (only a masked fingerprint). It cannot know what the provider billed: the Console export stays an owner step.
/// </summary>
public static class AiCreditAudit
{
    private const int RowCap = 200_000;

    /// <summary>The newest calls listed with <c>calls=true</c>; the running balance is still built from every call in the period.</summary>
    private const int CallsShownCap = 5_000;

    public static async Task<AiCreditAuditReport> BuildAsync(
        LearnerDbContext db, OetLearner.Api.Services.Rulebook.IAiProviderRegistry? registry,
        string providerCode, DateTimeOffset from, DateTimeOffset to, DateTimeOffset asOf, CancellationToken ct,
        bool includeCalls = false)
    {
        var balances = (await AiCreditCalculator.ComputeAsync(db, AiCreditGrantKinds.ApiCredit, asOf, ct))
            .Where(b => string.Equals(b.Grant.ProviderCode, providerCode, StringComparison.OrdinalIgnoreCase))
            .OrderBy(b => b.Window.Start)
            .ToList();

        var windows = balances.Select(b => new AiCreditAuditWindow(
            b.Grant.Id, b.Grant.ProviderCode, b.Grant.GrantUsd, b.Grant.StartsAt, b.Window.End,
            b.Window.Current && !b.Window.Expired, b.Window.Superseded, b.Window.Expired,
            b.SpentUsd, b.CoveredUsd, b.UncoveredUsd, b.RemainingUsd, b.ForfeitedUsd, b.Basis,
            b.ConsoleBalanceUsd, b.ConsoleBalanceAt, b.ConsoleDeltaUsd,
            b.Grant.ConsoleOrganization, b.Grant.ConsoleProject, b.Grant.ConsoleGrantRef)).ToList();

        // What the previous method reported: every not-yet-expired grant summed priced usage from its own start with no upper bound.
        var previousConsumed = 0m;
        var previousAllocated = 0m;
        foreach (var b in balances.Where(b => b.Grant.ExpiresAt is null || b.Grant.ExpiresAt > asOf))
        {
            previousConsumed += await AiUsageLedger.SpendUsdAsync(db, b.Grant.ProviderCode, b.Grant.StartsAt, null, ct);
            previousAllocated += b.Grant.GrantUsd;
        }

        var live = balances.Where(b => b.Window.Current && !b.Window.Expired).ToList();
        var canonicalConsumed = live.Sum(b => b.SpentUsd);
        var canonicalRemaining = live.Sum(b => b.RemainingUsd);
        var overlap = new List<AiCreditAuditOverlap>
        {
            new(providerCode, Math.Round(previousConsumed, 4), Math.Round(canonicalConsumed, 4),
                Math.Round(previousConsumed - canonicalConsumed, 4),
                Math.Round(previousAllocated - previousConsumed, 4), Math.Round(canonicalRemaining, 4),
                "Previous method: every unexpired grant summed priced usage from its own start with no upper bound, so usage inside "
                + "two overlapping grants counted twice. Canonical: each usage row belongs to exactly one grant window."),
        };

        // Usage rows of this provider in the period; the stored per-call estimate is used (the ledger's re-pricing is per group).
        var rows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.ProviderId == providerCode && r.CreatedAt >= from && r.CreatedAt < to)
            .OrderBy(r => r.CreatedAt)
            .Select(r => new
            {
                r.Id, r.UserId, r.FeatureCode, r.OperationId, r.UserPromptHash, r.CreatedAt, r.Outcome, r.RetryCount,
                r.Model, r.KeySource,
                Usd = r.CalculatedCostUsd ?? r.CostEstimateUsd,
            })
            .Take(RowCap + 1)
            .ToListAsync(ct);
        var truncated = rows.Count > RowCap ? RowCap : 0;
        if (truncated > 0) rows.RemoveAt(rows.Count - 1);

        var classified = rows.Select(r => new
        {
            r.Id, r.FeatureCode, r.OperationId, r.UserPromptHash, r.CreatedAt, r.RetryCount, r.Usd,
            Model = r.Model ?? "(none)",
            Key = r.KeySource.ToString(),
            Failed = r.Outcome != AiCallOutcome.Success,
            Workflow = AiUsageStageBuckets.For(r.FeatureCode),
            Actor = ActorType(r.UserId, r.FeatureCode),
        }).ToList();

        var daily = classified
            .GroupBy(r => (Day: r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd"), r.Workflow, r.Actor))
            .Select(g => new AiCreditAuditDay(g.Key.Day, g.Key.Workflow, g.Key.Actor, g.Count(), g.Count(x => x.Failed),
                g.Sum(x => (long)x.RetryCount), Math.Round(g.Sum(x => x.Usd), 4)))
            .OrderBy(d => d.Day, StringComparer.Ordinal).ThenByDescending(d => d.Usd)
            .ToList();

        // A job is a control-plane operation; calls without one are grouped by identical prompt hash (a repeated request), else alone.
        var promptCounts = classified.Where(r => r.UserPromptHash != null)
            .GroupBy(r => r.UserPromptHash!).ToDictionary(g => g.Key, g => g.Count());
        var jobs = classified
            .GroupBy(r => r.OperationId is { Length: > 0 } op ? "op:" + op
                : r.UserPromptHash is { Length: > 0 } h ? "prompt:" + h[..Math.Min(12, h.Length)] : "row:" + r.Id)
            .Select(g =>
            {
                var first = g.First();
                var repeated = first.UserPromptHash is { } ph && promptCounts.GetValueOrDefault(ph) > 1;
                return new AiCreditAuditJob(g.Key, first.Workflow, first.Actor, g.Count(), g.Count(x => x.Failed),
                    g.Sum(x => (long)x.RetryCount), g.Min(x => x.CreatedAt), g.Max(x => x.CreatedAt),
                    Math.Round(g.Sum(x => x.Usd), 4), repeated, g.Take(25).Select(x => x.Id.ToString()).ToList());
            })
            .OrderByDescending(j => j.Usd).Take(20).ToList();

        var byModel = classified
            .GroupBy(r => (r.Model, r.Key))
            .Select(g => new AiCreditAuditModelTotal(g.Key.Model, g.Key.Key, g.Count(), g.Count(x => x.Failed),
                g.Sum(x => (long)x.RetryCount), Math.Round(g.Sum(x => x.Usd), 4)))
            .OrderByDescending(m => m.Usd)
            .ToList();

        var fingerprint = await AiCreditCalculator.KeyFingerprintAsync(registry, providerCode, ct) ?? "Unknown";
        return new AiCreditAuditReport(asOf, providerCode, from, to, fingerprint, windows, overlap, daily, jobs,
            Math.Round(classified.Sum(r => r.Usd), 4), classified.Count, truncated, byModel,
            [
                "Built only from the platform's own usage rows (stored per-call estimates). It is not a provider invoice and cannot see another API key, project or organization.",
                "Actor type is derived from the feature code and whether a user id is present: 'system_or_worker' = no user, 'admin_feature' = an admin/Command Centre feature code, 'user_request' = a request made for a user (candidate or staff are not distinguishable from usage rows). Do not label a charge beyond what the job key and feature code prove.",
                "Reconciling against the Console 'Spend this month' needs the Console usage export by key, model and UTC hour; that export is an owner step and is not available to the platform.",
            ],
            includeCalls ? await BuildCallsAsync(db, providerCode, balances, from, to, ct) : null);
    }

    private sealed record ReadingPoint(DateTimeOffset EffectiveFrom, decimal BalanceUsd, DateTimeOffset ReadAt);

    /// <summary>
    /// The per-call evidence behind the credit guard: for every recorded call of the provider in the period, what the ledger shows before and
    /// after it (an anchoring Console reading minus the usage since it, else the grant minus usage inside its window) and the guard mode the
    /// real <see cref="AiCreditGuard.Decide"/> gives those figures at the live reserve and floor. It reads rows and audit events only.
    /// </summary>
    private static async Task<AiCreditAuditCallEvidence> BuildCallsAsync(
        LearnerDbContext db, string providerCode, IReadOnlyList<AiCreditBalance> balances,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var options = new AiPipelineCreditGuardOptions();
        var windows = balances.Select(b => b.Window).OrderBy(w => w.Start).ToList();
        var (history, timelines) = await ReadingsAsync(db, balances, ct);

        var raw = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.ProviderId == providerCode && r.CreatedAt >= from && r.CreatedAt < to)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new
            {
                r.Id, r.CreatedAt, r.FeatureCode, r.Model, r.Outcome, r.KeySource, r.ProviderInvoked,
                r.PromptTokens, r.CompletionTokens, r.CacheWriteTokens, r.CacheReadTokens,
                r.CalculatedCostUsd, r.CostEstimateUsd, r.BilledTokenClass, r.RetryCount,
            })
            .Take(RowCap + 1)
            .ToListAsync(ct);
        var truncated = raw.Count > RowCap;
        if (truncated) raw.RemoveAt(raw.Count - 1);

        // The call's price is the ledger's own per-call pricing, so the running balance matches the guard's.
        var rows = raw.Select(r => (Row: r, Usd: AiUsageGroup.OfRecord(new AiUsageRecord
        {
            ProviderId = providerCode, FeatureCode = r.FeatureCode, Model = r.Model, Outcome = r.Outcome,
            PromptTokens = r.PromptTokens, CompletionTokens = r.CompletionTokens,
            CacheWriteTokens = r.CacheWriteTokens, CacheReadTokens = r.CacheReadTokens,
            CalculatedCostUsd = r.CalculatedCostUsd, CostEstimateUsd = r.CostEstimateUsd,
            BilledTokenClass = r.BilledTokenClass, RetryCount = r.RetryCount,
        }).PricedUsd)).ToList();

        var times = rows.Select(x => x.Row.CreatedAt).ToArray();
        var cumulative = new decimal[rows.Count];
        var running = 0m;
        for (var i = 0; i < rows.Count; i++) cumulative[i] = running += rows[i].Usd;

        int FirstAtOrAfter(DateTimeOffset at)
        {
            int lo = 0, hi = times.Length;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (times[mid] < at) lo = mid + 1; else hi = mid;
            }

            return lo;
        }

        // Priced usage from an instant up to and including loaded row i. Rows before 'from' are not loaded: the ledger answers for them.
        var baselines = new Dictionary<DateTimeOffset, decimal>();
        async Task<decimal> SpendThroughAsync(DateTimeOffset anchor, int i)
        {
            var baseline = 0m;
            if (anchor < from && !baselines.TryGetValue(anchor, out baseline))
            {
                baseline = await AiUsageLedger.SpendUsdAsync(db, providerCode, anchor, from, ct);
                baselines[anchor] = baseline;
            }

            var j = FirstAtOrAfter(anchor);
            return baseline + (j > i ? 0m : cumulative[i] - (j > 0 ? cumulative[j - 1] : 0m));
        }

        // Reviewer runs overlapping the period, to match a reviewer call to its run by time.
        var reviewerRuns = rows.Any(x => AiPipelineStageKeys.IsReviewer(x.Row.FeatureCode))
            ? await db.AiReviewerRuns.AsNoTracking()
                .Where(r => r.CompletedAt >= from.AddMinutes(-1) && r.StartedAt < to.AddMinutes(1))
                .Select(r => new { r.Id, r.AssessmentType, r.UsedApiFallback, r.FallbackReason, r.StartedAt, r.CompletedAt })
                .Take(RowCap)
                .ToListAsync(ct)
            : null;
        var slack = TimeSpan.FromSeconds(5);

        var calls = new List<AiCreditAuditCall>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var (r, usd) = rows[i];
            var t = r.CreatedAt;
            var w = windows.LastOrDefault(x => x.Start <= t);
            string? grantId = null;
            var basis = "none";
            decimal? before = null, after = null;
            var modeBefore = AiCreditGuardMode.Unverified;
            var modeAfter = AiCreditGuardMode.Unverified;
            if (w is not null)
            {
                grantId = w.Grant.Id;
                if (w.End is { } end && t >= end)
                {
                    // The window ended by expiry before this call and no newer grant had started: the guard skips an expired grant.
                    var expired = new AiCreditWindow(w.Grant, w.Start, w.End, w.Superseded, true, false);
                    (_, modeBefore) = ModeAt(expired, false, w.Grant.GrantUsd, 0m, options);
                    modeAfter = modeBefore;
                    before = after = 0m;
                }
                else
                {
                    // The reading the grant carried when this call ran, if it anchors this window at that instant.
                    var point = timelines.GetValueOrDefault(w.Grant.Id)?.LastOrDefault(p => p.EffectiveFrom <= t);
                    var anchored = point is not null && point.ReadAt >= w.Start && (w.End is null || point.ReadAt < w.End) && point.ReadAt <= t;
                    var baseUsd = anchored ? point!.BalanceUsd : w.Grant.GrantUsd;
                    var spentAfter = await SpendThroughAsync(anchored ? point!.ReadAt : w.Start, i);
                    var live = new AiCreditWindow(w.Grant, w.Start, w.End, w.Superseded, false, true);
                    (before, modeBefore) = ModeAt(live, anchored, baseUsd, spentAfter - usd, options);
                    (after, modeAfter) = ModeAt(live, anchored, baseUsd, spentAfter, options);
                    basis = anchored ? AiCreditBasis.ConsoleAnchored : AiCreditBasis.LedgerEstimate;
                }
            }

            var reviewer = AiPipelineStageKeys.IsReviewer(r.FeatureCode);
            string? runId = null, runReason = null;
            bool? runFallback = null;
            var matches = 0;
            if (reviewer && reviewerRuns is not null)
            {
                var type = r.FeatureCode == AiPipelineStageKeys.WritingReview ? AiReviewerRunTypes.Writing : AiReviewerRunTypes.Speaking;
                var hits = reviewerRuns
                    .Where(x => x.AssessmentType == type && x.StartedAt - slack <= t && t <= x.CompletedAt + slack)
                    .OrderBy(x => Math.Abs((t - x.StartedAt).TotalSeconds))
                    .ToList();
                matches = hits.Count;
                if (hits.Count > 0)
                {
                    runId = hits[0].Id;
                    runFallback = hits[0].UsedApiFallback;
                    runReason = hits[0].FallbackReason;
                }
            }

            calls.Add(new AiCreditAuditCall(
                r.Id, t, r.FeatureCode, r.Outcome.ToString(), r.KeySource.ToString(), r.ProviderInvoked,
                Math.Round(usd, 4), grantId, basis,
                before is { } b0 ? Math.Round(b0, 4) : null, after is { } a0 ? Math.Round(a0, 4) : null,
                modeBefore.ToString().ToLowerInvariant(), modeAfter.ToString().ToLowerInvariant(),
                reviewer, runId, runFallback, runReason, matches));
        }

        var shown = calls.Count > CallsShownCap ? calls.GetRange(calls.Count - CallsShownCap, CallsShownCap) : calls;
        var notes = new List<string>
        {
            "Remaining is rebuilt for each call from the grant windows as they are now, the Console readings as the audit log recorded them (a reading entered with the grant is taken from the first later reading's 'before') and the priced usage rows. A window correction made after a call is not replayed, and the guard's own balance cache (ai.credit_guard_cache_seconds, default 60) can make it act on a slightly older figure.",
            "ImpliedModeBefore is the real guard decision (AiCreditGuard.Decide) for the balance before the call, at today's reserve and floor; ImpliedModeAfter is the same for the balance after it. The stale-reading rule is not replayed. 'unverified' = no grant had started; an expired window is 'skipped'.",
            "The reviewer stages are never reordered by the guard. A reviewer call whose mode before is 'none' or 'demoted' was allowed by the saved reviewer policy; only 'skipped' or 'unverified' before the call means the guard should have left the paid API out. Whether a call predates the guard change is a deploy-time question this report does not answer: compare CreatedAt with the release times.",
            "A reviewer call is matched to its reviewer run by time (5 second slack); ReviewerRunMatches above 1 means several runs overlapped and the first, nearest start is shown.",
        };
        if (truncated) notes.Add($"The period holds more than {RowCap} calls: only the first {RowCap} are listed and priced.");
        if (calls.Count > shown.Count) notes.Add($"Only the newest {shown.Count} of {calls.Count} calls are listed; the running balance used all of them.");
        return new AiCreditAuditCallEvidence(options.ReserveUsd, options.FloorUsd, calls.Count, shown.Count, shown, history, notes);
    }

    /// <summary>The guard's own decision for a priced balance at one instant: remaining credit and the mode, with credit never below zero.</summary>
    private static (decimal Remaining, AiCreditGuardMode Mode) ModeAt(
        AiCreditWindow window, bool anchored, decimal baseUsd, decimal spentUsd, AiPipelineCreditGuardOptions options)
    {
        var balance = new AiCreditBalance(window, window.Start, spentUsd, 0m, 0m, Math.Max(0m, baseUsd - spentUsd), 0m,
            anchored ? AiCreditBasis.ConsoleAnchored : AiCreditBasis.LedgerEstimate, null, null, null);
        var (remaining, mode) = AiCreditGuard.Decide(balance, options.ReserveUsd, options.FloorUsd);
        return (Math.Max(0m, remaining), mode);
    }

    /// <summary>
    /// Every Console reading saved on these grants (from the audit log, oldest first) and, per grant, the readings it carried over time:
    /// the one it held before its first recorded reading (entered with the grant), then each saved reading from the moment it was saved.
    /// </summary>
    private static async Task<(List<AiCreditAuditReading> History, Dictionary<string, List<ReadingPoint>> Timelines)> ReadingsAsync(
        LearnerDbContext db, IReadOnlyList<AiCreditBalance> balances, CancellationToken ct)
    {
        var grantIds = balances.Select(b => b.Grant.Id).ToList();
        var events = await db.AuditEvents.AsNoTracking()
            .Where(e => e.Action == "AiCreditGrantConsoleReading" && e.ResourceId != null && grantIds.Contains(e.ResourceId))
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.ResourceId, e.OccurredAt, e.Details })
            .Take(500)
            .ToListAsync(ct);
        // The newest 500 are kept (the timeline needs the latest readings); put them back oldest first.
        events.Reverse();

        var history = new List<AiCreditAuditReading>();
        foreach (var e in events)
        {
            if (string.IsNullOrWhiteSpace(e.Details)) continue;
            try
            {
                using var doc = JsonDocument.Parse(e.Details);
                var before = Prop(doc.RootElement, "before");
                history.Add(new AiCreditAuditReading(
                    e.ResourceId!, e.OccurredAt,
                    Dec(Prop(doc.RootElement, "balanceUsd")), Time(Prop(doc.RootElement, "readAt")),
                    before is { } bf ? Dec(Prop(bf, "consoleBalanceUsd")) : null,
                    before is { } bt ? Time(Prop(bt, "consoleBalanceAt")) : null));
            }
            catch (JsonException)
            {
                // An unreadable detail payload is skipped: the history is evidence only and never drives the guard.
            }
        }

        var timelines = new Dictionary<string, List<ReadingPoint>>();
        foreach (var b in balances)
        {
            var g = b.Grant;
            var mine = history.Where(h => h.GrantId == g.Id).ToList();
            var points = new List<ReadingPoint>();
            (decimal? Balance, DateTimeOffset? At) initial = mine.Count > 0
                ? (mine[0].BeforeBalanceUsd, mine[0].BeforeReadAt)
                : (g.ConsoleBalanceUsd, g.ConsoleBalanceAt);
            if (initial.Balance is { } ib && initial.At is { } ia) points.Add(new ReadingPoint(g.CreatedAt, ib, ia));
            foreach (var h in mine)
                if (h.BalanceUsd is { } hb && h.ReadAt is { } ha) points.Add(new ReadingPoint(h.RecordedAt, hb, ha));
            timelines[g.Id] = points;
        }

        return (history, timelines);
    }

    private static JsonElement? Prop(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    private static decimal? Dec(JsonElement? e)
        => e is { ValueKind: JsonValueKind.Number } n && n.TryGetDecimal(out var d) ? d : null;

    private static DateTimeOffset? Time(JsonElement? e)
        => e is { ValueKind: JsonValueKind.String } s && s.TryGetDateTimeOffset(out var t) ? t : null;

    private static string ActorType(string? userId, string featureCode)
    {
        var f = featureCode ?? string.Empty;
        if (f.StartsWith("admin.", StringComparison.OrdinalIgnoreCase) || f.StartsWith("aicc", StringComparison.OrdinalIgnoreCase)
            || f.Contains(".admin", StringComparison.OrdinalIgnoreCase)) return "admin_feature";
        return string.IsNullOrEmpty(userId) ? "system_or_worker" : "user_request";
    }
}
