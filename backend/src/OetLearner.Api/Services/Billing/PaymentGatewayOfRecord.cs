using System.Globalization;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// What the payment webhook path does when the gateway that sent a verified event is not the gateway the matched
/// payment transaction was stamped with (owner bug report 9 Dec 2026: a Whop payment was recorded
/// as Fawaterak because the buyer had clicked Fawaterak first).
/// </summary>
public enum GatewayOfRecordVerdict
{
    /// <summary>The event belongs to the transaction's own gateway: the normal path.</summary>
    Proceed,

    /// <summary>A verified completed payment, referenced by the site's quote id, reached a pending or failed checkout that was started on
    /// another gateway: the gateway that took the money becomes the gateway of record, and the abandoned attempt is kept in the metadata.</summary>
    Relabel,

    /// <summary>Money arrived for an order that is already paid (or on a checkout that was voided): nothing is fulfilled again and the
    /// event is parked as a duplicate for an admin to refund.</summary>
    DuplicatePayment,

    /// <summary>A failed, pending or other non-money event from a gateway that does not own this transaction says nothing about it.</summary>
    IgnoreEvent,

    /// <summary>Anything else that crosses gateways (a refund or dispute, an id that is not the site's quote id): fail closed, like an amount mismatch.</summary>
    FailClosed,
}

/// <summary>
/// The gateway of record of a payment is the gateway that CONFIRMED the money, never the one the buyer clicked first
/// (docs/BILLING.md section 19). One pure rule decides every cross-gateway event, plus the metadata that keeps the
/// abandoned attempt visible as "started on X, not paid".
/// </summary>
public static class PaymentGatewayOfRecord
{
    /// <summary>A checkout attempt that was still open when the order was paid another way. Never fulfils anything.</summary>
    public const string VoidedStatus = "voided";

    private const string StartedOnGatewayKey = "startedOnGateway";
    private const string StartedOnReferenceKey = "startedOnReference";
    private const string HandoverAtKey = "gatewayHandoverAt";
    private const string VoidedByGatewayKey = "voidedByGateway";
    private const string VoidedByReferenceKey = "voidedByReference";
    private const string VoidedAtKey = "voidedAt";

    public static GatewayOfRecordVerdict Decide(
        string? transactionGateway,
        string? transactionStatus,
        string? transactionQuoteId,
        string? eventGateway,
        string? eventTransactionId,
        bool completedPayment,
        bool refundOrDispute)
    {
        if (Is(transactionStatus, VoidedStatus))
        {
            return completedPayment
                ? GatewayOfRecordVerdict.DuplicatePayment
                : refundOrDispute ? GatewayOfRecordVerdict.FailClosed : GatewayOfRecordVerdict.IgnoreEvent;
        }

        if (Is(transactionGateway, eventGateway))
        {
            return GatewayOfRecordVerdict.Proceed;
        }

        if (refundOrDispute)
        {
            return GatewayOfRecordVerdict.FailClosed;
        }

        if (!completedPayment)
        {
            return GatewayOfRecordVerdict.IgnoreEvent;
        }

        if (Is(transactionStatus, "completed"))
        {
            return GatewayOfRecordVerdict.DuplicatePayment;
        }

        // Only the site's own random quote id proves which order a foreign gateway is paying for. A provider's numeric invoice or
        // order id can collide across gateways, so an id that is not the quote id never relabels anything.
        var namesTheQuote = !string.IsNullOrWhiteSpace(transactionQuoteId)
            && string.Equals(eventTransactionId, transactionQuoteId, StringComparison.Ordinal);
        return namesTheQuote && (Is(transactionStatus, "pending") || Is(transactionStatus, "failed"))
            ? GatewayOfRecordVerdict.Relabel
            : GatewayOfRecordVerdict.FailClosed;
    }

    /// <summary>Metadata of a transaction relabelled to the confirming gateway: the abandoned attempt (gateway + its reference) stays on record.</summary>
    public static string RecordHandover(string? metadataJson, string startedGateway, string startedReference, DateTimeOffset at)
    {
        var bag = Bag(metadataJson);
        bag[StartedOnGatewayKey] = startedGateway;
        bag[StartedOnReferenceKey] = startedReference;
        bag[HandoverAtKey] = at.ToString("O", CultureInfo.InvariantCulture);
        return JsonSupport.Serialize(bag);
    }

    /// <summary>Metadata of a checkout attempt voided because the order was paid through another transaction.</summary>
    public static string RecordVoided(string? metadataJson, string paidGateway, string paidReference, DateTimeOffset at)
    {
        var bag = Bag(metadataJson);
        bag[VoidedByGatewayKey] = paidGateway;
        bag[VoidedByReferenceKey] = paidReference;
        bag[VoidedAtKey] = at.ToString("O", CultureInfo.InvariantCulture);
        return JsonSupport.Serialize(bag);
    }

    /// <summary>The gateway and reference the buyer started this payment on, when a different gateway confirmed it.</summary>
    public static (string Gateway, string Reference)? StartedOn(string? metadataJson)
    {
        var bag = Bag(metadataJson);
        var gateway = Text(bag, StartedOnGatewayKey);
        return string.IsNullOrWhiteSpace(gateway) ? null : (gateway, Text(bag, StartedOnReferenceKey) ?? string.Empty);
    }

    /// <summary>The transaction that paid the order a voided attempt belonged to.</summary>
    public static (string Gateway, string Reference)? VoidedBy(string? metadataJson)
    {
        var bag = Bag(metadataJson);
        var gateway = Text(bag, VoidedByGatewayKey);
        return string.IsNullOrWhiteSpace(gateway) ? null : (gateway, Text(bag, VoidedByReferenceKey) ?? string.Empty);
    }

    /// <summary>"started on Fawaterak, not paid" for a payment that another gateway confirmed; null when the payment never changed gateway.</summary>
    public static string? StartedOnNote(string? metadataJson)
        => StartedOn(metadataJson) is { } started ? $"started on {Label(started.Gateway)}, not paid" : null;

    public static string Label(string? gateway)
    {
        var key = (gateway ?? string.Empty).Trim().ToLowerInvariant();
        return key switch
        {
            "" => "an unknown gateway",
            "paypal" => "PayPal",
            "easykash" => "EasyKash",
            "paytabs" => "PayTabs",
            "checkoutcom" => "Checkout.com",
            _ => char.ToUpperInvariant(key[0]) + key[1..],
        };
    }

    public static string MismatchMessage(string? transactionGateway, string? eventGateway)
        => $"Gateway mismatch: the event came from {Label(eventGateway)} but this payment is recorded on {Label(transactionGateway)}. Nothing was applied.";

    private static bool Is(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, object?> Bag(string? metadataJson)
        => JsonSupport.Deserialize<Dictionary<string, object?>>(metadataJson, []);

    private static string? Text(Dictionary<string, object?> bag, string key)
        => bag.TryGetValue(key, out var value) ? value?.ToString() : null;
}
