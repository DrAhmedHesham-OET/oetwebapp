export interface BillingEntitlements {
  productiveSkillReviewsEnabled: boolean;
  supportedReviewSubtests: string[];
  invoiceDownloadsAvailable: boolean;
}

export interface BillingPlan {
  id: string;
  code: string;
  label: string;
  tier: string;
  description: string;
  price: string;
  interval: string;
  reviewCredits: number;
  canChangeTo: boolean;
  changeDirection: 'current' | 'upgrade' | 'downgrade';
  badge: string;
  status: string;
  durationMonths: number;
  isVisible: boolean;
  isRenewable: boolean;
  trialDays: number;
  displayOrder: number;
  includedSubtests: string[];
  entitlements: Record<string, unknown>;
}

export interface BillingAddOn {
  id: string;
  code: string;
  name: string;
  productType: string;
  quantity: number;
  price: string;
  currency: string;
  interval: string;
  status: string;
  description: string;
  grantCredits: number;
  durationDays: number;
  isRecurring: boolean;
  appliesToAllPlans: boolean;
  quantityStep: number;
  maxQuantity: number | null;
  compatiblePlanCodes: string[];
}

export interface BillingCoupon {
  id: string;
  code: string;
  name: string;
  description: string;
  discountType: string;
  discountValue: number;
  currency: string;
  startsAt: string | null;
  endsAt: string | null;
  usageLimitTotal: number | null;
  usageLimitPerUser: number | null;
  minimumSubtotal: number | null;
  isStackable: boolean;
  status: string;
  redemptionCount: number;
  applicablePlanCodes: string[];
  applicableAddOnCodes: string[];
}

export interface BillingQuoteLineItem {
  kind: string;
  code: string;
  name: string;
  /** The line's price BEFORE any discount code. */
  amount: number;
  currency: string;
  quantity: number;
  description?: string | null;
  /** What the discount code takes off this line (null when no code is applied). */
  discountAmount?: number | null;
  /** What is left to pay for this line after the code (null when no code is applied). */
  payableAmount?: number | null;
}

export interface BillingQuote {
  quoteId: string;
  status: string;
  currency: string;
  subtotalAmount: number;
  discountAmount: number;
  totalAmount: number;
  planCode: string | null;
  couponCode: string | null;
  addOnCodes: string[];
  items: BillingQuoteLineItem[];
  expiresAt: string;
  summary: string;
  /**
   * How the plan being quoted is handed over — `automatic_web` | `manual_web` |
   * `whatsapp` | `manual_material` (spec 2026-07-15 §2/§6.6). Anything other than
   * `automatic_web` means paying does NOT unlock access: the subscription parks at
   * Pending until an admin marks it fulfilled. Null when the backend did not report
   * one. Add-on/credit quotes buy no plan and report `automatic_web`.
   */
  deliveryMethod: string | null;
  validation: Record<string, unknown>;
}

export interface Invoice {
  id: string;
  date: string;
  amount: string;
  status: 'Paid' | 'Pending' | 'Failed';
  currency?: string;
  downloadUrl?: string;
  description?: string;
}

export interface BillingChangePreview {
  currentPlanId: string;
  targetPlanId: string;
  direction: 'upgrade' | 'downgrade';
  proratedAmount: string;
  effectiveAt: string;
  summary: string;
  currentCreditsIncluded: number;
  targetCreditsIncluded: number;
}

export interface BillingData {
  currentPlan: string;
  currentPlanId: string;
  currentPlanCode: string;
  planName: string;
  planDescription: string;
  /** Discipline the active plan is allocated to (e.g. 'medicine', 'nursing', 'all'). */
  profession: string;
  price: string;
  interval: string;
  status: string;
  nextRenewal: string | null;
  reviewCredits: number;
  activeAddOns: BillingAddOn[];
  entitlements: BillingEntitlements;
  plans: BillingPlan[];
  addOns: BillingAddOn[];
  coupons: BillingCoupon[];
  quote: BillingQuote | null;
  invoices: Invoice[];
}

export type BillingProductType = 'review_credits' | 'plan_purchase' | 'plan_upgrade' | 'plan_downgrade' | 'addon_purchase';

export interface BillingPaymentStatus {
  status: 'pending' | 'completed' | 'cancelled' | 'failed' | 'expired' | 'timeout_safe' | string;
  quoteId: string | null;
  checkoutSessionId: string | null;
  productType: BillingProductType | string | null;
  targetPlanId: string | null;
  addOnCodes: string[];
  items: BillingQuoteLineItem[];
  totalAmount: number;
  currency: string;
  invoiceId: string | null;
  subscriptionId: string | null;
  failureReason: string | null;
  fulfilledAt: string | null;
  expiresAt: string | null;
  manualDeliveryRequired: boolean;
  whatsAppUrl: string | null;
  verificationRequired?: boolean;
  verificationWhatsAppUrl?: string | null;
  verificationMessage?: string | null;
}

export interface WalletTransactionDto {
  id: string;
  type: string;
  amount: number;
  balanceAfter: number;
  referenceType?: string | null;
  referenceId?: string | null;
  description?: string | null;
  createdAt: string;
}

export interface WalletData {
  balance: number;
  lastUpdatedAt?: string;
  transactions: WalletTransactionDto[];
}

export type AiPackageGroup = 'full' | 'listening' | 'reading' | 'writing' | 'speaking' | 'mock';

export interface AiPackage {
  code: string;
  name: string;
  description: string;
  price: number;
  /** Admin-managed comparison ("was") price; null unless set. Checkout charges `price`. */
  originalPrice?: number | null;
  currency: string;
  credits: number;
  sharedCredits?: number;
  writingCredits: number;
  speakingCredits: number;
  mocks: number;
  validityDays: number;
  priorityQueue: boolean;
  group: AiPackageGroup;
  features: string[];
}

export interface AiPackagesResponse {
  currency: string;
  full: AiPackage[];
  separate: {
    listening: AiPackage[];
    reading: AiPackage[];
    writing: AiPackage[];
    speaking: AiPackage[];
  };
  mock: AiPackage[];
}

export interface AiPackageCreditTransaction {
  id: string;
  packageId?: string | null;
  packageType?: string | null;
  reason: string;
  sharedCreditsDelta?: number;
  flexibleCreditsDelta: number;
  writingOnlyCreditsDelta: number;
  speakingOnlyCreditsDelta: number;
  listeningTestsDelta: number;
  readingTestsDelta: number;
  mockExamsDelta: number;
  referenceId?: string | null;
  sourceReferenceId?: string | null;
  description: string;
  validFrom?: string | null;
  expiresAt?: string | null;
  createdAt: string;
  recordingSessionId?: string | null;
}

export interface AiPackageCreditNamedBucket {
  totalGranted: number;
  used: number;
  remaining: number;
  unlimited: boolean;
  sourcePackages: string[];
  expiresAt?: string | null;
  daysLeft?: number | null;
}

export interface AiPackageOpenedActivity {
  id: string;
  title: string;
  subtest: string;
  status: string;
  startedAt: string;
  authorizingPackage?: string | null;
  creditsUsed: number;
  remainingAfterStart: number;
  recordingSessionId?: string | null;
}

/**
 * `expired` = validity ended; `reversed` = refunded/revoked; `scheduled` = starts
 * in the future. `daysLeft` is clamped to 0 once the end has passed, so it cannot
 * tell "expires today" from "expired" — read this instead.
 */
export type AiPackageCreditGrantStatus = 'active' | 'scheduled' | 'expired' | 'reversed';

export interface AiPackageCreditGrantSource {
  packageId?: string | null;
  description: string;
  totalGranted: number;
  grantedAt: string;
  expiresAt?: string | null;
  sourceReferenceId?: string | null;
  validFrom?: string | null;
  daysLeft?: number | null;
  status?: AiPackageCreditGrantStatus;
}

export type AiPackageCreditBucketKey =
  | 'reading'
  | 'listening'
  | 'writing'
  | 'speaking'
  | 'shared'
  | 'flexible_ws'
  | 'mock';

export interface AiPackageCreditBucket {
  key: AiPackageCreditBucketKey;
  label: string;
  unlimited: boolean;
  totalGranted: number;
  used: number;
  remaining: number;
  sourcePackages?: string | null;
  validFrom?: string | null;
  expiresAt?: string | null;
  daysLeft: number; // -1 = no expiry
  grants: AiPackageCreditGrantSource[];
  /**
   * Credits that lapsed UNUSED when a package passed its validity end. They are in
   * neither `remaining` nor `used` (and `totalGranted` stays remaining + used), so
   * this is what explains a 0 balance next to a listed purchase.
   */
  expired?: number;
}

export interface AiPackageCreditSnapshot {
  userId: string;
  sharedCredits: number;
  flexibleCredits: number;
  writingOnlyCredits: number;
  speakingOnlyCredits: number;
  listeningTestsRemaining: number | null;
  readingTestsRemaining: number | null;
  mockExamsRemaining: number;
  expiresAt?: string | null;
  expiredBecausePassed: boolean;
  passedAt?: string | null;
  transactions: AiPackageCreditTransaction[];
  creditsGranted: number;
  creditsUsed: number;
  creditsRemaining: number;
  writingUnlimited?: boolean;
  speakingUnlimited?: boolean;
  /**
   * Whole letters / cards the learner can still START, funded greedily from
   * dedicated -> Flexible W/S -> Shared at 2 credits each (server-authoritative;
   * `int.MaxValue` when unlimited). Prefer this over dividing a single bucket.
   */
  availableWritingActivities?: number;
  availableSpeakingActivities?: number;
  sharedCreditsGranted?: number;
  sharedCreditsUsed?: number;
  buckets?: AiPackageCreditBucket[] | null;
  listeningUnlimited?: boolean;
  readingUnlimited?: boolean;
  shared?: AiPackageCreditNamedBucket | null;
  flexible?: AiPackageCreditNamedBucket | null;
  writing?: AiPackageCreditNamedBucket | null;
  speaking?: AiPackageCreditNamedBucket | null;
  listening?: AiPackageCreditNamedBucket | null;
  reading?: AiPackageCreditNamedBucket | null;
  mocks?: AiPackageCreditNamedBucket | null;
  activities?: AiPackageOpenedActivity[];
}
