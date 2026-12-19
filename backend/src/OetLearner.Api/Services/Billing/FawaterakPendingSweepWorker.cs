using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>What one Fawaterak re-check of a pending payment found. Also the value kept in the transaction's <c>lastFawaterakVerifyResult</c>.</summary>
internal static class FawaterakSweepOutcome
{
    public const string Skipped = "skipped";
    public const string Unpaid = "unpaid";
    public const string LookupUnavailable = "lookup_unavailable";
    public const string AmountMismatch = "amount_mismatch";
    public const string AmountUnverifiable = "amount_unverifiable";
    public const string ReferenceMismatch = "reference_mismatch";
    public const string ReferenceUnverifiable = "reference_unverifiable";
    /// <summary>Fawaterak said paid; the apply result is a separate outcome below.</summary>
    public const string ProviderPaid = "paid";
    public const string PaidCompleted = "paid_completed";
    public const string PaidNotApplied = "paid_not_applied";
    public const string DeadLetter = "dead_letter";
    public const string Error = "error";
}

/// <summary>
/// T10 D1/D5 - completes Fawaterak payments whose callback never arrived and whose customer left the page.
///
/// Every minute (admin tunable) it re-checks the pending Fawaterak payments of the last few days with Fawaterak itself, through
/// <see cref="OetLearner.Api.Services.LearnerService.SweepPendingFawaterakPaymentAsync"/>: the SAME server-to-server lookup,
/// verified event and apply path the customer's status poll uses, so every amount, currency, reference, order-binding and
/// duplicate-activation check is unchanged. It cannot grant on its own word: a payment is completed only when Fawaterak reports it
/// paid, and an order that needs an admin's approval still parks for it inside the apply.
///
/// Two API instances run during a blue/green rollout and may both sweep the same payment. That is safe without a leader lock for
/// the same reasons the nightly <see cref="BillingReconciliationWorker"/> is: the verify event has one row per payment (unique
/// gateway and event id), the apply takes a per-order Postgres advisory lock and refuses to apply a completed order twice, and
/// the lookups are spaced by the re-check tunable kept on the transaction.
///
/// D5: when Fawaterak has said a payment is paid but it is still pending after
/// <c>billing.fawaterak_paid_unfulfilled_alert_minutes</c>, a <c>reconciliation.mismatch</c> BillingEvent is recorded (alert only,
/// nothing is granted). Settings are admin tunables, keys <c>billing.fawaterak_pending_sweep_*</c>.
/// </summary>
public sealed class FawaterakPendingSweepWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    BillingReconciliationWorker reconciliation,
    ILogger<FawaterakPendingSweepWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small startup jitter so blue/green replicas do not sweep the same instant.
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(10, 40)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        try
        {
            // The switch and the interval are read every round, so an admin change applies without a restart.
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Tunables.BillingFawaterakPendingSweepEnabled.Value)
                {
                    await RunOnceAsync(stoppingToken);
                }

                await Task.Delay(TimeSpan.FromSeconds(Tunables.BillingFawaterakPendingSweepIntervalSeconds.Value), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
    }

    /// <summary>One pass over the pending Fawaterak payments. Never throws.</summary>
    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var now = clock.GetUtcNow();
            var newestCreated = now - TimeSpan.FromSeconds(Tunables.BillingFawaterakPendingSweepMinAgeSeconds.Value);
            var oldestCreated = now - TimeSpan.FromHours(Tunables.BillingFawaterakPendingSweepMaxAgeHours.Value);
            var batch = Tunables.BillingFawaterakPendingSweepBatch.Value;
            // Payments older than an hour are probably abandoned: they are re-checked on a slower spacing (a check moves UpdatedAt).
            var freshAfter = now - TimeSpan.FromHours(1);
            var oldRecheckBefore = now - TimeSpan.FromMinutes(Tunables.BillingFawaterakPendingSweepOldRecheckMinutes.Value);

            List<Guid> ids;
            await using (var listScope = scopeFactory.CreateAsyncScope())
            {
                var db = listScope.ServiceProvider.GetRequiredService<LearnerDbContext>();

                // Payments from the last hour first (the customer may still be waiting), then the least recently checked (a check
                // moves UpdatedAt), so a pile of abandoned checkouts cannot keep a paid one out of the batch and a new payment is
                // reached on the next pass. Quote-bound orders only, like the status poll: a wallet top-up has no quote to bind the
                // lookup to and stays with the webhook and the daily reconciliation.
                ids = await db.PaymentTransactions
                    .AsNoTracking()
                    .Where(t => t.Status == "pending" && t.Gateway == PaymentGatewayNames.Fawaterak && t.QuoteId != null
                        && t.CreatedAt <= newestCreated && t.CreatedAt >= oldestCreated
                        && (t.CreatedAt >= freshAfter || t.UpdatedAt <= oldRecheckBefore))
                    .OrderBy(t => t.CreatedAt >= freshAfter ? 0 : 1)
                    .ThenBy(t => t.UpdatedAt)
                    .Select(t => t.Id)
                    .Take(batch)
                    .ToListAsync(ct);
            }

            int completed = 0, alerts = 0, errors = 0, unavailableInARow = 0, checkedCount = 0;
            foreach (var id in ids)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                // Fawaterak is down or limiting us: stop this pass after three unanswered lookups in a row and try again next pass.
                if (unavailableInARow >= 3)
                {
                    logger.LogWarning("Fawaterak pending sweep stopped early: {Count} lookups in a row got no answer.", unavailableInARow);
                    break;
                }

                checkedCount++;
                try
                {
                    // A scope per payment: one failure or stale tracked row never reaches the next payment.
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var learner = scope.ServiceProvider.GetRequiredService<LearnerService>();
                    var outcome = await learner.SweepPendingFawaterakPaymentAsync(id, ct);
                    unavailableInARow = outcome == FawaterakSweepOutcome.LookupUnavailable ? unavailableInARow + 1 : 0;

                    if (outcome == FawaterakSweepOutcome.PaidCompleted)
                    {
                        completed++;
                    }
                    else if (outcome == FawaterakSweepOutcome.Error)
                    {
                        errors++;
                    }
                    else
                    {
                        alerts += await RecordPaidNotFulfilledAsync(scope.ServiceProvider.GetRequiredService<LearnerDbContext>(), id, clock.GetUtcNow(), ct);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    errors++;
                    logger.LogWarning(ex, "Fawaterak pending sweep failed for transaction {TransactionId}.", id);
                }
            }

            if (completed > 0 || alerts > 0 || errors > 0)
            {
                logger.LogInformation(
                    "Fawaterak pending sweep: checked {Checked}, completed {Completed}, paid-not-fulfilled alerts {Alerts}, errors {Errors}.",
                    checkedCount,
                    completed,
                    alerts,
                    errors);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Graceful shutdown.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Fawaterak pending sweep failed.");
        }
    }

    /// <summary>
    /// D5: a payment Fawaterak has said is paid (its own lookup, or a signed callback it could not confirm) that is still pending
    /// after the alert time is recorded once a day as a reconciliation finding for an admin. Alert only. Returns 1 when a new
    /// finding was written.
    /// </summary>
    private async Task<int> RecordPaidNotFulfilledAsync(LearnerDbContext db, Guid transactionId, DateTimeOffset now, CancellationToken ct)
    {
        var grace = TimeSpan.FromMinutes(Tunables.BillingFawaterakPaidUnfulfilledAlertMinutes.Value);
        var txn = await db.PaymentTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == transactionId, ct);
        if (txn is null || txn.Status != "pending" || now - txn.CreatedAt < grace)
        {
            return 0;
        }

        // Fawaterak itself said paid (the status check wrote a verify event) but the apply did not finish: found by its unique event id.
        var verifyEventId = $"fawaterak-verify-{txn.GatewayTransactionId}";
        var providerPaid = await db.PaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Gateway == PaymentGatewayNames.Fawaterak && e.GatewayEventId == verifyEventId && e.ProcessingStatus != "completed", ct);
        // ... or a signed callback said paid and Fawaterak would not confirm it (the slower scan by transaction id runs only then).
        PaymentWebhookEvent? signedClaim = null;
        if (providerPaid is null)
        {
            var events = await db.PaymentWebhookEvents
                .AsNoTracking()
                .Where(e => e.Gateway == PaymentGatewayNames.Fawaterak && e.GatewayTransactionId == txn.GatewayTransactionId)
                .OrderBy(e => e.ReceivedAt)
                .Take(20)
                .ToListAsync(ct);
            signedClaim = events.FirstOrDefault(IsUnconfirmedPaidClaim);
        }
        var evidence = providerPaid ?? signedClaim;
        if (evidence is null || now - evidence.ReceivedAt < grace)
        {
            return 0;
        }

        var verifyState = await LastVerifyResultAsync(db, txn.Id, ct);
        return await reconciliation.RecordFindingAsync(
            db,
            direction: providerPaid is not null ? "provider_paid_not_fulfilled" : "provider_paid_claim_unconfirmed",
            entityType: "PaymentTransaction",
            entityKey: txn.GatewayTransactionId,
            userId: txn.LearnerUserId,
            gateway: txn.Gateway,
            amount: txn.Amount,
            currency: txn.Currency,
            detail: providerPaid is not null
                ? $"Fawaterak reported this payment paid but the order is still pending (check state: {providerPaid.ProcessingStatus}, last Fawaterak answer: {verifyState}). Nothing was granted automatically; open the order and resolve it."
                : $"A signed Fawaterak callback said paid but Fawaterak did not confirm it, and the order is still pending (last Fawaterak answer: {verifyState}). Nothing was granted automatically; check the payment in the Fawaterak dashboard.",
            ct: ct,
            quoteId: txn.QuoteId);
    }

    /// <summary>The <c>lastFawaterakVerifyResult</c> code on the transaction, for the finding text. Codes only, never payload text.</summary>
    private static async Task<string> LastVerifyResultAsync(LearnerDbContext db, Guid transactionId, CancellationToken ct)
    {
        var metadata = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Id == transactionId)
            .Select(t => t.MetadataJson)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(metadata))
        {
            return "none";
        }

        try
        {
            using var doc = JsonDocument.Parse(metadata);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("lastFawaterakVerifyResult", out var result)
                && result.ValueKind == JsonValueKind.String
                    ? result.GetString() ?? "none"
                    : "none";
        }
        catch (JsonException)
        {
            return "none";
        }
    }

    /// <summary>
    /// A verified callback whose paid claim Fawaterak did not confirm is stored as pending with the lookup verdict in
    /// <c>apiVerification</c> (anything but skipped, confirmed or confirmed_v2_invoice means a paid claim was made and refused).
    /// </summary>
    private static bool IsUnconfirmedPaidClaim(PaymentWebhookEvent e)
    {
        if (e.NormalizedStatus != "pending" || e.VerificationStatus != "verified" || string.IsNullOrWhiteSpace(e.PayloadJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(e.PayloadJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("apiVerification", out var verification)
                && verification.ValueKind == JsonValueKind.String
                && verification.GetString() is not (null or "skipped" or "confirmed" or "confirmed_v2_invoice");
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
