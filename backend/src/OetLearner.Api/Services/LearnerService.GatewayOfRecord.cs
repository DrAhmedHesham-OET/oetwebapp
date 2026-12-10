using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services;

public sealed record GatewayOfRecordScanRow(string QuoteId, string RecordedGateway, string? ConfirmingGateway, string? Reference, string Verdict, string Detail);

public sealed record GatewayOfRecordScan(int CompletedChecked, int Correctable, int NeedsReview, IReadOnlyList<GatewayOfRecordScanRow> Rows);

/// <summary>Outcome of <see cref="LearnerService.CorrectGatewayOfRecordAsync"/>: corrected | would_correct | already_correct | refused.</summary>
public sealed record GatewayOfRecordCorrection(
    string QuoteId,
    string Outcome,
    bool Applied,
    string Detail,
    string? FromGateway,
    string? ToGateway,
    string? ToReference,
    int ReceiptsUpdated);

public partial class LearnerService
{
    // ── Gateway of record (owner bug report 9 Dec 2026, docs/BILLING.md section 19) ──
    // A payment is recorded against the gateway that CONFIRMED the money, never the one the buyer clicked first. The decision is
    // the pure PaymentGatewayOfRecord.Decide rule; this file applies it to the webhook path.

    private const int WebhookTransactionCandidateLimit = 25;

    /// <summary>
    /// The transaction a verified webhook event belongs to. Candidates match by the provider id, the site's quote id or the id kept in
    /// the metadata; the transaction of the gateway that SENT the event always wins (a quote with a Fawaterak attempt and a Whop
    /// attempt is completed by the one whose gateway paid), then an exact provider-id match, then the most recent.
    /// </summary>
    private async Task<PaymentTransaction?> FindWebhookPaymentTransactionAsync(
        string eventGateway,
        string gatewayTransactionId,
        CancellationToken ct)
    {
        var candidates = await db.PaymentTransactions
            .Where(x => x.GatewayTransactionId == gatewayTransactionId
                || x.QuoteId == gatewayTransactionId
                || (x.MetadataJson != null && x.MetadataJson.Contains(gatewayTransactionId)))
            .OrderByDescending(x => x.UpdatedAt)
            .Take(WebhookTransactionCandidateLimit)
            .ToListAsync(ct);

        return candidates
            .OrderByDescending(x => string.Equals(x.Gateway, eventGateway, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(x => string.Equals(x.GatewayTransactionId, gatewayTransactionId, StringComparison.Ordinal))
            .FirstOrDefault();
    }

    /// <summary>
    /// Applies <see cref="PaymentGatewayOfRecord.Decide"/> to one verified event. Returns true when the event was settled here
    /// (parked as ignored: the caller saves and returns), false to continue the normal path (after a relabel the transaction already
    /// carries the confirming gateway). Throws payment_gateway_mismatch when the event must fail closed.
    /// </summary>
    private async Task<bool> ApplyGatewayOfRecordAsync(
        PaymentWebhookEvent webhookEvent,
        PaymentTransaction transaction,
        string gatewayTransactionId,
        string targetStatus,
        string? eventCategory,
        string? gatewayObjectId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var refundOrDispute = string.Equals(eventCategory, PaymentWebhookCategories.Refund, StringComparison.OrdinalIgnoreCase)
            || string.Equals(eventCategory, PaymentWebhookCategories.Dispute, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetStatus, "refunded", StringComparison.OrdinalIgnoreCase);
        var verdict = PaymentGatewayOfRecord.Decide(
            transaction.Gateway,
            transaction.Status,
            transaction.QuoteId,
            webhookEvent.Gateway,
            gatewayTransactionId,
            completedPayment: !refundOrDispute && string.Equals(targetStatus, "completed", StringComparison.OrdinalIgnoreCase),
            refundOrDispute: refundOrDispute);

        switch (verdict)
        {
            case GatewayOfRecordVerdict.Relabel:
                await RelabelToConfirmingGatewayAsync(transaction, webhookEvent, gatewayObjectId, now, ct);
                return false;

            case GatewayOfRecordVerdict.DuplicatePayment:
                await ParkDuplicateGatewayPaymentAsync(webhookEvent, transaction, now, ct);
                return true;

            case GatewayOfRecordVerdict.IgnoreEvent:
                webhookEvent.ProcessingStatus = "ignored";
                webhookEvent.ErrorMessage = string.Equals(transaction.Status, PaymentGatewayOfRecord.VoidedStatus, StringComparison.OrdinalIgnoreCase)
                    ? $"This {PaymentGatewayOfRecord.Label(transaction.Gateway)} checkout attempt ({transaction.GatewayTransactionId}) was voided because the order was paid another way; the event changes nothing."
                    : $"A {PaymentGatewayOfRecord.Label(webhookEvent.Gateway)} event does not apply: this payment is recorded on {PaymentGatewayOfRecord.Label(transaction.Gateway)} ({transaction.Status}).";
                webhookEvent.ProcessedAt = now;
                return true;

            case GatewayOfRecordVerdict.FailClosed:
                throw ApiException.Conflict(
                    "payment_gateway_mismatch",
                    PaymentGatewayOfRecord.MismatchMessage(transaction.Gateway, webhookEvent.Gateway));

            default:
                return false;
        }
    }

    /// <summary>
    /// The buyer started this checkout on one gateway and paid through another. The transaction becomes the confirming gateway's:
    /// gateway, reference and the amount that gateway really charges. The abandoned attempt (gateway and reference) stays in the
    /// metadata and on the order's billing events, so a later payment on it is recognised as a duplicate of a void checkout.
    /// </summary>
    private async Task RelabelToConfirmingGatewayAsync(
        PaymentTransaction transaction,
        PaymentWebhookEvent webhookEvent,
        string? gatewayObjectId,
        DateTimeOffset now,
        CancellationToken ct,
        bool restatePayable = true)
    {
        var startedGateway = transaction.Gateway;
        var startedReference = transaction.GatewayTransactionId;
        var confirmedGateway = webhookEvent.Gateway;
        var confirmedReference = (string.IsNullOrWhiteSpace(gatewayObjectId) ? webhookEvent.GatewayEventId : gatewayObjectId) ?? string.Empty;

        // (Gateway, GatewayTransactionId) is unique: keep the abandoned reference when the confirming one is missing, too long or taken.
        var keepsStartedReference = confirmedReference.Length == 0
            || confirmedReference.Length > 256
            || await db.PaymentTransactions.AnyAsync(
                x => x.Id != transaction.Id && x.Gateway == confirmedGateway && x.GatewayTransactionId == confirmedReference,
                ct);
        var reference = keepsStartedReference ? startedReference : confirmedReference;

        transaction.MetadataJson = PaymentGatewayOfRecord.RecordHandover(transaction.MetadataJson, startedGateway, startedReference, now);
        transaction.Gateway = confirmedGateway;
        transaction.GatewayTransactionId = reference;
        transaction.UpdatedAt = now;
        if (restatePayable)
        {
            await RestampPayableForConfirmingGatewayAsync(transaction, ct);
        }

        await AddBillingEventIfMissingAsync(new BillingEvent
        {
            Id = $"bill-evt-{Guid.NewGuid():N}",
            UserId = transaction.LearnerUserId,
            QuoteId = transaction.QuoteId,
            EventType = "checkout_gateway_confirmed_elsewhere",
            EntityType = "PaymentTransaction",
            EntityId = transaction.Id.ToString("N"),
            PayloadJson = JsonSupport.Serialize(new
            {
                quoteId = transaction.QuoteId,
                startedOnGateway = startedGateway,
                startedOnReference = startedReference,
                confirmedGateway,
                confirmedReference = reference,
                note = $"Checkout {PaymentGatewayOfRecord.StartedOnNote(transaction.MetadataJson)}; the payment was confirmed by {PaymentGatewayOfRecord.Label(confirmedGateway)}."
            }),
            OccurredAt = now
        }, ct);

        logger?.LogWarning(
            "Order {QuoteId}: checkout started on {StartedGateway} ({StartedReference}) was paid through {ConfirmedGateway} ({ConfirmedReference}); the transaction now records {ConfirmedGateway}.",
            transaction.QuoteId,
            startedGateway,
            startedReference,
            confirmedGateway,
            reference,
            confirmedGateway);
    }

    /// <summary>What the confirming gateway really charges replaces what the abandoned gateway would have (same rule as at intent creation).</summary>
    private async Task RestampPayableForConfirmingGatewayAsync(PaymentTransaction transaction, CancellationToken ct)
    {
        transaction.PayableAmount = null;
        transaction.PayableCurrency = null;
        transaction.FxRate = null;

        var quote = await GetQuoteForTransactionAsync(transaction, ct);
        if (quote?.Source == "ads_page" && serviceProvider?.GetService<IPayableAmountService>() is { } payableAmounts)
        {
            try
            {
                var locked = await payableAmounts.ForGatewayAsync(quote.TotalAmount, quote.Currency, transaction.Gateway, ct, quote.Id);
                if (locked is not null)
                {
                    transaction.PayableAmount = locked.Amount;
                    transaction.PayableCurrency = locked.Currency;
                    transaction.FxRate = locked.FxRate;
                }
            }
            catch (FxUnavailableException ex)
            {
                // Left cleared: the amount check then compares against the order currency and fails closed if the gateway charged another one.
                logger?.LogWarning(ex, "No live rate to restate the payable amount of order {QuoteId} for {Gateway}.", quote.Id, transaction.Gateway);
            }

            return;
        }

        await StampGatewayPayableAsync(transaction, transaction.Gateway, ct);
    }

    /// <summary>
    /// Money arrived for an order that is already paid, or on a checkout that was voided. Nothing is fulfilled again: the event is parked
    /// as ignored with a message an admin can act on (refund it at the gateway that took it), the reconciliation sweep reports it as a
    /// paid event that was not fulfilled, and the order's billing events keep one entry for it.
    /// </summary>
    private async Task ParkDuplicateGatewayPaymentAsync(
        PaymentWebhookEvent webhookEvent,
        PaymentTransaction transaction,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var eventLabel = PaymentGatewayOfRecord.Label(webhookEvent.Gateway);
        var reference = string.IsNullOrWhiteSpace(webhookEvent.GatewayEventId) ? "reference not recorded" : webhookEvent.GatewayEventId;
        string message;
        if (string.Equals(transaction.Status, PaymentGatewayOfRecord.VoidedStatus, StringComparison.OrdinalIgnoreCase))
        {
            var paidBy = PaymentGatewayOfRecord.VoidedBy(transaction.MetadataJson);
            message = $"Duplicate payment on a void checkout: this {eventLabel} checkout ({transaction.GatewayTransactionId}) was voided because the order was paid through {PaymentGatewayOfRecord.Label(paidBy?.Gateway)}. "
                + $"A {eventLabel} payment ({reference}) arrived anyway; nothing was fulfilled again. Refund it at {eventLabel}.";
        }
        else if (PaymentGatewayOfRecord.StartedOn(transaction.MetadataJson) is { } started
            && string.Equals(started.Gateway, webhookEvent.Gateway, StringComparison.OrdinalIgnoreCase))
        {
            message = $"Duplicate payment on a void checkout: this order was paid through {PaymentGatewayOfRecord.Label(transaction.Gateway)} ({transaction.GatewayTransactionId}); "
                + $"the {eventLabel} checkout it started on ({started.Reference}) was never paid and is void. "
                + $"A {eventLabel} payment ({reference}) arrived anyway; nothing was fulfilled again. Refund it at {eventLabel}.";
        }
        else
        {
            message = $"Duplicate payment: this order was already paid through {PaymentGatewayOfRecord.Label(transaction.Gateway)} ({transaction.GatewayTransactionId}). "
                + $"A {eventLabel} payment ({reference}) arrived as well; nothing was fulfilled again. Refund it at {eventLabel}.";
        }

        webhookEvent.ProcessingStatus = "ignored";
        webhookEvent.ErrorMessage = message;
        webhookEvent.ProcessedAt = now;

        await AddBillingEventIfMissingAsync(new BillingEvent
        {
            Id = $"bill-evt-{Guid.NewGuid():N}",
            UserId = transaction.LearnerUserId,
            QuoteId = transaction.QuoteId,
            EventType = "duplicate_gateway_payment_ignored",
            EntityType = "PaymentWebhookEvent",
            EntityId = webhookEvent.GatewayEventId,
            PayloadJson = JsonSupport.Serialize(new
            {
                quoteId = transaction.QuoteId,
                paidThrough = transaction.Gateway,
                paidReference = transaction.GatewayTransactionId,
                duplicateGateway = webhookEvent.Gateway,
                duplicateReference = webhookEvent.GatewayEventId,
                note = message
            }),
            OccurredAt = now
        }, ct);

        logger?.LogWarning(
            "Order {QuoteId}: {DuplicateGateway} payment {Reference} arrived for an order already paid through {Gateway}; parked as a duplicate, nothing fulfilled again.",
            transaction.QuoteId,
            webhookEvent.Gateway,
            reference,
            transaction.Gateway);
    }

    /// <summary>
    /// Admin correction of ONE order recorded before the gateway-of-record rule existed (docs/BILLING.md section 19; owner order
    /// 9 Dec 2026 for quote-ec28ed2d...). The gateway is never typed by the caller: it is read from the stored, verified, completed
    /// payment event of another gateway that names this order. Refuses unless the order has exactly one completed transaction, that
    /// event is the only other gateway's, and the recorded gateway has no payment event of its own for the order (a possible double
    /// payment needs a person). Preview by default; apply relabels the transaction exactly as the live rule does (abandoned reference
    /// kept in the metadata), updates the system receipt, and writes one audit event. Idempotent. No provider is called and no amount,
    /// access or fulfilment is touched.
    /// </summary>
    public async Task<GatewayOfRecordCorrection> CorrectGatewayOfRecordAsync(
        string quoteId,
        bool apply,
        string adminId,
        string adminName,
        CancellationToken ct)
    {
        GatewayOfRecordCorrection Refused(string detail) => new(quoteId, "refused", false, detail, null, null, null, 0);

        if (string.IsNullOrWhiteSpace(quoteId))
        {
            return Refused("An order id is required.");
        }

        var completed = await db.PaymentTransactions
            .Where(x => x.QuoteId == quoteId && x.Status == "completed")
            .ToListAsync(ct);
        if (completed.Count != 1)
        {
            return Refused($"Expected exactly one completed payment transaction for this order, found {completed.Count}.");
        }

        var transaction = completed[0];
        if (PaymentGatewayOfRecord.StartedOn(transaction.MetadataJson) is { } handedOver)
        {
            return new(quoteId, "already_correct", false,
                $"Already recorded on {PaymentGatewayOfRecord.Label(transaction.Gateway)} (started on {PaymentGatewayOfRecord.Label(handedOver.Gateway)}, not paid).",
                handedOver.Gateway, transaction.Gateway, transaction.GatewayTransactionId, 0);
        }

        var evidence = await db.PaymentWebhookEvents.AsNoTracking()
            .Where(e => e.GatewayTransactionId == quoteId
                && e.Gateway != transaction.Gateway
                && e.VerificationStatus == "verified"
                && e.NormalizedStatus == "completed"
                && e.ProcessingStatus == "completed")
            .OrderBy(e => e.ReceivedAt)
            .ToListAsync(ct);
        if (evidence.Count == 0)
        {
            return Refused($"No verified completed payment event from a gateway other than {PaymentGatewayOfRecord.Label(transaction.Gateway)} names this order: nothing to correct.");
        }

        if (evidence.Select(e => e.Gateway.ToLowerInvariant()).Distinct().Count() != 1)
        {
            return Refused("Payment events from more than one other gateway name this order: needs a manual review.");
        }

        var recordedGatewayAlsoPaid = await db.PaymentWebhookEvents.AsNoTracking().AnyAsync(e =>
            e.Gateway == transaction.Gateway
            && e.NormalizedStatus == "completed"
            && (e.GatewayTransactionId == transaction.GatewayTransactionId || e.GatewayTransactionId == quoteId), ct);
        if (recordedGatewayAlsoPaid)
        {
            return Refused($"{PaymentGatewayOfRecord.Label(transaction.Gateway)} also confirmed a payment for this order (possible double payment): needs a manual review.");
        }

        var confirming = evidence[0];
        var fromGateway = transaction.Gateway;
        if (!apply)
        {
            return new(quoteId, "would_correct", false,
                $"Would record this payment on {PaymentGatewayOfRecord.Label(confirming.Gateway)} (reference {confirming.GatewayEventId}), keeping 'started on {PaymentGatewayOfRecord.Label(fromGateway)}, not paid'.",
                fromGateway, confirming.Gateway, confirming.GatewayEventId, 0);
        }

        await using var dbTransaction = await BeginTransactionIfNeededAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            await RelabelToConfirmingGatewayAsync(transaction, confirming, confirming.GatewayEventId, now, ct, restatePayable: false);

            var receipts = await db.ManualPaymentRequests
                .Where(r => r.PaymentTransactionId == transaction.Id && r.Kind == PaymentProofKinds.GatewayReceipt)
                .ToListAsync(ct);
            foreach (var receipt in receipts)
            {
                receipt.Gateway = ClipForColumn(transaction.Gateway, 32);
                receipt.Method = ClipForColumn(transaction.Gateway, 32);
                receipt.Reference = ClipForColumn(transaction.GatewayTransactionId, 128);
                receipt.UpdatedAt = now;
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorName = adminName,
                Action = "billing.gateway_of_record_corrected",
                ResourceType = "PaymentTransaction",
                ResourceId = transaction.Id.ToString("N"),
                Details = JsonSupport.Serialize(new
                {
                    quoteId,
                    fromGateway,
                    toGateway = transaction.Gateway,
                    toReference = transaction.GatewayTransactionId,
                    evidenceEventId = confirming.Id,
                    receiptsUpdated = receipts.Count,
                }),
            });

            await db.SaveChangesAsync(ct);
            await CommitIfOwnedAsync(dbTransaction, ct);

            return new(quoteId, "corrected", true,
                $"Recorded on {PaymentGatewayOfRecord.Label(transaction.Gateway)} (reference {transaction.GatewayTransactionId}); 'started on {PaymentGatewayOfRecord.Label(fromGateway)}, not paid' kept; {receipts.Count} receipt(s) updated.",
                fromGateway, transaction.Gateway, transaction.GatewayTransactionId, receipts.Count);
        }
        catch
        {
            if (dbTransaction is not null)
            {
                await dbTransaction.RollbackAsync(ct);
            }

            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Read-only audit of every completed payment: lists the ones a verified completed event of ANOTHER gateway names (the incident
    /// pattern). `correctable` passes the same tests as <see cref="CorrectGatewayOfRecordAsync"/>; `needs_review` does not (several
    /// completed transactions, several confirming gateways, or the recorded gateway also paid). Writes nothing, calls no provider, and
    /// returns order ids, gateway names and references only.
    /// </summary>
    public async Task<GatewayOfRecordScan> ScanGatewayOfRecordAsync(CancellationToken ct)
    {
        var transactions = await db.PaymentTransactions.AsNoTracking()
            .Where(x => x.Status == "completed")
            .Select(x => new { x.QuoteId, x.Gateway, x.GatewayTransactionId, x.MetadataJson })
            .ToListAsync(ct);
        var events = await db.PaymentWebhookEvents.AsNoTracking()
            .Where(e => e.VerificationStatus == "verified" && e.NormalizedStatus == "completed")
            .Select(e => new { e.Gateway, e.GatewayTransactionId, e.GatewayEventId, e.ProcessingStatus })
            .ToListAsync(ct);
        var eventsById = events.ToLookup(e => e.GatewayTransactionId, StringComparer.Ordinal);
        var completedPerQuote = transactions.GroupBy(x => x.QuoteId).ToDictionary(g => g.Key ?? string.Empty, g => g.Count());

        var rows = new List<GatewayOfRecordScanRow>();
        foreach (var tx in transactions)
        {
            if (PaymentGatewayOfRecord.StartedOn(tx.MetadataJson) is not null)
            {
                continue; // already corrected or relabelled live
            }

            var named = eventsById[tx.QuoteId ?? string.Empty].Concat(eventsById[tx.GatewayTransactionId ?? string.Empty]).ToList();
            var other = named.Where(e => !string.Equals(e.Gateway, tx.Gateway, StringComparison.OrdinalIgnoreCase)).ToList();
            if (other.Count == 0)
            {
                continue;
            }

            var otherGateways = other.Select(e => e.Gateway.ToLowerInvariant()).Distinct().ToList();
            var ownAlsoPaid = named.Any(e => string.Equals(e.Gateway, tx.Gateway, StringComparison.OrdinalIgnoreCase));
            var single = completedPerQuote.GetValueOrDefault(tx.QuoteId ?? string.Empty) == 1;
            var processed = other.Any(e => e.ProcessingStatus == "completed");
            var correctable = single && otherGateways.Count == 1 && !ownAlsoPaid && processed;
            var detail = correctable ? "Passes the correction rule."
                : !single ? "More than one completed transaction on the order."
                : otherGateways.Count != 1 ? "Several other gateways name this order."
                : ownAlsoPaid ? "The recorded gateway also confirmed a payment (possible double payment)."
                : "The other gateway's event was never processed.";
            rows.Add(new(tx.QuoteId ?? "-", tx.Gateway, otherGateways[0], other[0].GatewayEventId, correctable ? "correctable" : "needs_review", detail));
        }

        return new(transactions.Count, rows.Count(r => r.Verdict == "correctable"), rows.Count(r => r.Verdict == "needs_review"), rows);
    }

    private static string ClipForColumn(string? value, int max)
        => string.IsNullOrEmpty(value) || value.Length <= max ? value ?? string.Empty : value[..max];

    /// <summary>
    /// Once an order is paid, every other checkout attempt still open on it is voided so a late payment on it can never fulfil or
    /// complete anything (it is parked as a duplicate instead). Only the status and metadata change; the attempt's last-updated time is
    /// left alone so the paid transaction stays the newest one of the order. No-op for an order without a quote.
    /// </summary>
    private async Task VoidSupersededIntentsAsync(PaymentTransaction paid, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(paid.QuoteId)
            || !string.Equals(paid.Status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var open = await db.PaymentTransactions
            .Where(x => x.QuoteId == paid.QuoteId && x.Id != paid.Id && x.Status == "pending")
            .ToListAsync(ct);
        foreach (var attempt in open)
        {
            attempt.Status = PaymentGatewayOfRecord.VoidedStatus;
            attempt.MetadataJson = PaymentGatewayOfRecord.RecordVoided(attempt.MetadataJson, paid.Gateway, paid.GatewayTransactionId, now);

            await AddBillingEventIfMissingAsync(new BillingEvent
            {
                Id = $"bill-evt-{Guid.NewGuid():N}",
                UserId = attempt.LearnerUserId,
                QuoteId = paid.QuoteId,
                EventType = "checkout_intent_voided",
                EntityType = "PaymentTransaction",
                EntityId = attempt.GatewayTransactionId,
                PayloadJson = JsonSupport.Serialize(new
                {
                    quoteId = paid.QuoteId,
                    voidedGateway = attempt.Gateway,
                    voidedReference = attempt.GatewayTransactionId,
                    paidThrough = paid.Gateway,
                    paidReference = paid.GatewayTransactionId,
                    note = $"Checkout started on {PaymentGatewayOfRecord.Label(attempt.Gateway)}, not paid; the order was paid through {PaymentGatewayOfRecord.Label(paid.Gateway)}."
                }),
                OccurredAt = now
            }, ct);
        }
    }
}
