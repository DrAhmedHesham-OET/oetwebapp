using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services.Billing.LandingOrders;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin > Billing > Orders > All orders (owner directive of 9 Dec 2026, docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md):
/// one authoritative, filterable ledger of every order, landing page included, findable without a learner id, with payment and
/// fulfilment shown separately. Mapped from <see cref="BillingExpansionEndpoints"/>. Reads need billing read; the repair actions need
/// the same permission as marking a payment paid; the raw click ids need a system admin.
/// </summary>
public static class AdminLandingOrderEndpoints
{
    public static IEndpointRouteBuilder MapAdminLandingOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/billing/orders-ledger");
        admin.MapGet("/", ListOrders).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/summary", GetSummary).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/export", ExportOrders).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/{orderId}", GetOrder).RequireAuthorization("AdminBillingRead");
        admin.MapGet("/{orderId}/attribution", GetAttribution).RequireAuthorization("AdminSystemAdmin");
        admin.MapPost("/reconcile", Reconcile).WithAdminWrite("AdminBillingMarkPaidWrite");
        admin.MapPost("/{orderId}/resend-registration-email", ResendRegistrationEmail).WithAdminWrite("AdminBillingMarkPaidWrite");
        return app;
    }

    private static async Task<Ok<LandingOrderPage>> ListOrders(
        [AsParameters] LandingOrderQuery query, LandingOrderLedgerService ledger, CancellationToken ct)
        => TypedResults.Ok(await ledger.ListAsync(query, ct));

    private static async Task<Ok<LandingOrderSummary>> GetSummary(
        [AsParameters] LandingOrderQuery query, LandingOrderLedgerService ledger, CancellationToken ct)
        => TypedResults.Ok(await ledger.SummaryAsync(query, ct));

    private static async Task<IResult> ExportOrders(
        [AsParameters] LandingOrderQuery query, LandingOrderLedgerService ledger, CancellationToken ct)
    {
        var csv = await ledger.ExportCsvAsync(query, ct);
        // A UTF-8 byte order mark so a spreadsheet opens names and professions correctly.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return Results.File(bytes, "text/csv; charset=utf-8", $"orders-{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    private static async Task<Results<Ok<LandingOrderDetail>, ApiErrorResult>> GetOrder(
        string orderId, LandingOrderLedgerService ledger, CancellationToken ct)
    {
        var detail = await ledger.GetAsync(orderId, ct);
        return detail is null
            ? new ApiErrorResult(404, "order_not_found", "That order does not exist.")
            : TypedResults.Ok(detail);
    }

    private static async Task<Results<Ok<IReadOnlyDictionary<string, string>>, ApiErrorResult>> GetAttribution(
        string orderId, LandingOrderLedgerService ledger, CancellationToken ct)
    {
        var attribution = await ledger.GetAttributionAsync(orderId, ct);
        return attribution is null
            ? new ApiErrorResult(404, "order_not_found", "That order does not exist.")
            : TypedResults.Ok(attribution);
    }

    private static async Task<Ok<LandingReconcileReport>> Reconcile(
        HttpContext http, [FromBody] LandingReconcileRequest request, LandingOrderLedgerService ledger, CancellationToken ct)
        => TypedResults.Ok(await ledger.ReconcileAsync(request ?? new LandingReconcileRequest(), AdminId(http), AdminName(http), ct));

    private static async Task<Results<Ok<LandingResendOutcome>, ApiErrorResult>> ResendRegistrationEmail(
        string orderId, HttpContext http, LandingOrderLedgerService ledger, CancellationToken ct)
    {
        var outcome = await ledger.ResendRegistrationEmailAsync(orderId, AdminId(http), AdminName(http), automatic: false, ct);
        return outcome.Status == "not_found"
            ? new ApiErrorResult(404, "order_not_found", outcome.Message)
            : TypedResults.Ok(outcome);
    }

    private static string AdminId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
