using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// A manual-payment rule the learner (or admin) broke. It is an <see cref="InvalidOperationException"/> so every
/// existing catch keeps working, and it carries a stable <see cref="Code"/> the endpoint returns so a client can
/// tell "no method chosen" from "no proof uploaded" without parsing text.
/// </summary>
public sealed class ManualPaymentException : InvalidOperationException
{
    public string Code { get; }

    public ManualPaymentException(string code, string message) : base(message)
    {
        Code = code;
    }
}

/// <summary>One purchased line of a locked checkout order (amounts in the order currency).</summary>
public sealed record ManualPaymentOrderItem(
    string Kind,
    string Code,
    string Name,
    int Quantity,
    decimal ListAmount,
    decimal DiscountAmount,
    decimal PayableAmount);

/// <summary>
/// The order a manual payment is for, read from the IMMUTABLE checkout quote (never from the cart, never from the
/// subscription's primary plan). The same summary feeds the shared message, the admin review screen, the admin
/// notification and the activation routine, so every channel lists the same items.
/// </summary>
public sealed record ManualPaymentOrderSummary(
    string OrderId,
    string Currency,
    IReadOnlyList<ManualPaymentOrderItem> Items,
    decimal SubtotalAmount,
    decimal DiscountAmount,
    decimal TotalAmount,
    string? CouponCode,
    string? BeneficiaryName = null,
    string? BeneficiaryEmail = null,
    string? BeneficiaryNote = null);

/// <summary>Everything the shared message names about one submission.</summary>
public sealed record ManualPaymentMessageInput(
    ManualPaymentOrderSummary Order,
    string MethodLabel,
    string? ReceivingAccount,
    string? Reference,
    string ProofId,
    string LearnerName,
    string LearnerEmail);

/// <summary>Pure rules: order snapshot -> items, and the message that lists every one of them.</summary>
public static class ManualPaymentOrder
{
    /// <summary>The wording of the status line. A screenshot is a claim, never a verified payment.</summary>
    public const string PendingVerificationStatus = "Pending Verification";

    private static readonly Regex TemplateToken = new(
        @"\{(name|email|course|amount|currency|reference|items|total|method|account|proofId|orderId|status)\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The order exactly as it was priced and locked at checkout.</summary>
    public static ManualPaymentOrderSummary FromQuote(BillingQuote quote)
    {
        var items = ReadSnapshotItems(quote.SnapshotJson);
        if (items.Count == 0)
        {
            items = ReadCatalogItems(quote.SnapshotJson);
        }
        if (items.Count == 0)
        {
            items.Add(new ManualPaymentOrderItem(
                "plan",
                quote.PlanCode ?? "order",
                string.IsNullOrWhiteSpace(quote.PlanCode) ? "OET order" : quote.PlanCode!,
                1,
                quote.SubtotalAmount,
                quote.DiscountAmount,
                quote.TotalAmount));
        }

        var beneficiary = CartBeneficiary.FromQuote(quote);
        return new ManualPaymentOrderSummary(
            quote.Id,
            quote.Currency,
            items,
            quote.SubtotalAmount,
            quote.DiscountAmount,
            quote.TotalAmount,
            string.IsNullOrWhiteSpace(quote.CouponCode) ? null : quote.CouponCode,
            beneficiary?.Name,
            beneficiary?.Email,
            beneficiary?.Note);
    }

    /// <summary>A proof with no saved quote: the only truth is what the proof row recorded.</summary>
    public static ManualPaymentOrderSummary FromRow(ManualPaymentRequest row)
        => new(
            row.Id,
            row.Currency,
            [
                new ManualPaymentOrderItem(
                    "plan",
                    row.CourseId ?? "order",
                    string.IsNullOrWhiteSpace(row.CourseName) ? "OET order" : row.CourseName,
                    1,
                    row.AmountAmount,
                    0m,
                    row.AmountAmount),
            ],
            row.AmountAmount,
            0m,
            row.AmountAmount,
            null);

    /// <summary>One line naming every item, clamped to the proof row's course-name column (128).</summary>
    public static string CourseSummary(IReadOnlyList<ManualPaymentOrderItem> items)
    {
        var joined = string.Join(" + ", items.Select(i => i.Name.Trim()).Where(n => n.Length > 0));
        if (joined.Length == 0)
        {
            return "OET order";
        }
        return joined.Length <= 128 ? joined : joined[..125] + "...";
    }

    public static string Money(decimal amount, string currency)
        => $"{amount.ToString("0.00", CultureInfo.InvariantCulture)} {currency}".Trim();

    /// <summary>
    /// The shareable text (WhatsApp / copy / admin alert). Dynamic: it enumerates every purchased item of the order,
    /// whatever the combination. An admin-configured template (Admin &gt; Settings &gt; Support) is honoured, and when
    /// it has no <c>{items}</c> placeholder the full purchased-items block is appended so no channel can drop an item.
    /// </summary>
    public static string BuildMessage(ManualPaymentMessageInput input, string? adminTemplate = null)
    {
        if (!string.IsNullOrWhiteSpace(adminTemplate))
        {
            var rendered = RenderTemplate(adminTemplate.Trim(), input);
            return adminTemplate.Contains("{items}", StringComparison.OrdinalIgnoreCase)
                ? rendered
                : $"{rendered}\n\n{BuildDetailsBlock(input)}";
        }

        return string.Join(
            "\n",
            "Hello OET team,",
            "I have submitted my payment proof for the following order:",
            string.Empty,
            BuildDetailsBlock(input),
            string.Empty,
            string.IsNullOrWhiteSpace(input.Order.BeneficiaryEmail)
                ? "Please verify receipt of the funds and activate all purchased items after approval."
                : "Please verify receipt of the funds and hold the purchased items for assignment to the candidate named above.");
    }

    /// <summary>Items, totals, method, reference, proof, order and learner lines (no greeting, no closing).</summary>
    public static string BuildDetailsBlock(ManualPaymentMessageInput input)
    {
        var order = input.Order;
        var lines = new List<string> { "Purchased items" };
        lines.AddRange(BuildItemLines(order));
        if (!string.IsNullOrWhiteSpace(order.BeneficiaryEmail))
        {
            // The buyer is not the candidate: nothing is granted to the buyer, an admin assigns the items to this person.
            lines.Add($"FOR ANOTHER CANDIDATE: {order.BeneficiaryName} <{order.BeneficiaryEmail}> - hold for admin assignment");
            if (!string.IsNullOrWhiteSpace(order.BeneficiaryNote))
            {
                lines.Add($"Buyer's note: {order.BeneficiaryNote}");
            }
        }
        if (order.DiscountAmount > 0m)
        {
            lines.Add($"Subtotal: {Money(order.SubtotalAmount, order.Currency)}");
            lines.Add(string.IsNullOrWhiteSpace(order.CouponCode)
                ? $"Discount: -{Money(order.DiscountAmount, order.Currency)}"
                : $"Discount ({order.CouponCode}): -{Money(order.DiscountAmount, order.Currency)}");
        }
        lines.Add($"Total order amount: {Money(order.TotalAmount, order.Currency)}");
        lines.Add($"Manual payment method: {input.MethodLabel}");
        if (!string.IsNullOrWhiteSpace(input.ReceivingAccount))
        {
            lines.Add($"Receiving account: {input.ReceivingAccount}");
        }
        if (!string.IsNullOrWhiteSpace(input.Reference))
        {
            lines.Add($"Transfer reference: {input.Reference}");
        }
        lines.Add($"Proof: Uploaded to platform - {input.ProofId}");
        lines.Add($"Order ID: {order.OrderId}");
        lines.Add($"Name: {input.LearnerName}");
        lines.Add($"Registered email: {input.LearnerEmail}");
        lines.Add($"Status: {PendingVerificationStatus}");
        return string.Join("\n", lines);
    }

    /// <summary>"1. Name x2 - 120.00 GBP" for every item, at the price before any code (the discount is its own line).</summary>
    public static IEnumerable<string> BuildItemLines(ManualPaymentOrderSummary order)
    {
        var index = 1;
        foreach (var item in order.Items)
        {
            var name = item.Quantity > 1 ? $"{item.Name} x{item.Quantity}" : item.Name;
            yield return $"{index}. {name} - {Money(item.ListAmount, order.Currency)}";
            index++;
        }
    }

    private static string RenderTemplate(string template, ManualPaymentMessageInput input)
    {
        var order = input.Order;
        return TemplateToken.Replace(template, match => match.Groups[1].Value.ToLowerInvariant() switch
        {
            "name" => input.LearnerName,
            "email" => input.LearnerEmail,
            "course" => CourseSummary(order.Items),
            "amount" or "total" => Money(order.TotalAmount, order.Currency),
            "currency" => order.Currency,
            "reference" => input.Reference ?? string.Empty,
            "items" => string.Join("\n", BuildItemLines(order)),
            "method" => input.MethodLabel,
            "account" => input.ReceivingAccount ?? string.Empty,
            "proofid" => input.ProofId,
            "orderid" => order.OrderId,
            "status" => PendingVerificationStatus,
            _ => string.Empty,
        });
    }

    private static List<ManualPaymentOrderItem> ReadSnapshotItems(string? snapshotJson)
    {
        var items = new List<ManualPaymentOrderItem>();
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return items;
        }

        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return items;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "items", StringComparison.OrdinalIgnoreCase)
                    || property.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var lines = JsonSupport.Deserialize<List<BillingQuoteLineItem>>(property.Value.GetRawText(), []);
                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line.Name) && string.IsNullOrWhiteSpace(line.Code))
                    {
                        continue;
                    }

                    var discount = Math.Max(0m, line.DiscountAmount ?? 0m);
                    items.Add(new ManualPaymentOrderItem(
                        line.Kind ?? "item",
                        line.Code ?? string.Empty,
                        string.IsNullOrWhiteSpace(line.Name) ? line.Code! : line.Name,
                        Math.Max(1, line.Quantity),
                        line.Amount,
                        discount,
                        line.PayableAmount ?? Math.Max(0m, line.Amount - discount)));
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable snapshot falls through to the catalogue block and then to the single-line fallback.
        }

        return items;
    }

    /// <summary>Quotes saved before the line items were stored carry the catalogue block only.</summary>
    private static List<ManualPaymentOrderItem> ReadCatalogItems(string? snapshotJson)
    {
        var items = new List<ManualPaymentOrderItem>();
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return items;
        }

        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !TryGet(document.RootElement, "catalog", out var catalog)
                || catalog.ValueKind != JsonValueKind.Object)
            {
                return items;
            }

            if (TryGet(catalog, "plan", out var plan) && plan.ValueKind == JsonValueKind.Object)
            {
                items.Add(CatalogItem("plan", plan));
            }
            if (TryGet(catalog, "addOns", out var addOns) && addOns.ValueKind == JsonValueKind.Array)
            {
                foreach (var addOn in addOns.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
                {
                    items.Add(CatalogItem("addon", addOn));
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return items;
    }

    private static ManualPaymentOrderItem CatalogItem(string kind, JsonElement element)
    {
        var code = TryGet(element, "code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? string.Empty : string.Empty;
        var name = TryGet(element, "name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? code : code;
        var price = TryGet(element, "price", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDecimal(out var d) ? d : 0m;
        return new ManualPaymentOrderItem(kind, code, string.IsNullOrWhiteSpace(name) ? code : name, 1, price, 0m, price);
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>The order, the chosen destination and the shareable message for one proof row.</summary>
public sealed record ManualPaymentOrderView(
    ManualPaymentOrderSummary Order,
    string MethodLabel,
    string? ReceivingAccount,
    string? ShareMessage,
    string? WhatsAppUrl);

public interface IManualPaymentPresenter
{
    /// <summary>Order, method and message for each row (keyed by proof id). Two queries for the whole page, never one per row.</summary>
    Task<IReadOnlyDictionary<string, ManualPaymentOrderView>> PresentAsync(
        IReadOnlyCollection<ManualPaymentRequest> rows, CancellationToken ct);

    /// <summary>The locked order behind one of the caller's own quotes; null when it does not exist or is not theirs.</summary>
    Task<ManualPaymentOrderSummary?> OrderForQuoteAsync(string userId, string quoteId, CancellationToken ct);

    /// <summary>The label / receiving account of a configured method key, or null for an unknown key.</summary>
    Task<(string Label, string? ReceivingAccount)?> DescribeMethodAsync(string methodKey, CancellationToken ct);
}

public sealed class ManualPaymentPresenter : IManualPaymentPresenter
{
    /// <summary>Same fallback the quote builder uses when no support number is configured.</summary>
    private const string FallbackSupportNumber = "447961725989";

    private readonly LearnerDbContext _db;
    private readonly IRuntimeSettingsProvider? _runtimeSettings;

    public ManualPaymentPresenter(LearnerDbContext db, IRuntimeSettingsProvider? runtimeSettings = null)
    {
        _db = db;
        _runtimeSettings = runtimeSettings;
    }

    public async Task<IReadOnlyDictionary<string, ManualPaymentOrderView>> PresentAsync(
        IReadOnlyCollection<ManualPaymentRequest> rows, CancellationToken ct)
    {
        var result = new Dictionary<string, ManualPaymentOrderView>(StringComparer.Ordinal);
        if (rows.Count == 0)
        {
            return result;
        }

        var quoteIds = rows
            .Select(r => r.QuoteId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var quotes = quoteIds.Count == 0
            ? new Dictionary<string, BillingQuote>(StringComparer.Ordinal)
            : await _db.BillingQuotes.AsNoTracking()
                .Where(q => quoteIds.Contains(q.Id))
                .ToDictionaryAsync(q => q.Id, q => q, StringComparer.Ordinal, ct);

        // The configured destinations are a handful of rows; one read serves every row whatever its key casing.
        var methods = (await _db.PaymentMethodConfigs.AsNoTracking().ToListAsync(ct))
            .GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var (supportNumber, template) = rows.Any(r => r.Kind == PaymentProofKinds.LearnerUpload)
            ? await ReadSupportAsync(ct)
            : (FallbackSupportNumber, (string?)null);

        // A system receipt names the gateway that CONFIRMED the payment; when the buyer started on another one, that abandoned attempt
        // stays visible as "started on X, not paid" (docs/BILLING.md section 19).
        var receiptTransactionIds = rows
            .Where(r => r.Kind == PaymentProofKinds.GatewayReceipt && r.PaymentTransactionId.HasValue)
            .Select(r => r.PaymentTransactionId!.Value)
            .Distinct()
            .ToList();
        var startedOnNotes = new Dictionary<Guid, string>();
        if (receiptTransactionIds.Count > 0)
        {
            var handedOver = await _db.PaymentTransactions.AsNoTracking()
                .Where(t => receiptTransactionIds.Contains(t.Id) && t.MetadataJson != null && t.MetadataJson.Contains("startedOnGateway"))
                .Select(t => new { t.Id, t.MetadataJson })
                .ToListAsync(ct);
            foreach (var handover in handedOver)
            {
                if (PaymentGatewayOfRecord.StartedOnNote(handover.MetadataJson) is { } note)
                {
                    startedOnNotes[handover.Id] = note;
                }
            }
        }

        foreach (var row in rows)
        {
            var order = row.QuoteId is { Length: > 0 } quoteId
                && quotes.TryGetValue(quoteId, out var quote)
                && string.Equals(quote.UserId, row.UserId, StringComparison.Ordinal)
                    ? ManualPaymentOrder.FromQuote(quote)
                    : ManualPaymentOrder.FromRow(row);

            methods.TryGetValue(row.Method ?? string.Empty, out var method);
            var label = method?.Label ?? Humanize(row.Method);
            if (row.PaymentTransactionId is { } receiptTransactionId && startedOnNotes.TryGetValue(receiptTransactionId, out var startedOn))
            {
                label = $"{label} ({startedOn})";
            }

            var account = method is null ? null : Describe(method);

            string? message = null;
            string? whatsApp = null;
            if (row.Kind == PaymentProofKinds.LearnerUpload)
            {
                message = ManualPaymentOrder.BuildMessage(
                    new ManualPaymentMessageInput(
                        order,
                        label,
                        account,
                        string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference,
                        row.Id,
                        row.CandidateFullName,
                        row.CandidateEmail),
                    template);
                whatsApp = $"https://wa.me/{supportNumber}?text={Uri.EscapeDataString(message)}";
            }

            result[row.Id] = new ManualPaymentOrderView(order, label, account, message, whatsApp);
        }

        return result;
    }

    public async Task<ManualPaymentOrderSummary?> OrderForQuoteAsync(string userId, string quoteId, CancellationToken ct)
    {
        var quote = await _db.BillingQuotes.AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct);
        return quote is null ? null : ManualPaymentOrder.FromQuote(quote);
    }

    public async Task<(string Label, string? ReceivingAccount)?> DescribeMethodAsync(string methodKey, CancellationToken ct)
    {
        var all = await _db.PaymentMethodConfigs.AsNoTracking().ToListAsync(ct);
        var method = all.FirstOrDefault(m => string.Equals(m.Key, methodKey, StringComparison.OrdinalIgnoreCase));
        return method is null ? null : (method.Label, Describe(method));
    }

    private async Task<(string Number, string? Template)> ReadSupportAsync(CancellationToken ct)
    {
        try
        {
            if (_runtimeSettings is null)
            {
                return (FallbackSupportNumber, null);
            }

            var support = (await _runtimeSettings.GetAsync(ct)).Support;
            var digits = string.Concat((support.WhatsAppNumber ?? FallbackSupportNumber).Where(char.IsDigit));
            return (digits.Length == 0 ? FallbackSupportNumber : digits, support.WhatsAppProofTemplate);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable settings row must never remove the message: use the built-in number and wording.
            return (FallbackSupportNumber, null);
        }
    }

    internal static string? Describe(PaymentMethodConfig method)
    {
        var parts = new[] { method.Detail, method.Meta }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim());
        var text = string.Join(" · ", parts);
        return text.Length == 0 ? null : text;
    }

    private static string Humanize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "Not recorded";
        }

        var text = key.Replace('_', ' ').Trim();
        return text.Length == 0 ? "Not recorded" : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
