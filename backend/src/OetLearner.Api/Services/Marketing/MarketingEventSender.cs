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

/// <summary>What the browser last told us about this learner: consent and the ad-click identifiers. Stored on one analytics row per learner.</summary>
public sealed class MarketingContext
{
    public bool Analytics { get; set; }
    public bool Marketing { get; set; }
    public string? Fbp { get; set; }
    public string? Fbc { get; set; }
    public string? GaClientId { get; set; }
    public string? GaSessionId { get; set; }
    public string? UserAgent { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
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
        string? Fbp = null, string? Fbc = null, string? Ttp = null, bool? MarketingConsent = null);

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

    /// <summary>
    /// The Google Analytics context of a purchase. The learner's own latest context (consent and client id the browser last posted) always
    /// wins, so a withdrawn consent is honoured. When there is none (an ads-checkout customer who never posted one), the Google client id,
    /// session id and analytics consent the browser stamped on the order at checkout stand in for it: without them the purchase would be
    /// dropped and the sale could never be traced to its campaign. Consent stays required: a missing or refused flag still sends nothing.
    /// </summary>
    private static MarketingContext? EffectiveAnalyticsContext(MarketingContext? stored, Order order)
    {
        if (stored is not null && !string.IsNullOrWhiteSpace(stored.GaClientId))
        {
            // Consent stays the learner's latest (a withdrawal is honoured), but the browser session the order was placed in is the one the sale
            // belongs to: a later page view, another browser or the return from the gateway must not move the purchase to a different session.
            if (!string.IsNullOrWhiteSpace(order.GaClientId) && !string.IsNullOrWhiteSpace(order.GaSessionId))
            {
                stored.GaClientId = order.GaClientId;
                stored.GaSessionId = order.GaSessionId;
            }
            return stored;
        }
        if (stored is null && order.AnalyticsConsent is null && string.IsNullOrWhiteSpace(order.GaClientId)) return null;

        var ctx = stored ?? new MarketingContext { Analytics = order.AnalyticsConsent == true };
        if (string.IsNullOrWhiteSpace(ctx.GaClientId)) ctx.GaClientId = order.GaClientId;
        if (string.IsNullOrWhiteSpace(ctx.GaSessionId)) ctx.GaSessionId = order.GaSessionId;
        return ctx;
    }

    /// <summary>
    /// The Meta and TikTok context of a purchase (owner decision 16 Dec 2026). The learner's own latest context always wins, so a withdrawn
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

        var txs = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.TransactionType != "refund" && t.Amount > 0
                && (t.Status == "completed" || t.Status == "refunded" || t.Status == "disputed")
                && t.UpdatedAt >= since)
            .OrderBy(t => t.UpdatedAt)
            .Take(500)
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
                MarketingConsent: ConsentValue(quote?.AttributionJson, "consent_marketing")));
        }

        var tally = new int[5];
        foreach (var order in orders)
        {
            ct.ThrowIfCancellationRequested();
            if (metaReady) await ProcessAsync(db, "m", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
            if (gaReady) await ProcessAsync(db, "g", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
            if (tiktokReady) await ProcessAsync(db, "t", "p", order.OrderKey, order, order.Amount, order.Currency, creds, tally, ct);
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
            var fresh = new MarketingOutboxPayload { Dest = dest, Kind = kind, EventId = MarketingIds.PurchaseEventId(order.OrderKey), OrderKey = order.OrderKey };
            row = new AnalyticsEventRecord
            {
                Id = id,
                UserId = order.Learner,
                EventName = MarketingIds.Pending,
                PayloadJson = JsonSerializer.Serialize(fresh),
                OccurredAt = order.PaidAt,
            };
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

        if (row.EventName != MarketingIds.Pending) return;
        var payload = JsonSerializer.Deserialize<MarketingOutboxPayload>(row.PayloadJson) ?? new MarketingOutboxPayload { Dest = dest, Kind = kind, OrderKey = order.OrderKey };
        if (payload.NextAttemptAt is { } due && due > now) return;
        tally[0]++;

        string? error = null;
        var retry = false;
        var skip = skipReason;
        if (skip is null)
        {
            var ctxRow = await db.AnalyticsEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == MarketingIds.ContextId(order.Learner), ct);
            var ctx = ctxRow is null ? null : JsonSerializer.Deserialize<MarketingContext>(ctxRow.PayloadJson);
            if (dest == "g") ctx = EffectiveAnalyticsContext(ctx, order);
            else ctx = EffectiveMarketingContext(ctx, order);
            if (dest is "m" or "t" && ctx is not { Marketing: true }) skip = "No marketing consent is recorded for this candidate.";
            else if (dest == "g" && ctx is not { Analytics: true }) skip = "No analytics consent is recorded for this candidate.";
            else if (dest == "g" && string.IsNullOrWhiteSpace(ctx!.GaClientId)) skip = "No Google Analytics client ID is recorded for this candidate.";
            else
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
        var contextMissing = skipReason is null && skip is not null && (skip.StartsWith("No analytics consent", StringComparison.Ordinal)
            || skip.StartsWith("No Google Analytics client ID", StringComparison.Ordinal) || skip.StartsWith("No marketing consent", StringComparison.Ordinal));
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
        // Google ignores a timestamp older than 72 hours, so an older order is sent without one and counted when it arrives.
        var age = clock.GetUtcNow() - order.PaidAt;
        if (kind == "p" && age < TimeSpan.FromHours(70)) body["timestamp_micros"] = order.PaidAt.ToUnixTimeMilliseconds() * 1000;

        var url = $"https://www.google-analytics.com/mp/collect?measurement_id={Uri.EscapeDataString(measurementId)}&api_secret={Uri.EscapeDataString(secret)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        using var response = await Http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return Classify(response, text);
    }
}
