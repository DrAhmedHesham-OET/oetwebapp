using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Conversation.Tts;

using static OetLearner.Api.Endpoints.AdminEndpoints;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin billing operations: freeze management, /billing plans, add-ons, coupons, subscriptions, invoices, refunds, wallet and reconciliation, score-guarantee claims, credit lifecycle, subscription health and the free tier.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminBillingOpsEndpoints
{
    internal static RouteGroupBuilder MapAdminBillingOps(this RouteGroupBuilder admin)
    {
        // ── Freeze Management (billing/user lifecycle) ─────────────────
        admin.MapGet("/freeze/overview", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreezeOverviewAsync(ct)))
            .WithAdminRead("AdminFreezeRead");
        admin.MapPut("/freeze/policy", async (HttpContext http, FreezePolicyRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateFreezePolicyAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/manual", async (HttpContext http, FreezeManualCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateManualFreezeAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/approve", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApproveFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/reject", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RejectFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/end", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.EndFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        admin.MapPost("/freeze/{freezeId}/force-end", async (string freezeId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceEndFreezeAsync(http.AdminId(), http.AdminName(), freezeId, request, ct)))
            .WithAdminWrite("AdminFreezeWrite");
        // Owner handover 2 Nov 2026 (Part D): one row per freeze per paused entitlement, for the sign-off audit.
        admin.MapGet("/freeze/audit-export", async (AdminService service, CancellationToken ct) =>
            {
                var csv = await service.ExportFreezeAuditCsvAsync(ct);
                return Results.File(
                    System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(),
                    "text/csv; charset=utf-8",
                    $"freeze-entitlement-audit-{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}.csv");
            })
            .WithAdminRead("AdminFreezeRead");

        // ── Billing ─────────────────────────────────────────

        admin.MapAdminNativeIapEndpoints();

        admin.MapGet("/billing/plans", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingPlansAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/plans", async (HttpContext http, AdminBillingPlanCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingPlanAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // One-shot backfill: synthesize a "Paid" invoice for every paid subscription
        // that lacks one (e.g. admin-granted or non-checkout purchases). Idempotent.
        admin.MapPost("/billing/backfill-invoices", async (LearnerService service, CancellationToken ct)
            => Results.Ok(await service.BackfillSubscriptionInvoicesAsync(ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // Owner decision 2 (11 Oct 2026): the Sami price increase, previewed and applied from one
        // audited table. POST only changes plans still at their list price; see AdminService.SamiPricing.
        admin.MapGet("/billing/sami-pricing", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSamiPricingAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/sami-pricing/apply", async (HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApplySamiPricingAsync(http.AdminId(), http.AdminName(), ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/plans/{planId}", async (string planId, HttpContext http, AdminBillingPlanUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingPlanAsync(http.AdminId(), http.AdminName(), planId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/plans/{planId}", async (string planId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingPlanAsync(http.AdminId(), http.AdminName(), planId, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/plans/{planId}/versions", async (string planId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingPlanVersionsAsync(planId, ct)))
            .WithAdminRead("AdminBillingRead");

        // Wallet top-up tiers — DB-backed CMS for the tiers shown on /billing.
        // Falls back to BillingOptions.Wallet.TopUpTiers when no DB rows exist.
        admin.MapGet("/billing/wallet-tiers", async (AdminWalletTierService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/billing/wallet-tiers", async (HttpContext http, AdminWalletTierReplaceRequest request, AdminWalletTierService service, AdminService adminService, CancellationToken ct) =>
            {
                try
                {
                    var result = await service.ReplaceAsync(http.AdminId(), http.AdminName(), request, ct);
                    return Results.Ok(result);
                }
                catch (AdminWalletTierValidationException ex)
                {
                    return Results.BadRequest(new
                    {
                        code = "wallet_tier_invalid",
                        message = ex.Message,
                        errors = ex.Errors,
                    });
                }
            })
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPost("/billing/wallets/spend", async (HttpContext http, AdminWalletSpendRequest request, WalletService service, CancellationToken ct) =>
        {
            try
            {
                var transaction = await service.DebitAsync(
                    request.WalletId,
                    request.Amount,
                    "manual_adjustment",
                    "manual",
                    request.ReferenceId,
                    request.Reason,
                    http.AdminId(),
                    request.IdempotencyKey,
                    ct);
                return Results.Ok(new
                {
                    transaction.Id,
                    transaction.WalletId,
                    transaction.Amount,
                    transaction.BalanceAfter,
                    transaction.ReferenceId,
                    transaction.CreatedAt
                });
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "wallet_spend_invalid", ApiErrorResult.SafeMessage(ex, "The wallet spend request is invalid.")) { Exception = ex };
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(409, "wallet_spend_not_allowed", ApiErrorResult.SafeMessage(ex, "The wallet spend is not allowed.")) { Exception = ex };
            }
        })
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapGet("/billing/add-ons", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingAddOnsAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/add-ons", async (HttpContext http, AdminBillingAddOnCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingAddOnAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/add-ons/{addOnId}", async (string addOnId, HttpContext http, AdminBillingAddOnUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingAddOnAsync(http.AdminId(), http.AdminName(), addOnId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/add-ons/{addOnId}", async (string addOnId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingAddOnAsync(http.AdminId(), http.AdminName(), addOnId, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/add-ons/{addOnId}/versions", async (string addOnId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingAddOnVersionsAsync(addOnId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/content", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingContentAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/billing/content", async (HttpContext http, AdminBillingContentReplaceRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReplaceBillingContentAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapDelete("/billing/content/{key}", async (string key, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteBillingContentAsync(http.AdminId(), http.AdminName(), key, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // Checkout promo box (owner brief 21 Nov 2026): campaigns, featured campaign, on/off and displayed text, all managed here.
        admin.MapGet("/billing/checkout-promo", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetCheckoutPromoAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/billing/checkout-promo", async (HttpContext http, AdminCheckoutPromoRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SaveCheckoutPromoAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/coupons", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.GetBillingCouponsAsync(status, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/coupons", async (HttpContext http, AdminBillingCouponCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateBillingCouponAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapPut("/billing/coupons/{couponId}", async (string couponId, HttpContext http, AdminBillingCouponUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateBillingCouponAsync(http.AdminId(), http.AdminName(), couponId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // ── Admin Panel > Marketing > Discount Codes (owner handover 2 Nov 2026, Part C) ──
        // Create and edit use POST/PUT /billing/coupons above. These add the campaign list with its KPIs, the product picker, the
        // lifecycle actions (publish, pause, resume, stop, duplicate, delete), the audit trail and the evidence-grade report + export.
        admin.MapGet("/billing/discount-codes", async (AdminService service, CancellationToken ct, string? status, string? search)
            => Results.Ok(await service.GetDiscountCodesAsync(status, search, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/discount-codes/catalogue", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetDiscountCodeCatalogueAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/discount-codes/report", async (AdminService service, CancellationToken ct,
            string? couponId, string? dateFrom, string? dateTo, string? status, string? product, string? profession,
            string? paymentMethod, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetDiscountCodeReportAsync(
                DiscountReportFilter.FromQuery(couponId, dateFrom, dateTo, status, product, profession, paymentMethod, search),
                page ?? 1,
                pageSize ?? 50,
                ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/discount-codes/report/export", async (HttpContext http, AdminService service, CancellationToken ct,
            string? couponId, string? dateFrom, string? dateTo, string? status, string? product, string? profession,
            string? paymentMethod, string? search, string? format) =>
        {
            var file = await service.ExportDiscountCodeReportAsync(
                DiscountReportFilter.FromQuery(couponId, dateFrom, dateTo, status, product, profession, paymentMethod, search),
                format ?? "csv",
                http.AdminName(),
                ct);
            return Results.File(file.Bytes, file.ContentType, fileDownloadName: file.FileName);
        }).WithAdminRead("AdminBillingRead");

        // One campaign's summary as a one-to-two page PDF: the same report rows, totals and failed-attempt counts as the CSV/Excel export above.
        admin.MapGet("/billing/discount-codes/report/summary-pdf", async (HttpContext http, AdminService service, CancellationToken ct,
            string? couponId, string? dateFrom, string? dateTo, string? status, string? product, string? profession,
            string? paymentMethod, string? search) =>
        {
            var file = await service.ExportDiscountCampaignSummaryPdfAsync(
                DiscountReportFilter.FromQuery(couponId, dateFrom, dateTo, status, product, profession, paymentMethod, search),
                http.AdminName(),
                ct);
            return Results.File(file.Bytes, file.ContentType, fileDownloadName: file.FileName);
        }).WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/discount-codes/{couponId}", async (string couponId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetDiscountCodeAsync(couponId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/discount-codes/{couponId}/audit", async (string couponId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetDiscountCodeAuditAsync(couponId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/discount-codes/{couponId}/{action}", async (string couponId, string action, HttpContext http, AdminDiscountCodeActionRequest? request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RunDiscountCodeActionAsync(http.AdminId(), http.AdminName(), couponId, action, request ?? new AdminDiscountCodeActionRequest(), ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/billing/coupons/{couponId}/versions", async (string couponId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingCouponVersionsAsync(couponId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/subscriptions", async (AdminService service, CancellationToken ct, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingSubscriptionsAsync(status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        // Subscription lifecycle (admin manual actions). Each route mutates a single
        // Subscription row in-process, writes one AuditEvent, and returns the canonical
        // projection so the UI can update the row without a refetch.
        // Manual subscription = the same grant as User Management > Packages (idempotent, profession-checked, whole bundle,
        // explicit exam mode), never a second, thinner code path. Returns the learner's refreshed access.
        admin.MapPost("/billing/subscriptions", async (HttpContext http, AdminSubscriptionCreateRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService allocation, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.UserId))
            {
                throw ApiException.Validation("user_required", "A learner user id is required.");
            }

            return Results.Ok(await allocation.GrantPackageAsync(
                http.AdminId(),
                http.AdminName(),
                request.UserId.Trim(),
                new AdminUserAccessPackageRequest(
                    request.PlanCode,
                    StartsAt: null,
                    ExpiresAt: null,
                    MakePrimary: false,
                    request.GrantIncludedCredits,
                    request.OverrideProfessionMismatch,
                    request.ExamMode,
                    request.Reason),
                ct));
        })
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/change-plan", async (string subscriptionId, HttpContext http, AdminSubscriptionChangePlanRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ChangeSubscriptionPlanAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/extend", async (string subscriptionId, HttpContext http, AdminSubscriptionExtendRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ExtendSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/cancel", async (string subscriptionId, HttpContext http, AdminSubscriptionCancelRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CancelSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/reactivate", async (string subscriptionId, HttpContext http, AdminSubscriptionReactivateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReactivateSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/status", async (string subscriptionId, HttpContext http, AdminSubscriptionStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetSubscriptionStatusAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/approve-freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApproveSubscriptionFreezeAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/reject-freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RejectSubscriptionFreezeAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/freeze", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdminFreezeSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/resume", async (string subscriptionId, HttpContext http, FreezeActionRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdminResumeSubscriptionAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/billing/subscriptions/{subscriptionId}/entitlements", async (string subscriptionId, HttpContext http, AdminSubscriptionEntitlementAdjustRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdjustSubscriptionEntitlementsAsync(http.AdminId(), http.AdminName(), subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapGet("/billing/entitlement-diagnostics", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingEntitlementDiagnosticsAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/redemptions", async (AdminService service, CancellationToken ct, string? couponCode, string? userId, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingCouponRedemptionsAsync(couponCode, userId, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices", async (AdminService service, CancellationToken ct,
            string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingInvoicesAsync(status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices/{invoiceId}/evidence", async (string invoiceId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingInvoiceEvidenceAsync(invoiceId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/invoices/{invoiceId}/download", async (string invoiceId, AdminService service, CancellationToken ct) =>
        {
            var file = await service.GetBillingInvoiceDownloadAsync(invoiceId, ct);
            return Results.File(file.Stream, file.ContentType, fileDownloadName: file.FileName);
        }).WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/payment-transactions", async (AdminService service, CancellationToken ct,
            string? status, string? gateway, string? transactionType, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingPaymentTransactionsAsync(status, gateway, transactionType, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/billing/payment-transactions/{transactionId}/refund", async (
            string transactionId,
            HttpContext http,
            RefundIssueRequest request,
            RefundService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.IssueRefundAsync(new RefundRequest(
                    transactionId,
                    request.Amount,
                    request.Reason,
                    request.IdempotencyKey,
                    http.AdminId(),
                    http.AdminName(),
                    request.AdminNote), ct));
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "refund_invalid", ApiErrorResult.SafeMessage(ex, "The refund request is invalid.")) { Exception = ex };
            }
            catch (InvalidOperationException ex)
            {
                // PaymobGateway interpolates the provider response body into its IOE; never echo it.
                var message = ex.Message.StartsWith("Paymob refund failed", StringComparison.Ordinal)
                    ? "The payment gateway rejected the refund."
                    : ApiErrorResult.SafeMessage(ex, "The refund is not allowed for this transaction.");
                return new ApiErrorResult(409, "refund_not_allowed", message) { Exception = ex };
            }
        })
            .WithAdminWrite("AdminBillingRefundWrite");

        admin.MapGet("/billing/disputes", async (LearnerDbContext db, CancellationToken ct,
            string? status, string? gateway, string? search, int? page, int? pageSize) =>
        {
            var currentPage = Math.Max(1, page ?? 1);
            var take = Math.Clamp(pageSize ?? 20, 1, 100);
            var query = db.PaymentDisputes.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(status))
            {
                query = query.Where(dispute => dispute.Status == status);
            }
            if (!string.IsNullOrWhiteSpace(gateway))
            {
                query = query.Where(dispute => dispute.Gateway == gateway);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(dispute => dispute.GatewayDisputeId.Contains(search) || dispute.PaymentTransactionId.Contains(search) || dispute.LearnerUserId.Contains(search));
            }

            var total = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(dispute => dispute.UpdatedAt)
                .Skip((currentPage - 1) * take)
                .Take(take)
                .Select(dispute => new
                {
                    dispute.Id,
                    dispute.PaymentTransactionId,
                    dispute.LearnerUserId,
                    dispute.SubscriptionId,
                    dispute.Gateway,
                    dispute.GatewayDisputeId,
                    dispute.Status,
                    dispute.Reason,
                    dispute.AmountDisputed,
                    dispute.Currency,
                    dispute.EntitlementsFrozen,
                    dispute.OpenedAt,
                    dispute.FundsWithdrawnAt,
                    dispute.ResolvedAt,
                    dispute.CreatedAt,
                    dispute.UpdatedAt
                })
                .ToListAsync(ct);

            return Results.Ok(new { items, page = currentPage, pageSize = take, total });
        })
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/billing/provider-lifecycle-signals", async (AdminService service, CancellationToken ct,
            string? gateway, string? category, string? processingStatus, string? verificationStatus, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetBillingProviderLifecycleSignalsAsync(gateway, category, processingStatus, verificationStatus, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        // ── Score Guarantee Claims ──────────────────────

        admin.MapGet("/score-guarantee-claims", async (AdminService service, CancellationToken ct,
            string? status, int? page, int? pageSize)
            => Results.Ok(await service.GetScoreGuaranteeClaimsAsync(status, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/score-guarantee-claims/{pledgeId}/review", async (string pledgeId, HttpContext http,
            AdminScoreGuaranteeReviewRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReviewScoreGuaranteeClaimAsync(http.AdminId(), http.AdminName(), pledgeId, request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        // ── B2: Credit Lifecycle Policy ─────────────────

        admin.MapGet("/credit-lifecycle", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetCreditLifecyclePolicyAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // Management review 8 Dec 2026 (Study Plan decision 5): read-only audit of paper credits behind blank papers. Writes nothing.
        admin.MapGet("/credit-lifecycle/blank-papers", async (OetLearner.Api.Data.LearnerDbContext db, CancellationToken ct)
            => Results.Ok(await OetLearner.Api.Services.Performance.BlankPaperCreditAudit.RunAsync(db, ct)))
            .WithAdminRead("AdminBillingRead");

        // ── R4: Subscription Health ─────────────────────

        admin.MapGet("/analytics/subscription-health", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSubscriptionHealthAsync(ct)))
            .WithAdminRead("AdminContentRead");

        // ── Free Tier Management ────────────────────────────

        admin.MapGet("/free-tier", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreeTierConfigAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/free-tier", async (HttpContext http, AdminFreeTierConfigUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateFreeTierConfigAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/free-tier/content", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetFreeTierContentAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/free-tier/content", async (
            HttpContext http,
            AdminFreeTierContentSelectionUpdateRequest request,
            AdminService service,
            CancellationToken ct)
            => Results.Ok(await service.UpdateFreeTierContentAsync(
                http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminBillingCatalogWrite");

        admin.MapGet("/free-tier/usage-stats", async (AdminService service, CancellationToken ct,
            int? page, int? pageSize)
            => Results.Ok(await service.GetFreeTierUsageStatsAsync(page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminBillingRead");

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
