using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Marketing;

public sealed record MarketingSendSummary(int Considered, int Sent, int Skipped, int Retrying, int Dead, string Note);

public sealed record MarketingTestResult(string Destination, bool Ok, string Message);

/// <summary>One order and destination that can no longer be sent. The reason starts with the destination (ga4_ or meta_). No names, e-mail addresses or receipts.</summary>
public sealed record MarketingUnrecoverable(string OrderKey, string Reason, DateTimeOffset PaidAtUtc);

/// <summary>
/// The purchase recovery report (preview and apply). Counts are per order, and per destination where the name says so (one order can count once for
/// Google Analytics and once for Meta). SkippedNoRecordedConsent covers every consent reason (never recorded, refused at checkout, withdrawn afterwards);
/// SkippedOtherReason the rest (a dead outbox row, a destination switched off, a Meta order past its window, no Google client id). ReasonCounts splits
/// both by reason code. Unrecoverable lists every order and destination that can no longer be sent, UnrecoverableCount is its length.
/// </summary>
public sealed record MarketingReconcileResult(
    string Mode, string? ApplyBlockedReason, bool Truncated, DateTimeOffset FromUtc, DateTimeOffset ToUtc,
    int OrdersConsidered, int WithCampaignAttribution, int WithoutCampaignAttribution,
    int Ga4SendableNow, int Ga4SkippedBeyondBackdateLimit, int Ga4AlreadySent,
    int MetaSendableNow, int MetaAlreadySent,
    int SkippedNoRecordedConsent, int SkippedOtherReason, int UnrecoverableCount,
    int Ga4Requeued, int MetaRequeued,
    IReadOnlyDictionary<string, int> ReasonCounts, IReadOnlyList<MarketingUnrecoverable> Unrecoverable);

/// <summary>
/// What the browser last told us about this learner: consent and the ad-click identifiers. Stored on one analytics row per learner.
/// Analytics and Marketing: true = granted, false = refused, null = the visitor never decided (rows written before 18 Dec 2026 hold only true or false).
/// </summary>
public sealed class MarketingContext
{
    public bool? Analytics { get; set; }
    public bool? Marketing { get; set; }
    public string? Fbp { get; set; }
    public string? Fbc { get; set; }
    public string? GaClientId { get; set; }
    public string? GaSessionId { get; set; }
    public string? UserAgent { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When the browser recorded the consent decision (the cookie's own time). Null when the browser did not say: UpdatedAt stands in.</summary>
    public DateTimeOffset? DecidedAt { get; set; }
}

/// <summary>One server send, tracked on an analytics row: the status is the row's event name, the rest is the payload.</summary>
public sealed class MarketingOutboxPayload
{
    public string Dest { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string OrderKey { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? Reason { get; set; }
}

public static class MarketingIds
{
    public const string ContextEvent = "mkt_context";
    public const string Pending = "mkt_out_pending";
    public const string Sent = "mkt_out_sent";
    public const string Skipped = "mkt_out_skipped";
    public const string Dead = "mkt_out_dead";
    public const string OutboxPrefix = "mktout-";

    public static string Hash(string value, int length)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..length];

    public static string ContextId(string learnerId) => "mktctx-" + Hash(learnerId, 24);

    /// <summary>dest is m (Meta), g (Google Analytics) or t (TikTok); kind is p (purchase) or r (refund).</summary>
    public static string OutboxId(string dest, string kind, string key) => $"{OutboxPrefix}{dest}-{kind}-{Hash(key, 24)}";

    /// <summary>The one logical event id of a paid order: the browser Pixel and the server use this exact value so Meta counts it once.</summary>
    public static string PurchaseEventId(string orderKey) => "purchase_" + orderKey;

    /// <summary>An ad click id (fbclid, ttclid) safe to send: trimmed, at most 500 characters, printable ASCII without spaces; otherwise null.</summary>
    public static string? ClickId(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 500) return null;
        return text.All(ch => ch is > ' ' and <= '~') ? text : null;
    }
}

/// <summary>
/// Sends each verified paid order to Meta (Conversions API), Google Analytics (Measurement Protocol) and TikTok (Events API), and each refund to Google Analytics.
/// The paid-order ledger drives it: it reads completed payments, never a browser or webhook signal, so free access, grants, extensions and
/// "Mark as Fulfilled" cannot send a purchase. Every send is keyed by the order, so a webhook retry, a page refresh or a second server
/// cannot send the same order twice. A candidate with no stored marketing or analytics consent is never sent.
/// </summary>
public sealed class MarketingEventSender(IServiceScopeFactory scopes, TimeProvider clock, ILogger<MarketingEventSender> log) : BackgroundService
{
    // A plain client (not the factory) so the factory's request logging cannot write the GA4 api_secret query value to the logs.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(90), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Marketing event sender pass failed");
            }

            try { await Task.Delay(TimeSpan.FromMinutes(Tunables.MarketingSenderIntervalMinutes.Value), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private sealed record Order(
        Guid TxId, string Learner, string OrderKey, string Sku, decimal Amount, string Currency, DateTimeOffset PaidAt,
        bool FromAdsPage = false, string? Fbclid = null, string? Ttclid = null, DateTimeOffset? QuoteCreatedAt = null,
        string? GaClientId = null, string? GaSessionId = null, bool? AnalyticsConsent = null, string? GatewayTxId = null,
        string? Fbp = null, string? Fbc = null, string? Ttp = null, bool? MarketingConsent = null,
        DateTimeOffset? ConsentAt = null, bool HasCampaign = false, string? ConsentSrc = null);

    private const int PageSize = 500;
    private const int MaxPages = 20;

    private static readonly string[] CampaignProofKeys = ["utm_campaign", "utm_source", "gclid", "gbraid", "wbraid", "fbclid", "ttclid", "msclkid"];

    /// <summary>The IDs and secrets of every destination for one pass (a missing one means that destination is not ready).</summary>
    private sealed record Creds(string MetaPixel, string? MetaToken, string Ga4Id, string? Ga4Secret, string TikTokPixel, string? TikTokToken);

    private sealed record QuoteInfo(string? PlanCode, string? Source, string? AttributionJson, DateTimeOffset CreatedAt);

    private static string? AttributionValue(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return map is not null && map.TryGetValue(key, out var value) ? MarketingIds.ClickId(value) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A consent flag stamped on the order at checkout ("1" granted, "0" refused); null when the order carries none.</summary>
    private static bool? ConsentValue(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (map is null || !map.TryGetValue(key, out var value)) return null;
            return value?.Trim() switch { "1" => true, "0" => false, _ => null };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The consent time the browser stamped on the order ("consent_ts", UTC ISO-8601); null when absent or unreadable.</summary>
    private static DateTimeOffset? InstantValue(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return map is not null && map.TryGetValue(key, out var value)
                && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                ? at : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>True when the order carries a campaign or an ad click id (the same proof the orders ledger counts as attributed).</summary>
    private static bool HasCampaignValue(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return map is not null && CampaignProofKeys.Any(k => map.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The learner's stored browser context; null when there is none or it cannot be read.</summary>
    internal static MarketingContext? ReadContext(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<MarketingContext>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static MarketingOutboxPayload ReadPayload(string? json)
    {
        try
        {
            return (string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<MarketingOutboxPayload>(json)) ?? new MarketingOutboxPayload();
        }
        catch (JsonException)
        {
            return new MarketingOutboxPayload();
        }
    }

    /// <summary>Skips that are worth judging again (the browser may not have reported its consent or client id yet, or the old rule ignored the order's own stamp).</summary>
    private static bool IsContextSkip(string? reason)
        => reason is not null && (reason.StartsWith("No analytics consent", StringComparison.Ordinal)
            || reason.StartsWith("No Google Analytics client ID", StringComparison.Ordinal) || reason.StartsWith("No marketing consent", StringComparison.Ordinal));

    /// <summary>A stable code for a consent or client-id skip reason, used by the recovery report.</summary>
    private static string ReasonCode(string skip)
        => skip.StartsWith("No Google Analytics client ID", StringComparison.Ordinal) ? "no_client_id"
            : skip.Contains("refused at checkout", StringComparison.Ordinal) ? "consent_refused_at_checkout"
            : skip.Contains("withdrawn after checkout", StringComparison.Ordinal) ? "consent_withdrawn_after_checkout"
            : "no_recorded_consent";

    /// <summary>How old a purchase may be and still be sent with its true payment time: Google 72 h at most, Meta 7 days at most. Null = no limit (TikTok, refunds).</summary>
    private static TimeSpan? WindowFor(string dest, string kind)
    {
        if (kind != "p") return null;
        if (dest == "g") return TimeSpan.FromHours(Tunables.MarketingGa4BackdateLimitHours.Value);
        if (dest == "m") return TimeSpan.FromHours(Tunables.MarketingMetaBackdateLimitHours.Value);
        return null;
    }

    /// <summary>The skip reason when the purchase is too old to send with its payment time (an undated send would count the sale on the wrong day); otherwise null.</summary>
    private static string? WindowSkip(string dest, string kind, Order order, DateTimeOffset now)
        => WindowFor(dest, kind) is { } limit && now - order.PaidAt >= limit
            ? $"Outside the {(dest == "g" ? "Google Analytics" : "Meta")} sending window of {limit.TotalHours:0} hours: the purchase is too old to be sent with its payment time."
            : null;

    /// <summary>
    /// Whether a send may go ahead on one consent flag (analytics for Google, marketing for Meta): null = yes, otherwise the reason it is skipped.
    /// The consent stamped on the ORDER at checkout decides (granted, or refused with its time). The learner's stored snapshot can only take a grant
    /// back (an explicit refusal the browser recorded after the order's consent) and an undecided snapshot never overrides it. With no usable stamp
    /// (never asked, native, an older order, a legacy "0" that cannot tell refusal from never asked) the snapshot's own grant stands in for a live
    /// send; <paramref name="strict"/> (recovery of past orders) accepts the order stamp alone, so consent is never inferred after the fact.
    /// </summary>
    private static string? ConsentSkip(string noun, bool? stamp, bool? stored, DateTimeOffset? storedAt, Order order, bool strict)
    {
        if (stamp == true)
        {
            // The consent time the browser stamped, or the order's own time when it stamped none, never later than the payment.
            var since = order.ConsentAt ?? order.QuoteCreatedAt ?? order.PaidAt;
            if (since > order.PaidAt) since = order.PaidAt;
            return stored == false && storedAt > since ? $"Consent for {noun} was withdrawn after checkout." : null;
        }

        // A refusal the browser stamped counts whether or not it carried a time: browser stamps always name their source, so only a legacy or
        // native '0' with neither stays "unrecorded" and falls back to the snapshot's grant below.
        if (stamp == false && (order.ConsentAt is not null || order.ConsentSrc is not null)) return $"Consent for {noun} was refused at checkout.";
        return !strict && stored == true ? null : $"No {noun} consent is recorded for this candidate.";
    }

    /// <summary>
    /// The Google Analytics context of a purchase, or the reason it is skipped. The browser session the order was placed in is the one the sale
    /// belongs to (a later page view, another browser or the return from the gateway must not move it); the learner's stored client id stands in
    /// only when the order carries none.
    /// </summary>
    private static (MarketingContext? Ctx, string? Skip) DecideGa(MarketingContext? stored, Order order, bool strict)
    {
        var skip = ConsentSkip("analytics", order.AnalyticsConsent, stored?.Analytics, stored?.DecidedAt ?? stored?.UpdatedAt, order, strict);
        if (skip is not null) return (null, skip);

        var ctx = new MarketingContext { Analytics = true, GaClientId = order.GaClientId, GaSessionId = order.GaSessionId };
        if (string.IsNullOrWhiteSpace(ctx.GaClientId) && stored?.Analytics == true)
        {
            ctx.GaClientId = stored.GaClientId;
            ctx.GaSessionId = stored.GaSessionId;
        }

        if (string.IsNullOrWhiteSpace(ctx.GaClientId)) return (null, "No Google Analytics client ID is recorded for this candidate.");
        return (ctx, null);
    }

    /// <summary>The Meta context of a purchase, or the reason it is skipped. The order's own browser ids first, the learner's stored ones to fill gaps.</summary>
    private static (MarketingContext? Ctx, string? Skip) DecideMeta(MarketingContext? stored, Order order, bool strict)
    {
        var skip = ConsentSkip("marketing", order.MarketingConsent, stored?.Marketing, stored?.DecidedAt ?? stored?.UpdatedAt, order, strict);
        if (skip is not null) return (null, skip);

        var ctx = new MarketingContext { Marketing = true, Fbp = order.Fbp, Fbc = order.Fbc };
        if (stored?.Marketing == true)
        {
            if (string.IsNullOrWhiteSpace(ctx.Fbp)) ctx.Fbp = stored.Fbp;
            if (string.IsNullOrWhiteSpace(ctx.Fbc)) ctx.Fbc = stored.Fbc;
            ctx.UserAgent = stored.UserAgent;
            ctx.Ip = stored.Ip;
        }

        return (ctx, null);
    }

    private static (MarketingContext? Ctx, string? Skip) Decide(string dest, MarketingContext? stored, Order order, bool strict)
    {
        if (dest == "g") return DecideGa(stored, order, strict);
        if (dest == "m") return DecideMeta(stored, order, strict);
        // TikTok is untouched by the 18 Dec 2026 consent repair: its own rule stays as it was.
        var ctx = EffectiveMarketingContext(stored, order);
        if (ctx is not { Marketing: true }) return (null, "No marketing consent is recorded for this candidate.");
        return (ctx, null);
    }

    private static async Task<(MarketingContext? Ctx, string? Skip)> DecideAsync(LearnerDbContext db, string dest, Order order, bool strict, CancellationToken ct)
    {
        var contextId = MarketingIds.ContextId(order.Learner);
        var json = await db.AnalyticsEvents.AsNoTracking().Where(e => e.Id == contextId).Select(e => e.PayloadJson).FirstOrDefaultAsync(ct);
        return Decide(dest, ReadContext(json), order, strict);
    }

    /// <summary>
    /// The TikTok context of a purchase (owner decision 16 Dec 2026). The learner's own latest context always wins, so a withdrawn
    /// marketing consent is honoured. When there is none (an ads-checkout customer who never posted one), the marketing consent the browser
    /// stamped on the order at checkout stands in for it, together with the Meta browser ids it kept. A missing or refused flag still sends nothing.
    /// </summary>
    private static MarketingContext? EffectiveMarketingContext(MarketingContext? stored, Order order)
    {
        var ctx = stored ?? (order.MarketingConsent == true ? new MarketingContext { Marketing = true } : null);
        if (ctx is not { Marketing: true }) return ctx;
        if (string.IsNullOrWhiteSpace(ctx.Fbp)) ctx.Fbp = order.Fbp;
        if (string.IsNullOrWhiteSpace(ctx.Fbc)) ctx.Fbc = order.Fbc;
        return ctx;
    }

    /// <summary>Learner ids of the internal tester accounts (ids, or sign-in emails resolved to ids).</summary>
    internal static async Task<HashSet<string>> TestLearnerIdsAsync(LearnerDbContext db, CancellationToken ct)
    {
        var raw = Tunables.MarketingTestAccounts.Value;
        var ids = raw.Where(x => !x.Contains('@')).ToHashSet(StringComparer.Ordinal);
        var emails = raw.Where(x => x.Contains('@')).Select(x => x.Trim().ToUpperInvariant()).ToList();
        if (emails.Count > 0)
        {
            var viaEmail = await db.LearnerRegistrationProfiles.AsNoTracking()
                .Where(p => emails.Contains(p.ApplicationUserAccount.NormalizedEmail))
                .Select(p => p.LearnerUserId)
                .ToListAsync(ct);
            foreach (var id in viaEmail) ids.Add(id);
        }

        return ids;
    }

    /// <summary>
    /// One page of paid orders, oldest payment first, as sender orders (test learners and sandbox payments left out). Fetched is the raw page size:
    /// a full page means there may be more. Shared by the sender pass and the recovery report, so both judge the same orders the same way.
    /// </summary>
    private static async Task<(List<Order> Orders, int Fetched)> LoadOrdersAsync(
        LearnerDbContext db, DateTimeOffset since, int skip, int take, HashSet<string> testIds, CancellationToken ct, bool newestFirst = false)
    {
        var paid = db.PaymentTransactions.AsNoTracking()
            .Where(t => t.TransactionType != "refund" && t.Amount > 0
                && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")
                && t.UpdatedAt >= since);
        var txs = await (newestFirst ? paid.OrderByDescending(t => t.UpdatedAt).ThenBy(t => t.Id) : paid.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id))
            .Skip(skip)
            .Take(take)
            .Select(t => new { t.Id, t.LearnerUserId, t.GatewayTransactionId, t.QuoteId, t.ProductId, t.Amount, t.Currency, t.UpdatedAt })
            .ToListAsync(ct);

        var quoteIds = txs.Where(t => t.QuoteId != null).Select(t => t.QuoteId!).Distinct().ToList();
        // Ads funnel (1 Dec 2026): the order's source (an ads-page order reports the ads thank-you page as its URL) and the ad click
        // ids stored on it (fbclid becomes Meta's fbc when the browser gave none; ttclid goes to TikTok).
        var quotes = quoteIds.Count == 0
            ? new Dictionary<string, QuoteInfo>(StringComparer.Ordinal)
            : await db.BillingQuotes.AsNoTracking().Where(q => quoteIds.Contains(q.Id))
                .Select(q => new { q.Id, q.PlanCode, q.Source, q.AttributionJson, q.CreatedAt })
                .ToDictionaryAsync(q => q.Id, q => new QuoteInfo(q.PlanCode, q.Source, q.AttributionJson, q.CreatedAt), StringComparer.Ordinal, ct);

        // The row's UpdatedAt moves when an admin or a later job touches it; the gateway's first verified "completed" event does not.
        var gatewayIds = txs.Select(t => t.GatewayTransactionId).ToList();
        var confirmedAt = (await db.PaymentWebhookEvents.AsNoTracking()
                .Where(e => e.NormalizedStatus == "completed" && e.VerificationStatus == "verified"
                    && e.GatewayTransactionId != null && gatewayIds.Contains(e.GatewayTransactionId))
                .GroupBy(e => e.GatewayTransactionId!)
                .Select(g => new { g.Key, At = g.Min(e => e.ReceivedAt) })
                .ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.At, StringComparer.Ordinal);

        var orders = new List<Order>();
        foreach (var t in txs)
        {
            var paidAt = confirmedAt.TryGetValue(t.GatewayTransactionId, out var first) && first < t.UpdatedAt ? first : t.UpdatedAt;
            if (testIds.Contains(t.LearnerUserId) || t.GatewayTransactionId.Contains("_sandbox_", StringComparison.OrdinalIgnoreCase)) continue;
            quotes.TryGetValue(t.QuoteId ?? string.Empty, out var quote);
            var planCode = quote?.PlanCode;
            var sku = !string.IsNullOrWhiteSpace(planCode) ? planCode! : !string.IsNullOrWhiteSpace(t.ProductId) ? t.ProductId! : "unknown";
            orders.Add(new Order(t.Id, t.LearnerUserId, t.QuoteId ?? t.Id.ToString("N"), sku, t.Amount, t.Currency, paidAt,
                FromAdsPage: quote?.Source == "ads_page",
                Fbclid: AttributionValue(quote?.AttributionJson, "fbclid"),
                Ttclid: AttributionValue(quote?.AttributionJson, "ttclid"),
                QuoteCreatedAt: quote?.CreatedAt,
                GaClientId: AttributionValue(quote?.AttributionJson, "ga_client_id"),
                GaSessionId: AttributionValue(quote?.AttributionJson, "ga_session_id"),
                AnalyticsConsent: ConsentValue(quote?.AttributionJson, "consent_analytics"),
                GatewayTxId: t.GatewayTransactionId,
                Fbp: AttributionValue(quote?.AttributionJson, "fbp"),
                Fbc: AttributionValue(quote?.AttributionJson, "fbc"),
                Ttp: AttributionValue(quote?.AttributionJson, "ttp"),
                MarketingConsent: ConsentValue(quote?.AttributionJson, "consent_marketing"),
                ConsentAt: InstantValue(quote?.AttributionJson, "consent_ts"),
                HasCampaign: HasCampaignValue(quote?.AttributionJson),
                ConsentSrc: AttributionValue(quote?.AttributionJson, "consent_src")));
        }

        return (orders, txs.Count);
    }

    /// <summary>A new outbox row in the Pending state, keyed by the stable outbox id (the event id is always purchase_ plus the order key).</summary>
    private static AnalyticsEventRecord NewOutboxRow(string id, string dest, string kind, Order order)
        => new()
        {
            Id = id,
            UserId = order.Learner,
            EventName = MarketingIds.Pending,
            PayloadJson = JsonSerializer.Serialize(new MarketingOutboxPayload { Dest = dest, Kind = kind, EventId = MarketingIds.PurchaseEventId(order.OrderKey), OrderKey = order.OrderKey }),
            OccurredAt = order.PaidAt,
        };

    /// <summary>One pass: queue and send what is due. Also run on demand from the admin page.</summary>
    public async Task<MarketingSendSummary> RunOnceAsync(CancellationToken ct)
    {
        var metaOn = Tunables.MarketingMetaServerEnabled.Value;
        var gaOn = Tunables.MarketingGa4ServerEnabled.Value;
        var tiktokOn = Tunables.MarketingTikTokServerEnabled.Value;
        if (!metaOn && !gaOn && !tiktokOn) return new MarketingSendSummary(0, 0, 0, 0, 0, "Server events are switched off.");

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var secrets = scope.ServiceProvider.GetRequiredService<MarketingSecretStore>();

        var pixelId = Tunables.MarketingMetaPixelId.Value.Trim();
        var capiToken = await secrets.GetAsync(MarketingSecretStore.MetaCapiToken, ct);
        var ga4Id = Tunables.MarketingGa4MeasurementId.Value.Trim();
        var ga4Secret = await secrets.GetAsync(MarketingSecretStore.Ga4ApiSecret, ct);
        var metaReady = metaOn && pixelId.Length > 0 && !string.IsNullOrEmpty(capiToken);
        var gaReady = gaOn && ga4Id.Length > 0 && !string.IsNullOrEmpty(ga4Secret);
        var tiktokPixel = Tunables.MarketingTikTokPixelId.Value.Trim();
        var tiktokToken = await secrets.GetAsync(MarketingSecretStore.TikTokEventsToken, ct);
        var tiktokReady = tiktokOn && tiktokPixel.Length > 0 && !string.IsNullOrEmpty(tiktokToken);
        var creds = new Creds(pixelId, capiToken, ga4Id, ga4Secret, tiktokPixel, tiktokToken);
        if (!metaReady && !gaReady && !tiktokReady) return new MarketingSendSummary(0, 0, 0, 0, 0, "Switched on, but the ID or secret for the enabled destination is missing.");

        var now = clock.GetUtcNow();
        var since = now - TimeSpan.FromDays(Tunables.MarketingSenderLookbackDays.Value);
        var testIds = await TestLearnerIdsAsync(db, ct);

        // Every page is processed (500 orders a page, oldest payment first), so a busy week can no longer leave the newer orders behind the oldest 500.
        var orders = new List<Order>();
        var tally = new int[5];
        for (var page = 0; page < MaxPages; page++)
        {
            var (batch, fetched) = await LoadOrdersAsync(db, since, page * PageSize, PageSize, testIds, ct);
            orders.AddRange(batch);
            foreach (var order in batch)
            {
                ct.ThrowIfCancellationRequested();
                if (metaReady) await ProcessAsync(db, "m", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
                if (gaReady) await ProcessAsync(db, "g", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
                if (tiktokReady) await ProcessAsync(db, "t", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
            }

            if (fetched < PageSize) break;
        }

        if (gaReady)
        {
            var refunds = await db.OrderRefunds.AsNoTracking()
                .Where(r => r.Status == "succeeded" && r.CreatedAt >= since)
                .Select(r => new { r.Id, r.PaymentTransactionId, r.Amount, r.Currency })
                .Take(200)
                .ToListAsync(ct);
            foreach (var refund in refunds)
            {
                // The refund service stores the gateway's own transaction id, the Whop sweep the row id: match either (closeout 11 Dec 2026).
                var order = orders.FirstOrDefault(o => o.TxId.ToString() == refund.PaymentTransactionId
                    || (!string.IsNullOrEmpty(o.GatewayTxId) && o.GatewayTxId == refund.PaymentTransactionId));
                if (order is null) continue;
                var purchaseRow = await db.AnalyticsEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == MarketingIds.OutboxId("g", "p", order.OrderKey), ct);
                var purchaseSent = purchaseRow?.EventName == MarketingIds.Sent;
                await ProcessAsync(db, "g", "r", refund.Id.ToString(), order, refund.Amount, refund.Currency, creds, tally, ct, skipReason: purchaseSent ? null : "The purchase was not sent to Google Analytics, so there is nothing to refund there.");
            }
        }

        return new MarketingSendSummary(tally[0], tally[1], tally[2], tally[3], tally[4], "Pass complete.");
    }

    /// <summary>
    /// Purchase recovery (18 Dec 2026): the sender's own rules, read-only unless <paramref name="apply"/>. For each paid order in the range it reports,
    /// per destination (Google Analytics, Meta), whether the purchase was sent, can be sent now, or can never be sent (window closed, no consent on the
    /// order itself, refused, withdrawn, no client id). Consent is judged strictly: only the stamp the browser put on the order before payment counts,
    /// never the learner's later snapshot. Apply puts only a missing or consent-skipped purchase back on the outbox as Pending under its stable id (a
    /// Sent row is never touched, so nothing can be sent twice) and the normal sender pass then sends it with its payment time. The report holds counts,
    /// order keys and payment times only.
    /// </summary>
    public async Task<MarketingReconcileResult> ReconcileAsync(DateTimeOffset from, DateTimeOffset to, int maxOrders, bool apply, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var secrets = scope.ServiceProvider.GetRequiredService<MarketingSecretStore>();
        var now = clock.GetUtcNow();
        var testIds = await TestLearnerIdsAsync(db, ct);

        var inRange = new List<Order>();
        var truncated = false;
        for (var page = 0; ; page++)
        {
            // Newest first, so a large range keeps the orders still inside a provider window; stop once there are more than the cap.
            var (batch, fetched) = await LoadOrdersAsync(db, from, page * PageSize, PageSize, testIds, ct, newestFirst: true);
            inRange.AddRange(batch.Where(o => o.PaidAt >= from && o.PaidAt <= to));
            if (fetched < PageSize) break;
            if (inRange.Count > maxOrders)
            {
                truncated = true;
                break;
            }
            if (page + 1 >= MaxPages)
            {
                truncated = true;
                break;
            }
        }

        // Newest first: those are the ones still inside a provider window.
        var orders = inRange.OrderByDescending(o => o.PaidAt).Take(maxOrders).ToList();
        truncated |= inRange.Count > orders.Count;

        var gaReady = Tunables.MarketingGa4ServerEnabled.Value && Tunables.MarketingGa4MeasurementId.Value.Trim().Length > 0
            && !string.IsNullOrEmpty(await secrets.GetAsync(MarketingSecretStore.Ga4ApiSecret, ct));
        var metaReady = Tunables.MarketingMetaServerEnabled.Value && Tunables.MarketingMetaPixelId.Value.Trim().Length > 0
            && !string.IsNullOrEmpty(await secrets.GetAsync(MarketingSecretStore.MetaCapiToken, ct));

        var outboxIds = orders.SelectMany(o => new[] { MarketingIds.OutboxId("g", "p", o.OrderKey), MarketingIds.OutboxId("m", "p", o.OrderKey) }).ToList();
        var contextIds = orders.Select(o => MarketingIds.ContextId(o.Learner)).Distinct().ToList();
        var outbox = new Dictionary<string, (string Status, string Json)>(StringComparer.Ordinal);
        foreach (var r in await db.AnalyticsEvents.AsNoTracking().Where(e => outboxIds.Contains(e.Id)).Select(e => new { e.Id, e.EventName, e.PayloadJson }).ToListAsync(ct))
            outbox[r.Id] = (r.EventName, r.PayloadJson);
        var contexts = new Dictionary<string, MarketingContext?>(StringComparer.Ordinal);
        foreach (var r in await db.AnalyticsEvents.AsNoTracking().Where(e => contextIds.Contains(e.Id)).Select(e => new { e.Id, e.PayloadJson }).ToListAsync(ct))
            contexts[r.Id] = ReadContext(r.PayloadJson);

        int withCampaign = 0, ga4Send = 0, ga4Beyond = 0, ga4Sent = 0, metaSend = 0, metaSent = 0, noConsent = 0, other = 0;
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var unrecoverable = new List<MarketingUnrecoverable>();
        var queue = new List<(string Dest, Order Order)>();
        foreach (var order in orders)
        {
            if (order.HasCampaign) withCampaign++;
            contexts.TryGetValue(MarketingIds.ContextId(order.Learner), out var stored);
            foreach (var dest in new[] { "g", "m" })
            {
                var prefix = dest == "g" ? "ga4_" : "meta_";
                var found = outbox.TryGetValue(MarketingIds.OutboxId(dest, "p", order.OrderKey), out var row);
                var status = found ? row.Status : null;
                if (status == MarketingIds.Sent)
                {
                    if (dest == "g") ga4Sent++;
                    else metaSent++;
                    continue;
                }

                string? code = null;
                var lost = true;
                if (WindowSkip(dest, "p", order, now) is not null)
                {
                    code = "beyond_backdate_limit";
                    if (dest == "g") ga4Beyond++;
                    else other++;
                }
                else if (Decide(dest, stored, order, true).Skip is { } skip)
                {
                    code = ReasonCode(skip);
                    if (code == "no_client_id") other++;
                    else noConsent++;
                }
                else
                {
                    lost = false;
                    if (status == MarketingIds.Dead) code = "outbox_dead";
                    else if (status == MarketingIds.Skipped && !IsContextSkip(ReadPayload(row.Json).Reason)) code = "outbox_skipped_other";
                    else if (!(dest == "g" ? gaReady : metaReady)) code = "server_events_off";
                    if (code is not null) other++;
                }

                if (code is not null)
                {
                    code = prefix + code;
                    reasons[code] = reasons.GetValueOrDefault(code) + 1;
                    if (lost) unrecoverable.Add(new MarketingUnrecoverable(order.OrderKey, code, order.PaidAt.ToUniversalTime()));
                    continue;
                }

                if (dest == "g") ga4Send++;
                else metaSend++;
                if (status is null or MarketingIds.Skipped) queue.Add((dest, order));
            }
        }

        int ga4Requeued = 0, metaRequeued = 0;
        if (apply)
        {
            foreach (var (dest, order) in queue)
            {
                ct.ThrowIfCancellationRequested();
                if (!await RequeueAsync(db, dest, order, ct)) continue;
                if (dest == "g") ga4Requeued++;
                else metaRequeued++;
            }
        }

        log.LogInformation("Marketing purchase recovery {Mode}: {Considered} orders, {Ga4} Google and {Meta} Meta purchases re-queued, {Unrecoverable} not recoverable",
            apply ? "apply" : "preview", orders.Count, ga4Requeued, metaRequeued, unrecoverable.Count);
        return new MarketingReconcileResult(
            apply ? "apply" : "preview", null, truncated, from, to,
            orders.Count, withCampaign, orders.Count - withCampaign,
            ga4Send, ga4Beyond, ga4Sent, metaSend, metaSent,
            noConsent, other, unrecoverable.Count,
            ga4Requeued, metaRequeued, reasons, unrecoverable);
    }

    /// <summary>
    /// Puts one purchase back on the outbox as Pending under its stable id. A missing row is created (a collision with another server's insert is
    /// left to that server); a Skipped row is flipped in one conditional statement, so a concurrent pass that already sent it is never overwritten.
    /// A Sent, Dead or Pending row is never touched. Returns whether this call queued it.
    /// </summary>
    private static async Task<bool> RequeueAsync(LearnerDbContext db, string dest, Order order, CancellationToken ct)
    {
        var id = MarketingIds.OutboxId(dest, "p", order.OrderKey);
        var existing = await db.AnalyticsEvents.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.EventName, e.PayloadJson }).FirstOrDefaultAsync(ct);
        if (existing is null)
        {
            var fresh = NewOutboxRow(id, dest, "p", order);
            db.AnalyticsEvents.Add(fresh);
            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateException)
            {
                db.Entry(fresh).State = EntityState.Detached;
                return false;
            }
        }

        if (existing.EventName != MarketingIds.Skipped) return false;
        var payload = ReadPayload(existing.PayloadJson);
        payload.Dest = dest;
        payload.Kind = "p";
        payload.OrderKey = order.OrderKey;
        payload.EventId = MarketingIds.PurchaseEventId(order.OrderKey);
        payload.Reason = null;
        payload.NextAttemptAt = null;
        payload.LastError = null;
        var json = JsonSerializer.Serialize(payload);
        return await db.AnalyticsEvents.Where(e => e.Id == id && e.EventName == MarketingIds.Skipped)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.EventName, MarketingIds.Pending).SetProperty(e => e.PayloadJson, json), ct) > 0;
    }

    // tally: 0 considered, 1 sent, 2 skipped, 3 retrying, 4 dead
    private async Task ProcessAsync(
        LearnerDbContext db, string dest, string kind, string key, Order order, decimal value, string currency,
        Creds creds, int[] tally, CancellationToken ct, string? skipReason = null)
    {
        var id = MarketingIds.OutboxId(dest, kind, key);
        var row = await db.AnalyticsEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
        var now = clock.GetUtcNow();
        if (row is null)
        {
            row = NewOutboxRow(id, dest, kind, order);
            db.AnalyticsEvents.Add(row);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Another server queued it first: it will send it.
                db.Entry(row).State = EntityState.Detached;
                return;
            }
        }

        if (row.EventName is not (MarketingIds.Pending or MarketingIds.Skipped)) return;
        var payload = JsonSerializer.Deserialize<MarketingOutboxPayload>(row.PayloadJson) ?? new MarketingOutboxPayload { Dest = dest, Kind = kind, OrderKey = order.OrderKey };
        if (row.EventName == MarketingIds.Skipped)
        {
            // 18 Dec 2026: a skip for a missing consent or client id is judged again from the order's own consent stamp (the old rule let a later
            // snapshot override it). It goes back to Pending, under the same outbox id so it can never send twice, only when that stamp alone would
            // now send it and the purchase is still inside its sending window. Any other skip stays final.
            if (skipReason is not null || dest == "t" || !IsContextSkip(payload.Reason)
                || WindowSkip(dest, kind, order, now) is not null || (await DecideAsync(db, dest, order, true, ct)).Skip is not null) return;
            // One conditional statement claims the row, so a second server (or the recovery apply) that read the same Skipped row backs off.
            if (await db.AnalyticsEvents.Where(e => e.Id == id && e.EventName == MarketingIds.Skipped)
                    .ExecuteUpdateAsync(u => u.SetProperty(e => e.EventName, MarketingIds.Pending), ct) == 0) return;
            db.Entry(row).Property(r => r.EventName).OriginalValue = MarketingIds.Pending; // later changes compare against the stored value
            row.EventName = MarketingIds.Pending;
            payload.Reason = null;
            payload.NextAttemptAt = null;
        }

        if (payload.NextAttemptAt is { } due && due > now) return;
        tally[0]++;

        string? error = null;
        var retry = false;
        // A purchase past its provider window is skipped with the reason recorded: never sent without its payment time, which would count the sale today.
        var skip = skipReason ?? WindowSkip(dest, kind, order, now);
        if (skip is null)
        {
            var (ctx, why) = await DecideAsync(db, dest, order, false, ct);
            skip = why;
            if (skip is null)
            {
                try
                {
                    (error, retry) = dest switch
                    {
                        "m" => await SendMetaAsync(order, ctx!, creds.MetaPixel, creds.MetaToken!, ct),
                        "t" => await SendTikTokAsync(db, order, ctx!, creds.TikTokPixel, creds.TikTokToken!, ct),
                        _ => await SendGa4Async(kind, key, order, value, currency, ctx!, creds.Ga4Id, creds.Ga4Secret!, ct),
                    };
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    error = ex.GetType().Name;
                    retry = true;
                }
            }
        }

        // The browser may simply not have reported its consent / client id yet (closeout 11 Dec 2026): hold the send for a while, never skip it for good at once.
        var contextMissing = skipReason is null && IsContextSkip(skip);
        if (contextMissing && now - order.PaidAt < TimeSpan.FromMinutes(Tunables.MarketingContextWaitMinutes.Value))
        {
            payload.LastError = "waiting_for_browser_context";
            payload.NextAttemptAt = now + TimeSpan.FromMinutes(10);
            tally[3]++;
        }
        else if (skip is not null)
        {
            payload.Reason = skip;
            row.EventName = MarketingIds.Skipped;
            tally[2]++;
        }
        else if (error is null)
        {
            payload.SentAt = now;
            payload.LastError = null;
            payload.Reason = null;
            row.EventName = MarketingIds.Sent;
            tally[1]++;
        }
        else
        {
            payload.Attempts++;
            payload.LastError = error.Length <= 300 ? error : error[..300];
            if (!retry || payload.Attempts >= Tunables.MarketingSenderMaxAttempts.Value)
            {
                row.EventName = MarketingIds.Dead;
                tally[4]++;
            }
            else
            {
                payload.NextAttemptAt = now + TimeSpan.FromMinutes(Math.Min(360, Math.Pow(2, payload.Attempts) * 2));
                tally[3]++;
            }
        }

        row.PayloadJson = JsonSerializer.Serialize(payload);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Admin-click check of the saved secrets. Meta: one Purchase of GBP 1.00 sent with the test event code, so it appears only under Events Manager
    /// > Test events and never counts as a real sale (refused when no test code is set). Google: one custom event named server_event_test; Google gives
    /// no error for a wrong secret, so success is confirmed in Analytics > Realtime. TikTok (only when its pixel or token is set): one Purchase of GBP 1.00
    /// with the TikTok test event code (refused without one). Writes nothing and touches no order.
    /// </summary>
    public async Task<IReadOnlyList<MarketingTestResult>> SendTestEventsAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var secrets = scope.ServiceProvider.GetRequiredService<MarketingSecretStore>();
        var results = new List<MarketingTestResult>();

        var pixelId = Tunables.MarketingMetaPixelId.Value.Trim();
        var token = await secrets.GetAsync(MarketingSecretStore.MetaCapiToken, ct);
        var testCode = Tunables.MarketingMetaTestEventCode.Value.Trim();
        if (pixelId.Length == 0 || string.IsNullOrEmpty(token))
        {
            results.Add(new MarketingTestResult("Meta", false, "The Pixel ID or the Conversions API access token is missing."));
        }
        else if (testCode.Length == 0)
        {
            results.Add(new MarketingTestResult("Meta", false, "Set the Meta test event code first, so this test can never count as a real purchase."));
        }
        else
        {
            try
            {
                var evt = new JsonObject
                {
                    ["event_name"] = "Purchase",
                    ["event_time"] = clock.GetUtcNow().ToUnixTimeSeconds(),
                    ["event_id"] = "test_" + Guid.NewGuid().ToString("N"),
                    ["action_source"] = "website",
                    ["event_source_url"] = "https://app.oetwithdrhesham.co.uk/checkout/success",
                    ["user_data"] = new JsonObject
                    {
                        ["external_id"] = new JsonArray(JsonValue.Create(MarketingIds.Hash("oet-admin-test", 64))),
                        ["client_user_agent"] = "OET admin test",
                    },
                    ["custom_data"] = new JsonObject { ["currency"] = "GBP", ["value"] = 1.00m },
                };
                var body = new JsonObject { ["data"] = new JsonArray(evt), ["access_token"] = token, ["test_event_code"] = testCode };
                var url = $"https://graph.facebook.com/{Tunables.MarketingMetaGraphVersion.Value.Trim()}/{Uri.EscapeDataString(pixelId)}/events";
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                using var response = await Http.SendAsync(request, ct);
                var text = await response.Content.ReadAsStringAsync(ct);
                var (error, _) = Classify(response, text);
                results.Add(new MarketingTestResult("Meta", error is null,
                    error ?? "Accepted by Meta. It shows under Events Manager > Test events as a Purchase of GBP 1.00 and does not count as a real sale."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                results.Add(new MarketingTestResult("Meta", false, "Could not reach Meta: " + ex.GetType().Name));
            }
        }

        var ga4Id = Tunables.MarketingGa4MeasurementId.Value.Trim();
        var ga4Secret = await secrets.GetAsync(MarketingSecretStore.Ga4ApiSecret, ct);
        if (ga4Id.Length == 0 || string.IsNullOrEmpty(ga4Secret))
        {
            results.Add(new MarketingTestResult("Google Analytics", false, "The measurement ID or the API secret is missing."));
        }
        else
        {
            try
            {
                var evtParams = new JsonObject { ["engagement_time_msec"] = 1 };
                var body = new JsonObject
                {
                    ["client_id"] = "oet-admin-test.1",
                    ["events"] = new JsonArray(new JsonObject { ["name"] = "server_event_test", ["params"] = evtParams }),
                };
                var url = $"https://www.google-analytics.com/mp/collect?measurement_id={Uri.EscapeDataString(ga4Id)}&api_secret={Uri.EscapeDataString(ga4Secret)}";
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                using var response = await Http.SendAsync(request, ct);
                var text = await response.Content.ReadAsStringAsync(ct);
                var (error, _) = Classify(response, text);
                results.Add(new MarketingTestResult("Google Analytics", error is null,
                    error ?? "Sent an event named server_event_test. Check Google Analytics > Realtime within a minute: Google gives no error for a wrong secret, so the event appearing there is the proof."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                results.Add(new MarketingTestResult("Google Analytics", false, "Could not reach Google: " + ex.GetType().Name));
            }
        }

        var tiktokPixel = Tunables.MarketingTikTokPixelId.Value.Trim();
        var tiktokToken = await secrets.GetAsync(MarketingSecretStore.TikTokEventsToken, ct);
        var tiktokTestCode = Tunables.MarketingTikTokTestEventCode.Value.Trim();
        if (tiktokPixel.Length == 0 && string.IsNullOrEmpty(tiktokToken))
        {
            // TikTok not set up at all: say nothing rather than a red error on a destination the owner may not use.
        }
        else if (tiktokPixel.Length == 0 || string.IsNullOrEmpty(tiktokToken))
        {
            results.Add(new MarketingTestResult("TikTok", false, "The TikTok Pixel ID or the Events API access token is missing."));
        }
        else if (tiktokTestCode.Length == 0)
        {
            results.Add(new MarketingTestResult("TikTok", false, "Set the TikTok test event code first, so this test can never count as a real purchase."));
        }
        else
        {
            try
            {
                var evt = new JsonObject
                {
                    ["event"] = "Purchase",
                    ["event_time"] = clock.GetUtcNow().ToUnixTimeSeconds(),
                    ["event_id"] = "test_" + Guid.NewGuid().ToString("N"),
                    ["user"] = new JsonObject { ["external_id"] = MarketingIds.Hash("oet-admin-test", 64), ["user_agent"] = "OET admin test" },
                    ["properties"] = new JsonObject { ["currency"] = "GBP", ["value"] = 1.00m, ["content_type"] = "product" },
                    ["page"] = new JsonObject { ["url"] = "https://app.oetwithdrhesham.co.uk/checkout/success" },
                };
                var body = new JsonObject
                {
                    ["event_source"] = "web",
                    ["event_source_id"] = tiktokPixel,
                    ["test_event_code"] = tiktokTestCode,
                    ["data"] = new JsonArray(evt),
                };
                var (error, _) = await PostTikTokAsync(body, tiktokToken!, ct);
                results.Add(new MarketingTestResult("TikTok", error is null,
                    error ?? "Accepted by TikTok. It shows under Events Manager > your pixel > Test events as a Purchase of GBP 1.00 and does not count as a real sale."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                results.Add(new MarketingTestResult("TikTok", false, "Could not reach TikTok: " + ex.GetType().Name));
            }
        }

        return results;
    }

    private static (string? Error, bool Retry) Classify(HttpResponseMessage response, string body)
    {
        var status = (int)response.StatusCode;
        if (status is >= 200 and < 300) return (null, false);
        var text = $"HTTP {status}: {(body.Length <= 200 ? body : body[..200])}";
        return (text, status == 429 || status >= 500);
    }

    private async Task<(string? Error, bool Retry)> SendMetaAsync(Order order, MarketingContext ctx, string pixelId, string token, CancellationToken ct)
    {
        var userData = new JsonObject { ["external_id"] = new JsonArray(JsonValue.Create(MarketingIds.Hash(order.Learner, 64))) };
        if (!string.IsNullOrWhiteSpace(ctx.Fbp)) userData["fbp"] = ctx.Fbp;
        if (!string.IsNullOrWhiteSpace(ctx.Fbc)) userData["fbc"] = ctx.Fbc;
        // No _fbc cookie, but the order kept the ad click id (ads page): build fbc in Meta's documented format
        // fb.<subdomainIndex>.<creationTime ms>.<fbclid>, timed at the order's creation. Reached only with marketing consent.
        else if (order.Fbclid is { } fbclid && order.QuoteCreatedAt is { } clickedAt)
            userData["fbc"] = $"fb.1.{clickedAt.ToUnixTimeMilliseconds()}.{fbclid}";
        if (!string.IsNullOrWhiteSpace(ctx.UserAgent)) userData["client_user_agent"] = ctx.UserAgent;
        if (!string.IsNullOrWhiteSpace(ctx.Ip)) userData["client_ip_address"] = ctx.Ip;

        var customData = new JsonObject
        {
            ["currency"] = order.Currency,
            ["value"] = order.Amount,
            ["content_type"] = "product",
            ["content_ids"] = new JsonArray(JsonValue.Create(order.Sku)),
            ["order_id"] = order.OrderKey,
            ["num_items"] = 1,
        };
        var evt = new JsonObject
        {
            ["event_name"] = "Purchase",
            ["event_time"] = order.PaidAt.ToUnixTimeSeconds(),
            ["event_id"] = MarketingIds.PurchaseEventId(order.OrderKey),
            ["action_source"] = "website",
            ["event_source_url"] = order.FromAdsPage
                ? "https://go.oetwithdrhesham.co.uk/go/thank-you"
                : "https://app.oetwithdrhesham.co.uk/checkout/success",
            ["user_data"] = userData,
            ["custom_data"] = customData,
        };
        var body = new JsonObject { ["data"] = new JsonArray(evt), ["access_token"] = token };
        var testCode = Tunables.MarketingMetaTestEventCode.Value.Trim();
        if (testCode.Length > 0) body["test_event_code"] = testCode;

        var url = $"https://graph.facebook.com/{Tunables.MarketingMetaGraphVersion.Value.Trim()}/{Uri.EscapeDataString(pixelId)}/events";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return Classify(response, text);
    }

    /// <summary>TikTok answers HTTP 200 even for a refused event: success is <c>code == 0</c> in the body. Any other code is retried.</summary>
    private static (string? Error, bool Retry) ClassifyTikTok(HttpResponseMessage response, string body)
    {
        var (httpError, httpRetry) = Classify(response, body);
        if (httpError is not null) return (httpError, httpRetry);
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.GetInt64() == 0) return (null, false);
        }
        catch (JsonException)
        {
            // Not JSON: fall through to the failure below.
        }

        return ($"TikTok: {(body.Length <= 200 ? body : body[..200])}", true);
    }

    private static string TikTokUrl() => $"https://business-api.tiktok.com/open_api/{Tunables.MarketingTikTokApiVersion.Value.Trim()}/event/track/";

    private static async Task<(string? Error, bool Retry)> PostTikTokAsync(JsonObject body, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TikTokUrl()) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Access-Token", token);
        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return ClassifyTikTok(response, text);
    }

    /// <summary>
    /// TikTok Events API purchase. Called only when marketing consent is recorded (same gate as Meta), so the hashed email, the click id,
    /// the IP and the browser user agent are sent only for a consenting candidate; the IP and user agent are only stored with that consent.
    /// </summary>
    private async Task<(string? Error, bool Retry)> SendTikTokAsync(LearnerDbContext db, Order order, MarketingContext ctx, string pixelCode, string token, CancellationToken ct)
    {
        var user = new JsonObject { ["external_id"] = MarketingIds.Hash(order.Learner, 64) };
        var email = await db.LearnerRegistrationProfiles.AsNoTracking()
            .Where(p => p.LearnerUserId == order.Learner)
            .Select(p => p.ApplicationUserAccount.Email)
            .FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(email)) user["email"] = MarketingIds.Hash(email.Trim().ToLowerInvariant(), 64);
        if (order.Ttclid is { } ttclid) user["ttclid"] = ttclid;
        if (order.Ttp is { } ttp) user["ttp"] = ttp;
        if (!string.IsNullOrWhiteSpace(ctx.Ip)) user["ip"] = ctx.Ip;
        if (!string.IsNullOrWhiteSpace(ctx.UserAgent)) user["user_agent"] = ctx.UserAgent;

        var evt = new JsonObject
        {
            ["event"] = "Purchase",
            ["event_time"] = order.PaidAt.ToUnixTimeSeconds(),
            ["event_id"] = MarketingIds.PurchaseEventId(order.OrderKey),
            ["user"] = user,
            ["properties"] = new JsonObject
            {
                ["currency"] = order.Currency,
                ["value"] = order.Amount,
                ["content_type"] = "product",
                ["contents"] = new JsonArray(new JsonObject { ["content_id"] = order.Sku, ["quantity"] = 1, ["price"] = order.Amount }),
                ["order_id"] = order.OrderKey,
            },
            ["page"] = new JsonObject
            {
                ["url"] = order.FromAdsPage
                    ? "https://go.oetwithdrhesham.co.uk/go/thank-you"
                    : "https://app.oetwithdrhesham.co.uk/checkout/success",
            },
        };
        var body = new JsonObject { ["event_source"] = "web", ["event_source_id"] = pixelCode, ["data"] = new JsonArray(evt) };
        var testCode = Tunables.MarketingTikTokTestEventCode.Value.Trim();
        if (testCode.Length > 0) body["test_event_code"] = testCode;
        return await PostTikTokAsync(body, token, ct);
    }

    private async Task<(string? Error, bool Retry)> SendGa4Async(
        string kind, string key, Order order, decimal value, string currency, MarketingContext ctx, string measurementId, string secret, CancellationToken ct)
    {
        var item = new JsonObject { ["item_id"] = order.Sku, ["item_name"] = order.Sku, ["price"] = order.Amount, ["quantity"] = 1 };
        var evtParams = new JsonObject
        {
            ["transaction_id"] = order.OrderKey,
            ["value"] = value,
            ["currency"] = currency,
            ["items"] = new JsonArray(item),
            ["engagement_time_msec"] = 1,
        };
        // Without the session id GA4 files the sale under "Unassigned", so no revenue can be traced to organic search or any other channel.
        if (!string.IsNullOrWhiteSpace(ctx.GaSessionId)) evtParams["session_id"] = ctx.GaSessionId;
        var evt = new JsonObject { ["name"] = kind == "r" ? "refund" : "purchase", ["params"] = evtParams };
        var body = new JsonObject
        {
            ["client_id"] = ctx.GaClientId,
            ["user_id"] = order.Learner,
            ["events"] = new JsonArray(evt),
        };
        // A purchase always carries its payment time. One older than the sending window never gets here (it is skipped and reported first):
        // Google ignores a timestamp past 72 hours, and an undated send would count the sale on the day it arrives.
        if (kind == "p")
        {
            var now = clock.GetUtcNow();
            body["timestamp_micros"] = (order.PaidAt > now ? now : order.PaidAt).ToUnixTimeMilliseconds() * 1000;
        }

        var url = $"https://www.google-analytics.com/mp/collect?measurement_id={Uri.EscapeDataString(measurementId)}&api_secret={Uri.EscapeDataString(secret)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return Classify(response, text);
    }
}
