using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// F-132 — the unified revenue-versus-cost contribution view.
///
/// <para>
/// The billing surface already had revenue, MRR, churn and AI-cost
/// aggregations, but each answered its own question and none of them could be
/// subtracted from each other: revenue is stored per-row in mixed currencies
/// while AI cost is natively USD, and payment fees, support cost and refund
/// fees have no backing table at all. The honest contribution view therefore
/// converts what it can, reports what it cannot as <c>null</c> with the reason,
/// and states the direction of the resulting error — never fills a gap with a
/// zero, which would turn "unknown" into "free".
/// </para>
/// </summary>
public interface IBillingContributionService
{
    Task<BillingContributionResponse> GetContributionAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
}

/// <summary>One native-currency revenue leg, with its FX conversion when resolved.</summary>
public sealed record BillingCurrencyLeg(
    string Currency,
    decimal Gross,
    decimal Refunds,
    int PaymentCount,
    int RefundCount,
    decimal? FxRateToUsd,
    decimal? GrossUsd,
    decimal? RefundsUsd);

/// <summary>
/// The AI cost leg, with the basis it was computed on: calculated cost where
/// the rate-card supersede exists, the call-time estimate otherwise (counted,
/// not hidden), and BYOK calls excluded because a learner's own key is not a
/// platform cost.
/// </summary>
public sealed record BillingAiCostBasis(
    decimal CostUsd,
    int Calls,
    int EstimatedRows,
    int ByokCallsExcluded);

public sealed record BillingContributionResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    string Currency,
    IReadOnlyList<BillingCurrencyLeg> RevenueByCurrency,
    decimal? GrossRevenueUsd,
    decimal? RefundsUsd,
    decimal? NetRevenueUsd,
    BillingAiCostBasis AiCost,
    decimal? PaymentFeesUsd,
    decimal? SupportCostUsd,
    decimal? RefundFeesUsd,
    decimal? ContributionUsd,
    IReadOnlyList<string> IncompleteComponents,
    IReadOnlyList<string> Blockers,
    string FxBasis,
    string Note);

public sealed class BillingContributionService : IBillingContributionService
{
    /// <summary>Refund states that represent money actually gone (or on its way out).</summary>
    private static readonly string[] RefundOutflowStates = ["succeeded", "pending"];

    private readonly LearnerDbContext _db;
    private readonly IFxRateService _fx;

    public BillingContributionService(LearnerDbContext db, IFxRateService fx)
    {
        _db = db;
        _fx = fx;
    }

    public async Task<BillingContributionResponse> GetContributionAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        // ── Revenue leg: cash basis ─────────────────────────────────────────
        // Gross counts payments COMPLETED in the window. Refunds count money
        // returned in the window from OrderRefund — the only place a partial
        // refund's amount exists (a partial refund never flips the payment
        // row, and a full refund's amount is double-counted if it is also read
        // off the payment's "refunded" status, which is what /revenue does).
        var payments = await _db.PaymentTransactions
            .AsNoTracking()
            .Where(p => p.CreatedAt >= from && p.CreatedAt <= to && p.Status == "completed")
            .GroupBy(p => p.Currency)
            .Select(g => new
            {
                Currency = g.Key,
                Gross = g.Sum(p => (decimal?)p.Amount) ?? 0m,
                Count = g.Count(),
            })
            .ToListAsync(ct);

        var refunds = await _db.OrderRefunds
            .AsNoTracking()
            .Where(r => r.CreatedAt >= from && r.CreatedAt <= to
                        && RefundOutflowStates.Contains(r.Status))
            .GroupBy(r => r.Currency)
            .Select(g => new
            {
                Currency = g.Key,
                Refunds = g.Sum(r => (decimal?)r.Amount) ?? 0m,
                Count = g.Count(),
            })
            .ToListAsync(ct);

        // ── FX conversion, per native currency ─────────────────────────────
        // Rates are the latest stored (refreshed on demand) — NOT the
        // window-start rate — so a window spanning a rate move is an
        // approximation, labelled in FxBasis. An unresolvable currency nulls
        // the whole USD rollup rather than being silently dropped.
        var blockers = new List<string>();
        var legs = new List<BillingCurrencyLeg>();
        var currencies = payments.Select(p => p.Currency)
            .Concat(refunds.Select(r => r.Currency))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var currency in currencies)
        {
            var payment = payments.FirstOrDefault(p => string.Equals(p.Currency, currency, StringComparison.OrdinalIgnoreCase));
            var refund = refunds.FirstOrDefault(r => string.Equals(r.Currency, currency, StringComparison.OrdinalIgnoreCase));
            var gross = payment?.Gross ?? 0m;
            var refundAmount = refund?.Refunds ?? 0m;

            decimal? rate = null;
            try
            {
                rate = await _fx.GetRateAsync(currency, "USD", ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                blockers.Add($"fx_unresolved:{currency}");
            }

            legs.Add(new BillingCurrencyLeg(
                currency.ToUpperInvariant(),
                gross,
                refundAmount,
                payment?.Count ?? 0,
                refund?.Count ?? 0,
                rate,
                rate is null ? null : decimal.Round(gross * rate.Value, 2),
                rate is null ? null : decimal.Round(refundAmount * rate.Value, 2)));
        }

        decimal? grossUsd = blockers.Count == 0
            ? decimal.Round(legs.Sum(l => l.GrossUsd ?? 0m), 2)
            : null;
        decimal? refundsUsd = blockers.Count == 0
            ? decimal.Round(legs.Sum(l => l.RefundsUsd ?? 0m), 2)
            : null;
        decimal? netUsd = grossUsd is null || refundsUsd is null ? null : grossUsd - refundsUsd;

        // ── AI cost leg ────────────────────────────────────────────────────
        // Platform-keyed calls only: a BYOK call spends the learner's key, not
        // platform money. Where the rate-card supersede is missing the
        // call-time estimate stands in, and the fallback row count is reported
        // so the estimate's weight is visible.
        var aiAggregate = await _db.AiUsageRecords
            .AsNoTracking()
            .Where(r => r.CreatedAt >= from && r.CreatedAt <= to)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                CostUsd = g.Where(r => r.KeySource == AiKeySource.Platform || r.KeySource == AiKeySource.PlatformFallback)
                    .Sum(r => (r.CalculatedCostUsd ?? r.CostEstimateUsd)),
                Calls = g.Count(r => r.KeySource == AiKeySource.Platform || r.KeySource == AiKeySource.PlatformFallback),
                EstimatedRows = g.Count(r => (r.KeySource == AiKeySource.Platform || r.KeySource == AiKeySource.PlatformFallback)
                    && r.CalculatedCostUsd == null),
                ByokCallsExcluded = g.Count(r => r.KeySource == AiKeySource.Byok),
            })
            .FirstOrDefaultAsync(ct);

        var aiCost = new BillingAiCostBasis(
            decimal.Round(aiAggregate?.CostUsd ?? 0m, 4),
            aiAggregate?.Calls ?? 0,
            aiAggregate?.EstimatedRows ?? 0,
            aiAggregate?.ByokCallsExcluded ?? 0);

        // ── The untracked cost legs ────────────────────────────────────────
        // Payment processor fees, support handling cost and refund fees have
        // no fields in the schema. They are reported as null with an explicit
        // incomplete marker: a zero here would read as "processing is free".
        var incomplete = new[] { "payment_fees", "support_cost", "refund_fees" };

        // Contribution is only computed from what is actually tracked, and the
        // note states the direction of the error: every untracked cost makes
        // the real contribution lower than the figure shown.
        decimal? contributionUsd = netUsd is null ? null : decimal.Round(netUsd.Value - aiCost.CostUsd, 2);

        var note =
            "Cash basis: gross counts payments completed in the window; refunds count money returned " +
            "in the window (a partial refund exists only on OrderRefund; reading a full refund's amount " +
            "off the payment row as well double-counts it). Revenue is converted to USD at the latest " +
            "stored FX rate per currency (refreshed on demand), not the window-start rate. AI cost covers " +
            "platform-keyed calls only, prefers the rate-card CalculatedCostUsd and falls back to the " +
            "call-time CostEstimateUsd (fallback row count reported); BYOK calls are excluded. " +
            "payment_fees, support_cost and refund_fees have no backing table and are null, never zero: " +
            "contribution shown is therefore an OVERSTATEMENT of margin by the amount of those untracked " +
            "costs, not a final figure.";

        return new BillingContributionResponse(
            from,
            to,
            "USD",
            legs.OrderBy(l => l.Currency, StringComparer.Ordinal).ToList(),
            grossUsd,
            refundsUsd,
            netUsd,
            aiCost,
            PaymentFeesUsd: null,
            SupportCostUsd: null,
            RefundFeesUsd: null,
            contributionUsd,
            incomplete,
            blockers,
            FxBasis: "latest_stored_rate_per_currency",
            Note: note);
    }
}
