using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OetLearner.Api.Services.AiAssistant.Indexing;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AdsFunnel;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services;

/// <summary>
/// Ads sales funnel parts of the ONE order system (owner spec v1.2, docs/ADS-FUNNEL-2026-12-01.md): the order's source,
/// attribution and display currency, what each payment route really charges, and the activation gate ("activate only when the
/// payment is verified AND the account setup is complete").
/// </summary>
public partial class LearnerService
{
    private static readonly string[] AdsOrderSources = ["ads_page", "website", "app"];

    /// <summary>
    /// The attribution stamp just before the gateway redirect (closeout 11 Dec 2026): refreshes the Google Analytics ids and consent the browser
    /// holds NOW on the learner's own order, and keeps the campaign already stored. Only the learner's own quote that has not been paid yet.
    /// </summary>
    public async Task<bool> StampQuoteAttributionAsync(string userId, string quoteId, IReadOnlyDictionary<string, string?>? attribution, CancellationToken ct)
    {
        if (attribution is null || attribution.Count == 0) return false;
        var quote = await db.BillingQuotes.FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct);
        if (quote is null || quote.Status != BillingQuoteStatus.Created) return false;
        var merged = AdsAttribution.Merge(quote.AttributionJson, attribution);
        if (merged is null || string.Equals(merged, quote.AttributionJson, StringComparison.Ordinal)) return false;
        quote.AttributionJson = merged;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<BillingQuoteResponse> ApplyAdsQuoteContextAsync(
        string userId, BillingQuoteRequest request, BillingQuoteResponse response, CancellationToken ct)
    {
        var quote = await db.BillingQuotes.FirstOrDefaultAsync(q => q.Id == response.QuoteId && q.UserId == userId, ct);
        if (quote is null) return response;

        var changed = false;
        var source = (request.Source ?? string.Empty).Trim().ToLowerInvariant();
        if (AdsOrderSources.Contains(source, StringComparer.Ordinal) && quote.Source != source)
        {
            quote.Source = source;
            changed = true;
        }

        // Merged, never overwritten (closeout 11 Dec 2026): a later request without campaign keys must not erase the campaign already stored.
        if (request.Attribution is { Count: > 0 } && AdsAttribution.Merge(quote.AttributionJson, request.Attribution) is { } attributionJson
            && !string.Equals(attributionJson, quote.AttributionJson, StringComparison.Ordinal))
        {
            quote.AttributionJson = attributionJson;
            changed = true;
        }

        // The shown currency: the visitor's (validated) choice, else their supported country's currency, else the one stored on a
        // reused quote (recomputed, because a reused quote's total can change with a code).
        var requested = AdsCurrency.NormalizeDisplayCurrency(request.DisplayCurrency);
        if (requested is null && !string.IsNullOrWhiteSpace(request.Country)
            && AdsCurrency.CountryCurrencies().TryGetValue(request.Country.Trim(), out var countryCurrency))
        {
            requested = countryCurrency;
        }

        // Owner, 2 Dec 2026: an order from the ads page is priced, shown and paid in ONE currency, the visitor's own when a live
        // gateway charges it as-is, else USD (never GBP unless the visitor is in the UK). The order itself is converted, once.
        if (quote.Source == "ads_page" && quote.Status == BillingQuoteStatus.Created)
        {
            var chargeable = await AdsCurrency.ChargeableAsIsAsync(paymentGatewayCatalog, db, ct);
            var orderCurrency = requested is not null && chargeable.Contains(requested) ? requested : AdsCurrency.Usd;
            if (!string.Equals(orderCurrency, quote.Currency, StringComparison.OrdinalIgnoreCase))
            {
                await ConvertAdsQuoteAsync(quote, orderCurrency, ct);
            }
            quote.DisplayCurrency = null;
            quote.DisplayTotalAmount = null;
            quote.DisplayFxRate = null;
            await db.SaveChangesAsync(ct);
            return DeserializeQuoteResponse(quote) with { Display = null, Source = quote.Source };
        }

        var target = requested ?? quote.DisplayCurrency;
        if (target is not null)
        {
            var display = string.Equals(target, quote.Currency, StringComparison.OrdinalIgnoreCase)
                ? null
                : await ConvertForAdsDisplayAsync(quote.TotalAmount, quote.Currency, target, ct);
            quote.DisplayCurrency = display?.Currency;
            quote.DisplayTotalAmount = display?.Amount;
            quote.DisplayFxRate = display?.FxRate;
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }

        return response with
        {
            Display = quote.DisplayCurrency is not null && quote.DisplayTotalAmount is { } amount && quote.DisplayFxRate is { } rate
                ? new BillingQuoteDisplay(quote.DisplayCurrency, amount, rate)
                : null,
            Source = quote.Source,
        };
    }

    /// <summary>
    /// Re-prices a freshly built ads order in <paramref name="currency"/> with the SAME rate and round-up as the ads page cards
    /// (<see cref="IPayableAmountService.ConvertForDisplayAsync"/>), so the checkout shows exactly the card price. Each line is
    /// converted on its own and the totals are their sums; the catalogue amounts and rate are kept in the snapshot ("adsBase").
    /// A missing rate refuses the order instead of falling back to GBP.
    /// </summary>
    private async Task ConvertAdsQuoteAsync(BillingQuote quote, string currency, CancellationToken ct)
    {
        var payable = serviceProvider?.GetService<IPayableAmountService>()
            ?? throw ApiException.ServiceUnavailable("prices_unavailable", "Prices are being updated. Please try again in a moment.");
        var root = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(quote.SnapshotJson) ? "{}" : quote.SnapshotJson) as System.Text.Json.Nodes.JsonObject
            ?? new System.Text.Json.Nodes.JsonObject();
        if (root.ContainsKey("adsBase")) return;
        var from = quote.Currency;

        async Task<(decimal Amount, decimal Rate)> Convert(decimal amount, string? lineCurrency = null)
        {
            try
            {
                var price = await payable.ConvertForDisplayAsync(amount, string.IsNullOrWhiteSpace(lineCurrency) ? from : lineCurrency, currency, ct);
                return (price.Amount, price.FxRate);
            }
            catch (FxUnavailableException)
            {
                throw ApiException.ServiceUnavailable("prices_unavailable", "Prices are being updated. Please try again in a moment.");
            }
        }

        var items = JsonSupport.Deserialize<List<BillingQuoteLineItem>>(root["items"]?.ToJsonString() ?? "[]", []);
        var converted = new List<BillingQuoteLineItem>(items.Count);
        decimal subtotal = 0m, total = 0m, rate = 0m;
        foreach (var item in items)
        {
            var (amount, lineRate) = await Convert(item.Amount, item.Currency);
            rate = lineRate;
            decimal? pay = item.PayableAmount is { } p ? (await Convert(p, item.Currency)).Amount : null;
            decimal? off = pay is { } payValue ? Math.Max(0m, amount - payValue) : null;
            converted.Add(item with { Amount = amount, Currency = currency, PayableAmount = pay, DiscountAmount = off });
            subtotal += amount;
            total += pay ?? amount;
        }

        // A discount the lines do not carry (none today) is converted on the total, so nothing is lost.
        if (quote.DiscountAmount > 0m && items.All(i => i.PayableAmount is null))
        {
            total = (await Convert(quote.TotalAmount)).Amount;
        }
        if (items.Count == 0)
        {
            (subtotal, rate) = await Convert(quote.SubtotalAmount);
            total = (await Convert(quote.TotalAmount)).Amount;
        }
        total = Math.Min(total, subtotal);

        root["adsBase"] = new System.Text.Json.Nodes.JsonObject
        {
            ["currency"] = from,
            ["subtotal"] = quote.SubtotalAmount,
            ["discount"] = quote.DiscountAmount,
            ["total"] = quote.TotalAmount,
            ["fxRate"] = rate,
        };
        root["items"] = System.Text.Json.Nodes.JsonNode.Parse(JsonSupport.Serialize(converted));
        root["subtotal"] = subtotal;
        root["discount"] = subtotal - total;
        root["total"] = total;
        // A fixed-amount code is described in the catalogue currency; show what it takes off in the order currency instead.
        if (root["validation"] is System.Text.Json.Nodes.JsonObject validation
            && validation["couponOffer"] is System.Text.Json.Nodes.JsonValue offerValue
            && offerValue.TryGetValue<string>(out var offer)
            && offer.Contains(from, StringComparison.OrdinalIgnoreCase))
        {
            validation["couponOffer"] = $"{currency} {subtotal - total:0.##} off";
        }

        quote.Currency = currency;
        quote.SubtotalAmount = subtotal;
        quote.DiscountAmount = subtotal - total;
        quote.TotalAmount = total;
        quote.SnapshotJson = root.ToJsonString();

        // The code's reservation was written in the catalogue currency; the ledger later copies only the amount, so keep both in step.
        foreach (var redemption in await db.BillingCouponRedemptions.Where(r => r.QuoteId == quote.Id).ToListAsync(ct))
        {
            redemption.Currency = currency;
            redemption.DiscountAmount = subtotal - total;
        }
    }

    /// <summary>The display price in <paramref name="currency"/>; falls back to USD, and to nothing when no rate exists at all.</summary>
    private async Task<BillingQuoteDisplay?> ConvertForAdsDisplayAsync(decimal amount, string fromCurrency, string currency, CancellationToken ct)
    {
        var payable = serviceProvider?.GetService<IPayableAmountService>();
        if (payable is null) return null;
        var candidates = currency == AdsCurrency.Usd ? new[] { AdsCurrency.Usd } : new[] { currency, AdsCurrency.Usd };
        foreach (var candidate in candidates)
        {
            if (string.Equals(candidate, fromCurrency, StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var price = await payable.ConvertForDisplayAsync(amount, fromCurrency, candidate, ct);
                return new BillingQuoteDisplay(price.Currency, price.Amount, price.FxRate);
            }
            catch (FxUnavailableException)
            {
                // Try the next candidate (USD), then show the order currency only.
            }
        }

        return null;
    }

    /// <summary>
    /// GET /v1/billing/quote/{quoteId}/payable-options: what every live gateway and every active manual method really asks the
    /// customer to pay for this order (null = the order currency itself). Display only; the charge never changes here.
    /// </summary>
    public async Task<object> GetPayableOptionsAsync(string userId, string quoteId, CancellationToken ct)
    {
        var quote = await db.BillingQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && q.UserId == userId, ct)
            ?? throw ApiException.NotFound("billing_quote_not_found", "This order was not found.");

        var fx = serviceProvider?.GetService<IFxRateService>();
        var easyKashToEgp = runtimeSettings is not null && (await runtimeSettings.GetAsync(ct)).EasyKash.ConvertToEgp;

        var gatewayNames = new List<string>();
        if (paymentGatewayCatalog is not null)
        {
            foreach (var region in new[] { PaymentGatewayRegions.Global, PaymentGatewayRegions.Egypt })
            {
                foreach (var method in await paymentGatewayCatalog.ListLearnerMethodsAsync(region, ct))
                {
                    if (!gatewayNames.Contains(method.Name, StringComparer.OrdinalIgnoreCase)) gatewayNames.Add(method.Name);
                }
            }
        }

        // Every gateway and every active manual method is offered on every order (owner, 2 Dec 2026, final payment fixes). A route that
        // is paid in another currency carries its exact amount, LOCKED on the order (ads orders), so this page, the instructions, the
        // receipt and the e-mails state one figure. rateUnavailable = the route needs a conversion and no live rate exists right now.
        var isAds = quote.Source == "ads_page";
        var payableService = serviceProvider?.GetService<IPayableAmountService>();

        var gateways = new List<object>();
        foreach (var name in gatewayNames)
        {
            object? payableView = null;
            var rateUnavailable = false;
            try
            {
                if (isAds && payableService is not null)
                {
                    if (await payableService.ForGatewayAsync(quote.TotalAmount, quote.Currency, name, ct, quote.Id) is { } locked)
                    {
                        payableView = new { amount = locked.Amount, currency = locked.Currency, fxRate = locked.FxRate };
                    }
                }
                else if (fx is not null
                    && await GatewayPayable.ComputeAsync(fx, name, quote.TotalAmount, quote.Currency, easyKashToEgp, ct) is { } charge)
                {
                    payableView = new { amount = charge.Amount, currency = charge.Currency, fxRate = charge.FxRate };
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                rateUnavailable = true;
                logger?.LogWarning(ex, "Payable amount for gateway {Gateway} could not be computed for order {QuoteId}.", name, quote.Id);
            }
            gateways.Add(new { gateway = name, payable = payableView, chargesAsIs = GatewayPayable.ChargesAsIs(name, quote.Currency), rateUnavailable });
        }

        var manualMethods = new List<object>();
        var methods = await db.PaymentMethodConfigs.AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.DisplayOrder)
            .Select(m => m.Key)
            .ToListAsync(ct);
        foreach (var key in methods)
        {
            object? payableView = null;
            var rateUnavailable = false;
            if (payableService is not null)
            {
                try
                {
                    if (await payableService.ForManualMethodAsync(quote.TotalAmount, quote.Currency, key, ct, quote.Id) is { } payable)
                    {
                        payableView = new { amount = payable.Amount, currency = payable.Currency, fxRate = payable.FxRate };
                    }
                }
                catch (FxUnavailableException ex)
                {
                    rateUnavailable = true;
                    logger?.LogWarning(ex, "Payable amount for manual method {Method} could not be computed for order {QuoteId}.", key, quote.Id);
                }
            }
            manualMethods.Add(new { method = key, payable = payableView, rateUnavailable });
        }

        return new
        {
            quoteId = quote.Id,
            currency = quote.Currency,
            total = quote.TotalAmount,
            display = quote.DisplayCurrency is not null && quote.DisplayTotalAmount is { } amount && quote.DisplayFxRate is { } rate
                ? new { currency = quote.DisplayCurrency, amount, fxRate = rate }
                : null,
            gateways,
            manualMethods,
        };
    }

    /// <summary>Stores what the gateway really charges when it converts the order currency. Best effort: never blocks a checkout.</summary>
    private async Task StampGatewayPayableAsync(PaymentTransaction transaction, string gateway, CancellationToken ct)
    {
        var fx = serviceProvider?.GetService<IFxRateService>();
        if (fx is null) return;
        try
        {
            var easyKashToEgp = runtimeSettings is not null && (await runtimeSettings.GetAsync(ct)).EasyKash.ConvertToEgp;
            var charge = await GatewayPayable.ComputeAsync(fx, gateway, transaction.Amount, transaction.Currency, easyKashToEgp, ct);
            transaction.PayableAmount = charge?.Amount;
            transaction.PayableCurrency = charge?.Currency;
            transaction.FxRate = charge?.FxRate;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            logger?.LogWarning(ex, "Payable amount for gateway {Gateway} was not stored for transaction {TransactionId}.", gateway, transaction.GatewayTransactionId);
        }
    }

    /// <summary>
    /// The activation gate. True (and nothing granted) when the order's learner is an ads-checkout account whose registration is
    /// not finished: the order is marked held, the customer is emailed a secure link to finish registration, and the caller's
    /// completed transaction keeps the payment recorded. <see cref="ActivateHeldOrdersAsync"/> releases it.
    /// </summary>
    private async Task<bool> HoldForAccountSetupIfPendingAsync(
        PaymentTransaction transaction, BillingQuote quote, string courseName, DateTimeOffset now, CancellationToken ct)
    {
        var setupPending = await db.LearnerRegistrationProfiles.AsNoTracking()
            .AnyAsync(p => p.LearnerUserId == transaction.LearnerUserId && p.AccountSetupPending, ct);
        if (!setupPending) return false;

        // The payment evidence (docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md, incident of 9 Dec 2026): a paid order must be
        // visible to the admins even while access waits for registration. Before this, the early return skipped the gateway receipt,
        // so the order sat in no admin list at all (the Payment proofs tab reads only ManualPaymentRequests). The receipt links no
        // subscription: nothing has been granted. Completing registration re-runs the completion, which finds this same row.
        await EnsureHeldPaymentReceiptAsync(transaction, quote, courseName, ct);

        if (!quote.ActivationHeldForSetup)
        {
            quote.ActivationHeldForSetup = true;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = transaction.LearnerUserId,
                ActorName = $"system:billing:{transaction.Gateway}",
                Action = "ads_checkout.activation_held",
                ResourceType = "BillingQuote",
                ResourceId = quote.Id,
                Details = JsonSupport.Serialize(new
                {
                    quoteId = quote.Id,
                    gateway = transaction.Gateway,
                    gatewayTransactionId = transaction.GatewayTransactionId,
                    total = quote.TotalAmount,
                    currency = quote.Currency,
                    reason = "account_setup_pending",
                }),
            });
        }

        if (serviceProvider?.GetService<IAdsFunnelNotifier>() is { } notifier)
        {
            // One email per order (the dispatcher's log keys it on the order id); a webhook retry sends nothing new.
            await notifier.SendAsync(AdsFunnelEmails.PaymentConfirmedSetup, quote, ct);
        }

        return true;
    }

    /// <summary>
    /// Writes the system receipt (the admin-visible payment evidence) for a verified gateway payment whose activation is held.
    /// Idempotent on the transaction. Never links a subscription. A manual transfer is skipped: the learner's own proof row is
    /// already its evidence. A failure is logged loudly and never blocks recording the payment; the reconciler repairs it.
    /// </summary>
    private async Task EnsureHeldPaymentReceiptAsync(PaymentTransaction transaction, BillingQuote quote, string courseName, CancellationToken ct)
    {
        if (string.Equals(transaction.Gateway, "manual", StringComparison.OrdinalIgnoreCase)) return;
        if (manualPaymentService is null)
        {
            logger?.LogError(
                "Payment receipt service unavailable: no admin receipt was written for held order {QuoteId} (transaction {GatewayTransactionId}).",
                quote.Id, transaction.GatewayTransactionId);
            return;
        }

        try
        {
            await manualPaymentService.CreateGatewayReceiptAsync(
                transaction.LearnerUserId, transaction, courseName, quote.PlanCode, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(
                ex,
                "Failed to write the admin receipt for held order {QuoteId} (transaction {GatewayTransactionId}). The payment stays recorded; reconciliation will repair it.",
                quote.Id, transaction.GatewayTransactionId);
        }
    }

    /// <summary>
    /// Reconciliation entry point: makes sure a completed online payment has its admin receipt. Returns true when a row was
    /// added. Safe to call repeatedly (the receipt is idempotent on the transaction). Used by the landing-order reconciler to
    /// repair orders paid before the held-order receipt fix.
    /// </summary>
    public async Task<bool> EnsurePaymentReceiptAsync(Guid paymentTransactionId, CancellationToken ct)
    {
        var transaction = await db.PaymentTransactions.FirstOrDefaultAsync(t => t.Id == paymentTransactionId, ct);
        if (transaction is null
            || !string.Equals(transaction.Status, "completed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(transaction.Gateway, "manual", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(transaction.QuoteId))
        {
            return false;
        }

        if (await db.ManualPaymentRequests.AsNoTracking().AnyAsync(r => r.PaymentTransactionId == transaction.Id, ct))
        {
            return false;
        }

        var quote = await db.BillingQuotes.FirstOrDefaultAsync(q => q.Id == transaction.QuoteId, ct);
        if (quote is null || manualPaymentService is null)
        {
            return false;
        }

        var courseName = DeserializeQuoteResponse(quote).Summary;
        // A held order has no granted subscription; an activated one is linked to its own, exactly as the normal completion does.
        var subscriptionId = quote.ActivationHeldForSetup && quote.Status != BillingQuoteStatus.Completed
            ? null
            : quote.SubscriptionId;
        await manualPaymentService.CreateGatewayReceiptAsync(
            transaction.LearnerUserId, transaction, courseName, quote.PlanCode, subscriptionId, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Runs the normal completion, exactly once, for every order of this learner that was held for account setup. Called after the
    /// learner's <c>AccountSetupPending</c> flag has been saved as false. A manual payment re-runs the same admin approval it was
    /// approved with; an online payment re-runs the checkout completion. The quote's Completed status is the idempotency guard.
    /// </summary>
    public async Task<int> ActivateHeldOrdersAsync(string userId, CancellationToken ct)
    {
        // One release per learner at a time (registration completion, the retry sweep, two API processes): a parallel release of
        // the same online order could otherwise run the completion twice before either marks the quote Completed.
        await using var releaseLock = await TryAcquireReleaseLockAsync(userId, ct);
        if (releaseLock is null)
        {
            // Another process holds this learner's release (or the lock state cannot be read): say so on the held orders.
            var busyIds = await db.BillingQuotes.AsNoTracking()
                .Where(q => q.UserId == userId && q.ActivationHeldForSetup && q.Status != BillingQuoteStatus.Completed)
                .Select(q => q.Id).Take(5).ToListAsync(ct);
            foreach (var busyId in busyIds) await RecordReleaseSkipAsync(userId, busyId, "release_lock_busy_or_unreadable");
            return 0;
        }

        var heldIds = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.UserId == userId && q.ActivationHeldForSetup && q.Status != BillingQuoteStatus.Completed)
            .Select(q => q.Id)
            .ToListAsync(ct);
        var activated = 0;
        foreach (var quoteId in heldIds)
        {
            var quote = await db.BillingQuotes.FirstAsync(q => q.Id == quoteId, ct);
            try
            {
                var manualRow = await db.ManualPaymentRequests
                    .Where(r => r.QuoteId == quote.Id && r.UserId == userId && r.Kind == PaymentProofKinds.LearnerUpload && r.Status == "paid")
                    .OrderByDescending(r => r.ReviewedAt)
                    .FirstOrDefaultAsync(ct);
                if (manualRow is not null && manualPaymentService is not null)
                {
                    // The admin already verified these funds; re-open the claim and run the very same approval now that it may grant.
                    // Atomic, and only while the order is still not completed, so a parallel release cannot leave a paid proof
                    // back in the admin queue as "pending".
                    var reopenedAt = DateTimeOffset.UtcNow;
                    var reopened = await db.ManualPaymentRequests
                        .Where(r => r.Id == manualRow.Id && r.Status == "paid"
                            && db.BillingQuotes.Any(q => q.Id == quote.Id && q.Status != BillingQuoteStatus.Completed))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(r => r.Status, "pending")
                            .SetProperty(r => r.ReviewedAt, (DateTimeOffset?)null)
                            .SetProperty(r => r.UpdatedAt, reopenedAt), ct);
                    if (reopened == 0) continue;
                    await manualPaymentService.ApproveAsync(
                        manualRow.Id,
                        string.IsNullOrWhiteSpace(manualRow.ReviewedByAdminId) ? "system" : manualRow.ReviewedByAdminId,
                        manualRow.AdminNotes,
                        ct,
                        "Registration completed (ads checkout)");
                }
                else
                {
                    var transaction = await db.PaymentTransactions
                        .Where(t => t.QuoteId == quote.Id && t.LearnerUserId == userId && t.Status == "completed")
                        .OrderByDescending(t => t.UpdatedAt)
                        .FirstOrDefaultAsync(ct);
                    if (transaction is null) { await RecordReleaseSkipAsync(userId, quoteId, "no_completed_transaction_for_this_learner"); continue; }
                    await ApplyCheckoutCompletionAsync(
                        transaction, ct, webhookEvent: null,
                        offlineApproval: string.Equals(transaction.Gateway, "manual", StringComparison.OrdinalIgnoreCase),
                        releasingHeldOrder: true);
                    await db.SaveChangesAsync(ct);
                }

                await db.Entry(quote).ReloadAsync(ct);
                if (quote.Status != BillingQuoteStatus.Completed)
                {
                    await RecordReleaseSkipAsync(userId, quoteId, "completion_ran_but_order_not_completed (held again, held for another candidate or already handled)");
                    continue;
                }

                quote.ActivationHeldForSetup = false;
                await db.SaveChangesAsync(ct);
                activated++;
                if (serviceProvider?.GetService<IAdsFunnelNotifier>() is { } notifier)
                {
                    await notifier.SendAsync(AdsFunnelEmails.AccessActivated, quote, ct);
                }
            }
            catch (Exception ex)
            {
                // The order stays held (and visible as held to admins); the next completion attempt or an admin finishes it.
                logger?.LogError(ex, "Held ads-checkout order {QuoteId} could not be activated for {UserId}.", quote.Id, userId);
                db.ChangeTracker.Clear();
                // Visible to admins (Orders ledger history, reconcile report): a silent failure here left a registered customer unactivated.
                try
                {
                    db.AuditEvents.Add(new AuditEvent
                    {
                        Id = $"AUD-{Guid.NewGuid():N}",
                        OccurredAt = DateTimeOffset.UtcNow,
                        ActorId = userId,
                        ActorName = "system:billing:release",
                        Action = "ads_checkout.activation_failed",
                        ResourceType = "BillingQuote",
                        ResourceId = quoteId,
                        Details = JsonSupport.Serialize(new
                        {
                            quoteId,
                            error = ex.GetType().Name,
                            message = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message,
                        }),
                    });
                    await db.SaveChangesAsync(CancellationToken.None);
                }
                catch (Exception auditEx)
                {
                    logger?.LogError(auditEx, "Could not record the activation failure of held order {QuoteId}.", quoteId);
                    db.ChangeTracker.Clear();
                }
            }
        }

        return activated;
    }

    /// <summary>
    /// The per-learner release lock, taken on THIS context's own connection (held open until the lock is disposed). The earlier helper
    /// opened a second connection from the context's connection string, which no longer carries the password once the context has
    /// connected, so the lock was never obtained and no held order was ever released (9 Dec 2026 incident).
    /// </summary>
    private async Task<IAsyncDisposable?> TryAcquireReleaseLockAsync(string userId, CancellationToken ct)
    {
        if (!string.Equals(db.Database.ProviderName, "Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.Ordinal)) return new NoReleaseLock();
        var key = HeldOrderLockKey(userId);
        var opened = false;
        try
        {
            await db.Database.OpenConnectionAsync(ct);
            opened = true;
            var got = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({key}) AS \"Value\"").SingleAsync(ct);
            if (got) return new ReleaseLockHandle(db, key);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Held-order release lock could not be taken for {UserId}.", userId);
        }

        if (opened)
        {
            try { await db.Database.CloseConnectionAsync(); } catch { /* the connection is released with the context */ }
        }
        return null;
    }

    private sealed class NoReleaseLock : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ReleaseLockHandle(DbContext context, long key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.Database.SqlQuery<bool>($"SELECT pg_advisory_unlock({key}) AS \"Value\"").SingleAsync(CancellationToken.None);
            }
            catch
            {
                // The session lock ends with the connection.
            }
            finally
            {
                try { await context.Database.CloseConnectionAsync(); } catch { /* released with the context */ }
            }
        }
    }

    /// <summary>Audit trail for a release that did not complete without throwing (shown in the Orders ledger history).</summary>
    private async Task RecordReleaseSkipAsync(string userId, string quoteId, string reason)
    {
        try
        {
            var details = JsonSupport.Serialize(new { quoteId, reason });
            // The retry sweep repeats every few seconds: one line per reason per six hours is enough.
            var since = DateTimeOffset.UtcNow.AddHours(-6);
            if (await db.AuditEvents.AsNoTracking().AnyAsync(a => a.ResourceId == quoteId && a.Action == "ads_checkout.activation_skipped" && a.OccurredAt >= since && a.Details == details))
            {
                return;
            }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = userId,
                ActorName = "system:billing:release",
                Action = "ads_checkout.activation_skipped",
                ResourceType = "BillingQuote",
                ResourceId = quoteId,
                Details = details,
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Could not record why held order {QuoteId} was not released.", quoteId);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>A stable 64-bit advisory-lock key for one learner's held-order release (FNV-1a over the user id).</summary>
    private static long HeldOrderLockKey(string userId)
    {
        unchecked
        {
            var hash = (long)14695981039346656037UL;
            foreach (var ch in "ads-held:" + userId)
            {
                hash ^= ch;
                hash *= 1099511628211L;
            }
            return hash;
        }
    }

    /// <summary>
    /// Retry sweep (run by the payment alert worker): a held order whose customer HAS finished registration but whose release
    /// failed (for example a transient error) is released again. Returns how many orders were activated.
    /// </summary>
    public async Task<int> RetryHeldOrdersAsync(int maxLearners, CancellationToken ct)
    {
        var userIds = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.ActivationHeldForSetup && q.Status != BillingQuoteStatus.Completed
                && db.LearnerRegistrationProfiles.Any(p => p.LearnerUserId == q.UserId && !p.AccountSetupPending))
            .Select(q => q.UserId)
            .Distinct()
            .Take(Math.Max(1, maxLearners))
            .ToListAsync(ct);
        var activated = 0;
        foreach (var userId in userIds)
        {
            activated += await ActivateHeldOrdersAsync(userId, ct);
        }
        return activated;
    }
}
