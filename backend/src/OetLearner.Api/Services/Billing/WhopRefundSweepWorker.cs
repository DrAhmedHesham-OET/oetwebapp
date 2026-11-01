using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing.Gateways;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Records refunds made in the Whop dashboard (owner brief 2026-11-01: refunds must reconcile, never silently leave net revenue overstated).
/// Whop's refund webhook payload is not documented in a form we can rely on, so this asks Whop for the figure it does document: the payment's
/// cumulative <c>refunded_amount</c>. The difference from what is already recorded becomes one <see cref="OrderRefund"/> row. It writes that row
/// only: it never changes a payment, a subscription or anyone's access. Each row has a deterministic id, so a repeated pass or a second server
/// records nothing twice. A figure that is not plausible (above the payment, or in another currency) is skipped.
/// </summary>
public sealed class WhopRefundSweepWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WhopRefundSweepWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(4), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (Tunables.BillingRefundSweepEnabled.Value) await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Whop refund sweep failed");
            }

            try { await Task.Delay(TimeSpan.FromHours(Tunables.BillingRefundSweepHours.Value), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One pass. Returns how many refund rows were recorded.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var gateways = scope.ServiceProvider.GetRequiredService<IPaymentGatewayProvider>();
        if (gateways.GetGateway(PaymentGatewayNames.Whop) is not WhopGateway whop) return 0;

        var now = clock.GetUtcNow();
        var since = now - TimeSpan.FromDays(Tunables.BillingRefundSweepLookbackDays.Value);
        var payments = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Gateway == PaymentGatewayNames.Whop && t.Amount > 0
                && (t.Status == "completed" || t.Status == "refunded") && t.UpdatedAt >= since)
            .OrderByDescending(t => t.UpdatedAt)
            .Take(300)
            .Select(t => new { t.Id, t.LearnerUserId, t.GatewayTransactionId, t.QuoteId, t.Amount, t.Currency })
            .ToListAsync(ct);
        if (payments.Count == 0) return 0;

        // Whop's own payment id (pay_...) is the id of the webhook event that completed the order.
        var keys = payments.SelectMany(p => new[] { p.GatewayTransactionId, p.QuoteId })
            .Where(k => !string.IsNullOrEmpty(k)).Select(k => k!).Distinct().ToList();
        var events = await db.PaymentWebhookEvents.AsNoTracking()
            .Where(e => e.Gateway == PaymentGatewayNames.Whop && e.NormalizedStatus == "completed"
                && e.GatewayTransactionId != null && keys.Contains(e.GatewayTransactionId))
            .Select(e => new { e.GatewayEventId, e.GatewayTransactionId })
            .ToListAsync(ct);

        var recorded = 0;
        foreach (var payment in payments)
        {
            ct.ThrowIfCancellationRequested();
            var paymentIds = events
                .Where(e => e.GatewayEventId.StartsWith("pay_", StringComparison.OrdinalIgnoreCase)
                    && (e.GatewayTransactionId == payment.GatewayTransactionId || e.GatewayTransactionId == payment.QuoteId))
                .Select(e => e.GatewayEventId)
                .Distinct()
                .ToList();
            if (paymentIds.Count != 1) continue; // none or ambiguous: never guess which payment a refund belongs to

            var info = await whop.GetPaymentRefundInfoAsync(paymentIds[0], ct);
            if (info is null || info.Refunded <= 0) continue;
            if (info.Refunded > payment.Amount + 0.01m) continue; // not plausible (for example reported in cents)
            if (!string.IsNullOrWhiteSpace(info.Currency) && !string.Equals(info.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase)) continue;

            var transactionKey = payment.Id.ToString();
            var alreadyRecorded = await db.OrderRefunds
                .Where(r => r.PaymentTransactionId == transactionKey && r.Gateway == PaymentGatewayNames.Whop && r.Status == "succeeded")
                .SumAsync(r => (decimal?)r.Amount, ct) ?? 0m;
            var difference = info.Refunded - alreadyRecorded;
            if (difference < 0.01m) continue;

            var key = "whop-sweep-" + MarketingIds.Hash(paymentIds[0] + "|" + info.Refunded.ToString(CultureInfo.InvariantCulture), 40);
            db.OrderRefunds.Add(new OrderRefund
            {
                Id = Guid.NewGuid(),
                PaymentTransactionId = transactionKey,
                LearnerUserId = payment.LearnerUserId,
                Gateway = PaymentGatewayNames.Whop,
                GatewayRefundId = key,
                IdempotencyKey = key,
                RefundType = info.Refunded >= payment.Amount - 0.01m ? "full" : "partial",
                Amount = difference,
                Currency = payment.Currency,
                Status = "succeeded",
                Reason = "provider_dashboard",
                AdminNote = "Recorded from Whop (its cumulative refunded amount). Access and the payment were not changed.",
                CreatedAt = now,
                UpdatedAt = now,
            });
            try
            {
                await db.SaveChangesAsync(ct);
                recorded++;
            }
            catch (DbUpdateException)
            {
                // Another server recorded the same figure first.
                db.ChangeTracker.Clear();
            }
        }

        return recorded;
    }
}
