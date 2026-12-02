using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

public sealed record AiccPgStatementInput(string Provider, string PeriodFrom, string PeriodTo, decimal StatementUsd, string? Source, string? Explanation);

/// <summary>The stored body of a provider statement figure (an <c>AiccDocument</c> of kind <c>provider_statement</c>).</summary>
public sealed class AiccPgStatementBody
{
    public string Provider { get; set; } = "";
    public string PeriodFrom { get; set; } = "";
    public string PeriodTo { get; set; } = "";
    public decimal StatementUsd { get; set; }
    public string? Source { get; set; }
    public string? Explanation { get; set; }
    public string EnteredBy { get; set; } = "";
    public string EnteredByName { get; set; } = "";
    public DateTimeOffset EnteredAt { get; set; }
    public string? ExplainedBy { get; set; }
    public string? ExplainedByName { get; set; }
    public DateTimeOffset? ExplainedAt { get; set; }
}

public sealed record AiccPgStatementView(
    string Id, string Provider, string PeriodFrom, string PeriodTo, decimal StatementUsd, string? Source, int LedgerCalls, decimal LedgerEstimatedUsd,
    decimal? LedgerActualUsd, decimal LedgerUsd, decimal DiffUsd, double? DiffPct, bool Flagged, bool Explained, string Status, string? Explanation,
    string EnteredByName, DateTimeOffset EnteredAt, string? ExplainedByName, DateTimeOffset? ExplainedAt);

public sealed record AiccPgProviderDay(
    string Day, string Provider, int Calls, int Failures, decimal LedgerEstimatedUsd, decimal? LedgerActualUsd, decimal LedgerUsd,
    string? StatementId, decimal? StatementUsd, double? DiffPct, bool Flagged, string? Explanation);

public sealed record AiccPgReconciliationReport(
    double TolerancePct, IReadOnlyList<AiccPgStatementView> Statements, IReadOnlyList<AiccPgProviderDay> Days, bool Truncated, string Method);

/// <summary>One money line of a period: the platform's estimate, the provider's own charge where it reported one, and the figure the ledger counts (charge, else estimate).</summary>
public sealed record AiccPgMoneyLine(string Key, int Calls, decimal EstimatedUsd, decimal? ActualUsd, decimal LedgerUsd);

/// <summary>Read-only efficiency figures of one period, computed from the ledger alone. No model is called to produce them.</summary>
public sealed record AiccPgEfficiency(
    long InputTokens, long CacheReadTokens, long CacheWriteTokens, double? CacheReadSharePct,
    int GenerationJobs, decimal? AverageCostPerGenerationJobUsd, int ReviewRuns, decimal? AverageCostPerReviewRunUsd,
    int Assessments, decimal? AverageCostPerAssessmentUsd, int Retries, int FailedCalls, decimal FailedCallSpendUsd, string Note,
    AiccPgForecast? Forecast = null);

/// <summary>One operation of the monthly forecast: the expected monthly volume (a tunable) times the cost of one unit measured in the period shown.</summary>
public sealed record AiccPgForecastLine(
    string Operation, string Label, string TunableKey, int MonthlyVolume, int Measured, decimal? MeanUsd, decimal? P95Usd, decimal? ForecastMeanUsd, decimal? ForecastP95Usd);

/// <summary>The monthly forecast (owner quality audit brief, 1 Dec 2026, section 09). A forecast only: it never limits or stops anything.</summary>
public sealed record AiccPgForecast(
    IReadOnlyList<AiccPgForecastLine> Lines, decimal TotalMeanUsd, decimal TotalP95Usd, decimal MonthlyCapUsd, bool Incomplete, string Note);

/// <summary>The reconciliation of one chosen period (owner cost brief, 2 Dec 2026): ledger totals, the typed statement figure and the difference, the totals by funding
/// source and by billing account, the calls that sit under no job, and the plain statement of what the platform can and cannot know about who pays.</summary>
public sealed record AiccPgPeriodReport(
    string? Provider, string PeriodFrom, string PeriodTo, double TolerancePct, int Calls, decimal LedgerEstimatedUsd, decimal? LedgerActualUsd, decimal LedgerUsd,
    decimal? StatementUsd, decimal? StatementLedgerUsd, IReadOnlyList<string> StatementProviders, decimal? DiffUsd, double? DiffPct, bool Flagged, string StatementNote,
    IReadOnlyList<AiccPgMoneyLine> ByFunding, IReadOnlyList<AiccPgMoneyLine> ByAccount, int NoJobCalls, decimal NoJobUsd, string NoJobNote,
    IReadOnlyList<string> CurrentAccounts, AiccPgEfficiency Efficiency, bool Truncated, string BillingNote);

/// <summary>Provider billing reconciliation (spec section 12, AT-G3): the Command Centre ledger totals side by side with the figure the administrator reads off the provider's own
/// dashboard or invoice, the difference in percent, a flag above the tolerance and a written explanation. The ledger is the platform's record of its own calls; a chat or app
/// subscription is never API usage, so only API providers reconcile.</summary>
public interface IAiccPgReconciliationService
{
    Task<AiccPgReconciliationReport> ReportAsync(string? provider, int days, int take, CancellationToken ct);

    /// <summary>The reconciliation and the efficiency figures of one period (first and last UTC date, both included). Reads the ledger and the typed statements only.</summary>
    Task<AiccPgPeriodReport> PeriodAsync(string? provider, string? from, string? to, CancellationToken ct);
    Task<AiccPgStatementView> AddStatementAsync(AiccPgStatementInput input, AiccActor actor, CancellationToken ct);
    Task<AiccPgStatementView> ExplainAsync(string id, string explanation, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgReconciliationService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccLedgerService ledger) : IAiccPgReconciliationService
{
    private const int MaxLedgerRows = 100_000;
    private const int MaxStatementsLoaded = 500;
    private const int MaxAccountsNamed = 20;
    private const string NotRecorded = "(not recorded)";

    private sealed record PeriodRow(
        string Provider, string Kind, string Status, string? JobId, string? ReviewRunId, long InputUnits, long CachedUnits, int Retries,
        decimal EstimatedCostUsd, decimal? ActualChargeUsd, string? DetailJson, string? AgentId)
    {
        public decimal LedgerUsd => ActualChargeUsd ?? EstimatedCostUsd;
    }
    private static readonly Regex ProviderCode = new(@"^[a-z0-9][a-z0-9._\-]{0,63}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public const string MethodText =
        "1. Open the provider's own usage dashboard or invoice and read the cost for the same UTC dates. " +
        "2. Enter it here with the first and last date it covers (one day for a daily comparison). " +
        "3. The ledger total is the sum of the Command Centre's calls for that provider and those UTC dates (the provider's own charge when it was reported, otherwise the platform's estimate). " +
        "4. A difference above the tolerance is flagged and needs a written explanation (for example calls made outside the Command Centre on the same key, a pricing change, or late provider reporting). " +
        "A chat or app subscription is never API usage and is not reconciled here.";

    public async Task<AiccPgReconciliationReport> ReportAsync(string? provider, int days, int take, CancellationToken ct)
    {
        var tolerance = Tunables.AiccPgReconcileTolerancePct.Value;
        var providerCode = AiccPgText.Blank(provider)?.ToLowerInvariant();
        var window = Math.Clamp(days, 1, 90);
        var limit = Math.Clamp(take, 1, 200);

        var statementQuery = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgDocKinds.ProviderStatement);
        if (providerCode is not null) statementQuery = statementQuery.Where(d => d.RefId == providerCode);
        var docs = await statementQuery.OrderByDescending(d => d.UpdatedAt).Take(MaxStatementsLoaded).ToListAsync(ct);

        var views = new List<AiccPgStatementView>();
        foreach (var doc in docs.Take(limit))
            views.Add(await BuildViewAsync(doc, tolerance, ct));

        var todayStart = new DateTimeOffset(DateTimeOffset.UtcNow.Date, TimeSpan.Zero);
        var since = todayStart.AddDays(-(window - 1));
        var ledgerQuery = db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since);
        if (providerCode is not null) ledgerQuery = ledgerQuery.Where(l => l.Provider == providerCode);
        var rows = await ledgerQuery.OrderByDescending(l => l.CreatedAt).Take(MaxLedgerRows + 1)
            .Select(l => new { l.Provider, l.CreatedAt, l.Status, l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);
        var truncated = rows.Count > MaxLedgerRows;
        if (truncated) rows = rows.Take(MaxLedgerRows).ToList();

        // Single-day statements attach to their provider-and-day row.
        var singleDay = new Dictionary<string, (AiccDocument Doc, AiccPgStatementBody Body)>(StringComparer.Ordinal);
        foreach (var doc in docs)
        {
            var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgStatementBody());
            if (body.PeriodFrom == body.PeriodTo && !singleDay.ContainsKey($"{body.Provider}|{body.PeriodFrom}"))
                singleDay[$"{body.Provider}|{body.PeriodFrom}"] = (doc, body);
        }

        var dayRows = rows
            .GroupBy(r => (Provider: r.Provider, Day: r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
            .Select(g =>
            {
                var withActual = g.Where(x => x.ActualChargeUsd.HasValue).ToList();
                var estimated = g.Sum(x => x.EstimatedCostUsd);
                decimal? actual = withActual.Count == 0 ? null : withActual.Sum(x => x.ActualChargeUsd!.Value);
                var ledgerSum = g.Sum(x => x.ActualChargeUsd ?? x.EstimatedCostUsd);
                return new { g.Key.Provider, g.Key.Day, Calls = g.Count(), Failures = g.Count(x => x.Status != "ok"), Estimated = estimated, Actual = actual, Ledger = ledgerSum };
            })
            .OrderByDescending(x => x.Day, StringComparer.Ordinal)
            .ThenBy(x => x.Provider, StringComparer.Ordinal)
            .ToList();

        var dayViews = new List<AiccPgProviderDay>();
        foreach (var d in dayRows)
        {
            string? statementId = null;
            decimal? statementUsd = null;
            double? diffPct = null;
            var flagged = false;
            string? explanation = null;
            if (singleDay.TryGetValue($"{d.Provider}|{d.Day}", out var match))
            {
                var compared = Compare(match.Body.StatementUsd, d.Ledger, tolerance);
                statementId = match.Doc.Id;
                statementUsd = match.Body.StatementUsd;
                diffPct = compared.Pct;
                flagged = compared.Flagged;
                explanation = match.Body.Explanation;
            }

            dayViews.Add(new AiccPgProviderDay(d.Day, d.Provider, d.Calls, d.Failures, d.Estimated, d.Actual, d.Ledger, statementId, statementUsd, diffPct, flagged, explanation));
        }

        return new AiccPgReconciliationReport(tolerance, views, dayViews, truncated, MethodText);
    }

    public async Task<AiccPgPeriodReport> PeriodAsync(string? provider, string? from, string? to, CancellationToken ct)
    {
        var problems = new List<ApiFieldError>();
        var hasFirst = TryDate(from, out var firstDay);
        var hasLast = TryDate(to, out var lastDay);
        if (!hasFirst) problems.Add(new ApiFieldError("from", "invalid", "Enter the first date as yyyy-MM-dd."));
        if (!hasLast) problems.Add(new ApiFieldError("to", "invalid", "Enter the last date as yyyy-MM-dd."));
        if (hasFirst && hasLast)
        {
            if (lastDay < firstDay) problems.Add(new ApiFieldError("to", "invalid", "The last date is before the first date."));
            else if (lastDay.DayNumber - firstDay.DayNumber > 365) problems.Add(new ApiFieldError("to", "invalid", "A period may cover at most 366 days."));
        }

        if (problems.Count > 0) throw ApiException.Validation("aicc_period_invalid", "The period is not valid.", problems);

        var tolerance = Tunables.AiccPgReconcileTolerancePct.Value;
        var providerCode = AiccPgText.Blank(provider)?.ToLowerInvariant();
        var periodFrom = firstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var periodTo = lastDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var start = StartOf(firstDay);
        var end = StartOf(lastDay).AddDays(1);

        var query = db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= start && l.CreatedAt < end);
        if (providerCode is not null) query = query.Where(l => l.Provider == providerCode);
        var rows = await query.OrderByDescending(l => l.CreatedAt).Take(MaxLedgerRows + 1)
            .Select(l => new PeriodRow(l.Provider, l.Kind, l.Status, l.JobId, l.ReviewRunId, l.InputUnits, l.CachedUnits, l.Retries, l.EstimatedCostUsd, l.ActualChargeUsd, l.DetailJson, l.AgentId))
            .ToListAsync(ct);
        var truncated = rows.Count > MaxLedgerRows;
        if (truncated) rows = rows.Take(MaxLedgerRows).ToList();
        var items = rows.Select(r => (Row: r, Detail: AiccLedgerDetail.Parse(r.DetailJson))).ToList();
        var total = Line("total", rows);

        // The newest figure typed for a provider and exactly this period is the one compared.
        var statementQuery = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgDocKinds.ProviderStatement);
        if (providerCode is not null) statementQuery = statementQuery.Where(d => d.RefId == providerCode);
        var docs = await statementQuery.OrderByDescending(d => d.UpdatedAt).Take(MaxStatementsLoaded).ToListAsync(ct);
        var statements = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var doc in docs)
        {
            var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgStatementBody());
            if (body.PeriodFrom == periodFrom && body.PeriodTo == periodTo && !statements.ContainsKey(body.Provider))
                statements[body.Provider] = body.StatementUsd;
        }

        decimal? statementUsd = null;
        decimal? statementLedgerUsd = null;
        decimal? diffUsd = null;
        double? diffPct = null;
        var flagged = false;
        var statementProviders = statements.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        string statementNote;
        if (statements.Count == 0)
        {
            statementNote = "No statement figure has been typed for exactly " + periodFrom + " to " + periodTo
                + (providerCode is null ? "" : " for " + providerCode)
                + ". Enter the provider's own figure below with the same first and last date to see the difference.";
        }
        else
        {
            var typed = statements.Values.Sum();
            var sameProviders = rows.Where(r => statements.ContainsKey(r.Provider)).Sum(r => r.LedgerUsd);
            var compared = Compare(typed, sameProviders, tolerance);
            statementUsd = typed;
            statementLedgerUsd = sameProviders;
            diffUsd = compared.Diff;
            diffPct = compared.Pct;
            flagged = compared.Flagged;
            statementNote = "The statement figure is the newest one typed for exactly these dates for: " + string.Join(", ", statementProviders)
                + ". It is compared with the ledger total of the same provider(s) only. A positive difference means the provider billed more than this ledger recorded "
                + "(for example calls made outside the Command Centre on the same key).";
        }

        var byFunding = items.GroupBy(i => i.Detail.Funding ?? NotRecorded, StringComparer.Ordinal)
            .Select(g => Line(g.Key, g.Select(i => i.Row).ToList()))
            .OrderByDescending(l => l.LedgerUsd).ThenBy(l => l.Key, StringComparer.Ordinal).ToList();
        var byAccount = items.GroupBy(i => i.Detail.BillingAccount ?? i.Row.Provider + " / " + NotRecorded, StringComparer.Ordinal)
            .Select(g => Line(g.Key, g.Select(i => i.Row).ToList()))
            .OrderByDescending(l => l.LedgerUsd).ThenBy(l => l.Key, StringComparer.Ordinal).ToList();

        var noJob = rows.Where(r => r.JobId is null).ToList();
        var noJobReview = noJob.Where(r => r.ReviewRunId is not null).ToList();
        var noJobNote = "Calls with no job are review runs, page reads of an uploaded letter or case notes, letter assessments, Playground runs and voice previews. "
            + "They are in the day and month totals but under no job line, so job line items alone do not add up to the total. Of these, "
            + noJobReview.Count.ToString(CultureInfo.InvariantCulture) + " call(s) costing " + AiccSpend.Usd(noJobReview.Sum(r => r.LedgerUsd)) + " USD belong to review runs.";

        // The account each provider row bills NOW (row code plus key fingerprint). Reading it decrypts the key only to hash it; nothing is called.
        var currentAccounts = new List<string>();
        foreach (var code in rows.Select(r => r.Provider).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).Take(MaxAccountsNamed))
        {
            try
            {
                var account = await ledger.BillingAccountAsync(code, ct);
                currentAccounts.Add(account.Label + " (funding as the platform reads it: " + account.Funding + ")");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A provider row whose key cannot be read must not lose the whole report.
                currentAccounts.Add(code + " / " + AiccLedgerService.FingerprintUnavailable);
            }
        }

        var billingNote = (currentAccounts.Count == 0
                ? "No Command Centre call was recorded in this period."
                : "Command Centre calls in this period went through these provider rows: " + string.Join("; ", currentAccounts) + ".")
            + " The label is the provider row's code and the first 12 characters of the SHA-256 fingerprint of its key, never the key itself."
            + " Whether an Anthropic plan credit or cash pays for a call is decided in the provider's own billing console, which the platform cannot read."
            + " The funding source shown here is only the platform's reading of the credit grants an admin entered (api_credit = a grant with credit left, cash = a spent or expired grant,"
            + " unverified = no grant on record, subscription = a subscription account with no API key). Calls recorded before this release show '" + NotRecorded + "'.";

        return new AiccPgPeriodReport(
            providerCode, periodFrom, periodTo, tolerance, total.Calls, total.EstimatedUsd, total.ActualUsd, total.LedgerUsd,
            statementUsd, statementLedgerUsd, statementProviders, diffUsd, diffPct, flagged, statementNote,
            byFunding, byAccount, noJob.Count, noJob.Sum(r => r.LedgerUsd), noJobNote, currentAccounts, EfficiencyOf(items) with { Forecast = ForecastOf(items) }, truncated, billingNote);
    }

    private static AiccPgMoneyLine Line(string key, IReadOnlyCollection<PeriodRow> rows)
    {
        var withActual = rows.Where(r => r.ActualChargeUsd.HasValue).ToList();
        decimal? actual = withActual.Count == 0 ? null : withActual.Sum(r => r.ActualChargeUsd!.Value);
        return new AiccPgMoneyLine(key, rows.Count, rows.Sum(r => r.EstimatedCostUsd), actual, rows.Sum(r => r.LedgerUsd));
    }

    /// <summary>Efficiency from the ledger alone. Input, cache-read and cache-write tokens are disjoint counts, so the cache-read share is read / (input + read + write).
    /// Page reads and voice calls count pages and characters, not tokens, and are left out of the token figures.</summary>
    private static AiccPgEfficiency EfficiencyOf(List<(PeriodRow Row, AiccLedgerDetail Detail)> items)
    {
        var modelCalls = items.Where(i => i.Row.Kind != "ocr" && i.Row.Kind != "voice").ToList();
        var input = modelCalls.Sum(i => i.Row.InputUnits);
        var cacheRead = modelCalls.Sum(i => i.Row.CachedUnits);
        var cacheWrite = modelCalls.Sum(i => i.Detail.CacheWriteTokens);
        var allInput = input + cacheRead + cacheWrite;
        double? share = allInput == 0 ? null : Math.Round(cacheRead * 100d / allInput, 1);

        var jobCosts = items.Where(i => i.Row.JobId is not null).GroupBy(i => i.Row.JobId!, StringComparer.Ordinal).Select(g => g.Sum(i => i.Row.LedgerUsd)).ToList();
        var runCosts = items.Where(i => i.Row.ReviewRunId is not null).GroupBy(i => i.Row.ReviewRunId!, StringComparer.Ordinal).Select(g => g.Sum(i => i.Row.LedgerUsd)).ToList();
        // A full assessment (with case notes) is ONE ledger row per run, kind "assessment_full". A letter-only assessment is the calls that carry an
        // "assessment..." operation and share one correlation id.
        const string fullAssessment = "assessment_full";
        var assessmentCosts = items.Where(i => i.Row.Kind == fullAssessment).Select(i => i.Row.LedgerUsd)
            .Concat(items
                .Where(i => i.Row.Kind != fullAssessment && i.Detail.Operation is { } operation && operation.StartsWith("assessment", StringComparison.Ordinal)
                    && i.Detail.CorrelationId is not null)
                .GroupBy(i => i.Detail.CorrelationId!, StringComparer.Ordinal).Select(g => g.Sum(i => i.Row.LedgerUsd)))
            .ToList();
        var failed = items.Where(i => i.Row.Status != "ok").ToList();

        decimal? Average(List<decimal> costs) => costs.Count == 0 ? null : decimal.Round(costs.Sum() / costs.Count, 4);

        return new AiccPgEfficiency(
            input, cacheRead, cacheWrite, share, jobCosts.Count, Average(jobCosts), runCosts.Count, Average(runCosts), assessmentCosts.Count, Average(assessmentCosts),
            items.Sum(i => i.Row.Retries), failed.Count, failed.Sum(i => i.Row.LedgerUsd),
            "Read from the ledger only; nothing is called to produce these figures. A generation job is every job with at least one paid call in the period. "
            + "An assessment is one letter assessment run from the Writing Factory (letter-only, or full with case notes) recorded since this release; a full assessment is one "
            + "ledger line holding its estimate and, where its AI usage rows could be tied to the run, their summed cost. The token figures leave out exactly two ledger kinds: "
            + "'ocr' (page reads, which count pages) and 'voice' (voice previews, which count characters). A full assessment (kind 'assessment_full') is included but adds 0 tokens, "
            + "because its tokens are kept in the platform's AI usage records, not in this ledger. Cache-write tokens are recorded since this release, so an older period under-counts them.");
    }

    /// <summary>The monthly forecast: each expected monthly volume (tunables <c>aicc.forecast.*</c>) times the mean and the 95th-percentile cost of one unit measured in this period.
    /// A unit is one letter-only assessment (its calls share a correlation id), one full assessment (one ledger line), or one generation job of the Writing or Speaking Factory.</summary>
    private static AiccPgForecast ForecastOf(List<(PeriodRow Row, AiccLedgerDetail Detail)> items)
    {
        const string fullAssessment = "assessment_full";
        // shortcut: two letter-only runs of the same page-read draft share one correlation id and count as one unit; split them by a run id if drafts are re-assessed often.
        var letterOnly = items
            .Where(i => i.Row.Kind != fullAssessment && i.Detail.Operation == Writing.AiccWrLetterOnlyAssessor.LedgerOperation && i.Detail.CorrelationId is not null)
            .GroupBy(i => i.Detail.CorrelationId!, StringComparer.Ordinal).Select(g => g.Sum(i => i.Row.LedgerUsd)).ToList();
        var full = items.Where(i => i.Row.Kind == fullAssessment).Select(i => i.Row.LedgerUsd).ToList();
        List<decimal> JobCosts(string agent) => items.Where(i => i.Row.JobId is not null && i.Row.AgentId == agent)
            .GroupBy(i => i.Row.JobId!, StringComparer.Ordinal).Select(g => g.Sum(i => i.Row.LedgerUsd)).ToList();

        var lines = new List<AiccPgForecastLine>
        {
            Forecast("letter_only", "Letter-only assessment", Tunables.AiccForecastLettersLetterOnly, letterOnly),
            Forecast("full_assessment", "Full assessment (with case notes)", Tunables.AiccForecastLettersFull, full),
            Forecast("writing_pack", "Writing pack (one generation job)", Tunables.AiccForecastWritingPacks, JobCosts(AiccAgentTypes.WritingGenerator)),
            Forecast("speaking_scenario", "Speaking scenario (one generation job)", Tunables.AiccForecastSpeakingScenarios, JobCosts(AiccAgentTypes.SpeakingFactory)),
        };
        var incomplete = lines.Any(l => l.MonthlyVolume > 0 && l.ForecastMeanUsd is null);
        return new AiccPgForecast(
            lines, lines.Sum(l => l.ForecastMeanUsd ?? 0m), lines.Sum(l => l.ForecastP95Usd ?? 0m), (decimal)Tunables.AiccMonthlySpendCapUsd.Value, incomplete,
            "Forecast only: expected monthly volume (set on the Tunables page, aicc.forecast.*) times the cost of one unit measured in the period shown above. "
            + "The mean line is the likely cost; the 95th-percentile line is a cautious upper figure. An operation with a volume but nothing measured in this period adds nothing "
            + "and is marked; choose a longer period or run one first. A full assessment's cost is its AI usage cost where it could be tied to the run, otherwise its estimate.");
    }

    private static AiccPgForecastLine Forecast(string operation, string label, Tunable<int> volume, List<decimal> unitCosts)
    {
        var monthly = Math.Max(0, volume.Value);
        decimal? mean = unitCosts.Count == 0 ? null : decimal.Round(unitCosts.Sum() / unitCosts.Count, 4);
        var p95 = AiccPgStats.Percentile(unitCosts, 0.95);
        return new AiccPgForecastLine(
            operation, label, volume.Key, monthly, unitCosts.Count, mean, p95,
            mean is null ? null : decimal.Round(mean.Value * monthly, 2), p95 is null ? null : decimal.Round(p95.Value * monthly, 2));
    }

    public async Task<AiccPgStatementView> AddStatementAsync(AiccPgStatementInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can enter a provider statement figure.");
        var problems = new List<ApiFieldError>();
        var provider = (input.Provider ?? "").Trim().ToLowerInvariant();
        if (!ProviderCode.IsMatch(provider)) problems.Add(new ApiFieldError("provider", "invalid", "Use the provider code, for example anthropic (letters, digits, dot, dash, underscore)."));
        var hasFirst = TryDate(input.PeriodFrom, out var firstDay);
        var hasLast = TryDate(input.PeriodTo, out var lastDay);
        if (!hasFirst) problems.Add(new ApiFieldError("periodFrom", "invalid", "Enter the first date as yyyy-MM-dd."));
        if (!hasLast) problems.Add(new ApiFieldError("periodTo", "invalid", "Enter the last date as yyyy-MM-dd."));
        if (hasFirst && hasLast)
        {
            if (lastDay < firstDay) problems.Add(new ApiFieldError("periodTo", "invalid", "The last date is before the first date."));
            else if (lastDay.DayNumber - firstDay.DayNumber > 365) problems.Add(new ApiFieldError("periodTo", "invalid", "A statement may cover at most 366 days."));
            if (lastDay > DateOnly.FromDateTime(DateTime.UtcNow)) problems.Add(new ApiFieldError("periodTo", "invalid", "The period cannot end in the future."));
        }

        if (input.StatementUsd < 0m || input.StatementUsd > 10_000_000m) problems.Add(new ApiFieldError("statementUsd", "invalid", "Enter the statement amount in US dollars (0 or more)."));
        if ((input.Source?.Length ?? 0) > 200) problems.Add(new ApiFieldError("source", "too_long", "At most 200 characters."));
        if ((input.Explanation?.Length ?? 0) > 1000) problems.Add(new ApiFieldError("explanation", "too_long", "At most 1000 characters."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_statement_invalid", "The statement is not valid.", problems);

        var tolerance = Tunables.AiccPgReconcileTolerancePct.Value;
        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var body = new AiccPgStatementBody
            {
                Provider = provider, PeriodFrom = firstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), PeriodTo = lastDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                StatementUsd = decimal.Round(input.StatementUsd, 4), Source = AiccPgText.Blank(input.Source), Explanation = AiccPgText.Blank(input.Explanation),
                EnteredBy = actor.Id, EnteredByName = actor.Name, EnteredAt = now,
            };
            var doc = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccPgDocKinds.ProviderStatement, RefId = provider, Status = "recorded",
                BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "reconciliation.statement_entered", "provider_statement", doc.Id, null,
                new { body.Provider, body.PeriodFrom, body.PeriodTo, body.StatementUsd, body.Source }, null, ct);
            await db.SaveChangesAsync(ct);
            return await BuildViewAsync(doc, tolerance, ct);
        }, ct);
    }

    public async Task<AiccPgStatementView> ExplainAsync(string id, string explanation, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can explain a provider difference.");
        var text = (explanation ?? "").Trim();
        if (text.Length < 10 || text.Length > 1000)
            throw ApiException.Validation("aicc_explanation_invalid", "Write an explanation of 10 to 1000 characters.");

        var tolerance = Tunables.AiccPgReconcileTolerancePct.Value;
        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccPgDocKinds.ProviderStatement, ct)
                      ?? throw ApiException.NotFound("aicc_statement_not_found", "That statement does not exist.");
            var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgStatementBody());
            var before = new { body.Explanation };
            body.Explanation = text;
            body.ExplainedBy = actor.Id;
            body.ExplainedByName = actor.Name;
            body.ExplainedAt = now;
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, "reconciliation.statement_explained", "provider_statement", doc.Id, before, new { body.Explanation }, null, ct);
            await db.SaveChangesAsync(ct);
            return await BuildViewAsync(doc, tolerance, ct);
        }, ct);
    }

    // ── internals ───────────────────────────────────────────────────────────

    /// <summary>The comparison rule: the difference is measured against the provider's own figure. A zero statement against a non-zero ledger is always flagged.</summary>
    public static (decimal Diff, double? Pct, bool Flagged) Compare(decimal statement, decimal ledgerTotal, double tolerancePct)
    {
        var diff = statement - ledgerTotal;
        if (statement == 0m) return (diff, ledgerTotal == 0m ? (double?)0d : null, ledgerTotal != 0m);
        var pct = (double)(diff / statement * 100m);
        return (diff, Math.Round(pct, 2), Math.Abs(pct) > tolerancePct);
    }

    private async Task<AiccPgStatementView> BuildViewAsync(AiccDocument doc, double tolerance, CancellationToken ct)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgStatementBody());
        var calls = 0;
        decimal estimated = 0m;
        decimal? actual = null;
        decimal ledgerTotal = 0m;
        if (TryDate(body.PeriodFrom, out var firstDay) && TryDate(body.PeriodTo, out var lastDay))
        {
            var start = StartOf(firstDay);
            var end = StartOf(lastDay).AddDays(1);
            var provider = body.Provider;
            var items = await db.AiccLedgerEntries.AsNoTracking()
                .Where(l => l.Provider == provider && l.CreatedAt >= start && l.CreatedAt < end)
                .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd })
                .ToListAsync(ct);
            calls = items.Count;
            estimated = items.Sum(i => i.EstimatedCostUsd);
            var withActual = items.Where(i => i.ActualChargeUsd.HasValue).ToList();
            actual = withActual.Count == 0 ? null : withActual.Sum(i => i.ActualChargeUsd!.Value);
            ledgerTotal = items.Sum(i => i.ActualChargeUsd ?? i.EstimatedCostUsd);
        }

        var compared = Compare(body.StatementUsd, ledgerTotal, tolerance);
        var explained = !string.IsNullOrWhiteSpace(body.Explanation);
        var status = !compared.Flagged ? "within_tolerance" : explained ? "flagged_explained" : "flagged_unexplained";
        return new AiccPgStatementView(
            doc.Id, body.Provider, body.PeriodFrom, body.PeriodTo, body.StatementUsd, body.Source, calls, estimated, actual, ledgerTotal, compared.Diff, compared.Pct,
            compared.Flagged, explained, status, body.Explanation, body.EnteredByName, body.EnteredAt, body.ExplainedByName, body.ExplainedAt);
    }

    private static bool TryDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static DateTimeOffset StartOf(DateOnly date)
        => new(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), TimeSpan.Zero);
}
