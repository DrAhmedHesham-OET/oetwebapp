using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiReporting;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Marketing;

/// <summary>One row of the report catalogue. <see cref="InternalOnly"/> reports carry order-level rows and are never in the agency pack.</summary>
public sealed record MarketingReportInfo(string Key, string Number, string Title, string Description, string DateBasis, bool InternalOnly);

/// <summary>The filters shared by every report. Dates are Cairo calendar days, both ends included.</summary>
public sealed record MarketingFilter(
    DateOnly From,
    DateOnly To,
    string Granularity,
    string? Source,
    string? Medium,
    string? Campaign,
    string? Profession,
    string? Sku,
    string? Gateway,
    string? Currency)
{
    /// <summary>The filters as one readable line for export information.</summary>
    public string Describe()
    {
        var parts = new List<string> { $"granularity={Granularity}" };
        void Add(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) parts.Add($"{name}={value}"); }
        Add("source", Source);
        Add("medium", Medium);
        Add("campaign", Campaign);
        Add("profession", Profession);
        Add("sku", Sku);
        Add("provider", Gateway);
        Add("currency", Currency);
        return string.Join("; ", parts);
    }
}

/// <summary>One report as a plain table. Cells are string, int, long, decimal or null.</summary>
public sealed class MarketingTable
{
    public required MarketingReportInfo Info { get; init; }
    public required IReadOnlyList<string> Headers { get; init; }
    public required List<object?[]> Rows { get; init; }

    /// <summary>Plain-language state when the table is empty or partly unavailable.</summary>
    public string Status { get; set; } = "";

    public List<string> Notes { get; } = [];
}

public sealed record MarketingFilterOptions(
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Mediums,
    IReadOnlyList<string> Campaigns,
    IReadOnlyList<string> Professions,
    IReadOnlyList<string> Skus,
    IReadOnlyList<string> Gateways,
    IReadOnlyList<string> Currencies);

/// <summary>
/// Marketing Analytics reports (owner brief 2026-11-01). The application database is the authoritative sale ledger:
/// a sale is a <see cref="PaymentTransaction"/> that reached completed (or later refunded or disputed) with an amount above zero.
/// Free access, admin grants, extensions, credits, 100% coupons and "Mark as Fulfilled" never create such a row, so they never count.
/// Nothing here writes to orders; the only write is the audit row of an export.
/// </summary>
public sealed class MarketingAnalyticsService(LearnerDbContext db, TimeProvider clock)
{
    public const string ReportVersion = "1.0";
    public const string NotConnected = "N/A (not connected)";
    public const string UnknownBucket = "(unknown)";

    public static readonly IReadOnlyList<MarketingReportInfo> Catalogue =
    [
        new("overview", "00", "Overview", "Headline numbers for the range against the preceding range of equal length. Registrations are new accounts; checkout starts and paid orders are unique orders.", "register date, checkout date, paid date", false),
        new("traffic", "01", "Traffic & landing pages", "Sign-ups by the page the candidate first landed on. Website and Web App sessions and users come from Google Analytics and show N/A until it is connected.", "register date (visit date once Google Analytics is connected)", false),
        new("attribution", "02", "Campaign attribution", "Sign-ups and paid orders by first-touch UTM source, medium, campaign and content. Candidates with no campaign tags sit in the (unknown) bucket.", "register date; paid date for orders", false),
        new("registrations", "03", "Registrations", "New candidate accounts by period, profession (course interest) and first-touch source. No names, emails or phone numbers.", "register date", false),
        new("leads", "04", "Leads & contacts", "Confirmed enquiries, WhatsApp link clicks and the free placement-test sign-ups, kept separate. A link click is never counted as a lead.", "register date; click date for WhatsApp", false),
        new("engagement", "05", "Course engagement", "Per course or package code: checkout starts and paid orders. Page views, selected items and free-sample activity need Google Analytics.", "checkout date, paid date", false),
        new("funnel", "06", "Conversion funnel", "Landing, course view, sign-up, checkout start, paid order, with the stage rates and what each rate is divided by.", "register date, checkout date, paid date", false),
        new("abandonment", "07", "Checkout abandonment", "Every checkout start by outcome (paid, failed, pending, abandoned) and payment provider, with the median minutes to payment.", "checkout date", false),
        new("sales", "08", "Confirmed sales & revenue", "Unique paid orders with the actual paid amount and currency, by course or package code, profession and payment provider. GBP and EGP are never added together.", "paid date", false),
        new("refunds", "09", "Refunds & net revenue", "Recorded refunds against gross revenue in the same range, per currency and provider. Net revenue is gross minus refunds.", "refund date for refunds, paid date for gross", false),
        new("reconciliation", "10", "Payment reconciliation", "Provider notices against internal paid orders against purchase events sent to Meta and Google, with the reason a difference can be genuine.", "received date, paid date", false),
        new("packages", "11", "Package & profession sales", "Checkout starts, paid orders and conversion by stable package code and the candidate's profession.", "checkout date, paid date", false),
        new("trends", "12", "Daily / weekly / monthly", "Trends by period, the range total, the preceding range total and the change.", "register, checkout, paid and refund dates", false),
        new("channels", "13", "Channel & source performance", "Paid, organic search, organic social, referral, email, other campaign and unknown, with attributed against unattributed orders.", "register date; paid date for orders", false),
        new("health", "14", "Data health & QA", "Missing campaign tags, excluded test and sandbox rows, free orders left out of revenue, failed provider notices and delayed events.", "register, paid and received dates", false),
        new("spend", "15", "Ad spend, CPA & ROAS", "Only once Meta cost data is connected or reviewed spend is imported. Until then every figure is N/A, never zero.", "spend date", false),
        new("orders_ledger", "16", "Orders ledger (internal)", "Every unique paid order with its order id, provider reference, status, amount and first-touch campaign. Internal finance use only.", "paid date", true),
    ];

    public static MarketingReportInfo? Find(string key)
        => Catalogue.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));

    // Data rows

    private sealed record RegRow(string Learner, DateTimeOffset At, string? Source, string? Medium, string? Campaign, string? Content, string? Referrer, string? Landing, string? Profession, string? Purpose);

    private sealed record ProfRow(string Learner, string? Source, string? Medium, string? Campaign, string? Referrer, string? Profession);

    private sealed record TxRow(Guid Id, string Learner, string Gateway, string Reference, string Type, string Status, decimal Amount, string Currency, string? ProductId, string? QuoteId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    private sealed record RefundRow(string TransactionKey, string Gateway, decimal Amount, string Currency, DateTimeOffset At);

    private sealed record HookRow(string Gateway, string Processing, string Verification, string? Normalized, string EventType, string? Ref);

    private sealed record Sale(
        Guid Id, string OrderKey, string Learner, string Gateway, string Reference, string Status, decimal Amount, string Currency,
        string Sku, string? Profession, string? Source, string? Medium, string? Campaign, string Channel,
        DateTimeOffset CreatedAt, DateTimeOffset PaidAt);

    private sealed class Data
    {
        public List<RegRow> Regs { get; init; } = [];
        public List<Sale> Sales { get; init; } = [];
        public List<Sale> Checkouts { get; init; } = [];
        public List<(Sale Sale, string Outcome)> CheckoutOutcomes { get; init; } = [];
        public List<RefundView> Refunds { get; init; } = [];
        public List<HookRow> Hooks { get; init; } = [];
        public List<(string Id, string Status)> Outbox { get; init; } = [];
        public int TestRegs { get; set; }
        public int TestTx { get; set; }
        public int SandboxTx { get; set; }
        public int FreeTx { get; set; }
        public DateTimeOffset GeneratedAt { get; set; }
    }

    private sealed record RefundView(string Gateway, decimal Amount, string Currency, DateTimeOffset At, string? Sku, string? Profession, string? Source, string? Medium, string? Campaign);

    // Filter options and audit

    public async Task<MarketingFilterOptions> GetFilterOptionsAsync(CancellationToken ct)
    {
        var profiles = db.LearnerRegistrationProfiles.AsNoTracking();
        var sources = await profiles.Where(p => p.UtmSource != null).Select(p => p.UtmSource!).Distinct().OrderBy(x => x).Take(200).ToListAsync(ct);
        var mediums = await profiles.Where(p => p.UtmMedium != null).Select(p => p.UtmMedium!).Distinct().OrderBy(x => x).Take(200).ToListAsync(ct);
        var campaigns = await profiles.Where(p => p.UtmCampaign != null).Select(p => p.UtmCampaign!).Distinct().OrderBy(x => x).Take(300).ToListAsync(ct);
        var professions = await profiles.Where(p => p.ProfessionId != null).Select(p => p.ProfessionId!).Distinct().OrderBy(x => x).Take(50).ToListAsync(ct);
        var skus = await db.BillingQuotes.AsNoTracking().Where(q => q.PlanCode != null).Select(q => q.PlanCode!).Distinct().OrderBy(x => x).Take(300).ToListAsync(ct);
        var gateways = await db.PaymentTransactions.AsNoTracking().Select(t => t.Gateway).Distinct().OrderBy(x => x).ToListAsync(ct);
        var currencies = await db.PaymentTransactions.AsNoTracking().Select(t => t.Currency).Distinct().OrderBy(x => x).ToListAsync(ct);
        return new MarketingFilterOptions(sources, mediums, campaigns, professions, skus, gateways, currencies);
    }

    public async Task RecordExportAsync(string actorId, string actorName, string action, string resource, object details, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = actorId,
            ActorName = actorName.Length <= 128 ? actorName : actorName[..128],
            Action = action,
            ResourceType = "MarketingAnalytics",
            ResourceId = resource.Length <= 64 ? resource : resource[..64],
            Details = JsonSerializer.Serialize(details),
            OccurredAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    // Entry point

    /// <summary>Builds the requested reports (all when <paramref name="keys"/> is null) from one load of the data.</summary>
    public async Task<(IReadOnlyList<MarketingTable> Tables, DateTimeOffset GeneratedAt)> BuildAsync(
        MarketingFilter filter, bool includeInternal, IReadOnlyCollection<string>? keys, CancellationToken ct)
    {
        var data = await LoadAsync(filter, ct);
        var tables = new List<MarketingTable>();
        foreach (var info in Catalogue)
        {
            if (info.InternalOnly && !includeInternal) continue;
            if (keys is not null && !keys.Contains(info.Key, StringComparer.OrdinalIgnoreCase)) continue;
            tables.Add(BuildOne(info, data, filter));
        }

        return (tables, data.GeneratedAt);
    }

    private async Task<Data> LoadAsync(MarketingFilter f, CancellationToken ct)
    {
        var span = f.To.DayNumber - f.From.DayNumber + 1;
        var prevFrom = f.From.AddDays(-span);
        var fromUtc = CairoTime.DayBoundsUtc(prevFrom).StartUtc;
        var toUtc = CairoTime.DayBoundsUtc(f.To).EndUtc;

        var testIds = await MarketingEventSender.TestLearnerIdsAsync(db, ct);

        var regs = await db.LearnerRegistrationProfiles.AsNoTracking()
            .Where(p => p.CreatedAt >= fromUtc && p.CreatedAt < toUtc)
            .Select(p => new RegRow(p.LearnerUserId, p.CreatedAt, p.UtmSource, p.UtmMedium, p.UtmCampaign, p.UtmContent, p.ReferrerUrl, p.LandingPath, p.ProfessionId, p.RegistrationPurpose))
            .ToListAsync(ct);

        var txs = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.TransactionType != "refund"
                && ((t.CreatedAt >= fromUtc && t.CreatedAt < toUtc) || (t.UpdatedAt >= fromUtc && t.UpdatedAt < toUtc)))
            .Select(t => new TxRow(t.Id, t.LearnerUserId, t.Gateway, t.GatewayTransactionId, t.TransactionType, t.Status, t.Amount, t.Currency, t.ProductId, t.QuoteId, t.CreatedAt, t.UpdatedAt))
            .ToListAsync(ct);

        var refundRaw = await db.OrderRefunds.AsNoTracking()
            .Where(r => r.Status == "succeeded" && r.CreatedAt >= fromUtc && r.CreatedAt < toUtc)
            .Select(r => new RefundRow(r.PaymentTransactionId, r.Gateway, r.Amount, r.Currency, r.CreatedAt))
            .ToListAsync(ct);

        // A refund usually belongs to an older payment: load those payments too so the refund keeps its course and campaign.
        var refundKeys = refundRaw.Select(r => r.TransactionKey).Distinct().ToList();
        if (refundKeys.Count > 0)
        {
            var refundGuids = refundKeys.Select(k => Guid.TryParse(k, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
            var known = txs.Select(t => t.Id).ToHashSet();
            var extra = await db.PaymentTransactions.AsNoTracking()
                .Where(t => refundGuids.Contains(t.Id) || refundKeys.Contains(t.GatewayTransactionId))
                .Select(t => new TxRow(t.Id, t.LearnerUserId, t.Gateway, t.GatewayTransactionId, t.TransactionType, t.Status, t.Amount, t.Currency, t.ProductId, t.QuoteId, t.CreatedAt, t.UpdatedAt))
                .ToListAsync(ct);
            txs.AddRange(extra.Where(t => !known.Contains(t.Id)));
        }

        var hooks = await db.PaymentWebhookEvents.AsNoTracking()
            .Where(w => w.ReceivedAt >= fromUtc && w.ReceivedAt < toUtc)
            .Select(w => new HookRow(w.Gateway, w.ProcessingStatus, w.VerificationStatus, w.NormalizedStatus, w.EventType, w.GatewayTransactionId))
            .ToListAsync(ct);

        var quoteIds = txs.Where(t => t.QuoteId != null).Select(t => t.QuoteId!).Distinct().ToList();
        var plans = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (quoteIds.Count > 0)
        {
            plans = await db.BillingQuotes.AsNoTracking()
                .Where(q => quoteIds.Contains(q.Id))
                .Select(q => new { q.Id, q.PlanCode })
                .ToDictionaryAsync(q => q.Id, q => q.PlanCode, StringComparer.Ordinal, ct);
        }

        var learnerIds = txs.Select(t => t.Learner).Distinct().ToList();
        var profiles = new Dictionary<string, ProfRow>(StringComparer.Ordinal);
        if (learnerIds.Count > 0)
        {
            profiles = await db.LearnerRegistrationProfiles.AsNoTracking()
                .Where(p => learnerIds.Contains(p.LearnerUserId))
                .Select(p => new ProfRow(p.LearnerUserId, p.UtmSource, p.UtmMedium, p.UtmCampaign, p.ReferrerUrl, p.ProfessionId))
                .ToDictionaryAsync(p => p.Learner, StringComparer.Ordinal, ct);
        }

        var data = new Data { GeneratedAt = clock.GetUtcNow() };

        foreach (var r in regs)
        {
            if (testIds.Contains(r.Learner)) { data.TestRegs++; continue; }
            if (MatchesAttribution(r.Source, r.Medium, r.Campaign, r.Profession, f)) data.Regs.Add(r);
        }

        var failedRefs = hooks.Where(h => h.EventType.Contains("failed", StringComparison.OrdinalIgnoreCase) && h.Ref is not null)
            .Select(h => h.Ref!).ToHashSet(StringComparer.Ordinal);
        var allSales = new Dictionary<Guid, Sale>();
        foreach (var t in txs)
        {
            if (testIds.Contains(t.Learner)) { data.TestTx++; continue; }
            if (t.Reference.Contains("_sandbox_", StringComparison.OrdinalIgnoreCase)) { data.SandboxTx++; continue; }

            plans.TryGetValue(t.QuoteId ?? string.Empty, out var planCode);
            var sku = !string.IsNullOrWhiteSpace(planCode) ? planCode! : !string.IsNullOrWhiteSpace(t.ProductId) ? t.ProductId! : "unknown";
            profiles.TryGetValue(t.Learner, out var prof);
            var sale = new Sale(
                t.Id, t.QuoteId ?? t.Id.ToString("N"), t.Learner, t.Gateway, t.Reference, t.Status, t.Amount, t.Currency,
                sku, prof?.Profession, prof?.Source, prof?.Medium, prof?.Campaign, ChannelOf(prof?.Source, prof?.Medium, prof?.Referrer),
                t.CreatedAt, t.UpdatedAt);
            allSales[t.Id] = sale;

            if (IsPaidStatus(t.Status) && t.Amount <= 0) { data.FreeTx++; continue; }
            if (!MatchesSale(sale, f)) continue;

            // A provider "payment failed" notice leaves the payment pending on purpose (the buyer may retry), so the report reads it from the notice.
            var outcome = OutcomeOf(t.Status, t.Amount, t.CreatedAt);
            if (outcome != "paid" && (failedRefs.Contains(t.Reference) || (t.QuoteId is not null && failedRefs.Contains(t.QuoteId)))) outcome = "failed";
            data.Checkouts.Add(sale);
            data.CheckoutOutcomes.Add((sale, outcome));
            if (IsPaidStatus(t.Status) && t.Amount > 0) data.Sales.Add(sale);
        }

        var byKey = new Dictionary<string, Sale>(StringComparer.Ordinal);
        foreach (var s in allSales.Values)
        {
            byKey[s.Id.ToString()] = s;
            byKey[s.Reference] = s;
        }

        var noSaleFilter = string.IsNullOrWhiteSpace(f.Sku) && string.IsNullOrWhiteSpace(f.Gateway) && string.IsNullOrWhiteSpace(f.Source)
            && string.IsNullOrWhiteSpace(f.Medium) && string.IsNullOrWhiteSpace(f.Campaign) && string.IsNullOrWhiteSpace(f.Profession);
        foreach (var r in refundRaw)
        {
            if (byKey.TryGetValue(r.TransactionKey, out var s))
            {
                if (testIds.Contains(s.Learner) || !MatchesSale(s, f)) continue;
                if (!string.IsNullOrWhiteSpace(f.Currency) && !string.Equals(r.Currency, f.Currency, StringComparison.OrdinalIgnoreCase)) continue;
                data.Refunds.Add(new RefundView(r.Gateway, r.Amount, r.Currency, r.At, s.Sku, s.Profession, s.Source, s.Medium, s.Campaign));
            }
            else if (noSaleFilter && (string.IsNullOrWhiteSpace(f.Currency) || string.Equals(r.Currency, f.Currency, StringComparison.OrdinalIgnoreCase)))
            {
                data.Refunds.Add(new RefundView(r.Gateway, r.Amount, r.Currency, r.At, null, null, null, null, null));
            }
        }

        data.Hooks.AddRange(hooks);

        var outbox = await db.AnalyticsEvents.AsNoTracking()
            .Where(e => e.Id.StartsWith(MarketingIds.OutboxPrefix) && e.OccurredAt >= fromUtc && e.OccurredAt < toUtc)
            .Select(e => new { e.Id, e.EventName })
            .ToListAsync(ct);
        foreach (var o in outbox) data.Outbox.Add((o.Id, o.EventName));
        return data;
    }

    // Rules

    private static bool IsPaidStatus(string status) => status is "completed" or "refunded" or "disputed";

    private string OutcomeOf(string status, decimal amount, DateTimeOffset createdAt)
    {
        if (IsPaidStatus(status) && amount > 0) return "paid";
        if (status == "failed") return "failed";
        var age = clock.GetUtcNow() - createdAt;
        return age.TotalHours >= Tunables.MarketingAbandonedAfterHours.Value ? "abandoned" : "pending";
    }

    private static bool Match(string? value, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        if (filter == UnknownBucket) return string.IsNullOrWhiteSpace(value);
        return string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesAttribution(string? source, string? medium, string? campaign, string? profession, MarketingFilter f)
        => Match(source, f.Source) && Match(medium, f.Medium) && Match(campaign, f.Campaign) && Match(profession, f.Profession);

    private static bool MatchesSale(Sale s, MarketingFilter f)
        => MatchesAttribution(s.Source, s.Medium, s.Campaign, s.Profession, f)
           && Match(s.Sku, f.Sku) && Match(s.Gateway, f.Gateway) && Match(s.Currency, f.Currency);

    private static readonly HashSet<string> SearchLabels = new(StringComparer.Ordinal) { "google", "bing", "duckduckgo", "yahoo", "baidu", "yandex", "ecosia" };
    private static readonly HashSet<string> SocialLabels = new(StringComparer.Ordinal) { "facebook", "instagram", "twitter", "linkedin", "youtube", "tiktok", "whatsapp", "telegram", "reddit", "pinterest", "fb", "ig" };
    private static readonly HashSet<string> SocialHosts = new(StringComparer.Ordinal) { "t.co", "x.com", "t.me", "wa.me" };

    private static bool HasLabel(string host, HashSet<string> labels) => host.Split('.').Any(labels.Contains);

    /// <summary>Channel from first-touch campaign tags, then the referrer. No tags and no referrer is Unknown, never guessed as Direct.</summary>
    internal static string ChannelOf(string? source, string? medium, string? referrer)
    {
        var m = (medium ?? string.Empty).Trim().ToLowerInvariant();
        var s = (source ?? string.Empty).Trim().ToLowerInvariant();
        if (m.Contains("paid", StringComparison.Ordinal) || m is "cpc" or "ppc" or "cpm" or "display") return "Paid";
        if (m == "email") return "Email";
        if (m == "organic") return HasLabel(s, SocialLabels) ? "Organic social" : "Organic search";
        if (s.Length > 0 || m.Length > 0) return "Other campaign";

        string? host = null;
        if (!string.IsNullOrWhiteSpace(referrer) && Uri.TryCreate(referrer, UriKind.Absolute, out var uri)) host = uri.Host.ToLowerInvariant();
        if (host is null) return "Unknown (no attribution)";
        if (host.EndsWith("oetwithdrhesham.co.uk", StringComparison.Ordinal)) return "Direct / own site";
        if (HasLabel(host, SearchLabels)) return "Organic search";
        if (SocialHosts.Contains(host) || HasLabel(host, SocialLabels)) return "Organic social";
        return "Referral";
    }

    private static string Provider(string gateway) => gateway.ToLowerInvariant() switch
    {
        "whop" => "Whop",
        "fawaterak" => "Fawaterak",
        "manual" => "Manual (confirmed by staff)",
        "paypal" => "PayPal",
        "stripe" => "Stripe",
        _ => gateway,
    };

    private static string Cairo(DateTimeOffset at)
        => TimeZoneInfo.ConvertTimeFromUtc(at.UtcDateTime, CairoTime.Zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset at) => CairoTime.DayOf(at).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool In(DateTimeOffset at, DateOnly start, DateOnly end)
    {
        var d = CairoTime.DayOf(at);
        return d >= start && d <= end;
    }

    private static DateOnly BucketStart(DateOnly day, string granularity) => granularity switch
    {
        "week" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        "month" => new DateOnly(day.Year, day.Month, 1),
        _ => day,
    };

    private static string Bucket(DateTimeOffset at, string granularity)
        => BucketStart(CairoTime.DayOf(at), granularity).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object Pct(int part, int whole)
        => whole == 0 ? "N/A (no denominator)" : (object)Math.Round(100m * part / whole, 1);

    private static string Or(string? value) => string.IsNullOrWhiteSpace(value) ? UnknownBucket : value!;

    private static string CleanPath(string? landing)
    {
        if (string.IsNullOrWhiteSpace(landing)) return UnknownBucket;
        var cut = landing.IndexOfAny(['?', '#']);
        var path = cut >= 0 ? landing[..cut] : landing;
        if (path.Length == 0) path = "/";
        return path.Length <= 120 ? path : path[..120];
    }

    private static decimal Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        var mid = values.Count / 2;
        var value = values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2d;
        return Math.Round((decimal)value, 1);
    }

    // Reports

    private sealed record Totals(int Regs, int Checkouts, int Paid, Dictionary<string, decimal> Gross, Dictionary<string, decimal> Refunded);

    private static Totals Compute(Data d, DateOnly start, DateOnly end)
    {
        var gross = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var paid = d.Sales.Where(s => In(s.PaidAt, start, end)).GroupBy(s => s.OrderKey).Select(g => g.First()).ToList();
        foreach (var s in paid) gross[s.Currency] = gross.GetValueOrDefault(s.Currency) + s.Amount;

        var refunded = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var refund in d.Refunds.Where(x => In(x.At, start, end))) refunded[refund.Currency] = refunded.GetValueOrDefault(refund.Currency) + refund.Amount;

        return new Totals(
            d.Regs.Count(r => In(r.At, start, end)),
            d.Checkouts.Where(c => In(c.CreatedAt, start, end)).Select(c => c.OrderKey).Distinct().Count(),
            paid.Count,
            gross,
            refunded);
    }

    private MarketingTable Table(MarketingReportInfo info, string[] headers, List<object?[]> rows, string status = "")
    {
        var table = new MarketingTable { Info = info, Headers = headers, Rows = rows, Status = status };
        if (rows.Count == 0 && status.Length == 0) table.Status = "No data in the selected range and filters. The file still contains the column headers.";
        return table;
    }

    private MarketingTable BuildOne(MarketingReportInfo info, Data d, MarketingFilter f)
    {
        var span = f.To.DayNumber - f.From.DayNumber + 1;
        var prevFrom = f.From.AddDays(-span);
        var prevTo = f.From.AddDays(-1);
        var regs = d.Regs.Where(r => In(r.At, f.From, f.To)).ToList();
        var sales = d.Sales.Where(s => In(s.PaidAt, f.From, f.To)).GroupBy(s => s.OrderKey).Select(g => g.First()).ToList();
        var checkouts = d.CheckoutOutcomes.Where(c => In(c.Sale.CreatedAt, f.From, f.To)).GroupBy(c => c.Sale.OrderKey).Select(g => g.First()).ToList();

        switch (info.Key)
        {
            case "overview":
            {
                var cur = Compute(d, f.From, f.To);
                var prev = Compute(d, prevFrom, prevTo);
                var rows = new List<object?[]>
                {
                    Metric("Visitors / sessions", NotConnected, null, NotConnected, "Google Analytics users and sessions. Consent-aware, not the same as Meta clicks."),
                    Metric("New registrations", cur.Regs, null, prev.Regs, "Unique candidate accounts created in the range."),
                    Metric("Checkout starts", cur.Checkouts, null, prev.Checkouts, "Unique orders with a payment session started. Repeated clicks are not summed."),
                    Metric("Paid orders", cur.Paid, null, prev.Paid, "Unique orders with a verified paid payment. Free access, grants, extensions and 100% coupons are not included."),
                };
                foreach (var cur2 in cur.Gross.Keys.Union(cur.Refunded.Keys).Union(prev.Gross.Keys).Union(prev.Refunded.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    var g = cur.Gross.GetValueOrDefault(cur2); var r = cur.Refunded.GetValueOrDefault(cur2);
                    var pg = prev.Gross.GetValueOrDefault(cur2); var pr = prev.Refunded.GetValueOrDefault(cur2);
                    rows.Add(Metric("Gross revenue", g, cur2, pg, "Actual confirmed order value in the order's own currency."));
                    rows.Add(Metric("Refunds", r, cur2, pr, "Recorded refunds in the range."));
                    rows.Add(Metric("Net revenue", g - r, cur2, pg - pr, "Gross minus refunds."));
                }

                rows.Add(Metric("Registration to checkout rate (%)", Pct(cur.Checkouts, cur.Regs), null, Pct(prev.Checkouts, prev.Regs), "Checkout starts divided by registrations in the same range (different candidates, so a ratio of totals, not a cohort)."));
                rows.Add(Metric("Checkout to paid rate (%)", Pct(cur.Paid, cur.Checkouts), null, Pct(prev.Paid, prev.Checkouts), "Paid orders divided by checkout starts in the same range."));
                return Table(info, ["metric", "value", "currency", "previous_range_value", "change_pct", "definition"], rows);

                object?[] Metric(string name, object? value, string? currency, object? previous, string definition)
                    => [name, value, currency ?? "n/a", previous, ChangePct(value, previous), definition];
            }

            case "traffic":
            {
                var rows = regs
                    .GroupBy(r => (Path: CleanPath(r.Landing), Source: Or(r.Source), Medium: Or(r.Medium)))
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Path, StringComparer.Ordinal)
                    .Select(g => (object?[])["app", g.Key.Path, g.Key.Source, g.Key.Medium, g.Count(), NotConnected, NotConnected, NotConnected])
                    .ToList();
                var t = Table(info, ["property", "entry_page", "source", "medium", "registrations", "sessions", "users", "engagement"], rows);
                t.Notes.Add("Sessions, users and engagement come from Google Analytics and show N/A until it is connected. Only first-party sign-ups are counted here.");
                return t;
            }

            case "attribution":
            {
                var keys = new Dictionary<(string, string, string, string), (int Regs, int Paid, DateTimeOffset? First, DateTimeOffset? Last)>();
                foreach (var g in regs.GroupBy(r => (Or(r.Source), Or(r.Medium), Or(r.Campaign), Or(r.Content))))
                    keys[g.Key] = (g.Count(), 0, g.Min(r => r.At), g.Max(r => r.At));
                foreach (var g in sales.GroupBy(s => (Or(s.Source), Or(s.Medium), Or(s.Campaign), "n/a")))
                {
                    var match = keys.Keys.Where(k => k.Item1 == g.Key.Item1 && k.Item2 == g.Key.Item2 && k.Item3 == g.Key.Item3).ToList();
                    var key = match.Count > 0 ? match[0] : (g.Key.Item1, g.Key.Item2, g.Key.Item3, "n/a");
                    var e = keys.GetValueOrDefault(key);
                    keys[key] = (e.Regs, e.Paid + g.Count(), e.First, e.Last);
                }

                var rows = keys.OrderByDescending(k => k.Value.Regs).ThenBy(k => k.Key.Item1, StringComparer.Ordinal)
                    .Select(k => (object?[])[k.Key.Item1, k.Key.Item2, k.Key.Item3, k.Key.Item4, k.Value.Regs, k.Value.Paid,
                        k.Value.First is { } a ? Day(a) : "n/a", k.Value.Last is { } b ? Day(b) : "n/a", NotConnected])
                    .ToList();
                var t = Table(info, ["utm_source", "utm_medium", "utm_campaign", "utm_content", "registrations", "paid_orders", "first_registration", "last_registration", "click_ids"], rows);
                t.Notes.Add("First-touch model: the campaign tags saved when the account was created. Paid orders are credited to the buyer's first-touch campaign. Registrations do not store ad click ids; checkout orders do (fbclid, ttclid, gclid), see the landing-order ledger.");
                return t;
            }

            case "registrations":
            {
                var rows = regs
                    .GroupBy(r => (Period: Bucket(r.At, f.Granularity), Profession: Or(r.Profession), Source: Or(r.Source), Medium: Or(r.Medium), Campaign: Or(r.Campaign), Purpose: r.Purpose ?? "standard"))
                    .OrderBy(g => g.Key.Period, StringComparer.Ordinal).ThenByDescending(g => g.Count())
                    .Select(g => (object?[])[g.Key.Period, g.Key.Profession, g.Key.Source, g.Key.Medium, g.Key.Campaign, g.Key.Purpose, g.Count()])
                    .ToList();
                return Table(info, ["period_start", "profession", "utm_source", "utm_medium", "utm_campaign", "signup_type", "registrations"], rows);
            }

            case "leads":
            {
                var placement = regs.Count(r => string.Equals(r.Purpose, "placement", StringComparison.OrdinalIgnoreCase));
                var rows = new List<object?[]>
                {
                    (object?[])["Confirmed enquiries (website contact form)", NotConnected, "Contact form messages are stored by the website, not in the Web App database, so they cannot be counted here yet."],
                    (object?[])["WhatsApp link clicks", NotConnected, "Click intent only, from Google Analytics. Never counted as a lead."],
                    (object?[])["Telegram link clicks", NotConnected, "Click intent only, from Google Analytics."],
                    (object?[])["Free placement-test sign-ups", placement, "Accounts created for the free placement test. A sign-up, shown on its own line."],
                };
                return Table(info, ["metric", "value", "definition"], rows);
            }

            case "engagement":
            {
                var skus = checkouts.Select(c => c.Sale.Sku).Union(sales.Select(s => s.Sku)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                var rows = skus.Select(sku => (object?[])[
                    sku,
                    checkouts.Count(c => c.Sale.Sku == sku),
                    sales.Count(s => s.Sku == sku),
                    NotConnected, NotConnected, NotConnected]).ToList();
                var t = Table(info, ["sku", "checkout_starts", "paid_orders", "page_views", "selected_items", "free_sample_starts"], rows);
                t.Notes.Add("Page views, selected items and free-sample activity need Google Analytics and show N/A until it is connected.");
                return t;
            }

            case "funnel":
            {
                var regCount = regs.Count;
                var startCount = checkouts.Count;
                var paidCount = sales.Count;
                var rows = new List<object?[]>
                {
                    (object?[])["1 Landing sessions", NotConnected, NotConnected, NotConnected, "Google Analytics sessions"],
                    (object?[])["2 Course views", NotConnected, NotConnected, NotConnected, "Google Analytics view_item events"],
                    (object?[])["3 Registrations", regCount, "n/a", "n/a", "Accounts created in the range"],
                    (object?[])["4 Checkout starts", startCount, Pct(startCount, regCount), Pct(startCount, regCount), "Divided by registrations in the same range"],
                    (object?[])["5 Paid orders", paidCount, Pct(paidCount, startCount), Pct(paidCount, regCount), "Previous-stage rate divides by checkout starts; overall rate by registrations"],
                };
                var t = Table(info, ["stage", "count", "rate_from_previous_stage_pct", "rate_from_registration_pct", "denominator"], rows);
                t.Notes.Add("Stages 4 and 5 are counted in the same date range, not followed as one cohort. Landing and course-view stages need Google Analytics.");
                return t;
            }

            case "abandonment":
            {
                var rows = new List<object?[]>();
                foreach (var g in checkouts.GroupBy(c => Provider(c.Sale.Gateway)).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    var total = g.Count();
                    foreach (var outcome in new[] { "paid", "failed", "pending", "abandoned" })
                    {
                        var set = g.Where(c => c.Outcome == outcome).ToList();
                        var minutes = outcome == "paid" ? Median(set.Select(c => (c.Sale.PaidAt - c.Sale.CreatedAt).TotalMinutes).ToList()) : (decimal?)null;
                        rows.Add([g.Key, outcome, set.Count, Pct(set.Count, total), minutes is { } m ? (object)m : "n/a"]);
                    }
                }

                return Table(info, ["provider", "outcome", "checkouts", "share_pct", "median_minutes_to_payment"], rows);
            }

            case "sales":
            {
                var rows = sales
                    .GroupBy(s => (s.Sku, Profession: Or(s.Profession), Provider: Provider(s.Gateway), s.Currency))
                    .OrderBy(g => g.Key.Sku, StringComparer.Ordinal).ThenBy(g => g.Key.Currency, StringComparer.Ordinal)
                    .Select(g => (object?[])[g.Key.Sku, g.Key.Profession, g.Key.Provider, g.Key.Currency, g.Count(), g.Sum(s => s.Amount), Math.Round(g.Sum(s => s.Amount) / g.Count(), 2)])
                    .ToList();
                return Table(info, ["sku", "profession", "provider", "currency", "paid_orders", "gross_amount", "average_order_value"], rows);
            }

            case "refunds":
            {
                var refunds = d.Refunds.Where(r => In(r.At, f.From, f.To)).ToList();
                var currencies = refunds.Select(r => r.Currency).Union(sales.Select(s => s.Currency)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                var rows = new List<object?[]>();
                foreach (var cur in currencies)
                {
                    var gross = sales.Where(s => s.Currency == cur).Sum(s => s.Amount);
                    var refunded = refunds.Where(r => r.Currency == cur).Sum(r => r.Amount);
                    rows.Add([cur, "all providers", refunds.Count(r => r.Currency == cur), refunded, gross, gross - refunded]);
                    foreach (var p in refunds.Where(r => r.Currency == cur).GroupBy(r => Provider(r.Gateway)).OrderBy(g => g.Key, StringComparer.Ordinal))
                        rows.Add([cur, p.Key, p.Count(), p.Sum(r => r.Amount), "n/a", "n/a"]);
                }

                var t = Table(info, ["currency", "provider", "refund_count", "refunded_amount", "gross_revenue", "net_revenue"], rows);
                t.Notes.Add("Refunds made directly in the Whop or Fawaterak dashboards are not recorded automatically. Record them in Admin > Billing so net revenue stays correct.");
                return t;
            }

            case "reconciliation":
            {
                var rows = new List<object?[]>();
                var gateways = d.Hooks.Select(h => h.Gateway).Union(sales.Select(s => s.Gateway)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                foreach (var g in gateways)
                {
                    var hooks = d.Hooks.Where(h => h.Gateway == g).ToList();
                    // One order can have several paid notices (for example payment and membership events), so orders are counted, not notices.
                    var providerPaid = hooks.Where(h => h.Processing == "completed" && h.Normalized == "completed").Select(h => h.Ref ?? string.Empty).Distinct().Count();
                    var internalPaid = sales.Count(s => s.Gateway == g);
                    rows.Add([Provider(g), hooks.Count, hooks.Count(h => h.Verification == "verified"), hooks.Count(h => h.Processing == "failed"),
                        providerPaid, internalPaid, internalPaid - providerPaid, "see totals row", "see totals row"]);
                }

                string Sent(string prefix)
                {
                    if (!(prefix.StartsWith("mktout-m", StringComparison.Ordinal) ? Tunables.MarketingMetaServerEnabled.Value : Tunables.MarketingGa4ServerEnabled.Value) && d.Outbox.Count == 0) return NotConnected;
                    var mine = d.Outbox.Where(o => o.Id.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                    return $"{mine.Count(o => o.Status == MarketingIds.Sent)} sent, {mine.Count(o => o.Status == MarketingIds.Skipped)} skipped (no consent), {mine.Count(o => o.Status == MarketingIds.Pending)} waiting, {mine.Count(o => o.Status == MarketingIds.Dead)} failed";
                }

                rows.Add(["All providers (totals)", d.Hooks.Count, d.Hooks.Count(h => h.Verification == "verified"), d.Hooks.Count(h => h.Processing == "failed"),
                    d.Hooks.Where(h => h.Processing == "completed" && h.Normalized == "completed").Select(h => h.Ref ?? string.Empty).Distinct().Count(), sales.Count, "n/a", Sent("mktout-m-p-"), Sent("mktout-g-p-")]);

                var t = Table(info, ["provider", "provider_notices", "signature_verified", "processing_failed", "provider_paid_orders", "internal_paid_orders", "difference", "meta_purchase_events_sent", "ga4_purchase_events_sent"], rows);
                t.Notes.Add("A difference can be genuine: repeated notices are ignored, manual payments have no provider notice, and an order paid outside the range has its notice in another range.");
                t.Notes.Add("Events are sent from the paid-order ledger only for candidates who accepted marketing (Meta) or analytics (Google) cookies; the others are counted as skipped.");
                return t;
            }

            case "packages":
            {
                var keys = checkouts.Select(c => (c.Sale.Sku, Profession: Or(c.Sale.Profession), c.Sale.Currency))
                    .Union(sales.Select(s => (s.Sku, Profession: Or(s.Profession), s.Currency)))
                    .Distinct().OrderBy(k => k.Sku, StringComparer.Ordinal).ThenBy(k => k.Profession, StringComparer.Ordinal).ToList();
                var rows = keys.Select(k =>
                {
                    var starts = checkouts.Count(c => c.Sale.Sku == k.Sku && Or(c.Sale.Profession) == k.Profession && c.Sale.Currency == k.Currency);
                    var paid = sales.Where(s => s.Sku == k.Sku && Or(s.Profession) == k.Profession && s.Currency == k.Currency).ToList();
                    return (object?[])[k.Sku, k.Profession, k.Currency, starts, paid.Count, Pct(paid.Count, starts), paid.Sum(s => s.Amount)];
                }).ToList();
                return Table(info, ["sku", "profession", "currency", "checkout_starts", "paid_orders", "checkout_to_paid_pct", "gross_amount"], rows);
            }

            case "trends":
            {
                var rows = new List<object?[]>();
                var days = Enumerable.Range(0, span).Select(i => f.From.AddDays(i)).Select(day => BucketStart(day, f.Granularity)).Distinct().ToList();
                foreach (var b in days)
                {
                    var start = b < f.From ? f.From : b;
                    var end = f.Granularity switch { "week" => b.AddDays(6), "month" => b.AddMonths(1).AddDays(-1), _ => b };
                    if (end > f.To) end = f.To;
                    AddTotals("bucket", b.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Compute(d, start, end), null);
                }

                var cur = Compute(d, f.From, f.To);
                var prev = Compute(d, prevFrom, prevTo);
                AddTotals("current_range", f.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " to " + f.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), cur, null);
                AddTotals("previous_range", prevFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " to " + prevTo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), prev, null);
                AddTotals("change_pct", "current vs previous", cur, prev);
                var t = Table(info, ["scope", "period", "metric", "currency", "value"], rows);
                t.Notes.Add("The first and last period may be partial: only days inside the selected range are counted. The previous range has the same number of days directly before it.");
                return t;

                void AddTotals(string scope, string period, Totals totals, Totals? baseline)
                {
                    rows.Add([scope, period, "registrations", "n/a", Val(totals.Regs, baseline?.Regs)]);
                    rows.Add([scope, period, "checkout_starts", "n/a", Val(totals.Checkouts, baseline?.Checkouts)]);
                    rows.Add([scope, period, "paid_orders", "n/a", Val(totals.Paid, baseline?.Paid)]);
                    foreach (var cur2 in totals.Gross.Keys.Union(totals.Refunded.Keys).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        var g = totals.Gross.GetValueOrDefault(cur2); var r = totals.Refunded.GetValueOrDefault(cur2);
                        var bg = baseline?.Gross.GetValueOrDefault(cur2); var br = baseline?.Refunded.GetValueOrDefault(cur2);
                        rows.Add([scope, period, "gross_revenue", cur2, Val(g, bg)]);
                        rows.Add([scope, period, "refunds", cur2, Val(r, br)]);
                        rows.Add([scope, period, "net_revenue", cur2, Val(g - r, baseline is null ? null : bg - br)]);
                    }

                    rows.Add([scope, period, "checkout_to_paid_pct", "n/a", baseline is null ? Pct(totals.Paid, totals.Checkouts) : ChangePct(Pct(totals.Paid, totals.Checkouts), Pct(baseline.Paid, baseline.Checkouts))]);
                }

                static object Val(decimal current, decimal? baseline) => baseline is null ? current : ChangePct(current, baseline.Value);
            }

            case "channels":
            {
                var chans = regs.Select(r => ChannelOf(r.Source, r.Medium, r.Referrer)).Union(sales.Select(s => s.Channel)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                var rows = new List<object?[]>();
                foreach (var ch in chans)
                {
                    var status = ch == "Unknown (no attribution)" ? "unattributed" : "attributed";
                    var regCount = regs.Count(r => ChannelOf(r.Source, r.Medium, r.Referrer) == ch);
                    var chSales = sales.Where(s => s.Channel == ch).ToList();
                    var currencies = chSales.Select(s => s.Currency).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                    if (currencies.Count == 0) rows.Add([ch, status, regCount, 0, "n/a", 0m]);
                    foreach (var cur in currencies)
                        rows.Add([ch, status, regCount, chSales.Count(s => s.Currency == cur), cur, chSales.Where(s => s.Currency == cur).Sum(s => s.Amount)]);
                }

                var t = Table(info, ["channel", "attribution_status", "registrations", "paid_orders", "currency", "gross_amount"], rows);
                t.Notes.Add("Registrations repeat on each currency row of a channel; do not add them across rows. Meta's own attribution will differ: it uses click and view windows and modelled data.");
                return t;
            }

            case "health":
            {
                var noTags = regs.Count(r => string.IsNullOrWhiteSpace(r.Source) && string.IsNullOrWhiteSpace(r.Medium) && string.IsNullOrWhiteSpace(r.Campaign));
                var partial = regs.Count(r => !string.IsNullOrWhiteSpace(r.Source) && (string.IsNullOrWhiteSpace(r.Medium) || string.IsNullOrWhiteSpace(r.Campaign)));
                var unattributedSales = sales.Count(s => s.Channel == "Unknown (no attribution)");
                var sharedQuote = d.Sales.GroupBy(s => s.OrderKey).Count(g => g.Count() > 1);
                var pendingOld = d.CheckoutOutcomes.Count(c => c.Outcome == "abandoned");
                var failedHooks = d.Hooks.Count(h => h.Processing == "failed");
                var unverified = d.Hooks.Count(h => h.Verification != "verified");
                var sending = d.Outbox.Count > 0 || Tunables.MarketingMetaServerEnabled.Value || Tunables.MarketingGa4ServerEnabled.Value || Tunables.MarketingTikTokServerEnabled.Value;
                var purchases = d.Outbox.Where(o => o.Id.Contains("-p-", StringComparison.Ordinal)).ToList();
                var deadPurchases = purchases.Count(o => o.Status == MarketingIds.Dead);
                var waiting = d.Outbox.Count(o => o.Status == MarketingIds.Pending);
                var rows = new List<object?[]>
                {
                    (object?[])["Registrations with no campaign tags", noTags, Health(noTags, regs.Count > 0 && noTags * 100 / regs.Count > 50), "Sign-ups with no UTM and no tagged landing. They sit in the (unknown) bucket."],
                    (object?[])["Registrations with a source but no medium or campaign", partial, Health(partial, partial > 0), "Ad links should carry utm_source, utm_medium and utm_campaign."],
                    (object?[])["Paid orders with no attribution", unattributedSales, Health(unattributedSales, false), "Counted as sales, shown as unattributed. Expected for organic buyers."],
                    (object?[])["Paid rows sharing one order", sharedQuote, Health(sharedQuote, sharedQuote > 0), "Must be 0. More than 0 would mean one order could be counted twice."],
                    (object?[])["Abandoned checkouts", pendingOld, "info", "Unpaid and not failed after the abandoned-after setting."],
                    (object?[])["Failed provider notices", failedHooks, Health(failedHooks, failedHooks > 0), "Provider notices that could not be processed. Check Admin > Billing."],
                    (object?[])["Provider notices not signature-verified", unverified, Health(unverified, false), "Notices accepted through the provider lookup instead of a signature."],
                    (object?[])["Test-account sign-ups left out", d.TestRegs, "info", "Accounts on the internal tester list (Admin > Settings > Marketing)."],
                    (object?[])["Test-account payments left out", d.TestTx, "info", "Payments by internal testers."],
                    (object?[])["Sandbox payments left out", d.SandboxTx, "info", "Provider sandbox references."],
                    (object?[])["Free or zero-amount orders left out of revenue", d.FreeTx, "info", "Grants, free access, credits and 100% coupons: never a sale."],
                    (object?[])["Purchase events sent to Meta / Google / TikTok",
                        sending ? $"{purchases.Count(o => o.Status == MarketingIds.Sent)} sent, {purchases.Count(o => o.Status == MarketingIds.Skipped)} skipped, {deadPurchases} failed" : NotConnected,
                        sending ? Health(deadPurchases, true) : "info",
                        "Server events in this range, one per destination. Skipped means no consent or no browser id. Sending is not the same as the platform receiving it once."],
                    (object?[])["Delayed event delivery", sending ? (object)waiting : NotConnected, sending ? Health(waiting, false) : "info", "Purchase and refund events still waiting to be sent or retried."],
                    (object?[])["Data freshness: sale ledger", "live at generation time", "info", "Sign-ups, orders and refunds are read from the application database when the report is built."],
                    (object?[])["Paid time", "last update time of the payment", "info", "The payment record has no separate paid-at column yet; the last update of a completed payment is used."],
                };
                return Table(info, ["check", "value", "status", "explanation"], rows);

                static string Health(int value, bool warn) => value == 0 ? "ok" : warn ? "warn" : "info";
            }

            case "spend":
            {
                var rows = new List<object?[]>
                {
                    (object?[])["Ad spend", NotConnected, "No live spend: the Meta ad account is not connected and no reviewed spend has been imported."],
                    (object?[])["Cost per registration", NotConnected, "Ad spend divided by registrations. Needs spend data."],
                    (object?[])["Cost per paid order (CPA)", NotConnected, "Ad spend divided by attributed paid orders. Needs spend data."],
                    (object?[])["Return on ad spend (ROAS)", NotConnected, "Attributed revenue divided by ad spend. Needs spend data."],
                };
                return Table(info, ["metric", "value", "explanation"], rows, "Not connected / no live spend. Figures are N/A, never zero.");
            }

            case "orders_ledger":
            {
                var rows = sales.OrderBy(s => s.PaidAt)
                    .Select(s => (object?[])[s.OrderKey, s.Id.ToString("N"), Provider(s.Gateway), s.Reference, s.Status, s.Sku, s.Currency, s.Amount, Cairo(s.CreatedAt), Cairo(s.PaidAt),
                        Or(s.Source), Or(s.Medium), Or(s.Campaign), s.Channel, s.Learner])
                    .ToList();
                return Table(info, ["order_id", "payment_id", "provider", "provider_reference", "status", "sku", "currency", "paid_amount", "created_at", "paid_at", "utm_source", "utm_medium", "utm_campaign", "channel", "candidate_id"], rows);
            }

            default:
                return Table(info, ["note"], [], "Unknown report.");
        }
    }

    private static object ChangePct(object? value, object? previous)
    {
        if (!TryDecimal(value, out var cur) || !TryDecimal(previous, out var prev)) return "n/a";
        if (prev == 0) return cur == 0 ? (object)0m : "N/A (no previous)";
        return Math.Round(100m * (cur - prev) / Math.Abs(prev), 1);
    }

    private static bool TryDecimal(object? value, out decimal number)
    {
        switch (value)
        {
            case int i: number = i; return true;
            case long l: number = l; return true;
            case decimal m: number = m; return true;
            default: number = 0; return false;
        }
    }
}
