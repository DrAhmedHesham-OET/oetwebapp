using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing.Gateways;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

public sealed record CheckoutSelfCheckItem(string Id, string Title, string Status, string Detail);

public sealed record CheckoutSelfCheckReport(
    DateTimeOffset RanAt,
    bool Passed,
    int Failures,
    int Warnings,
    IReadOnlyList<CheckoutSelfCheckItem> Checks);

public interface ICheckoutSelfCheck
{
    Task<CheckoutSelfCheckReport> RunAsync(CancellationToken ct);
}

/// <summary>
/// On-demand, admin-only proof that the intended checkout model holds (owner directive 2026-10-25, payment
/// checkout incident). It runs the real ordering rule (<see cref="PaymentGatewayCatalog.LiveInOrder(IEnumerable{PaymentGatewayToggle}, string, Func{string, bool})"/>)
/// over both priority configurations, reads the live gateway and offline-method configuration, and exercises the
/// real AI-package order rules. It writes nothing, calls no payment provider and no AI provider, never runs on a
/// schedule and never in CI.
///
/// The model it protects: the primary-gateway setting controls ORDER and the default (MAIN) selection only. It
/// must never decide whether the independent payment categories - Pay globally, Pay inside Egypt, UK bank
/// transfer - exist, and it must never remove another gateway.
/// </summary>
public sealed class CheckoutSelfCheck(
    LearnerDbContext db,
    IPaymentGatewayCatalog catalog,
    IServiceProvider services) : ICheckoutSelfCheck
{
    private const string Pass = "pass";
    private const string Fail = "fail";
    private const string Warn = "warn";

    public async Task<CheckoutSelfCheckReport> RunAsync(CancellationToken ct)
    {
        var checks = new List<CheckoutSelfCheckItem>();

        PriorityOnlyChangesOrder(checks);
        DisablingMainPromotesNotRemoves(checks);
        UnconfiguredGatewayDropsOnlyItself(checks);
        AiPackageOrderRules(checks);
        GatewayOfRecordRules(checks);
        FawaterakReferenceRules(checks);
        checks.Add(services.GetService<IOfflineOrderFulfilment>() is null
            ? Item("offline-fulfilment", "Offline payment fulfilment is wired", Fail,
                "IOfflineOrderFulfilment is not registered: an approved InstaPay / Vodafone Cash / bank / UK transfer for a package would grant nothing.")
            : Item("offline-fulfilment", "Offline payment fulfilment is wired", Pass,
                "An admin-approved offline payment for a package runs the same completion as an online payment."));

        await LiveGatewaysAsync(checks, ct);
        await OfflineMethodsAsync(checks, ct);
        await FxRatesAsync(checks, ct);

        var failures = checks.Count(c => c.Status == Fail);
        var warnings = checks.Count(c => c.Status == Warn);
        return new CheckoutSelfCheckReport(DateTimeOffset.UtcNow, failures == 0, failures, warnings, checks);
    }

    private static CheckoutSelfCheckItem Item(string id, string title, string status, string detail)
        => new(id, title, status, detail);

    private static List<PaymentGatewayToggle> Rows(bool whopFirst, bool whopEnabled = true, bool fawaterakEnabled = true)
    {
        var rows = PaymentGatewayCatalog.DefaultCatalog().ToList();
        foreach (var row in rows)
        {
            if (row.Name == PaymentGatewayNames.Whop)
            {
                row.IsEnabled = whopEnabled;
                row.DisplayOrder = whopFirst ? 10 : 20;
            }
            else if (row.Name == PaymentGatewayNames.Fawaterak)
            {
                row.IsEnabled = fawaterakEnabled;
                row.DisplayOrder = whopFirst ? 20 : 10;
            }
        }

        return rows;
    }

    private static List<string> Live(IEnumerable<PaymentGatewayToggle> rows, string region, Func<string, bool>? configured = null)
        => PaymentGatewayCatalog.LiveInOrder(rows, region, configured ?? (_ => true)).Select(r => r.Name).ToList();

    private static void PriorityOnlyChangesOrder(List<CheckoutSelfCheckItem> checks)
    {
        var a = Rows(whopFirst: true);
        var b = Rows(whopFirst: false);
        var globalA = Live(a, PaymentGatewayRegions.Global);
        var globalB = Live(b, PaymentGatewayRegions.Global);
        var egyptA = Live(a, PaymentGatewayRegions.Egypt);
        var egyptB = Live(b, PaymentGatewayRegions.Egypt);

        var sameSet = globalA.OrderBy(n => n).SequenceEqual(globalB.OrderBy(n => n));
        var mainFollowsPriority = globalA.FirstOrDefault() == PaymentGatewayNames.Whop
            && globalB.FirstOrDefault() == PaymentGatewayNames.Fawaterak;
        var egyptUntouched = egyptA.SequenceEqual(egyptB);

        checks.Add(sameSet && mainFollowsPriority && egyptUntouched
            ? Item("priority-order-only", "Gateway priority changes order and default only", Pass,
                $"Whop first -> [{string.Join(", ", globalA)}]; Fawaterak first -> [{string.Join(", ", globalB)}]. Same gateways, MAIN follows the priority, Egypt list unchanged.")
            : Item("priority-order-only", "Gateway priority changes order and default only", Fail,
                $"Whop first -> [{string.Join(", ", globalA)}] / Egypt [{string.Join(", ", egyptA)}]; Fawaterak first -> [{string.Join(", ", globalB)}] / Egypt [{string.Join(", ", egyptB)}]. Priority must never add or remove a gateway."));
    }

    private static void DisablingMainPromotesNotRemoves(List<CheckoutSelfCheckItem> checks)
    {
        var live = Live(Rows(whopFirst: true, whopEnabled: false), PaymentGatewayRegions.Global);
        checks.Add(live.SequenceEqual(new[] { PaymentGatewayNames.Fawaterak })
            ? Item("main-off-promotes", "Switching the MAIN gateway OFF promotes the next one", Pass,
                "With Whop OFF, Fawaterak becomes MAIN and stays offered.")
            : Item("main-off-promotes", "Switching the MAIN gateway OFF promotes the next one", Fail,
                $"With Whop OFF the global list was [{string.Join(", ", live)}]."));
    }

    private static void UnconfiguredGatewayDropsOnlyItself(List<CheckoutSelfCheckItem> checks)
    {
        var live = Live(Rows(whopFirst: true), PaymentGatewayRegions.Global, name => name != PaymentGatewayNames.Whop);
        checks.Add(live.SequenceEqual(new[] { PaymentGatewayNames.Fawaterak })
            ? Item("one-failure-isolated", "One unavailable gateway never removes the others", Pass,
                "A gateway without credentials drops only itself; the other gateway and every payment category stay.")
            : Item("one-failure-isolated", "One unavailable gateway never removes the others", Fail,
                $"With Whop unconfigured the global list was [{string.Join(", ", live)}]."));
    }

    private static void AiPackageOrderRules(List<CheckoutSelfCheckItem> checks)
    {
        var addOnOnly = new BillingQuote
        {
            AddOnCodesJson = "[\"pkg_quick_check\"]",
            SnapshotJson = "{\"items\":[{\"kind\":\"addon\",\"code\":\"pkg_quick_check\"}]}",
        };
        var cart = new BillingQuote
        {
            AddOnCodesJson = "[\"pkg_listening_starter\"]",
            SnapshotJson = "{\"items\":[{\"kind\":\"plan\",\"code\":\"full-nursing-premium\"},{\"kind\":\"addon\",\"code\":\"pkg_listening_starter\"}]}",
        };
        var planOnly = new BillingQuote
        {
            AddOnCodesJson = "[]",
            SnapshotJson = "{\"items\":[{\"kind\":\"plan\",\"code\":\"full-nursing-premium\"}]}",
        };

        var ok = AiPackageOrderPolicy.HasAiPackageLines(addOnOnly) && !AiPackageOrderPolicy.HasPlanLine(addOnOnly.SnapshotJson)
            && AiPackageOrderPolicy.HasAiPackageLines(cart) && AiPackageOrderPolicy.HasPlanLine(cart.SnapshotJson)
            && !AiPackageOrderPolicy.HasAiPackageLines(planOnly);
        checks.Add(ok
            ? Item("ai-package-orders", "AI package orders are recognised for every route", Pass,
                "An add-on-only package, a plan + package cart and a plain plan are told apart, so an offline payment for a package is fulfilled on approval.")
            : Item("ai-package-orders", "AI package orders are recognised for every route", Fail,
                "AiPackageOrderPolicy misclassified a synthetic order; an offline package payment could be approved without granting access."));
    }

    /// <summary>
    /// The gateway of record rule (owner bug report 9 Dec 2026, docs/BILLING.md section 19) over the report's own scenarios: the real
    /// <see cref="PaymentGatewayOfRecord.Decide"/> and metadata helpers, no database and no provider.
    /// </summary>
    private static void GatewayOfRecordRules(List<CheckoutSelfCheckItem> checks)
    {
        const string quote = "quote-0123456789abcdef";
        var whopPaysFawaterakIntent = PaymentGatewayOfRecord.Decide("fawaterak", "pending", quote, "whop", quote, completedPayment: true, refundOrDispute: false);
        var whopPaysOnOwnIntent = PaymentGatewayOfRecord.Decide("whop", "pending", quote, "whop", quote, completedPayment: true, refundOrDispute: false);
        var fawaterakPaysOnOwnIntent = PaymentGatewayOfRecord.Decide("fawaterak", "pending", quote, "fawaterak", "12345", completedPayment: true, refundOrDispute: false);
        var laterFawaterakAfterRelabel = PaymentGatewayOfRecord.Decide("whop", "completed", quote, "fawaterak", quote, completedPayment: true, refundOrDispute: false);
        var fawaterakOnVoidedIntent = PaymentGatewayOfRecord.Decide("fawaterak", "voided", quote, "fawaterak", "12345", completedPayment: true, refundOrDispute: false);
        var foreignIdNeverRelabels = PaymentGatewayOfRecord.Decide("fawaterak", "pending", quote, "whop", "12345", completedPayment: true, refundOrDispute: false);
        var foreignRefundFailsClosed = PaymentGatewayOfRecord.Decide("whop", "completed", quote, "fawaterak", quote, completedPayment: false, refundOrDispute: true);
        var foreignFailedIgnored = PaymentGatewayOfRecord.Decide("whop", "completed", quote, "fawaterak", quote, completedPayment: false, refundOrDispute: false);

        var handover = PaymentGatewayOfRecord.RecordHandover(null, "fawaterak", "12345", DateTimeOffset.UnixEpoch);
        var voided = PaymentGatewayOfRecord.RecordVoided(null, "whop", "pay_abc", DateTimeOffset.UnixEpoch);
        var metadataOk = PaymentGatewayOfRecord.StartedOnNote(handover) == "started on Fawaterak, not paid"
            && PaymentGatewayOfRecord.StartedOn(handover) is { Gateway: "fawaterak", Reference: "12345" }
            && PaymentGatewayOfRecord.VoidedBy(voided) is { Gateway: "whop", Reference: "pay_abc" }
            && PaymentGatewayOfRecord.StartedOnNote(null) is null;

        var ok = whopPaysFawaterakIntent == GatewayOfRecordVerdict.Relabel
            && whopPaysOnOwnIntent == GatewayOfRecordVerdict.Proceed
            && fawaterakPaysOnOwnIntent == GatewayOfRecordVerdict.Proceed
            && laterFawaterakAfterRelabel == GatewayOfRecordVerdict.DuplicatePayment
            && fawaterakOnVoidedIntent == GatewayOfRecordVerdict.DuplicatePayment
            && foreignIdNeverRelabels == GatewayOfRecordVerdict.FailClosed
            && foreignRefundFailsClosed == GatewayOfRecordVerdict.FailClosed
            && foreignFailedIgnored == GatewayOfRecordVerdict.IgnoreEvent
            && metadataOk;
        checks.Add(ok
            ? Item("gateway-of-record", "A payment is recorded on the gateway that confirmed it", Pass,
                "Whop paying a checkout started on Fawaterak relabels it to Whop and keeps 'started on Fawaterak, not paid'; a genuine payment on its own gateway is unchanged; a later payment on the abandoned gateway is parked as a duplicate and never fulfils again; an id that is not the order's quote id, a refund or a dispute from another gateway fails closed.")
            : Item("gateway-of-record", "A payment is recorded on the gateway that confirmed it", Fail,
                $"Relabel={whopPaysFawaterakIntent}, Whop-own={whopPaysOnOwnIntent}, Fawaterak-own={fawaterakPaysOnOwnIntent}, late-Fawaterak={laterFawaterakAfterRelabel}, voided={fawaterakOnVoidedIntent}, foreign-id={foreignIdNeverRelabels}, foreign-refund={foreignRefundFailsClosed}, foreign-failed={foreignFailedIgnored}, metadata={metadataOk}. A payment could be recorded on the wrong gateway or fulfilled twice."));
    }

    /// <summary>
    /// Fawaterak provider-record quote/reference matching (owner direction 19 Dec 2026): a provider "paid" record is granted
    /// only when its own reference matches the order we asked about. Missing and mismatched references fail closed.
    /// </summary>
    private static void FawaterakReferenceRules(List<CheckoutSelfCheckItem> checks)
    {
        using var matched = JsonDocument.Parse("{\"invoice_status\":\"paid\",\"total\":\"4.00\",\"currency\":\"GBP\",\"invoice_number\":\"quote-abc\"}");
        using var mismatched = JsonDocument.Parse("{\"invoice_status\":\"paid\",\"total\":\"4.00\",\"currency\":\"GBP\",\"invoice_number\":\"quote-other\"}");
        using var missing = JsonDocument.Parse("{\"invoice_status\":\"paid\",\"total\":\"4.00\",\"currency\":\"GBP\"}");

        var good = FawaterakGateway.ReadV2InvoiceStatus("123", matched.RootElement, "quote-abc");
        var bad = FawaterakGateway.ReadV2InvoiceStatus("123", mismatched.RootElement, "quote-abc");
        var none = FawaterakGateway.ReadV2InvoiceStatus("123", missing.RootElement, "quote-abc");
        var ok = good is { Paid: true, QuoteReference: "quote-abc" }
                 && bad is { Paid: false, RawStatus: FawaterakSweepOutcome.ReferenceMismatch }
                 && none is { Paid: false, RawStatus: FawaterakSweepOutcome.ReferenceUnverifiable };
        checks.Add(ok
            ? Item("fawaterak-reference", "A provider-paid Fawaterak record must match the order reference", Pass,
                "Matching quote reference confirms; a different reference parks as reference_mismatch; a missing reference parks as reference_unverifiable. Neither grants.")
            : Item("fawaterak-reference", "A provider-paid Fawaterak record must match the order reference", Fail,
                $"matched={(good?.Paid, good?.QuoteReference)}, mismatched={(bad?.Paid, bad?.RawStatus)}, missing={(none?.Paid, none?.RawStatus)}. A paid record could be bound to another order."));
    }

    private async Task LiveGatewaysAsync(List<CheckoutSelfCheckItem> checks, CancellationToken ct)
    {
        foreach (var region in new[] { PaymentGatewayRegions.Global, PaymentGatewayRegions.Egypt })
        {
            var methods = await catalog.ListLearnerMethodsAsync(region, ct);
            var title = region == PaymentGatewayRegions.Global ? "Pay globally: live gateways" : "Pay inside Egypt: live gateways";
            if (methods.Count > 0)
            {
                checks.Add(Item($"live-{region}", title, Pass,
                    $"[{string.Join(", ", methods.Select(m => m.Name))}]; MAIN = {methods[0].Name}."));
            }
            else if (region == PaymentGatewayRegions.Global)
            {
                checks.Add(Item($"live-{region}", title, Warn,
                    "No online gateway is live for Pay globally (none switched ON, or credentials missing). Learners are told card payment is unavailable and can still pay by UK transfer or inside Egypt."));
            }
            else
            {
                checks.Add(Item($"live-{region}", title, Pass,
                    "No online Egypt gateway is switched ON; Pay inside Egypt shows InstaPay, Vodafone Cash and the bank transfer only."));
            }
        }
    }

    /// <summary>
    /// Stored live rates only (no provider call): a converted amount (InstaPay, Vodafone Cash, Egyptian banks, ads currencies) needs a rate
    /// no older than the freshness limit from the main provider or, failing that, the backup provider.
    /// </summary>
    private async Task FxRatesAsync(List<CheckoutSelfCheckItem> checks, CancellationToken ct)
    {
        const string title = "Live exchange rates for converted amounts";
        var now = DateTimeOffset.UtcNow;
        var primaryNewest = await db.ExchangeRates.AsNoTracking().Where(r => r.Source == FxRateService.LiveSource).MaxAsync(r => (DateTimeOffset?)r.EffectiveFrom, ct);
        var backupNewest = await db.ExchangeRates.AsNoTracking().Where(r => r.Source == FxRateService.BackupSource).MaxAsync(r => (DateTimeOffset?)r.EffectiveFrom, ct);
        var backupOn = Tunables.BillingFxSecondaryEnabled.Value;
        var primaryFresh = primaryNewest is { } p && p >= now.AddHours(-Tunables.BillingFxRateMaxAgeHours.Value);
        var backupFresh = backupOn && backupNewest is { } b && b >= now.AddHours(-Tunables.BillingFxSecondaryMaxAgeHours.Value);

        static string Age(DateTimeOffset? at, DateTimeOffset reference)
            => at is null ? "never" : $"{Math.Max(0, (int)(reference - at.Value).TotalMinutes)} min ago";
        var detail = $"Main provider: last rates {Age(primaryNewest, now)} (limit {Tunables.BillingFxRateMaxAgeHours.Value} h). "
                     + $"Backup provider: {(backupOn ? $"last rates {Age(backupNewest, now)} (limit {Tunables.BillingFxSecondaryMaxAgeHours.Value} h)" : "switched off")}.";

        if (primaryFresh && backupFresh)
        {
            checks.Add(Item("fx-rates", title, Pass, detail));
        }
        else if (primaryFresh)
        {
            checks.Add(Item("fx-rates", title, Warn, detail + " No fresh backup rates: if the main provider stops, converted amounts become unavailable."));
        }
        else if (backupFresh)
        {
            checks.Add(Item("fx-rates", title, Warn, detail + " The main provider has no fresh rate (key missing or provider down): the backup provider's rates are in use."));
        }
        else
        {
            checks.Add(Item("fx-rates", title, Fail, detail + " No fresh rate at all: Pay inside Egypt shows \"Please do not pay yet\" and non-GBP ads pages cannot load prices."));
        }
    }

    private async Task OfflineMethodsAsync(List<CheckoutSelfCheckItem> checks, CancellationToken ct)
    {
        var active = await db.PaymentMethodConfigs.AsNoTracking()
            .Where(m => m.IsActive)
            .Select(m => new { m.Key, m.Category })
            .ToListAsync(ct);

        var egypt = active.Count(m => string.Equals(m.Category, "inside_egypt", StringComparison.OrdinalIgnoreCase));
        checks.Add(egypt > 0
            ? Item("offline-egypt", "Pay inside Egypt: offline methods configured", Pass, $"{egypt} active InstaPay / Vodafone Cash / bank method(s) for proof upload.")
            : Item("offline-egypt", "Pay inside Egypt: offline methods configured", Fail, "No active inside_egypt payment method: the proof-upload page would offer nothing for Egypt."));

        var uk = active.Count(m => m.Key.Contains("uk_transfer", StringComparison.OrdinalIgnoreCase));
        checks.Add(uk > 0
            ? Item("offline-uk", "UK bank transfer: methods configured", Pass, $"{uk} active UK transfer method(s) for proof upload.")
            : Item("offline-uk", "UK bank transfer: methods configured", Fail, "No active UK transfer method: the proof-upload page would offer nothing for a UK transfer."));
    }
}
