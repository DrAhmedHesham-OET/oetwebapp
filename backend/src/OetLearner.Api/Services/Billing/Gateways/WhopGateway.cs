using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services;

namespace OetLearner.Api.Services.Billing.Gateways;

/// <summary>
/// Whop adapter — primary Global / Outside Egypt gateway.
/// Creates a checkout configuration with an inline one-time plan, then the
/// website renders Whop Embedded Checkout. Fulfilment is webhook-driven
/// (payment.succeeded) with optional HMAC verification plus API confirmation.
/// </summary>
public sealed class WhopGateway : IPaymentGateway
{
    public string GatewayName => PaymentGatewayNames.Whop;

    private static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "USD", "GBP", "EUR",
    };

    private readonly HttpClient _http;
    private readonly IOptions<BillingOptions> _billing;
    private readonly IRuntimeSettingsProvider _runtimeSettings;
    private readonly IFxRateService? _fx;
    private readonly ILogger<WhopGateway>? _logger;

    public WhopGateway(
        HttpClient http,
        IOptions<BillingOptions> billing,
        IRuntimeSettingsProvider runtimeSettings,
        IFxRateService? fx = null,
        ILogger<WhopGateway>? logger = null)
    {
        _http = http;
        _billing = billing;
        _runtimeSettings = runtimeSettings;
        _fx = fx;
        _logger = logger;
    }

    public async Task<PaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Whop;
        var billing = _billing.Value;

        if (string.IsNullOrWhiteSpace(opts.ApiKey))
        {
            if (billing.AllowSandboxFallbacks)
            {
                var sandboxId = $"whop_sandbox_{Guid.NewGuid():N}";
                return new PaymentIntentResult(
                    GatewayTransactionId: sandboxId,
                    ClientSecret: sandboxId,
                    Status: "open",
                    CheckoutUrl: $"{billing.CheckoutBaseUrl?.TrimEnd('/')}/sandbox/whop?ref={request.ProductId}");
            }

            throw new InvalidOperationException("Whop is not configured and sandbox fallbacks are disabled.");
        }

        var quoteId = SanitizeId(request.ProductId);
        var (amount, currency) = await ResolveChargeCurrencyAsync(request, ct);
        object price = amount == decimal.Truncate(amount)
            ? (int)amount
            : decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

        var plan = new Dictionary<string, object?>
        {
            ["plan_type"] = "one_time",
            ["currency"] = currency.ToLowerInvariant(),
            ["initial_price"] = price,
            ["title"] = "OET With Dr Hesham",
            // Buyers must see and pay the quoted amount in the quoted currency. With
            // adaptive pricing on, Whop re-prices the plan into the buyer's local
            // currency (e.g. AED in the UAE).
            ["adaptive_pricing_enabled"] = false,
        };

        var payload = new Dictionary<string, object?>
        {
            ["plan"] = plan,
            ["metadata"] = new Dictionary<string, string>
            {
                ["order_id"] = quoteId,
                ["quote_id"] = request.ProductId ?? quoteId,
            },
        };

        var first = await PostCheckoutAsync(opts, payload, ct);
        var status = first.Status;
        var body = first.Body;

        if (status is < 200 or >= 300)
        {
            _logger?.LogWarning("Whop checkout configuration failed with HTTP {Status}", status);
            throw new PaymentGatewayApiException(
                GatewayName,
                status,
                $"Whop checkout configuration failed: {status}",
                upstreamErrorType: ReadErrorType(body));
        }

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = doc.RootElement;
        var data = root.TryGetProperty("data", out var nested) ? nested : root;
        var configId = ReadString(data, "id") ?? throw new InvalidOperationException("Whop response missing checkout configuration id.");
        var planId = ReadNestedString(data, "plan", "id") ?? configId;
        // Hosted-checkout fallback only; the page embeds Whop Elements from configId.
        // purchase_url may be relative ("/checkout/ch_…/"). Never the legacy
        // /embedded/checkout/ URL, which Whop retires on 21 Oct 2026.
        var purchaseUrl = ReadString(data, "purchase_url") ?? ReadString(data, "url");
        var checkoutUrl = purchaseUrl is not null
            && !purchaseUrl.Contains("/embedded/checkout/", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(new Uri("https://whop.com/"), purchaseUrl, out var resolved)
            ? resolved.ToString()
            : $"https://whop.com/checkout/{Uri.EscapeDataString(configId)}/";

        return new PaymentIntentResult(
            GatewayTransactionId: configId,
            ClientSecret: planId,
            Status: "open",
            CheckoutUrl: checkoutUrl);
    }

    public async Task<WebhookProcessResult> HandleWebhookAsync(string payload, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Whop;
        if (string.IsNullOrWhiteSpace(opts.ApiKey) && string.IsNullOrWhiteSpace(opts.WebhookSecret)
            && !_billing.Value.AllowSandboxFallbacks)
        {
            return new WebhookProcessResult("whop_unconfigured", "signature_missing", false, "Whop is not configured");
        }

        var signatureVerified = false;
        if (!string.IsNullOrWhiteSpace(opts.WebhookSecret))
        {
            if (!TryGetHeader(headers, "webhook-signature", out var signature)
                && !TryGetHeader(headers, "whop-signature", out signature)
                && !TryGetHeader(headers, "Whop-Signature", out signature))
            {
                return new WebhookProcessResult("whop_no_sig", "signature_missing", false, "Missing Whop signature header");
            }

            TryGetHeader(headers, "webhook-id", out var webhookId);
            if (string.IsNullOrWhiteSpace(webhookId))
            {
                TryGetHeader(headers, "msg_id", out webhookId);
            }

            TryGetHeader(headers, "webhook-timestamp", out var webhookTimestamp);

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!PaymentCallbackHmac.WhopSignatureMatches(opts.WebhookSecret, payload, signature, webhookId, webhookTimestamp, now, _billing.Value.WebhookMaxAgeSeconds))
            {
                return new WebhookProcessResult("whop_bad_sig", "signature_invalid", false, "Signature mismatch");
            }

            signatureVerified = true;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payload) ? "{}" : payload);
        }
        catch (JsonException)
        {
            return new WebhookProcessResult("whop_bad_payload", "payload_invalid", false, "Callback payload was not valid JSON");
        }

        using (doc)
        {
            var root = doc.RootElement;
            var type = ReadString(root, "type") ?? ReadString(root, "action") ?? ReadString(root, "event") ?? "payment.unknown";
            var data = root.TryGetProperty("data", out var dataEl) ? dataEl : root;
            var paymentId = ReadString(data, "id")
                ?? ReadNestedString(data, "payment", "id")
                ?? ReadString(root, "id")
                ?? Guid.NewGuid().ToString("N");
            var statusRaw = ReadString(data, "status") ?? type;
            var quoteId = ReadNestedString(data, "metadata", "quote_id")
                ?? ReadNestedString(data, "metadata", "order_id")
                ?? ReadNestedString(data, "checkout_configuration", "metadata", "quote_id")
                ?? ReadNestedString(data, "checkout_configuration", "metadata", "order_id")
                ?? ReadNestedString(data, "custom_fields", "quote_id")
                ?? ReadNestedString(data, "custom_fields", "order_id")
                ?? ReadNestedString(root, "metadata", "quote_id")
                ?? ReadNestedString(root, "metadata", "order_id");
            // Whop payments carry checkout_configuration_id — the id stored as
            // GatewayTransactionId when the checkout session was created. It is a
            // reliable match even when metadata did not propagate to the payment.
            var checkoutConfigurationId = ReadString(data, "checkout_configuration_id");

            var probeState = "skipped";
            if (!string.IsNullOrWhiteSpace(opts.ApiKey) && !paymentId.StartsWith("whop_sandbox_", StringComparison.OrdinalIgnoreCase))
            {
                var probe = await ProbePaymentAsync(opts, paymentId, ct);
                probeState = probe switch
                {
                    WhopPaymentProbe.Confirmed => "confirmed",
                    WhopPaymentProbe.NotFound => "not_found",
                    WhopPaymentProbe.Unavailable => "probe_unavailable",
                    _ => "not_confirmed",
                };

                // Whop explicitly saying "not paid" always rejects.
                if (probe is WhopPaymentProbe.NotConfirmed)
                {
                    return new WebhookProcessResult(paymentId, type, false, "Whop API did not confirm this payment");
                }

                // Without a verified signature the probe is the ONLY evidence, so
                // anything short of a confirmation rejects.
                if (!signatureVerified && probe is not WhopPaymentProbe.Confirmed)
                {
                    return new WebhookProcessResult(
                        paymentId,
                        type,
                        false,
                        probe is WhopPaymentProbe.Unavailable
                            ? "Whop API could not be reached to confirm this unsigned payment"
                            : "Whop API did not confirm this payment");
                }

                // Signature verified but we could not ask Whop (bad/rotated key,
                // 5xx, timeout): accept the delivery rather than silently discard a
                // real payment on our own outage — Whop signed it. The state is
                // recorded on the event so reconciliation re-verifies it server-side
                // before anything is granted.
                //
                // NotFound with a verified signature: Whop's dashboard test events
                // reference placeholder payments that do not exist in the API. The
                // delivery is trusted because Whop signed it; fulfilment ignores it
                // when no local quote matches.
            }

            // A refund, dispute, unpaid or failed event is never a payment: "refund.succeeded" must not read as a completed payment.
            // A failure stays pending on purpose (the buyer can retry in the same checkout); the event is still recorded with its type.
            var notAPayment = type.Contains("refund", StringComparison.OrdinalIgnoreCase)
                || type.Contains("dispute", StringComparison.OrdinalIgnoreCase)
                || type.Contains("unpaid", StringComparison.OrdinalIgnoreCase)
                || type.Contains("failed", StringComparison.OrdinalIgnoreCase);
            var succeeded = !notAPayment && (type.Contains("succeeded", StringComparison.OrdinalIgnoreCase)
                || type.Contains("paid", StringComparison.OrdinalIgnoreCase)
                || type.Contains("went_valid", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusRaw, "paid", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusRaw, "succeeded", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusRaw, "complete", StringComparison.OrdinalIgnoreCase)
                || string.Equals(statusRaw, "valid", StringComparison.OrdinalIgnoreCase));

            return new WebhookProcessResult(
                EventId: paymentId,
                EventType: type,
                Processed: true,
                Error: null,
                GatewayTransactionId: quoteId ?? checkoutConfigurationId ?? paymentId,
                NormalizedStatus: succeeded ? "completed" : "pending",
                SafePayloadJson: JsonSerializer.Serialize(new
                {
                    type,
                    paymentId,
                    quoteId,
                    status = statusRaw,
                    checkoutConfigurationId,
                    signatureVerified,
                    apiVerification = probeState,
                }),
                EventCategory: PaymentWebhookCategories.Payment,
                GatewayObjectId: paymentId);
        }
    }

    /// <summary>The cumulative amount Whop reports as refunded for one payment, and the payment currency.</summary>
    public sealed record WhopPaymentRefundInfo(decimal Refunded, string? Currency);

    /// <summary>
    /// Asks Whop (GET payments/{id}) how much of a payment has been refunded, so refunds made in the Whop dashboard can be recorded.
    /// Null when Whop cannot be asked or does not report the figure: callers treat null as "unknown", never as "not refunded".
    /// </summary>
    public async Task<WhopPaymentRefundInfo?> GetPaymentRefundInfoAsync(string paymentId, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Whop;
        if (string.IsNullOrWhiteSpace(opts.ApiKey) || string.IsNullOrWhiteSpace(paymentId)
            || paymentId.StartsWith("whop_sandbox_", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var baseUrls = opts.ApiBaseUrl.Contains("/v1")
            ? new[] { opts.ApiBaseUrl, opts.ApiBaseUrl.Replace("/v1", "/v2") }
            : new[] { opts.ApiBaseUrl };
        try
        {
            foreach (var baseUrl in baseUrls)
            {
                using var response = await SendPaymentGetAsync(baseUrl, opts, paymentId, ct);
                if (response.StatusCode == HttpStatusCode.NotFound) continue;
                if (!response.IsSuccessStatusCode) return null;

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var root = doc.RootElement.TryGetProperty("data", out var data) ? data : doc.RootElement;
                var raw = ReadString(root, "refunded_amount");
                if (raw is null || !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var refunded)) return null;
                return new WhopPaymentRefundInfo(refunded, ReadString(root, "currency"));
            }

            return null;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            _logger?.LogWarning(ex, "Whop refunded-amount lookup failed for a payment");
            return null;
        }
    }

    public Task<RefundResult> ProcessRefundAsync(string transactionId, decimal amount, string currency, string reason, string idempotencyKey, CancellationToken ct)
    {
        if (_billing.Value.AllowSandboxFallbacks)
        {
            return Task.FromResult(new RefundResult($"whop_refund_sandbox_{Guid.NewGuid():N}", "succeeded", amount));
        }

        throw new InvalidOperationException("Whop refunds are processed from the Whop dashboard.");
    }

    private async Task<(decimal Amount, string Currency)> ResolveChargeCurrencyAsync(
        CreatePaymentIntentRequest request,
        CancellationToken ct)
    {
        var currency = (request.Currency ?? "USD").Trim().ToUpperInvariant();
        var amount = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero);
        if (SupportedCurrencies.Contains(currency))
        {
            return (amount, currency);
        }

        if (_fx is null)
        {
            throw new PaymentGatewayApiException(
                GatewayName,
                422,
                $"Whop does not accept {currency} and FX conversion is unavailable.");
        }

        decimal converted;
        try
        {
            converted = decimal.Round(await _fx.ConvertAsync(amount, currency, "GBP", ct), 2, MidpointRounding.AwayFromZero);
        }
        catch (InvalidOperationException ex)
        {
            throw new PaymentGatewayApiException(GatewayName, 422, ex.Message);
        }
        if (converted <= 0)
        {
            throw new PaymentGatewayApiException(
                GatewayName,
                422,
                $"Whop FX conversion produced an invalid {currency}->GBP amount.");
        }

        _logger?.LogInformation("Whop converting {From} to GBP for checkout", currency);
        return (converted, "GBP");
    }

    private async Task<(int Status, string Body)> PostCheckoutAsync(
        WhopSettings opts,
        Dictionary<string, object?> payload,
        CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, Combine(opts.ApiBaseUrl, "checkout_configurations"))
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = JsonContent.Create(payload),
        };
        message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + opts.ApiKey!.Trim());
        using var response = await _http.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        return ((int)response.StatusCode, body);
    }

    private static string SanitizeId(string? value)
    {
        var raw = string.IsNullOrWhiteSpace(value) ? Guid.NewGuid().ToString("N") : value.Trim();
        var chars = raw.Where(char.IsLetterOrDigit).Take(32).ToArray();
        return chars.Length > 0 ? new string(chars) : Guid.NewGuid().ToString("N")[..32];
    }

    private static string? ReadErrorType(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                if (error.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
                {
                    return type.GetString();
                }

                if (error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
                {
                    return code.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string? StripStripeSessionPlaceholder(string? url)
        => url?.Replace("{CHECKOUT_SESSION_ID}", string.Empty, StringComparison.Ordinal);

    private enum WhopPaymentProbe
    {
        Confirmed,
        NotFound,
        NotConfirmed,

        /// <summary>
        /// We could not ASK Whop — the key is missing/rejected, or the call failed
        /// or timed out. Categorically different from Whop answering "not paid":
        /// discarding a signature-verified delivery on our own outage is how a real
        /// payment goes unrecorded (15 Sep 2026 P0).
        /// </summary>
        Unavailable,
    }

    /// <summary>
    /// Server-to-server confirmation of one Whop payment, for the daily billing
    /// reconciliation sweep (PAY-19). Whop was previously invisible to that sweep —
    /// <c>BillingReconciliationWorker.QueryProviderStatusAsync</c> returned "unknown"
    /// for it — which is why a settled payment with no local fulfilment could sit
    /// undetected indefinitely (15 Sep 2026 P0).
    ///
    /// Takes a Whop payment id (<c>pay_...</c>). Anything else — a
    /// checkout_configuration_id or one of our own quote ids, which is what
    /// <c>PaymentTransaction.GatewayTransactionId</c> holds for Whop — is not
    /// addressable on Whop's payments resource, so the answer is <c>null</c>
    /// (UNKNOWN, never "unpaid"). The worker resolves the real payment id from the
    /// recorded webhook event before calling this.
    /// </summary>
    public async Task<PaymentConfirmation?> GetTransactionConfirmationAsync(string transactionId, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Whop;
        if (string.IsNullOrWhiteSpace(opts.ApiKey)
            || string.IsNullOrWhiteSpace(transactionId)
            || !transactionId.StartsWith("pay_", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            using var response = await SendPaymentGetAsync(opts.ApiBaseUrl, opts, transactionId, ct);
            if (response.IsSuccessStatusCode)
            {
                return await ReadPaymentConfirmationAsync(response, transactionId, ct);
            }

            if (response.StatusCode != HttpStatusCode.NotFound || !opts.ApiBaseUrl.Contains("/v1"))
            {
                // Refused, rate-limited or genuinely absent: unknown, not unpaid.
                return null;
            }

            using var v2Response = await SendPaymentGetAsync(opts.ApiBaseUrl.Replace("/v1", "/v2"), opts, transactionId, ct);
            return v2Response.IsSuccessStatusCode
                ? await ReadPaymentConfirmationAsync(v2Response, transactionId, ct)
                : null;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Whop payment lookup failed for {PaymentId}.", transactionId);
            return null;
        }
    }

    private static async Task<PaymentConfirmation?> ReadPaymentConfirmationAsync(
        HttpResponseMessage response,
        string paymentId,
        CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement.TryGetProperty("data", out var data) ? data : doc.RootElement;

        var status = ReadString(root, "status");
        var paid = !string.IsNullOrWhiteSpace(status)
            && (status.Contains("paid", StringComparison.OrdinalIgnoreCase)
                || status.Contains("succeed", StringComparison.OrdinalIgnoreCase)
                || status.Contains("complete", StringComparison.OrdinalIgnoreCase)
                || status.Contains("valid", StringComparison.OrdinalIgnoreCase));

        // Amount/currency are best-effort: Whop has used several field names and may
        // have FX-converted the charge. A zero amount simply means the reconciliation
        // sweep skips its amount cross-check — it must never be read as "free".
        var amount = ReadDecimal(root, "final_amount")
            ?? ReadDecimal(root, "amount")
            ?? ReadDecimal(root, "subtotal")
            ?? 0m;
        var currency = ReadString(root, "currency") ?? string.Empty;

        return new PaymentConfirmation(paid, amount, currency.ToUpperInvariant(), paymentId, status);
    }

    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                value.GetString(),
                NumberStyles.Any,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => null,
        };
    }

    private async Task<WhopPaymentProbe> ProbePaymentAsync(WhopSettings opts, string paymentId, CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(opts.ApiKey) || paymentId.StartsWith("whop_sandbox_", StringComparison.OrdinalIgnoreCase))
            {
                return WhopPaymentProbe.Confirmed;
            }

            using var response = await SendPaymentGetAsync(opts.ApiBaseUrl, opts, paymentId, ct);
            return await EvaluatePaymentResponseAsync(response, opts, paymentId, ct);
        }
        catch (Exception)
        {
            // Network error, timeout, bad JSON: we do not know, so say so.
            return WhopPaymentProbe.Unavailable;
        }
    }

    private async Task<WhopPaymentProbe> EvaluatePaymentResponseAsync(
        HttpResponseMessage response,
        WhopSettings opts,
        string paymentId,
        CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return await ReadPaymentProbeAsync(response, ct);
        }

        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            // 401/403 (bad or rotated key), 429, 5xx — Whop did not tell us this
            // payment is unpaid, it refused to tell us anything.
            return WhopPaymentProbe.Unavailable;
        }

        // Whop only exposes the payments resource on /api/v2; retry there when
        // the configured base URL still points at /api/v1.
        if (!opts.ApiBaseUrl.Contains("/v1"))
        {
            return WhopPaymentProbe.NotFound;
        }

        using var v2Response = await SendPaymentGetAsync(opts.ApiBaseUrl.Replace("/v1", "/v2"), opts, paymentId, ct);
        if (v2Response.IsSuccessStatusCode)
        {
            return await ReadPaymentProbeAsync(v2Response, ct);
        }

        return v2Response.StatusCode == HttpStatusCode.NotFound
            ? WhopPaymentProbe.NotFound
            : WhopPaymentProbe.Unavailable;
    }

    private async Task<HttpResponseMessage> SendPaymentGetAsync(string baseUrl, WhopSettings opts, string paymentId, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, Combine(baseUrl, $"payments/{Uri.EscapeDataString(paymentId)}"))
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + opts.ApiKey!.Trim());
        return await _http.SendAsync(message, ct);
    }

    private static async Task<WhopPaymentProbe> ReadPaymentProbeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement.TryGetProperty("data", out var data) ? data : doc.RootElement;
        var status = ReadString(root, "status");
        if (string.IsNullOrWhiteSpace(status))
        {
            return WhopPaymentProbe.Confirmed;
        }

        return status.Contains("paid", StringComparison.OrdinalIgnoreCase)
            || status.Contains("succeed", StringComparison.OrdinalIgnoreCase)
            || status.Contains("complete", StringComparison.OrdinalIgnoreCase)
            || status.Contains("valid", StringComparison.OrdinalIgnoreCase)
            ? WhopPaymentProbe.Confirmed
            : WhopPaymentProbe.NotConfirmed;
    }

    private static Uri Combine(string baseUrl, string path)
        => new(new Uri(EnsureTrailingSlash(baseUrl)), path);

    private static string EnsureTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

    private static bool TryGetHeader(IReadOnlyDictionary<string, string> headers, string name, out string value)
    {
        foreach (var (key, headerValue) in headers)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = headerValue;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static string? ReadString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Number => property.GetRawText(),
            _ => null,
        };
    }

    private static string? ReadNestedString(JsonElement element, string parent, string child)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(parent, out var nested) || nested.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return ReadString(nested, child);
    }

    private static string? ReadNestedString(JsonElement element, string level1, string level2, string level3)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(level1, out var n1) || n1.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return ReadNestedString(n1, level2, level3);
    }
}
