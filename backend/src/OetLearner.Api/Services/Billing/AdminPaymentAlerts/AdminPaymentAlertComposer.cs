using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing.AdminPaymentAlerts;

/// <summary>
/// The ONLY admin recipient of payment e-mails (owner spec 1 Dec 2026, pages 3 and 18: "Send all admin payment emails ONLY to
/// support@oetwithdrhesham.co.uk ... no other admin To / CC / BCC"). A hard owner rule, so a code constant, never an admin field.
/// </summary>
public static class AdminPaymentAlertRecipients
{
    public const string Email = "support@oetwithdrhesham.co.uk";
}

/// <summary>Alert kinds and statuses stored on <see cref="AdminPaymentAlert"/>.</summary>
public static class AdminPaymentAlertKinds
{
    public const string ReceiptSubmitted = "receipt_submitted";
    public const string PaymentConfirmed = "payment_confirmed";
    public const string ReceiptApproved = "receipt_approved";
    public const string ReceiptRejected = "receipt_rejected";
    public const string SlaReminder = "sla_reminder";
    /// <summary>A verified online payment whose customer has still not finished registration (docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md).</summary>
    public const string RegistrationPending = "registration_pending";
    /// <summary>A verified online payment whose order still waits for an admin to approve it (Master Catalogue Flow A). Reminder only; it never releases the order.</summary>
    public const string ApprovalPending = "approval_pending";
    public const string Test = "test";
    public const string Watermark = "watermark";

    public const string ChannelEmail = "email";
    public const string ChannelWhatsApp = "whatsapp";
    public const string ChannelNone = "none";
}

/// <summary>
/// One composed alert: the e-mail subject + HTML and the six-line WhatsApp text (one template value per line). The last four values
/// feed the in-app Admin Panel notification of the same event (order, customer, amount line and a plain-text summary).
/// </summary>
public sealed record AdminPaymentAlertContent(
    string Subject,
    string Html,
    string WhatsAppText,
    string? QuoteId,
    string? ManualPaymentRequestId,
    Guid? PaymentTransactionId,
    string? OrderId = null,
    string? CustomerName = null,
    string? AmountLine = null,
    string? PlainText = null);

/// <summary>
/// Builds admin payment alerts from database facts only (spec page 3): order id, customer name + email, profession and exam
/// format, product(s), amount + currency (and the payable amount / currency / rate when different), method, source + campaign,
/// status, timestamp in UTC and Europe/London, and the authenticated admin link. Never a receipt file, proof URL, OTP or any
/// other private data.
/// </summary>
public sealed class AdminPaymentAlertComposer(LearnerDbContext db)
{
    /// <summary>The WhatsApp template body takes these six values, in this order (one line each in <see cref="AdminPaymentAlertContent.WhatsAppText"/>).</summary>
    public static readonly string[] WhatsAppLabels = ["Order", "Customer", "Products", "Amount", "Method", "Status"];

    private sealed record Facts(
        string Kind,
        string OrderId,
        string? QuoteId,
        string CustomerName,
        string CustomerEmail,
        string? Profession,
        string? ExamFormat,
        IReadOnlyList<string> Products,
        decimal Amount,
        string Currency,
        decimal? PayableAmount,
        string? PayableCurrency,
        decimal? FxRate,
        string Method,
        string? Source,
        string? Campaign,
        string Status,
        string? Reason,
        DateTimeOffset At,
        string AdminLink,
        string? ManualPaymentRequestId,
        Guid? PaymentTransactionId);

    public async Task<AdminPaymentAlertContent> ForManualRequestAsync(
        ManualPaymentRequest row, string kind, int? reminderNumber, DateTimeOffset now, CancellationToken ct)
    {
        var quote = await LoadQuoteAsync(row.QuoteId, row.UserId, ct);
        var order = quote is not null ? ManualPaymentOrder.FromQuote(quote) : ManualPaymentOrder.FromRow(row);
        var (profession, examFormat) = await ProfileAsync(row.UserId, row.ProfessionId, ct);
        var method = await MethodLabelAsync(row.Method, ct);
        var (source, campaign) = Attribution(quote);

        var status = kind switch
        {
            AdminPaymentAlertKinds.ReceiptApproved => "Approved",
            AdminPaymentAlertKinds.ReceiptRejected => "Rejected",
            AdminPaymentAlertKinds.SlaReminder => $"Pending verification - waiting {WaitingFor(now - row.SubmittedAt)}" + (reminderNumber is { } n ? $" (reminder {n})" : string.Empty),
            _ => "Pending verification",
        };
        var at = kind switch
        {
            AdminPaymentAlertKinds.ReceiptApproved or AdminPaymentAlertKinds.ReceiptRejected => row.ReviewedAt ?? now,
            AdminPaymentAlertKinds.SlaReminder => now,
            _ => row.SubmittedAt,
        };

        var facts = new Facts(
            kind,
            order.OrderId,
            row.QuoteId,
            string.IsNullOrWhiteSpace(row.CandidateFullName) ? "-" : row.CandidateFullName,
            string.IsNullOrWhiteSpace(row.CandidateEmail) ? "-" : row.CandidateEmail,
            profession,
            examFormat,
            ProductLines(order),
            order.TotalAmount,
            order.Currency,
            row.PayableAmount,
            row.PayableCurrency,
            row.FxRate,
            method,
            source,
            campaign,
            status,
            kind == AdminPaymentAlertKinds.ReceiptRejected && !string.IsNullOrWhiteSpace(row.AdminNotes) ? row.AdminNotes : null,
            at,
            AdminLink(row.Id, order.OrderId),
            row.Id,
            row.PaymentTransactionId);
        return Render(facts);
    }

    public async Task<AdminPaymentAlertContent> ForTransactionAsync(
        PaymentTransaction tx, CancellationToken ct, string kind = AdminPaymentAlertKinds.PaymentConfirmed, string? status = null)
    {
        var quote = await LoadQuoteAsync(tx.QuoteId, tx.LearnerUserId, ct);
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == tx.LearnerUserId)
            .Select(u => new { u.DisplayName, u.Email, u.ActiveProfessionId })
            .FirstOrDefaultAsync(ct);
        var (profession, examFormat) = await ProfileAsync(tx.LearnerUserId, user?.ActiveProfessionId, ct);
        var (source, campaign) = Attribution(quote);
        var receiptId = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.PaymentTransactionId == tx.Id)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);

        IReadOnlyList<string> products;
        string orderId;
        if (quote is not null)
        {
            var order = ManualPaymentOrder.FromQuote(quote);
            products = ProductLines(order);
            orderId = order.OrderId;
        }
        else
        {
            products = [string.IsNullOrWhiteSpace(tx.ProductId) ? "OET order" : tx.ProductId!];
            orderId = tx.QuoteId ?? tx.Id.ToString("N");
        }

        var facts = new Facts(
            kind,
            orderId,
            tx.QuoteId,
            string.IsNullOrWhiteSpace(user?.DisplayName) ? "-" : user!.DisplayName,
            string.IsNullOrWhiteSpace(user?.Email) ? "-" : user!.Email,
            profession,
            examFormat,
            products,
            tx.Amount,
            tx.Currency,
            tx.PayableAmount,
            tx.PayableCurrency,
            tx.FxRate,
            // The gateway that confirmed the money; an abandoned attempt on another gateway stays visible (docs/BILLING.md section 19).
            Humanize(tx.Gateway) + " (online)"
                + (PaymentGatewayOfRecord.StartedOnNote(tx.MetadataJson) is { } startedOn ? $" - {startedOn}" : string.Empty),
            source,
            campaign,
            status ?? "Payment confirmed",
            null,
            tx.UpdatedAt,
            AdminLink(receiptId, orderId, onlinePayment: true),
            receiptId,
            tx.Id);
        return Render(facts);
    }

    /// <summary>A clearly labelled test message with sample values (no customer data).</summary>
    public AdminPaymentAlertContent ForTest(DateTimeOffset now)
        => Render(new Facts(
            AdminPaymentAlertKinds.Test,
            "TEST-ORDER",
            null,
            "Test customer",
            "test@example.com",
            "medicine",
            "Computer-based",
            ["Test package"],
            1m,
            "GBP",
            null,
            null,
            null,
            "Test method",
            "Ads Landing Page",
            "test",
            "Test - no action needed",
            null,
            now,
            AdminLink(null, "TEST-ORDER"),
            null,
            null));

    private static AdminPaymentAlertContent Render(Facts f)
    {
        var subject = f.Kind switch
        {
            AdminPaymentAlertKinds.ReceiptSubmitted => "New payment receipt submitted - action required",
            AdminPaymentAlertKinds.PaymentConfirmed => $"Payment confirmed - {Money(f.Amount, f.Currency)} - {f.CustomerName}",
            AdminPaymentAlertKinds.ReceiptApproved => $"Payment approved - order {f.OrderId}",
            AdminPaymentAlertKinds.ReceiptRejected => $"Payment rejected - order {f.OrderId}",
            AdminPaymentAlertKinds.SlaReminder => $"Reminder: payment receipt still waiting for verification - order {f.OrderId}",
            AdminPaymentAlertKinds.RegistrationPending => $"Paid order still waiting for the customer to register - order {f.OrderId}",
            AdminPaymentAlertKinds.ApprovalPending => $"Paid order still waiting for your approval - order {f.OrderId}",
            _ => "Test: admin payment alert",
        };
        if (subject.Length > 300) subject = subject[..297] + "...";

        var amountLine = Money(f.Amount, f.Currency);
        if (f.PayableAmount is { } payable && !string.IsNullOrWhiteSpace(f.PayableCurrency)
            && !string.Equals(f.PayableCurrency, f.Currency, StringComparison.OrdinalIgnoreCase))
        {
            amountLine += $" (payable {Money(payable, f.PayableCurrency!)}"
                + (f.FxRate is { } rate ? $" at 1 {f.Currency} = {rate.ToString("0.####", CultureInfo.InvariantCulture)} {f.PayableCurrency}" : string.Empty)
                + ")";
        }

        var statusLine = f.Reason is null ? f.Status : $"{f.Status} - reason: {f.Reason}";
        var rows = new List<(string Label, string Value)>
        {
            ("Order ID", f.OrderId),
            ("Customer", f.CustomerName),
            ("Email", f.CustomerEmail),
            ("Profession", f.Profession ?? "-"),
            ("Exam format", f.ExamFormat ?? "-"),
            ("Product(s)", string.Join("\n", f.Products)),
            ("Amount", amountLine),
            ("Method", f.Method),
            ("Source", f.Source ?? "-"),
            ("Campaign", f.Campaign ?? "-"),
            ("Status", statusLine),
            ("Time (UTC)", f.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC"),
            ("Time (Europe/London)", LondonTime.Format(f.At)),
        };

        var html = new StringBuilder();
        html.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#111\">");
        html.Append("<h2 style=\"margin:0 0 12px;font-size:18px\">").Append(Enc(subject)).Append("</h2>");
        if (f.Kind is AdminPaymentAlertKinds.ReceiptSubmitted or AdminPaymentAlertKinds.SlaReminder)
        {
            html.Append("<p style=\"margin:0 0 12px\">A customer uploaded payment evidence. Verify that the funds arrived, then approve or reject it in Admin. Nothing has been activated yet.</p>");
        }
        if (f.Kind == AdminPaymentAlertKinds.RegistrationPending)
        {
            html.Append("<p style=\"margin:0 0 12px\">The payment is confirmed and recorded. Access is granted automatically when the customer finishes registration. Open the order to resend the registration e-mail.</p>");
        }
        if (f.Kind == AdminPaymentAlertKinds.ApprovalPending)
        {
            html.Append("<p style=\"margin:0 0 12px\">The payment is confirmed and recorded, but the purchased access has not been released yet. Open the order in Admin, check it and approve it. This reminder does not release anything.</p>");
        }
        html.Append("<table cellpadding=\"6\" cellspacing=\"0\" style=\"border-collapse:collapse;border:1px solid #ddd\">");
        foreach (var (label, value) in rows)
        {
            html.Append("<tr><td style=\"border:1px solid #ddd;background:#f6f6f6;font-weight:bold;vertical-align:top\">")
                .Append(Enc(label))
                .Append("</td><td style=\"border:1px solid #ddd\">")
                .Append(Enc(value).Replace("\n", "<br>", StringComparison.Ordinal))
                .Append("</td></tr>");
        }
        html.Append("</table>");
        html.Append("<p style=\"margin:16px 0\"><a href=\"").Append(Enc(f.AdminLink))
            .Append("\" style=\"background:#5b21b6;color:#fff;padding:10px 16px;border-radius:6px;text-decoration:none\">Open in Admin</a></p>");
        html.Append("<p style=\"margin:0;color:#666;font-size:12px\">Sign in as an admin to view the receipt. Receipt files are never attached to alerts.</p>");
        html.Append("</div>");

        // WhatsApp carries no e-mail address, no receipt and no private data (owner, 2 Dec 2026): the customer's name, the package, the
        // amount, the method, the order and the source, plus the sign-in-protected admin link. The six template values keep their order.
        var whatsApp = string.Join("\n",
            Line("Order", f.OrderId),
            Line("Customer", f.CustomerName),
            Line("Products", string.Join("; ", f.Products)),
            Line("Amount", amountLine),
            Line("Method", f.Method),
            Line("Status", $"{statusLine} | Source: {f.Source ?? SourceLabel(null)} | Open in Admin: {f.AdminLink}"));

        var plain = string.Join("\n", rows.Where(r => r.Label is not ("Email" or "Time (UTC)" or "Time (Europe/London)")).Select(r => $"{r.Label}: {r.Value}"));
        return new AdminPaymentAlertContent(subject, html.ToString(), whatsApp, f.QuoteId, f.ManualPaymentRequestId, f.PaymentTransactionId,
            f.OrderId, f.CustomerName, amountLine, plain);
    }

    /// <summary>One WhatsApp template value: no line breaks, tabs or long space runs (Meta refuses them), at most 900 characters.</summary>
    private static string Line(string label, string value)
    {
        var clean = string.Join(' ', (value ?? string.Empty).Split(new[] { '\r', '\n', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) clean = "-";
        if (clean.Length > 900) clean = clean[..897] + "...";
        return $"{label}: {clean}";
    }

    /// <summary>The six template values of a stored WhatsApp text (the part after "Label: " on each line).</summary>
    public static IReadOnlyList<string> WhatsAppParameters(string text)
    {
        var lines = (text ?? string.Empty).Split('\n');
        var values = new List<string>();
        foreach (var label in WhatsAppLabels)
        {
            var prefix = label + ": ";
            var line = lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
            values.Add(line is null ? "-" : line[prefix.Length..].Trim() is { Length: > 0 } v ? v : "-");
        }
        return values;
    }

    /// <summary>
    /// The Admin Panel link of an alert. An uploaded receipt that waits for review opens its review screen on the Payment proofs
    /// tab. A verified ONLINE payment opens the all-orders ledger on that order (incident of 9 Dec 2026: the old link landed on
    /// the Payment proofs tab, whose default filter shows only pending uploads, so a paid order looked missing).
    /// </summary>
    private static string AdminLink(string? proofId, string orderId, bool onlinePayment = false)
    {
        var baseUrl = (Tunables.PaymentAlertsAdminBaseUrl.Value ?? string.Empty).Trim().TrimEnd('/');
        if (baseUrl.Length == 0) baseUrl = "https://app.oetwithdrhesham.co.uk";
        if (onlinePayment)
        {
            return $"{baseUrl}/admin/billing/orders?view=orders&tab=orders&q={Uri.EscapeDataString(orderId)}";
        }

        var link = $"{baseUrl}/admin/billing/orders?view=orders&tab=proofs&q={Uri.EscapeDataString(orderId)}";
        return string.IsNullOrWhiteSpace(proofId) ? link : $"{link}&paymentId={Uri.EscapeDataString(proofId)}";
    }

    private async Task<BillingQuote?> LoadQuoteAsync(string? quoteId, string userId, CancellationToken ct)
        => string.IsNullOrWhiteSpace(quoteId)
            ? null
            : await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct);

    private async Task<(string? Profession, string? ExamFormat)> ProfileAsync(string userId, string? professionId, CancellationToken ct)
    {
        var profession = professionId;
        if (string.IsNullOrWhiteSpace(profession))
        {
            profession = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ActiveProfessionId).FirstOrDefaultAsync(ct);
        }
        var mode = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderByDescending(g => g.UpdatedAt)
            .Select(g => g.TargetExamMode)
            .FirstOrDefaultAsync(ct);
        var examFormat = mode?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "paper" => "Paper-based",
            "computer" => "Computer-based",
            "home" => "OET@Home",
            "unsure" => "Not sure yet",
            var other => other,
        };
        return (string.IsNullOrWhiteSpace(profession) ? null : profession, examFormat);
    }

    private async Task<string> MethodLabelAsync(string? methodKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(methodKey)) return "Not recorded";
        var methods = await db.PaymentMethodConfigs.AsNoTracking().Select(m => new { m.Key, m.Label }).ToListAsync(ct);
        var match = methods.FirstOrDefault(m => string.Equals(m.Key, methodKey, StringComparison.OrdinalIgnoreCase));
        return match?.Label ?? Humanize(methodKey);
    }

    private static IReadOnlyList<string> ProductLines(ManualPaymentOrderSummary order)
        => order.Items.Select(i => i.Quantity > 1 ? $"{i.Name} x{i.Quantity}" : i.Name).ToList();

    /// <summary>Source and utm campaign from the order (null when unknown). Lenient about the attribution JSON's key spelling.</summary>
    internal static (string? Source, string? Campaign) Attribution(BillingQuote? quote)
    {
        if (quote is null) return (null, null);
        var source = SourceLabel(quote.Source);
        string? utmSource = null;
        string? campaign = null;
        if (!string.IsNullOrWhiteSpace(quote.AttributionJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(quote.AttributionJson);
                utmSource = Find(doc.RootElement, "utmsource");
                campaign = Find(doc.RootElement, "utmcampaign") ?? Find(doc.RootElement, "campaign");
            }
            catch (JsonException)
            {
                // Unreadable attribution never blocks an alert.
            }
        }
        if (utmSource is not null)
        {
            source = source is null ? utmSource : $"{source} ({utmSource})";
        }
        return (source, campaign);
    }

    /// <summary>Where an order came from, in words an admin recognises ("Ads Landing Page"); an order with no stored source is a Web App order.</summary>
    internal static string SourceLabel(string? source) => (source ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "ads_page" => "Ads Landing Page",
        "website" => "Website",
        "app" => "Mobile or desktop app",
        "" => "Web App",
        var other => other,
    };

    private static string? Find(JsonElement element, string normalizedName, int depth = 0)
    {
        if (element.ValueKind != JsonValueKind.Object || depth > 2) return null;
        foreach (var property in element.EnumerateObject())
        {
            var name = property.Name.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
            if (string.Equals(name, normalizedName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String
                && property.Value.GetString() is { Length: > 0 } value)
            {
                return value.Length > 200 ? value[..200] : value;
            }
        }
        foreach (var property in element.EnumerateObject())
        {
            if (Find(property.Value, normalizedName, depth + 1) is { } nested) return nested;
        }
        return null;
    }

    internal static string WaitingFor(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "under a minute";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min";
        return $"{(int)span.TotalHours} h {span.Minutes} min";
    }

    private static string Money(decimal amount, string currency) => ManualPaymentOrder.Money(amount, currency);

    private static string Enc(string value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string Humanize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Not recorded";
        var text = key.Replace('_', ' ').Trim();
        return text.Length == 0 ? "Not recorded" : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
