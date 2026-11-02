/**
 * Result of an admin bulk action endpoint. Mirrors the backend
 * `BulkActionResult` record (PascalCase, but JSON-serialized camelCase):
 * `POST /v1/admin/papers/bulk`, `/v1/admin/mock-bundles/bulk`,
 * `/v1/admin/speaking/drills/bulk`, `/v1/admin/speaking/role-play-cards/bulk`.
 * Named with the `Dto` suffix to avoid colliding with the unrelated
 * `ExpertBulkActionResult` in `lib/types/expert.ts`.
 */
export interface BulkActionResultDto {
  totalRequested: number;
  succeeded: number;
  skipped: number;
  failed: number;
  errors: string[];
}

export interface AdminDashboardData {
  generatedAt: string;
  freshness: {
    contentUpdatedAt: string | null;
    auditUpdatedAt: string | null;
    reviewUpdatedAt: string | null;
    qualityWindow: string;
  };
  contentHealth: {
    published: number;
    drafts: number;
    archived: number;
    staleDrafts: number;
  };
  reviewOps: {
    backlog: number;
    overdue: number;
    failedReviews: number;
    failedJobs: number;
    inProgress: number;
  };
  billingRisk: {
    pendingInvoices: number;
    failedInvoices: number;
    legacyPlans: number;
    activeSubscribers: number;
  };
  flags: {
    total: number;
    enabled: number;
    liveExperiments: number;
    recentChanges: number;
  };
  quality: {
    agreementRate: number;
    avgReviewHours: number;
    riskCases: number;
    evaluationCount: number;
  };
  /** Daily counts for the last seven UTC days, today last (Home sparklines). */
  trends: {
    days: string[];
    reviews: number[];
    evaluations: number[];
    subscriptions: number[];
  };
}

export interface AdminContentRow {
  id: string;
  title: string;
  type: string;
  profession: string;
  status: 'draft' | 'published' | 'archived';
  sourceType?: string;
  qaStatus?: string;
  updatedAt: string;
  author: string;
  revisionCount: number;
}

export interface AdminContentDetail {
  id: string;
  title: string;
  contentType: string;
  subtestCode: string;
  professionId: string;
  difficulty: string;
  estimatedDurationMinutes: number;
  status: 'draft' | 'published' | 'archived';
  sourceType?: string;
  qaStatus?: string;
  description: string;
  caseNotes: string;
  modelAnswer: string;
  criteriaFocus: string[];
  revisions: Array<{
    id: string;
    revisionNumber: number;
    state: string;
    changeNote: string;
    createdBy: string;
    createdAt: string;
  }>;
}

export interface AdminContentImpact {
  contentId: string;
  title: string;
  status: string;
  usage: {
    attemptCount: number;
    evaluationCount: number;
    studyPlanReferences: number;
    activeAttempts: number;
  };
  safeToArchive: boolean;
  safeToDelete: boolean;
}

export interface AdminRevisionRow {
  id: string;
  contentId: string;
  date: string;
  author: string;
  state: string;
  note: string;
}

export interface AdminTaxonomyImpact {
  professionId: string;
  label: string;
  status: string;
  usage: {
    contentCount: number;
    learnerCount: number;
    goalCount: number;
  };
  safeToArchive: boolean;
}

export interface AdminSignupExamTypeCatalogItem {
  id: string;
  code: string;
  label: string;
  description: string;
  sortOrder: number;
  isActive: boolean;
}

export interface AdminSignupProfessionCatalogItem {
  id: string;
  label: string;
  description: string;
  examTypeIds: string[];
  countryTargets: string[];
  sortOrder: number;
  isActive: boolean;
}

export interface AdminSignupCatalogResponse {
  examTypes: AdminSignupExamTypeCatalogItem[];
  professions: AdminSignupProfessionCatalogItem[];
}

export interface AdminCriterion {
  id: string;
  name: string;
  type: string;
  weight: number;
  status: 'active' | 'archived';
  description: string;
}

export interface AdminAIConfig {
  id: string;
  model: string;
  provider: string;
  providerName?: string;
  taskType: string;
  status: 'active' | 'testing' | 'deprecated';
  accuracy: number;
  confidenceThreshold: number;
  routingRule: string;
  experimentFlag: string;
  promptLabel: string;
  /** Escalation statistics for this AI config (populated by backend analytics). */
  escalationStats?: AdminAIEscalationStats | null;
  /** Confidence policy applied to evaluations using this config. */
  confidencePolicy?: AdminAIConfidencePolicy | null;
}

export interface AdminAIEscalationStats {
  totalEvaluations: number;
  escalationsTriggered: number;
  escalationRatePercent: number;
  avgDivergence: number | null;
  bySubtest: Record<string, { evaluations: number; escalations: number; avgDivergence: number | null }>;
  trendLast30Days: { date: string; evaluations: number; escalations: number }[];
  generatedAt: string;
}

export interface AdminAIConfidencePolicy {
  /** Band label: high / medium / low / unknown. */
  band: string;
  /** Minimum confidence threshold (0–1) for this band. */
  minThreshold: number;
  /** Maximum confidence threshold (0–1) for this band. */
  maxThreshold: number;
  /** Whether evaluations in this band should trigger human-review recommendation. */
  recommendsHumanReview: boolean;
  /** Display label shown to learners. */
  learnerLabel: string;
  /** Provenance label shown to learners. */
  provenanceLabel: string;
  /** Non-official score disclaimer for this band. */
  disclaimer: string;
}

export interface AdminFlag {
  id: string;
  name: string;
  key: string;
  enabled: boolean;
  type: string;
  rolloutPercentage: number;
  description: string;
  owner: string;
}

export interface AdminAuditLogRow {
  id: string;
  timestamp: string;
  actor: string;
  action: string;
  resource: string;
  details: string;
}

export interface AdminAuditLogDetail {
  id: string;
  timestamp: string;
  actorId: string;
  actorName: string;
  action: string;
  resourceType: string;
  resourceId: string;
  details: string;
}

export interface AdminUserRow {
  id: string;
  name: string;
  email: string;
  role: 'learner' | 'expert' | 'admin' | 'sponsor';
  status: 'active' | 'suspended' | 'deleted';
  lastLogin: string | null;
  createdAt?: string | null;
  profession?: string | null;
  mfaEnabled?: boolean;
  lockedOut?: boolean;
}

export interface AdminUserSecuritySnapshot {
  mfaEnabled: boolean;
  failedSignInCount: number;
  lockoutUntil: string | null;
  lockedOut: boolean;
  emailVerifiedAt: string | null;
  activeSessionCount: number;
  lastSessionAt: string | null;
  lastSessionIp: string | null;
  lastSessionDevice: string | null;
  deviceVerificationExempt?: boolean;
  maxDevicesOverride?: number | null;
  effectiveMaxDevices?: number;
  activeDeviceCount?: number;
}

export interface AdminUserSubscriptionSnapshot {
  id: string;
  planId: string;
  planName: string;
  planCode?: string | null;
  status: string;
  startedAt: string | null;
  /** Authoritative package access end (subscription.ExpiresAt). */
  expiresAt?: string | null;
  /** Billing renewal date — only meaningful for genuinely renewable plans. */
  nextRenewalAt: string | null;
  changedAt: string | null;
  priceAmount: number;
  currency: string;
  interval: string;
}

export interface AdminUserActivityEvent {
  id: string;
  occurredAt: string;
  action: string;
  actorName: string;
  resourceType?: string | null;
  resourceId?: string | null;
  details?: string | null;
}

export interface AdminUserDetail {
  id: string;
  name: string;
  email: string;
  role: 'learner' | 'expert' | 'admin' | 'sponsor';
  status: 'active' | 'suspended' | 'deleted';
  lastLogin: string | null;
  createdAt: string | null;
  authAccountId: string | null;
  profession?: string | null;
  specialties?: string[];
  tasksCompleted?: number;
  tasksGraded?: number;
  creditBalance?: number;
  // ── Full editable profile (registration data) ──
  displayName?: string | null;
  firstName?: string | null;
  lastName?: string | null;
  mobileNumber?: string | null;
  professionId?: string | null;
  examTypeId?: string | null;
  countryTarget?: string | null;
  timezone?: string | null;
  locale?: string | null;
  marketingOptIn?: boolean | null;
  agreeToTerms?: boolean | null;
  agreeToPrivacy?: boolean | null;
  attribution?: {
    utmSource?: string | null;
    utmMedium?: string | null;
    utmCampaign?: string | null;
    utmTerm?: string | null;
    utmContent?: string | null;
    referrerUrl?: string | null;
    landingPath?: string | null;
  } | null;
  security?: AdminUserSecuritySnapshot | null;
  subscription?: AdminUserSubscriptionSnapshot | null;
  recentActivity?: AdminUserActivityEvent[];
  availableActions: {
    canSuspend: boolean;
    canDelete: boolean;
    canRestore: boolean;
    canAdjustCredits: boolean;
    canTriggerPasswordReset: boolean;
    canVerifyEmail?: boolean;
    canForceSignOut?: boolean;
    canUnlock?: boolean;
    canResendInvite?: boolean;
  };
}

export interface AdminUsersPageData {
  total: number;
  page: number;
  pageSize: number;
  items: AdminUserRow[];
  summary?: {
    total: number;
    active: number;
    suspended: number;
    deleted: number;
    mfaEnabled: number;
    lockedOut: number;
  };
}


export interface AdminBillingPlan {
  id: string;
  code?: string;
  activeVersionId?: string | null;
  activeVersionNumber?: number | null;
  latestVersionId?: string | null;
  latestVersionNumber?: number | null;
  versionCount?: number;
  name: string;
  description?: string;
  price: number;
  currency?: string;
  interval: string;
  durationMonths?: number;
  includedCredits?: number;
  displayOrder?: number;
  isVisible?: boolean;
  isRenewable?: boolean;
  trialDays?: number;
  activeSubscribers: number;
  diagnosticMockEntitlement?: string;
  status: string;
  includedSubtests?: string[];
  entitlements?: Record<string, unknown>;
  archivedAt?: string | null;
  createdAt?: string;
  updatedAt?: string;
  // OET 2026 catalog fields
  originalPriceGbp?: number | null;
  accessDurationDays?: number;
  writingAddonsEnabled?: boolean;
  speakingAddonsEnabled?: boolean;
  speakingPracticeAccessEnabled?: boolean;
  tutorBookDiscountEnabled?: boolean;
  profession?: string;
  productCategory?: string;
  dashboardModules?: string[];
  bundledWritingAssessments?: number;
  bundledSpeakingSessions?: number;
  bundledAiCredits?: number;
  bundledTutorBook?: boolean;
  bundledBasicEnglish?: boolean;
  isDraft?: boolean;
  extensionAllowed?: boolean;
  recallUpdatesEnabled?: boolean;
  // Website practice counts (Full Course / Crash bundles): numbers of assessments / exams, not credits.
  websiteWritingAssessments?: number;
  websiteSpeakingCards?: number;
  websiteListeningExams?: number;
  websiteReadingExams?: number;
  // "What's included" bullet list — sourced from the linked ContentPackage.
  comparisonFeatures?: string[];
  // True when Name/Description/"What's included" are owned by Subscriptions & Packages (server-mirrored, read-only here).
  packageManaged?: boolean;
}

export interface AdminBillingInvoice {
  id: string;
  userId: string;
  userName: string;
  amount: number;
  currency: string;
  status: string;
  date: string;
  plan: string;
  source: 'gateway' | 'manual_proof' | 'admin_grant';
}

export interface AdminBillingQuoteLineItem {
  kind: string;
  code: string;
  name: string;
  amount: number;
  currency: string;
  quantity: number;
  description?: string | null;
}

export interface AdminBillingInvoiceEvidenceInvoice {
  id: string;
  userId: string;
  userName: string;
  amount: number;
  currency: string;
  status: string;
  description: string;
  issuedAt: string;
  planVersionId: string | null;
  addOnVersionIds: Record<string, string>;
  couponVersionId: string | null;
  quoteId: string | null;
  checkoutSessionId: string | null;
  subscriptionId: string | null;
  source: 'gateway' | 'manual_proof' | 'admin_grant';
}

export interface AdminBillingInvoiceEvidenceQuote {
  id: string;
  status: string;
  currency: string;
  subtotalAmount: number;
  discountAmount: number;
  totalAmount: number;
  planCode: string | null;
  couponCode: string | null;
  addOnCodes: string[];
  items: AdminBillingQuoteLineItem[];
  createdAt: string;
  expiresAt: string;
  checkoutSessionId: string | null;
  planVersionId: string | null;
  addOnVersionIds: Record<string, string>;
  couponVersionId: string | null;
  summary: string;
}

export interface AdminBillingInvoiceEvidencePayment {
  id: string;
  gateway: string;
  gatewayTransactionId: string;
  transactionType: string;
  status: string;
  amount: number;
  currency: string;
  productType: string;
  productId: string;
  quoteId: string | null;
  planVersionId: string | null;
  addOnVersionIds: Record<string, string>;
  couponVersionId: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface AdminBillingInvoiceEvidenceRedemption {
  id: string;
  couponCode: string;
  couponId: string | null;
  couponVersionId: string | null;
  userId: string;
  quoteId: string | null;
  checkoutSessionId: string | null;
  subscriptionId: string | null;
  discountAmount: number;
  currency: string;
  status: string;
  redeemedAt: string;
}

export interface AdminBillingInvoiceEvidenceSubscriptionItem {
  id: string;
  subscriptionId: string;
  itemType: string;
  itemCode: string;
  addOnVersionId: string | null;
  quantity: number;
  status: string;
  quoteId: string | null;
  checkoutSessionId: string | null;
  startsAt: string;
  endsAt: string | null;
}

export interface AdminBillingInvoiceEvidenceEvent {
  id: string;
  eventType: string;
  entityType: string;
  entityId: string;
  subscriptionId: string | null;
  quoteId: string | null;
  occurredAt: string;
}

export interface AdminBillingInvoiceEvidenceCatalogAnchors {
  planVersionId: string | null;
  addOnVersionIds: Record<string, string>;
  couponVersionId: string | null;
  source: string;
}

/** Evidence view of the manual-proof (bank transfer / gateway-receipt) row backing a
 * "manual_proof"-source invoice — a trimmed mirror of the ManualPaymentDto shape. */
export interface AdminBillingInvoiceEvidenceProof {
  id: string;
  method: string;
  kind: string;
  gateway: string | null;
  reference: string;
  status: string;
  submittedAt: string;
  reviewedAt: string | null;
}

export interface AdminBillingInvoiceEvidence {
  invoice: AdminBillingInvoiceEvidenceInvoice;
  quote: AdminBillingInvoiceEvidenceQuote | null;
  payments: AdminBillingInvoiceEvidencePayment[];
  proof: AdminBillingInvoiceEvidenceProof | null;
  redemptions: AdminBillingInvoiceEvidenceRedemption[];
  subscriptionItems: AdminBillingInvoiceEvidenceSubscriptionItem[];
  events: AdminBillingInvoiceEvidenceEvent[];
  catalogAnchors: AdminBillingInvoiceEvidenceCatalogAnchors;
  notRecorded: string[];
  integrityFlags: string[];
}

export interface AdminBillingPaymentTransaction {
  id: string;
  learnerUserId: string;
  learnerName: string;
  gateway: string;
  gatewayTransactionId: string;
  transactionType: string;
  status: string;
  amount: number;
  currency: string;
  productType: string;
  productId: string;
  quoteId: string | null;
  planVersionId: string | null;
  addOnVersionIds: Record<string, string>;
  couponVersionId: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface AdminBillingPaymentTransactionResponse {
  total: number;
  page: number;
  pageSize: number;
  items: AdminBillingPaymentTransaction[];
}

export interface AdminBillingProviderLifecycleSignalsSummary {
  totalSignals: number;
  failedSignals: number;
  unverifiedSignals: number;
  unmatchedSignals: number;
  refundSignals: number;
  disputeSignals: number;
  cancellationSignals: number;
}

export interface AdminBillingProviderLifecycleLocalIds {
  paymentTransactionIds: string[];
  invoiceIds: string[];
  quoteIds: string[];
  subscriptionIds: string[];
  billingEventIds: string[];
}

export interface AdminBillingProviderLifecycleSignal {
  id: string;
  source: string;
  category: string;
  correlationStatus: string;
  confidence: string;
  gateway: string;
  eventType: string;
  maskedProviderEventId: string;
  maskedProviderTransactionId: string | null;
  processingStatus: string;
  verificationStatus: string;
  normalizedStatus: string | null;
  receivedAt: string;
  processedAt: string | null;
  linkedLocalIds: AdminBillingProviderLifecycleLocalIds;
  billingEventCount: number;
  integrityFlags: string[];
}

export interface AdminBillingProviderLifecycleSignalsResponse {
  total: number;
  page: number;
  pageSize: number;
  summary: AdminBillingProviderLifecycleSignalsSummary;
  items: AdminBillingProviderLifecycleSignal[];
}

export interface AdminBillingAddOn {
  id: string;
  code: string;
  activeVersionId?: string | null;
  activeVersionNumber?: number | null;
  latestVersionId?: string | null;
  latestVersionNumber?: number | null;
  versionCount?: number;
  name: string;
  description: string;
  price: number;
  currency: string;
  interval: string;
  durationDays: number;
  grantCredits: number;
  displayOrder: number;
  isRecurring: boolean;
  appliesToAllPlans: boolean;
  isStackable: boolean;
  quantityStep: number;
  maxQuantity: number | null;
  status: string;
  compatiblePlanCodes: string[];
  grantEntitlements: Record<string, unknown>;
  createdAt: string;
  updatedAt: string;
  // OET 2026 catalog fields
  originalPriceGbp?: number | null;
  addonKind?: string;
  requiresEligibleParent?: boolean;
  eligibilityFlag?: string;
  lettersGranted?: number;
  sessionsGranted?: number;
  // True when Name/Description are owned by Subscriptions & Packages (server-forced, read-only here).
  packageManaged?: boolean;
}

export interface AdminBillingCoupon {
  id: string;
  code: string;
  activeVersionId?: string | null;
  activeVersionNumber?: number | null;
  latestVersionId?: string | null;
  latestVersionNumber?: number | null;
  versionCount?: number;
  name: string;
  description: string;
  discountType: 'percentage' | 'fixed' | 'final_price';
  discountValue: number;
  currency: string;
  startsAt: string | null;
  endsAt: string | null;
  usageLimitTotal: number | null;
  usageLimitPerUser: number | null;
  minimumSubtotal: number | null;
  isStackable: boolean;
  status: string;
  applicablePlanCodes: string[];
  applicableAddOnCodes: string[];
  redemptionCount: number;
  notes: string | null;
  couponVariant?: string;
  variantMetadataJson?: string;
  createdAt: string;
  updatedAt: string;
}

export interface AdminBillingCatalogSubject {
  kind: 'plan' | 'add_on' | 'coupon';
  id: string;
  code: string;
  name: string;
  activeVersionId: string | null;
  activeVersionNumber: number | null;
  latestVersionId: string | null;
  latestVersionNumber: number | null;
  versionCount: number;
}

export interface AdminBillingCatalogVersion {
  id: string;
  parentId: string;
  versionNumber: number;
  code: string;
  name: string;
  description: string;
  status: string;
  isActive: boolean;
  isLatest: boolean;
  createdByAdminId: string | null;
  createdByAdminName: string | null;
  createdAt: string;
  summary: Record<string, unknown>;
}

export interface AdminBillingCatalogVersionHistory {
  subject: AdminBillingCatalogSubject;
  items: AdminBillingCatalogVersion[];
}

export interface AdminBillingSubscription {
  id: string;
  userId: string;
  userName: string;
  planId: string;
  planName: string;
  status: 'pending' | 'trial' | 'active' | 'past_due' | 'suspended' | 'cancelled' | 'expired' | 'freeze_requested' | 'frozen';
  nextRenewalAt: string | null;
  expiresAt?: string | null;
  startDate?: string | null;
  endDate?: string | null;
  durationDays?: number;
  remainingDays?: number;
  expiringSoon?: boolean;
  totalFreezeDaysUsed?: number;
  maxFreezeDays?: number;
  freezeAllowanceRemaining?: number;
  preservedRemainingDays?: number | null;
  pendingFreezeRequestDate?: string | null;
  frozenSince?: string | null;
  startedAt: string | null;
  changedAt: string | null;
  price: number;
  currency: string;
  interval: string;
  addOnCount: number;
}

export interface AdminBillingEntitlementDiagnosticExample {
  subjectType: string;
  subjectId: string;
  subjectCode: string;
  subjectName: string;
  message: string;
  metadata: Record<string, string>;
}

export interface AdminBillingEntitlementDiagnosticCheck {
  key: string;
  label: string;
  severity: 'info' | 'warning' | 'danger';
  count: number;
  examples: AdminBillingEntitlementDiagnosticExample[];
}

export interface AdminBillingEntitlementDiagnosticsSummary {
  invalidAiQuotaMappings: number;
  missingPlanSubscriptions: number;
  fallbackMappings: number;
  legacyContentShape: number;
  totalWarnings: number;
}

export interface AdminBillingEntitlementDiagnostics {
  generatedAt: string;
  summary: AdminBillingEntitlementDiagnosticsSummary;
  checks: AdminBillingEntitlementDiagnosticCheck[];
}

export interface AdminBillingCouponRedemption {
  id: string;
  couponCode: string;
  userId: string;
  quoteId: string | null;
  checkoutSessionId: string | null;
  subscriptionId: string | null;
  discountAmount: number;
  currency: string;
  status: 'pending' | 'applied' | 'rejected' | 'reversed';
  redeemedAt: string;
}

export interface AdminReviewOpsSummary {
  backlog: number;
  overdue: number;
  slaRisk: number;
  statusDistribution: {
    pending: number;
    inProgress: number;
    completed: number;
  };
}

export interface AdminReviewQueueItem {
  id: string;
  taskId: string;
  learnerId: string;
  learnerName: string;
  assignedExpertId: string | null;
  status: 'pending' | 'in_progress' | 'completed';
  assignedAt: string;
  subtestCode: string;
  priority: 'high' | 'normal' | 'low';
  submissionMode?: 'computer' | 'paper' | string;
  assessorType?: 'ai' | 'instructor' | string;
  paperAssetCount?: number;
  paperAssetsExtracted?: number;
  voiceNoteCount?: number;
}

export interface AdminReviewFailures {
  summary: {
    failedReviewCount: number;
    stuckReviewCount: number;
    failedJobCount: number;
  };
  failedReviews: Array<{
    id: string;
    attemptId: string;
    subtestCode: string;
    state: string;
    createdAt: string;
    completedAt: string | null;
  }>;
  stuckReviews: Array<{
    id: string;
    attemptId: string;
    subtestCode: string;
    state: string;
    createdAt: string;
    completedAt: string | null;
  }>;
  failedJobs: Array<{
    id: string;
    type: string;
    attemptId: string | null;
    state: string;
    reason: string;
    message: string;
    retryCount: number;
    createdAt: string;
  }>;
}

export interface AdminQualityPoint {
  label: string;
  value: number;
}

export interface AdminQualityAnalytics {
  aiHumanAgreement: { value: number; trend: number };
  appealsRate: { value: number; trend: number };
  avgReviewTime: { value: number; unit: string };
  contentPerformance: { publishedCount: number; activeContent: number };
  reviewSLA: { metPercent: number; avgTurnaround: string };
  featureAdoption: { activeUsers: number; adoptionRate: number };
  riskCases: { count: number; severity: string };
  filters: { timeRange: string; subtest: string; profession: string };
  freshness: { generatedAt: string; evaluationSampleCount: number; reviewSampleCount: number; windowDays: number };
  trendSeries: {
    agreement: AdminQualityPoint[];
    appeals: AdminQualityPoint[];
    reviewTime: AdminQualityPoint[];
    riskCases: AdminQualityPoint[];
  };
}

// ── Admin Permissions (RBAC) ────────────────────────────

export interface AdminPermissionGrant {
  permission: string;
  grantedBy: string;
  grantedAt: string;
}

export interface AdminPermissionsResponse {
  userId: string;
  permissions: AdminPermissionGrant[];
  allPermissions: string[];
}

export interface PermissionTemplate {
  id: string;
  name: string;
  description: string | null;
  permissions: string[];
  createdBy: string;
  createdAt: string;
}

// ── Content Publishing Workflow ─────────────────────────

export interface AdminPublishRequest {
  id: string;
  contentItemId: string;
  requestedBy: string;
  requestedByName: string;
  reviewedBy: string | null;
  reviewedByName: string | null;
  status: 'pending' | 'editor_review' | 'publisher_approval' | 'approved' | 'rejected';
  stage: 'editor_review' | 'publisher_approval';
  requestNote: string | null;
  reviewNote: string | null;
  requestedAt: string;
  reviewedAt: string | null;
  editorReviewedBy: string | null;
  editorReviewedByName: string | null;
  editorReviewedAt: string | null;
  editorNotes: string | null;
  publisherApprovedBy: string | null;
  publisherApprovedByName: string | null;
  publisherApprovedAt: string | null;
  publisherNotes: string | null;
  rejectedBy: string | null;
  rejectedByName: string | null;
  rejectedAt: string | null;
  rejectionReason: string | null;
  rejectionStage: string | null;
}

export interface AdminPublishRequestsResponse {
  items: AdminPublishRequest[];
  total: number;
  page: number;
  pageSize: number;
}

// ── Webhook Monitoring ──────────────────────────────────

export interface AdminWebhookEvent {
  id: string;
  gateway: string;
  eventType: string;
  gatewayEventId: string;
  processingStatus: 'received' | 'processing' | 'completed' | 'failed' | 'ignored';
  verificationStatus: 'legacy' | 'verified' | 'failed';
  gatewayTransactionId: string | null;
  normalizedStatus: string | null;
  attemptCount: number;
  retryCount: number;
  lastAttemptedAt: string | null;
  lastRetriedAt: string | null;
  retryable: boolean;
  retryBlockedReason: string | null;
  errorMessage: string | null;
  receivedAt: string;
  processedAt: string | null;
}

export interface AdminWebhookRetryResponse {
  eventId: string;
  status: 'reprocessed' | 'no_effect' | 'still_failed' | 'processing' | string;
  processingStatus: AdminWebhookEvent['processingStatus'];
  errorMessage: string | null;
  attemptCount: number;
  retryCount: number;
  gatewayTransactionId: string | null;
  normalizedStatus: string | null;
}

export interface AdminWebhookEventsResponse {
  items: AdminWebhookEvent[];
  total: number;
  page: number;
  pageSize: number;
}

export interface AdminWebhookSummary {
  total: number;
  recent24h: number;
  failed: number;
  failed24h: number;
  byStatus: { status: string; count: number }[];
  byGateway: { gateway: string; count: number }[];
  recentFailures: {
    id: string;
    eventType: string;
    errorMessage: string | null;
    receivedAt: string;
    retryable: boolean;
    retryBlockedReason: string | null;
  }[];
}

// ── Review Escalation ───────────────────────────────────

export interface AdminReviewEscalation {
  id: string;
  reviewRequestId: string;
  originalReviewerId: string;
  secondReviewerId: string | null;
  subtestCode: string;
  triggerCriterion: string;
  aiScore: number;
  humanScore: number;
  divergence: number;
  status: 'pending' | 'assigned' | 'resolved';
  resolutionNote: string | null;
  finalScore: number | null;
  createdAt: string;
  resolvedAt: string | null;
}

export interface AdminEscalationsResponse {
  items: AdminReviewEscalation[];
  total: number;
  page: number;
  pageSize: number;
}

// ── Score Guarantee Claims (Admin) ───────────────────

export interface AdminScoreGuaranteeClaim {
  id: string;
  userId: string;
  subscriptionId: string;
  baselineScore: number;
  guaranteedImprovement: number;
  actualScore: number | null;
  status: 'active' | 'claim_submitted' | 'claim_approved' | 'claim_rejected' | 'expired';
  proofDocumentUrl: string | null;
  claimNote: string | null;
  reviewNote: string | null;
  reviewedBy: string | null;
  activatedAt: string;
  expiresAt: string;
}

export interface AdminScoreGuaranteeClaimsResponse {
  items: AdminScoreGuaranteeClaim[];
  total: number;
  page: number;
  pageSize: number;
}


export interface AdminSubscriptionHealthRevenuePlan {
  planId: string;
  planName: string;
  subscribers: number;
  monthlyRevenue: number;
}

export interface AdminSubscriptionHealthMonthlyTrend {
  month: string;
  newSubscriptions: number;
  cancellations: number;
}

export interface AdminSubscriptionHealthData {
  mrr: number;
  activeSubscriptions: number;
  churnRate: number;
  newSubscriptionsThisMonth: number;
  trialConversionRate: number;
  arpu: number;
  revenueByPlan: AdminSubscriptionHealthRevenuePlan[];
  monthlyTrend: AdminSubscriptionHealthMonthlyTrend[];
  generatedAt: string;
}

export interface AdminCohortAnalysisItem {
  cohortKey: string;
  cohortName: string;
  learnerCount: number;
  averageScore: number | null;
  evaluationCount: number;
  activeLastMonth: number;
}

export interface AdminCohortAnalysisData {
  groupBy: string;
  cohorts: AdminCohortAnalysisItem[];
  totalLearners: number;
  generatedAt: string;
}

export interface AdminContentEffectivenessItem {
  contentId: string;
  title: string;
  subtestCode: string;
  difficulty: string;
  totalAttempts: number;
  completionRate: number;
  averageScore: number | null;
  avgTimeSeconds: number | null;
  effectivenessScore: number | null;
}

export interface AdminContentEffectivenessData {
  subtestFilter: string | null;
  items: AdminContentEffectivenessItem[];
  generatedAt: string;
}

export interface AdminExpertEfficiencyItem {
  expertId: string;
  expertName: string;
  period: number;
  assignmentsReceived: number;
  reviewsCompleted: number;
  averageReviewTimeMinutes: number | null;
  reviewsPerDay: number;
  aiAlignmentScore: number | null;
  efficiency: 'high' | 'medium' | 'low' | 'no-data';
}

export interface AdminExpertEfficiencyData {
  period: number;
  experts: AdminExpertEfficiencyItem[];
  summary: {
    totalExperts: number;
    activeExperts: number;
    totalReviewsCompleted: number;
    averageReviewsPerExpertPerDay: number;
  };
  generatedAt: string;
}

export interface AdminBusinessIntelligenceData {
  generatedAt: string;
  subscriptionHealth: AdminSubscriptionHealthData | null;
  cohortAnalysis: AdminCohortAnalysisData | null;
  contentEffectiveness: AdminContentEffectivenessData | null;
  expertEfficiency: AdminExpertEfficiencyData | null;
}

// ── OET 2026 catalog public types ──────────────────────────────────────

export interface PublicCatalogPlanRow {
  code: string;
  name: string;
  description?: string;
  price: number;
  originalPrice?: number | null;
  currency: string;
  accessDurationDays: number;
  productCategory: string;
  profession: string;
  writingAddonsEnabled: boolean;
  speakingAddonsEnabled: boolean;
  speakingPracticeAccessEnabled: boolean;
  tutorBookDiscountEnabled: boolean;
  bundledWritingAssessments: number;
  bundledSpeakingSessions: number;
  bundledAiCredits: number;
  bundledTutorBook: boolean;
  bundledBasicEnglish: boolean;
  dashboardModules: string[];
  displayOrder: number;
  // Website practice counts (Full Course / Crash bundles): numbers of assessments / exams, not credits.
  websiteWritingAssessments?: number;
  websiteSpeakingCards?: number;
  websiteListeningExams?: number;
  websiteReadingExams?: number;
}

export interface PublicCatalogAddOnRow {
  code: string;
  name: string;
  description?: string;
  price: number;
  originalPrice?: number | null;
  currency: string;
  addonKind: string;
  eligibilityFlag: string;
  lettersGranted: number;
  sessionsGranted: number;
  isStackable: boolean;
  displayOrder: number;
}

export interface PublicCatalogResponse {
  plans: PublicCatalogPlanRow[];
  addOns: PublicCatalogAddOnRow[];
  currency: string;
}

export interface AddonEligibleParent {
  subscriptionId: string;
  planCode: string;
  planName: string;
  expiresAt?: string | null;
}

export interface AddonQuoteResponse {
  eligible: boolean;
  addOnCode: string;
  addOnName: string;
  addonKind?: string | null;
  requiredFlag?: string | null;
  eligibleParents: AddonEligibleParent[];
  reason?: string | null;
  redirectSku?: string | null;
}

export interface EligibilityMatrixRow {
  code: string;
  name: string;
  profession: string;
  productCategory: string;
  isDraft: boolean;
  isVisible: boolean;
  writingAddonsEnabled: boolean;
  speakingAddonsEnabled: boolean;
  tutorBookDiscountEnabled: boolean;
  eligibleAddOnCodes: string[];
}

export interface EligibilityMatrixResponse {
  plans: EligibilityMatrixRow[];
}
