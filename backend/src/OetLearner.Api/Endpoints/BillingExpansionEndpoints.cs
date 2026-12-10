using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Entitlements;
using Microsoft.Extensions.Options;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Endpoints for the Phase 4-10 surfaces: manual payments, scholarships,
/// affiliates, dunning campaigns, billing metrics. Backed by services in
/// <c>OetLearner.Api.Services.Billing</c>.
/// </summary>
public static class BillingExpansionEndpoints
{
    /// <summary>How long a "processing" claim (payment proof or subscription fulfilment)
    /// may hold before another admin action is allowed to take it over. A claim is a
    /// transient guard against two admins clicking at once — never a permanent state —
    /// and this window also self-heals rows stranded by a crashed/restarted request,
    /// which is how orders end up visibly stuck on "processing".</summary>
    private static readonly TimeSpan StaleProcessingClaimWindow = PendingFulfilmentQueue.StaleProcessingClaimWindow;

    public static IEndpointRouteBuilder MapBillingExpansionEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1");

        // ── Learner-facing ─────────────────────────────────────────
        var billing = v1.MapGroup("/billing").RequireAuthorization();
        // Upload first (private, validated, returns a proof id), then submit the claim with that id (PAY-03).
        billing.MapPost("/manual-payments/proofs", UploadManualPaymentProof).RequireRateLimiting("PerUserWrite").DisableAntiforgery();
        billing.MapPost("/manual-payments", SubmitManualPayment).RequireRateLimiting("PaymentVelocity");
        billing.MapGet("/manual-payments/mine", ListOwnManualPayments);
        billing.MapGet("/manual-payments/order", GetManualPaymentOrder);
        billing.MapGet("/manual-payments/{id}/proof", GetOwnManualPaymentProof);
        // Ads funnel P0 (spec 1 Dec 2026): a manual method was shown for an order -> payable amount + one instructions e-mail.
        billing.MapPost("/manual-payments/initiate", AdminPaymentAlertEndpoints.InitiateManualPayment).RequireRateLimiting("PerUserWrite");
        // Admin payment alerts log, resend and test (support@ e-mail + optional WhatsApp).
        app.MapAdminPaymentAlertEndpoints();
        // Admin > Billing > Orders > All orders: the one ledger of every order, with the repair actions.
        app.MapAdminLandingOrderEndpoints();

        // ── Admin: manual payments ─────────────────────────────────
        var adminMp = v1.MapGroup("/admin/billing/manual-payments");
        adminMp.MapGet("/", ListManualPayments).RequireAuthorization("AdminBillingRead");
        adminMp.MapGet("/{id}/proof", GetManualPaymentProof).RequireAuthorization("AdminBillingRead");
        adminMp.MapPost("/{id}/approve", ApproveManualPayment).WithAdminWrite("AdminBillingMarkPaidWrite");
        adminMp.MapPost("/{id}/reject", RejectManualPayment).WithAdminWrite("AdminBillingRefundWrite");
        adminMp.MapPost("/{id}/status", SetManualPaymentStatus).WithAdminWrite("AdminBillingRefundWrite");
        adminMp.MapPost("/{id}/waive-proof", WaiveManualPaymentProof).WithAdminWrite("AdminBillingMarkPaidWrite");
        adminMp.MapPost("/{id}/reopen", ReopenManualPayment).WithAdminWrite("AdminBillingRefundWrite");

        // ── Admin: manual fulfilment queue ─────────────────────────
        var adminFul = v1.MapGroup("/admin/billing/fulfilment");
        adminFul.MapGet("/", ListPendingFulfilment).RequireAuthorization("AdminBillingRead");
        adminFul.MapPost("/subscriptions/{id}/mark-fulfilled", MarkSubscriptionFulfilled).WithAdminWrite("AdminBillingMarkPaidWrite");
        adminFul.MapPost("/subscriptions/{id}/ensure-invoice", EnsureSubscriptionInvoice).RequireAuthorization("AdminBillingRead");

        // ── Admin: existing-buyer access audit (read-only) and its guarded repair ──
        var adminAccessAudit = v1.MapGroup("/admin/billing/access-audit");
        adminAccessAudit.MapGet("/", async (PaidAccessAuditService audit, CancellationToken ct)
            => Results.Ok(await audit.AuditAsync(ct))).RequireAuthorization("AdminBillingRead");
        adminAccessAudit.MapPost("/reconcile", async (
            HttpContext http,
            PaidAccessReconcileRequest? request,
            PaidAccessAuditService audit,
            CancellationToken ct)
            => Results.Ok(await audit.ReconcileAsync(http.AdminId(), http.AdminName(), request?.UserIds, ct)))
            .WithAdminWrite("AdminBillingMarkPaidWrite");

        // ── Admin: scholarships ────────────────────────────────────
        var adminSc = v1.MapGroup("/admin/billing/scholarships");
        adminSc.MapGet("/", ListScholarships).RequireAuthorization("AdminBillingRead");
        adminSc.MapPost("/", GrantScholarship).WithAdminWrite("AdminBillingCatalogWrite");
        adminSc.MapPost("/{id}/revoke", RevokeScholarship).WithAdminWrite("AdminBillingCatalogWrite");

        // ── Admin: affiliates ──────────────────────────────────────
        var adminAf = v1.MapGroup("/admin/billing/affiliates");
        adminAf.MapGet("/", ListAffiliates).RequireAuthorization("AdminBillingRead");
        adminAf.MapPost("/", CreateAffiliate).WithAdminWrite("AdminBillingCatalogWrite");
        adminAf.MapPut("/{id}", UpdateAffiliate).WithAdminWrite("AdminBillingCatalogWrite");

        // ── Admin: dunning + metrics ───────────────────────────────
        var adminDun = v1.MapGroup("/admin/billing/dunning");
        adminDun.MapGet("/", ListDunningCampaigns).RequireAuthorization("AdminBillingRead");

        var adminMetrics = v1.MapGroup("/admin/billing/metrics");
        adminMetrics.MapGet("/", ReadMetrics).RequireAuthorization("AdminBillingRead");
        adminMetrics.MapPost("/rollup", RollupMetrics).WithAdminWrite("AdminBillingRead");

        return app;
    }

    // ── Manual payments ────────────────────────────────────────────

    /// <summary>
    /// Stores a transfer screenshot / receipt (multipart field <c>file</c>) privately and returns its proof id.
    /// The file type is detected from its bytes, the size is capped, and the proof is bound to the caller, so a
    /// claim can only ever reference a finished upload of their own.
    /// </summary>
    private static async Task<Results<Ok<ManualPaymentProofUploadDto>, ApiErrorResult>> UploadManualPaymentProof(
        HttpContext http,
        IFormFile file,
        IManualPaymentService service,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return new ApiErrorResult(400, "manual_payment_proof_required", "Choose a screenshot or receipt to upload.");
        }
        if (file.Length > ManualPaymentProof.MaxProofBytes)
        {
            return new ApiErrorResult(400, "manual_payment_proof_too_large", $"The receipt must be {ManualPaymentProof.MaxProofBytes / (1024 * 1024)} MB or smaller.");
        }

        await using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        try
        {
            var upload = await service.UploadProofAsync(http.UserId(), buffer.ToArray(), ct);
            return TypedResults.Ok(new ManualPaymentProofUploadDto(upload.ProofId, upload.ContentType, upload.SizeBytes));
        }
        catch (ManualPaymentException ex)
        {
            return new ApiErrorResult(400, ex.Code, ex.Message) { Exception = ex };
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_proof_upload_failed", ApiErrorResult.SafeMessage(ex, "The receipt could not be uploaded.")) { Exception = ex };
        }
    }

    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> SubmitManualPayment(
        HttpContext http,
        ManualPaymentSubmitRequestDto request,
        IManualPaymentService service,
        IManualPaymentPresenter presenter,
        CancellationToken ct)
    {
        // The claim needs a finished upload (proof id) or, for older clients, inline bytes. The service refuses a
        // missing method, a missing proof and every other broken rule with its own code, so a hand-built request
        // that skips the page is rejected exactly like one the page would have blocked.
        byte[] proofBytes = [];
        if (string.IsNullOrWhiteSpace(request.ProofId) && !string.IsNullOrWhiteSpace(request.ProofBase64))
        {
            try
            {
                proofBytes = Convert.FromBase64String(request.ProofBase64);
            }
            catch (FormatException)
            {
                return new ApiErrorResult(400, "manual_payment_proof_invalid_base64", "proofBase64 is not valid base64.");
            }
        }

        var userId = http.UserId();
        try
        {
            var row = await service.SubmitAsync(userId, new ManualPaymentSubmitRequest(
                request.QuoteId,
                request.AmountAmount,
                request.Currency,
                request.Method,
                request.Reference,
                request.ProofUrl,
                request.CandidateFullName,
                request.CandidateEmail,
                request.CandidateWhatsApp,
                request.CourseName,
                request.CourseId,
                request.PaymentCategory,
                request.ProofId), proofBytes, ct);
            var views = await presenter.PresentAsync([row], ct);
            return TypedResults.Ok(ManualPaymentDto.FromEntity(row, null, views.GetValueOrDefault(row.Id)));
        }
        catch (ManualPaymentException ex)
        {
            return new ApiErrorResult(400, ex.Code, ex.Message) { Exception = ex };
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_submit_failed", ApiErrorResult.SafeMessage(ex, "The payment proof could not be submitted.")) { Exception = ex };
        }
    }

    private static async Task<Ok<List<ManualPaymentDto>>> ListOwnManualPayments(
        HttpContext http, LearnerDbContext db, IManualPaymentPresenter presenter, CancellationToken ct)
    {
        var userId = http.UserId();
        var rows = await db.ManualPaymentRequests
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.SubmittedAt)
            .ToListAsync(ct);
        var fulfilment = await LoadFulfilmentStatusesAsync(db, rows, ct);
        var views = await presenter.PresentAsync(rows, ct);
        return TypedResults.Ok(rows.Select(r => ManualPaymentDto.FromEntity(r, Lookup(fulfilment, r), views.GetValueOrDefault(r.Id))).ToList());
    }

    /// <summary>The locked checkout order behind one of the caller's own quotes (every item, discount and total).</summary>
    private static async Task<Results<Ok<ManualPaymentOrderDto>, ApiErrorResult>> GetManualPaymentOrder(
        HttpContext http,
        [FromQuery] string? quoteId,
        [FromQuery] string? method,
        IManualPaymentPresenter presenter,
        IPayableAmountService payableAmounts,
        LearnerDbContext db,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(quoteId))
        {
            return new ApiErrorResult(400, "manual_payment_order_required", "quoteId is required.");
        }

        var userId = http.UserId();
        var order = await presenter.OrderForQuoteAsync(userId, quoteId.Trim(), ct);
        if (order is null)
        {
            return new ApiErrorResult(404, "manual_payment_order_not_found", "We could not find this order.");
        }

        var dto = ManualPaymentOrderDto.From(order);

        // Live status of the order (and any duplicate of it): an old e-mail link or a reopened checkout must show
        // "payment received / receipt pending - do not pay again" instead of the payment details (owner brief 1 Dec 2026).
        var quoteForStatus = await db.BillingQuotes.AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == order.OrderId && q.UserId == userId, ct);
        if (quoteForStatus is not null)
        {
            var paymentStatus = await DuplicatePaymentGuard.StatusAsync(db, quoteForStatus, ct);
            dto = dto with { PaymentState = paymentStatus.Code, CoveringOrderId = paymentStatus.CoveringOrderId };
        }
        if (!string.IsNullOrWhiteSpace(method))
        {
            // Optional (ads funnel spec 1 Dec 2026): the amount this method is paid in when it is not the order currency.
            try
            {
                var payable = await payableAmounts.ForManualMethodAsync(order.TotalAmount, order.Currency, method.Trim(), ct, quoteId.Trim());
                if (payable is not null)
                {
                    dto = dto with { Payable = new ManualPaymentPayableDto(payable.Amount, payable.Currency, payable.FxRate) };
                }
            }
            catch (FxUnavailableException)
            {
                // No rate: the order is still shown in its own currency.
            }
        }

        return TypedResults.Ok(dto);
    }

    /// <summary>The learner's OWN proof file. Another learner's id answers 404, never the file.</summary>
    private static async Task<IResult> GetOwnManualPaymentProof(
        string id, HttpContext http, IManualPaymentService service, CancellationToken ct)
    {
        var proof = await service.ReadOwnProofAsync(http.UserId(), id, ct);
        if (proof is null)
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Vary = "Authorization";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(proof.Value.Bytes, proof.Value.ContentType);
    }

    private static async Task<Ok<ManualPaymentListResponse>> ListManualPayments(
        LearnerDbContext db,
        IManualPaymentPresenter presenter,
        [FromQuery] string? status,
        [FromQuery] string? kind,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct,
        [FromQuery] string? source = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? method = null,
        [FromQuery] string? product = null)
    {
        var q = db.ManualPaymentRequests.AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(r => r.Status == status);
        if (!string.IsNullOrEmpty(kind)) q = q.Where(r => r.Kind == kind);
        // Ads funnel payment queue filters (spec 1 Dec 2026), all optional.
        q = AdminPaymentAlertEndpoints.ApplyAdminFilters(db, q, source, from, to, method, product);

        var currentPage = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var total = await q.CountAsync(ct);
        var rows = await q
            .OrderByDescending(r => r.SubmittedAt)
            .Skip((currentPage - 1) * size)
            .Take(size)
            .ToListAsync(ct);
        var fulfilment = await LoadFulfilmentStatusesAsync(db, rows, ct);
        var views = await presenter.PresentAsync(rows, ct);
        var items = rows.Select(r => ManualPaymentDto.FromEntity(r, Lookup(fulfilment, r), views.GetValueOrDefault(r.Id))).ToList();
        return TypedResults.Ok(new ManualPaymentListResponse(
            total,
            currentPage,
            size,
            await AdminPaymentAlertEndpoints.EnrichAdminRowsAsync(db, rows, items, ct)));
    }

    /// <summary>Fulfilment status of the subscription each proof granted, for the page of
    /// rows being returned — one extra query, never one per row.</summary>
    private static async Task<Dictionary<string, string>> LoadFulfilmentStatusesAsync(
        LearnerDbContext db,
        IReadOnlyCollection<ManualPaymentRequest> rows,
        CancellationToken ct)
    {
        var ids = rows
            .Select(r => r.AccessGrantedSubscriptionId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        return await db.Subscriptions
            .Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.FulfilmentStatus, StringComparer.Ordinal, ct);
    }

    private static string? Lookup(Dictionary<string, string> fulfilment, ManualPaymentRequest row)
        => row.AccessGrantedSubscriptionId is { Length: > 0 } id && fulfilment.TryGetValue(id, out var value)
            ? value
            : null;

    /// <summary>The same row with its order items, method label and shared message, for admin responses.</summary>
    private static async Task<ManualPaymentDto> PresentAdminAsync(
        ManualPaymentRequest row, IManualPaymentPresenter presenter, CancellationToken ct)
    {
        var views = await presenter.PresentAsync([row], ct);
        return ManualPaymentDto.FromEntity(row, null, views.GetValueOrDefault(row.Id));
    }

    /// <summary>
    /// Approve &amp; activate every item of the order. A learner-uploaded proof is only a claim: the server requires the
    /// admin to confirm the funds reached OET (<c>fundsConfirmed</c>) before anything is activated. Gateway receipts
    /// (verified gateway callbacks) carry no such step. Idempotent: a second approval never grants twice.
    /// </summary>
    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> ApproveManualPayment(
        string id, HttpContext http, ApproveRejectRequest request, IManualPaymentService service,
        IManualPaymentPresenter presenter, LearnerDbContext db, CancellationToken ct)
    {
        try
        {
            var kind = await db.ManualPaymentRequests.AsNoTracking()
                .Where(r => r.Id == id)
                .Select(r => r.Kind)
                .FirstOrDefaultAsync(ct);
            if (kind == PaymentProofKinds.LearnerUpload && !request.FundsConfirmed)
            {
                return new ApiErrorResult(
                    400,
                    "manual_payment_funds_confirmation_required",
                    "Confirm that the funds have reached OET before approving. A screenshot alone does not activate access.");
            }

            var row = await service.ApproveAsync(id, http.AdminId(), request.Notes, ct, http.AdminName());
            return TypedResults.Ok(await PresentAdminAsync(row, presenter, ct));
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_approve_failed", ApiErrorResult.SafeMessage(ex, "The payment could not be approved.")) { Exception = ex };
        }
    }

    /// <summary>Reject / request a new proof. A learner-uploaded proof needs a written reason: the learner reads it and uploads a new proof.</summary>
    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> RejectManualPayment(
        string id, HttpContext http, ApproveRejectRequest request, IManualPaymentService service,
        IManualPaymentPresenter presenter, LearnerDbContext db, CancellationToken ct)
    {
        try
        {
            var kind = await db.ManualPaymentRequests.AsNoTracking()
                .Where(r => r.Id == id)
                .Select(r => r.Kind)
                .FirstOrDefaultAsync(ct);
            if (kind == PaymentProofKinds.LearnerUpload && string.IsNullOrWhiteSpace(request.Notes))
            {
                return new ApiErrorResult(
                    400,
                    "manual_payment_reject_reason_required",
                    "Write the reason for rejecting this proof. The learner will see it and can upload a new proof.");
            }

            var row = await service.RejectAsync(id, http.AdminId(), request.Notes?.Trim() ?? "Rejected by admin.", ct, http.AdminName());
            return TypedResults.Ok(await PresentAdminAsync(row, presenter, ct));
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_reject_failed", ApiErrorResult.SafeMessage(ex, "The payment could not be rejected.")) { Exception = ex };
        }
    }

    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> SetManualPaymentStatus(
        string id, HttpContext http, ManualPaymentStatusRequest request, IManualPaymentService service,
        IManualPaymentPresenter presenter, CancellationToken ct)
    {
        try
        {
            var row = await service.SetStatusAsync(id, http.AdminId(), request.Status, request.Notes, ct, http.AdminName());
            return TypedResults.Ok(await PresentAdminAsync(row, presenter, ct));
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_status_update_failed", ApiErrorResult.SafeMessage(ex, "The payment status could not be updated.")) { Exception = ex };
        }
    }

    /// <summary>Release a pending offline order whose payment was confirmed out-of-band
    /// (owner saw the transfer land) without waiting for the learner to upload a file.</summary>
    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> WaiveManualPaymentProof(string id, HttpContext http, ManualPaymentWaiveProofRequest request, IManualPaymentService service, IManualPaymentPresenter presenter, CancellationToken ct)
    {
        try
        {
            var row = await service.WaiveProofAsync(id, http.AdminId(), http.AdminName(), request.Reason ?? string.Empty, ct);
            return TypedResults.Ok(await PresentAdminAsync(row, presenter, ct));
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_waive_proof_failed", ApiErrorResult.SafeMessage(ex, "The payment proof requirement could not be waived.")) { Exception = ex };
        }
    }

    /// <summary>Undo a mis-clicked Reject: rejected → pending.</summary>
    private static async Task<Results<Ok<ManualPaymentDto>, ApiErrorResult>> ReopenManualPayment(string id, HttpContext http, ApproveRejectRequest request, IManualPaymentService service, IManualPaymentPresenter presenter, CancellationToken ct)
    {
        try
        {
            var row = await service.SetStatusAsync(id, http.AdminId(), "pending", request.Notes, ct, http.AdminName());
            return TypedResults.Ok(await PresentAdminAsync(row, presenter, ct));
        }
        catch (InvalidOperationException ex)
        {
            return new ApiErrorResult(400, "manual_payment_reopen_failed", ApiErrorResult.SafeMessage(ex, "The payment could not be re-opened.")) { Exception = ex };
        }
    }

    // ── Manual fulfilment queue ────────────────────────────────────

    /// <summary>Orders that are paid but await an admin hand-over (WhatsApp access,
    /// manual web release, physical material). New purchases stay Pending; legacy orders
    /// are selected by paid fulfilment state rather than subscription status.
    /// </summary>
    private static async Task<Ok<List<PendingFulfilmentDto>>> ListPendingFulfilment(LearnerDbContext db, IManualPaymentPresenter presenter, CancellationToken ct)
    {
        // Stale "processing" rows are included on purpose: a crashed/restarted
        // mark-fulfilled leaves the claim behind, and without this the order would
        // vanish from the queue (which only lists pending states) and stay stuck
        // forever. After the staleness window the claim can be taken over again.
        // The same query feeds the Admin Home alert (AdminAlertService).
        var staleProcessingCutoff = DateTimeOffset.UtcNow - StaleProcessingClaimWindow;
        var subscriptions = await PendingFulfilmentQueue.Query(db, staleProcessingCutoff)
            .OrderBy(s => s.ChangedAt)
            .Take(200)
            .ToListAsync(ct);
        if (subscriptions.Count == 0)
        {
            return TypedResults.Ok(new List<PendingFulfilmentDto>());
        }

        var planCodes = subscriptions.Select(s => s.PlanId).Distinct().ToList();
        var plans = await db.BillingPlans
            .Where(p => planCodes.Contains(p.Code))
            .ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, ct);

        var subscriptionIds = subscriptions.Select(s => s.Id).ToList();
        var userIds = subscriptions.Select(s => s.UserId).Distinct().ToList();

        var proofs = await db.ManualPaymentRequests
            .Where(r => (r.AccessGrantedSubscriptionId != null && subscriptionIds.Contains(r.AccessGrantedSubscriptionId!))
                || userIds.Contains(r.UserId))
            .ToListAsync(ct);
        var proofBySubscription = new Dictionary<string, ManualPaymentRequest>(StringComparer.Ordinal);
        foreach (var s in subscriptions)
        {
            var match = proofs.FirstOrDefault(r => string.Equals(r.AccessGrantedSubscriptionId, s.Id, StringComparison.Ordinal))
                ?? proofs.OrderByDescending(r => r.SubmittedAt).FirstOrDefault(r => r.UserId == s.UserId && (r.CourseId == s.PlanId || r.CourseName == s.PlanId));
            if (match is not null)
            {
                proofBySubscription[s.Id] = match;
            }
        }

        var users = await db.Users
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToListAsync(ct);
        var userById = users.ToDictionary(u => u.Id, StringComparer.Ordinal);
        var versionIds = subscriptions
            .Select(s => s.PlanVersionId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var versions = versionIds.Count == 0
            ? new Dictionary<string, BillingPlanVersion>(StringComparer.Ordinal)
            : await db.BillingPlanVersions
                .Where(v => versionIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, StringComparer.Ordinal, ct);

        var quoteRows = await db.BillingQuotes.AsNoTracking()
            .Where(q => q.SubscriptionId != null && subscriptionIds.Contains(q.SubscriptionId!))
            .OrderByDescending(q => q.CreatedAt)
            .ToListAsync(ct);
        var quoteIds = quoteRows.Select(q => q.Id).ToList();
        var transactions = quoteIds.Count == 0
            ? new List<PaymentTransaction>()
            : await db.PaymentTransactions.AsNoTracking()
                .Where(t => t.QuoteId != null && quoteIds.Contains(t.QuoteId!) && t.Status == "completed")
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync(ct);
        var txByQuote = transactions
            .Where(transaction => transaction.QuoteId is not null)
            .GroupBy(transaction => transaction.QuoteId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        // Items, method and receiving account of every proof shown (the same view the proof queue uses).
        var proofViews = await presenter.PresentAsync(proofBySubscription.Values.ToList(), ct);

        var items = subscriptions.Select(s =>
        {
            plans.TryGetValue(s.PlanId, out var plan);
            proofBySubscription.TryGetValue(s.Id, out var proof);
            userById.TryGetValue(s.UserId, out var user);
            versions.TryGetValue(s.PlanVersionId ?? string.Empty, out var version);
            var subscriptionQuotes = quoteRows.Where(row => row.SubscriptionId == s.Id);
            var quote = !string.IsNullOrWhiteSpace(proof?.QuoteId)
                ? subscriptionQuotes.FirstOrDefault(row => row.Id == proof.QuoteId)
                : subscriptionQuotes.FirstOrDefault(row => txByQuote.ContainsKey(row.Id));
            var tx = proof?.PaymentTransactionId is { } proofTransactionId
                ? transactions.FirstOrDefault(row => row.Id == proofTransactionId)
                : quote is not null && txByQuote.TryGetValue(quote.Id, out var quoteTransaction)
                    ? quoteTransaction
                    : null;
            var externalOnly = version is not null
                ? ManualDeliveryPolicy.IsExternalOnly(version)
                : string.IsNullOrWhiteSpace(s.PlanVersionId) && ManualDeliveryPolicy.IsExternalOnly(plan);
            var amount = proof?.AmountAmount ?? tx?.Amount ?? quote?.TotalAmount ?? s.PriceAmount;
            var currency = proof?.Currency ?? tx?.Currency ?? quote?.Currency ?? s.Currency;
            var gateway = proof?.Gateway ?? tx?.Gateway ?? "online";
            var transactionId = proof?.Reference ?? tx?.GatewayTransactionId ?? tx?.CaptureId ?? quote?.CheckoutSessionId ?? string.Empty;
            var paymentMethod = proof?.Method ?? tx?.Gateway ?? "online";
            DateTimeOffset? paidAt = proof?.SubmittedAt ?? tx?.CreatedAt ?? quote?.CreatedAt ?? s.StartedAt;
            return new PendingFulfilmentDto(
                s.Id,
                s.UserId,
                user?.DisplayName ?? proof?.CandidateFullName ?? string.Empty,
                user?.Email ?? proof?.CandidateEmail ?? string.Empty,
                s.PlanId,
                version?.Name ?? plan?.Name ?? proof?.CourseName ?? s.PlanId,
                version?.DeliveryMethod ?? plan?.DeliveryMethod ?? DeliveryMethods.ManualWeb,
                version?.TelegramInviteUrl ?? plan?.TelegramInviteUrl,
                version?.DeliveryInstructions ?? plan?.DeliveryInstructions,
                s.Status.ToString(),
                s.FulfilmentStatus,
                s.StartedAt,
                s.ChangedAt,
                proof is null ? null : ManualPaymentDto.FromEntity(proof, s.FulfilmentStatus, proofViews.GetValueOrDefault(proof.Id)),
                false,
                externalOnly,
                amount,
                currency,
                gateway,
                transactionId,
                paymentMethod,
                paidAt,
                quote?.Id,
                tx?.Status ?? (proof?.Status == "paid" ? "completed" : "verified"));
        }).ToList();

        return TypedResults.Ok(items);
    }

    private static async Task<Results<Ok<PendingFulfilmentDto>, NotFound, ApiErrorResult>> MarkSubscriptionFulfilled(
        string id,
        HttpContext http,
        ApproveRejectRequest request,
        LearnerDbContext db,
        IAiPackageCreditService? aiPackageCredits,
        IManualPaymentService manualPayments,
        LearnerService learnerService,
        IEffectiveEntitlementResolver entitlements,
        CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        var subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (subscription is null)
        {
            return TypedResults.NotFound();
        }
        if (subscription.FulfilmentStatus == FulfilmentStatuses.Fulfilled)
        {
            return TypedResults.Ok(await BuildPendingFulfilmentResultAsync(subscription, db, webAccessReleased: subscription.Status == SubscriptionStatus.Active, ct));
        }
        // A "processing" claim left behind by a crashed/restarted request must not make
        // the order permanently un-fulfillable: after the staleness window this handler
        // takes the claim over instead of refusing.
        var staleProcessing = subscription.FulfilmentStatus == FulfilmentStatuses.Processing
            && subscription.ChangedAt <= DateTimeOffset.UtcNow - StaleProcessingClaimWindow;
        if (subscription.FulfilmentStatus != FulfilmentStatuses.PendingManual
            && subscription.FulfilmentStatus != FulfilmentStatuses.PendingVerification
            && !staleProcessing)
        {
            return subscription.FulfilmentStatus == FulfilmentStatuses.Processing
                ? new ApiErrorResult(400, "fulfilment_in_progress", "This order is currently being processed. Wait a minute, refresh, and try again — a stuck order can also be reopened from the payment proofs tab.")
                : new ApiErrorResult(400, "fulfilment_not_pending", "Only an order awaiting fulfilment can be marked fulfilled.");
        }

        var plan = await db.BillingPlans.FirstOrDefaultAsync(p => p.Code == subscription.PlanId, ct);
        BillingPlanVersion? purchasedVersion = null;
        if (!string.IsNullOrWhiteSpace(subscription.PlanVersionId))
        {
            purchasedVersion = await db.BillingPlanVersions
                .FirstOrDefaultAsync(v => v.Id == subscription.PlanVersionId, ct);
            if (purchasedVersion is null)
            {
                return new ApiErrorResult(400, "fulfilment_plan_version_missing", "The purchased plan version is missing. Delivery was not marked and no access was released.");
            }
        }
        if (db.Database.IsRelational())
        {
            var staleClaimCutoff = DateTimeOffset.UtcNow - StaleProcessingClaimWindow;
            var claimed = await db.Subscriptions
                .Where(row => row.Id == subscription.Id
                    && (row.FulfilmentStatus == FulfilmentStatuses.PendingManual
                        || row.FulfilmentStatus == FulfilmentStatuses.PendingVerification
                        || (row.FulfilmentStatus == FulfilmentStatuses.Processing
                            && row.ChangedAt <= staleClaimCutoff)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.FulfilmentStatus, FulfilmentStatuses.Processing)
                    .SetProperty(row => row.ChangedAt, DateTimeOffset.UtcNow), ct);
            if (claimed == 0)
            {
                var current = await db.Subscriptions.AsNoTracking()
                    .FirstOrDefaultAsync(row => row.Id == subscription.Id, ct);
                if (current?.FulfilmentStatus == FulfilmentStatuses.Fulfilled)
                {
                    return TypedResults.Ok(await BuildPendingFulfilmentResultAsync(
                        current,
                        db,
                        webAccessReleased: current.Status == SubscriptionStatus.Active,
                        ct: ct));
                }
                return new ApiErrorResult(400, "fulfilment_in_progress", "This order is already being fulfilled.");
            }

            // The claim above is a raw ExecuteUpdateAsync — it bypasses the change
            // tracker, so it bumps the row's real Postgres xmin (the optimistic
            // concurrency token configured for Subscription) without refreshing the
            // stale value this tracked `subscription` instance cached when it was
            // loaded a few lines up. Left alone, EVERY call that reaches here would
            // deterministically fail its own later SaveChangesAsync with
            // DbUpdateConcurrencyException ("resource was modified by another
            // request") — not a rare race, a guaranteed one. Reload now, before any
            // further property is set below, so the tracked xmin matches what the
            // claim just wrote and only a genuine concurrent conflict can still throw.
            await db.Entry(subscription).ReloadAsync(ct);
        }
        subscription.FulfilmentStatus = FulfilmentStatuses.Processing;

        var externalOnly = purchasedVersion is not null
            ? ManualDeliveryPolicy.IsExternalOnly(purchasedVersion)
            : ManualDeliveryPolicy.IsExternalOnly(plan);
        var now = DateTimeOffset.UtcNow;
        var gatewayReceipt = await db.ManualPaymentRequests
            .Where(row => row.AccessGrantedSubscriptionId == subscription.Id
                && row.Kind == PaymentProofKinds.GatewayReceipt
                && row.Status == "paid")
            .OrderByDescending(row => row.SubmittedAt)
            .FirstOrDefaultAsync(ct);
        var gatewayReceiptWasApprovedInThisPass = false;
        if (gatewayReceipt is not null)
        {
            await manualPayments.ApproveAsync(gatewayReceipt.Id, http.AdminId(), request.Notes, ct);
            gatewayReceiptWasApprovedInThisPass = true;
        }

        if (!externalOnly)
        {
            var isPlanOrder = await (
                from proof in db.ManualPaymentRequests
                join payment in db.PaymentTransactions
                    on proof.PaymentTransactionId equals payment.Id
                where proof.AccessGrantedSubscriptionId == subscription.Id
                    && payment.ProductType == "plan"
                select payment.Id).AnyAsync(ct);
            if (isPlanOrder)
            {
                var replacedSubscriptions = await db.Subscriptions
                    .Where(row => row.UserId == subscription.UserId
                        && row.Id != subscription.Id
                        && SubscriptionStateMachine.CurrentOwnershipStatuses.Contains(row.Status))
                    .ToListAsync(ct);
                // The other packages bought in the same order (a multi-package cart) are not "replaced" by it.
                var sameOrderIds = await CartPlanOrder.OrderSubscriptionIdsAsync(db, subscription, ct);
                // Only a genuine upgrade replaces what the learner already holds (PlanReplacement).
                foreach (var replaced in replacedSubscriptions.Where(row => !sameOrderIds.Contains(row.Id)
                    && PlanReplacement.Replaces(subscription.PlanId, row.PlanId)))
                {
                    SubscriptionStateMachine.Transition(
                        replaced,
                        SubscriptionStatus.Cancelled,
                        "replaced_by_verified_plan_purchase");
                    replaced.ChangedAt = now;
                    // An upgrade keeps the Nursing course version the learner is studying: nobody is moved to a new batch.
                    subscription.CourseVersion = replaced.CourseVersion ?? OetLearner.Api.Services.Entitlements.NursingCoursePolicy.G8;
                }
            }

            try
            {
                SubscriptionStateMachine.Transition(subscription, SubscriptionStatus.Active, "manual_fulfilment_completed");
            }
            catch (ApiException ex)
            {
                return new ApiErrorResult(400, ex.ErrorCode, ex.Message);
            }
        }
        subscription.FulfilmentStatus = FulfilmentStatuses.Fulfilled;
        subscription.ChangedAt = now;

        var targetPlanCode = plan?.Code ?? purchasedVersion?.Code ?? subscription.PlanId;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == subscription.UserId, ct);
        if (user is not null && !string.IsNullOrWhiteSpace(targetPlanCode))
        {
            user.CurrentPlanId = targetPlanCode;
            user.AdoptPrimaryPlanWhenNone(targetPlanCode);
        }

        // One fulfilment action grants the whole package: an old per-user "off" switch (left by an earlier admin
        // edit or preset) must not hide a module the package just fulfilled includes. Audited, idempotent.
        if (!externalOnly)
        {
            await UserModuleSwitches.ClearStaleDenialsAsync(
                db,
                subscription.UserId,
                purchasedVersion?.DashboardModulesJson ?? plan?.DashboardModulesJson,
                "Order fulfilled",
                http.AdminId(),
                http.AdminName(),
                now,
                ct);
        }

        if (!gatewayReceiptWasApprovedInThisPass)
        {
            // Grant included review credits (wallet credits)
            var includedCredits = purchasedVersion?.IncludedCredits ?? plan?.IncludedCredits ?? 0;
            if (includedCredits > 0)
            {
                var wallet = await db.Wallets.FirstOrDefaultAsync(w => w.UserId == subscription.UserId, ct);
                if (wallet is null)
                {
                    wallet = new Wallet
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        UserId = subscription.UserId,
                        CreditBalance = 0,
                        LedgerSummaryJson = "[]",
                        LastUpdatedAt = now,
                    };
                    db.Wallets.Add(wallet);
                    await db.SaveChangesAsync(ct);
                }

                var existingWalletGrant = await db.WalletTransactions.FirstOrDefaultAsync(
                    x => x.WalletId == wallet.Id
                         && x.TransactionType == "plan_grant"
                         && x.ReferenceType == "subscription"
                         && x.ReferenceId == subscription.Id, ct);
                if (existingWalletGrant is null)
                {
                    wallet.CreditBalance += includedCredits;
                    wallet.LastUpdatedAt = now;
                    db.WalletTransactions.Add(new WalletTransaction
                    {
                        Id = Guid.NewGuid(),
                        WalletId = wallet.Id,
                        TransactionType = "plan_grant",
                        Amount = includedCredits,
                        BalanceAfter = wallet.CreditBalance,
                        ReferenceType = "subscription",
                        ReferenceId = subscription.Id,
                        Description = $"Included credits for {plan?.Name ?? subscription.PlanId}",
                        CreatedBy = http.AdminId(),
                        CreatedAt = now,
                    });
                }
            }

            // Grant bundled AI credits (gift credits)
            var aiCredits = purchasedVersion?.BundledAiCredits ?? plan?.BundledAiCredits ?? 0;
            if (aiCredits > 0 && aiPackageCredits is not null)
            {
                var durationMonths = plan?.DurationMonths ?? purchasedVersion?.DurationMonths ?? 0;
                var giftExpiry = durationMonths > 0 ? now.AddMonths(durationMonths) : now.AddDays(180);
                await aiPackageCredits.GrantCourseGiftCreditsAsync(
                    subscription.UserId,
                    targetPlanCode,
                    plan?.Name ?? subscription.PlanId,
                    aiCredits,
                     $"plan:{subscription.Id}:{targetPlanCode}",
                     giftExpiry,
                     ct,
                     AiPackageCreditSources.Plan(subscription.Id, targetPlanCode),
                     subscription.StartedAt);
            }

            // Full Course / Crash bundles (owner brief 28 Oct 2026): the same helper checkout completion, proof approval and
            // the admin grant call, so a manual Mark as Fulfilled yields exactly the automatic grant. Runs after the
            // replaced-subscription cancellation above; a replay or a second path adds nothing.
            await CourseBundleFulfilment.ApplyAsync(
                db,
                aiPackageCredits,
                subscription,
                $"plan:{subscription.Id}:{targetPlanCode}",
                adminGrant: false,
                ct);
        }

        // Mark linked ManualPaymentRequest rows as paid
        var linkedProofs = await db.ManualPaymentRequests
            .Where(r => r.AccessGrantedSubscriptionId == subscription.Id
                || (r.UserId == subscription.UserId && (r.CourseId == targetPlanCode || r.CourseName == targetPlanCode) && r.Status == "pending"))
            .ToListAsync(ct);
        foreach (var pr in linkedProofs)
        {
            pr.Status = "paid";
            pr.AccessGrantedSubscriptionId = subscription.Id;
            pr.ReviewedAt = now;
            pr.ReviewedByAdminId = http.AdminId();
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                pr.AdminNotes = request.Notes;
            }
            pr.UpdatedAt = now;
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = http.AdminId(),
            ActorName = http.AdminName(),
            Action = "subscription.mark_fulfilled",
            ResourceType = "Subscription",
            ResourceId = subscription.Id,
            Details = (externalOnly
                ? $"Marked {subscription.PlanId} externally delivered for {subscription.UserId}; no platform access released."
                : $"Marked {subscription.PlanId} fulfilled for {subscription.UserId}; access released.")
                      + (string.IsNullOrWhiteSpace(request.Notes) ? string.Empty : $" Notes: {request.Notes}"),
        });
        // Flush proof linkage first: the evidence verdict below reads the
        // store, and must see proofs linked/paid by this fulfilment
        // (mirrors ManualPaymentService.ApproveAsync flush-first). Same
        // ambient transaction — the concurrency catch below still rolls
        // everything back together.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) when (transaction is not null)
        {
            return await HandleMarkFulfilledConcurrencyAsync(db, transaction, id, ct);
        }

        // Paid-only invoice gate: releasing web access promotes any Pending
        // invoice for this order to Paid exactly once — but only when payment
        // evidence exists (gateway payment or approved proof, per
        // InvoiceEvidenceResolver). A pure admin grant with no evidence keeps
        // its invoices Pending: nothing was paid. External-only hand-overs
        // (no platform access) leave invoices untouched. Failed/pending orders
        // never reach here (guarded by the fulfilment-state checks above).
        if (!externalOnly && subscription.Status == SubscriptionStatus.Active)
        {
            var evidence = await InvoiceEvidenceResolver.ResolveAsync(db, subscription, ct);
            if (!string.Equals(evidence.Source, InvoiceSources.AdminGrant, StringComparison.OrdinalIgnoreCase))
            {
                var pendingInvoices = await db.Invoices
                    .Where(i => i.SubscriptionId == subscription.Id && i.Status == "Pending")
                    .ToListAsync(ct);
                foreach (var pending in pendingInvoices)
                {
                    pending.Status = "Paid";
                }
            }
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException) when (transaction is not null)
        {
            return await HandleMarkFulfilledConcurrencyAsync(db, transaction, id, ct);
        }

        // An order released for an account that is frozen right now is paused at once (its validity starts at the resume).
        await new AccountFreezePauser(db, TimeProvider.System).ReconcileActiveFreezeAsync(subscription.UserId, ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        // The learner's cached permissions are dropped only now that the fulfilment is committed, so a request that
        // arrives between the save and the commit can never re-cache the old (pending) state: an already signed-in
        // learner sees the package on their next request, without another login.
        entitlements.Invalidate(subscription.UserId);

        // Invoices must exist the moment an order is paid/fulfilled — mint one now if
        // checkout completion never did (e.g. the subscription row was never
        // price-stamped). Best effort: a failure here must never fail the fulfilment
        // itself; the deterministic invoice id converges on the next ensure-invoice
        // call, so the admin's invoice actions retry this automatically.
        try
        {
            await EnsureSubscriptionInvoiceCoreAsync(db, learnerService, subscription, ct);
        }
        catch
        {
            // ignored — retried lazily by the invoice evidence / download actions.
        }

        return TypedResults.Ok(await BuildPendingFulfilmentResultAsync(subscription, db, !externalOnly, ct));
    }

    private static async Task<Ok<PendingFulfilmentDto>> HandleMarkFulfilledConcurrencyAsync(
        LearnerDbContext db,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction,
        string id,
        CancellationToken ct)
    {
        // Genuine race: something else touched this exact row between our claim
        // and our save. The claim makes that essentially impossible for two
        // concurrent "mark fulfilled" clicks, but stay defensive — the action
        // must be idempotent rather than surface a blocking error when the
        // other writer already finished the same fulfilment.
        await transaction!.RollbackAsync(ct);
        var current = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == id, ct);
        if (current?.FulfilmentStatus == FulfilmentStatuses.Fulfilled)
        {
            return TypedResults.Ok(await BuildPendingFulfilmentResultAsync(
                current, db, webAccessReleased: current.Status == SubscriptionStatus.Active, ct));
        }
        throw new DbUpdateConcurrencyException("Mark-fulfilled lost a concurrent update race.");
    }

    private static async Task<PendingFulfilmentDto> BuildPendingFulfilmentResultAsync(
        Subscription subscription,
        LearnerDbContext db,
        bool webAccessReleased,
        CancellationToken ct)
    {
        var plan = await db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Code == subscription.PlanId, ct);
        var version = string.IsNullOrWhiteSpace(subscription.PlanVersionId)
            ? null
            : await db.BillingPlanVersions.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Id == subscription.PlanVersionId, ct);
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == subscription.UserId)
            .Select(u => new { u.DisplayName, u.Email })
            .FirstOrDefaultAsync(ct);
        var proof = await db.ManualPaymentRequests.AsNoTracking()
            .Where(row => row.AccessGrantedSubscriptionId == subscription.Id)
            .OrderByDescending(row => row.SubmittedAt)
            .FirstOrDefaultAsync(ct);
        var quote = !string.IsNullOrWhiteSpace(proof?.QuoteId)
            ? await db.BillingQuotes.AsNoTracking()
                .FirstOrDefaultAsync(row =>
                    row.Id == proof.QuoteId && row.SubscriptionId == subscription.Id, ct)
            : await (
                    from order in db.BillingQuotes.AsNoTracking()
                    join paid in db.PaymentTransactions.AsNoTracking() on order.Id equals paid.QuoteId
                    where order.SubscriptionId == subscription.Id && paid.Status == "completed"
                    orderby paid.CreatedAt descending
                    select order)
                .FirstOrDefaultAsync(ct);
        var payment = proof?.PaymentTransactionId is { } proofTransactionId
            ? await db.PaymentTransactions.AsNoTracking()
                .FirstOrDefaultAsync(row => row.Id == proofTransactionId && row.Status == "completed", ct)
            : quote is null
                ? null
                : await db.PaymentTransactions.AsNoTracking()
                    .Where(row => row.QuoteId == quote.Id && row.Status == "completed")
                    .OrderByDescending(row => row.CreatedAt)
                    .FirstOrDefaultAsync(ct);
        ManualPaymentOrderView? proofView = null;
        if (proof is not null)
        {
            proofView = (await new ManualPaymentPresenter(db).PresentAsync([proof], ct)).GetValueOrDefault(proof.Id);
        }
        return new PendingFulfilmentDto(
            subscription.Id,
            subscription.UserId,
            user?.DisplayName ?? string.Empty,
            user?.Email ?? string.Empty,
            subscription.PlanId,
            version?.Name ?? plan?.Name ?? subscription.PlanId,
            version?.DeliveryMethod ?? plan?.DeliveryMethod ?? DeliveryMethods.ManualWeb,
            version?.TelegramInviteUrl ?? plan?.TelegramInviteUrl,
            version?.DeliveryInstructions ?? plan?.DeliveryInstructions,
            subscription.Status.ToString(),
            subscription.FulfilmentStatus,
            subscription.StartedAt,
            subscription.ChangedAt,
            proof is null ? null : ManualPaymentDto.FromEntity(proof, subscription.FulfilmentStatus, proofView),
            webAccessReleased,
            version is not null
                ? ManualDeliveryPolicy.IsExternalOnly(version)
                : plan is not null && ManualDeliveryPolicy.IsExternalOnly(plan),
            proof?.AmountAmount ?? payment?.Amount ?? quote?.TotalAmount ?? subscription.PriceAmount,
            proof?.Currency ?? payment?.Currency ?? quote?.Currency ?? subscription.Currency,
            proof?.Gateway ?? payment?.Gateway,
            proof?.Reference ?? payment?.GatewayTransactionId ?? payment?.CaptureId,
            proof?.Method ?? payment?.Gateway,
            proof?.SubmittedAt ?? payment?.UpdatedAt,
            quote?.Id,
            payment?.Status ?? (proof?.Status == "paid" ? "completed" : "verified"));
    }

    /// <summary>
    /// Resolve (creating if missing) the <see cref="Invoice"/> for one exact
    /// subscription, so the Payment Proofs / Pending Fulfilment queue can offer the
    /// same "See Evidence" / "Download Invoice PDF" actions Billing Ops' Invoices
    /// tab already has, without navigating away. Delegates to
    /// <see cref="EnsureSubscriptionInvoiceCoreAsync"/> — the shared minting logic
    /// also invoked automatically by <see cref="MarkSubscriptionFulfilled"/>, so a
    /// fulfilled order carries a downloadable invoice without any further admin step.
    /// </summary>
    private static async Task<Results<Ok<EnsureInvoiceResponse>, NotFound>> EnsureSubscriptionInvoice(
        string id,
        LearnerDbContext db,
        LearnerService learnerService,
        CancellationToken ct)
    {
        var subscription = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (subscription is null)
        {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(new EnsureInvoiceResponse(
            await EnsureSubscriptionInvoiceCoreAsync(db, learnerService, subscription, ct)));
    }

    /// <summary>
    /// Mint (if missing) the invoice for one exact subscription and return its id, or
    /// <c>null</c> when the order is genuinely free. Shared by the ensure-invoice
    /// endpoint and the mark-fulfilled flow. Convergence order:
    ///   1. an invoice already tied to this subscription wins (checkout completion
    ///      mints <c>inv-&#123;quoteId&#125;</c> atomically with the payment) — the admin queue and
    ///      the learner's billing history stay on ONE invoice per order;
    ///   2. otherwise the deterministic <c>inv-sub-&#123;hash&#125;</c> id is minted, with
    ///      amount/currency resolved from real payment evidence when the subscription
    ///      row was never price-stamped (<c>PriceAmount == 0</c>). Without that
    ///      evidence fallback a paid order used to be reported as "No invoice is
    ///      available for this order" even though the gateway payment completed.
    /// Resolves evidence via <see cref="InvoiceEvidenceResolver.ResolveAsync"/> so
    /// QuoteId/CheckoutSessionId/SubscriptionId/Source genuinely reflect what was
    /// paid. Idempotent: repeat calls for the same order converge on one row.
    /// </summary>
    internal static async Task<string?> EnsureSubscriptionInvoiceCoreAsync(
        LearnerDbContext db,
        LearnerService learnerService,
        Subscription subscription,
        CancellationToken ct)
    {
        if (subscription.Status == SubscriptionStatus.Draft)
        {
            return null;
        }

        var existingForSubscription = await db.Invoices.AsNoTracking()
            .Where(x => x.SubscriptionId == subscription.Id)
            .OrderByDescending(x => x.IssuedAt)
            .FirstOrDefaultAsync(ct);
        if (existingForSubscription is not null)
        {
            return existingForSubscription.Id;
        }

        var evidence = await InvoiceEvidenceResolver.ResolveAsync(db, subscription, ct);
        // Paid-only gate: a pure admin grant (no gateway payment, no approved
        // manual proof) must never mint a candidate-visible Paid invoice.
        if (string.Equals(evidence.Source, InvoiceSources.AdminGrant, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var amount = subscription.PriceAmount > 0
            ? subscription.PriceAmount
            : evidence.Payment?.Amount ?? evidence.Quote?.TotalAmount ?? 0m;
        if (amount <= 0)
        {
            // Free plan with no completed payment evidence — nothing was charged, so
            // there is no invoice to show.
            return null;
        }
        var currency = !string.IsNullOrWhiteSpace(subscription.Currency)
            ? subscription.Currency
            : evidence.Payment?.Currency ?? evidence.Quote?.Currency ?? "AUD";

        var compositeKey = $"{subscription.Id}|{subscription.PlanId}|{subscription.StartedAt.UtcTicks}";
        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(compositeKey)))[..24]
            .ToLowerInvariant();
        var invoiceId = $"inv-sub-{hash}";

        if (await db.Invoices.AsNoTracking().AnyAsync(x => x.Id == invoiceId, ct))
        {
            return invoiceId;
        }

        var plan = await db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Code == subscription.PlanId, ct);
        var issuedAt = subscription.StartedAt != default
            ? subscription.StartedAt
            : (subscription.ChangedAt != default ? subscription.ChangedAt : DateTimeOffset.UtcNow);
        var planName = plan?.Name ?? subscription.PlanId;
        var description = string.IsNullOrWhiteSpace(subscription.Interval)
            ? planName
            : $"{planName} ({subscription.Interval})";

        db.Invoices.Add(new Invoice
        {
            Id = invoiceId,
            UserId = subscription.UserId,
            Number = await learnerService.AllocateInvoiceNumberAsync(subscription.UserId, invoiceId, ct),
            IssuedAt = issuedAt,
            Amount = amount,
            Currency = currency,
            Status = "Paid",
            Description = description,
            PlanVersionId = subscription.PlanVersionId,
            SubscriptionId = subscription.Id,
            Source = evidence.Source,
            QuoteId = evidence.Quote?.Id,
            CheckoutSessionId = evidence.Quote?.CheckoutSessionId ?? evidence.Payment?.GatewayTransactionId,
            ReconciledAt = DateTimeOffset.UtcNow,
        });

        try
        {
            await db.SaveChangesAsync(ct);
            return invoiceId;
        }
        catch (DbUpdateException)
        {
            // Concurrent creation (e.g. the learner opened their own billing page at
            // the same moment) — the row now exists under the same deterministic id.
            var nowExists = await db.Invoices.AsNoTracking().AnyAsync(x => x.Id == invoiceId, ct);
            return nowExists ? invoiceId : null;
        }
    }

    /// <summary>
    /// Stream a manual-payment proof file inline for the admin verification
    /// dashboard. Proofs are stored as opaque blobs with no recorded MIME, so the
    /// content type is detected from magic bytes. Authorised by
    /// <c>AdminBillingRead</c>.
    /// </summary>
    private static async Task<IResult> GetManualPaymentProof(string id, HttpContext http, LearnerDbContext db, IFileStorage storage, CancellationToken ct)
    {
        var proofKey = await db.ManualPaymentRequests
            .Where(r => r.Id == id)
            .Select(r => r.ProofUrl)
            .FirstOrDefaultAsync(ct);
        if (proofKey is null)
        {
            return Results.NotFound();
        }
        if (string.IsNullOrWhiteSpace(proofKey) || !await storage.ExistsAsync(proofKey, ct))
        {
            return Results.NotFound();
        }

        byte[] bytes;
        await using (var source = await storage.OpenReadAsync(proofKey, ct))
        await using (var buffer = new MemoryStream())
        {
            await source.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        var contentType = ManualPaymentProof.SniffContentType(bytes);
        // Proofs contain candidate PII — keep them out of shared/proxy caches.
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Vary = "Authorization";
        // Serve user-uploaded bytes with the sniffed type only — never let the
        // browser MIME-sniff a disguised payload (submit already restricts to
        // image/pdf magic bytes; this is defense-in-depth).
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        // No download filename → inline display in the admin viewer.
        return Results.File(bytes, contentType);
    }

    // ── Scholarships ───────────────────────────────────────────────

    private static async Task<Ok<List<Scholarship>>> ListScholarships(LearnerDbContext db, [FromQuery] string? status, CancellationToken ct)
    {
        var q = db.Scholarships.AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(s => s.Status == status);
        var rows = await q.OrderByDescending(s => s.GrantedAt).Take(200).ToListAsync(ct);
        return TypedResults.Ok(rows);
    }

    private static async Task<Ok<Scholarship>> GrantScholarship(HttpContext http, ScholarshipGrantRequest request, LearnerDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var scholarship = new Scholarship
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = request.UserId,
            GrantedByAdminId = http.UserId(),
            Reason = request.Reason,
            AccessTier = request.AccessTier,
            EntitlementsJson = string.IsNullOrEmpty(request.EntitlementsJson) ? "{}" : request.EntitlementsJson,
            GrantedAt = now,
            ExpiresAt = request.ExpiresAt,
            Status = "active",
            AdminNotes = request.AdminNotes,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Scholarships.Add(scholarship);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(scholarship);
    }

    private static async Task<Results<Ok<Scholarship>, NotFound>> RevokeScholarship(string id, HttpContext http, LearnerDbContext db, CancellationToken ct)
    {
        var sc = await db.Scholarships.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (sc is null) return TypedResults.NotFound();
        sc.Status = "revoked";
        sc.RevokedAt = DateTimeOffset.UtcNow;
        sc.RevokedByAdminId = http.UserId();
        sc.UpdatedAt = sc.RevokedAt.Value;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(sc);
    }

    // ── Affiliates ─────────────────────────────────────────────────

    private static async Task<Ok<List<Affiliate>>> ListAffiliates(LearnerDbContext db, CancellationToken ct)
    {
        var rows = await db.Affiliates.OrderBy(a => a.OwnerName).ToListAsync(ct);
        return TypedResults.Ok(rows);
    }

    private static async Task<Results<Ok<Affiliate>, ApiErrorResult>> CreateAffiliate(AffiliateUpsertRequest request, LearnerDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.OwnerName))
        {
            return new ApiErrorResult(400, "affiliate_code_owner_required", "Code and ownerName are required.");
        }
        var dup = await db.Affiliates.AnyAsync(a => a.Code == request.Code, ct);
        if (dup) return new ApiErrorResult(400, "affiliate_code_in_use", "Affiliate code already in use.");

        var now = DateTimeOffset.UtcNow;
        var affiliate = new Affiliate
        {
            Id = Guid.NewGuid().ToString("N"),
            Code = request.Code,
            OwnerName = request.OwnerName,
            ContactEmail = request.ContactEmail,
            CommissionPercent = request.CommissionPercent,
            CookieDays = request.CookieDays ?? 30,
            PayoutThresholdAmount = request.PayoutThresholdAmount,
            PayoutCurrency = (request.PayoutCurrency ?? "USD").ToUpperInvariant(),
            PayoutMethod = request.PayoutMethod ?? "bank_transfer",
            Status = "active",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Affiliates.Add(affiliate);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(affiliate);
    }

    private static async Task<Results<Ok<Affiliate>, NotFound>> UpdateAffiliate(string id, AffiliateUpsertRequest request, LearnerDbContext db, CancellationToken ct)
    {
        var row = await db.Affiliates.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (row is null) return TypedResults.NotFound();
        row.OwnerName = request.OwnerName;
        row.ContactEmail = request.ContactEmail;
        row.CommissionPercent = request.CommissionPercent;
        row.CookieDays = request.CookieDays ?? row.CookieDays;
        row.PayoutThresholdAmount = request.PayoutThresholdAmount;
        row.PayoutCurrency = (request.PayoutCurrency ?? row.PayoutCurrency).ToUpperInvariant();
        row.PayoutMethod = request.PayoutMethod ?? row.PayoutMethod;
        row.Status = request.Status ?? row.Status;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(row);
    }

    // ── Dunning + metrics (read-only) ──────────────────────────────

    private static async Task<Ok<List<DunningCampaign>>> ListDunningCampaigns(LearnerDbContext db, [FromQuery] string? status, CancellationToken ct)
    {
        var q = db.DunningCampaigns.AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(c => c.Status == status);
        return TypedResults.Ok(await q.OrderByDescending(c => c.StartedAt).Take(200).ToListAsync(ct));
    }

    private static async Task<Ok<List<BillingMetricDaily>>> ReadMetrics(IBillingMetricsService service, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? code, [FromQuery] string? region, CancellationToken ct)
    {
        var rows = await service.ReadAsync(from, to, code, region, ct);
        return TypedResults.Ok(rows.ToList());
    }

    private static async Task<Ok<string>> RollupMetrics(IBillingMetricsService service, [FromQuery] DateOnly? date, CancellationToken ct)
    {
        var target = date ?? DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
        await service.RollupAsync(target, ct);
        return TypedResults.Ok($"Rolled up {target:yyyy-MM-dd}.");
    }
}

// ── DTOs ────────────────────────────────────────────────────────────

/// <summary>
/// A manual-payment claim. <c>Method</c> and a finished proof upload are required on the SERVER:
/// <c>ProofId</c> (the id returned by <c>POST /v1/billing/manual-payments/proofs</c>) or, for older clients,
/// <c>ProofBase64</c>. <c>Reference</c> and <c>CandidateWhatsApp</c> are optional; the amount, items and name are
/// taken from the saved checkout order and the registered account.
/// </summary>
public sealed record ManualPaymentSubmitRequestDto(
    string? QuoteId,
    decimal AmountAmount,
    string Currency,
    string Method,
    string? Reference,
    string? ProofUrl,
    string? ProofBase64,
    string CandidateFullName,
    string CandidateEmail,
    string? CandidateWhatsApp,
    string CourseName,
    string? CourseId,
    string PaymentCategory,
    string? ProofId = null);

public sealed record ManualPaymentProofUploadDto(string ProofId, string ContentType, long SizeBytes);

public sealed record ManualPaymentOrderItemDto(
    string Kind,
    string Code,
    string Name,
    int Quantity,
    decimal ListAmount,
    decimal DiscountAmount,
    decimal PayableAmount);

/// <summary>The immutable checkout order a proof is for: every item, the discount and the total, as the server priced it.</summary>
public sealed record ManualPaymentOrderDto(
    string OrderId,
    string Currency,
    IReadOnlyList<ManualPaymentOrderItemDto> Items,
    decimal SubtotalAmount,
    decimal DiscountAmount,
    decimal TotalAmount,
    string? CouponCode,
    ManualPaymentPayableDto? Payable = null,
    // open | receipt_pending | paid: what is already known about the money for this order or a duplicate of it.
    string PaymentState = "open",
    string? CoveringOrderId = null)
{
    public static ManualPaymentOrderDto From(ManualPaymentOrderSummary order) => new(
        order.OrderId,
        order.Currency,
        order.Items
            .Select(i => new ManualPaymentOrderItemDto(i.Kind, i.Code, i.Name, i.Quantity, i.ListAmount, i.DiscountAmount, i.PayableAmount))
            .ToList(),
        order.SubtotalAmount,
        order.DiscountAmount,
        order.TotalAmount,
        order.CouponCode);
}

/// <summary>Client view of a proof row. Carries <see cref="HasProof"/> rather than the
/// storage key — <c>ProofUrl</c> is an internal <c>IFileStorage</c> path and handing it to
/// a client leaks the layout of the proof bucket. Fetch the file itself from
/// <c>GET /v1/admin/billing/manual-payments/{id}/proof</c>.</summary>
public sealed record ManualPaymentDto(
    string Id,
    string UserId,
    decimal AmountAmount,
    string Currency,
    string Method,
    string Reference,
    bool HasProof,
    string Kind,
    string? Gateway,
    string? ProfessionId,
    DateTimeOffset? ProofWaivedAt,
    string? ProofWaiverReason,
    string Status,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt,
    string? AdminNotes,
    string CandidateFullName,
    string CandidateEmail,
    string CandidateWhatsApp,
    string CourseName,
    string? CourseId,
    string PaymentCategory,
    string? AccessGrantedSubscriptionId,
    string? FulfilmentStatus,
    string? QuoteId,
    string? ProofId = null,
    string? OrderId = null,
    ManualPaymentOrderDto? Order = null,
    string? MethodLabel = null,
    string? ReceivingAccount = null,
    string? ShareMessage = null,
    string? WhatsAppUrl = null,
    // Ads funnel (spec 1 Dec 2026): what the method is paid in, and (admin list only) source, campaign, registration,
    // activation and the number of admin alerts sent for the order.
    decimal? PayableAmount = null,
    string? PayableCurrency = null,
    decimal? FxRate = null,
    string? Source = null,
    string? Campaign = null,
    string? RegistrationStatus = null,
    string? ActivationStatus = null,
    int? AlertsSent = null)
{
    public static ManualPaymentDto FromEntity(ManualPaymentRequest r, string? fulfilmentStatus = null, ManualPaymentOrderView? view = null) => new(
        r.Id,
        r.UserId,
        r.AmountAmount,
        r.Currency,
        r.Method,
        r.Reference,
        !string.IsNullOrWhiteSpace(r.ProofUrl),
        r.Kind,
        r.Gateway,
        r.ProfessionId,
        r.ProofWaivedAt,
        r.ProofWaiverReason,
        r.Status,
        r.SubmittedAt,
        r.ReviewedAt,
        r.AdminNotes,
        r.CandidateFullName,
        r.CandidateEmail,
        r.CandidateWhatsApp,
        r.CourseName,
        r.CourseId,
        r.PaymentCategory,
        r.AccessGrantedSubscriptionId,
        fulfilmentStatus,
        r.QuoteId,
        r.Kind == PaymentProofKinds.LearnerUpload ? r.Id : null,
        view?.Order.OrderId,
        view is null ? null : ManualPaymentOrderDto.From(view.Order),
        view?.MethodLabel,
        view?.ReceivingAccount,
        view?.ShareMessage,
        view?.WhatsAppUrl,
        r.PayableAmount,
        r.PayableCurrency,
        r.FxRate);
}

/// <summary>What a manual method asks the customer to transfer when it differs from the order currency (for example EGP).</summary>
public sealed record ManualPaymentPayableDto(decimal Amount, string Currency, decimal FxRate);

public sealed record ManualPaymentListResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<ManualPaymentDto> Items);

/// <summary>A paid order awaiting an admin hand-over, with everything the admin needs to
/// complete it (the WhatsApp access link / delivery instructions) and the proof behind it.</summary>
public sealed record PendingFulfilmentDto(
    string SubscriptionId,
    string UserId,
    string DisplayName,
    string Email,
    string PlanCode,
    string PlanName,
    string DeliveryMethod,
    string? TelegramInviteUrl,
    string? DeliveryInstructions,
    string Status,
    string FulfilmentStatus,
    DateTimeOffset StartedAt,
    DateTimeOffset ChangedAt,
    ManualPaymentDto? Proof,
    bool WebAccessReleased = false,
    bool ExternalOnly = false,
    decimal Amount = 0,
    string Currency = "AUD",
    string? Gateway = null,
    string? TransactionId = null,
    string? PaymentMethod = null,
    DateTimeOffset? PaidAt = null,
    string? OrderId = null,
    string PaymentStatus = "completed");

/// <summary><c>InvoiceId</c> is <c>null</c> for a free (zero-price) order, which has
/// nothing to invoice.</summary>
public sealed record EnsureInvoiceResponse(string? InvoiceId);

/// <param name="Notes">Admin note; the REASON when rejecting (required for a learner-uploaded proof - the learner sees it).</param>
/// <param name="FundsConfirmed">The admin confirms the money has reached OET. Required for approving a learner-uploaded proof: a screenshot alone never activates anything.</param>
public sealed record ApproveRejectRequest(string? Notes, bool FundsConfirmed = false);

/// <summary>Optional scope for the existing-buyer access repair: only these learners (empty = every affected learner).</summary>
public sealed record PaidAccessReconcileRequest(List<string>? UserIds);

public sealed record ManualPaymentStatusRequest(string Status, string? Notes);

public sealed record ManualPaymentWaiveProofRequest(string? Reason);

public sealed record ScholarshipGrantRequest(
    string UserId,
    string Reason,
    string AccessTier,
    string? EntitlementsJson,
    DateTimeOffset? ExpiresAt,
    string? AdminNotes);

public sealed record AffiliateUpsertRequest(
    string Code,
    string OwnerName,
    string ContactEmail,
    decimal CommissionPercent,
    int? CookieDays,
    decimal PayoutThresholdAmount,
    string? PayoutCurrency,
    string? PayoutMethod,
    string? Status);

file static class BillingExpansionHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    internal static string AdminId(this HttpContext httpContext)
        => httpContext.UserId();

    internal static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
