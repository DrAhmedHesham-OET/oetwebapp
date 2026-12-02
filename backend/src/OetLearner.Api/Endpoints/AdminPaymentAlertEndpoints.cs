using System.Globalization;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AdsFunnel;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Billing.AdminPaymentAlerts;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Ads funnel P0 (owner spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md section 1): the learner "manual method shown" call
/// (payable amount + one payment-instructions e-mail per order) and the admin payment alert log, resend and test.
/// Mapped from <see cref="BillingExpansionEndpoints"/> so the learner route shares the <c>/v1/billing</c> group.
/// </summary>
public static class AdminPaymentAlertEndpoints
{
    public const string InitiatedTemplateCode = "manual_payment_initiated";
    private const string InitiatedAuditAction = "manual_payment.initiated";

    public static IEndpointRouteBuilder MapAdminPaymentAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/billing/payment-alerts");
        admin.MapGet("/", ListAlerts).RequireAuthorization("AdminBillingRead");
        admin.MapPost("/{id}/resend", ResendAlert).WithAdminWrite("AdminBillingMarkPaidWrite");
        admin.MapPost("/test", SendTestAlert).WithAdminWrite("AdminBillingMarkPaidWrite");
        return app;
    }

    // ── Learner: a manual method was shown for an order ───────────────

    /// <summary>
    /// <c>POST /v1/billing/manual-payments/initiate</c> { quoteId, method }. Checks the order is the caller's and still open and
    /// the method is an ACTIVE configured one, returns the payable amount when the method takes another currency, remembers the
    /// chosen method (audit) and, ONCE per order and only to a verified address, e-mails the order, the payment instructions as
    /// configured and a secure link back to upload the receipt.
    /// </summary>
    internal static async Task<Results<Ok<ManualPaymentInitiateResponse>, ApiErrorResult>> InitiateManualPayment(
        HttpContext http,
        ManualPaymentInitiateRequest request,
        LearnerDbContext db,
        IPayableAmountService payableAmounts,
        IBillingNotificationDispatcher notifier,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        var log = loggers.CreateLogger("OetLearner.Api.Endpoints.AdminPaymentAlertEndpoints");
        var userId = UserId(http);
        var quoteId = request?.QuoteId?.Trim();
        var methodKey = request?.Method?.Trim();
        if (string.IsNullOrEmpty(quoteId))
        {
            return new ApiErrorResult(400, "manual_payment_order_required", "quoteId is required.");
        }
        if (string.IsNullOrEmpty(methodKey))
        {
            return new ApiErrorResult(400, "manual_payment_method_required", "Choose how you will pay.");
        }

        var quote = await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct);
        if (quote is null)
        {
            return new ApiErrorResult(404, "manual_payment_order_not_found", "We could not find this order. Go back to checkout and choose the payment method again.");
        }
        if (quote.Status == BillingQuoteStatus.Completed)
        {
            return new ApiErrorResult(400, "manual_payment_order_closed", "This order has already been paid and activated.");
        }

        var methods = await db.PaymentMethodConfigs.AsNoTracking().ToListAsync(ct);
        var method = methods.FirstOrDefault(m => m.IsActive && !ManualPaymentMethods.IsAutomaticGateway(m.Key)
            && string.Equals(m.Key, methodKey, StringComparison.OrdinalIgnoreCase));
        if (method is null)
        {
            return new ApiErrorResult(400, "manual_payment_method_unavailable",
                "That payment method is not available right now. Choose one of the payment methods shown on the page.");
        }

        // Ads orders are paid in their own currency only (owner, 2 Dec 2026): refused here, before any receipt is uploaded.
        if (quote.Source == "ads_page" && !OetLearner.Api.Services.AdsFunnel.AdsCurrency.ManualMethodTakes(method.Category, quote.Currency))
        {
            return new ApiErrorResult(400, "manual_payment_currency_mismatch",
                $"This payment method is not available for an order in {quote.Currency}. Please choose another payment method.");
        }

        PayableAmount? payable = null;
        var payableUnavailable = false;
        try
        {
            payable = await payableAmounts.ForManualMethodAsync(quote.TotalAmount, quote.Currency, method.Key, ct, quote.Id);
        }
        catch (FxUnavailableException ex)
        {
            // No live rate: the page says so (it must not let the customer pay a wrong amount) and no e-mail goes out without the figure.
            payableUnavailable = true;
            log.LogWarning(ex, "No exchange rate for the payable amount of order {QuoteId} ({Method}).", quote.Id, method.Key);
        }

        var order = ManualPaymentOrder.FromQuote(quote);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.DisplayName }).FirstOrDefaultAsync(ct);
        var now = DateTimeOffset.UtcNow;

        // Duplicate-payment protection (owner brief 1 Dec 2026): when a receipt is already waiting (or the package was already
        // paid) on this order or a duplicate of it, nothing is remembered or e-mailed and the page says "do not pay again".
        var paymentStatus = await DuplicatePaymentGuard.StatusAsync(db, quote, ct);
        if (!paymentStatus.IsOpen)
        {
            return TypedResults.Ok(new ManualPaymentInitiateResponse(
                order.OrderId,
                method.Key,
                payable is null ? null : new ManualPaymentPayableDto(payable.Amount, payable.Currency, payable.FxRate),
                await DuplicatePaymentGuard.InstructionsEmailSentAsync(db, quote, InitiatedTemplateCode, ct),
                payableUnavailable,
                paymentStatus.Code,
                paymentStatus.CoveringOrderId));
        }

        // Remember the chosen method (only when it changed, so showing the page again writes nothing).
        var lastMethod = await db.AuditEvents.AsNoTracking()
            .Where(a => a.Action == InitiatedAuditAction && a.ResourceId == quote.Id)
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => a.Details)
            .FirstOrDefaultAsync(ct);
        if (!string.Equals(lastMethod, method.Key, StringComparison.Ordinal))
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = userId,
                ActorName = string.IsNullOrWhiteSpace(user?.DisplayName) ? "Learner" : user!.DisplayName,
                Action = InitiatedAuditAction,
                ResourceType = "BillingQuote",
                ResourceId = quote.Id,
                Details = method.Key,
            });
            await db.SaveChangesAsync(ct);
        }

        // Once per genuine purchase attempt: reopening or refreshing checkout builds a new order id for the same package, so the
        // e-mail is deduplicated on customer + package (and its link keeps resuming the first order), not on the order id alone.
        var emailSent = await DuplicatePaymentGuard.InstructionsEmailSentAsync(db, quote, InitiatedTemplateCode, ct);
        if (!emailSent && !payableUnavailable && !await db.BillingNotificationDispatchLogs.AnyAsync(
                l => l.UserId == userId && l.EventCode == InitiatedTemplateCode && l.EventId == quote.Id, ct))
        {
            var verified = await db.AccountsForUser(userId)
                .Where(a => a.DeletedAt == null)
                .Select(a => a.EmailVerifiedAt)
                .FirstOrDefaultAsync(ct);
            if (verified is not null)
            {
                try
                {
                    var resumeUrl = await ResumeUrlAsync(http, userId, quote.Id, method.Key, log, ct);
                    var vars = InitiatedEmailVariables(user?.DisplayName, order, method, payable, resumeUrl);
                    await notifier.DispatchAsync(new BillingNotificationEvent(InitiatedTemplateCode, quote.Id, userId, vars), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A second tap racing the first hits the dispatch log's unique key; any other failure only loses the e-mail.
                    log.LogWarning(ex, "Payment instructions e-mail for order {QuoteId} was not sent.", quote.Id);
                    db.ChangeTracker.Clear();
                }
                emailSent = await DuplicatePaymentGuard.InstructionsEmailSentAsync(db, quote, InitiatedTemplateCode, ct);
            }
        }

        return TypedResults.Ok(new ManualPaymentInitiateResponse(
            order.OrderId,
            method.Key,
            payable is null ? null : new ManualPaymentPayableDto(payable.Amount, payable.Currency, payable.FxRate),
            emailSent,
            payableUnavailable));
    }

    /// <summary>The signed resume link (password-less ads accounts get a session); a plain link when the link service is absent.</summary>
    private static async Task<string> ResumeUrlAsync(HttpContext http, string userId, string quoteId, string methodKey, ILogger log, CancellationToken ct)
    {
        var pathAndQuery = $"/billing/manual-payment?quoteId={Uri.EscapeDataString(quoteId)}&method={Uri.EscapeDataString(methodKey)}";
        if (http.RequestServices.GetService<IAdsResumeLinkService>() is { } links)
        {
            try
            {
                return await links.BuildLinkAsync(userId, pathAndQuery, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Secure resume link for order {QuoteId} could not be built; using the plain link.", quoteId);
            }
        }
        var baseUrl = (Tunables.PaymentAlertsAdminBaseUrl.Value ?? string.Empty).Trim().TrimEnd('/');
        if (baseUrl.Length == 0) baseUrl = "https://app.oetwithdrhesham.co.uk";
        return baseUrl + pathAndQuery;
    }

    /// <summary>Template values, HTML-encoded (the e-mail body is sent as HTML). Receiving details come only from the admin's method configuration.</summary>
    private static Dictionary<string, string> InitiatedEmailVariables(
        string? displayName, ManualPaymentOrderSummary order, PaymentMethodConfig method, PayableAmount? payable, string resumeUrl)
    {
        static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty).Replace("\n", "<br>", StringComparison.Ordinal);

        var details = new[] { method.Detail, method.Meta, method.Instructions, method.Note }
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => Enc(v!.Replace("\r\n", "\n", StringComparison.Ordinal).Trim()));
        var payableLine = payable is null
            ? string.Empty
            : $"<br><strong>Amount to transfer:</strong> {Enc(ManualPaymentOrder.Money(payable.Amount, payable.Currency))} "
              + $"(1 {Enc(order.Currency)} = {payable.FxRate.ToString("0.####", CultureInfo.InvariantCulture)} {Enc(payable.Currency)})";

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fullName"] = Enc(string.IsNullOrWhiteSpace(displayName) ? "there" : displayName),
            ["orderId"] = Enc(order.OrderId),
            ["itemsInline"] = Enc(string.Join("; ", ManualPaymentOrder.BuildItemLines(order))),
            ["total"] = Enc(ManualPaymentOrder.Money(order.TotalAmount, order.Currency)),
            ["payableLine"] = payableLine,
            ["methodLabel"] = Enc(method.Label),
            ["paymentDetails"] = string.Join("<br>", details),
            ["resumeUrl"] = WebUtility.HtmlEncode(resumeUrl),
        };
    }

    // ── Admin: payment alert log ──────────────────────────────────────

    private static async Task<Ok<AdminPaymentAlertListResponse>> ListAlerts(
        LearnerDbContext db,
        [FromQuery] string? quoteId,
        [FromQuery] string? status,
        [FromQuery] string? kind,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var q = db.AdminPaymentAlerts.AsNoTracking().Where(a => a.EventKind != AdminPaymentAlertKinds.Watermark);
        if (!string.IsNullOrWhiteSpace(quoteId)) { var id = quoteId.Trim(); q = q.Where(a => a.QuoteId == id); }
        if (!string.IsNullOrWhiteSpace(status)) { var s = status.Trim(); q = q.Where(a => a.Status == s); }
        if (!string.IsNullOrWhiteSpace(kind)) { var k = kind.Trim(); q = q.Where(a => a.EventKind == k); }

        var currentPage = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(a => a.CreatedAt).Skip((currentPage - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new AdminPaymentAlertListResponse(total, currentPage, size, rows.Select(AdminPaymentAlertDto.From).ToList()));
    }

    private static async Task<Results<Ok<AdminPaymentAlertDto>, ApiErrorResult>> ResendAlert(
        string id, HttpContext http, AdminPaymentAlertService alerts, CancellationToken ct)
    {
        var row = await alerts.ResendAsync(id, UserId(http), AdminName(http), ct);
        return row is null
            ? new ApiErrorResult(404, "payment_alert_not_found", "That alert does not exist or cannot be resent.")
            : TypedResults.Ok(AdminPaymentAlertDto.From(row));
    }

    private static async Task<Ok<AdminPaymentAlertTestResponse>> SendTestAlert(
        HttpContext http, AdminPaymentAlertService alerts, CancellationToken ct)
    {
        var rows = await alerts.SendTestAsync(UserId(http), AdminName(http), ct);
        return TypedResults.Ok(new AdminPaymentAlertTestResponse(rows.Select(AdminPaymentAlertDto.From).ToList()));
    }

    // ── Admin: payment queue filters and extra columns ────────────────

    /// <summary>Optional queue filters: order source, submitted date range, method key and product (plan / add-on code or name).</summary>
    internal static IQueryable<ManualPaymentRequest> ApplyAdminFilters(
        LearnerDbContext db,
        IQueryable<ManualPaymentRequest> q,
        string? source,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? method,
        string? product)
    {
        if (!string.IsNullOrWhiteSpace(source))
        {
            var s = source.Trim();
            q = q.Where(r => r.QuoteId != null && db.BillingQuotes.Any(b => b.Id == r.QuoteId && b.Source == s));
        }
        if (from is { } fromValue)
        {
            var start = fromValue.ToUniversalTime();
            q = q.Where(r => r.SubmittedAt >= start);
        }
        if (to is { } toValue)
        {
            // A bare date means "through the end of that day".
            var end = (toValue.TimeOfDay == TimeSpan.Zero ? toValue.AddDays(1) : toValue).ToUniversalTime();
            q = q.Where(r => r.SubmittedAt < end);
        }
        if (!string.IsNullOrWhiteSpace(method))
        {
            var m = method.Trim().ToLower();
            q = q.Where(r => r.Method.ToLower() == m);
        }
        if (!string.IsNullOrWhiteSpace(product))
        {
            var p = product.Trim().ToLower();
            q = q.Where(r => r.CourseName.ToLower().Contains(p)
                || (r.CourseId != null && r.CourseId.ToLower() == p)
                || (r.QuoteId != null && db.BillingQuotes.Any(b => b.Id == r.QuoteId
                    && ((b.PlanCode != null && b.PlanCode.ToLower() == p)
                        || b.AddOnCodesJson.ToLower().Contains(p)
                        || b.SnapshotJson.ToLower().Contains(p)))));
        }
        return q;
    }

    /// <summary>Adds source, campaign, registration / activation status and the sent-alert count to one page of queue rows (three queries).</summary>
    internal static async Task<IReadOnlyList<ManualPaymentDto>> EnrichAdminRowsAsync(
        LearnerDbContext db, IReadOnlyList<ManualPaymentRequest> rows, IReadOnlyList<ManualPaymentDto> items, CancellationToken ct)
    {
        if (rows.Count == 0) return items;

        var quoteIds = rows.Select(r => r.QuoteId).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!).Distinct().ToList();
        var userIds = rows.Select(r => r.UserId).Distinct().ToList();

        var quotes = quoteIds.Count == 0
            ? new Dictionary<string, BillingQuote>(StringComparer.Ordinal)
            : (await db.BillingQuotes.AsNoTracking()
                    .Where(b => quoteIds.Contains(b.Id))
                    .Select(b => new { b.Id, b.UserId, b.Source, b.AttributionJson, b.Status, b.ActivationHeldForSetup })
                    .ToListAsync(ct))
                .ToDictionary(
                    b => b.Id,
                    b => new BillingQuote { Id = b.Id, UserId = b.UserId, Source = b.Source, AttributionJson = b.AttributionJson, Status = b.Status, ActivationHeldForSetup = b.ActivationHeldForSetup },
                    StringComparer.Ordinal);

        var setupPending = (await db.LearnerRegistrationProfiles.AsNoTracking()
                .Where(p => userIds.Contains(p.LearnerUserId) && p.AccountSetupPending)
                .Select(p => p.LearnerUserId)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var alertCounts = quoteIds.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : (await db.AdminPaymentAlerts.AsNoTracking()
                    .Where(a => a.QuoteId != null && quoteIds.Contains(a.QuoteId) && a.Status == "sent")
                    .GroupBy(a => a.QuoteId!)
                    .Select(g => new { QuoteId = g.Key, Count = g.Count() })
                    .ToListAsync(ct))
                .ToDictionary(x => x.QuoteId, x => x.Count, StringComparer.Ordinal);

        var result = new List<ManualPaymentDto>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var row = rows[i];
            var item = items[i];
            BillingQuote? quote = null;
            if (row.QuoteId is { Length: > 0 } qid && quotes.TryGetValue(qid, out var found) && string.Equals(found.UserId, row.UserId, StringComparison.Ordinal))
            {
                quote = found;
            }

            var rowApproved = row.Status is "approved" or "paid";
            var activation = quote?.ActivationHeldForSetup == true
                ? "held_for_setup"
                : quote?.Status == BillingQuoteStatus.Completed || rowApproved
                    ? "active"
                    : "pending_verification";

            result.Add(item with
            {
                Source = quote?.Source,
                Campaign = AdminPaymentAlertComposer.Attribution(quote).Campaign,
                RegistrationStatus = setupPending.Contains(row.UserId) ? "pending" : "complete",
                ActivationStatus = activation,
                AlertsSent = row.QuoteId is { Length: > 0 } key && alertCounts.TryGetValue(key, out var count) ? count : 0,
            });
        }
        return result;
    }

    private static string UserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    private static string AdminName(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}

public sealed record ManualPaymentInitiateRequest(string? QuoteId, string? Method);

/// <summary><c>payable</c> is null when the method is paid in the order currency. <c>resumeEmailSent</c> is true once the
/// order's payment-instructions e-mail has been sent (now or on an earlier call).</summary>
// PayableUnavailable: the method is paid in another currency but no live exchange rate exists, so no exact amount can be stated yet.
// PaymentState: open | receipt_pending | paid - a receipt is already waiting (or the package was paid) on this order or a duplicate of it
// (CoveringOrderId names that order); the page then says "do not pay again" and shows no payment details.
public sealed record ManualPaymentInitiateResponse(string OrderId, string Method, ManualPaymentPayableDto? Payable, bool ResumeEmailSent, bool PayableUnavailable = false, string PaymentState = "open", string? CoveringOrderId = null);

public sealed record AdminPaymentAlertDto(
    string Id,
    string EventKind,
    string Channel,
    string? QuoteId,
    string? ManualPaymentRequestId,
    Guid? PaymentTransactionId,
    string Recipient,
    string? Subject,
    string Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    string? LastError,
    string RequestedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? SentAt)
{
    public static AdminPaymentAlertDto From(AdminPaymentAlert a) => new(
        a.Id, a.EventKind, a.Channel, a.QuoteId, a.ManualPaymentRequestId, a.PaymentTransactionId, a.Recipient, a.Subject,
        a.Status, a.Attempts, a.NextAttemptAt, a.LastError, a.RequestedBy, a.CreatedAt, a.UpdatedAt, a.SentAt);
}

public sealed record AdminPaymentAlertListResponse(int Total, int Page, int PageSize, IReadOnlyList<AdminPaymentAlertDto> Items);

public sealed record AdminPaymentAlertTestResponse(IReadOnlyList<AdminPaymentAlertDto> Items);
