namespace OetLearner.Api.Contracts;

public record BillingQuoteRequest(
    string ProductType,
    int Quantity,
    string? PriceId,
    string? CouponCode = null,
    List<string>? AddOnCodes = null,
    string? ParentSubscriptionId = null,
    CartBeneficiaryInput? Beneficiary = null,
    // Ads funnel (1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md section 7.6): where the order started, the permitted campaign
    // attribution and the currency the customer was shown. All optional; the server validates and allow-lists every value.
    string? Source = null,
    Dictionary<string, string?>? Attribution = null,
    string? DisplayCurrency = null,
    string? Country = null,
    // Tutor Book "Digital edition coming soon" offer (owner brief 8 Dec 2026): "tutorbook-digital" when the order comes from the
    // learner Tutor Book page. Validated by the server (offer open, order contains the £45 package, no reservation yet).
    string? Offer = null);

/// <summary>The price the customer was shown in another currency (ads funnel); the charge stays in the quote currency.</summary>
public record BillingQuoteDisplay(string Currency, decimal Amount, decimal FxRate);

/// <summary>
/// The candidate an order is for when the buyer is not that candidate (owner brief 13 Nov 2026: "a buyer may also be purchasing
/// for a friend"). The order is accepted and paid, but nothing is granted to the buyer: it is held for an explicit admin
/// assignment to the right account.
/// </summary>
public record CartBeneficiaryInput(string? Name, string? Email, string? Note);

// Amount is the line's price BEFORE any code. With a discount code, DiscountAmount is what the code takes off this line and
// PayableAmount what is left to pay (both null on a line the code does not touch or when no code is applied).
public record BillingQuoteLineItem(
    string Kind,
    string Code,
    string Name,
    decimal Amount,
    string Currency,
    int Quantity,
    string? Description = null,
    decimal? DiscountAmount = null,
    decimal? PayableAmount = null);

public record BillingQuoteResponse(
    string QuoteId,
    string Status,
    string Currency,
    decimal SubtotalAmount,
    decimal DiscountAmount,
    decimal TotalAmount,
    string? PlanCode,
    string? CouponCode,
    IReadOnlyList<string> AddOnCodes,
    IReadOnlyList<BillingQuoteLineItem> Items,
    DateTimeOffset ExpiresAt,
    string Summary,
    Dictionary<string, object?> Validation,
    // Ads funnel (1 Dec 2026): the price shown in the customer's display currency (null = same as Currency) and the order source.
    BillingQuoteDisplay? Display = null,
    string? Source = null);

public record BillingPaymentStatusResponse(
    string Status,
    string? QuoteId,
    string? CheckoutSessionId,
    string? ProductType,
    string? TargetPlanId,
    IReadOnlyList<string> AddOnCodes,
    IReadOnlyList<BillingQuoteLineItem> Items,
    decimal TotalAmount,
    string Currency,
    string? InvoiceId,
    string? SubscriptionId,
    string? FailureReason,
    DateTimeOffset? FulfilledAt,
    DateTimeOffset? ExpiresAt,
    bool ManualDeliveryRequired,
    string? WhatsAppUrl,
    bool VerificationRequired = false,
    string? VerificationWhatsAppUrl = null,
    string? VerificationMessage = null,
    // Ads funnel (1 Dec 2026): the payment is verified but nothing is granted until the customer completes registration.
    bool ActivationHeldForSetup = false);

public record NativeIapProductMappingUpsertRequest(
    string Platform,
    string StoreProductId,
    string TargetType,
    string TargetId,
    bool IsActive,
    string? DisplayName = null);

public record NativeIapProductMappingResponse(
    string Id,
    string Platform,
    string StoreProductId,
    string TargetType,
    string TargetId,
    bool IsActive,
    string? DisplayName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record NativeIapReceiptValidationRequest(
    string Platform,
    string ReceiptToken,
    string? StoreProductId = null);

public record NativeIapReceiptValidationResponse(
    bool IsValid,
    bool EntitlementGranted,
    string Code,
    string Message);

public record AdminBillingCatalogSubjectResponse(
    string Kind,
    string Id,
    string Code,
    string Name,
    string? ActiveVersionId,
    int? ActiveVersionNumber,
    string? LatestVersionId,
    int? LatestVersionNumber,
    int VersionCount);

public record AdminBillingCatalogVersionResponse(
    string Id,
    string ParentId,
    int VersionNumber,
    string Code,
    string Name,
    string Description,
    string Status,
    bool IsActive,
    bool IsLatest,
    string? CreatedByAdminId,
    string? CreatedByAdminName,
    DateTimeOffset CreatedAt,
    Dictionary<string, object?> Summary);

public record AdminBillingCatalogVersionHistoryResponse(
    AdminBillingCatalogSubjectResponse Subject,
    IReadOnlyList<AdminBillingCatalogVersionResponse> Items);

public record AdminBillingEntitlementDiagnosticsSummaryResponse(
    int InvalidAiQuotaMappings,
    int MissingPlanSubscriptions,
    int FallbackMappings,
    int LegacyContentShape,
    int TotalWarnings);

public record AdminBillingEntitlementDiagnosticExampleResponse(
    string SubjectType,
    string SubjectId,
    string SubjectCode,
    string SubjectName,
    string Message,
    Dictionary<string, string> Metadata);

public record AdminBillingEntitlementDiagnosticCheckResponse(
    string Key,
    string Label,
    string Severity,
    int Count,
    IReadOnlyList<AdminBillingEntitlementDiagnosticExampleResponse> Examples);

public record AdminBillingEntitlementDiagnosticsResponse(
    DateTimeOffset GeneratedAt,
    AdminBillingEntitlementDiagnosticsSummaryResponse Summary,
    IReadOnlyList<AdminBillingEntitlementDiagnosticCheckResponse> Checks);

public record AdminBillingInvoiceEvidenceInvoiceResponse(
    string Id,
    string UserId,
    string UserName,
    decimal Amount,
    string Currency,
    string Status,
    string Description,
    DateTimeOffset IssuedAt,
    string? PlanVersionId,
    Dictionary<string, string> AddOnVersionIds,
    string? CouponVersionId,
    string? QuoteId,
    string? CheckoutSessionId,
    string? SubscriptionId,
    string Source);

public record AdminBillingInvoiceEvidenceQuoteResponse(
    string Id,
    string Status,
    string Currency,
    decimal SubtotalAmount,
    decimal DiscountAmount,
    decimal TotalAmount,
    string? PlanCode,
    string? CouponCode,
    IReadOnlyList<string> AddOnCodes,
    IReadOnlyList<BillingQuoteLineItem> Items,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string? CheckoutSessionId,
    string? PlanVersionId,
    Dictionary<string, string> AddOnVersionIds,
    string? CouponVersionId,
    string Summary);

public record AdminBillingInvoiceEvidencePaymentResponse(
    string Id,
    string Gateway,
    string GatewayTransactionId,
    string TransactionType,
    string Status,
    decimal Amount,
    string Currency,
    string ProductType,
    string ProductId,
    string? QuoteId,
    string? PlanVersionId,
    Dictionary<string, string> AddOnVersionIds,
    string? CouponVersionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record AdminBillingInvoiceEvidenceRedemptionResponse(
    string Id,
    string CouponCode,
    string? CouponId,
    string? CouponVersionId,
    string UserId,
    string? QuoteId,
    string? CheckoutSessionId,
    string? SubscriptionId,
    decimal DiscountAmount,
    string Currency,
    string Status,
    DateTimeOffset RedeemedAt);

public record AdminBillingInvoiceEvidenceSubscriptionItemResponse(
    string Id,
    string SubscriptionId,
    string ItemType,
    string ItemCode,
    string? AddOnVersionId,
    int Quantity,
    string Status,
    string? QuoteId,
    string? CheckoutSessionId,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt);

public record AdminBillingInvoiceEvidenceEventResponse(
    string Id,
    string EventType,
    string EntityType,
    string EntityId,
    string? SubscriptionId,
    string? QuoteId,
    DateTimeOffset OccurredAt);

/// <summary>Evidence view of the manual-proof (bank transfer / gateway-receipt) row backing
/// a "manual_proof"-source invoice — a trimmed mirror of <c>ManualPaymentDto</c> carrying
/// only what this evidence panel needs.</summary>
public record AdminBillingInvoiceEvidenceProofResponse(
    string Id,
    string Method,
    string Kind,
    string? Gateway,
    string Reference,
    string Status,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? ReviewedAt);

public record AdminBillingInvoiceEvidenceCatalogAnchorResponse(
    string? PlanVersionId,
    Dictionary<string, string> AddOnVersionIds,
    string? CouponVersionId,
    string Source);

public record AdminBillingInvoiceEvidenceResponse(
    AdminBillingInvoiceEvidenceInvoiceResponse Invoice,
    AdminBillingInvoiceEvidenceQuoteResponse? Quote,
    IReadOnlyList<AdminBillingInvoiceEvidencePaymentResponse> Payments,
    AdminBillingInvoiceEvidenceProofResponse? Proof,
    IReadOnlyList<AdminBillingInvoiceEvidenceRedemptionResponse> Redemptions,
    IReadOnlyList<AdminBillingInvoiceEvidenceSubscriptionItemResponse> SubscriptionItems,
    IReadOnlyList<AdminBillingInvoiceEvidenceEventResponse> Events,
    AdminBillingInvoiceEvidenceCatalogAnchorResponse CatalogAnchors,
    IReadOnlyList<string> NotRecorded,
    IReadOnlyList<string> IntegrityFlags);

public record AdminBillingPaymentTransactionResponse(
    string Id,
    string LearnerUserId,
    string LearnerName,
    string Gateway,
    string GatewayTransactionId,
    string TransactionType,
    string Status,
    decimal Amount,
    string Currency,
    string ProductType,
    string ProductId,
    string? QuoteId,
    string? PlanVersionId,
    Dictionary<string, string> AddOnVersionIds,
    string? CouponVersionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record AdminBillingPaymentTransactionListResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<AdminBillingPaymentTransactionResponse> Items);

public record AdminBillingProviderLifecycleSignalsSummaryResponse(
    int TotalSignals,
    int FailedSignals,
    int UnverifiedSignals,
    int UnmatchedSignals,
    int RefundSignals,
    int DisputeSignals,
    int CancellationSignals);

public record AdminBillingProviderLifecycleLocalIdsResponse(
    IReadOnlyList<string> PaymentTransactionIds,
    IReadOnlyList<string> InvoiceIds,
    IReadOnlyList<string> QuoteIds,
    IReadOnlyList<string> SubscriptionIds,
    IReadOnlyList<string> BillingEventIds);

public record AdminBillingProviderLifecycleSignalResponse(
    string Id,
    string Source,
    string Category,
    string CorrelationStatus,
    string Confidence,
    string Gateway,
    string EventType,
    string MaskedProviderEventId,
    string? MaskedProviderTransactionId,
    string ProcessingStatus,
    string VerificationStatus,
    string? NormalizedStatus,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ProcessedAt,
    AdminBillingProviderLifecycleLocalIdsResponse LinkedLocalIds,
    int BillingEventCount,
    IReadOnlyList<string> IntegrityFlags);

public record AdminBillingProviderLifecycleSignalsResponse(
    int Total,
    int Page,
    int PageSize,
    AdminBillingProviderLifecycleSignalsSummaryResponse Summary,
    IReadOnlyList<AdminBillingProviderLifecycleSignalResponse> Items);
