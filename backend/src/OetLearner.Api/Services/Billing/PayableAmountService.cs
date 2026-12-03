using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// Converted amounts for the ads funnel (spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md; every route open from the owner's 2 Dec 2026
/// final-payment brief): the EGP amount an inside-Egypt manual method (InstaPay, Vodafone Cash, Egyptian bank) is paid in, the GBP
/// amount of a UK bank transfer, the amount a converting online gateway charges, and display prices on the ads page. Both use
/// <see cref="IFxRateService"/> and round UP to the per-currency step of <c>payalerts.fx_rounding_steps</c>, so the
/// customer never under-pays because of rounding. Server-side only: a client amount is never trusted.
/// </summary>
public interface IPayableAmountService
{
    /// <summary>
    /// Null when the method is paid in the order currency (international methods, unknown methods, an EGP order).
    /// For an ACTIVE or inactive configured method in the inside-Egypt category: the EGP amount, rounded up to the step.
    /// Throws <see cref="FxUnavailableException"/> when no EGP rate is available.
    /// With a <paramref name="quoteId"/> the amount is LOCKED on that order the first time it is worked out, so the checkout page,
    /// the payment instructions, the e-mail and the receipt claim all state the same figure however often rates refresh (owner, 2 Dec 2026).
    /// </summary>
    Task<PayableAmount?> ForManualMethodAsync(decimal amount, string currency, string methodKey, CancellationToken ct, string? quoteId = null);

    /// <summary>
    /// What an online gateway charges for an order it cannot take in the order currency (Whop takes USD, GBP and EUR only, so an EGP order is
    /// charged in GBP): the converted amount at a fresh live rate, rounded up to the step, LOCKED on the order like the manual routes so the
    /// checkout page, the charge and the receipt state one figure. Null when the gateway charges the order currency itself.
    /// Throws <see cref="FxUnavailableException"/> when the conversion needs a rate that is not available (never charges a stale or guessed amount).
    /// </summary>
    Task<PayableAmount?> ForGatewayAsync(decimal amount, string currency, string gateway, CancellationToken ct, string? quoteId = null);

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

    /// <summary>The UK bank-transfer methods (HSBC, Lloyds, Barclays) are paid in pounds.</summary>
    public const string UkTransferCurrency = "GBP";

    /// <summary>
    /// The currency a manual method is paid in, or null when it is paid in the order currency (international transfers, unknown methods).
    /// Inside-Egypt methods take EGP; the UK transfers (<c>*_uk_transfer</c>) take GBP.
    /// </summary>
    public static string? RouteCurrency(string? methodKey, string? category)
    {
        if (string.Equals(category, InsideEgyptCategory, StringComparison.OrdinalIgnoreCase)) return EgyptCurrency;
        return (methodKey ?? string.Empty).Contains("uk_transfer", StringComparison.OrdinalIgnoreCase) ? UkTransferCurrency : null;
    }

    /// <summary>The snapshot slot a currency's locked payable lives in: egpPayable (the original), gbpPayable, usdPayable.</summary>
    private static string LockKeyFor(string currency) => currency.ToLowerInvariant() + "Payable";

    private const int SnapshotMaxLength = 16384; // BillingQuote.SnapshotJson column size

    public async Task<PayableAmount?> ForManualMethodAsync(decimal amount, string currency, string methodKey, CancellationToken ct, string? quoteId = null)
    {
        var key = (methodKey ?? string.Empty).Trim();
        var from = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (key.Length == 0 || from.Length == 0 || amount <= 0m)
        {
            return null;
        }

        var methods = await db.PaymentMethodConfigs.AsNoTracking()
            .Select(m => new { m.Key, m.Category })
            .ToListAsync(ct);
        var method = methods.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        var target = method is null ? null : RouteCurrency(method.Key, method.Category);
        if (target is null || string.Equals(from, target, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return await ConvertAndLockAsync(amount, from, target, quoteId, ct);
    }

    public async Task<PayableAmount?> ForGatewayAsync(decimal amount, string currency, string gateway, CancellationToken ct, string? quoteId = null)
    {
        var from = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (from.Length == 0 || amount <= 0m || AdsFunnel.GatewayPayable.ConversionTarget(gateway, from) is not { } target)
        {
            return null;
        }

        return await ConvertAndLockAsync(amount, from, target, quoteId, ct);
    }

    private async Task<PayableAmount> ConvertAndLockAsync(decimal amount, string from, string target, string? quoteId, CancellationToken ct)
    {
        var order = (quoteId ?? string.Empty).Trim();
        if (order.Length > 0 && ParseLock(await ReadSnapshotAsync(order, ct), amount, from, target) is { } locked)
        {
            return locked;
        }

        var converted = await ConvertForDisplayAsync(amount, from, target, ct);
        var payable = new PayableAmount(converted.Amount, converted.Currency, converted.FxRate);
        return order.Length == 0 ? payable : await LockAsync(order, amount, from, payable, ct);
    }

    private Task<string?> ReadSnapshotAsync(string quoteId, CancellationToken ct)
        => db.BillingQuotes.AsNoTracking().Where(q => q.Id == quoteId).Select(q => q.SnapshotJson).FirstOrDefaultAsync(ct);

    /// <summary>The amount already worked out for this order, only while it still belongs to the same order total.</summary>
    private static PayableAmount? ParseLock(string? snapshot, decimal amount, string from, string target)
    {
        if (string.IsNullOrWhiteSpace(snapshot)) return null;
        try
        {
            if (JsonNode.Parse(snapshot) is JsonObject root && root[LockKeyFor(target)] is JsonObject saved
                && (string?)saved["baseCurrency"] == from && (decimal?)saved["baseAmount"] == amount
                && (string?)saved["currency"] == target
                && (decimal?)saved["amount"] is { } payAmount && (decimal?)saved["fxRate"] is { } rate)
            {
                return new PayableAmount(payAmount, target, rate);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // An unreadable lock is simply not a lock.
        }
        return null;
    }

    /// <summary>Stores the amount on the order. If another request locked it first, that figure wins so every caller agrees.</summary>
    private async Task<PayableAmount> LockAsync(string quoteId, decimal amount, string from, PayableAmount payable, CancellationToken ct)
    {
        var snapshot = await ReadSnapshotAsync(quoteId, ct);
        if (snapshot is null) return payable; // no such order: nothing to lock against

        var root = JsonNode.Parse(string.IsNullOrWhiteSpace(snapshot) ? "{}" : snapshot) as JsonObject ?? new JsonObject();
        root[LockKeyFor(payable.Currency)] = new JsonObject
        {
            ["baseCurrency"] = from,
            ["baseAmount"] = amount,
            ["amount"] = payable.Amount,
            ["currency"] = payable.Currency,
            ["fxRate"] = payable.FxRate,
            ["lockedAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        };
        var updated = root.ToJsonString();
        if (updated.Length > SnapshotMaxLength) return payable;

        var rows = await db.BillingQuotes
            .Where(q => q.Id == quoteId && q.SnapshotJson == snapshot)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.SnapshotJson, updated), ct);
        return rows == 1 ? payable : ParseLock(await ReadSnapshotAsync(quoteId, ct), amount, from, payable.Currency) ?? payable;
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
