using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Domain.Billing;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Billing.Gateways;
using OetLearner.Api.Services.Settings;
using Microsoft.Extensions.Options;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Wave B4 — admin-only billing surface. Mounted at <c>/v1/admin/billing</c>
/// with finance / ops scopes. Provides:
/// <list type="bullet">
///   <item>Revenue / MRR / churn / LTV roll-ups (read-only).</item>
///   <item>Refund issuance + list (RefundService-backed).</item>
///   <item>Product + coupon CRUD against the local DB. The Stripe side is
///         reconciled separately by the StripeProductSeeder CLI — these
///         endpoints intentionally do not push to Stripe.</item>
///   <item>Stripe Tax registration list/create.</item>
/// </list>
/// </summary>
public static class AdminBillingEndpoints
{
    public static IEndpointRouteBuilder MapAdminBillingEndpoints(this IEndpointRouteBuilder app)
    {
        var billing = app.MapGroup("/v1/admin/billing").RequireAuthorization("AdminBillingRead");

        // Analytics
        billing.MapGet("/analytics", GetAnalytics);
        billing.MapGet("/revenue", GetRevenue);
        billing.MapGet("/mrr", GetMrr);
        billing.MapGet("/churn", GetChurn);
        billing.MapGet("/ltv", GetLtv);

        // Unified contribution view (F-132)
        // Revenue versus AI cost on one cash-basis window, with the cost legs
        // the schema cannot compute (payment fees, support cost, refund fees)
        // reported as null with reasons rather than fabricated zeros.
        billing.MapGet("/contribution", GetContribution);

        // Refunds
        // Mounted directly at /v1/admin/refunds per the §10 contract; reads
        // require AdminBillingRead, writes require AdminBillingRefundWrite.
        var refunds = app.MapGroup("/v1/admin/refunds");
        refunds.MapGet("/", ListRefunds).RequireAuthorization("AdminBillingRead");
        refunds.MapPost("/", IssueRefund).WithAdminWrite("AdminBillingRefundWrite");

        // Stripe Tax registrations
        var tax = billing.MapGroup("/stripe-tax/registrations");
        tax.MapGet("/", ListTaxRegistrations);
        tax.MapPost("/", CreateTaxRegistration).WithAdminWrite("AdminBillingCatalogWrite");

        billing.MapGet("/payment-gateways", ListPaymentGateways);
        // Registered before the {name} route so "layout" is never read as a gateway name.
        billing.MapPut("/payment-gateways/layout", SavePaymentGatewayLayout).WithAdminWrite("AdminBillingCatalogWrite");
        billing.MapPatch("/payment-gateways/{name}", UpdatePaymentGateway).WithAdminWrite("AdminBillingCatalogWrite");
        billing.MapPost("/payment-gateways/{name}/ping", PingPaymentGateway).WithAdminWrite("AdminBillingCatalogWrite");
        // Owner-requested carve-out (2026-10-25): on-demand proof that gateway priority only changes order/default and
        // never the payment categories. Writes nothing, calls no provider, never runs on a schedule or in CI.
        billing.MapPost("/checkout-self-check", async (ICheckoutSelfCheck selfCheck, CancellationToken ct)
            => Results.Ok(await selfCheck.RunAsync(ct))).WithAdminWrite("AdminBillingCatalogWrite");
        // apply=false (default) is a read-only audit; apply=true PATCHes GBP plans only.
        billing.MapPost("/payment-gateways/whop/adaptive-pricing", DisableWhopAdaptivePricing).WithAdminWrite("AdminBillingCatalogWrite");
        // Owner order 9 Dec 2026 (docs/BILLING.md section 19): corrects ONE order that a gateway other than the recorded one confirmed.
        // The gateway comes from the stored verified payment event, never from the caller. apply=false (default) writes nothing.
        billing.MapPost("/orders/{quoteId}/correct-gateway", async (string quoteId, bool? apply, ClaimsPrincipal user, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.CorrectGatewayOfRecordAsync(
                quoteId,
                apply == true,
                user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated admin id is required."),
                user.FindFirstValue(ClaimTypes.Name) ?? "Admin",
                ct))).WithAdminWrite("AdminBillingRefundWrite");

        // Read-only audit behind the same rule: which completed orders a different gateway confirmed. Writes nothing.
        billing.MapGet("/orders/gateway-scan", async (LearnerService service, CancellationToken ct)
            => Results.Ok(await service.ScanGatewayOfRecordAsync(ct)));

        return app;
    }

    private static async Task<IResult> DisableWhopAdaptivePricing(
        IRuntimeSettingsProvider runtimeSettings,
        IHttpClientFactory httpFactory,
        LearnerDbContext db,
        CancellationToken ct,
        bool apply = false)
    {
        var whop = (await runtimeSettings.GetAsync(ct)).Whop;
        if (string.IsNullOrWhiteSpace(whop.ApiKey))
        {
            return Results.Ok(new { ok = false, reason = "not_configured" });
        }

        // Plans our checkout minted: the plan id is stored as providerIntentId on each Whop transaction.
        var metadata = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Gateway == PaymentGatewayNames.Whop)
            .Select(t => t.MetadataJson)
            .ToListAsync(ct);
        var websitePlanIds = metadata
            .Select(json => JsonSupport.Deserialize<Dictionary<string, object?>>(json, [])
                .TryGetValue("providerIntentId", out var id) ? id?.ToString() : null)
            .Where(id => id is not null && id.StartsWith("plan_", StringComparison.Ordinal))
            .Select(id => id!)
            .ToHashSet(StringComparer.Ordinal);

        var client = httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(60);
        var accountId = whop.CompanyId;
        if (string.IsNullOrWhiteSpace(accountId) && websitePlanIds.Count > 0)
        {
            // CompanyId isn't configured: read the owning account off one of our own plans.
            using var req = new HttpRequestMessage(HttpMethod.Get, CombineUrl(whop.ApiBaseUrl, $"plans/{Uri.EscapeDataString(websitePlanIds.First())}"));
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + whop.ApiKey.Trim());
            using var resp = await client.SendAsync(req, ct);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            accountId = doc.RootElement.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.Object
                && account.TryGetProperty("id", out var accId) ? accId.GetString() : null;
        }
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return Results.Ok(new { ok = false, reason = "company_id_unknown" });
        }

        var result = await WhopPlanAdaptivePricing.RunAsync(
            client, whop.ApiBaseUrl, whop.ApiKey, accountId, websitePlanIds, apply, ct);
        return Results.Ok(new { ok = result.Failures.Count == 0, websitePlanIdsKnown = websitePlanIds.Count, result });
    }

    private static async Task<IResult> ListPaymentGateways(IPaymentGatewayCatalog catalog, CancellationToken ct)
        => Results.Ok(await catalog.ListAdminAsync(ct));

    private static async Task<IResult> SavePaymentGatewayLayout(
        AdminPaymentGatewayLayoutRequest request,
        IPaymentGatewayCatalog catalog,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        try
        {
            var saved = await catalog.SaveLayoutAsync(
                request,
                user.FindFirstValue(ClaimTypes.NameIdentifier),
                user.FindFirstValue(ClaimTypes.Name) ?? user.FindFirstValue(ClaimTypes.Email),
                ct);
            return Results.Ok(saved);
        }
        catch (KeyNotFoundException ex)
        {
            return new ApiErrorResult(404, "unknown_gateway", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new ApiErrorResult(400, "invalid_gateway_layout", ex.Message);
        }
    }

    private static async Task<IResult> UpdatePaymentGateway(
        string name,
        AdminPaymentGatewayUpdateRequest request,
        IPaymentGatewayCatalog catalog,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        try
        {
            var updated = await catalog.UpdateAsync(
                name,
                request,
                user.FindFirstValue(ClaimTypes.NameIdentifier),
                ct);
            return Results.Ok(updated);
        }
        catch (KeyNotFoundException)
        {
            return new ApiErrorResult(404, "unknown_gateway", $"Unknown payment gateway '{name}'.");
        }
    }

    private static async Task<IResult> PingPaymentGateway(
        string name,
        IRuntimeSettingsProvider runtimeSettings,
        IHttpClientFactory httpFactory,
        IPaymentGatewayProvider gateways,
        CancellationToken ct)
    {
        var settings = await runtimeSettings.GetAsync(ct);
        var client = httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestVersion = System.Net.HttpVersion.Version11;
        client.DefaultVersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower;

        try
        {
            if (string.Equals(name, PaymentGatewayNames.Whop, StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(settings.Whop.ApiKey))
                {
                    return Results.Ok(new { ok = false, status = 0, reason = "not_configured" });
                }

                var plan = new Dictionary<string, object?>
                {
                    ["plan_type"] = "one_time",
                    ["currency"] = "usd",
                    ["initial_price"] = 1,
                    ["title"] = "OET ping",
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, CombineUrl(settings.Whop.ApiBaseUrl, "checkout_configurations"))
                {
                    Version = System.Net.HttpVersion.Version11,
                    VersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower,
                    Content = JsonContent.Create(new Dictionary<string, object?>
                    {
                        ["plan"] = plan,
                        ["metadata"] = new Dictionary<string, string> { ["ping"] = "true" },
                    }),
                };
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + settings.Whop.ApiKey.Trim());
                req.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
                using var resp = await client.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                var errorType = ReadJsonErrorType(body);
                var adapterUsd = await ProbeWhopAdapterAsync(gateways, 1m, "USD", ct);
                var adapterAud = await ProbeWhopAdapterAsync(gateways, 10m, "AUD", ct);
                return Results.Ok(new
                {
                    ok = resp.IsSuccessStatusCode && adapterUsd.Ok && adapterAud.Ok,
                    status = (int)resp.StatusCode,
                    reason = resp.IsSuccessStatusCode ? "ok" : (errorType ?? "upstream"),
                    keyLength = settings.Whop.ApiKey.Trim().Length,
                    hasCompanyId = !string.IsNullOrWhiteSpace(settings.Whop.CompanyId),
                    adapterUsdStatus = adapterUsd.Status,
                    adapterUsdReason = adapterUsd.Reason,
                    adapterAudStatus = adapterAud.Status,
                    adapterAudReason = adapterAud.Reason,
                });
            }

            if (string.Equals(name, PaymentGatewayNames.Fawaterak, StringComparison.OrdinalIgnoreCase))
            {
                if (settings.Fawaterak.IsV3Configured)
                {
                    if (!OetLearner.Api.Services.Billing.Gateways.FawaterakGateway.IsAllowedV3Host(settings.Fawaterak.V3ApiBaseUrl))
                    {
                        return Results.Ok(new { ok = false, status = 0, reason = "v3_host_not_allowed", apiVersion = "v3", environment = "unknown" });
                    }

                    var v3Environment = new Uri(settings.Fawaterak.V3ApiBaseUrl).Host.StartsWith("staging.", StringComparison.OrdinalIgnoreCase) ? "sandbox" : "live";
                    // API v3 check: OAuth sign-in then the payment-method list (read only; creates no payment).
                    using var tokenReq = new HttpRequestMessage(HttpMethod.Post, CombineUrl(settings.Fawaterak.V3ApiBaseUrl, "oauth/token"))
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, string?>
                        {
                            ["grant_type"] = "client_credentials",
                            ["client_id"] = settings.Fawaterak.V3ClientId,
                            ["client_secret"] = settings.Fawaterak.V3ClientSecret,
                        }), System.Text.Encoding.UTF8, "application/json"),
                    };
                    tokenReq.Headers.TryAddWithoutValidation("Accept", "application/json");
                    using var tokenResp = await client.SendAsync(tokenReq, ct);
                    if (!tokenResp.IsSuccessStatusCode)
                    {
                        return Results.Ok(new { ok = false, status = (int)tokenResp.StatusCode, reason = "v3_sign_in_failed", apiVersion = "v3", environment = v3Environment });
                    }

                    using var tokenDoc = JsonDocument.Parse(await tokenResp.Content.ReadAsStringAsync(ct));
                    var accessToken = tokenDoc.RootElement.TryGetProperty("access_token", out var at) ? at.GetString() : null;
                    if (string.IsNullOrWhiteSpace(accessToken))
                    {
                        return Results.Ok(new { ok = false, status = (int)tokenResp.StatusCode, reason = "v3_no_token", apiVersion = "v3", environment = v3Environment });
                    }

                    using var listReq = new HttpRequestMessage(HttpMethod.Get, CombineUrl(settings.Fawaterak.V3ApiBaseUrl, "api/v3/getTrPaymentmethods"));
                    listReq.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
                    listReq.Headers.TryAddWithoutValidation("Accept", "application/json");
                    using var listResp = await client.SendAsync(listReq, ct);
                    return Results.Ok(new { ok = listResp.IsSuccessStatusCode, status = (int)listResp.StatusCode, reason = listResp.IsSuccessStatusCode ? "ok_v3" : "v3_upstream", apiVersion = "v3", environment = v3Environment });
                }

                if (string.IsNullOrWhiteSpace(settings.Fawaterak.HashApiKey))
                {
                    return Results.Ok(new { ok = false, status = 0, reason = "not_configured" });
                }

                using var req = new HttpRequestMessage(HttpMethod.Get, CombineUrl(settings.Fawaterak.ApiBaseUrl, "api/v2/getPaymentmethods"));
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + settings.Fawaterak.HashApiKey.Trim());
                req.Headers.TryAddWithoutValidation("User-Agent", "OetWithDrHesham/1.0");
                using var resp = await client.SendAsync(req, ct);
                return Results.Ok(new { ok = resp.IsSuccessStatusCode, status = (int)resp.StatusCode, reason = resp.IsSuccessStatusCode ? "ok" : "upstream" });
            }
        }
        catch (HttpRequestException)
        {
            return Results.Ok(new { ok = false, status = 0, reason = "unreachable" });
        }
        catch (TaskCanceledException)
        {
            return Results.Ok(new { ok = false, status = 0, reason = "timeout" });
        }

        return new ApiErrorResult(400, "unsupported_gateway", "Ping is available for Whop and Fawaterak.");
    }

    private static async Task<(bool Ok, int Status, string Reason)> ProbeWhopAdapterAsync(
        IPaymentGatewayProvider gateways,
        decimal amount,
        string currency,
        CancellationToken ct)
    {
        try
        {
            await gateways.GetGateway(PaymentGatewayNames.Whop).CreatePaymentIntentAsync(
                new CreatePaymentIntentRequest(
                    "ping-user",
                    amount,
                    currency,
                    "wallet_top_up",
                    "ping",
                    "OET ping",
                    null),
                ct);
            return (true, 200, "ok");
        }
        catch (PaymentGatewayApiException ex)
        {
            return (false, ex.UpstreamStatusCode, ex.UpstreamErrorType ?? "upstream");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not configured", StringComparison.OrdinalIgnoreCase))
        {
            return (false, 0, "not_configured");
        }
        catch (InvalidOperationException)
        {
            return (false, 0, "adapter");
        }
        catch (HttpRequestException)
        {
            return (false, 0, "unreachable");
        }
    }

    private static Uri CombineUrl(string baseUrl, string path)
        => new(new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"), path);

    private static string? ReadJsonErrorType(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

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

            if (root.TryGetProperty("code", out var rootCode) && rootCode.ValueKind == JsonValueKind.String)
            {
                return rootCode.GetString();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    // Analytics

    private static async Task<Ok<AdminBillingAnalyticsResponse>> GetAnalytics(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var fromTs = from ?? DateTimeOffset.UtcNow.AddDays(-30);
        var toTs = to ?? DateTimeOffset.UtcNow;
        if (toTs < fromTs)
        {
            (fromTs, toTs) = (toTs, fromTs);
        }

        // MRR and churn are the daily values BillingMetricsRollupWorker stored; LTV has no history, so it is today's figure.
        var fromDay = DateOnly.FromDateTime(fromTs.UtcDateTime);
        var toDay = DateOnly.FromDateTime(toTs.UtcDateTime);
        var stored = await db.BillingMetricDailies.AsNoTracking()
            .Where(m => m.Region == "GLOBAL" && (m.MetricCode == "mrr" || m.MetricCode == "churn_rate")
                        && m.MetricDate >= fromDay && m.MetricDate <= toDay)
            .OrderBy(m => m.MetricDate)
            .ToListAsync(ct);
        List<AdminBillingAnalyticsSeriesPoint> Series(string code) => stored
            .Where(m => m.MetricCode == code)
            .Select(m => new AdminBillingAnalyticsSeriesPoint(new DateTimeOffset(m.MetricDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), m.Value))
            .ToList();
        var ltv = (await GetLtv(null, db, ct)).Value!;

        return TypedResults.Ok(new AdminBillingAnalyticsResponse(
            Mrr: Series("mrr"),
            ChurnRate: Series("churn_rate"),
            Ltv: [new AdminBillingAnalyticsSeriesPoint(DateTimeOffset.UtcNow, ltv.AverageLtv)],
            // ponytail: amounts are summed across currencies without conversion; convert here and in the rollup if more than one is sold.
            Currency: "mixed",
            Available: true));
    }

    private static async Task<Ok<RevenueResponse>> GetRevenue(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        LearnerDbContext db,
        OetLearner.Api.Services.Billing.IFxRateService fx,
        CancellationToken ct)
    {
        var fromTs = from ?? DateTimeOffset.UtcNow.AddDays(-30);
        var toTs = to ?? DateTimeOffset.UtcNow;
        if (toTs < fromTs)
        {
            (fromTs, toTs) = (toTs, fromTs);
        }

        var grossQuery = db.PaymentTransactions
            .Where(p => p.CreatedAt >= fromTs && p.CreatedAt <= toTs
                        && (p.Status == "completed" || p.Status == "refunded"));
        var refundedQuery = db.PaymentTransactions
            .Where(p => p.CreatedAt >= fromTs && p.CreatedAt <= toTs && p.Status == "refunded");

        var gross = await OetLearner.Api.Services.Billing.RevenueTotals.SumInGbpAsync(grossQuery, fx, null, ct);
        var refunded = await OetLearner.Api.Services.Billing.RevenueTotals.SumInGbpAsync(refundedQuery, fx, null, ct);
        var net = gross - refunded;

        // BillingEvent ledger sum for "revenue"-typed events; used for parity
        // checks against the metrics rollup.
        var ledger = await db.BillingEvents
            .Where(e => e.OccurredAt >= fromTs && e.OccurredAt <= toTs
                        && (e.EventType == "payment_completed" || e.EventType == "subscription_payment_completed"))
            .CountAsync(ct);

        return TypedResults.Ok(new RevenueResponse(
            fromTs, toTs, gross, refunded, net, ledger));
    }

    /// <summary>
    /// F-132 — the unified revenue-versus-cost contribution view. Read-only;
    /// the aggregation itself lives in <see cref="IBillingContributionService"/>
    /// because the honest part is the conversion and the nulls, not the routes.
    /// </summary>
    private static async Task<Ok<BillingContributionResponse>> GetContribution(
        IBillingContributionService contribution,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken ct)
    {
        var fromTs = from ?? DateTimeOffset.UtcNow.AddDays(-30);
        var toTs = to ?? DateTimeOffset.UtcNow;
        if (toTs < fromTs)
        {
            (fromTs, toTs) = (toTs, fromTs);
        }

        return TypedResults.Ok(await contribution.GetContributionAsync(fromTs, toTs, ct));
    }

    private static async Task<Ok<MrrResponse>> GetMrr(
        LearnerDbContext db,
        CancellationToken ct)
    {
        // Sum monthly + annual subscriptions, normalised to monthly cents.
        // CustomerSubscription.StripePriceId carries the live price; we join
        // to BillingPrice so the rollup reflects the canonical USD amount.
        // Fall back to the legacy Subscription table when CustomerSubscription
        // rows are not yet populated (gradual roll-out from Wave A4).
        var customerSubMrr = await db.CustomerSubscriptions
            .Where(s => s.Status == "active" || s.Status == "trialing")
            .Join(db.BillingPrices.Where(p => p.IsActive),
                s => s.StripePriceId,
                p => p.StripePriceId,
                (s, p) => new { p.Amount, p.Interval })
            .ToListAsync(ct);

        decimal mrr = 0m;
        foreach (var row in customerSubMrr)
        {
            mrr += NormaliseToMonthly(row.Amount, row.Interval);
        }

        if (mrr == 0m)
        {
            // Legacy path — sum the original Subscription table while we still
            // run dual-write during Wave A4 → B4 migration.
            var legacy = await db.Subscriptions
                .Where(s => s.Status == SubscriptionStatus.Active)
                .Select(s => new { s.PriceAmount, s.Interval })
                .ToListAsync(ct);
            foreach (var row in legacy)
            {
                mrr += NormaliseToMonthly(row.PriceAmount, row.Interval);
            }
        }

        return TypedResults.Ok(new MrrResponse(
            MrrCents: (long)decimal.Round(mrr, 0),
            ArrCents: (long)decimal.Round(mrr * 12m, 0),
            ComputedAt: DateTimeOffset.UtcNow));
    }

    private static async Task<Ok<ChurnResponse>> GetChurn(
        [FromQuery] string? period,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var window = ParsePeriod(period, fallback: TimeSpan.FromDays(30));
        var windowStart = DateTimeOffset.UtcNow - window;

        var activeAtStart = await db.CustomerSubscriptions
            .Where(s => s.CreatedAt <= windowStart
                        && (s.CanceledAt == null || s.CanceledAt > windowStart))
            .CountAsync(ct);
        var canceledInWindow = await db.CustomerSubscriptions
            .Where(s => s.CanceledAt != null && s.CanceledAt >= windowStart)
            .CountAsync(ct);

        if (activeAtStart == 0 && canceledInWindow == 0)
        {
            // Fall back to legacy Subscriptions for the same window.
            activeAtStart = await db.Subscriptions
                .Where(s => s.StartedAt <= windowStart
                            && (s.Status == SubscriptionStatus.Active
                                || (s.Status == SubscriptionStatus.Cancelled && s.ChangedAt > windowStart)))
                .CountAsync(ct);
            canceledInWindow = await db.Subscriptions
                .Where(s => s.Status == SubscriptionStatus.Cancelled && s.ChangedAt >= windowStart)
                .CountAsync(ct);
        }

        var pct = activeAtStart == 0
            ? 0m
            : decimal.Round((decimal)canceledInWindow / activeAtStart * 100m, 4);
        return TypedResults.Ok(new ChurnResponse(window, activeAtStart, canceledInWindow, pct));
    }

    private static async Task<Ok<LtvResponse>> GetLtv(
        [FromQuery] string? segment,
        LearnerDbContext db,
        CancellationToken ct)
    {
        // Rough LTV: sum of all completed payments per user, then average.
        // Segment filter restricts to a transaction.ProductType slice.
        var payments = db.PaymentTransactions
            .Where(p => p.Status == "completed");
        if (!string.IsNullOrWhiteSpace(segment))
        {
            payments = payments.Where(p => p.ProductType == segment);
        }

        var perUser = await payments
            .GroupBy(p => p.LearnerUserId)
            .Select(g => g.Sum(p => (decimal?)p.Amount) ?? 0m)
            .ToListAsync(ct);

        if (perUser.Count == 0)
        {
            return TypedResults.Ok(new LtvResponse(segment, 0, 0m, 0m));
        }
        var avg = decimal.Round(perUser.Average(), 4);
        var total = perUser.Sum();
        return TypedResults.Ok(new LtvResponse(segment, perUser.Count, avg, total));
    }

    private static decimal NormaliseToMonthly(decimal amount, string? interval)
    {
        return (interval ?? string.Empty).ToLowerInvariant() switch
        {
            "year" or "annual" or "yearly" => amount / 12m,
            "week" or "weekly" => amount * 4.345m,
            "day" or "daily" => amount * 30m,
            // month, monthly, null, "one_time" — already monthly or excluded.
            _ => amount
        };
    }

    private static TimeSpan ParsePeriod(string? period, TimeSpan fallback)
    {
        if (string.IsNullOrWhiteSpace(period)) return fallback;
        var trimmed = period.Trim().ToLowerInvariant();
        var digits = new string(trimmed.TakeWhile(char.IsDigit).ToArray());
        if (digits.Length == 0 || !int.TryParse(digits, out var value)) return fallback;
        var unit = trimmed[digits.Length..];
        return unit switch
        {
            "d" or "day" or "days" => TimeSpan.FromDays(value),
            "w" or "wk" or "week" or "weeks" => TimeSpan.FromDays(value * 7),
            "m" or "mo" or "month" or "months" => TimeSpan.FromDays(value * 30),
            "h" or "hr" or "hour" or "hours" => TimeSpan.FromHours(value),
            _ => fallback
        };
    }

    // Refunds

    private static async Task<Results<Ok<RefundResponse>, ApiErrorResult>> IssueRefund(
        [FromBody] IssueRefundRequest request,
        RefundService refundService,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.CheckoutSessionId))
        {
            return new ApiErrorResult(400, "refund_checkout_session_required", "checkoutSessionId is required.");
        }
        if (request.AmountCents <= 0)
        {
            return new ApiErrorResult(400, "refund_amount_invalid", "amountCents must be positive.");
        }

        var amount = decimal.Divide(request.AmountCents, 100m);
        var idempotency = request.IdempotencyKey ?? $"admin-refund:{request.CheckoutSessionId}:{request.AmountCents}";

        try
        {
            var result = await refundService.IssueRefundAsync(new RefundRequest(
                PaymentTransactionId: request.CheckoutSessionId,
                Amount: amount,
                Reason: request.Reason ?? "requested_by_customer",
                IdempotencyKey: idempotency,
                AdminId: user.FindFirstValue(ClaimTypes.NameIdentifier),
                AdminName: user.FindFirstValue(ClaimTypes.Name),
                AdminNote: request.AdminNote), ct);
            return TypedResults.Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "refund_rejected", ApiErrorResult.SafeMessage(ex, "The refund could not be issued.")) { Exception = ex };
        }
    }

    private static async Task<Ok<IReadOnlyList<RefundSummary>>> ListRefunds(
        [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var query = db.OrderRefunds.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(r => r.Status == status);
        }
        if (from.HasValue)
        {
            var f = from.Value;
            query = query.Where(r => r.CreatedAt >= f);
        }
        if (to.HasValue)
        {
            var t = to.Value;
            query = query.Where(r => r.CreatedAt <= t);
        }

        var rows = await query
            .OrderByDescending(r => r.CreatedAt)
            .Take(500)
            .Select(r => new RefundSummary(
                r.Id,
                r.PaymentTransactionId,
                r.LearnerUserId,
                r.Gateway,
                r.Status,
                r.RefundType,
                r.Amount,
                r.Currency,
                r.Reason,
                r.RequestedByAdminId,
                r.CreatedAt))
            .ToListAsync(ct);
        return TypedResults.Ok<IReadOnlyList<RefundSummary>>(rows);
    }

    // Products

    private static AdminProductDto MapProduct(BillingProduct p) => new(
        p.Id,
        p.Code,
        p.Name,
        p.Description,
        p.ProductType,
        p.StripeProductId,
        p.IsActive,
        p.MetadataJson,
        p.Prices.Select(pr => new AdminPriceDto(
            pr.Id,
            pr.StripePriceId,
            pr.Currency,
            pr.Amount,
            pr.Interval,
            pr.IntervalCount,
            pr.Country,
            pr.IsActive)).ToList());

    // Coupons

    private static bool TryParseEnum<T>(string? value, T fallback, out T parsed) where T : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = fallback;
            return true;
        }
        if (Enum.TryParse<T>(value, ignoreCase: true, out var result))
        {
            parsed = result;
            return true;
        }
        parsed = fallback;
        return false;
    }

    private static AdminCouponDto MapCoupon(BillingCoupon c) => new(
        c.Id,
        c.Code,
        c.Name,
        c.Description,
        c.DiscountType.ToString(),
        c.DiscountValue,
        c.Currency,
        c.Status.ToString(),
        c.StartsAt,
        c.EndsAt,
        c.UsageLimitTotal,
        c.UsageLimitPerUser,
        c.RedemptionCount,
        c.IsStackable,
        c.CouponVariant);

    // Stripe Tax

    private static async Task<Results<Ok<TaxRegistrationListResponse>, ApiErrorResult>> ListTaxRegistrations(
        [FromQuery] string? status,
        IRuntimeSettingsProvider runtimeSettings,
        ILogger<TaxRegistrationsLogTag> logger,
        CancellationToken ct)
    {
        // Resolve the Stripe key from runtime settings (admin/DB override → env fallback)
        // so the admin tax surface works without an env var, consistent with the rest of
        // the Stripe integration.
        var key = (await runtimeSettings.GetAsync(ct)).Billing.StripeSecretKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            return TypedResults.Ok(new TaxRegistrationListResponse(new List<TaxRegistrationDto>(), "stripe_not_configured"));
        }

        try
        {
            Stripe.StripeConfiguration.ApiKey = key;
            var service = new Stripe.Tax.RegistrationService();
            var options = new Stripe.Tax.RegistrationListOptions { Limit = 100 };
            if (!string.IsNullOrWhiteSpace(status))
            {
                options.Status = status;
            }
            var page = await service.ListAsync(options, cancellationToken: ct);
            var rows = page.Data.Select(r => new TaxRegistrationDto(
                r.Id,
                r.Country,
                r.Status,
                ToOffset(r.ActiveFrom),
                ToOffset(r.ExpiresAt),
                r.Livemode)).ToList();
            return TypedResults.Ok(new TaxRegistrationListResponse(rows, "ok"));
        }
        catch (Stripe.StripeException ex)
        {
            logger.LogWarning(ex, "Stripe Tax list failed.");
            return new ApiErrorResult(502, "stripe_tax_list_failed", "Stripe Tax list failed.") { Exception = ex };
        }
    }

    private static async Task<Results<Created<TaxRegistrationDto>, ApiErrorResult, StatusCodeHttpResult>> CreateTaxRegistration(
        [FromBody] CreateTaxRegistrationRequest request,
        IOptions<BillingOptions> billingOptions,
        ILogger<TaxRegistrationsLogTag> logger,
        CancellationToken ct)
    {
        // Stripe.Tax.RegistrationCreateOptions requires "country_options" to be
        // populated with type-specific fields per jurisdiction. That payload
        // shape is country-dependent and routinely changes; until we wire up a
        // typed builder per (country, type), return 501 so the admin UI can
        // expose the surface without committing to a partial schema.
        //
        // TODO(B4-followup): wire country_options builders per the live
        // Stripe Tax schema (e.g. CountryOptionsUs.State, CountryOptionsGb,
        // etc.). Tracking via the same Wave B4 follow-up issue as the
        // Stripe.net SDK version bump.
        await Task.CompletedTask;
        _ = request;
        _ = billingOptions;
        _ = logger;
        return TypedResults.StatusCode(StatusCodes.Status501NotImplemented);
    }

    private sealed class TaxRegistrationsLogTag { }

    private static DateTimeOffset? ToOffset(object? source)
    {
        // Stripe.net surfaces these fields as either DateTime or DateTime?
        // depending on the SDK revision. Normalise both shapes here so the
        // endpoint compiles cleanly against a moving SDK target.
        switch (source)
        {
            case null: return null;
            case DateTime dt when dt == default: return null;
            case DateTime dt: return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);
            case DateTimeOffset dto: return dto;
            default: return null;
        }
    }

    // DTOs

    public sealed record RevenueResponse(
        DateTimeOffset From,
        DateTimeOffset To,
        decimal GrossAmount,
        decimal RefundedAmount,
        decimal NetAmount,
        int EventCount);

    public sealed record MrrResponse(long MrrCents, long ArrCents, DateTimeOffset ComputedAt);

    public sealed record ChurnResponse(TimeSpan Window, int ActiveAtStart, int CanceledInWindow, decimal ChurnPercent);

    public sealed record LtvResponse(string? Segment, int Cohort, decimal AverageLtv, decimal TotalLtv);

    public sealed record AdminBillingAnalyticsSeriesPoint(DateTimeOffset Date, decimal Value);

    public sealed record AdminBillingAnalyticsResponse(
        IReadOnlyList<AdminBillingAnalyticsSeriesPoint> Mrr,
        IReadOnlyList<AdminBillingAnalyticsSeriesPoint> ChurnRate,
        IReadOnlyList<AdminBillingAnalyticsSeriesPoint> Ltv,
        string Currency,
        bool Available);

    public sealed record IssueRefundRequest(
        string CheckoutSessionId,
        long AmountCents,
        string? Reason,
        string? AdminNote,
        string? IdempotencyKey);

    public sealed record RefundSummary(
        Guid Id,
        string PaymentTransactionId,
        string LearnerUserId,
        string Gateway,
        string Status,
        string RefundType,
        decimal Amount,
        string Currency,
        string? Reason,
        string? RequestedByAdminId,
        DateTimeOffset CreatedAt);

    public sealed record AdminProductDto(
        Guid Id,
        string Code,
        string Name,
        string? Description,
        string ProductType,
        string? StripeProductId,
        bool IsActive,
        string? MetadataJson,
        IReadOnlyList<AdminPriceDto> Prices);

    public sealed record AdminPriceDto(
        Guid Id,
        string? StripePriceId,
        string Currency,
        decimal Amount,
        string? Interval,
        int IntervalCount,
        string? Country,
        bool IsActive);

    public sealed record AdminCreateProductRequest(
        string Code,
        string Name,
        string? Description,
        string? ProductType,
        string? StripeProductId,
        string? MetadataJson,
        List<AdminCreatePriceRequest>? Prices);

    public sealed record AdminCreatePriceRequest(
        string Currency,
        decimal Amount,
        string? Interval,
        int? IntervalCount,
        string? Country,
        string? StripePriceId);

    public sealed record AdminPatchProductRequest(
        string? Name,
        string? Description,
        string? ProductType,
        string? StripeProductId,
        bool? IsActive,
        string? MetadataJson);

    public sealed record AdminCouponDto(
        string Id,
        string Code,
        string Name,
        string Description,
        string DiscountType,
        decimal DiscountValue,
        string Currency,
        string Status,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt,
        int? UsageLimitTotal,
        int? UsageLimitPerUser,
        int RedemptionCount,
        bool IsStackable,
        string CouponVariant);

    public sealed record AdminCreateCouponRequest(
        string Code,
        string? Name,
        string? Description,
        string? DiscountType,
        decimal DiscountValue,
        string? Currency,
        string? Status,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt,
        int? UsageLimitTotal,
        int? UsageLimitPerUser,
        decimal? MinimumSubtotal,
        string? ApplicablePlanCodesJson,
        string? ApplicableAddOnCodesJson,
        string? EligibleCountriesJson,
        string? VariantMetadataJson,
        string? CouponVariant,
        bool? IsStackable,
        bool? NewUsersOnly,
        bool? ExistingUsersOnly);

    public sealed record AdminPatchCouponRequest(
        string? Name,
        string? Description,
        string? DiscountType,
        decimal? DiscountValue,
        string? Currency,
        string? Status,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt,
        int? UsageLimitTotal,
        int? UsageLimitPerUser,
        decimal? MinimumSubtotal,
        string? ApplicablePlanCodesJson,
        string? ApplicableAddOnCodesJson,
        bool? IsStackable);

    public sealed record TaxRegistrationListResponse(IReadOnlyList<TaxRegistrationDto> Registrations, string Mode);

    public sealed record TaxRegistrationDto(
        string Id,
        string Country,
        string Status,
        DateTimeOffset? ActiveFrom,
        DateTimeOffset? ExpiresAt,
        bool Livemode);

    public sealed record CreateTaxRegistrationRequest(string Country, DateTimeOffset ActiveFrom, string Type);
}
