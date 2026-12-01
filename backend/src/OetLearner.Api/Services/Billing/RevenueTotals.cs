using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// One revenue figure from payments in several currencies. Ads orders are charged in the visitor's own currency since
/// 2 Dec 2026 (EGP, SAR, AED, USD ...), so summing raw amounts would add EGP to GBP. Each currency is summed, then converted
/// to GBP once at today's rate; a currency with no rate is left out and logged rather than added unconverted.
/// </summary>
public static class RevenueTotals
{
    public const string BaseCurrency = "GBP";

    public static async Task<decimal> SumInGbpAsync(IQueryable<PaymentTransaction> query, IFxRateService fx, ILogger? logger, CancellationToken ct)
    {
        var groups = await query
            .GroupBy(p => p.Currency)
            .Select(g => new { Currency = g.Key, Total = g.Sum(p => p.Amount) })
            .ToListAsync(ct);
        var total = 0m;
        foreach (var group in groups)
        {
            var code = string.IsNullOrWhiteSpace(group.Currency) ? BaseCurrency : group.Currency.Trim().ToUpperInvariant();
            if (code == BaseCurrency)
            {
                total += group.Total;
                continue;
            }
            try
            {
                total += group.Total * await fx.GetRateAsync(code, BaseCurrency, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Revenue total left out {Amount} {Currency}: no exchange rate to {Base}.", group.Total, code, BaseCurrency);
            }
        }
        return decimal.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}
