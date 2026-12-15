using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AdsFunnel;
using OetLearner.Api.Services.Billing.AdminPaymentAlerts;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing.LandingOrders;

/// <summary>
/// The one authoritative view of every order (landing page, website, app) for the Admin Panel: payment state and fulfilment state are
/// separate, derived from the same ledger the rest of billing uses (<c>BillingQuotes</c>, <c>PaymentTransactions</c>,
/// <c>ManualPaymentRequests</c>). Owner directive of 9 Dec 2026 (docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md): a paid
/// customer is visible the moment the payment is verified, even with no registered account yet.
/// </summary>
public sealed record LandingOrderQuery(
    string? Source = null,
    string? PaymentStatus = null,
    string? FulfilmentStatus = null,
    string? Gateway = null,
    string? Search = null,
    string? Campaign = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Scope = null,
    int Page = 1,
    int PageSize = 25);

public sealed record LandingOrderAnalytics(string Ga4, string? Ga4Note, string Meta, string TikTok);

public sealed record LandingOrderRow(
    string OrderId,
    string Source,
    string SourceLabel,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt,
    string UserId,
    string CustomerName,
    string CustomerEmail,
    string AccountStatus,
    string? Profession,
    string? ExamFormat,
    string Product,
    IReadOnlyList<string> Items,
    string? CouponCode,
    decimal Amount,
    string Currency,
    decimal? PayableAmount,
    string? PayableCurrency,
    string Method,
    string? GatewayReference,
    string? StartedOnNote,
    string PaymentStatus,
    string FulfilmentStatus,
    string? Note,
    decimal RefundedAmount,
    int DuplicatePayments,
    string? Campaign,
    string? UtmSource,
    string? UtmMedium,
    bool HasClickId,
    string? ClickIdType,
    string? LandingPath,
    string AttributionStatus,
    string? ProofId,
    string? ProofStatus,
    bool HasProofFile,
    string? RejectionReason,
    string? InvoiceId,
    int? InvoiceNumber,
    string RegistrationEmail,
    DateTimeOffset? RegistrationEmailAt,
    bool AdminNotified,
    LandingOrderAnalytics Analytics,
    bool IsTest);

public sealed record LandingOrderPage(IReadOnlyList<LandingOrderRow> Items, int Total, int Page, int PageSize);

public sealed record LandingOrderTotals(
    string Currency, int PaidOrders, decimal TotalSales, decimal AttributedSales, decimal UnattributedSales, decimal Refunds, decimal NetReceipts);

public sealed record LandingOrderGroup(
    string Key, string Label, string Currency, int PaidOrders, decimal TotalSales, decimal Refunds, decimal NetReceipts);

public sealed record LandingOrderSummary(
    int Orders,
    int PaidOrders,
    int AwaitingRegistration,
    int PendingVerification,
    int AwaitingPayment,
    int MissingAttribution,
    int DuplicatePayments,
    IReadOnlyList<LandingOrderTotals> Totals,
    IReadOnlyList<LandingOrderGroup> BySource,
    IReadOnlyList<LandingOrderGroup> ByCampaign,
    IReadOnlyList<string> Campaigns);

public sealed record LandingOrderTransactionDto(
    string Id, string Gateway, string GatewayTransactionId, string Status, decimal Amount, string Currency,
    decimal? PayableAmount, string? PayableCurrency, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record LandingOrderProofDto(
    string Id, string Kind, string Status, string Method, string Reference, DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt, bool HasFile, string? AdminNotes);

public sealed record LandingOrderEmailDto(string Code, string Status, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, string? FailureReason);

public sealed record LandingOrderAlertDto(string Kind, string Channel, string Status, DateTimeOffset CreatedAt);

public sealed record LandingOrderTimelineDto(DateTimeOffset At, string Action, string? Actor, string? Detail = null);

public sealed record LandingOrderDetail(
    LandingOrderRow Row,
    IReadOnlyList<LandingOrderTransactionDto> Transactions,
    IReadOnlyList<LandingOrderProofDto> Proofs,
    IReadOnlyList<LandingOrderEmailDto> Emails,
    IReadOnlyList<LandingOrderAlertDto> Alerts,
    IReadOnlyList<LandingOrderTimelineDto> Timeline,
    IReadOnlyDictionary<string, string> Attribution);

public sealed record LandingReconcileRequest(
    IReadOnlyList<string>? OrderIds = null,
    string? Source = null,
    int? SinceDays = null,
    bool Apply = false,
    bool ResendRegistrationEmails = false);

public sealed record LandingReconcileItem(
    string OrderId, string PaymentStatus, string FulfilmentStatus,
    IReadOnlyList<string> Findings, IReadOnlyList<string> Actions, IReadOnlyList<string> Errors);

public sealed record LandingReconcileReport(
    bool Applied, int Checked, int WithFindings, int Repaired, IReadOnlyList<LandingReconcileItem> Items);

public sealed record LandingResendOutcome(string Status, string Message);

/// <summary>The status words of the ledger, and the pure rules that derive them (the SQL filters below mirror these rules).</summary>
public static class LandingOrderStatus
{
    public const string Paid = "paid";
    public const string PartiallyRefunded = "partially_refunded";
    public const string Refunded = "refunded";
    public const string Disputed = "disputed";
    public const string PendingVerification = "pending_verification";
    public const string Rejected = "rejected";
    public const string AwaitingPayment = "awaiting_payment";
    public const string Failed = "failed";

    public const string Activated = "activated";
    public const string AwaitingRegistration = "awaiting_registration";
    public const string PendingFulfilment = "pending_fulfilment";
    public const string NotApplicable = "not_applicable";

    /// <summary>The gateway statuses that mean money reached us at some point (a refund later does not erase that).</summary>
    public static bool IsReceived(string status)
        => status is "completed" or "refunded" or "disputed";

    internal sealed record Tx(string Status);
    internal sealed record Proof(string Status);

    /// <summary>Payment state of one order from its gateway transactions, manual proofs and refunds.</summary>
    internal static string Payment(IReadOnlyCollection<Tx> txs, IReadOnlyCollection<Proof> proofs, decimal receivedAmount, decimal refundedAmount)
    {
        if (txs.Any(t => IsReceived(t.Status)))
        {
            if (txs.Any(t => t.Status == "disputed")) return Disputed;
            if (receivedAmount > 0m && refundedAmount >= receivedAmount) return Refunded;
            if (refundedAmount > 0m) return PartiallyRefunded;
            if (txs.All(t => t.Status != "completed") && txs.Any(t => t.Status == "refunded")) return Refunded;
            return Paid;
        }

        if (proofs.Any(p => p.Status is "pending" or "needs_review")) return PendingVerification;
        if (proofs.Any(p => p.Status is "approved" or "paid")) return Paid;
        if (proofs.Any(p => p.Status == "rejected")) return Rejected;
        if (txs.Any(t => t.Status is "failed" or "voided") && txs.All(t => t.Status != "pending")) return Failed;
        return AwaitingPayment;
    }

    /// <summary>Fulfilment state: whether the paid access was granted, is waiting for the customer to register, or waits for an admin.</summary>
    internal static string Fulfilment(string paymentStatus, bool quoteCompleted, bool heldForSetup)
    {
        if (paymentStatus is not (Paid or PartiallyRefunded or Refunded or Disputed)) return NotApplicable;
        if (quoteCompleted) return Activated;
        return heldForSetup ? AwaitingRegistration : PendingFulfilment;
    }
}

/// <summary>Read side of the order ledger: list, detail, summary, export.</summary>
public sealed class LandingOrderLedgerService(
    LearnerDbContext db,
    LearnerService learner,
    AdminPaymentAlertService alerts,
    IAdsFunnelNotifier notifier,
    ILogger<LandingOrderLedgerService> log)
{
    private const int MaxSummaryOrders = 20000;
    private const int MaxExportRows = 10000;
    private const int IdChunk = 2000;

    private static readonly string[] SetupEmailCodes =
    [
        AdsFunnelEmails.PaymentConfirmedSetup,
        AdsFunnelEmails.ReceiptReceivedSetup,
        AdsFunnelEmails.AccessActivated,
        AdsFunnelEmails.ReceiptRejectedSetup,
    ];

    // Filters

    private IQueryable<BillingQuote> Filtered(LandingOrderQuery q)
    {
        var quotes = db.BillingQuotes.AsNoTracking().AsQueryable();

        var scope = (q.Scope ?? "activity").Trim().ToLowerInvariant();
        quotes = scope switch
        {
            // Every order that has a payment attempt or a receipt: paid, awaiting registration, pending, abandoned, failed.
            "activity" => quotes.Where(x => db.PaymentTransactions.Any(t => t.QuoteId == x.Id) || db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id)),
            "paid" => quotes.Where(x => db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))),
            _ => quotes,
        };

        if (!string.IsNullOrWhiteSpace(q.Source))
        {
            var source = q.Source.Trim().ToLowerInvariant();
            quotes = source == "web_app"
                ? quotes.Where(x => x.Source == null || x.Source == string.Empty)
                : quotes.Where(x => x.Source == source);
        }

        if (q.From is { } from)
        {
            var start = from.ToUniversalTime();
            quotes = quotes.Where(x => x.CreatedAt >= start);
        }
        if (q.To is { } to)
        {
            // A bare date means "through the end of that day".
            var end = (to.TimeOfDay == TimeSpan.Zero ? to.AddDays(1) : to).ToUniversalTime();
            quotes = quotes.Where(x => x.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(q.Gateway))
        {
            var gateway = q.Gateway.Trim().ToLowerInvariant();
            quotes = quotes.Where(x =>
                db.PaymentTransactions.Any(t => t.QuoteId == x.Id && t.Gateway.ToLower() == gateway)
                || db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && r.Method.ToLower() == gateway));
        }

        if (!string.IsNullOrWhiteSpace(q.Campaign))
        {
            // Serialised with the same default serializer that stored it, so escaped characters match.
            var needle = "\"utm_campaign\":" + JsonSerializer.Serialize(q.Campaign.Trim());
            quotes = quotes.Where(x => x.AttributionJson != null && x.AttributionJson.Contains(needle));
        }

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLowerInvariant();
            quotes = quotes.Where(x =>
                x.Id.ToLower().Contains(s)
                || db.Users.Any(u => u.Id == x.UserId && (u.Email.ToLower().Contains(s) || u.DisplayName.ToLower().Contains(s)))
                || db.PaymentTransactions.Any(t => t.QuoteId == x.Id && t.GatewayTransactionId.ToLower().Contains(s))
                || db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && (r.Reference.ToLower().Contains(s) || r.CandidateEmail.ToLower().Contains(s)))
                || (x.AttributionJson != null && x.AttributionJson.ToLower().Contains(s)));
        }

        quotes = ApplyPaymentStatus(quotes, q.PaymentStatus);
        quotes = ApplyFulfilmentStatus(quotes, q.FulfilmentStatus);
        return quotes;
    }

    private IQueryable<BillingQuote> ApplyPaymentStatus(IQueryable<BillingQuote> quotes, string? status)
    {
        switch ((status ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "received":
                return quotes.Where(x => db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")));
            case LandingOrderStatus.PendingVerification:
                return quotes.Where(x => !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))
                    && db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && (r.Status == "pending" || r.Status == "needs_review")));
            case LandingOrderStatus.Rejected:
                return quotes.Where(x => !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))
                    && !db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && (r.Status == "pending" || r.Status == "needs_review" || r.Status == "approved" || r.Status == "paid"))
                    && db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && r.Status == "rejected"));
            case LandingOrderStatus.Failed:
                return quotes.Where(x => !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))
                    && !db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && (r.Status == "pending" || r.Status == "needs_review" || r.Status == "approved" || r.Status == "paid" || r.Status == "rejected"))
                    && db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "failed" || t.Status == "voided"))
                    && !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && t.Status == "pending"));
            case LandingOrderStatus.AwaitingPayment:
                return quotes.Where(x => !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed"))
                    && !db.ManualPaymentRequests.Any(r => r.QuoteId == x.Id && (r.Status == "pending" || r.Status == "needs_review" || r.Status == "approved" || r.Status == "paid" || r.Status == "rejected"))
                    && !(db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "failed" || t.Status == "voided"))
                        && !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && t.Status == "pending")));
            default:
                return quotes;
        }
    }

    private IQueryable<BillingQuote> ApplyFulfilmentStatus(IQueryable<BillingQuote> quotes, string? status)
    {
        switch ((status ?? string.Empty).Trim().ToLowerInvariant())
        {
            case LandingOrderStatus.Activated:
                return quotes.Where(x => x.Status == BillingQuoteStatus.Completed
                    && db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")));
            case LandingOrderStatus.AwaitingRegistration:
                return quotes.Where(x => x.Status != BillingQuoteStatus.Completed && x.ActivationHeldForSetup
                    && db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")));
            case LandingOrderStatus.PendingFulfilment:
                return quotes.Where(x => x.Status != BillingQuoteStatus.Completed && !x.ActivationHeldForSetup
                    && db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")));
            case LandingOrderStatus.NotApplicable:
                return quotes.Where(x => !db.PaymentTransactions.Any(t => t.QuoteId == x.Id && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")));
            default:
                return quotes;
        }
    }

    // List

    public async Task<LandingOrderPage> ListAsync(LandingOrderQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var filtered = Filtered(query);
        var total = await filtered.CountAsync(ct);
        var quotes = await filtered
            .OrderByDescending(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
        return new LandingOrderPage(await BuildRowsAsync(quotes, ct), total, page, pageSize);
    }

    public async Task<LandingOrderDetail?> GetAsync(string orderId, CancellationToken ct)
    {
        var id = (orderId ?? string.Empty).Trim();
        if (id.Length == 0) return null;
        var quote = await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null) return null;
        var row = (await BuildRowsAsync([quote], ct)).Single();

        var txs = await db.PaymentTransactions.AsNoTracking().Where(t => t.QuoteId == id).OrderBy(t => t.CreatedAt).ToListAsync(ct);
        var proofs = await db.ManualPaymentRequests.AsNoTracking().Where(r => r.QuoteId == id).OrderBy(r => r.SubmittedAt).ToListAsync(ct);
        var emails = await db.BillingNotificationDispatchLogs.AsNoTracking()
            .Where(l => l.UserId == quote.UserId && SetupEmailCodes.Contains(l.EventCode) && (l.EventId == id || l.EventId.StartsWith(id + ":")))
            .OrderBy(l => l.CreatedAt)
            .ToListAsync(ct);
        var txIds = txs.Select(t => t.Id).ToList();
        var proofIds = proofs.Select(p => p.Id).ToList();
        var alerts = await db.AdminPaymentAlerts.AsNoTracking()
            .Where(a => a.QuoteId == id || (a.PaymentTransactionId != null && txIds.Contains(a.PaymentTransactionId.Value))
                || (a.ManualPaymentRequestId != null && proofIds.Contains(a.ManualPaymentRequestId)))
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);
        var timeline = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceId == id || proofIds.Contains(a.ResourceId))
            .OrderBy(a => a.OccurredAt)
            .Select(a => new { a.OccurredAt, a.Action, a.ActorName, a.Details })
            .ToListAsync(ct);

        return new LandingOrderDetail(
            row,
            txs.Select(t => new LandingOrderTransactionDto(t.Id.ToString("N"), t.Gateway, t.GatewayTransactionId, t.Status, t.Amount, t.Currency, t.PayableAmount, t.PayableCurrency, t.CreatedAt, t.UpdatedAt)).ToList(),
            proofs.Select(p => new LandingOrderProofDto(p.Id, p.Kind, p.Status, p.Method, p.Reference, p.SubmittedAt, p.ReviewedAt, !string.IsNullOrWhiteSpace(p.ProofUrl), p.AdminNotes)).ToList(),
            emails.Select(e => new LandingOrderEmailDto(e.EventCode, e.Status, e.CreatedAt, e.SentAt, e.FailureReason)).ToList(),
            alerts.Where(a => a.Channel != AdminPaymentAlertKinds.ChannelNone).Select(a => new LandingOrderAlertDto(a.EventKind, a.Channel, a.Status, a.CreatedAt)).ToList(),
            timeline.Select(t => new LandingOrderTimelineDto(t.OccurredAt, t.Action, t.ActorName, t.Action.StartsWith("ads_checkout.activation_") ? t.Details : null)).ToList(),
            WithoutIdentifiers(ReadAttribution(quote.AttributionJson)));
    }

    private static readonly HashSet<string> IdentifierKeys = new(StringComparer.Ordinal)
    {
        "fbclid", "gclid", "ttclid", "wbraid", "gbraid", "msclkid", "first_fbclid", "first_gclid", "first_ttclid", "first_wbraid", "first_gbraid",
        "ga_client_id", "ga_session_id", "fbp", "fbc", "ttp",
    };

    /// <summary>The order detail shows campaign fields only: ad click ids and browser identifiers stay behind the restricted attribution endpoint.</summary>
    private static Dictionary<string, string> WithoutIdentifiers(Dictionary<string, string> attribution)
        => attribution.Where(p => !IdentifierKeys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    /// <summary>The raw stored attribution, including click ids and Google identifiers. Served only to a system admin.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> GetAttributionAsync(string orderId, CancellationToken ct)
    {
        var json = await db.BillingQuotes.AsNoTracking().Where(q => q.Id == orderId).Select(q => q.AttributionJson).FirstOrDefaultAsync(ct);
        return json is null && !await db.BillingQuotes.AsNoTracking().AnyAsync(q => q.Id == orderId, ct) ? null : ReadAttribution(json);
    }

    // Row assembly

    private async Task<IReadOnlyList<LandingOrderRow>> BuildRowsAsync(IReadOnlyList<BillingQuote> quotes, CancellationToken ct)
    {
        if (quotes.Count == 0) return [];
        var ids = quotes.Select(q => q.Id).ToList();
        var userIds = quotes.Select(q => q.UserId).Distinct().ToList();

        var txs = await db.PaymentTransactions.AsNoTracking().Where(t => t.QuoteId != null && ids.Contains(t.QuoteId)).ToListAsync(ct);
        var txIdText = RefundKeys(txs);
        var refunds = txIdText.Count == 0
            ? []
            : await db.OrderRefunds.AsNoTracking().Where(r => r.Status == "succeeded" && txIdText.Contains(r.PaymentTransactionId)).ToListAsync(ct);
        var proofs = await db.ManualPaymentRequests.AsNoTracking().Where(r => r.QuoteId != null && ids.Contains(r.QuoteId)).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email, u.ActiveProfessionId }).ToListAsync(ct);
        var setupPending = (await db.LearnerRegistrationProfiles.AsNoTracking()
                .Where(p => userIds.Contains(p.LearnerUserId) && p.AccountSetupPending)
                .Select(p => p.LearnerUserId).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var goals = (await db.Goals.AsNoTracking().Where(g => userIds.Contains(g.UserId))
                .Select(g => new { g.UserId, g.TargetExamMode, g.UpdatedAt }).ToListAsync(ct))
            .GroupBy(g => g.UserId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First().TargetExamMode, StringComparer.Ordinal);
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.QuoteId != null && ids.Contains(i.QuoteId))
            .Select(i => new { i.Id, i.QuoteId, i.Number, i.IssuedAt }).ToListAsync(ct);
        var emails = await db.BillingNotificationDispatchLogs.AsNoTracking()
            .Where(l => userIds.Contains(l.UserId) && SetupEmailCodes.Contains(l.EventCode))
            .Select(l => new { l.UserId, l.EventCode, l.EventId, l.Status, l.CreatedAt, l.SentAt })
            .ToListAsync(ct);

        var notificationKey = NotificationCatalog.GetKey(NotificationEventKey.AdminOnlinePaymentVerified);
        var txEntityIds = txs.Select(t => t.Id.ToString("N")).ToList();
        var notifiedTx = txEntityIds.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.NotificationEvents.AsNoTracking()
                    .Where(e => e.EventKey == notificationKey && e.EntityType == "payment_transaction" && txEntityIds.Contains(e.EntityId))
                    .Select(e => e.EntityId).Distinct().ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

        var outboxIds = ids.SelectMany(id => new[]
            {
                MarketingIds.OutboxId("g", "p", id), MarketingIds.OutboxId("m", "p", id), MarketingIds.OutboxId("t", "p", id),
            }).ToList();
        var outbox = (await db.AnalyticsEvents.AsNoTracking().Where(e => outboxIds.Contains(e.Id))
                .Select(e => new OutboxRow(e.Id, e.EventName, e.PayloadJson)).ToListAsync(ct))
            .ToDictionary(e => e.Id, e => e, StringComparer.Ordinal);
        var testLearners = await MarketingEventSender.TestLearnerIdsAsync(db, ct);

        var rows = new List<LandingOrderRow>(quotes.Count);
        foreach (var quote in quotes)
        {
            var quoteTxs = txs.Where(t => t.QuoteId == quote.Id).OrderBy(t => t.CreatedAt).ToList();
            var quoteProofs = proofs.Where(p => p.QuoteId == quote.Id).OrderBy(p => p.SubmittedAt).ToList();
            var received = quoteTxs.Where(t => LandingOrderStatus.IsReceived(t.Status)).OrderBy(t => t.UpdatedAt).ToList();
            // One order is counted once: the earliest verified payment is the order's money; any other verified payment is a duplicate.
            var money = received.FirstOrDefault();
            var refundedAmount = money is null ? 0m : RefundedOf(money, refunds);
            var paymentStatus = LandingOrderStatus.Payment(
                quoteTxs.Select(t => new LandingOrderStatus.Tx(t.Status)).ToList(),
                quoteProofs.Where(p => p.Kind == PaymentProofKinds.LearnerUpload).Select(p => new LandingOrderStatus.Proof(p.Status)).ToList(),
                money?.Amount ?? 0m,
                refundedAmount);
            var fulfilment = LandingOrderStatus.Fulfilment(paymentStatus, quote.Status == BillingQuoteStatus.Completed, quote.ActivationHeldForSetup);

            var user = users.FirstOrDefault(u => u.Id == quote.UserId);
            var pending = setupPending.Contains(quote.UserId);
            var proof = quoteProofs.FirstOrDefault(p => p.Kind == PaymentProofKinds.LearnerUpload) ?? quoteProofs.FirstOrDefault();
            var attribution = ReadAttribution(quote.AttributionJson);
            attribution.TryGetValue("utm_campaign", out var campaign);
            attribution.TryGetValue("utm_source", out var utmSource);
            attribution.TryGetValue("utm_medium", out var utmMedium);
            var hasClickId = new[] { "gclid", "gbraid", "wbraid", "fbclid", "ttclid", "msclkid" }.Any(attribution.ContainsKey);
            var attributed = !string.IsNullOrWhiteSpace(campaign) || !string.IsNullOrWhiteSpace(utmSource) || hasClickId;
            // The kind of click id only (never its value), so the ledger shows which ad platform sent the visit.
            var clickIdType = new[] { "gclid", "gbraid", "wbraid", "fbclid", "ttclid", "msclkid" }.FirstOrDefault(attribution.ContainsKey);
            attribution.TryGetValue("landingPath", out var landingPath);
            if (string.IsNullOrWhiteSpace(landingPath)) attribution.TryGetValue("first_landing", out landingPath);

            string product;
            IReadOnlyList<string> items;
            string? coupon = quote.CouponCode;
            try
            {
                var order = ManualPaymentOrder.FromQuote(quote);
                items = order.Items.Select(i => i.Quantity > 1 ? $"{i.Name} x{i.Quantity}" : i.Name).ToList();
                product = items.Count == 0 ? (quote.PlanCode ?? "-") : string.Join("; ", items);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                items = [];
                product = quote.PlanCode ?? "-";
            }

            var methodTx = money ?? quoteTxs.LastOrDefault();
            var method = methodTx is not null
                ? Humanize(methodTx.Gateway) + (string.Equals(methodTx.Gateway, "manual", StringComparison.OrdinalIgnoreCase) && proof is not null ? $" ({Humanize(proof.Method)})" : " (online)")
                : proof is not null ? Humanize(proof.Method) : "-";
            var gatewayReference = methodTx?.GatewayTransactionId ?? proof?.Reference;

            var invoice = invoices.Where(i => i.QuoteId == quote.Id).OrderBy(i => i.IssuedAt).FirstOrDefault();
            var emailLogs = emails
                .Where(e => e.UserId == quote.UserId && (e.EventId == quote.Id || e.EventId.StartsWith(quote.Id + ":", StringComparison.Ordinal))
                    && e.EventCode == AdsFunnelEmails.PaymentConfirmedSetup)
                .OrderByDescending(e => e.CreatedAt)
                .ToList();
            var registrationEmail = fulfilment != LandingOrderStatus.AwaitingRegistration
                ? "not_applicable"
                : emailLogs.Any(e => e.Status == "sent") ? "sent"
                : emailLogs.Count == 0 ? "none"
                : emailLogs[0].Status;
            var registrationEmailAt = emailLogs.FirstOrDefault(e => e.Status == "sent")?.SentAt ?? emailLogs.FirstOrDefault()?.CreatedAt;

            string? note = null;
            if (CartBeneficiary.IsForOther(quote) && fulfilment == LandingOrderStatus.PendingFulfilment)
            {
                note = "Paid for another candidate: waiting for an admin to assign the items.";
            }
            else if (fulfilment == LandingOrderStatus.AwaitingRegistration && !pending)
            {
                note = "Registration is complete; activation is being retried automatically.";
            }

            rows.Add(new LandingOrderRow(
                quote.Id,
                string.IsNullOrWhiteSpace(quote.Source) ? "web_app" : quote.Source!,
                AdminPaymentAlertComposer.SourceLabel(quote.Source),
                quote.CreatedAt,
                money?.UpdatedAt,
                quote.UserId,
                string.IsNullOrWhiteSpace(user?.DisplayName) ? (proof?.CandidateFullName is { Length: > 0 } proofName ? proofName : "-") : user!.DisplayName,
                string.IsNullOrWhiteSpace(user?.Email) ? (proof?.CandidateEmail is { Length: > 0 } proofEmail ? proofEmail : "-") : user!.Email,
                pending ? "registration_pending" : "registered",
                user?.ActiveProfessionId,
                ExamFormatLabel(goals.GetValueOrDefault(quote.UserId)),
                product,
                items,
                coupon,
                quote.TotalAmount,
                quote.Currency,
                methodTx?.PayableAmount ?? proof?.PayableAmount,
                methodTx?.PayableCurrency ?? proof?.PayableCurrency,
                method,
                gatewayReference,
                methodTx is null ? null : PaymentGatewayOfRecord.StartedOnNote(methodTx.MetadataJson),
                paymentStatus,
                fulfilment,
                note,
                refundedAmount,
                Math.Max(0, received.Count - 1),
                campaign,
                utmSource,
                utmMedium,
                hasClickId,
                clickIdType,
                landingPath,
                // "landing_only": the order has a recorded landing page but no campaign parameter or click id, i.e. the visitor genuinely arrived without one.
                // "missing": nothing was recorded at all (never had a campaign is then not distinguishable from lost).
                attributed ? "present" : (attribution.ContainsKey("landingPath") || attribution.ContainsKey("first_landing") ? "landing_only" : "missing"),
                proof?.Id,
                proof?.Status,
                !string.IsNullOrWhiteSpace(proof?.ProofUrl),
                proof is { Status: "rejected" } ? proof.AdminNotes : null,
                invoice?.Id,
                invoice?.Number,
                registrationEmail,
                registrationEmailAt,
                money is not null && notifiedTx.Contains(money.Id.ToString("N")),
                AnalyticsOf(outbox, quote.Id),
                testLearners.Contains(quote.UserId) || quoteTxs.Any(t => t.GatewayTransactionId.Contains("_sandbox_", StringComparison.OrdinalIgnoreCase))));
        }

        return rows;
    }

    private sealed record OutboxRow(string Id, string EventName, string PayloadJson);

    private static LandingOrderAnalytics AnalyticsOf(IReadOnlyDictionary<string, OutboxRow> outbox, string quoteId)
    {
        (string Status, string? Note) Read(string dest)
        {
            if (!outbox.TryGetValue(MarketingIds.OutboxId(dest, "p", quoteId), out var row)) return ("none", null);
            string? note = null;
            try
            {
                var payload = JsonSerializer.Deserialize<MarketingOutboxPayload>(row.PayloadJson);
                note = payload?.Reason ?? payload?.LastError;
            }
            catch (JsonException)
            {
                // An unreadable outbox payload shows the status only.
            }

            return (Short(row.EventName), note);
        }

        var ga = Read("g");
        return new LandingOrderAnalytics(ga.Status, ga.Note, Read("m").Status, Read("t").Status);
    }

    private static string Short(string status) => status switch
    {
        MarketingIds.Pending => "pending",
        MarketingIds.Sent => "sent",
        MarketingIds.Skipped => "skipped",
        MarketingIds.Dead => "failed",
        _ => status,
    };

    /// <summary>
    /// The values an <see cref="OrderRefund"/> may carry in <c>PaymentTransactionId</c>: the refund service stores the gateway's own transaction
    /// id, the Whop refund sweep stores the transaction's row id, so both are searched (as the discount-code reports do).
    /// </summary>
    private static List<string> RefundKeys(IEnumerable<PaymentTransaction> txs)
        => txs.SelectMany(t => new[] { t.Id.ToString(), t.GatewayTransactionId })
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static decimal RefundedOf(PaymentTransaction tx, IReadOnlyCollection<OrderRefund> refunds)
    {
        var rowId = tx.Id.ToString();
        var sum = refunds.Where(r => r.PaymentTransactionId == rowId || r.PaymentTransactionId == tx.GatewayTransactionId).Sum(r => r.Amount);
        return sum == 0m && tx.Status == "refunded" ? tx.Amount : sum;
    }

    internal static Dictionary<string, string> ReadAttribution(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private static string? ExamFormatLabel(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "paper" => "Paper-based",
        "computer" => "Computer-based",
        "home" => "OET@Home",
        "unsure" => "Not sure yet",
        var other => other,
    };

    private static string Humanize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Not recorded";
        var text = key.Replace('_', ' ').Trim();
        return text.Length == 0 ? "Not recorded" : char.ToUpperInvariant(text[0]) + text[1..];
    }

    // Summary

    /// <summary>
    /// Total sales, attributed sales, refunds and net receipts, per currency (never summed across currencies), overall and by source and
    /// campaign. One order counts once (its earliest verified payment); internal test accounts and sandbox payments are left out.
    /// </summary>
    public async Task<LandingOrderSummary> SummaryAsync(LandingOrderQuery query, CancellationToken ct)
    {
        var filtered = Filtered(query);
        var quotes = await filtered
            .OrderByDescending(x => x.CreatedAt)
            .Take(MaxSummaryOrders)
            .Select(x => new { x.Id, x.UserId, x.Source, x.AttributionJson, x.Status, x.ActivationHeldForSetup })
            .ToListAsync(ct);
        var testLearners = await MarketingEventSender.TestLearnerIdsAsync(db, ct);
        quotes = quotes.Where(q => !testLearners.Contains(q.UserId)).ToList();

        var txs = new List<PaymentTransaction>();
        var proofRows = new List<(string QuoteId, string Status)>();
        foreach (var chunk in quotes.Select(q => q.Id).Chunk(IdChunk))
        {
            var part = chunk.ToList();
            txs.AddRange(await db.PaymentTransactions.AsNoTracking().Where(t => t.QuoteId != null && part.Contains(t.QuoteId)).ToListAsync(ct));
            var proofs = await db.ManualPaymentRequests.AsNoTracking()
                .Where(r => r.QuoteId != null && r.Kind == PaymentProofKinds.LearnerUpload && part.Contains(r.QuoteId))
                .Select(r => new { r.QuoteId, r.Status }).ToListAsync(ct);
            proofRows.AddRange(proofs.Select(p => (p.QuoteId!, p.Status)));
        }

        var txIdText = RefundKeys(txs);
        var refunds = new List<OrderRefund>();
        foreach (var chunk in txIdText.Chunk(IdChunk))
        {
            var part = chunk.ToList();
            refunds.AddRange(await db.OrderRefunds.AsNoTracking().Where(r => r.Status == "succeeded" && part.Contains(r.PaymentTransactionId)).ToListAsync(ct));
        }

        var totals = new Dictionary<string, (int Orders, decimal Sales, decimal Attributed, decimal Refunds)>(StringComparer.Ordinal);
        var bySource = new Dictionary<(string Key, string Currency), (int Orders, decimal Sales, decimal Refunds)>();
        var byCampaign = new Dictionary<(string Key, string Currency), (int Orders, decimal Sales, decimal Refunds)>();
        int paidOrders = 0, awaitingRegistration = 0, pendingVerification = 0, awaitingPayment = 0, missingAttribution = 0, duplicates = 0;
        var campaigns = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var quote in quotes)
        {
            var attribution = ReadAttribution(quote.AttributionJson);
            attribution.TryGetValue("utm_campaign", out var campaign);
            if (!string.IsNullOrWhiteSpace(campaign)) campaigns.Add(campaign);
            var quoteTxs = txs.Where(t => t.QuoteId == quote.Id && !t.GatewayTransactionId.Contains("_sandbox_", StringComparison.OrdinalIgnoreCase)).ToList();
            var received = quoteTxs.Where(t => LandingOrderStatus.IsReceived(t.Status)).OrderBy(t => t.UpdatedAt).ToList();
            var proofStatuses = proofRows.Where(p => p.QuoteId == quote.Id).Select(p => new LandingOrderStatus.Proof(p.Status)).ToList();
            var money = received.FirstOrDefault();
            var refunded = money is null ? 0m : RefundedOf(money, refunds);
            var status = LandingOrderStatus.Payment(quoteTxs.Select(t => new LandingOrderStatus.Tx(t.Status)).ToList(), proofStatuses, money?.Amount ?? 0m, refunded);
            if (status == LandingOrderStatus.PendingVerification) pendingVerification++;
            if (status == LandingOrderStatus.AwaitingPayment) awaitingPayment++;
            if (money is null) continue;

            paidOrders++;
            duplicates += received.Count - 1;
            if (LandingOrderStatus.Fulfilment(status, quote.Status == BillingQuoteStatus.Completed, quote.ActivationHeldForSetup) == LandingOrderStatus.AwaitingRegistration) awaitingRegistration++;
            var hasClick = new[] { "gclid", "gbraid", "wbraid", "fbclid", "ttclid", "msclkid" }.Any(attribution.ContainsKey);
            var attributed = !string.IsNullOrWhiteSpace(campaign) || attribution.ContainsKey("utm_source") || hasClick;
            if (!attributed) missingAttribution++;

            var currency = money.Currency.ToUpperInvariant();
            var current = totals.GetValueOrDefault(currency);
            totals[currency] = (current.Orders + 1, current.Sales + money.Amount, current.Attributed + (attributed ? money.Amount : 0m), current.Refunds + refunded);

            var sourceKey = string.IsNullOrWhiteSpace(quote.Source) ? "web_app" : quote.Source!;
            var sg = bySource.GetValueOrDefault((sourceKey, currency));
            bySource[(sourceKey, currency)] = (sg.Orders + 1, sg.Sales + money.Amount, sg.Refunds + refunded);
            var campaignKey = string.IsNullOrWhiteSpace(campaign) ? "(no campaign recorded)" : campaign!;
            var cg = byCampaign.GetValueOrDefault((campaignKey, currency));
            byCampaign[(campaignKey, currency)] = (cg.Orders + 1, cg.Sales + money.Amount, cg.Refunds + refunded);
        }

        return new LandingOrderSummary(
            quotes.Count,
            paidOrders,
            awaitingRegistration,
            pendingVerification,
            awaitingPayment,
            missingAttribution,
            duplicates,
            totals.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new LandingOrderTotals(t.Key, t.Value.Orders, t.Value.Sales, t.Value.Attributed, t.Value.Sales - t.Value.Attributed, t.Value.Refunds, t.Value.Sales - t.Value.Refunds)).ToList(),
            bySource.OrderByDescending(g => g.Value.Sales)
                .Select(g => new LandingOrderGroup(g.Key.Key, AdminPaymentAlertComposer.SourceLabel(g.Key.Key == "web_app" ? null : g.Key.Key), g.Key.Currency, g.Value.Orders, g.Value.Sales, g.Value.Refunds, g.Value.Sales - g.Value.Refunds)).ToList(),
            byCampaign.OrderByDescending(g => g.Value.Sales)
                .Select(g => new LandingOrderGroup(g.Key.Key, g.Key.Key, g.Key.Currency, g.Value.Orders, g.Value.Sales, g.Value.Refunds, g.Value.Sales - g.Value.Refunds)).ToList(),
            campaigns.ToList());
    }

    // Export

    /// <summary>CSV of the filtered orders (never click ids or Google identifiers). A cell that could be read as a spreadsheet formula is neutralised.</summary>
    public async Task<string> ExportCsvAsync(LandingOrderQuery query, CancellationToken ct)
    {
        var quotes = await Filtered(query).OrderByDescending(x => x.CreatedAt).Take(MaxExportRows).ToListAsync(ct);
        var rows = new List<LandingOrderRow>();
        foreach (var chunk in quotes.Chunk(200)) rows.AddRange(await BuildRowsAsync(chunk, ct));

        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(',', new[]
        {
            "Order ID", "Created (UTC)", "Paid (UTC)", "Source", "Campaign", "UTM source", "UTM medium", "Click id type", "Landing page", "Attribution", "Customer", "Email",
            "Account", "Profession", "Exam format", "Product", "Coupon", "Amount", "Currency", "Payable amount", "Payable currency", "Method",
            "Gateway reference", "Payment status", "Fulfilment status", "Refunded", "Duplicate payments", "Receipt", "Invoice",
            "Registration e-mail", "Admin notified", "GA4", "Meta", "TikTok", "Test account",
        }.Select(Csv)));
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(',', new[]
            {
                r.OrderId, Utc(r.CreatedAt), r.PaidAt is { } p ? Utc(p) : "", r.SourceLabel, r.Campaign ?? "", r.UtmSource ?? "", r.UtmMedium ?? "", r.ClickIdType ?? "", r.LandingPath ?? "", r.AttributionStatus,
                r.CustomerName, r.CustomerEmail, r.AccountStatus, r.Profession ?? "", r.ExamFormat ?? "", r.Product, r.CouponCode ?? "",
                r.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), r.Currency,
                r.PayableAmount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "", r.PayableCurrency ?? "", r.Method,
                r.GatewayReference ?? "", r.PaymentStatus, r.FulfilmentStatus,
                r.RefundedAmount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), r.DuplicatePayments.ToString(System.Globalization.CultureInfo.InvariantCulture),
                r.ProofStatus ?? "", r.InvoiceNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
                r.RegistrationEmail, r.AdminNotified ? "yes" : "no", r.Analytics.Ga4, r.Analytics.Meta, r.Analytics.TikTok, r.IsTest ? "yes" : "no",
            }.Select(Csv)));
        }

        return sb.ToString();
    }

    private static string Utc(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    private static string Csv(string? value)
    {
        var text = value ?? string.Empty;
        // A cell starting with = + - @ (or a tab / carriage return) is read as a formula by a spreadsheet: make it plain text.
        if (text.Length > 0 && (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')) text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    // Reconciliation

    private const int MaxReconcileOrders = 200;
    private const string ResendAction = "ads_checkout.setup_email_resent";
    private const string RetryAction = "ads_checkout.setup_email_retry";

    /// <summary>
    /// Repairs paid orders that are not fully visible or not fully progressed, without asking any customer to pay again or upload a
    /// receipt, and without granting anything twice: the missing admin receipt, the missing Admin Panel notification, an order whose
    /// customer already registered but was never activated, and (only when asked) the registration e-mail that was never delivered.
    /// <paramref name="request"/>.Apply false returns the same findings and changes nothing. Every action is idempotent.
    /// </summary>
    public async Task<LandingReconcileReport> ReconcileAsync(
        LandingReconcileRequest request, string actorId, string actorName, CancellationToken ct)
    {
        List<string> orderIds;
        if (request.OrderIds is { Count: > 0 })
        {
            orderIds = request.OrderIds
                .Select(id => (id ?? string.Empty).Trim())
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Take(MaxReconcileOrders)
                .ToList();
        }
        else
        {
            var since = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(request.SinceDays ?? 120, 1, 730));
            var source = string.IsNullOrWhiteSpace(request.Source) ? "ads_page" : request.Source.Trim().ToLowerInvariant();
            orderIds = await Filtered(new LandingOrderQuery(Source: source, Scope: "paid", From: since))
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => x.Id)
                .Take(MaxReconcileOrders)
                .ToListAsync(ct);
        }

        var items = new List<LandingReconcileItem>();
        foreach (var orderId in orderIds)
        {
            ct.ThrowIfCancellationRequested();
            items.Add(await ReconcileOneAsync(orderId, request.Apply, request.ResendRegistrationEmails, actorId, actorName, ct));
        }

        var report = new LandingReconcileReport(
            request.Apply,
            items.Count,
            items.Count(i => i.Findings.Count > 0),
            items.Count(i => i.Actions.Count > 0),
            items);

        if (request.Apply)
        {
            db.ChangeTracker.Clear();
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = actorId,
                ActorName = actorName,
                Action = "billing.landing_orders_reconciled",
                ResourceType = "BillingQuote",
                ResourceId = items.Count == 1 ? items[0].OrderId : "bulk",
                Details = JsonSerializer.Serialize(new
                {
                    checkedOrders = report.Checked,
                    withFindings = report.WithFindings,
                    repaired = report.Repaired,
                    items = items.Where(i => i.Actions.Count > 0 || i.Errors.Count > 0)
                        .Select(i => new { i.OrderId, i.Actions, i.Errors }),
                }),
            });
            await db.SaveChangesAsync(ct);
        }

        return report;
    }

    private async Task<LandingReconcileItem> ReconcileOneAsync(
        string orderId, bool apply, bool resendEmails, string actorId, string actorName, CancellationToken ct)
    {
        var findings = new List<string>();
        var actions = new List<string>();
        var errors = new List<string>();
        db.ChangeTracker.Clear();

        var quote = await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == orderId, ct);
        if (quote is null)
        {
            return new LandingReconcileItem(orderId, "unknown", "unknown", ["order_not_found"], [], []);
        }

        var row = (await BuildRowsAsync([quote], ct)).Single();
        var txs = await db.PaymentTransactions.AsNoTracking().Where(t => t.QuoteId == orderId).OrderBy(t => t.UpdatedAt).ToListAsync(ct);
        var receiptTxIds = (await db.ManualPaymentRequests.AsNoTracking()
                .Where(r => r.QuoteId == orderId && r.PaymentTransactionId != null)
                .Select(r => r.PaymentTransactionId!.Value)
                .ToListAsync(ct))
            .ToHashSet();
        var money = txs.FirstOrDefault(t => LandingOrderStatus.IsReceived(t.Status));

        if (money is not null)
        {
            if (money.Amount != quote.TotalAmount || !string.Equals(money.Currency, quote.Currency, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add("amount_differs_from_order");
            }
            if (row.DuplicatePayments > 0)
            {
                findings.Add($"duplicate_payments:{row.DuplicatePayments}");
            }
            if (row.Analytics.Ga4 == "failed")
            {
                findings.Add("ga4_purchase_failed");
            }
        }

        // 1. The admin receipt: an online payment with no proof row is invisible in the Payment proofs list.
        if (money is { Status: "completed" } && !string.Equals(money.Gateway, "manual", StringComparison.OrdinalIgnoreCase) && !receiptTxIds.Contains(money.Id))
        {
            findings.Add("missing_admin_receipt");
            if (apply)
            {
                await TryActionAsync("admin_receipt_created", async () => await learner.EnsurePaymentReceiptAsync(money.Id, ct), actions, errors);
            }
        }

        // 2. The Admin Panel notification (bell) of a verified online payment.
        if (money is { Status: "completed" } && !string.Equals(money.Gateway, "manual", StringComparison.OrdinalIgnoreCase) && !row.AdminNotified)
        {
            findings.Add("missing_admin_notification");
            if (apply)
            {
                await TryActionAsync("admin_notification_created", async () => await alerts.EnsureOnlinePaymentNotificationAsync(money.Id, ct), actions, errors);
            }
        }

        // 3. The customer registered, but the held order was never released.
        if (row.FulfilmentStatus == LandingOrderStatus.AwaitingRegistration && row.AccountStatus == "registered")
        {
            findings.Add("registered_but_not_activated");
            if (apply)
            {
                var before = actions.Count;
                await TryActionAsync("order_activated", async () => await learner.ActivateHeldOrdersAsync(quote.UserId, ct) > 0, actions, errors);
                // Not activated and no exception here: the release itself failed or was skipped (see the audit event ads_checkout.activation_failed).
                if (actions.Count == before && errors.Count == 0) errors.Add("order_activated_not_completed");
            }
        }

        // 4. The customer has not registered and never received the link: report it, and re-send only when asked.
        if (row.FulfilmentStatus == LandingOrderStatus.AwaitingRegistration && row.AccountStatus == "registration_pending"
            && row.RegistrationEmail is "none" or "failed" or "queued")
        {
            findings.Add("registration_email_not_delivered");
            if (apply && resendEmails)
            {
                await TryActionAsync(
                    "registration_email_resent",
                    async () => (await ResendRegistrationEmailAsync(orderId, actorId, actorName, automatic: false, ct)).Status == "sent",
                    actions, errors);
            }
        }

        db.ChangeTracker.Clear();
        return new LandingReconcileItem(orderId, row.PaymentStatus, row.FulfilmentStatus, findings, actions, errors);
    }

    private async Task TryActionAsync(string name, Func<Task<bool>> action, List<string> actions, List<string> errors)
    {
        try
        {
            if (await action()) actions.Add(name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One failing repair never stops the others, and nothing is half-applied: the payment record is untouched.
            log.LogError(ex, "Landing order reconciliation action {Action} failed.", name);
            errors.Add($"{name}_failed");
            db.ChangeTracker.Clear();
        }
    }

    // Registration e-mail

    /// <summary>
    /// E-mails the customer of a paid order that is waiting for registration the secure "complete your registration" link again.
    /// A customer who has registered meanwhile gets their order released instead. Sent under a fresh dedupe id, so the earlier
    /// (possibly failed) send never blocks it; throttled to one manual send every 2 minutes.
    /// </summary>
    public async Task<LandingResendOutcome> ResendRegistrationEmailAsync(
        string orderId, string actorId, string actorName, bool automatic, CancellationToken ct)
    {
        var quote = await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == orderId, ct);
        if (quote is null) return new LandingResendOutcome("not_found", "That order does not exist.");
        if (!await db.PaymentTransactions.AsNoTracking().AnyAsync(t => t.QuoteId == quote.Id && t.Status == "completed", ct))
        {
            return new LandingResendOutcome("not_paid", "No verified payment is recorded for this order, so there is no registration to complete yet.");
        }
        if (quote.Status == BillingQuoteStatus.Completed)
        {
            return new LandingResendOutcome("already_activated", "This order is already activated.");
        }

        var pending = await db.LearnerRegistrationProfiles.AsNoTracking()
            .AnyAsync(p => p.LearnerUserId == quote.UserId && p.AccountSetupPending, ct);
        if (!pending)
        {
            var activated = await learner.ActivateHeldOrdersAsync(quote.UserId, ct);
            return activated > 0
                ? new LandingResendOutcome("activated", "The customer had already registered, so the order has now been activated.")
                : new LandingResendOutcome("already_registered", "The customer has already registered; the order is released automatically.");
        }

        var now = DateTimeOffset.UtcNow;
        if (!automatic)
        {
            var cutoff = now.AddMinutes(-2);
            if (await db.AuditEvents.AsNoTracking().AnyAsync(a => a.ResourceId == quote.Id && (a.Action == ResendAction || a.Action == RetryAction) && a.OccurredAt >= cutoff, ct))
            {
                return new LandingResendOutcome("too_soon", "A registration e-mail was sent for this order less than 2 minutes ago.");
            }
        }

        var eventId = $"{quote.Id}:{(automatic ? "retry" : "resend")}:{now:yyyyMMddHHmmssfff}";
        await notifier.SendAsync(AdsFunnelEmails.PaymentConfirmedSetup, quote, ct, null, eventId);
        var sent = await db.BillingNotificationDispatchLogs.AsNoTracking()
            .Where(l => l.UserId == quote.UserId && l.EventCode == AdsFunnelEmails.PaymentConfirmedSetup && l.EventId == eventId)
            .OrderByDescending(l => l.CreatedAt)
            .Select(l => new { l.Status, l.FailureReason })
            .FirstOrDefaultAsync(ct);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorName,
            Action = automatic ? RetryAction : ResendAction,
            ResourceType = "BillingQuote",
            ResourceId = quote.Id,
            Details = JsonSerializer.Serialize(new { quoteId = quote.Id, result = sent?.Status ?? "not_sent" }),
        });
        await db.SaveChangesAsync(ct);

        return sent?.Status switch
        {
            "sent" => new LandingResendOutcome("sent", "The registration e-mail was sent."),
            null => new LandingResendOutcome("not_sent", "Nothing was sent: the registration e-mail template is not active."),
            var status => new LandingResendOutcome(status, "The e-mail could not be delivered" + (string.IsNullOrWhiteSpace(sent!.FailureReason) ? "." : ": " + sent.FailureReason)),
        };
    }

    /// <summary>
    /// Automatic retry (run by the payment alert worker): a paid order whose customer is still unregistered and whose registration
    /// e-mail was never delivered is e-mailed again, spaced and capped by the Payment alerts settings, so a mail problem never strands
    /// a paid customer. Returns how many e-mails were delivered.
    /// </summary>
    public async Task<int> RetrySetupEmailsAsync(int maxOrders, CancellationToken ct)
    {
        var maxRetries = Tunables.PaymentAlertsSetupEmailRetries.Value;
        if (maxRetries <= 0) return 0;
        var spacing = TimeSpan.FromMinutes(Tunables.PaymentAlertsSetupEmailRetryMinutes.Value);
        var now = DateTimeOffset.UtcNow;
        var paidBefore = now - spacing;

        var candidates = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.ActivationHeldForSetup && q.Status != BillingQuoteStatus.Completed
                && db.LearnerRegistrationProfiles.Any(p => p.LearnerUserId == q.UserId && p.AccountSetupPending)
                && db.PaymentTransactions.Any(t => t.QuoteId == q.Id && t.Status == "completed" && t.UpdatedAt <= paidBefore)
                && !db.BillingNotificationDispatchLogs.Any(l => l.UserId == q.UserId && l.EventCode == AdsFunnelEmails.PaymentConfirmedSetup
                    && l.Status == "sent" && (l.EventId == q.Id || l.EventId.StartsWith(q.Id + ":"))))
            .OrderBy(q => q.CreatedAt)
            .Take(Math.Max(1, maxOrders))
            .Select(q => q.Id)
            .ToListAsync(ct);

        var delivered = 0;
        foreach (var id in candidates)
        {
            var attempts = await db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceId == id && a.Action == RetryAction)
                .Select(a => a.OccurredAt)
                .ToListAsync(ct);
            if (attempts.Count >= maxRetries) continue;
            if (attempts.Count > 0 && attempts.Max() > now - spacing) continue;
            var outcome = await ResendRegistrationEmailAsync(id, "system", "system:registration-email-retry", automatic: true, ct);
            if (outcome.Status == "sent") delivered++;
        }

        return delivered;
    }
}
