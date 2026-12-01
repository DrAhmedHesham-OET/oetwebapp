using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>What a manual method actually asks the customer to transfer, in its own currency.</summary>
public sealed record PayableAmount(decimal Amount, string Currency, decimal FxRate);

/// <summary>A price converted for display. <see cref="Converted"/> is false only when no conversion was needed.</summary>
public sealed record DisplayPrice(decimal Amount, string Currency, decimal FxRate, bool Converted);

/// <summary>No exchange rate is available for the pair, so no converted amount may be shown or charged.</summary>
public sealed class FxUnavailableException : InvalidOperationException
{
    public string FromCurrency { get; }
    public string ToCurrency { get; }

    public FxUnavailableException(string fromCurrency, string toCurrency, Exception? inner = null)
        : base($"No exchange rate is available for {fromCurrency}->{toCurrency}.", inner)
    {
        FromCurrency = fromCurrency;
        ToCurrency = toCurrency;
    }
}

/// <summary>
/// Converted amounts for the ads funnel (spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md): the EGP amount an inside-Egypt
/// manual method (InstaPay, Vodafone Cash, Egyptian bank) is paid in, and display prices on the ads page. Both use
/// <see cref="IFxRateService"/> and round UP to the per-currency step of <c>payalerts.fx_rounding_steps</c>, so the
/// customer never under-pays because of rounding. Server-side only: a client amount is never trusted.
/// </summary>
public interface IPayableAmountService
{
    /// <summary>
    /// Null when the method is paid in the order currency (international methods, unknown methods, an EGP order).
    /// For an ACTIVE or inactive configured method in the inside-Egypt category: the EGP amount, rounded up to the step.
    /// Throws <see cref="FxUnavailableException"/> when no EGP rate is available.
    /// </summary>
    Task<PayableAmount?> ForManualMethodAsync(decimal amount, string currency, string methodKey, CancellationToken ct);

    /// <summary>
    /// Same currency: returns the amount unchanged with <c>Converted = false</c>. Otherwise the converted amount rounded up
    /// to the target currency's step with <c>Converted = true</c>; throws <see cref="FxUnavailableException"/> when no rate
    /// is available (never silently falls back to the source currency).
    /// </summary>
    Task<DisplayPrice> ConvertForDisplayAsync(decimal amount, string fromCurrency, string toCurrency, CancellationToken ct);
}

public sealed class PayableAmountService(LearnerDbContext db, IFxRateService fx) : IPayableAmountService
{
    /// <summary>The PaymentMethodConfig category of methods paid inside Egypt (in EGP).</summary>
    public const string InsideEgyptCategory = "inside_egypt";

    public const string EgyptCurrency = "EGP";

    public async Task<PayableAmount?> ForManualMethodAsync(decimal amount, string currency, string methodKey, CancellationToken ct)
    {
        var key = (methodKey ?? string.Empty).Trim();
        var from = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (key.Length == 0 || from.Length == 0 || from == EgyptCurrency || amount <= 0m)
        {
            return null;
        }

        var methods = await db.PaymentMethodConfigs.AsNoTracking()
            .Select(m => new { m.Key, m.Category })
            .ToListAsync(ct);
        var method = methods.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        if (method is null || !string.Equals(method.Category, InsideEgyptCategory, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var converted = await ConvertForDisplayAsync(amount, from, EgyptCurrency, ct);
        return new PayableAmount(converted.Amount, converted.Currency, converted.FxRate);
    }

    public async Task<DisplayPrice> ConvertForDisplayAsync(decimal amount, string fromCurrency, string toCurrency, CancellationToken ct)
    {
        var from = (fromCurrency ?? string.Empty).Trim().ToUpperInvariant();
        var to = (toCurrency ?? string.Empty).Trim().ToUpperInvariant();
        if (from == to)
        {
            return new DisplayPrice(amount, from, 1m, Converted: false);
        }

        decimal rate;
        try
        {
            rate = await fx.GetRateAsync(from, to, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new FxUnavailableException(from, to, ex);
        }
        if (rate <= 0m)
        {
            throw new FxUnavailableException(from, to);
        }

        return new DisplayPrice(RoundUp(amount * rate, to), to, rate, Converted: true);
    }

    /// <summary>Rounds UP to a multiple of the currency's step (tunable); an unlisted currency rounds up to the cent.</summary>
    public static decimal RoundUp(decimal value, string currency)
    {
        var step = StepFor(currency);
        if (step <= 0m)
        {
            step = 0.01m;
        }
        return Math.Ceiling(value / step) * step;
    }

    internal static decimal StepFor(string currency)
    {
        foreach (var pair in (Tunables.PaymentFxRoundingSteps.Value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2
                && string.Equals(parts[0], currency, StringComparison.OrdinalIgnoreCase)
                && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var step)
                && step > 0m)
            {
                return step;
            }
        }
        return 0.01m;
    }
}
