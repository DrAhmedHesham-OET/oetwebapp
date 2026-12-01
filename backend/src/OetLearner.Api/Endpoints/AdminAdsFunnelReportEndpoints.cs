using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiReporting;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Ads funnel report (owner spec v1.2, 1 Dec 2026, page 15: "measure real sales rather than raw receipt uploads";
/// docs/ADS-FUNNEL-2026-12-01.md). <c>GET /v1/admin/marketing-analytics/ads-funnel?from=&amp;to=&amp;groupBy=campaign|source|none</c>,
/// mapped inside the Marketing Analytics group, so it needs the same agency read permission (<c>marketing:analytics_read</c>)
/// and never billing access.
/// <para>
/// Aggregates only, computed from server truth for orders placed from the ads page (<c>BillingQuote.Source == "ads_page"</c>):
/// no names, emails, ids, receipts, amounts of single orders or per-order rows ever leave this endpoint. A receipt upload is
/// reported on its own and is never a purchase; a purchase is an order with a completed paid transaction (amount above zero) or an
/// approved / paid manual proof, counted once per order. Groups smaller than <c>marketing.ads_funnel_min_group</c> are merged into
/// "(other)". Internal test accounts (<c>marketing.test_accounts</c>) are left out, as in every Marketing Analytics report.
/// </para>
/// </summary>
public static class AdminAdsFunnelReportEndpoints
{
    private const string AdsSource = "ads_page";
    private const string ManualInitiatedAction = "manual_payment.initiated";
    private const string NoneBucket = "(none)";
    private const string OtherBucket = "(other)";
    private static readonly string[] GroupBys = ["campaign", "source", "none"];

    public sealed record AdsFunnelStage(string Key, string Label, int Count, decimal? RateOfPrevious, string? Note);

    public sealed record AdsFunnelRevenue(string Currency, int Orders, decimal Amount);

    public sealed record AdsFunnelReceipts(int Uploaded, int Approved, int Rejected, int Pending);

    public sealed record AdsFunnelGroup(
        string Key, IReadOnlyList<AdsFunnelStage> Stages, AdsFunnelReceipts Receipts, int HeldForSetup,
        IReadOnlyList<AdsFunnelRevenue> Revenue);

    public sealed record AdsFunnelResponse(
        string From, string To, string Timezone, string GroupBy, int MinGroup, DateTimeOffset GeneratedAt,
        AdsFunnelGroup Totals, IReadOnlyList<AdsFunnelGroup> Groups, int MergedGroups,
        string BrowserEventsNote, IReadOnlyList<string> Notes);

    private sealed record QuoteRow(string Id, string UserId, BillingQuoteStatus Status, string Currency, decimal Total, bool HasSession,
        bool Held, string? AttributionJson);

    private sealed class Tally
    {
        public int CodesRequested;
        public int EmailsVerified;
        public int OrdersStarted;
        public int PaymentStarted;
        public int Purchases;
        public int Activated;
        public int HeldForSetup;
        public int ReceiptsUploaded;
        public int ReceiptsApproved;
        public int ReceiptsRejected;
        public int ReceiptsPending;
        public readonly HashSet<string> Users = new(StringComparer.Ordinal);
        public readonly HashSet<string> RegisteredUsers = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (int Orders, decimal Amount)> Revenue = new(StringComparer.OrdinalIgnoreCase);

        public int Size => Math.Max(CodesRequested, OrdersStarted);

        public void Add(Tally other)
        {
            CodesRequested += other.CodesRequested;
            EmailsVerified += other.EmailsVerified;
            OrdersStarted += other.OrdersStarted;
            PaymentStarted += other.PaymentStarted;
            Purchases += other.Purchases;
            Activated += other.Activated;
            HeldForSetup += other.HeldForSetup;
            ReceiptsUploaded += other.ReceiptsUploaded;
            ReceiptsApproved += other.ReceiptsApproved;
            ReceiptsRejected += other.ReceiptsRejected;
            ReceiptsPending += other.ReceiptsPending;
            Users.UnionWith(other.Users);
            RegisteredUsers.UnionWith(other.RegisteredUsers);
            foreach (var (currency, value) in other.Revenue)
            {
                Revenue.TryGetValue(currency, out var current);
                Revenue[currency] = (current.Orders + value.Orders, current.Amount + value.Amount);
            }
        }
    }

    internal static async Task<IResult> GetAdsFunnel(HttpContext http, LearnerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var query = http.Request.Query;
        var end = CairoTime.DayOf(clock.GetUtcNow());
        var start = end.AddDays(-29);
        var fromText = query["from"].ToString().Trim();
        var toText = query["to"].ToString().Trim();
        if (fromText.Length > 0 && !DateOnly.TryParseExact(fromText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
            return new ApiErrorResult(400, "marketing_bad_date", "from must be a date like 2026-11-01.");
        if (toText.Length > 0 && !DateOnly.TryParseExact(toText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
            return new ApiErrorResult(400, "marketing_bad_date", "to must be a date like 2026-11-30.");
        if (start > end) return new ApiErrorResult(400, "marketing_bad_range", "from must not be after to.");
        if (end.DayNumber - start.DayNumber + 1 > Tunables.MarketingMaxRangeDays.Value)
            return new ApiErrorResult(400, "marketing_range_too_long", $"A report can cover at most {Tunables.MarketingMaxRangeDays.Value} days.");

        var groupBy = query["groupBy"].ToString().Trim().ToLowerInvariant();
        if (groupBy.Length == 0) groupBy = "campaign";
        if (!GroupBys.Contains(groupBy)) return new ApiErrorResult(400, "marketing_bad_group", "groupBy must be campaign, source or none.");
        var attributionKey = groupBy == "source" ? "utm_source" : "utm_campaign";

        var fromUtc = CairoTime.DayBoundsUtc(start).StartUtc;
        var toUtc = CairoTime.DayBoundsUtc(end).EndUtc;
        var testIds = await MarketingEventSender.TestLearnerIdsAsync(db, ct);
        var minGroup = Tunables.AdsFunnelMinGroup.Value;

        // ── Server rows (projected, never returned) ─────────────────────────────
        var quotes = (await db.BillingQuotes.AsNoTracking()
                .Where(q => q.Source == AdsSource && q.CreatedAt >= fromUtc && q.CreatedAt < toUtc)
                .Select(q => new QuoteRow(q.Id, q.UserId, q.Status, q.Currency, q.TotalAmount, q.CheckoutSessionId != null,
                    q.ActivationHeldForSetup, q.AttributionJson))
                .ToListAsync(ct))
            .Where(q => !testIds.Contains(q.UserId))
            .ToList();
        var quoteIds = quotes.Select(q => q.Id).ToList();
        var userIds = quotes.Select(q => q.UserId).Distinct().ToList();

        var txByQuote = new Dictionary<string, (bool Any, bool Paid)>(StringComparer.Ordinal);
        var manualByQuote = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var initiated = new HashSet<string>(StringComparer.Ordinal);
        var registered = new HashSet<string>(StringComparer.Ordinal);
        if (quoteIds.Count > 0)
        {
            var txs = await db.PaymentTransactions.AsNoTracking()
                .Where(t => t.QuoteId != null && quoteIds.Contains(t.QuoteId) && t.TransactionType != "refund")
                .Select(t => new { t.QuoteId, t.Status, t.Amount })
                .ToListAsync(ct);
            foreach (var t in txs)
            {
                var paid = t.Amount > 0 && t.Status is "completed" or "refunded" or "disputed";
                txByQuote.TryGetValue(t.QuoteId!, out var current);
                txByQuote[t.QuoteId!] = (true, current.Paid || paid);
            }

            var proofs = await db.ManualPaymentRequests.AsNoTracking()
                .Where(m => m.QuoteId != null && quoteIds.Contains(m.QuoteId) && m.Kind == PaymentProofKinds.LearnerUpload)
                .Select(m => new { m.QuoteId, m.Status })
                .ToListAsync(ct);
            foreach (var p in proofs)
            {
                if (!manualByQuote.TryGetValue(p.QuoteId!, out var list)) manualByQuote[p.QuoteId!] = list = [];
                list.Add(p.Status);
            }

            initiated = (await db.AuditEvents.AsNoTracking()
                    .Where(a => a.Action == ManualInitiatedAction && a.ResourceId != null && quoteIds.Contains(a.ResourceId))
                    .Select(a => a.ResourceId!)
                    .Distinct()
                    .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

            registered = (await db.LearnerRegistrationProfiles.AsNoTracking()
                    .Where(p => userIds.Contains(p.LearnerUserId) && p.RegistrationMethod == "ads_checkout" && !p.AccountSetupPending)
                    .Select(p => p.LearnerUserId)
                    .Distinct()
                    .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
        }

        var challenges = await db.GuestCheckoutChallenges.AsNoTracking()
            .Where(c => c.CreatedAt >= fromUtc && c.CreatedAt < toUtc)
            .Select(c => new { Verified = c.VerifiedAt != null, c.ContextJson })
            .ToListAsync(ct);

        // ── Tally per group ───────────────────────────────────────────────────
        var tallies = new Dictionary<string, Tally>(StringComparer.Ordinal);
        Tally For(string key)
        {
            if (!tallies.TryGetValue(key, out var tally)) tallies[key] = tally = new Tally();
            return tally;
        }

        foreach (var c in challenges)
        {
            var tally = For(groupBy == "none" ? "All" : GroupKey(c.ContextJson, attributionKey));
            tally.CodesRequested++;
            if (c.Verified) tally.EmailsVerified++;
        }

        foreach (var q in quotes)
        {
            var tally = For(groupBy == "none" ? "All" : GroupKey(q.AttributionJson, attributionKey));
            tally.OrdersStarted++;
            tally.Users.Add(q.UserId);
            if (registered.Contains(q.UserId)) tally.RegisteredUsers.Add(q.UserId);

            txByQuote.TryGetValue(q.Id, out var tx);
            manualByQuote.TryGetValue(q.Id, out var receipts);
            receipts ??= [];
            if (q.HasSession || tx.Any || initiated.Contains(q.Id) || receipts.Count > 0) tally.PaymentStarted++;

            tally.ReceiptsUploaded += receipts.Count;
            foreach (var status in receipts)
            {
                if (status is "approved" or "paid") tally.ReceiptsApproved++;
                else if (status == "rejected") tally.ReceiptsRejected++;
                else if (status is "pending" or "needs_review") tally.ReceiptsPending++;
            }

            var purchased = tx.Paid || receipts.Any(s => s is "approved" or "paid");
            if (purchased)
            {
                tally.Purchases++;
                tally.Revenue.TryGetValue(q.Currency, out var rev);
                tally.Revenue[q.Currency] = (rev.Orders + 1, rev.Amount + q.Total);
            }

            if (q.Status == BillingQuoteStatus.Completed) tally.Activated++;
            if (q.Held && q.Status != BillingQuoteStatus.Completed) tally.HeldForSetup++;
        }

        // Small groups are merged into "(other)" so a group cannot point to a single buyer.
        var groups = new List<(string Key, Tally Tally)>();
        var other = new Tally();
        var merged = 0;
        foreach (var (key, tally) in tallies.OrderByDescending(t => t.Value.OrdersStarted).ThenByDescending(t => t.Value.CodesRequested).ThenBy(t => t.Key, StringComparer.Ordinal))
        {
            if (groupBy != "none" && tally.Size < minGroup)
            {
                other.Add(tally);
                merged++;
            }
            else
            {
                groups.Add((key, tally));
            }
        }
        if (merged > 0) groups.Add((OtherBucket, other));

        var totals = new Tally();
        foreach (var t in tallies.Values) totals.Add(t);

        var notes = new List<string>
        {
            "Orders: ads page orders created in the range (Cairo days). Code requests: checkout email codes requested in the range.",
            "A receipt upload is not a purchase. A purchase is an order with a confirmed online payment above zero or a receipt an admin approved, counted once per order.",
            "Revenue is the order total in the order currency. Different currencies are never added together.",
            $"Campaigns or sources with fewer than {minGroup} orders and code requests are merged into \"(other)\". Internal test accounts are left out.",
        };

        return Results.Ok(new AdsFunnelResponse(
            start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            CairoTime.Name,
            groupBy,
            minGroup,
            clock.GetUtcNow(),
            ToGroup("Total", totals),
            groups.Select(g => ToGroup(g.Key, g.Tally)).ToList(),
            merged,
            "Landing page views, profession and exam format choices, product views and selections happen in the browser and are not stored on the server. See them in Google Analytics 4 and Meta Events Manager.",
            notes));
    }

    private static AdsFunnelGroup ToGroup(string key, Tally t)
    {
        var raw = new (string Key, string Label, int Count, string? Note)[]
        {
            ("code_requested", "Checkout code requested", t.CodesRequested, null),
            ("email_verified", "Email verified", t.EmailsVerified, null),
            ("begin_checkout", "Order started", t.OrdersStarted, "Order created after the email was verified."),
            ("payment_initiated", "Payment started", t.PaymentStarted, "Online checkout opened, or a manual payment method chosen."),
            ("purchase", "Purchase (verified paid order)", t.Purchases, "Confirmed online payment or admin-approved receipt; once per order."),
            ("access_activated", "Access activated", t.Activated, null),
            ("registration_completed", "Registration completed", t.RegisteredUsers.Count, "Distinct buyers who finished account setup."),
        };

        var stages = new List<AdsFunnelStage>(raw.Length);
        int? previous = null;
        foreach (var s in raw)
        {
            decimal? rate = previous is > 0 ? Math.Round((decimal)s.Count / previous.Value * 100m, 1) : null;
            stages.Add(new AdsFunnelStage(s.Key, s.Label, s.Count, rate, s.Note));
            previous = s.Count;
        }

        return new AdsFunnelGroup(
            key,
            stages,
            new AdsFunnelReceipts(t.ReceiptsUploaded, t.ReceiptsApproved, t.ReceiptsRejected, t.ReceiptsPending),
            t.HeldForSetup,
            t.Revenue.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
                .Select(r => new AdsFunnelRevenue(r.Key.ToUpperInvariant(), r.Value.Orders, r.Value.Amount))
                .ToList());
    }

    /// <summary>
    /// The UTM value from an order's attribution (a flat object) or a code request's stored context (attribution under
    /// <c>Attribution</c>). Missing or unreadable is "(none)".
    /// </summary>
    private static string GroupKey(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return NoneBucket;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return NoneBucket;
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "Attribution", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.Object)
                {
                    root = property.Value;
                    break;
                }
            }

            foreach (var property in root.EnumerateObject())
            {
                if (!string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)) continue;
                if (property.Value.ValueKind != JsonValueKind.String) return NoneBucket;
                var value = (property.Value.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                if (value.Length == 0) return NoneBucket;
                return value.Length <= 100 ? value : value[..100];
            }
        }
        catch (JsonException)
        {
            // Unreadable attribution counts as untagged.
        }

        return NoneBucket;
    }
}
