using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing.Gateways;

/// <summary>
/// Fawaterak adapter — secondary Global / Outside Egypt gateway.
/// Creates an invoice and returns an iframe/hosted URL. Fulfilment requires a
/// verified HASH callback; browser success/fail/pending redirects never mark paid.
/// </summary>
public sealed class FawaterakGateway : IPaymentGateway
{
    public string GatewayName => PaymentGatewayNames.Fawaterak;

    private static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "USD", "GBP", "EGP", "EUR", "AED", "SAR",
    };

    private readonly HttpClient _http;
    private readonly IOptions<BillingOptions> _billing;
    private readonly IRuntimeSettingsProvider _runtimeSettings;
    private readonly IFxRateService? _fx;
    private readonly ILogger<FawaterakGateway>? _logger;
    private readonly IPaymentReturnTokenService? _returnTokens;

    public FawaterakGateway(
        HttpClient http,
        IOptions<BillingOptions> billing,
        IRuntimeSettingsProvider runtimeSettings,
        IFxRateService? fx = null,
        ILogger<FawaterakGateway>? logger = null,
        IPaymentReturnTokenService? returnTokens = null)
    {
        _http = http;
        _billing = billing;
        _runtimeSettings = runtimeSettings;
        _fx = fx;
        _logger = logger;
        _returnTokens = returnTokens;
    }

    public async Task<PaymentIntentResult> CreatePaymentIntentAsync(CreatePaymentIntentRequest request, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Fawaterak;
        var billing = _billing.Value;

        if (IsV3Selected())
        {
            return await CreateV3PaymentIntentAsync(request, opts, ct);
        }

        if (string.IsNullOrWhiteSpace(opts.HashApiKey))
        {
            if (billing.AllowSandboxFallbacks)
            {
                var sandboxId = $"fawaterak_sandbox_{Guid.NewGuid():N}";
                return new PaymentIntentResult(
                    GatewayTransactionId: sandboxId,
                    ClientSecret: sandboxId,
                    Status: "open",
                    CheckoutUrl: $"{billing.CheckoutBaseUrl?.TrimEnd('/')}/sandbox/fawaterak?ref={request.ProductId}");
            }

            throw new InvalidOperationException("Fawaterak is not configured and sandbox fallbacks are disabled.");
        }

        var quoteId = request.ProductId ?? Guid.NewGuid().ToString("N");
        var (amountValue, currency) = await ResolveChargeCurrencyAsync(request, ct);
        var amount = amountValue.ToString("F2", CultureInfo.InvariantCulture);
        var payload = new Dictionary<string, object?>
        {
            ["cartTotal"] = amount,
            ["currency"] = currency,
            ["invoice_number"] = quoteId,
            ["customer"] = new Dictionary<string, string>
            {
                ["first_name"] = "Learner",
                ["last_name"] = request.UserId.Length > 24 ? request.UserId[..24] : request.UserId,
                ["email"] = request.Metadata is not null && request.Metadata.TryGetValue("email", out var email) && !string.IsNullOrWhiteSpace(email)
                    ? email
                    : "noreply@oetwithdrhesham.co.uk",
                ["phone"] = "0000000000",
                ["address"] = "NA",
            },
            ["redirectionUrls"] = new Dictionary<string, string?>
            {
                ["successUrl"] = BuildLearnerReturnUrl(request.SuccessUrl ?? opts.SuccessUrl, "success", quoteId, IssueReturnToken(quoteId)),
                ["failUrl"] = BuildLearnerReturnUrl(request.CancelUrl ?? opts.FailUrl, "cancelled", quoteId, IssueReturnToken(quoteId)),
                ["pendingUrl"] = BuildLearnerReturnUrl(request.SuccessUrl ?? opts.PendingUrl ?? opts.SuccessUrl, "pending", quoteId, IssueReturnToken(quoteId)),
            },
            ["cartItems"] = new object[]
            {
                new Dictionary<string, string>
                {
                    ["name"] = string.IsNullOrWhiteSpace(request.Description) ? "OET With Dr Hesham" : request.Description,
                    ["price"] = amount,
                    ["quantity"] = "1",
                },
            },
            ["payLoad"] = quoteId,
        };
        if (!string.IsNullOrWhiteSpace(opts.ProviderKey))
        {
            payload["vendorKey"] = opts.ProviderKey;
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, Combine(opts.ApiBaseUrl, "api/v2/invoiceInitPay"))
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + opts.HashApiKey.Trim());
        message.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");

        using var response = await _http.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger?.LogWarning("Fawaterak invoiceInitPay failed with HTTP {Status}", (int)response.StatusCode);
            throw new PaymentGatewayApiException(
                GatewayName,
                (int)response.StatusCode,
                $"Fawaterak invoiceInitPay failed: {(int)response.StatusCode} {Truncate(body, 400)}");
        }

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = doc.RootElement;
        if (root.TryGetProperty("status", out var statusEl))
        {
            var status = statusEl.ValueKind == JsonValueKind.String ? statusEl.GetString() : statusEl.GetRawText();
            if (!string.IsNullOrWhiteSpace(status)
                && status.IndexOf("success", StringComparison.OrdinalIgnoreCase) < 0
                && !string.Equals(status, "true", StringComparison.OrdinalIgnoreCase)
                && status != "200")
            {
                throw new PaymentGatewayApiException(
                    GatewayName,
                    (int)response.StatusCode,
                    $"Fawaterak invoiceInitPay rejected: {Truncate(body, 400)}");
            }
        }
        var data = root.TryGetProperty("data", out var nested) ? nested : root;
        var invoiceId = ReadString(data, "invoice_id")
            ?? ReadString(data, "invoiceId")
            ?? throw new InvalidOperationException("Fawaterak response missing invoice_id.");
        var invoiceKey = ReadString(data, "invoice_key") ?? ReadString(data, "invoiceKey") ?? invoiceId;
        var paymentData = data.TryGetProperty("payment_data", out var pd) ? pd : data;
        var iframeUrl = ReadString(paymentData, "iframeURL")
            ?? ReadString(paymentData, "iframeUrl")
            ?? ReadString(paymentData, "iframe")
            ?? ReadString(paymentData, "redirectTo")
            ?? ReadString(paymentData, "payment_url")
            ?? ReadString(data, "url");
        if (string.IsNullOrWhiteSpace(iframeUrl))
        {
            iframeUrl = $"{opts.ApiBaseUrl.TrimEnd('/')}/invoice/{Uri.EscapeDataString(invoiceKey)}";
        }

        return new PaymentIntentResult(
            GatewayTransactionId: invoiceId,
            ClientSecret: invoiceKey,
            Status: "open",
            CheckoutUrl: iframeUrl);
    }

    public async Task<WebhookProcessResult> HandleWebhookAsync(string payload, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Fawaterak;
        if (string.IsNullOrWhiteSpace(opts.HashApiKey))
        {
            return new WebhookProcessResult("fawaterak_unconfigured", "signature_missing", false, "Fawaterak HASH key is not configured");
        }

        Dictionary<string, string> fields;
        try
        {
            fields = FlattenPayload(payload);
        }
        catch (JsonException)
        {
            return new WebhookProcessResult("fawaterak_bad_payload", "payload_invalid", false, "Callback payload was not valid JSON");
        }

        // API v3 callbacks carry transaction_key / transaction_id; v2 invoice callbacks carry invoice_id / invoice_key.
        if (First(fields, "transaction_key", "transactionKey") is not null)
        {
            return await HandleV3WebhookAsync(fields, opts, ct);
        }

        var invoiceId = First(fields, "invoice_id", "invoiceId", "invoiceid") ?? string.Empty;
        var invoiceKey = First(fields, "invoice_key", "invoiceKey", "invoicekey") ?? string.Empty;
        var paymentMethod = First(fields, "payment_method", "paymentMethod") ?? string.Empty;
        var providedHash = First(fields, "hashKey", "hash_key", "hash", "hmac") ?? string.Empty;
        var statusRaw = First(fields, "invoice_status", "payment_status", "status") ?? string.Empty;
        var paidFlag = First(fields, "paid") ?? string.Empty;
        var referenceId = First(fields, "referenceId", "reference_id") ?? string.Empty;
        var quoteId = NormalizeQuotePayload(First(fields, "payLoad", "payload", "pay_load", "order_id", "quote_id"));

        // Official "paid" callbacks sign InvoiceId/InvoiceKey/PaymentMethod; the
        // Fawry/Aman/Masary cancel callback signs referenceId/PaymentMethod instead.
        var verified = PaymentCallbackHmac.FawaterakHashMatches(opts.HashApiKey, invoiceId, invoiceKey, paymentMethod, providedHash)
            || (!string.IsNullOrWhiteSpace(referenceId)
                && PaymentCallbackHmac.FawaterakCancelHashMatches(opts.HashApiKey, referenceId, paymentMethod, providedHash));
        if (!verified)
        {
            return new WebhookProcessResult("fawaterak_bad_sig", "signature_invalid", false, "HASH mismatch");
        }

        // Strict terminal-status classification. "UNPAID" must never match "paid".
        var succeeded = statusRaw.Equals("paid", StringComparison.OrdinalIgnoreCase)
            || statusRaw.Equals("success", StringComparison.OrdinalIgnoreCase)
            || paidFlag is "1" or "true";
        var failed = statusRaw.Equals("expired", StringComparison.OrdinalIgnoreCase)
            || statusRaw.Equals("cancelled", StringComparison.OrdinalIgnoreCase)
            || statusRaw.Equals("canceled", StringComparison.OrdinalIgnoreCase)
            || statusRaw.Equals("failed", StringComparison.OrdinalIgnoreCase);

        // The signature covers the invoice id, key and payment method but not the status, so a paid claim is confirmed with Fawaterak itself
        // (the same server-to-server lookup the reconciliation uses). Fawaterak saying "not paid" keeps the order pending, and the poll or the
        // sweep completes it once it is. If Fawaterak cannot be reached the signed claim is kept (as before) and the state is recorded.
        var apiVerification = "skipped";
        if (succeeded && !string.IsNullOrWhiteSpace(invoiceId))
        {
            var provider = await GetInvoiceStatusAsync(invoiceId, ct);
            if (provider is null)
            {
                apiVerification = "unavailable";
            }
            else if (provider.Paid)
            {
                apiVerification = "confirmed";
            }
            else
            {
                apiVerification = "not_paid";
                succeeded = false;
            }
        }

        var eventId = string.IsNullOrWhiteSpace(invoiceId) ? $"fawaterak-{Guid.NewGuid():N}" : invoiceId;
        return new WebhookProcessResult(
            EventId: eventId,
            EventType: succeeded ? "payment.succeeded" : failed ? "payment.failed" : "payment.pending",
            Processed: true,
            Error: null,
            GatewayTransactionId: string.IsNullOrWhiteSpace(invoiceId) ? quoteId : invoiceId,
            NormalizedStatus: succeeded ? "completed" : failed ? "failed" : "pending",
            SafePayloadJson: JsonSerializer.Serialize(new
            {
                invoiceId,
                quoteId,
                paymentMethod,
                status = statusRaw,
                apiVerification,
            }),
            EventCategory: PaymentWebhookCategories.Payment,
            GatewayObjectId: invoiceId);
    }

    /// <summary>
    /// Provider-side invoice status used to reconcile missed callbacks. <see cref="Amount"/> and <see cref="Currency"/> are what
    /// Fawaterak's own record says it collected, when that record carries them; a paid claim is only granted when they equal the
    /// amount we quoted.
    /// </summary>
    public sealed record FawaterakInvoiceStatus(
        string InvoiceId,
        bool Paid,
        string? PaidAt,
        string? RawStatus,
        decimal? Amount = null,
        string? Currency = null);

    /// <summary>
    /// Server-to-server invoice lookup (GET /api/v2/getInvoiceData/{id}). Returns null
    /// when the provider cannot be reached or the response is unusable — callers must
    /// treat null as "unknown", never as "unpaid".
    /// </summary>
    public async Task<FawaterakInvoiceStatus?> GetInvoiceStatusAsync(string invoiceId, CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Fawaterak;
        if (string.IsNullOrWhiteSpace(opts.HashApiKey) || string.IsNullOrWhiteSpace(invoiceId))
        {
            return null;
        }

        // v2 invoice ids are purely numeric. A v3 intent_key is an opaque string (staging keys look like "mxeal7b6hozn5y66aq",
        // not a UUID), so anything that is not all digits is looked up on v3.
        if (!IsV2InvoiceId(invoiceId))
        {
            return await GetV3TransactionStatusAsync(invoiceId, opts, ct);
        }

        if (!Tunables.BillingFawaterakV2LookupEnabled.Value)
        {
            return null;
        }

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, Combine(opts.ApiBaseUrl, $"api/v2/getInvoiceData/{Uri.EscapeDataString(invoiceId)}"))
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + opts.HashApiKey.Trim());
            message.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
            message.Headers.TryAddWithoutValidation("Accept", "application/json");
            // Fawaterak validates the presence of a Content-Type even on its
            // GET lookup endpoint (see 90-day 400 "content-type field is
            // required"). Content-Type is a content header, so it must be set
            // through the (empty) content, not the request headers.
            var emptyContent = new ByteArrayContent(Array.Empty<byte>());
            emptyContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            message.Content = emptyContent;

            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger?.LogWarning("Fawaterak getInvoiceData {InvoiceId} failed with HTTP {Status}: {Body}", invoiceId, (int)response.StatusCode, body);
                return null;
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return ReadV2InvoiceStatus(invoiceId, data);
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            _logger?.LogWarning(ex, "Fawaterak getInvoiceData verification failed for invoice {InvoiceId}", invoiceId);
            return null;
        }
    }

    /// <summary>
    /// Reads one v2 <c>getInvoiceData</c> body: paid flag, paid time, and the total/currency Fawaterak says it collected.
    /// Internal so the paid-claim amount guard can be unit-tested against the provider's real response shape.
    /// </summary>
    internal static FawaterakInvoiceStatus? ReadV2InvoiceStatus(string invoiceId, JsonElement data)
    {
        var paidRaw = ReadString(data, "paid");
        var status = ReadString(data, "invoice_status")
            ?? ReadString(data, "payment_status")
            ?? ReadString(data, "status");
        var paidAt = ReadString(data, "paid_at");
        var paid = paidRaw is "1" or "true"
            || (status?.Equals("paid", StringComparison.OrdinalIgnoreCase) ?? false);

        var amount = ReadDecimal(data, "total")
            ?? ReadDecimal(data, "cartTotal")
            ?? ReadDecimal(data, "invoice_total")
            ?? ReadDecimal(data, "amount");
        var currency = ReadString(data, "currency") ?? ReadString(data, "invoice_currency");
        if (data.TryGetProperty("financial_breakdown", out var breakdown) && breakdown.ValueKind == JsonValueKind.Object)
        {
            amount ??= ReadDecimal(breakdown, "original_amount");
            currency ??= ReadString(breakdown, "original_currency");
        }

        return new FawaterakInvoiceStatus(
            invoiceId,
            paid,
            paidAt,
            status,
            amount,
            string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant());
    }

    // ───────────────────────── API v3 (OAuth client credentials) ─────────────────────────
    // Contract: https://app.fawaterak.com/documentation/llms-full.txt. Sandbox host is chosen by the admin-saved v3 base URL.

    internal static bool IsV2InvoiceId(string id) => id.Length > 0 && id.All(char.IsAsciiDigit);

    /// <summary>The API-version tunable, read the same way for checkout and refunds.</summary>
    private static bool IsV3Selected()
        => string.Equals(Tunables.BillingFawaterakApiVersion.Value, "v3", StringComparison.OrdinalIgnoreCase);

    /// <summary>Hosts a v3 base URL, checkout address or credential request may use. The two spellings are not interchangeable.</summary>
    private static readonly string[] AllowedV3Hosts = { "app.fawaterak.com", "app.fawaterk.com", "staging.fawaterk.com" };

    internal static bool IsAllowedV3Host(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && AllowedV3Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);

    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static (string Key, string Token, DateTimeOffset ExpiresAt)? _token;

    private async Task<string> GetAccessTokenAsync(FawaterakSettings opts, bool forceRefresh, CancellationToken ct)
    {
        if (!IsAllowedV3Host(opts.V3ApiBaseUrl))
        {
            throw new PaymentGatewayApiException(GatewayName, 0, "Fawaterak v3 base URL is not an approved Fawaterk host; credentials were not sent.");
        }

        var cacheKey = $"{opts.V3ApiBaseUrl}|{opts.V3ClientId}";
        if (!forceRefresh && _token is { } cached && cached.Key == cacheKey && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
        {
            return cached.Token;
        }

        await TokenLock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _token is { } again && again.Key == cacheKey && again.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
            {
                return again.Token;
            }

            using var message = new HttpRequestMessage(HttpMethod.Post, Combine(opts.V3ApiBaseUrl, "oauth/token"))
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
                Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string?>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = opts.V3ClientId,
                    ["client_secret"] = opts.V3ClientSecret,
                }), Encoding.UTF8, "application/json"),
            };
            message.Headers.TryAddWithoutValidation("Accept", "application/json");
            message.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger?.LogWarning("Fawaterak v3 oauth/token failed with HTTP {Status}", (int)response.StatusCode);
                throw new PaymentGatewayApiException(GatewayName, (int)response.StatusCode, $"Fawaterak v3 sign-in failed: {(int)response.StatusCode}");
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var token = ReadString(doc.RootElement, "access_token");
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new PaymentGatewayApiException(GatewayName, (int)response.StatusCode, "Fawaterak v3 sign-in returned no access token.");
            }

            var lifetime = doc.RootElement.TryGetProperty("expires_in", out var exp) && exp.TryGetInt64(out var seconds) ? seconds : 3600;
            // Never trust a very long lifetime: refresh at least daily so a revoked client is noticed.
            var expiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Min(lifetime, 86_400));
            _token = (cacheKey, token, expiresAt);
            return token;
        }
        finally
        {
            TokenLock.Release();
        }
    }

    /// <summary>Authenticated v3 call; refreshes the token once on 401.</summary>
    private async Task<(HttpStatusCode Status, string Body)> SendV3Async(
        FawaterakSettings opts, HttpMethod method, string path, object? payload, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await GetAccessTokenAsync(opts, forceRefresh: attempt > 0, ct);
            using var message = new HttpRequestMessage(method, Combine(opts.V3ApiBaseUrl, path))
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            message.Headers.TryAddWithoutValidation("Accept", "application/json");
            message.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
            if (payload is not null)
            {
                message.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            }

            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                continue;
            }

            return (response.StatusCode, body);
        }

        return (HttpStatusCode.Unauthorized, string.Empty);
    }

    private async Task<PaymentIntentResult> CreateV3PaymentIntentAsync(CreatePaymentIntentRequest request, FawaterakSettings opts, CancellationToken ct)
    {
        if (!opts.IsV3Configured || string.IsNullOrWhiteSpace(opts.HashApiKey))
        {
            throw new InvalidOperationException("Fawaterak API v3 is selected but its client id, client secret or webhook (HASH) key is not saved.");
        }

        var quoteId = request.ProductId ?? Guid.NewGuid().ToString("N");
        var (amountValue, currency) = await ResolveChargeCurrencyAsync(request, ct);
        var amount = amountValue.ToString("F2", CultureInfo.InvariantCulture);
        var email = request.Metadata is not null && request.Metadata.TryGetValue("email", out var e) && !string.IsNullOrWhiteSpace(e)
            ? e
            : "noreply@oetwithdrhesham.co.uk";
        var payload = new Dictionary<string, object?>
        {
            ["cartTotal"] = amountValue,
            ["currency"] = currency,
            ["customer"] = new Dictionary<string, string>
            {
                ["first_name"] = "Learner",
                ["last_name"] = request.UserId.Length > 24 ? request.UserId[..24] : request.UserId,
                ["email"] = email,
                ["phone"] = "0000000000",
                ["address"] = "NA",
            },
            ["cartItems"] = new object[]
            {
                new Dictionary<string, object>
                {
                    ["name"] = string.IsNullOrWhiteSpace(request.Description) ? "OET With Dr Hesham" : request.Description,
                    ["price"] = amountValue,
                    ["quantity"] = 1,
                },
            },
            // Our own expected amount travels with the transaction; the paid claim is later compared with it (fail closed).
            ["pay_load"] = new Dictionary<string, string>
            {
                ["quote_id"] = quoteId,
                ["amount"] = amount,
                ["currency"] = currency,
            },
            ["redirectionUrls"] = new Dictionary<string, string?>
            {
                ["successUrl"] = BuildLearnerReturnUrl(request.SuccessUrl ?? opts.SuccessUrl, "success", quoteId, IssueReturnToken(quoteId)),
                ["failUrl"] = BuildLearnerReturnUrl(request.CancelUrl ?? opts.FailUrl, "cancelled", quoteId, IssueReturnToken(quoteId)),
                ["pendingUrl"] = BuildLearnerReturnUrl(request.SuccessUrl ?? opts.PendingUrl ?? opts.SuccessUrl, "pending", quoteId, IssueReturnToken(quoteId)),
                ["backUrl"] = BuildLearnerReturnUrl(request.CancelUrl ?? opts.FailUrl, "cancelled", quoteId, IssueReturnToken(quoteId)),
            },
        };

        var (status, body) = await SendV3Async(opts, HttpMethod.Post, "api/v3/createTransaction", payload, ct);
        if ((int)status is < 200 or >= 300)
        {
            _logger?.LogWarning("Fawaterak v3 createTransaction failed with HTTP {Status}", (int)status);
            throw new PaymentGatewayApiException(GatewayName, (int)status, $"Fawaterak createTransaction failed: {(int)status} {Truncate(body, 400)}");
        }

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var data = doc.RootElement.TryGetProperty("data", out var nested) ? nested : doc.RootElement;
        var intentKey = ReadString(data, "intent_key")
            ?? throw new PaymentGatewayApiException(GatewayName, (int)status, "Fawaterak createTransaction response missing intent_key.");
        // Hosted checkout returns data.url (or short_url); a card method answered with payment_data.redirectTo in provider tests.
        var paymentData = data.TryGetProperty("payment_data", out var pdata) ? pdata : default;
        var url = ReadString(data, "url")
            ?? ReadString(data, "short_url")
            ?? ReadString(paymentData, "redirectTo")
            ?? ReadString(paymentData, "iframeURL");
        if (string.IsNullOrWhiteSpace(url) || !IsAllowedV3CheckoutUrl(url))
        {
            // Fail clearly. Never create a second intent for the same order from here.
            _logger?.LogWarning("Fawaterak v3 createTransaction {IntentKey} returned no usable HTTPS checkout address", intentKey);
            throw new PaymentGatewayApiException(GatewayName, (int)status, "Fawaterak createTransaction returned no usable checkout address.");
        }

        return new PaymentIntentResult(GatewayTransactionId: intentKey, ClientSecret: intentKey, Status: "open", CheckoutUrl: url);
    }

    private static bool IsAllowedV3CheckoutUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && (uri.Host.EndsWith(".fawaterak.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.EndsWith(".fawaterk.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("fawaterk.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.Equals("fawaterak.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Confirms a v3 transaction with Fawaterak and checks the paid total against the amount we asked for.</summary>
    private async Task<FawaterakInvoiceStatus?> GetV3TransactionStatusAsync(string intentKey, FawaterakSettings opts, CancellationToken ct)
    {
        if (!opts.IsV3Configured)
        {
            return null;
        }

        try
        {
            var (status, body) = await SendV3Async(opts, HttpMethod.Post, "api/v3/getTransactionData", new { intent_key = intentKey }, ct);
            if ((int)status is < 200 or >= 300)
            {
                _logger?.LogWarning("Fawaterak v3 getTransactionData {IntentKey} failed with HTTP {Status}", intentKey, (int)status);
                return null;
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var statusText = ReadString(data, "status_text");
            var paidRaw = ReadString(data, "paid");
            var paid = paidRaw is "1" or "true" || (statusText?.Equals("paid", StringComparison.OrdinalIgnoreCase) ?? false);
            var paidAt = ReadString(data, "paid_at");
            if (!paid)
            {
                return new FawaterakInvoiceStatus(intentKey, false, paidAt, statusText);
            }

            // Fail closed: the paid claim must equal the amount and currency we put in pay_load at creation.
            var expected = ReadExpectedPayLoad(data);
            if (expected is null)
            {
                _logger?.LogWarning("Fawaterak v3 transaction {IntentKey} paid but carries no expected amount; not granting.", intentKey);
                return new FawaterakInvoiceStatus(intentKey, false, paidAt, "amount_unverifiable");
            }

            var reportedAmount = ReadDecimal(data, "total");
            var reportedCurrency = ReadString(data, "currency");
            var matches = AmountMatches(expected.Value, reportedAmount, reportedCurrency);
            if (!matches && data.TryGetProperty("financial_breakdown", out var fb) && fb.ValueKind == JsonValueKind.Object)
            {
                reportedAmount = ReadDecimal(fb, "original_amount") ?? reportedAmount;
                reportedCurrency = ReadString(fb, "original_currency") ?? reportedCurrency;
                matches = AmountMatches(expected.Value, reportedAmount, reportedCurrency);
            }

            if (!matches)
            {
                _logger?.LogWarning("Fawaterak v3 transaction {IntentKey} paid total does not match the amount charged; not granting.", intentKey);
                return new FawaterakInvoiceStatus(intentKey, false, paidAt, "amount_mismatch", reportedAmount, NormalizeCurrency(reportedCurrency));
            }

            return new FawaterakInvoiceStatus(intentKey, true, paidAt, statusText, reportedAmount, NormalizeCurrency(reportedCurrency));
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException or TaskCanceledException or PaymentGatewayApiException)
        {
            _logger?.LogWarning(ex, "Fawaterak v3 getTransactionData verification failed for {IntentKey}", intentKey);
            return null;
        }
    }

    private static (decimal Amount, string Currency)? ReadExpectedPayLoad(JsonElement data)
    {
        if (!data.TryGetProperty("pay_load", out var raw))
        {
            return null;
        }

        var element = raw;
        JsonDocument? owned = null;
        try
        {
            if (raw.ValueKind == JsonValueKind.String)
            {
                var text = raw.GetString();
                if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('{'))
                {
                    return null;
                }

                owned = JsonDocument.Parse(text);
                element = owned.RootElement;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var amount = ReadDecimal(element, "amount");
            var currency = ReadString(element, "currency");
            return amount is null || string.IsNullOrWhiteSpace(currency) ? null : (amount.Value, currency.Trim().ToUpperInvariant());
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            owned?.Dispose();
        }
    }

    private static bool AmountMatches((decimal Amount, string Currency) expected, decimal? total, string? currency)
        => total is not null
           && !string.IsNullOrWhiteSpace(currency)
           && decimal.Round(total.Value, 2) == decimal.Round(expected.Amount, 2)
           && string.Equals(currency.Trim(), expected.Currency, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeCurrency(string? currency)
        => string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant();

    private static decimal? ReadAmount(IReadOnlyDictionary<string, string> fields, params string[] keys)
    {
        var raw = First(fields, keys);
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        var raw = ReadString(element, name);
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private async Task<WebhookProcessResult> HandleV3WebhookAsync(Dictionary<string, string> fields, FawaterakSettings opts, CancellationToken ct)
    {
        var transactionKey = First(fields, "transaction_key", "transactionKey") ?? string.Empty;
        var transactionId = First(fields, "transaction_id", "transactionId") ?? string.Empty;
        // A v3-shaped payload can still describe a v2-created invoice: Fawaterak sends the invoice id alongside its transaction key.
        var invoiceId = First(fields, "invoice_id", "invoiceId") ?? string.Empty;
        var paymentMethod = First(fields, "payment_method", "paymentMethod") ?? string.Empty;
        var statusRaw = First(fields, "status") ?? string.Empty;
        var quoteId = NormalizeQuotePayload(First(fields, "pay_load", "payLoad", "payload"));
        var paidHash = First(fields, "transactionHashKey") ?? string.Empty;
        var otherHash = First(fields, "hashKey", "hash_key") ?? string.Empty;
        var referenceId = First(fields, "referenceId", "reference_id") ?? string.Empty;

        var signed = PaymentCallbackHmac.FawaterakV3HashMatches(opts.HashApiKey!, transactionId, transactionKey, paymentMethod, paidHash.Length > 0 ? paidHash : otherHash)
            || (otherHash.Length > 0 && referenceId.Length > 0
                && PaymentCallbackHmac.FawaterakCancelHashMatches(opts.HashApiKey!, referenceId, First(fields, "paymentMethod", "payment_method") ?? string.Empty, otherHash));
        if (!signed)
        {
            return new WebhookProcessResult("fawaterak_bad_sig", "signature_invalid", false, "HASH mismatch");
        }

        // Only a paid-webhook signature (transactionHashKey) can claim payment; failed/cancel webhooks use hashKey.
        var claimsPaid = paidHash.Length > 0 && statusRaw.Equals("paid", StringComparison.OrdinalIgnoreCase);
        // By status only: another callback that carries hashKey (a pending one, say) is not a failure. Fawaterak sends
        // exactly CANCELED or EXPIRED, and "failed"; a cancel callback with no status is recognised by its referenceId.
        var failed = !claimsPaid
            && (statusRaw.Equals("expired", StringComparison.OrdinalIgnoreCase)
                || statusRaw.Equals("cancelled", StringComparison.OrdinalIgnoreCase)
                || statusRaw.Equals("canceled", StringComparison.OrdinalIgnoreCase)
                || statusRaw.Equals("failed", StringComparison.OrdinalIgnoreCase)
                || (statusRaw.Length == 0 && otherHash.Length > 0 && referenceId.Length > 0));

        var succeeded = claimsPaid;
        var apiVerification = "skipped";
        var settledGatewayId = transactionKey;
        decimal? verifiedAmount = null;
        string? verifiedCurrency = null;
        if (claimsPaid)
        {
            // The v3 record resolves a v3 transaction. A v2-created invoice's key is a v2 invoice key, not a v3 intent_key, so
            // that lookup finds nothing; the payload names the v2 invoice, so that record is read as the fallback. Neither path
            // ever grants on the signature alone (it carries no amount we can trust).
            var provider = await GetV3TransactionStatusAsync(transactionKey, opts, ct);
            var needsInvoiceFallback = provider is not { Paid: true }
                && provider?.RawStatus is not ("amount_mismatch" or "amount_unverifiable");
            var invoice = needsInvoiceFallback && IsV2InvoiceId(invoiceId)
                ? await GetInvoiceStatusAsync(invoiceId, ct)
                : null;

            var verdict = ClassifyPaidClaim(
                transactionKey,
                invoiceId,
                ReadAmount(fields, "paidAmount", "paid_amount"),
                First(fields, "paidCurrency", "paid_currency"),
                provider,
                invoice);
            succeeded = verdict.Grant;
            apiVerification = verdict.ApiVerification;
            settledGatewayId = verdict.SettledGatewayId;
            verifiedAmount = verdict.VerifiedAmount;
            verifiedCurrency = verdict.VerifiedCurrency;
        }

        // Event id carries the status so a pending event can never shadow the later paid event of the same transaction. A
        // settlement confirmed from the v2 invoice record is its own event: the earlier delivery of the same paid claim was
        // stored as pending under the plain id, and without the suffix a replay could never settle it.
        var statusKey = claimsPaid ? "paid" : failed ? "failed" : string.IsNullOrWhiteSpace(statusRaw) ? "pending" : statusRaw.ToLowerInvariant();
        var eventId = $"fawaterak-v3-{(string.IsNullOrWhiteSpace(transactionId) ? transactionKey : transactionId)}-{statusKey}";
        if (apiVerification == "confirmed_v2_invoice")
        {
            eventId += "-v2invoice";
        }

        return new WebhookProcessResult(
            EventId: eventId,
            EventType: succeeded ? "payment.succeeded" : failed ? "payment.failed" : "payment.pending",
            Processed: true,
            Error: null,
            // A v2 invoice settlement is recorded under the v2 invoice id, which is the id the v2 checkout stored on the
            // payment transaction; the v3 transaction key would not resolve that order.
            GatewayTransactionId: settledGatewayId,
            NormalizedStatus: succeeded ? "completed" : failed ? "failed" : "pending",
            SafePayloadJson: JsonSerializer.Serialize(new
            {
                transactionKey,
                transactionId,
                invoiceId,
                quoteId,
                paymentMethod,
                status = statusRaw,
                apiVerification,
                verifiedPaidAmount = verifiedAmount,
                verifiedPaidCurrency = verifiedCurrency,
                api = "v3",
            }),
            EventCategory: PaymentWebhookCategories.Payment,
            GatewayObjectId: settledGatewayId);
    }

    /// <summary>What a signed paid claim turned out to be, after the v3 lookup and the v2 invoice fallback.</summary>
    internal sealed record PaidClaimVerdict(
        bool Grant,
        string ApiVerification,
        string SettledGatewayId,
        decimal? VerifiedAmount,
        string? VerifiedCurrency);

    /// <summary>
    /// Decides a signed v3-shaped paid claim from the two provider records. The v3 record is authoritative when it resolves the
    /// transaction. When it cannot (a v2-created invoice) or says the order is not paid, the v2 invoice record decides, and the
    /// claim is granted only when that record says paid AND the amount and currency Fawaterak collected equal the ones the
    /// webhook claims. An explicit v3 amount conflict never falls back, and an unverifiable amount never grants.
    /// </summary>
    internal static PaidClaimVerdict ClassifyPaidClaim(
        string transactionKey,
        string invoiceIdFromPayload,
        decimal? claimedAmount,
        string? claimedCurrency,
        FawaterakInvoiceStatus? v3Provider,
        FawaterakInvoiceStatus? v2Invoice)
    {
        if (v3Provider is { Paid: true })
        {
            return new PaidClaimVerdict(true, "confirmed", transactionKey, v3Provider.Amount, v3Provider.Currency);
        }

        if (v3Provider?.RawStatus is not ("amount_mismatch" or "amount_unverifiable") && v2Invoice is { Paid: true })
        {
            if (!IsV2InvoiceId(invoiceIdFromPayload)
                || v2Invoice.Amount is null
                || string.IsNullOrWhiteSpace(v2Invoice.Currency)
                || claimedAmount is null
                || string.IsNullOrWhiteSpace(claimedCurrency))
            {
                return new PaidClaimVerdict(false, "amount_unverifiable", transactionKey, null, null);
            }

            if (!AmountMatches((v2Invoice.Amount.Value, v2Invoice.Currency!), claimedAmount.Value, claimedCurrency))
            {
                return new PaidClaimVerdict(false, "amount_mismatch", transactionKey, null, null);
            }

            return new PaidClaimVerdict(true, "confirmed_v2_invoice", v2Invoice.InvoiceId, v2Invoice.Amount, v2Invoice.Currency);
        }

        var reason = v3Provider?.RawStatus is "amount_mismatch" or "amount_unverifiable"
            ? v3Provider.RawStatus!
            : v3Provider is null ? "unavailable" : "not_paid";
        return new PaidClaimVerdict(false, reason, transactionKey, null, null);
    }

    public async Task<RefundResult> ProcessRefundAsync(string transactionId, decimal amount, string currency, string reason, string idempotencyKey, CancellationToken ct)
    {
        if (IsV3Selected())
        {
            return await ProcessV3RefundAsync(transactionId, amount, currency, reason, idempotencyKey, ct);
        }

        // API v2 keeps its old behaviour: refunds are issued from the Fawaterak dashboard.
        if (_billing.Value.AllowSandboxFallbacks)
        {
            return new RefundResult($"fawaterak_refund_sandbox_{Guid.NewGuid():N}", "succeeded", amount);
        }

        throw new InvalidOperationException("Fawaterak refunds are processed from the Fawaterak dashboard.");
    }

    // ───────────────────────── API v3 refunds (POST /api/v3/refund/create) ─────────────────────────
    // The gateway transaction id we store is the v3 intent key, but a refund addresses the numeric
    // integration transaction id, so the intent is resolved with getTransactionData first. Nothing is
    // submitted until Fawaterak's own record of the transaction matches the amount and currency we
    // charged, and a submitted refund is only reported as money returned when its own record says so.

    /// <summary>The reason strings POST /api/v3/refund/refundReasons returns; anything else is rejected.</summary>
    private static readonly string[] V3RefundReasons =
    {
        "Product not available", "Customer changed their mind", "Incorrect product delivered", "Other",
    };

    private async Task<RefundResult> ProcessV3RefundAsync(
        string transactionId,
        decimal amount,
        string currency,
        string reason,
        string idempotencyKey,
        CancellationToken ct)
    {
        var opts = (await _runtimeSettings.GetAsync(ct)).Fawaterak;
        if (!opts.IsV3Configured)
        {
            throw new InvalidOperationException("Fawaterak API v3 is selected but its client id or secret is not saved; no refund was sent.");
        }

        var (status, body) = await SendV3Async(opts, HttpMethod.Post, "api/v3/getTransactionData", new { intent_key = transactionId }, ct);
        if ((int)status is < 200 or >= 300)
        {
            throw new PaymentGatewayApiException(GatewayName, (int)status, $"Fawaterak refund could not read the v3 transaction: {(int)status} {Truncate(body, 300)}");
        }

        long transactionRef;
        decimal chargedAmount;
        string chargedCurrency;
        using (var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body))
        {
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                throw new PaymentGatewayApiException(GatewayName, (int)status, "Fawaterak refund could not read the v3 transaction: the response carried no transaction record.");
            }

            if (!long.TryParse(ReadString(data, "transaction_id"), NumberStyles.None, CultureInfo.InvariantCulture, out transactionRef) || transactionRef <= 0)
            {
                throw new PaymentGatewayApiException(GatewayName, (int)status, "Fawaterak refund could not read the v3 transaction id; refund it from the Fawaterak dashboard.");
            }

            // original_amount / original_currency is what the customer was charged; total / currency is the settlement view.
            var breakdown = data.TryGetProperty("financial_breakdown", out var fb) && fb.ValueKind == JsonValueKind.Object ? fb : default;
            chargedAmount = (breakdown.ValueKind == JsonValueKind.Object ? ReadDecimal(breakdown, "original_amount") : null)
                ?? ReadDecimal(data, "total")
                ?? 0m;
            chargedCurrency = (breakdown.ValueKind == JsonValueKind.Object ? ReadString(breakdown, "original_currency") : null)
                ?? ReadString(data, "currency")
                ?? string.Empty;
        }

        var wantedCurrency = (currency ?? string.Empty).Trim().ToUpperInvariant();
        if (amount <= 0
            || amount > chargedAmount
            || !string.Equals(chargedCurrency.Trim(), wantedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Fawaterak recorded this transaction as {chargedAmount} {chargedCurrency} and the refund asks for {amount} {wantedCurrency}; refund it from the Fawaterak dashboard.");
        }

        var payload = new Dictionary<string, object?>
        {
            ["refund_type"] = "3", // integration transaction: the kind createTransaction makes
            ["refund_id"] = transactionRef,
            ["reason"] = MapV3RefundReason(reason),
            ["refundable_amount"] = amount,
            ["comment"] = Truncate($"OET refund {idempotencyKey}: {reason}".Trim(), 200),
        };
        var (createStatus, createBody) = await SendV3Async(opts, HttpMethod.Post, "api/v3/refund/create", payload, ct);
        if ((int)createStatus is < 200 or >= 300)
        {
            // A retry after a lost response is refused by Fawaterak itself (the balance is already refunded),
            // so the admin sees the provider's reason instead of a silent second refund.
            _logger?.LogWarning("Fawaterak v3 refund for transaction {TransactionRef} failed with HTTP {Status}: {Body}", transactionRef, (int)createStatus, createBody);
            throw new PaymentGatewayApiException(GatewayName, (int)createStatus, $"Fawaterak refund was rejected: {(int)createStatus} {Truncate(createBody, 300)}");
        }

        // A submitted refund may still be waiting for approval: read its own record before calling it returned.
        var confirmed = await FindV3RefundAsync(opts, transactionRef, amount, ct);
        var refundId = confirmed?.Id.ToString(CultureInfo.InvariantCulture) ?? $"v3-transaction-{transactionRef}";
        return new RefundResult(refundId, confirmed is not null && IsV3RefundSettled(confirmed.Value.Status) ? "succeeded" : "pending", amount);
    }

    /// <summary>The refund API accepts only its own reason strings; the admin's own words travel in the comment.</summary>
    private static string MapV3RefundReason(string? reason)
        => V3RefundReasons.FirstOrDefault(allowed => string.Equals(allowed, reason?.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? "Other";

    /// <summary>Fail closed: only a status Fawaterak reports as finished counts as money returned.</summary>
    private static bool IsV3RefundSettled(string? status)
        => status is not null
           && (status.Equals("success", StringComparison.OrdinalIgnoreCase)
               || status.Equals("succeeded", StringComparison.OrdinalIgnoreCase)
               || status.Equals("approved", StringComparison.OrdinalIgnoreCase)
               || status.Equals("completed", StringComparison.OrdinalIgnoreCase)
               || status.Equals("refunded", StringComparison.OrdinalIgnoreCase));

    /// <summary>Fawaterak's newest refund record for this transaction and amount, or null when it cannot be read.</summary>
    private async Task<(long Id, string? Status)?> FindV3RefundAsync(FawaterakSettings opts, long transactionRef, decimal amount, CancellationToken ct)
    {
        try
        {
            var (status, body) = await SendV3Async(opts, HttpMethod.Post, "api/v3/refund/index", new { }, ct);
            if ((int)status is < 200 or >= 300)
            {
                _logger?.LogWarning("Fawaterak v3 refund list failed with HTTP {Status}", (int)status);
                return null;
            }

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (!doc.RootElement.TryGetProperty("data", out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var wantedId = transactionRef.ToString(CultureInfo.InvariantCulture);
            (long Id, string? Status)? found = null;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object
                    || !long.TryParse(ReadString(row, "id"), NumberStyles.None, CultureInfo.InvariantCulture, out var refundId)
                    || !string.Equals(ReadString(row, "refundable_id"), wantedId, StringComparison.Ordinal))
                {
                    continue;
                }

                var refundableAmount = ReadDecimal(row, "refundable_amount");
                if (refundableAmount is null || decimal.Round(refundableAmount.Value, 2) != decimal.Round(amount, 2))
                {
                    continue;
                }

                found = (refundId, ReadString(row, "status")); // the list is newest first
            }

            return found;
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or InvalidOperationException or TaskCanceledException or PaymentGatewayApiException)
        {
            _logger?.LogWarning(ex, "Fawaterak v3 refund list failed for transaction {TransactionRef}", transactionRef);
            return null;
        }
    }

    private static Dictionary<string, string> FlattenPayload(string payload)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(payload))
        {
            return fields;
        }

        using var doc = JsonDocument.Parse(payload);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return fields;
        }

        foreach (var property in doc.RootElement.EnumerateObject())
        {
            fields[property.Name] = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? string.Empty
                : property.Value.GetRawText().Trim('"');
        }

        return fields;
    }

    private static string? First(IReadOnlyDictionary<string, string> fields, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// Fawaterak echoes <c>payLoad</c> back as a string, a JSON object, or null.
    /// Extract our quote id from any of those shapes; null when unusable.
    /// </summary>
    private static string? NormalizeQuotePayload(string? raw)
    {
        var candidate = raw?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(candidate) || candidate == "null")
        {
            return null;
        }

        if (candidate.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(candidate);
                var root = doc.RootElement;
                foreach (var key in new[] { "quote_id", "quoteId", "merchant_reference", "value", "payLoad", "payload" })
                {
                    if (root.ValueKind == JsonValueKind.Object
                        && root.TryGetProperty(key, out var property)
                        && property.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(property.GetString()))
                    {
                        return property.GetString();
                    }
                }
            }
            catch (JsonException)
            {
                return null;
            }

            return null;
        }

        return candidate;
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
                $"Fawaterak does not accept {currency} and FX conversion is unavailable.");
        }

        var converted = decimal.Round(await _fx.ConvertAsync(amount, currency, "USD", ct), 2, MidpointRounding.AwayFromZero);
        if (converted <= 0)
        {
            throw new PaymentGatewayApiException(
                GatewayName,
                422,
                $"Fawaterak FX conversion produced an invalid {currency}->USD amount.");
        }

        return (converted, "USD");
    }

    private static string? StripStripeSessionPlaceholder(string? url)
        => url?.Replace("{CHECKOUT_SESSION_ID}", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// A short-lived token for the return page: the payer's browser may have no learner session, so the page cannot read the
    /// order through the signed-in endpoint. The token resolves exactly one quote and is only accepted by the public status
    /// read for that quote.
    /// </summary>
    private string? IssueReturnToken(string quoteId)
        => _returnTokens?.Issue(quoteId);

    /// <summary>
    /// Fawaterak must land on payment-return with a pollable quote/session.
    /// Browser redirects never mark paid; they only carry lookup ids.
    /// </summary>
    internal static string BuildLearnerReturnUrl(string? candidate, string status, string quoteId, string? returnToken = null)
    {
        var cleaned = StripStripeSessionPlaceholder(candidate)?.Trim();
        var builder = TryCreateUriBuilder(cleaned) ?? new UriBuilder("https://app.oetwithdrhesham.co.uk/billing/payment-return");
        builder.Path = "/billing/payment-return";

        var existing = QueryHelpers.ParseQuery(builder.Query);
        var next = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in existing)
        {
            if (string.Equals(pair.Key, "session", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "session_id", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "status", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "gateway", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "quote", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "quoteId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Key, "prt", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = pair.Value.ToString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                next[pair.Key] = value;
            }
        }

        next["status"] = status;
        next["gateway"] = PaymentGatewayNames.Fawaterak;
        next["quote"] = quoteId;
        next["session"] = quoteId;
        if (!string.IsNullOrWhiteSpace(returnToken))
        {
            next["prt"] = returnToken;
        }
        builder.Query = string.Empty;
        return QueryHelpers.AddQueryString(builder.Uri.GetLeftPart(UriPartial.Path), next);
    }

    private static UriBuilder? TryCreateUriBuilder(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        if (Uri.TryCreate(candidate, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeHttp))
        {
            return new UriBuilder(absolute);
        }

        if (candidate.StartsWith('/') && !candidate.StartsWith("//") &&
            Uri.TryCreate("https://app.oetwithdrhesham.co.uk" + candidate, UriKind.Absolute, out var relative))
        {
            return new UriBuilder(relative);
        }

        return null;
    }

    private static Uri Combine(string baseUrl, string path)
        => new(new Uri(EnsureTrailingSlash(baseUrl)), path);

    private static string EnsureTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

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
}
