using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

public enum OrderPaymentState
{
    /// <summary>Nothing is in flight for this package: the customer may pay.</summary>
    Open,
    /// <summary>A receipt for this package is waiting for verification (on this order or a duplicate of it).</summary>
    ReceiptPending,
    /// <summary>The package was paid and verified (on this order or a duplicate of it).</summary>
    Paid,
}

/// <summary>What is already known about the money for an order and any duplicate of it, and the order that answers for it.</summary>
public sealed record OrderPaymentStatus(OrderPaymentState State, string? CoveringOrderId)
{
    public static OrderPaymentStatus Open { get; } = new(OrderPaymentState.Open, null);

    public bool IsOpen => State == OrderPaymentState.Open;

    /// <summary>Stable text for clients: open | receipt_pending | paid.</summary>
    public string Code => State switch
    {
        OrderPaymentState.ReceiptPending => "receipt_pending",
        OrderPaymentState.Paid => "paid",
        _ => "open",
    };

    /// <summary>The error code a refused payment or receipt returns.</summary>
    public string ErrorCode => State == OrderPaymentState.Paid ? "payment_already_received" : "payment_receipt_already_submitted";

    public string Message => State == OrderPaymentState.Paid
        ? "We have already received your payment for this package. No further payment is needed - please do not pay again."
        : "We have already received your payment receipt for this package and it is being verified. No further payment is required - please do not pay again.";
}

/// <summary>
/// Duplicate-payment protection (owner brief "Payment emails and duplicate payment prevention", 1 Dec 2026). Every refresh of
/// checkout builds a new order id, so "one order, one claim" alone cannot stop a customer paying twice. "Same customer, same
/// package" is the real key: the fingerprint of an order is its purchased items (and the candidate it is for), never its id,
/// price or currency.
///
/// An order is <b>covered</b> when another order of the same fingerprint has a receipt waiting for verification, or was paid
/// and verified AFTER this order was opened. An order opened after that verification is a genuine new purchase and is never
/// blocked here (ownership rules for packages still apply elsewhere).
/// </summary>
public static class DuplicatePaymentGuard
{
    private const string OnlineCompletionEvent = "checkout_completed";

    public static bool IsLive(string? status) => status is "pending" or "needs_review" or "processing";

    public static bool IsSettled(string? status) => status is "approved" or "paid";

    /// <summary>"Same customer and package": the items of the locked order and the beneficiary, never its id, price or currency.</summary>
    public static string Fingerprint(BillingQuote quote)
    {
        var lines = ManualPaymentOrder.FromQuote(quote).Items
            .Select(item => $"{item.Kind}:{item.Code}:{item.Quantity}".ToLowerInvariant())
            .OrderBy(line => line, StringComparer.Ordinal);
        var beneficiary = CartBeneficiary.FromQuote(quote)?.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        return string.Join("|", lines) + "#" + beneficiary;
    }

    /// <summary>
    /// The live state of <paramref name="quote"/>: its own claims first, then (protection switched on) every duplicate order of
    /// the same customer inside the look-back window.
    /// </summary>
    public static async Task<OrderPaymentStatus> StatusAsync(LearnerDbContext db, BillingQuote quote, CancellationToken ct)
    {
        var quoteId = quote.Id;
        var userId = quote.UserId;
        if (quote.Status == BillingQuoteStatus.Completed)
        {
            return new OrderPaymentStatus(OrderPaymentState.Paid, quoteId);
        }

        var guardOn = Tunables.BillingDuplicatePaymentGuardEnabled.Value;
        var since = DateTimeOffset.UtcNow.AddDays(-Tunables.BillingDuplicatePaymentLookbackDays.Value);

        var claims = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.UserId == userId
                && r.Kind == PaymentProofKinds.LearnerUpload
                && r.QuoteId != null
                && (r.QuoteId == quoteId || (guardOn && r.SubmittedAt >= since)))
            .Select(r => new { QuoteId = r.QuoteId!, r.Status, r.ReviewedAt, r.UpdatedAt })
            .ToListAsync(ct);

        if (claims.Any(c => c.QuoteId == quoteId && IsSettled(c.Status)))
        {
            return new OrderPaymentStatus(OrderPaymentState.Paid, quoteId);
        }
        if (claims.Any(c => c.QuoteId == quoteId && IsLive(c.Status)))
        {
            return new OrderPaymentStatus(OrderPaymentState.ReceiptPending, quoteId);
        }
        if (!guardOn)
        {
            return OrderPaymentStatus.Open;
        }

        // Orders of this customer that were paid online (or approved) inside the window.
        var completedIds = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.UserId == userId && q.Id != quoteId && q.CreatedAt >= since && q.Status == BillingQuoteStatus.Completed)
            .Select(q => q.Id)
            .ToListAsync(ct);
        var candidateIds = claims
            .Select(c => c.QuoteId)
            .Where(id => id != quoteId)
            .Concat(completedIds)
            .Distinct()
            .ToList();
        if (candidateIds.Count == 0)
        {
            return OrderPaymentStatus.Open;
        }

        var fingerprint = Fingerprint(quote);
        var duplicates = (await db.BillingQuotes.AsNoTracking()
                .Where(q => q.UserId == userId && candidateIds.Contains(q.Id))
                .ToListAsync(ct))
            .Where(q => Fingerprint(q) == fingerprint)
            .ToList();
        if (duplicates.Count == 0)
        {
            return OrderPaymentStatus.Open;
        }

        var live = duplicates.FirstOrDefault(d => claims.Any(c => c.QuoteId == d.Id && IsLive(c.Status)));
        if (live is not null)
        {
            return new OrderPaymentStatus(OrderPaymentState.ReceiptPending, live.Id);
        }

        var duplicateIds = duplicates.Select(d => d.Id).ToList();
        var onlineCompletions = await db.BillingEvents.AsNoTracking()
            .Where(e => e.EventType == OnlineCompletionEvent && e.QuoteId != null && duplicateIds.Contains(e.QuoteId!))
            .Select(e => new { QuoteId = e.QuoteId!, e.OccurredAt })
            .ToListAsync(ct);
        foreach (var duplicate in duplicates)
        {
            var settledAt = claims
                .Where(c => c.QuoteId == duplicate.Id && IsSettled(c.Status))
                .Select(c => (DateTimeOffset?)(c.ReviewedAt ?? c.UpdatedAt))
                .Concat(onlineCompletions.Where(e => e.QuoteId == duplicate.Id).Select(e => (DateTimeOffset?)e.OccurredAt))
                .Max();
            // Only an order opened before the money was verified is a duplicate of it; a later one is a new purchase.
            if (settledAt is not null && quote.CreatedAt <= settledAt.Value)
            {
                return new OrderPaymentStatus(OrderPaymentState.Paid, duplicate.Id);
            }
        }

        return OrderPaymentStatus.Open;
    }

    /// <summary>
    /// True when the payment-instructions e-mail already went out for this order, or for a duplicate of it (same customer and
    /// package) inside the no-repeat window. Reopening or refreshing checkout builds a new order id, so the id alone is not a key.
    /// </summary>
    public static async Task<bool> InstructionsEmailSentAsync(LearnerDbContext db, BillingQuote quote, string eventCode, CancellationToken ct)
    {
        var quoteId = quote.Id;
        var userId = quote.UserId;
        var since = DateTimeOffset.UtcNow.AddDays(-Tunables.BillingPaymentInstructionsEmailDays.Value);

        var sentEventIds = await db.BillingNotificationDispatchLogs.AsNoTracking()
            .Where(l => l.UserId == userId
                && l.EventCode == eventCode
                && l.Status == "sent"
                && (l.EventId == quoteId || l.CreatedAt >= since))
            .Select(l => l.EventId)
            .ToListAsync(ct);
        if (sentEventIds.Contains(quoteId))
        {
            return true;
        }
        if (sentEventIds.Count == 0)
        {
            return false;
        }

        var fingerprint = Fingerprint(quote);
        var earlier = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.UserId == userId && sentEventIds.Contains(q.Id))
            .ToListAsync(ct);
        return earlier.Any(q => Fingerprint(q) == fingerprint);
    }
}
