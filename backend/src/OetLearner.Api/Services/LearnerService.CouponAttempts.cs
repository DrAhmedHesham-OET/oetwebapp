using OetLearner.Api.Contracts;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services;

public partial class LearnerService
{
    /// <summary>
    /// The one place a refused discount code is recorded (owner handover 2 Nov 2026, Part C). Every refusal the quote makes (unknown,
    /// paused, not started, expired, usage limit, per-candidate limit, product not eligible, minimum not met) is an
    /// <see cref="ApiException"/> whose code starts with <c>coupon_</c>; this lets the refusal through unchanged and, on its way out, hands
    /// it to <see cref="ICouponAttemptAudit"/>, which never throws. The decision itself stays in <see cref="CouponRules"/> and the quote.
    /// </summary>
    private async Task<BillingQuoteResponse> BuildBillingQuoteRecordingRefusalsAsync(
        string userId,
        BillingQuoteRequest request,
        CancellationToken cancellationToken,
        bool persistQuote)
    {
        try
        {
            return await BuildBillingQuoteAsync(userId, request, cancellationToken, persistQuote);
        }
        catch (ApiException refusal) when (couponAttemptAudit is not null
            && !string.IsNullOrWhiteSpace(request.CouponCode)
            && CouponAttemptReasons.IsRecordable(refusal.ErrorCode))
        {
            var productCodes = new List<string?> { request.PriceId };
            if (request.AddOnCodes is not null) productCodes.AddRange(request.AddOnCodes);
            await couponAttemptAudit!.RecordAsync(userId, request.CouponCode, refusal.ErrorCode, productCodes, cancellationToken);
            throw;
        }
    }
}
