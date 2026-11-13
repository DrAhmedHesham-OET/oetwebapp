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

/// <summary>Provider billing reconciliation (spec section 12, AT-G3): the Command Centre ledger totals side by side with the figure the administrator reads off the provider's own
/// dashboard or invoice, the difference in percent, a flag above the tolerance and a written explanation. The ledger is the platform's record of its own calls; a chat or app
/// subscription is never API usage, so only API providers reconcile.</summary>
public interface IAiccPgReconciliationService
{
    Task<AiccPgReconciliationReport> ReportAsync(string? provider, int days, int take, CancellationToken ct);
    Task<AiccPgStatementView> AddStatementAsync(AiccPgStatementInput input, AiccActor actor, CancellationToken ct);
    Task<AiccPgStatementView> ExplainAsync(string id, string explanation, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgReconciliationService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccPgReconciliationService
{
    private const int MaxLedgerRows = 100_000;
    private const int MaxStatementsLoaded = 500;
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
                var ledger = g.Sum(x => x.ActualChargeUsd ?? x.EstimatedCostUsd);
                return new { g.Key.Provider, g.Key.Day, Calls = g.Count(), Failures = g.Count(x => x.Status != "ok"), Estimated = estimated, Actual = actual, Ledger = ledger };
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
    public static (decimal Diff, double? Pct, bool Flagged) Compare(decimal statement, decimal ledger, double tolerancePct)
    {
        var diff = statement - ledger;
        if (statement == 0m) return (diff, ledger == 0m ? (double?)0d : null, ledger != 0m);
        var pct = (double)(diff / statement * 100m);
        return (diff, Math.Round(pct, 2), Math.Abs(pct) > tolerancePct);
    }

    private async Task<AiccPgStatementView> BuildViewAsync(AiccDocument doc, double tolerance, CancellationToken ct)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgStatementBody());
        var calls = 0;
        decimal estimated = 0m;
        decimal? actual = null;
        decimal ledger = 0m;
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
            ledger = items.Sum(i => i.ActualChargeUsd ?? i.EstimatedCostUsd);
        }

        var compared = Compare(body.StatementUsd, ledger, tolerance);
        var explained = !string.IsNullOrWhiteSpace(body.Explanation);
        var status = !compared.Flagged ? "within_tolerance" : explained ? "flagged_explained" : "flagged_unexplained";
        return new AiccPgStatementView(
            doc.Id, body.Provider, body.PeriodFrom, body.PeriodTo, body.StatementUsd, body.Source, calls, estimated, actual, ledger, compared.Diff, compared.Pct,
            compared.Flagged, explained, status, body.Explanation, body.EnteredByName, body.EnteredAt, body.ExplainedByName, body.ExplainedAt);
    }

    private static bool TryDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static DateTimeOffset StartOf(DateOnly date)
        => new(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), TimeSpan.Zero);
}
