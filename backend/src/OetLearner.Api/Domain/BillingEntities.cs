using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// Native App Store / Play Billing product id mapping to an existing OET billing
/// catalog target. This stores no provider credentials or receipt material.
/// </summary>
public class NativeIapProductMapping
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(16)]
    public string Platform { get; set; } = default!;

    [MaxLength(192)]
    public string StoreProductId { get; set; } = default!;

    [MaxLength(32)]
    public string TargetType { get; set; } = default!;

    [MaxLength(96)]
    public string TargetId { get; set; } = default!;

    [MaxLength(128)]
    public string? DisplayName { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? CreatedByAdminId { get; set; }

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }
}

/// <summary>Managed add-on that can be sold alongside a billing plan.</summary>
public class BillingAddOn
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string Code { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    [MaxLength(1024)]
    public string Description { get; set; } = string.Empty;

    public decimal Price { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    [MaxLength(32)]
    public string Interval { get; set; } = "one_time";

    public BillingAddOnStatus Status { get; set; } = BillingAddOnStatus.Active;

    public bool IsRecurring { get; set; }

    public int DurationDays { get; set; }

    public int GrantCredits { get; set; }

    [MaxLength(2048)]
    public string GrantEntitlementsJson { get; set; } = "{}";

    [MaxLength(2048)]
    public string CompatiblePlanCodesJson { get; set; } = "[]";

    [MaxLength(64)]
    public string? ActiveVersionId { get; set; }

    [MaxLength(64)]
    public string? LatestVersionId { get; set; }

    public bool AppliesToAllPlans { get; set; } = true;

    public bool IsStackable { get; set; } = true;

    public int QuantityStep { get; set; } = 1;

    public int? MaxQuantity { get; set; }

    public int DisplayOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    // ── OET 2026 catalog fields (Wave 1 — conditional add-on eligibility) ───────────
    public decimal? OriginalPriceGbp { get; set; }

    [MaxLength(32)]
    public string AddonKind { get; set; } = string.Empty;

    public bool RequiresEligibleParent { get; set; }

    [MaxLength(32)]
    public string EligibilityFlag { get; set; } = string.Empty;

    public int LettersGranted { get; set; }
    public int SessionsGranted { get; set; }

    /// <summary>Days to push <c>Subscription.ExpiresAt</c> out by for an <c>access_extension</c> add-on. Zero for all other kinds.</summary>
    public int ExtensionDays { get; set; }

    // ── AI grading package presentation (admin-configurable) ────────────────────────
    /// <summary>
    /// Storefront group for an <c>ai_package</c> add-on: <c>full|listening|reading|writing|speaking|mock</c>.
    /// Empty falls back to code-prefix derivation. Presentational only — never read at fulfillment.
    /// </summary>
    [MaxLength(32)]
    public string AiPackageGroup { get; set; } = string.Empty;

    /// <summary>
    /// JSON array of admin-authored feature bullet strings for an <c>ai_package</c> add-on.
    /// Empty/<c>[]</c> falls back to auto-generated features. Presentational only.
    /// </summary>
    [MaxLength(4096)]
    public string AiFeaturesJson { get; set; } = "[]";
}

/// <summary>Immutable managed add-on catalog snapshot.</summary>
public class BillingAddOnVersion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string AddOnId { get; set; } = default!;

    public int VersionNumber { get; set; }

    [MaxLength(64)]
    public string Code { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    [MaxLength(1024)]
    public string Description { get; set; } = string.Empty;

    public decimal Price { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    [MaxLength(32)]
    public string Interval { get; set; } = "one_time";

    public BillingAddOnStatus Status { get; set; } = BillingAddOnStatus.Active;

    public bool IsRecurring { get; set; }

    public int DurationDays { get; set; }

    public int GrantCredits { get; set; }

    [MaxLength(2048)]
    public string GrantEntitlementsJson { get; set; } = "{}";

    [MaxLength(2048)]
    public string CompatiblePlanCodesJson { get; set; } = "[]";

    public bool AppliesToAllPlans { get; set; } = true;

    public bool IsStackable { get; set; } = true;

    public int QuantityStep { get; set; } = 1;

    public int? MaxQuantity { get; set; }

    public int DisplayOrder { get; set; }

    [MaxLength(64)]
    public string? CreatedByAdminId { get; set; }

    [MaxLength(128)]
    public string? CreatedByAdminName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ── OET 2026 catalog fields (immutable snapshot) ────────────────────────────────
    public decimal? OriginalPriceGbp { get; set; }

    [MaxLength(32)]
    public string AddonKind { get; set; } = string.Empty;

    public bool RequiresEligibleParent { get; set; }

    [MaxLength(32)]
    public string EligibilityFlag { get; set; } = string.Empty;

    public int LettersGranted { get; set; }
    public int SessionsGranted { get; set; }

    /// <summary>Days to push <c>Subscription.ExpiresAt</c> out by for an <c>access_extension</c> add-on. Zero for all other kinds.</summary>
    public int ExtensionDays { get; set; }

    // ── AI grading package presentation (immutable snapshot) ────────────────────────
    [MaxLength(32)]
    public string AiPackageGroup { get; set; } = string.Empty;

    [MaxLength(4096)]
    public string AiFeaturesJson { get; set; } = "[]";
}

/// <summary>
/// Admin-editable presentation string for the learner billing page. Key/value content
/// store so storefront copy (titles, badges, button labels) can be managed without code.
/// </summary>
public class BillingContentString
{
    [Key]
    [MaxLength(128)]
    public string Key { get; set; } = default!;

    /// <summary>Grouping for the admin editor: <c>page|plans|addons|ai|wallet|badges|buttons</c>.</summary>
    [MaxLength(64)]
    public string Section { get; set; } = string.Empty;

    [MaxLength(4000)]
    public string Value { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? Description { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }

    [MaxLength(128)]
    public string? UpdatedByAdminName { get; set; }
}

/// <summary>Promo code or discount rule that can be applied at checkout.</summary>
public class BillingCoupon
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string Code { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    [MaxLength(1024)]
    public string Description { get; set; } = string.Empty;

    public BillingDiscountType DiscountType { get; set; } = BillingDiscountType.Percentage;

    public decimal DiscountValue { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    public BillingCouponStatus Status { get; set; } = BillingCouponStatus.Draft;

    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    public int? UsageLimitTotal { get; set; }

    public int? UsageLimitPerUser { get; set; }

    public decimal? MinimumSubtotal { get; set; }

    // 8192 (was 2048): a campaign that selects many profession variants lists a lot of plan codes (migration 20270302100000).
    [MaxLength(8192)]
    public string ApplicablePlanCodesJson { get; set; } = "[]";

    [MaxLength(8192)]
    public string ApplicableAddOnCodesJson { get; set; } = "[]";

    [MaxLength(64)]
    public string? ActiveVersionId { get; set; }

    [MaxLength(64)]
    public string? LatestVersionId { get; set; }

    public bool IsStackable { get; set; }

    [MaxLength(1024)]
    public string? Notes { get; set; }

    public int RedemptionCount { get; set; }

    /// <summary>Phase 7 extension: percent_off | fixed_off | first_month_only | trial_extension_days | free_months | bogo | bundle_discount.</summary>
    [MaxLength(32)]
    public string CouponVariant { get; set; } = "percent_off";

    /// <summary>JSON metadata bag for variant-specific params (e.g. {"extensionDays":7}, {"freeMonths":1}).</summary>
    [MaxLength(2048)]
    public string VariantMetadataJson { get; set; } = "{}";

    /// <summary>JSON array of ISO 3166-1 alpha-2 country codes allowed; empty = any.</summary>
    [MaxLength(1024)]
    public string EligibleCountriesJson { get; set; } = "[]";

    public bool NewUsersOnly { get; set; }
    public bool ExistingUsersOnly { get; set; }

    public bool StackableWithReferral { get; set; }
    public bool StackableWithAffiliate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Immutable promo code or discount rule catalog snapshot.</summary>
public class BillingCouponVersion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CouponId { get; set; } = default!;

    public int VersionNumber { get; set; }

    [MaxLength(64)]
    public string Code { get; set; } = default!;

    [MaxLength(128)]
    public string Name { get; set; } = default!;

    [MaxLength(1024)]
    public string Description { get; set; } = string.Empty;

    public BillingDiscountType DiscountType { get; set; } = BillingDiscountType.Percentage;

    public decimal DiscountValue { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    public BillingCouponStatus Status { get; set; } = BillingCouponStatus.Draft;

    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    public int? UsageLimitTotal { get; set; }

    public int? UsageLimitPerUser { get; set; }

    public decimal? MinimumSubtotal { get; set; }

    [MaxLength(8192)]
    public string ApplicablePlanCodesJson { get; set; } = "[]";

    [MaxLength(8192)]
    public string ApplicableAddOnCodesJson { get; set; } = "[]";

    public bool IsStackable { get; set; }

    [MaxLength(1024)]
    public string? Notes { get; set; }

    [MaxLength(64)]
    public string? CreatedByAdminId { get; set; }

    [MaxLength(128)]
    public string? CreatedByAdminName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Redemption record for a coupon applied to a checkout or billing quote.</summary>
public class BillingCouponRedemption
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CouponCode { get; set; } = default!;

    [MaxLength(64)]
    public string? CouponId { get; set; }

    [MaxLength(64)]
    public string? CouponVersionId { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string QuoteId { get; set; } = default!;

    [MaxLength(256)]
    public string? CheckoutSessionId { get; set; }

    [MaxLength(64)]
    public string? SubscriptionId { get; set; }

    public decimal DiscountAmount { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    public BillingRedemptionStatus Status { get; set; } = BillingRedemptionStatus.Reserved;

    public DateTimeOffset RedeemedAt { get; set; }
}

/// <summary>Persisted pricing snapshot used for checkout and reconciliation.</summary>
public class BillingQuote
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string? SubscriptionId { get; set; }

    [MaxLength(64)]
    public string? PlanCode { get; set; }

    [MaxLength(64)]
    public string? PlanVersionId { get; set; }

    [MaxLength(1024)]
    public string AddOnCodesJson { get; set; } = "[]";

    [MaxLength(1024)]
    public string AddOnVersionIdsJson { get; set; } = "{}";

    [MaxLength(64)]
    public string? CouponCode { get; set; }

    [MaxLength(64)]
    public string? CouponVersionId { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    public decimal SubtotalAmount { get; set; }

    public decimal DiscountAmount { get; set; }

    public decimal TotalAmount { get; set; }

    public BillingQuoteStatus Status { get; set; } = BillingQuoteStatus.Created;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    [MaxLength(256)]
    public string? CheckoutSessionId { get; set; }

    [MaxLength(64)]
    public string? IdempotencyKey { get; set; }

    /// <summary>Links the quote to a pricing experiment assignment for conversion attribution.</summary>
    [MaxLength(64)]
    public string? ExperimentAssignmentId { get; set; }

    // 16384 (was 4096): the snapshot now also holds the per-line coupon breakdown and the amount actually collected (migration 20270302100000).
    [MaxLength(16384)]
    public string SnapshotJson { get; set; } = "{}";

    // Ads sales funnel (owner spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md). Where the order started and the permitted
    // campaign attribution, kept on the order itself so it survives OTP links, external payment apps and a later manual approval.

    /// <summary>ads_page | website | app. Null for orders created before 1 Dec 2026.</summary>
    [MaxLength(32)]
    public string? Source { get; set; }

    /// <summary>UTM values, click ids and landing path as captured on the ads page (never personal data).</summary>
    [MaxLength(4096)]
    public string? AttributionJson { get; set; }

    /// <summary>The currency the customer was shown (for example USD or EGP) when it differs from <see cref="Currency"/>.</summary>
    [MaxLength(8)]
    public string? DisplayCurrency { get; set; }

    public decimal? DisplayTotalAmount { get; set; }

    /// <summary>Units of <see cref="DisplayCurrency"/> per 1 unit of <see cref="Currency"/> used for the display amount.</summary>
    public decimal? DisplayFxRate { get; set; }

    /// <summary>
    /// True while a verified payment for this order waits for the customer to finish account setup: nothing is granted until
    /// both are true (spec: "Activate only when BOTH conditions are met"). Cleared when the held order is activated.
    /// </summary>
    public bool ActivationHeldForSetup { get; set; }

    /// <summary>
    /// The promotional offer the order was placed from, validated by the server: <c>tutorbook-digital</c> (the Tutor Book
    /// "Digital edition coming soon" offer, owner brief 8 Dec 2026). A paid order carrying it records the locked future digital
    /// access (<see cref="TutorBookDigitalReservation"/>). Null for every other order.
    /// </summary>
    [MaxLength(64)]
    public string? OfferCode { get; set; }
}

/// <summary>Billing event ledger for lifecycle and operational history.</summary>
public class BillingEvent
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string? UserId { get; set; }

    [MaxLength(64)]
    public string? SubscriptionId { get; set; }

    [MaxLength(64)]
    public string? QuoteId { get; set; }

    [MaxLength(64)]
    public string EventType { get; set; } = default!;

    [MaxLength(64)]
    public string EntityType { get; set; } = default!;

    [MaxLength(256)]
    public string? EntityId { get; set; }

    [MaxLength(4096)]
    public string PayloadJson { get; set; } = "{}";

    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>Attached billing item such as an add-on on top of an active subscription.</summary>
public class SubscriptionItem
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string SubscriptionId { get; set; } = default!;

    [MaxLength(64)]
    public string ItemCode { get; set; } = default!;

    [MaxLength(64)]
    public string ItemType { get; set; } = "addon";

    [MaxLength(64)]
    public string? AddOnVersionId { get; set; }

    public int Quantity { get; set; } = 1;

    public SubscriptionItemStatus Status { get; set; } = SubscriptionItemStatus.Active;

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset? EndsAt { get; set; }

    [MaxLength(64)]
    public string? QuoteId { get; set; }

    [MaxLength(256)]
    public string? CheckoutSessionId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

// ── Wallet Transaction Ledger ──

[Index(nameof(WalletId))]
[Index(nameof(WalletId), nameof(IdempotencyKey), IsUnique = true)]
public class WalletTransaction
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string WalletId { get; set; } = default!;

    [MaxLength(32)]
    public string TransactionType { get; set; } = default!;
    // credit_purchase | plan_grant | review_deduction | mock_deduction |
    // top_up | refund | expiration | manual_adjustment

    public int Amount { get; set; } // Positive = credit, Negative = debit
    public int BalanceAfter { get; set; }

    [MaxLength(32)]
    public string? ReferenceType { get; set; } // payment | subscription | addon | review | mock | manual

    [MaxLength(128)]
    public string? ReferenceId { get; set; }

    [MaxLength(128)]
    public string? IdempotencyKey { get; set; }

    [MaxLength(256)]
    public string? Description { get; set; }

    [MaxLength(64)]
    public string? CreatedBy { get; set; } // system | admin user id

    public DateTimeOffset CreatedAt { get; set; }
}

// ── Payment Gateway Integration ──

[Index(nameof(LearnerUserId))]
[Index(nameof(Gateway), nameof(GatewayTransactionId), IsUnique = true)]
public class PaymentTransaction
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string LearnerUserId { get; set; } = default!;

    [MaxLength(16)]
    public string Gateway { get; set; } = default!; // stripe | paypal

    [MaxLength(256)]
    public string GatewayTransactionId { get; set; } = default!;

    [MaxLength(32)]
    public string TransactionType { get; set; } = default!;
    // subscription_payment | one_time_purchase | wallet_top_up | refund

    [MaxLength(32)]
    public string Status { get; set; } = "pending";
    // pending | completed | failed | refunded | disputed | voided
    // voided = a checkout attempt that was still open when the order was paid through another gateway (docs/BILLING.md section 19);
    // it never fulfils anything and a late payment on it is parked as a duplicate.

    public decimal Amount { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "AUD";

    [MaxLength(32)]
    public string? ProductType { get; set; } // plan | addon | wallet_top_up

    [MaxLength(128)]
    public string? ProductId { get; set; }

    [MaxLength(64)]
    public string? QuoteId { get; set; }

    [MaxLength(64)]
    public string? PlanVersionId { get; set; }

    [MaxLength(1024)]
    public string AddOnVersionIdsJson { get; set; } = "{}";

    [MaxLength(64)]
    public string? CouponVersionId { get; set; }

    // PayPal Expanded (embedded) checkout: the capture id returned by a synchronous
    // server-side capture (POST /v2/checkout/orders/{id}/capture). Null for redirect /
    // hosted flows that settle via webhook only.
    [MaxLength(256)]
    public string? CaptureId { get; set; }

    public string? MetadataJson { get; set; }

    /// <summary>What the gateway actually asks the customer to pay when it charges in another currency than <see cref="Currency"/>
    /// (for example Fawaterak in USD, EasyKash in EGP). Null when the charge is in <see cref="Currency"/>.</summary>
    public decimal? PayableAmount { get; set; }

    [MaxLength(8)]
    public string? PayableCurrency { get; set; }

    /// <summary>Units of <see cref="PayableCurrency"/> per 1 unit of <see cref="Currency"/>.</summary>
    public decimal? FxRate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

[Index(nameof(Gateway), nameof(GatewayEventId), IsUnique = true)]
public class PaymentWebhookEvent
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(16)]
    public string Gateway { get; set; } = default!; // stripe | paypal

    [MaxLength(128)]
    public string EventType { get; set; } = default!;

    [MaxLength(256)]
    public string GatewayEventId { get; set; } = default!;

    [MaxLength(32)]
    public string ProcessingStatus { get; set; } = "received";
    // received | processing | completed | failed | ignored

    [MaxLength(32)]
    public string VerificationStatus { get; set; } = "legacy";
    // legacy | verified | failed

    public DateTimeOffset? VerifiedAt { get; set; }

    [MaxLength(64)]
    public string? PayloadSha256 { get; set; }

    [MaxLength(32)]
    public string? ParserVersion { get; set; }

    [MaxLength(256)]
    public string? GatewayTransactionId { get; set; }

    [MaxLength(32)]
    public string? NormalizedStatus { get; set; }

    public int AttemptCount { get; set; }
    public int RetryCount { get; set; }
    public DateTimeOffset? LastAttemptedAt { get; set; }
    public DateTimeOffset? LastRetriedAt { get; set; }

    [MaxLength(64)]
    public string? LastRetriedByAdminId { get; set; }

    [MaxLength(128)]
    public string? LastRetriedByAdminName { get; set; }

    public string PayloadJson { get; set; } = "{}";

    public string? ErrorMessage { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
}

/// <summary>Score guarantee pledge — learner claims money-back if score doesn't improve.</summary>
[Index(nameof(UserId))]
public class ScoreGuaranteePledge
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string SubscriptionId { get; set; } = default!;

    /// <summary>Baseline OET score at pledge activation (0-500).</summary>
    public int BaselineScore { get; set; }

    /// <summary>Guaranteed minimum improvement (points).</summary>
    public int GuaranteedImprovement { get; set; } = 50;

    /// <summary>OET score after exam (uploaded by learner).</summary>
    public int? ActualScore { get; set; }

    [MaxLength(32)]
    public string Status { get; set; } = "active";
    // active | claim_submitted | claim_approved | claim_rejected | expired

    [MaxLength(512)]
    public string? ProofDocumentUrl { get; set; }

    [MaxLength(512)]
    public string? ClaimNote { get; set; }

    [MaxLength(512)]
    public string? ReviewNote { get; set; }

    [MaxLength(64)]
    public string? ReviewedBy { get; set; }

    public DateTimeOffset ActivatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ClaimSubmittedAt { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

/// <summary>Referral tracking for the referral program.</summary>
[Index(nameof(ReferrerUserId))]
[Index(nameof(ReferralCode), IsUnique = true)]
public class ReferralRecord
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReferrerUserId { get; set; } = default!;

    [MaxLength(32)]
    public string ReferralCode { get; set; } = default!;

    [MaxLength(64)]
    public string? ReferredUserId { get; set; }

    [MaxLength(32)]
    public string Status { get; set; } = "pending";
    // pending | activated | rewarded | expired

    public decimal ReferrerCreditAmount { get; set; } = 10m;
    public decimal ReferredDiscountPercent { get; set; } = 10m;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? RewardedAt { get; set; }
}

/// <summary>Expert reviewer payout batch — aggregates completed reviews per reviewer for a pay period.</summary>
[Index(nameof(ReviewerId))]
[Index(nameof(Status))]
[Index(nameof(PayPeriodStart), nameof(PayPeriodEnd))]
public class ExpertReviewerPayout
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReviewerId { get; set; } = default!;

    public DateTimeOffset PayPeriodStart { get; set; }
    public DateTimeOffset PayPeriodEnd { get; set; }

    public int ReviewCount { get; set; }
    public decimal TotalCompensation { get; set; }
    public decimal TotalLearnerPrice { get; set; }

    [MaxLength(32)]
    public string Status { get; set; } = "pending";
    // pending | approved | paid | disputed

    [MaxLength(512)]
    public string? AdminNote { get; set; }

    [MaxLength(64)]
    public string? ApprovedByAdminId { get; set; }

    [MaxLength(128)]
    public string? ApprovedByAdminName { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>JSON array of review request ids included in this payout.</summary>
    public string ReviewRequestIdsJson { get; set; } = "[]";
}
