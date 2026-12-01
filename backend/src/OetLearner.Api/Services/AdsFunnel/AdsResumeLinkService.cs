using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AdsFunnel;

/// <summary>
/// Secure links in ads-funnel emails (docs/ADS-FUNNEL-2026-12-01.md section 0). A password-less customer gets a signed,
/// time-limited <c>resume=</c> token (DataProtection purpose <c>AdsFunnel.Resume.v1</c>) that can open a session only while the
/// account is still setup-pending. Every other account gets the plain page link and uses normal sign-in.
/// </summary>
public interface IAdsResumeLinkService
{
    /// <summary>Absolute web-app URL for <paramref name="pathAndQuery"/>, with a resume token when the account is still setup-pending.</summary>
    Task<string> BuildLinkAsync(string learnerUserId, string pathAndQuery, CancellationToken ct);

    /// <summary>
    /// The learner and account ids a valid, unexpired token was issued for, and the password stamp it was issued under (a
    /// password set since, for example through Forgot Password, changes the stamp and so retires the link); null for anything else.
    /// </summary>
    (string LearnerUserId, string AccountId, string PasswordStamp)? ReadToken(string? token);
}

public sealed class AdsResumeLinkService(LearnerDbContext db, PlatformLinkService links, IDataProtectionProvider dataProtection) : IAdsResumeLinkService
{
    private ITimeLimitedDataProtector Protector => dataProtection.CreateProtector("AdsFunnel.Resume.v1").ToTimeLimitedDataProtector();

    public async Task<string> BuildLinkAsync(string learnerUserId, string pathAndQuery, CancellationToken ct)
    {
        var url = links.BuildWebUrl(pathAndQuery);
        var profile = await db.LearnerRegistrationProfiles.AsNoTracking()
            .Where(p => p.LearnerUserId == learnerUserId)
            .Select(p => new { p.AccountSetupPending, p.ApplicationUserAccountId })
            .FirstOrDefaultAsync(ct);
        if (profile is not { AccountSetupPending: true }) return url;

        var passwordHash = await db.ApplicationUserAccounts.AsNoTracking()
            .Where(a => a.Id == profile.ApplicationUserAccountId)
            .Select(a => a.PasswordHash)
            .FirstOrDefaultAsync(ct);
        if (passwordHash is null) return url;

        var token = Protector.Protect(
            $"{learnerUserId}|{profile.ApplicationUserAccountId}|{PasswordStampOf(passwordHash)}",
            TimeSpan.FromDays(Tunables.AdsResumeLinkDays.Value));
        return QueryHelpers.AddQueryString(url, "resume", token);
    }

    /// <summary>A short fingerprint of the stored password hash: any password change retires every link issued before it.</summary>
    public static string PasswordStampOf(string? passwordHash)
        => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("ads-resume:" + (passwordHash ?? string.Empty))))[..32];

    public (string LearnerUserId, string AccountId, string PasswordStamp)? ReadToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048) return null;
        try
        {
            var parts = Protector.Unprotect(token.Trim(), out _).Split('|', 3);
            return parts.Length == 3 && parts[0].Length > 0 && parts[1].Length > 0 && parts[2].Length > 0
                ? (parts[0], parts[1], parts[2])
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>Template codes of the ads-funnel customer emails (seeded by migration 20270320120000_AdsFunnelEmailTemplates).</summary>
public static class AdsFunnelEmails
{
    public const string PaymentConfirmedSetup = "ads_payment_confirmed_setup";
    public const string ReceiptReceivedSetup = "ads_receipt_received_setup";
    public const string AccessActivated = "ads_access_activated";
    /// <summary>Receipt rejected for a password-less ads customer: reason + secure replacement-upload link (migration 20270320140000).</summary>
    public const string ReceiptRejectedSetup = "ads_receipt_rejected_setup";
}

/// <summary>Sends one ads-funnel customer email per order and template (the dispatcher's log makes a repeat a no-op).</summary>
public interface IAdsFunnelNotifier
{
    /// <param name="extra">Additional template values (for example reason, uploadUrl).</param>
    /// <param name="eventId">Dedupe id for the dispatcher log; default the order id (one email per order and template).</param>
    Task SendAsync(string eventCode, BillingQuote quote, CancellationToken ct,
        IReadOnlyDictionary<string, string>? extra = null, string? eventId = null);
}

public sealed class AdsFunnelNotifier(
    LearnerDbContext db,
    IBillingNotificationDispatcher dispatcher,
    IAdsResumeLinkService resumeLinks,
    PlatformLinkService links,
    ILogger<AdsFunnelNotifier> logger) : IAdsFunnelNotifier
{
    public async Task SendAsync(string eventCode, BillingQuote quote, CancellationToken ct,
        IReadOnlyDictionary<string, string>? extra = null, string? eventId = null)
    {
        try
        {
            var firstName = await db.LearnerRegistrationProfiles.AsNoTracking()
                .Where(p => p.LearnerUserId == quote.UserId)
                .Select(p => p.FirstName)
                .FirstOrDefaultAsync(ct);
            var order = ManualPaymentOrder.FromQuote(quote);
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["firstName"] = string.IsNullOrWhiteSpace(firstName) ? "there" : firstName.Trim(),
                ["orderId"] = order.OrderId,
                ["itemsInline"] = string.Join("; ", ManualPaymentOrder.BuildItemLines(order)),
                ["total"] = ManualPaymentOrder.Money(order.TotalAmount, order.Currency),
                ["setupUrl"] = await resumeLinks.BuildLinkAsync(quote.UserId, "/complete-registration", ct),
                ["accessUrl"] = links.BuildWebUrl("/dashboard"),
            };
            if (extra is not null)
            {
                foreach (var (key, value) in extra) vars[key] = value;
            }
            await dispatcher.DispatchAsync(new BillingNotificationEvent(eventCode, eventId ?? quote.Id, quote.UserId, vars), ct);
        }
        catch (Exception ex)
        {
            // An email failure never rolls back or blocks the payment it describes.
            logger.LogWarning(ex, "Ads funnel email {EventCode} failed for order {QuoteId}.", eventCode, quote.Id);
        }
    }
}
