using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// The one definition of "a paid order waiting for the admin": the Orders &gt; Fulfilment queue and the Admin Home
/// alert both read it, so the number on Home is always the number of rows the admin finds in the queue.
/// Only genuine paid orders count (a completed gateway payment or an approved/paid proof). Abandoned carts (Draft)
/// and unverified proofs are never in it; proofs awaiting review have their own alert.
/// </summary>
public static class PendingFulfilmentQueue
{
    /// <summary>How long a "processing" claim may hold before another action may take it over. A claim is a
    /// transient guard against two admins clicking at once, never a permanent state.</summary>
    public static readonly TimeSpan StaleProcessingClaimWindow = TimeSpan.FromMinutes(2);

    /// <param name="staleProcessingCutoff">A "processing" claim older than this is a crashed fulfilment and counts as
    /// waiting again (it can be taken over), so the order never vanishes from the queue.</param>
    public static IQueryable<Subscription> Query(LearnerDbContext db, DateTimeOffset staleProcessingCutoff)
    {
        var gatewayPaidSubscriptionIds =
                from quote in db.BillingQuotes
                join payment in db.PaymentTransactions on quote.Id equals payment.QuoteId
                where quote.SubscriptionId != null && payment.Status == "completed"
                select quote.SubscriptionId!;
        var proofPaidSubscriptionIds = db.ManualPaymentRequests
            .Where(proof => proof.AccessGrantedSubscriptionId != null
                && (proof.Status == "paid" || proof.Status == "approved"))
            .Select(proof => proof.AccessGrantedSubscriptionId!);
        var paidSubscriptionIds = gatewayPaidSubscriptionIds.Union(proofPaidSubscriptionIds);

        return db.Subscriptions.Where(s => s.Status != SubscriptionStatus.Draft
            && (s.FulfilmentStatus == FulfilmentStatuses.PendingManual
                || s.FulfilmentStatus == FulfilmentStatuses.PendingVerification
                || (s.FulfilmentStatus == FulfilmentStatuses.Processing
                    && s.ChangedAt <= staleProcessingCutoff))
            && paidSubscriptionIds.Contains(s.Id));
    }
}
