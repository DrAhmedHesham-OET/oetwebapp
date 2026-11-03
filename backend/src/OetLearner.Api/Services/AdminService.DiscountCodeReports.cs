using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services;

/// <summary>The filters of a Discount Codes report. From and To are London calendar days, both included.</summary>
public sealed record DiscountReportFilter(
    string? CouponId,
    DateOnly? From,
    DateOnly? To,
    string? Status,
    string? Product,
    string? Profession,
    string? PaymentMethod,
    string? Search)
{
    /// <summary>Builds the filter from query-string text; a date that is not <c>yyyy-MM-dd</c> is ignored.</summary>
    public static DiscountReportFilter FromQuery(
        string? couponId,
        string? dateFrom,
        string? dateTo,
        string? status,
        string? product,
        string? profession,
        string? paymentMethod,
        string? search)
        => new(couponId, ParseDay(dateFrom), ParseDay(dateTo), status, product, profession, paymentMethod, search);

    private static DateOnly? ParseDay(string? text)
        => DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}

/// <summary>One product line of a redeemed order: its price before the code, what the code took off and what was left to pay.</summary>
public sealed record DiscountReportLine(string Code, string Name, decimal Original, decimal Discount, decimal Payable);

/// <summary>
/// One redemption of a discount code with everything an auditor needs. <see cref="Status"/> is <c>applied</c> (paid), <c>reserved</c>
/// (priced but not paid yet), <c>refunded</c> or <c>released</c> (given back, never paid). Only an <c>applied</c> row with a completed
/// payment and an amount above zero is a <see cref="ConfirmedSale"/>.
/// </summary>
public sealed record DiscountReportRow(
    string RedemptionId,
    string CouponId,
    string CouponCode,
    string CampaignName,
    string Status,
    bool ConfirmedSale,
    DateTimeOffset RedeemedAt,
    string UserId,
    string BuyerName,
    string BuyerEmail,
    string Profession,
    string QuoteId,
    string PaymentReference,
    string PaymentMethod,
    string PaymentStatus,
    IReadOnlyList<DiscountReportLine> Lines,
    decimal OriginalAmount,
    decimal DiscountAmount,
    decimal PayableAmount,
    decimal CollectedAmount,
    decimal RefundedAmount,
    string Currency,
    string? CouponVersionId);

/// <summary>The headline figures of a report in one currency (currencies are never added together). The JSON, the CSV/Excel export and the PDF summary all read these.</summary>
public sealed record DiscountReportTotals(
    string Currency,
    int Redemptions,
    int ConfirmedOrders,
    decimal GrossOriginalSales,
    decimal TotalDiscountGiven,
    decimal NetSales,
    int IncompleteOrders,
    int ReleasedUses,
    int RefundedOrders,
    decimal RefundedAmount);

public sealed record DiscountReportBreakdownItem(string Label, string Currency, int Orders, decimal Gross, decimal Discount, decimal Net);

public sealed record DiscountReportProductItem(string Code, string Name, string Currency, int Orders, decimal Gross, decimal Discount, decimal Net);

public sealed record DiscountReportSummary(
    string Definition,
    IReadOnlyList<DiscountReportTotals> Totals,
    IReadOnlyList<DiscountReportProductItem> ByProduct,
    IReadOnlyList<DiscountReportBreakdownItem> ByProfession,
    IReadOnlyList<DiscountReportBreakdownItem> ByPaymentMethod);

/// <summary>Refused attempts of one reason. <see cref="Reason"/> is the refusal's error code, <see cref="Label"/> its plain wording.</summary>
public sealed record DiscountFailedAttemptReason(string Reason, string Label, int Count);

/// <summary>
/// Refused code entries counted by reason. <see cref="ByReason"/> and <see cref="Total"/> cover the codes that match a campaign (the one
/// being reported, or every campaign in the all-campaigns report); <see cref="UnknownCodes"/> is every attempt, in the same dates, whose
/// typed code matches no campaign (a count only: the typed text is not listed). <see cref="Recording"/> is the admin switch.
/// </summary>
public sealed record DiscountFailedAttempts(
    bool Recording,
    int Total,
    IReadOnlyList<DiscountFailedAttemptReason> ByReason,
    int UnknownCodes,
    bool Truncated,
    string Note);

public partial class AdminService
{
    private const string DiscountSaleDefinition =
        "A confirmed sale is a redemption with a completed payment above zero that has not been refunded in full. "
        + "Refunded, incomplete (priced but not paid) and given-back uses are listed but never counted as sales.";

    /// <summary>The report rows for a filter, newest first, capped at the admin-set export limit.</summary>
    public async Task<(List<DiscountReportRow> Rows, bool Truncated, int MaxRows, BillingCoupon? Campaign)> LoadDiscountReportAsync(
        DiscountReportFilter filter,
        CancellationToken ct)
    {
        var maxRows = Math.Max(100, Tunables.BillingCouponReportMaxRows.Value);

        BillingCoupon? campaign = null;
        if (!string.IsNullOrWhiteSpace(filter.CouponId))
        {
            var key = filter.CouponId.Trim();
            var lowered = key.ToLowerInvariant();
            campaign = await db.BillingCoupons.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == key || item.Code.ToLower() == lowered, ct)
                ?? throw ApiException.NotFound("billing_coupon_not_found", "Discount code not found.");
        }

        var query = db.BillingCouponRedemptions.AsNoTracking().AsQueryable();
        if (campaign is not null)
        {
            var campaignId = campaign.Id;
            var campaignCode = BillingCouponLedger.Normalise(campaign.Code);
            query = query.Where(redemption => redemption.CouponId == campaignId
                || (redemption.CouponId == null && redemption.CouponCode.ToLower() == campaignCode));
        }

        if (filter.From is { } fromDay)
        {
            var startUtc = LondonTime.DayBoundsUtc(fromDay).StartUtc;
            query = query.Where(redemption => redemption.RedeemedAt >= startUtc);
        }

        if (filter.To is { } toDay)
        {
            var endUtc = LondonTime.DayBoundsUtc(toDay).EndUtc;
            query = query.Where(redemption => redemption.RedeemedAt < endUtc);
        }

        var total = await query.CountAsync(ct);
        var redemptions = await ToOrderedListDescendingAsync(query, redemption => redemption.RedeemedAt, ct, take: maxRows);
        var truncated = total > redemptions.Count;

        var campaigns = await db.BillingCoupons.AsNoTracking()
            .Select(item => new { item.Id, item.Code, item.Name })
            .ToListAsync(ct);
        var campaignById = campaigns.ToDictionary(item => item.Id, item => item);
        var campaignByCode = campaigns
            .GroupBy(item => BillingCouponLedger.Normalise(item.Code))
            .ToDictionary(group => group.Key, group => group.First());

        var statusFilter = (filter.Status ?? string.Empty).Trim().ToLowerInvariant();
        var productFilter = (filter.Product ?? string.Empty).Trim().ToLowerInvariant();
        var professionFilter = (filter.Profession ?? string.Empty).Trim().ToLowerInvariant();
        var methodFilter = (filter.PaymentMethod ?? string.Empty).Trim().ToLowerInvariant();
        var searchFilter = (filter.Search ?? string.Empty).Trim().ToLowerInvariant();

        var rows = new List<DiscountReportRow>(redemptions.Count);
        foreach (var chunk in redemptions.Chunk(400))
        {
            var quoteIds = chunk.Select(item => item.QuoteId).Distinct().ToList();
            var userIds = chunk.Select(item => item.UserId).Distinct().ToList();

            var quotes = (await db.BillingQuotes.AsNoTracking().Where(item => quoteIds.Contains(item.Id)).ToListAsync(ct))
                .ToDictionary(item => item.Id, item => item);
            var transactions = await db.PaymentTransactions.AsNoTracking()
                .Where(item => item.QuoteId != null && quoteIds.Contains(item.QuoteId!))
                .ToListAsync(ct);
            var transactionsByQuote = transactions
                .GroupBy(item => item.QuoteId!)
                .ToDictionary(group => group.Key, group => group.ToList());
            var users = (await db.Users.AsNoTracking()
                    .Where(item => userIds.Contains(item.Id))
                    .Select(item => new { item.Id, item.DisplayName, item.Email, item.ActiveProfessionId })
                    .ToListAsync(ct))
                .ToDictionary(item => item.Id, item => item);
            var transactionKeys = transactions
                .SelectMany(item => new[] { item.GatewayTransactionId, item.Id.ToString() })
                .Distinct()
                .ToList();
            var refunds = await db.OrderRefunds.AsNoTracking()
                .Where(item => transactionKeys.Contains(item.PaymentTransactionId) && item.Status == "succeeded")
                .Select(item => new { item.PaymentTransactionId, item.Amount })
                .ToListAsync(ct);
            var manualMethods = (await db.ManualPaymentRequests.AsNoTracking()
                    .Where(item => item.QuoteId != null && quoteIds.Contains(item.QuoteId!))
                    .Select(item => new { item.QuoteId, item.Method })
                    .ToListAsync(ct))
                .GroupBy(item => item.QuoteId!)
                .ToDictionary(group => group.Key, group => group.First().Method);

            foreach (var redemption in chunk)
            {
                quotes.TryGetValue(redemption.QuoteId, out var quote);
                var transaction = PickPaymentForReport(transactionsByQuote.GetValueOrDefault(redemption.QuoteId));
                var refunded = transaction is null
                    ? 0m
                    : refunds.Where(item => item.PaymentTransactionId == transaction.GatewayTransactionId
                                            || item.PaymentTransactionId == transaction.Id.ToString())
                        .Sum(item => item.Amount);
                var fullyRefunded = transaction is not null
                    && (string.Equals(transaction.Status, "refunded", StringComparison.OrdinalIgnoreCase)
                        || (transaction.Amount > 0m && refunded >= transaction.Amount - 0.01m));

                var snapshot = ReadQuoteForReport(quote, redemption);
                var paid = transaction is not null
                    && (string.Equals(transaction.Status, "completed", StringComparison.OrdinalIgnoreCase) || fullyRefunded);
                var status = redemption.Status switch
                {
                    BillingRedemptionStatus.Applied => fullyRefunded ? "refunded" : "applied",
                    BillingRedemptionStatus.Reserved => "reserved",
                    _ => paid || fullyRefunded ? "refunded" : "released",
                };

                var payable = quote?.TotalAmount ?? Math.Max(0m, snapshot.Original - redemption.DiscountAmount);
                var collected = snapshot.Collected ?? (paid && transaction is not null ? transaction.Amount : 0m);
                var confirmed = status == "applied"
                    && payable > 0m
                    && (transaction is null
                        ? quote?.Status == BillingQuoteStatus.Completed
                        : string.Equals(transaction.Status, "completed", StringComparison.OrdinalIgnoreCase));

                users.TryGetValue(redemption.UserId, out var buyer);
                var campaignRow = redemption.CouponId is { } linkedId && campaignById.TryGetValue(linkedId, out var byId)
                    ? byId
                    : campaignByCode.GetValueOrDefault(BillingCouponLedger.Normalise(redemption.CouponCode));
                var paymentMethod = transaction is null
                    ? manualMethods.GetValueOrDefault(redemption.QuoteId) ?? "(none yet)"
                    : string.Equals(transaction.Gateway, "manual", StringComparison.OrdinalIgnoreCase)
                        ? manualMethods.GetValueOrDefault(redemption.QuoteId) ?? "manual"
                        : transaction.Gateway;

                var row = new DiscountReportRow(
                    redemption.Id,
                    campaignRow?.Id ?? redemption.CouponId ?? string.Empty,
                    campaignRow?.Code ?? redemption.CouponCode,
                    campaignRow?.Name ?? redemption.CouponCode,
                    status,
                    confirmed,
                    redemption.RedeemedAt,
                    redemption.UserId,
                    buyer?.DisplayName ?? redemption.UserId,
                    buyer?.Email ?? string.Empty,
                    string.IsNullOrWhiteSpace(buyer?.ActiveProfessionId) ? "(unknown)" : buyer!.ActiveProfessionId!,
                    redemption.QuoteId,
                    transaction?.GatewayTransactionId ?? string.Empty,
                    paymentMethod,
                    transaction?.Status ?? "none",
                    snapshot.Lines,
                    snapshot.Original,
                    redemption.DiscountAmount,
                    payable,
                    collected,
                    refunded,
                    string.IsNullOrWhiteSpace(redemption.Currency) ? (quote?.Currency ?? "GBP") : redemption.Currency,
                    redemption.CouponVersionId);

                if (statusFilter.Length > 0 && statusFilter != "all" && !StatusMatches(statusFilter, row)) continue;
                if (productFilter.Length > 0
                    && !row.Lines.Any(line => line.Code.ToLowerInvariant().Contains(productFilter)
                                              || line.Name.ToLowerInvariant().Contains(productFilter))) continue;
                if (professionFilter.Length > 0 && !row.Profession.ToLowerInvariant().Contains(professionFilter)) continue;
                if (methodFilter.Length > 0 && !row.PaymentMethod.ToLowerInvariant().Contains(methodFilter)) continue;
                if (searchFilter.Length > 0
                    && !(row.CouponCode.ToLowerInvariant().Contains(searchFilter)
                         || row.BuyerName.ToLowerInvariant().Contains(searchFilter)
                         || row.BuyerEmail.ToLowerInvariant().Contains(searchFilter)
                         || row.QuoteId.ToLowerInvariant().Contains(searchFilter)
                         || row.PaymentReference.ToLowerInvariant().Contains(searchFilter))) continue;

                rows.Add(row);
            }
        }

        return (rows, truncated, maxRows, campaign);
    }

    private static bool StatusMatches(string wanted, DiscountReportRow row) => wanted switch
    {
        "confirmed" => row.ConfirmedSale,
        "incomplete" => row.Status == "reserved",
        _ => row.Status == wanted,
    };

    private static PaymentTransaction? PickPaymentForReport(List<PaymentTransaction>? candidates)
    {
        if (candidates is null || candidates.Count == 0) return null;
        return candidates
            .OrderByDescending(item => string.Equals(item.Status, "completed", StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(item.Status, "refunded", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.UpdatedAt)
            .First();
    }

    private sealed record QuoteReportSnapshot(IReadOnlyList<DiscountReportLine> Lines, decimal Original, decimal? Collected);

    /// <summary>Reads the order lines and the collected amount from the quote snapshot. Old quotes lack per-line discounts; a single-line old order carries the whole discount.</summary>
    private static QuoteReportSnapshot ReadQuoteForReport(BillingQuote? quote, BillingCouponRedemption redemption)
    {
        var lines = new List<DiscountReportLine>();
        decimal? collected = null;
        if (quote is not null)
        {
            try
            {
                if (JsonNode.Parse(string.IsNullOrWhiteSpace(quote.SnapshotJson) ? "{}" : quote.SnapshotJson) is JsonObject root)
                {
                    if (root["items"] is JsonArray items)
                    {
                        foreach (var item in items)
                        {
                            var code = ReadText(item?["code"]) ?? string.Empty;
                            var name = ReadText(item?["name"]) ?? code;
                            var original = ReadNumber(item?["amount"]) ?? 0m;
                            var discount = ReadNumber(item?["discountAmount"]);
                            var payable = ReadNumber(item?["payableAmount"]);
                            lines.Add(new DiscountReportLine(
                                code,
                                name,
                                original,
                                discount ?? 0m,
                                payable ?? Math.Max(0m, original - (discount ?? 0m))));
                        }
                    }

                    collected = ReadNumber(root["collected"]?["amount"]);
                }
            }
            catch (JsonException)
            {
                // fall back to the codes on the quote row below
            }

            if (lines.Count == 0)
            {
                var codes = new List<string>();
                if (!string.IsNullOrWhiteSpace(quote.PlanCode)) codes.Add(quote.PlanCode);
                codes.AddRange(JsonSupport.Deserialize<List<string>>(quote.AddOnCodesJson, []));
                foreach (var code in codes)
                {
                    lines.Add(new DiscountReportLine(code, code, 0m, 0m, 0m));
                }
            }
        }

        // Quotes made before per-line discounts: the whole discount belongs to the only line.
        if (lines.Count == 1 && lines[0].Discount == 0m && redemption.DiscountAmount > 0m)
        {
            var only = lines[0];
            lines[0] = only with { Discount = redemption.DiscountAmount, Payable = Math.Max(0m, only.Original - redemption.DiscountAmount) };
        }

        var originalTotal = quote?.SubtotalAmount ?? lines.Sum(line => line.Original);
        return new QuoteReportSnapshot(lines, originalTotal, collected);
    }

    private static string? ReadText(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static decimal? ReadNumber(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<decimal>(out var number) ? number : null;

    // ── Failed attempts ─────────────────────────────────────────────────────────

    private const string DiscountFailedAttemptsNote =
        "Refused code entries (a code that is unknown, paused, not started or expired, a limit reached, a product that is not eligible, or a minimum order not met), counted by reason. "
        + "Only the date filter applies to them. They are not redemptions and never count as sales. Each learner, code and reason is recorded at most once per short window, so these are attempts to a good approximation, not keystrokes.";

    /// <summary>
    /// Refused code entries in the report's dates, counted by reason. Entries are matched to a campaign by the typed code (trimmed, lower
    /// case): for one campaign only its own code is counted; with no campaign every code that belongs to a campaign is counted. Entries
    /// whose code matches no campaign are returned only as <see cref="DiscountFailedAttempts.UnknownCodes"/>.
    /// </summary>
    public async Task<DiscountFailedAttempts> LoadDiscountFailedAttemptsAsync(DiscountReportFilter filter, BillingCoupon? campaign, CancellationToken ct)
    {
        var maxRows = Math.Max(100, Tunables.BillingCouponReportMaxRows.Value);

        var attempts = db.AuditEvents.AsNoTracking().Where(item =>
            item.ResourceType == CouponAttemptReasons.AuditResourceType && item.Action == CouponAttemptReasons.AuditAction);
        if (filter.From is { } fromDay)
        {
            var startUtc = LondonTime.DayBoundsUtc(fromDay).StartUtc;
            attempts = attempts.Where(item => item.OccurredAt >= startUtc);
        }

        if (filter.To is { } toDay)
        {
            var endUtc = LondonTime.DayBoundsUtc(toDay).EndUtc;
            attempts = attempts.Where(item => item.OccurredAt < endUtc);
        }

        var knownCodes = (await db.BillingCoupons.AsNoTracking().Select(item => item.Code).ToListAsync(ct))
            .Select(BillingCouponLedger.Normalise)
            .ToHashSet(StringComparer.Ordinal);

        // Counted per typed code in the database; a code that no campaign carries is "unknown".
        var perCode = await attempts
            .GroupBy(item => item.ResourceId)
            .Select(group => new { Code = group.Key, Count = group.Count() })
            .ToListAsync(ct);
        var unknown = perCode.Where(item => item.Code is null || !knownCodes.Contains(item.Code)).Sum(item => item.Count);

        var scopeCode = campaign is null ? null : BillingCouponLedger.Normalise(campaign.Code);
        var matched = perCode
            .Where(item => item.Code is not null && (scopeCode is null ? knownCodes.Contains(item.Code) : item.Code == scopeCode))
            .Sum(item => item.Count);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var loaded = 0;
        if (matched > 0)
        {
            IQueryable<AuditEvent> scoped;
            if (scopeCode is not null)
            {
                scoped = attempts.Where(item => item.ResourceId == scopeCode);
            }
            else
            {
                var known = knownCodes.ToList();
                scoped = attempts.Where(item => item.ResourceId != null && known.Contains(item.ResourceId));
            }

            var events = await ToOrderedListDescendingAsync(scoped, item => item.OccurredAt, ct, take: maxRows);
            loaded = events.Count;
            foreach (var attempt in events)
            {
                var reason = CouponAttemptReasons.ReadReason(attempt.Details);
                if (reason is null) continue;
                counts[reason] = counts.GetValueOrDefault(reason) + 1;
            }
        }

        var byReason = CouponAttemptReasons.Order(counts)
            .Select(item => new DiscountFailedAttemptReason(item.Reason, item.Label, item.Count))
            .ToList();
        return new DiscountFailedAttempts(
            Recording: Tunables.BillingCouponFailedAttemptLogging.Value,
            Total: byReason.Sum(item => item.Count),
            ByReason: byReason,
            UnknownCodes: unknown,
            Truncated: matched > loaded,
            Note: DiscountFailedAttemptsNote);
    }

    /// <summary>The Failed attempts section (CSV) or sheet (Excel): attempts by reason, the total for the report's campaigns and the unknown-code count.</summary>
    private static ExportSection DiscountFailedAttemptsSection(DiscountFailedAttempts failed, BillingCoupon? campaign)
    {
        var rows = failed.ByReason.Select(item => (object?[])[item.Label, item.Reason, item.Count]).ToList();
        rows.Add([campaign is null ? "Total (codes that match a campaign)" : $"Total for {campaign.Code}", string.Empty, failed.Total]);
        rows.Add(["Unknown codes (match no campaign)", "unknown_code", failed.UnknownCodes]);
        return new ExportSection("Failed attempts", ["Reason", "Reason code", "Attempts"], rows);
    }

    /// <summary>The filters of a report in words, as printed in the export information block and on the PDF summary.</summary>
    private static string DescribeDiscountFilter(DiscountReportFilter filter, BillingCoupon? campaign)
    {
        var parts = new List<string>();
        if (campaign is not null) parts.Add($"campaign={campaign.Code}");
        if (filter.From is { } firstDay) parts.Add($"from={firstDay:yyyy-MM-dd}");
        if (filter.To is { } lastDay) parts.Add($"to={lastDay:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(filter.Status)) parts.Add($"status={filter.Status}");
        if (!string.IsNullOrWhiteSpace(filter.Product)) parts.Add($"product={filter.Product}");
        if (!string.IsNullOrWhiteSpace(filter.Profession)) parts.Add($"profession={filter.Profession}");
        if (!string.IsNullOrWhiteSpace(filter.PaymentMethod)) parts.Add($"payment_method={filter.PaymentMethod}");
        if (!string.IsNullOrWhiteSpace(filter.Search)) parts.Add($"search={filter.Search}");
        return parts.Count == 0 ? "none" : string.Join("; ", parts);
    }

    // ── Summary ─────────────────────────────────────────────────────────────────

    private sealed class MoneyBucket
    {
        public int Orders;
        public decimal Gross;
        public decimal Discount;
        public decimal Net;
    }

    /// <summary>Totals and breakdowns of a set of report rows. Currencies are never added together.</summary>
    public static DiscountReportSummary SummariseDiscountReport(IReadOnlyList<DiscountReportRow> rows)
    {
        var totals = rows
            .GroupBy(row => row.Currency)
            .Select(group =>
            {
                var confirmed = group.Where(row => row.ConfirmedSale).ToList();
                return new DiscountReportTotals(
                    Currency: group.Key,
                    Redemptions: group.Count(),
                    ConfirmedOrders: confirmed.Count,
                    GrossOriginalSales: confirmed.Sum(row => row.OriginalAmount),
                    TotalDiscountGiven: confirmed.Sum(row => row.DiscountAmount),
                    NetSales: confirmed.Sum(row => row.CollectedAmount > 0m ? row.CollectedAmount : row.PayableAmount),
                    IncompleteOrders: group.Count(row => row.Status == "reserved"),
                    ReleasedUses: group.Count(row => row.Status == "released"),
                    RefundedOrders: group.Count(row => row.Status == "refunded"),
                    RefundedAmount: group.Where(row => row.Status == "refunded").Sum(row => row.RefundedAmount));
            })
            .OrderBy(item => item.Currency)
            .ToList();

        var confirmedRows = rows.Where(row => row.ConfirmedSale).ToList();

        var byProduct = new Dictionary<string, (string Name, string Currency, MoneyBucket Bucket)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in confirmedRows)
        {
            foreach (var line in row.Lines)
            {
                var key = $"{row.Currency}|{line.Code}";
                if (!byProduct.TryGetValue(key, out var entry))
                {
                    entry = (line.Name, row.Currency, new MoneyBucket());
                    byProduct[key] = entry;
                }

                entry.Bucket.Orders += 1;
                entry.Bucket.Gross += line.Original;
                entry.Bucket.Discount += line.Discount;
                entry.Bucket.Net += line.Payable;
            }
        }

        static List<DiscountReportBreakdownItem> Group(IEnumerable<DiscountReportRow> source, Func<DiscountReportRow, string> label) => source
            .GroupBy(row => (Label: label(row), row.Currency))
            .Select(group => new DiscountReportBreakdownItem(
                Label: group.Key.Label,
                Currency: group.Key.Currency,
                Orders: group.Count(),
                Gross: group.Sum(row => row.OriginalAmount),
                Discount: group.Sum(row => row.DiscountAmount),
                Net: group.Sum(row => row.CollectedAmount > 0m ? row.CollectedAmount : row.PayableAmount)))
            .OrderByDescending(item => item.Orders)
            .ThenBy(item => item.Label)
            .ToList();

        return new DiscountReportSummary(
            Definition: DiscountSaleDefinition,
            Totals: totals,
            ByProduct: byProduct
                .Select(pair => new DiscountReportProductItem(
                    Code: pair.Key[(pair.Key.IndexOf('|') + 1)..],
                    Name: pair.Value.Name,
                    Currency: pair.Value.Currency,
                    Orders: pair.Value.Bucket.Orders,
                    Gross: pair.Value.Bucket.Gross,
                    Discount: pair.Value.Bucket.Discount,
                    Net: pair.Value.Bucket.Net))
                .OrderByDescending(item => item.Orders)
                .ThenBy(item => item.Name)
                .ToList(),
            ByProfession: Group(confirmedRows, row => row.Profession),
            ByPaymentMethod: Group(confirmedRows, row => row.PaymentMethod));
    }

    /// <summary>The paged report for the admin screen: rows, summary and breakdowns for the same filter.</summary>
    public async Task<object> GetDiscountCodeReportAsync(DiscountReportFilter filter, int page, int pageSize, CancellationToken ct)
    {
        var (rows, truncated, maxRows, campaign) = await LoadDiscountReportAsync(filter, ct);
        var size = Math.Clamp(pageSize, 1, 200);
        var current = Math.Max(1, page);
        var items = rows
            .Skip((current - 1) * size)
            .Take(size)
            .Select(row => new
            {
                row.RedemptionId,
                row.CouponId,
                row.CouponCode,
                row.CampaignName,
                row.Status,
                row.ConfirmedSale,
                redeemedAt = row.RedeemedAt,
                redeemedAtLondon = LondonTime.Format(row.RedeemedAt),
                row.UserId,
                row.BuyerName,
                row.BuyerEmail,
                row.Profession,
                row.QuoteId,
                row.PaymentReference,
                row.PaymentMethod,
                row.PaymentStatus,
                products = row.Lines,
                row.OriginalAmount,
                row.DiscountAmount,
                row.PayableAmount,
                row.CollectedAmount,
                row.RefundedAmount,
                row.Currency,
                row.CouponVersionId,
            })
            .ToList();

        return new
        {
            campaign = campaign is null ? null : new { campaign.Id, campaign.Code, campaign.Name },
            total = rows.Count,
            page = current,
            pageSize = size,
            truncated,
            maxRows,
            items,
            summary = SummariseDiscountReport(rows),
            failedAttempts = await LoadDiscountFailedAttemptsAsync(filter, campaign, ct),
        };
    }

    // ── Export ──────────────────────────────────────────────────────────────────

    private static readonly string[] DiscountExportHeaders =
    [
        "Date (UK time)", "Date (UTC)", "Campaign code", "Campaign name", "Status", "Confirmed sale", "Order ID (quote)",
        "Payment reference", "Payment method", "Payment status", "Buyer", "Buyer email", "Profession", "Product codes",
        "Products", "Original price", "Discount", "Payable total", "Amount collected", "Refunded", "Currency", "Code version",
    ];

    /// <summary>The report as a CSV or Excel file with an information block (filters, time zone, how a sale is counted).</summary>
    public async Task<(byte[] Bytes, string ContentType, string FileName)> ExportDiscountCodeReportAsync(
        DiscountReportFilter filter,
        string format,
        string adminName,
        CancellationToken ct)
    {
        var (rows, truncated, maxRows, campaign) = await LoadDiscountReportAsync(filter, ct);
        var failedAttempts = await LoadDiscountFailedAttemptsAsync(filter, campaign, ct);
        var failedSection = DiscountFailedAttemptsSection(failedAttempts, campaign);
        var now = DateTimeOffset.UtcNow;
        var isExcel = string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase);
        var dataRows = rows.Select(row => (object?[])
        [
            LondonTime.Format(row.RedeemedAt),
            row.RedeemedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            row.CouponCode,
            row.CampaignName,
            row.Status,
            row.ConfirmedSale ? "yes" : "no",
            row.QuoteId,
            row.PaymentReference,
            row.PaymentMethod,
            row.PaymentStatus,
            row.BuyerName,
            row.BuyerEmail,
            row.Profession,
            string.Join("; ", row.Lines.Select(line => line.Code)),
            string.Join("; ", row.Lines.Select(line => line.Name)),
            row.OriginalAmount,
            row.DiscountAmount,
            row.PayableAmount,
            row.CollectedAmount,
            row.RefundedAmount,
            row.Currency,
            row.CouponVersionId ?? string.Empty,
        ]).ToList();

        var info = new List<(string Key, string Value)>
        {
            ("report_name", campaign is null ? "Discount codes: all campaigns" : $"Discount code {campaign.Code}: {campaign.Name}"),
            ("filters", DescribeDiscountFilter(filter, campaign)),
            ("timezone", $"{LondonTime.Name}; dates in the first column are UK time (GMT or BST), the second column is UTC"),
            ("generated_at", $"{LondonTime.Format(now)} ({now.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ})"),
            ("generated_by", adminName),
            ("definition", DiscountSaleDefinition),
            ("currency", "Amounts are in each order's own currency; different currencies are never added together."),
            ("row_count", dataRows.Count.ToString(CultureInfo.InvariantCulture)),
            ("rows_truncated", truncated ? $"yes, newest {maxRows} redemptions only (the limit is set in Admin > Settings > All backend tunables)" : "no"),
            ("failed_attempts", failedAttempts.Recording
                ? $"{failedAttempts.Total} refused code entries matched to {(campaign is null ? "campaigns" : "this campaign")} and {failedAttempts.UnknownCodes} for codes that match no campaign, counted by reason in the Failed attempts {(isExcel ? "sheet" : "section at the end of this file")}. Only the date filter applies to them."
                : "recording of refused code entries is switched off in Admin > Settings > All backend tunables; the Failed attempts counts cover the time it was on"),
        };

        var slug = campaign is null ? "all" : MarketingExportWriter.Slug(campaign.Code);
        var stamp = LondonTime.ToLondon(now).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        if (isExcel)
        {
            return (
                MarketingExportWriter.XlsxRows(DiscountExportHeaders, dataRows, info.Select(pair => (object?[])[pair.Key, pair.Value]), [failedSection]),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"discount-codes-{slug}-{stamp}.xlsx");
        }

        return (
            MarketingExportWriter.CsvRows(DiscountExportHeaders, dataRows, info, [failedSection]),
            "text/csv; charset=utf-8",
            $"discount-codes-{slug}-{stamp}.csv");
    }
}
