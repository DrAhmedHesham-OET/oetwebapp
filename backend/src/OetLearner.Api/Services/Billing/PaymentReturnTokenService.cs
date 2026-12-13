using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Signed, short-lived tokens for the hosted-checkout return page (the <c>prt</c> query value a gateway puts in its return URL).
///
/// <para>
/// Why it exists: the return page is public but it polled <c>GET /v1/billing/payment-status</c>, which needs a signed-in
/// learner. A payer who checked out as a guest (or on another browser) got 401 on every poll and never saw the order settle.
/// A token resolves exactly one quote, so the public read it authorises can only ever return that one order — never another
/// learner's — and it expires by itself.
/// </para>
/// </summary>
public interface IPaymentReturnTokenService
{
    /// <summary>Token that resolves <paramref name="quoteId"/> on the public payment-status read.</summary>
    string Issue(string quoteId);

    /// <summary>The quote id the token was issued for, or null when it is missing, tampered with, or expired.</summary>
    string? Read(string? token);
}

public sealed class PaymentReturnTokenService : IPaymentReturnTokenService
{
    /// <summary> A checkout return happens within minutes; a day covers a learner who comes back to the tab later.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private const int MaxQuoteIdLength = 64;

    private readonly IDataProtectionProvider _dataProtection;

    public PaymentReturnTokenService(IDataProtectionProvider dataProtection)
    {
        _dataProtection = dataProtection;
    }

    private ITimeLimitedDataProtector Protector => _dataProtection.CreateProtector("Billing.PaymentReturn.v1").ToTimeLimitedDataProtector();

    public string Issue(string quoteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(quoteId);
        return Protector.Protect(quoteId, Lifetime);
    }

    public string? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return null;
        }

        try
        {
            var quoteId = Protector.Unprotect(token.Trim(), out _);
            return quoteId.length is > 0 and <= MaxQuoteIdLength ? quoteId : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
