/**
 * Typed API client for the Phase 4-10 billing endpoints exposed by
 * BillingExpansionEndpoints.cs:
 *  - manual payments (learner + admin)
 *  - scholarships (admin)
 *  - affiliates (admin)
 *  - dunning campaigns (admin, read-only)
 *  - metrics (admin)
 */
import { apiClient, fetchAuthorizedBlob } from '@/lib/api';
import { stampQuoteAttribution } from './billing-core';

// ── Manual payments ───────────────────────────────────────────────

/** `learner_upload` = the buyer uploaded a file; `gateway_receipt` = the system wrote a
 * receipt row when a card gateway completed, and there is no file to view. */
export type PaymentProofKind = 'learner_upload' | 'gateway_receipt';

export interface ManualPaymentDto {
  id: string;
  userId: string;
  candidateFullName: string;
  candidateEmail: string;
  candidateWhatsApp: string;
  courseName: string;
  courseId: string | null;
  paymentCategory: 'inside_egypt' | 'international' | string;
  amountAmount: number;
  currency: string;
  method: string;
  reference: string;
  /** True when a proof file exists. The storage key is never sent to clients —
   * fetch the bytes via {@link getManualPaymentProofBlob}. Always false for
   * `gateway_receipt` rows, whose evidence is the gateway reference. */
  hasProof: boolean;
  kind: PaymentProofKind | string;
  /** stripe/paypal/easykash/... — set only on `gateway_receipt` rows. */
  gateway: string | null;
  /** The buyer's registered profession at purchase time. */
  professionId: string | null;
  proofWaivedAt: string | null;
  proofWaiverReason: string | null;
  status: 'pending' | 'needs_review' | 'approved' | 'paid' | 'rejected' | 'cancelled' | string;
  submittedAt: string;
  reviewedAt: string | null;
  adminNotes: string | null;
  accessGrantedSubscriptionId?: string | null;
  /** Fulfilment status of the subscription this proof granted, when it granted one. */
  fulfilmentStatus?: FulfilmentStatus | string | null;
  /** Pricing quote the proof was submitted against — lets a rejected learner resubmit for the same order. */
  quoteId?: string | null;
  /** The platform-stored proof record id ("uploaded_proof_id"); the same value as `id`. */
  proofId?: string | null;
  /** Order reference shown to learner and staff: the checkout quote id (the proof id for a quote-less order). */
  orderId?: string | null;
  /** The immutable checkout order this proof was submitted against: every item, discount and total. */
  order?: ManualPaymentOrderDto | null;
  /** Human label of the configured receiving destination the learner chose, e.g. "HSBC bank transfer - Inside the UK". */
  methodLabel?: string | null;
  /** The receiving account / wallet / handle configured for that method (admin settings). */
  receivingAccount?: string | null;
  /** The shareable text (WhatsApp / copy) listing every purchased item. Present on learner-upload rows only. */
  shareMessage?: string | null;
  /** `https://wa.me/<support number>?text=<shareMessage>`; open it only AFTER a submission succeeded. */
  whatsAppUrl?: string | null;
  // ── Ads funnel (docs/ADS-FUNNEL-2026-12-01.md); all optional, older API builds omit them. ──
  /** Where the order started: `ads_page` | `website` | `app`. */
  source?: string | null;
  /** Campaign label (utm_campaign) when the order carries attribution. */
  campaign?: string | null;
  /** What the method asked the customer to transfer when it is another currency than the order. */
  payableAmount?: number | null;
  payableCurrency?: string | null;
  fxRate?: number | null;
  /** `complete` | `pending` (account setup after a quiet ads checkout). */
  registrationStatus?: string | null;
  /** `active` | `held_for_setup` | `pending_verification`. */
  activationStatus?: string | null;
  /** Admin payment alerts already sent for this order (every channel). */
  alertsSent?: number | null;
}

/** `POST /v1/billing/manual-payments/initiate` answer: the method is remembered and, once per order, the customer is e-mailed. */
export interface ManualPaymentInitiateDto {
  orderId: string;
  method: string;
  /** The exact amount the chosen method takes when it is not the order currency; null = pay the order total as shown. */
  payable: { amount: number; currency: string; fxRate: number } | null;
  resumeEmailSent: boolean;
  /** True when the method is paid in another currency but no live exchange rate exists yet: no exact amount can be shown. */
  payableUnavailable?: boolean;
  /** open = nothing in flight; receipt_pending = a receipt for this package is being verified; paid = already paid. */
  paymentState?: 'open' | 'receipt_pending' | 'paid';
  /** The order (this one, or a duplicate of it) that already answers for the money when `paymentState` is not open. */
  coveringOrderId?: string | null;
}

/** Records that the customer is looking at a manual method for this order (idempotent per order + method on the server). */
export async function initiateManualPayment(quoteId: string, method: string): Promise<ManualPaymentInitiateDto> {
  // A bank transfer never passes the card checkout, so the order gets its campaign here (same stamp, same consent rules).
  await stampQuoteAttribution(quoteId);
  return apiClient.post<ManualPaymentInitiateDto>('/v1/billing/manual-payments/initiate', { quoteId, method });
}

/** One admin payment alert (email / WhatsApp) and its delivery state. */
export interface AdminPaymentAlertDto {
  id: string;
  eventKind: string;
  channel: string;
  recipient: string;
  status: string;
  attempts: number;
  sentAt: string | null;
  lastError: string | null;
  createdAt?: string | null;
  subject?: string | null;
}

export async function listAdminPaymentAlerts(quoteId: string): Promise<AdminPaymentAlertDto[]> {
  // The server pages the log ({ total, page, pageSize, items }); one order has only a handful of rows, so read the first 100.
  const res = await apiClient.get<{ items?: AdminPaymentAlertDto[] } | AdminPaymentAlertDto[]>(
    `/v1/admin/billing/payment-alerts?quoteId=${encodeURIComponent(quoteId)}&pageSize=100`,
  );
  return Array.isArray(res) ? res : (res?.items ?? []);
}

export function resendAdminPaymentAlert(id: string): Promise<AdminPaymentAlertDto> {
  return apiClient.post<AdminPaymentAlertDto>(`/v1/admin/billing/payment-alerts/${encodeURIComponent(id)}/resend`, {});
}

/** Sends a test alert on every configured channel (email to support@ only; WhatsApp when configured). */
export function sendTestAdminPaymentAlert(): Promise<unknown> {
  return apiClient.post<unknown>('/v1/admin/billing/payment-alerts/test', {});
}

/** One purchased line of a locked checkout order. Amounts are in the order currency. */
export interface ManualPaymentOrderItemDto {
  kind: 'plan' | 'addon' | string;
  code: string;
  name: string;
  quantity: number;
  /** Line price before any discount code (for quantity > 1 the line total). */
  listAmount: number;
  discountAmount: number;
  payableAmount: number;
}

/** The immutable checkout order (the saved quote), as the server priced it. */
export interface ManualPaymentOrderDto {
  orderId: string;
  currency: string;
  items: ManualPaymentOrderItemDto[];
  subtotalAmount: number;
  discountAmount: number;
  totalAmount: number;
  couponCode: string | null;
  /** Live payment state of this order and any duplicate of it (absent on rows rebuilt from a stored submission). */
  paymentState?: 'open' | 'receipt_pending' | 'paid';
  coveringOrderId?: string | null;
}

/** Result of uploading a transfer screenshot / receipt. `proofId` is what the submission references. */
export interface ManualPaymentProofUploadDto {
  proofId: string;
  contentType: string;
  sizeBytes: number;
}

export interface ManualPaymentSubmitRequest {
  quoteId?: string | null;
  amountAmount: number;
  currency: string;
  /** Required. The key of an ACTIVE configured payment method (the receiving bank / wallet). */
  method: string;
  /** Optional transfer reference / sender details. */
  reference?: string;
  proofUrl?: string;
  candidateFullName: string;
  candidateEmail: string;
  candidateWhatsApp?: string;
  courseName: string;
  courseId?: string | null;
  paymentCategory: 'inside_egypt' | 'international' | string;
  /** Required unless `proofBase64` is sent: the id returned by `uploadManualPaymentProof`. */
  proofId?: string;
  /** Legacy: base-64 proof file sent with the submission. Prefer `proofId`. */
  proofBase64?: string;
}

export async function submitManualPayment(payload: ManualPaymentSubmitRequest): Promise<ManualPaymentDto> {
  if (payload.quoteId) await stampQuoteAttribution(payload.quoteId);
  return apiClient.post<ManualPaymentDto>('/v1/billing/manual-payments', payload);
}

export function listOwnManualPayments(): Promise<ManualPaymentDto[]> {
  return apiClient.get<ManualPaymentDto[]>('/v1/billing/manual-payments/mine');
}

/** The locked checkout order behind a quote id, for the proof page and the shared message. 404 when it is not the caller's. */
export function fetchManualPaymentOrder(quoteId: string): Promise<ManualPaymentOrderDto> {
  return apiClient.get<ManualPaymentOrderDto>(`/v1/billing/manual-payments/order?quoteId=${encodeURIComponent(quoteId)}`);
}

/** The learner's own uploaded proof (private; only the uploader and authorised staff can read a proof). */
export function getOwnManualPaymentProofBlob(id: string): Promise<Blob> {
  return fetchAuthorizedBlob(`/v1/billing/manual-payments/${encodeURIComponent(id)}/proof`);
}

export interface ManualPaymentListResponse {
  total: number;
  page: number;
  pageSize: number;
  items: ManualPaymentDto[];
}

export interface AdminManualPaymentListParams {
  status?: string;
  kind?: PaymentProofKind | string;
  /** 1-based. */
  page?: number;
  /** Server clamps to 1..200. */
  pageSize?: number;
  /** `ads_page` | `website` | `app`. */
  source?: string;
  /** ISO date (yyyy-mm-dd), inclusive. */
  from?: string;
  to?: string;
  method?: string;
  /** Free text matched against the order's product names / codes. */
  product?: string;
}

/** Server-paged — the dashboard must render `total` and drive `page` itself; the
 * response is never the whole table. */
export function listAdminManualPayments(params: AdminManualPaymentListParams = {}): Promise<ManualPaymentListResponse> {
  const q = new URLSearchParams();
  if (params.status) q.set('status', params.status);
  if (params.kind) q.set('kind', params.kind);
  if (params.page) q.set('page', String(params.page));
  if (params.pageSize) q.set('pageSize', String(params.pageSize));
  if (params.source) q.set('source', params.source);
  if (params.from) q.set('from', params.from);
  if (params.to) q.set('to', params.to);
  if (params.method) q.set('method', params.method);
  if (params.product) q.set('product', params.product);
  const qs = q.toString();
  return apiClient.get<ManualPaymentListResponse>(`/v1/admin/billing/manual-payments/${qs ? `?${qs}` : ''}`);
}

/**
 * Approve & activate every item of the order. For a learner-uploaded proof the server REQUIRES
 * `fundsConfirmed: true` (the admin checked the funds actually reached OET); a screenshot alone never
 * activates anything. Idempotent: approving twice never grants twice.
 */
export function approveManualPayment(id: string, notes?: string, fundsConfirmed?: boolean): Promise<ManualPaymentDto> {
  return apiClient.post<ManualPaymentDto>(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/approve`, { notes, fundsConfirmed });
}

/** Reject / request a new proof. The server requires a non-empty reason for a learner-uploaded proof; the learner sees it. */
export function rejectManualPayment(id: string, notes?: string): Promise<ManualPaymentDto> {
  return apiClient.post<ManualPaymentDto>(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/reject`, { notes });
}

/**
 * Move a manual payment between the two non-terminal states
 * (`pending` ↔ `needs_review`). Approve/reject handle the terminal outcomes.
 */
export function setManualPaymentStatus(id: string, status: 'pending' | 'needs_review', notes?: string): Promise<ManualPaymentDto> {
  return apiClient.post<ManualPaymentDto>(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/status`, { status, notes });
}

/**
 * Release a pending offline order whose payment was confirmed out-of-band (the owner
 * saw the transfer land) without waiting for the learner to upload a file. Audited.
 */
export function waiveManualPaymentProof(id: string, reason: string): Promise<ManualPaymentDto> {
  return apiClient.post<ManualPaymentDto>(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/waive-proof`, { reason });
}

/** Undo a mis-clicked Reject: `rejected` → `pending`. */
export function reopenManualPayment(id: string, notes?: string): Promise<ManualPaymentDto> {
  return apiClient.post<ManualPaymentDto>(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/reopen`, { notes });
}

/**
 * Fetch the uploaded proof file as a Blob for the admin verification dashboard.
 * The caller inspects `blob.type` to render an inline image or embedded PDF, and
 * owns createObjectURL/revoke. Authorized via the admin session.
 */
export function getManualPaymentProofBlob(id: string): Promise<Blob> {
  return fetchAuthorizedBlob(`/v1/admin/billing/manual-payments/${encodeURIComponent(id)}/proof`);
}

// ── Manual fulfilment queue ──────────────────────────────────────

export type DeliveryMethod = 'automatic_web' | 'manual_web' | 'whatsapp' | 'manual_material';

export type FulfilmentStatus = 'auto' | 'pending_manual' | 'pending_verification' | 'processing' | 'fulfilled';

/** A paid order awaiting an admin hand-over. New purchases stay Pending; legacy
 * active-subscription orders are also represented by their fulfilment state.
 * Amount / gateway / transaction fields are populated from the proof or the
 * completed gateway transaction so the admin can verify the order quickly. */
export interface PendingFulfilmentDto {
  subscriptionId: string;
  userId: string;
  displayName: string;
  email: string;
  planCode: string;
  planName: string;
  deliveryMethod: DeliveryMethod | string;
  telegramInviteUrl: string | null;
  deliveryInstructions: string | null;
  status: string;
  fulfilmentStatus: FulfilmentStatus | string;
  startedAt: string;
  changedAt: string;
  proof: ManualPaymentDto | null;
  webAccessReleased: boolean;
  externalOnly: boolean;
  amount: number;
  currency: string;
  gateway: string | null;
  transactionId: string | null;
  paymentMethod: string | null;
  paidAt: string | null;
  orderId: string | null;
  paymentStatus: string;
}

export function listPendingFulfilment(): Promise<PendingFulfilmentDto[]> {
  return apiClient.get<PendingFulfilmentDto[]>('/v1/admin/billing/fulfilment/');
}

/** Hand the package over. External-only material is recorded as delivered without activating
 * the subscription; other manual methods release the configured platform access. */
export function markSubscriptionFulfilled(subscriptionId: string, notes?: string): Promise<PendingFulfilmentDto> {
  return apiClient.post<PendingFulfilmentDto>(
    `/v1/admin/billing/fulfilment/subscriptions/${encodeURIComponent(subscriptionId)}/mark-fulfilled`,
    { notes },
  );
}

// ── TutorBook delivery ledger (Final Master brief, 30 Oct 2026) ───────────────

/** A subscription that holds a TutorBook. `owed` is true until an admin marks the book delivered. */
export interface TutorBookDeliveryDto {
  subscriptionId: string;
  userId: string;
  displayName: string;
  email: string;
  planCode: string;
  planName: string;
  status: string;
  startedAt: string;
  deliveredAt: string | null;
  deliveredBy: string | null;
  owed: boolean;
}

export type TutorBookDeliveryFilter = 'owed' | 'delivered' | 'all';

export function listTutorBookDeliveries(status: TutorBookDeliveryFilter = 'owed'): Promise<TutorBookDeliveryDto[]> {
  return apiClient.get<TutorBookDeliveryDto[]>(`/v1/admin/billing/tutorbook-deliveries/?status=${encodeURIComponent(status)}`);
}

/** Records that the owner delivered the TutorBook (or puts it back to owed). Never grants or removes access. */
export function setTutorBookDelivered(subscriptionId: string, delivered: boolean): Promise<TutorBookDeliveryDto> {
  return apiClient.post<TutorBookDeliveryDto>(
    `/v1/admin/billing/tutorbook-deliveries/${encodeURIComponent(subscriptionId)}/delivered`,
    { delivered },
  );
}

// ── Existing-buyer access audit ──────────────────────────────────

export interface PaidAccessIssueDto {
  code: string;
  detail: string;
  /** True when the leftover is provably older than the package (safe to repair); false needs a person. */
  repairable: boolean;
  moduleKey?: string | null;
}

export interface PaidAccessAuditItemDto {
  subscriptionId: string;
  userId: string;
  /** Masked (first letter and domain only): this page may be shared on screen. */
  learnerEmail: string;
  planCode: string;
  fulfilmentStatus: string;
  paymentEvidence: 'gateway' | 'proof' | string;
  activatedAt: string;
  issues: PaidAccessIssueDto[];
}

export interface PaidAccessAuditDto {
  generatedAt: string;
  verifiedPaidActive: number;
  adminGrantedActive: number;
  affected: number;
  repairable: number;
  items: PaidAccessAuditItemDto[];
}

export interface PaidAccessReconcileDto {
  ranAt: string;
  learnersRepaired: number;
  switchesCleared: number;
  leftForReview: number;
  repairedUserIds: string[];
}

/** Read-only: active, verified-paid packages whose content is hidden by a leftover per-user switch or a broken plan link. */
export function fetchPaidAccessAudit(): Promise<PaidAccessAuditDto> {
  return apiClient.get<PaidAccessAuditDto>('/v1/admin/billing/access-audit/');
}

/** Removes only the leftover "off" switches that predate the package (audited, idempotent). Empty list = every affected learner. */
export function reconcilePaidAccess(userIds: string[] = []): Promise<PaidAccessReconcileDto> {
  return apiClient.post<PaidAccessReconcileDto>('/v1/admin/billing/access-audit/reconcile', { userIds });
}

/** Resolve (creating if missing) the Invoice for one exact subscription, so the
 * Payment Proofs / Pending Fulfilment queue can open the same Evidence / PDF views
 * Billing Ops' Invoices tab uses. `invoiceId` is `null` for a free order — there is
 * nothing to invoice. Idempotent; safe to call every time the admin opens the action. */
export function ensureAdminBillingInvoiceForSubscription(subscriptionId: string): Promise<{ invoiceId: string | null }> {
  return apiClient.post<{ invoiceId: string | null }>(
    `/v1/admin/billing/fulfilment/subscriptions/${encodeURIComponent(subscriptionId)}/ensure-invoice`,
    {},
  );
}

// ── Payment methods (admin-configurable) ─────────────────────────

export interface PaymentMethodConfigDto {
  id: string;
  key: string;
  label: string;
  category: 'inside_egypt' | 'international' | string;
  detail: string;
  meta: string | null;
  instructions: string;
  note: string | null;
  referenceRule: boolean;
  showQr: boolean;
  /** True when an admin has uploaded a QR image (fetch it via {@link fetchPaymentMethodQrBlob}). */
  hasQrImage: boolean;
  iconName: string | null;
  isActive: boolean;
  displayOrder: number;
  createdAt: string;
  updatedAt: string;
}

export interface PaymentMethodConfigUpsertRequest {
  key: string;
  label: string;
  category: string;
  detail: string;
  meta?: string | null;
  instructions: string;
  note?: string | null;
  referenceRule: boolean;
  showQr: boolean;
  iconName?: string | null;
  isActive: boolean;
  displayOrder: number;
}

/** Active payment methods shown to learners on the manual-payment page, ordered by displayOrder. */
export function listPublicPaymentMethods(): Promise<PaymentMethodConfigDto[]> {
  // Manual methods only: an automatic gateway confirms its own payments and never takes a receipt (the server filters too).
  return apiClient
    .get<PaymentMethodConfigDto[]>('/v1/billing/payment-methods')
    .then((rows) => (Array.isArray(rows) ? rows : []).filter((method) => !/whop|fawaterak|stripe|paypal/i.test(method.key)));
}

/**
 * Fetch a payment-method QR image as a Blob (the endpoint requires auth, so the
 * caller builds an object URL rather than putting a token in an <img src>).
 */
export function fetchPaymentMethodQrBlob(key: string): Promise<Blob> {
  return fetchAuthorizedBlob(`/v1/billing/payment-methods/${encodeURIComponent(key)}/qr`);
}

export function listAdminPaymentMethods(): Promise<PaymentMethodConfigDto[]> {
  return apiClient.get<PaymentMethodConfigDto[]>('/v1/admin/billing/payment-methods');
}

export function upsertPaymentMethod(payload: PaymentMethodConfigUpsertRequest): Promise<PaymentMethodConfigDto> {
  return apiClient.post<PaymentMethodConfigDto>('/v1/admin/billing/payment-methods', payload);
}

export function deletePaymentMethod(id: string): Promise<void> {
  return apiClient.delete(`/v1/admin/billing/payment-methods/${encodeURIComponent(id)}`);
}

/** Upload a QR image (base64, no data: prefix) for a method. Returns the updated config. */
export function uploadPaymentMethodQr(key: string, imageBase64: string): Promise<PaymentMethodConfigDto> {
  return apiClient.post<PaymentMethodConfigDto>(
    `/v1/admin/billing/payment-methods/${encodeURIComponent(key)}/qr`,
    { imageBase64 },
  );
}

export interface AdminPaymentGatewayDto {
  name: string;
  label: string;
  candidateLabel: string;
  region: string;
  mode: string;
  iconName: string;
  isEnabled: boolean;
  isPrimary: boolean;
  displayOrder: number;
  isConfigured: boolean;
  apiKeyMasked: string;
  hashKeyMasked: string;
  providerKey: string | null;
  webhookSecretMasked: string;
  companyId: string | null;
  v3ClientId?: string | null;
  v3SecretMasked?: string;
  v3ApiBaseUrl?: string | null;
}

export interface AdminPaymentGatewayUpdateRequest {
  isEnabled?: boolean;
  isPrimary?: boolean;
  displayOrder?: number;
  apiKey?: string | null;
  hashApiKey?: string | null;
  providerKey?: string | null;
  webhookSecret?: string | null;
  companyId?: string | null;
  v3ClientId?: string | null;
  v3ClientSecret?: string | null;
  v3ApiBaseUrl?: string | null;
  /** Which regional placement of the gateway to change; defaults to its Global placement. */
  region?: 'global' | 'egypt';
}

export interface AdminPaymentGatewayLayoutItem {
  name: string;
  isEnabled: boolean;
}

/** Saves one region's complete order + ON/OFF. The first live gateway becomes MAIN. */
export function saveAdminPaymentGatewayLayout(
  region: 'global' | 'egypt',
  items: AdminPaymentGatewayLayoutItem[],
): Promise<AdminPaymentGatewayDto[]> {
  return apiClient.put<AdminPaymentGatewayDto[]>('/v1/admin/billing/payment-gateways/layout', {
    region,
    items,
  });
}

export function listAdminPaymentGateways(): Promise<AdminPaymentGatewayDto[]> {
  return apiClient.get<AdminPaymentGatewayDto[]>('/v1/admin/billing/payment-gateways');
}

export interface CheckoutSelfCheckItem {
  id: string;
  title: string;
  status: 'pass' | 'fail' | 'warn';
  detail: string;
}

export interface CheckoutSelfCheckReport {
  ranAt: string;
  passed: boolean;
  failures: number;
  warnings: number;
  checks: CheckoutSelfCheckItem[];
}

/** On-demand, admin-only proof that gateway priority only changes order/default, never the payment categories. */
export function runAdminCheckoutSelfCheck(): Promise<CheckoutSelfCheckReport> {
  return apiClient.post<CheckoutSelfCheckReport>('/v1/admin/billing/checkout-self-check', {});
}

export interface AdminPaymentGatewayPingResult {
  ok: boolean;
  status: number;
  reason: string;
  apiVersion?: string;
  environment?: string;
}

/** Read-only connection check. For Fawaterak it signs in with the v3 client and lists payment methods; it creates no payment. */
export function pingAdminPaymentGateway(name: string): Promise<AdminPaymentGatewayPingResult> {
  return apiClient.post<AdminPaymentGatewayPingResult>(
    `/v1/admin/billing/payment-gateways/${encodeURIComponent(name)}/ping`,
    {},
  );
}

export function updateAdminPaymentGateway(
  name: string,
  payload: AdminPaymentGatewayUpdateRequest,
): Promise<AdminPaymentGatewayDto> {
  return apiClient.patch<AdminPaymentGatewayDto>(
    `/v1/admin/billing/payment-gateways/${encodeURIComponent(name)}`,
    payload,
  );
}

// ── Scholarships ──────────────────────────────────────────────────

export interface ScholarshipDto {
  id: string;
  userId: string;
  grantedByAdminId: string;
  reason: string;
  accessTier: string;
  entitlementsJson: string;
  grantedAt: string;
  expiresAt: string | null;
  revokedAt: string | null;
  revokedByAdminId: string | null;
  adminNotes: string | null;
  status: 'pending' | 'active' | 'revoked' | 'expired' | string;
}

export interface ScholarshipGrantRequest {
  userId: string;
  reason: string;
  accessTier: string;
  entitlementsJson?: string | null;
  expiresAt?: string | null;
  adminNotes?: string | null;
}

export function listScholarships(status?: string): Promise<ScholarshipDto[]> {
  const qs = status ? `?status=${encodeURIComponent(status)}` : '';
  return apiClient.get<ScholarshipDto[]>(`/v1/admin/billing/scholarships/${qs}`);
}

export function grantScholarship(payload: ScholarshipGrantRequest): Promise<ScholarshipDto> {
  return apiClient.post<ScholarshipDto>('/v1/admin/billing/scholarships/', payload);
}

export function revokeScholarship(id: string): Promise<ScholarshipDto> {
  return apiClient.post<ScholarshipDto>(`/v1/admin/billing/scholarships/${encodeURIComponent(id)}/revoke`, {});
}

// ── Affiliates ────────────────────────────────────────────────────

export interface AffiliateDto {
  id: string;
  code: string;
  ownerName: string;
  contactEmail: string;
  commissionPercent: number;
  cookieDays: number;
  payoutThresholdAmount: number;
  payoutCurrency: string;
  payoutMethod: string;
  status: 'active' | 'paused' | 'terminated' | string;
  createdAt: string;
  updatedAt: string;
}

export interface AffiliateUpsertRequest {
  code: string;
  ownerName: string;
  contactEmail: string;
  commissionPercent: number;
  cookieDays?: number | null;
  payoutThresholdAmount: number;
  payoutCurrency?: string | null;
  payoutMethod?: string | null;
  status?: string | null;
}

export function listAffiliates(): Promise<AffiliateDto[]> {
  return apiClient.get<AffiliateDto[]>('/v1/admin/billing/affiliates/');
}

export function createAffiliate(payload: AffiliateUpsertRequest): Promise<AffiliateDto> {
  return apiClient.post<AffiliateDto>('/v1/admin/billing/affiliates/', payload);
}

export function updateAffiliate(id: string, payload: AffiliateUpsertRequest): Promise<AffiliateDto> {
  return apiClient.put<AffiliateDto>(`/v1/admin/billing/affiliates/${encodeURIComponent(id)}`, payload);
}

// ── Dunning + metrics (read-only) ─────────────────────────────────

export interface DunningCampaignDto {
  id: string;
  subscriptionId: string;
  userId: string;
  status: string;
  startedAt: string;
  nextAttemptAt: string;
  attemptCount: number;
  lastFailureCode: string | null;
  lastFailureReason: string | null;
  stepsCompletedCsv: string;
}

export function listDunningCampaigns(status?: string): Promise<DunningCampaignDto[]> {
  const qs = status ? `?status=${encodeURIComponent(status)}` : '';
  return apiClient.get<DunningCampaignDto[]>(`/v1/admin/billing/dunning/${qs}`);
}

export interface BillingMetricDto {
  id: string;
  metricDate: string;
  metricCode: string;
  region: string;
  currency: string;
  value: number;
  detailsJson: string | null;
  computedAt: string;
}

export function readBillingMetrics(params: { from: string; to: string; code?: string; region?: string }): Promise<BillingMetricDto[]> {
  const q = new URLSearchParams({ from: params.from, to: params.to });
  if (params.code) q.set('code', params.code);
  if (params.region) q.set('region', params.region);
  return apiClient.get<BillingMetricDto[]>(`/v1/admin/billing/metrics/?${q.toString()}`);
}

export function rollupBillingMetrics(date?: string): Promise<string> {
  const qs = date ? `?date=${encodeURIComponent(date)}` : '';
  return apiClient.post<string>(`/v1/admin/billing/metrics/rollup${qs}`, {});
}

// ── Stripe accounts (admin-managed, multi-account) ────────────────

/** Masked admin view of a stored Stripe account — the server never returns
 * decrypted secrets, only presence flags and a `sk_live_••••1234`-style hint.
 * The default active account's keys drive checkout AND webhook verification. */
export interface StripeAccountProfileDto {
  id: string;
  label: string;
  mode: 'test' | 'live' | string;
  publishableKey: string | null;
  hasSecretKey: boolean;
  secretKeyHint: string | null;
  hasWebhookSecret: boolean;
  /** acct_… recorded by the last successful test-connection call. */
  stripeAccountId: string | null;
  routingCountriesCsv: string | null;
  isActive: boolean;
  isDefault: boolean;
  lastTestResult: string | null;
  lastTestedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface StripeAccountUpsertRequest {
  label?: string;
  mode?: 'test' | 'live' | string;
  publishableKey?: string | null;
  /** Full sk_… key on create/rotate; omit or send blank on update to keep the stored key. */
  secretKey?: string | null;
  /** whsec_…; omit to keep, empty string to clear. */
  webhookSecret?: string | null;
  routingCountriesCsv?: string | null;
  isActive?: boolean | null;
  isDefault?: boolean;
}

export function listStripeAccounts(): Promise<StripeAccountProfileDto[]> {
  return apiClient.get<StripeAccountProfileDto[]>('/v1/admin/billing/stripe-accounts/');
}

export function createStripeAccount(payload: StripeAccountUpsertRequest): Promise<StripeAccountProfileDto> {
  return apiClient.post<StripeAccountProfileDto>('/v1/admin/billing/stripe-accounts/', payload);
}

export function updateStripeAccount(id: string, payload: StripeAccountUpsertRequest): Promise<StripeAccountProfileDto> {
  return apiClient.put<StripeAccountProfileDto>(`/v1/admin/billing/stripe-accounts/${encodeURIComponent(id)}`, payload);
}

/** Atomically switch which account powers checkout + webhooks (audited server-side). */
export function setDefaultStripeAccount(id: string): Promise<StripeAccountProfileDto> {
  return apiClient.post<StripeAccountProfileDto>(`/v1/admin/billing/stripe-accounts/${encodeURIComponent(id)}/set-default`, {});
}

/** Calls Stripe GET /v1/account with the stored key and records acct id + result. */
export function testStripeAccountConnection(id: string): Promise<StripeAccountProfileDto> {
  return apiClient.post<StripeAccountProfileDto>(`/v1/admin/billing/stripe-accounts/${encodeURIComponent(id)}/test-connection`, {});
}

export function deleteStripeAccount(id: string): Promise<void> {
  return apiClient.delete(`/v1/admin/billing/stripe-accounts/${encodeURIComponent(id)}`);
}

// ── Orders ledger (Admin > Billing > Orders > All orders) ───────────
// docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md: one authoritative list of every order, landing page included.

export interface LandingOrderQueryParams {
  source?: string;
  paymentStatus?: string;
  fulfilmentStatus?: string;
  gateway?: string;
  search?: string;
  campaign?: string;
  from?: string;
  to?: string;
  scope?: 'activity' | 'paid' | 'all';
  page?: number;
  pageSize?: number;
}

export interface LandingOrderAnalyticsDto {
  ga4: string;
  ga4Note: string | null;
  meta: string;
  tikTok: string;
}

export interface LandingOrderRowDto {
  orderId: string;
  source: string;
  sourceLabel: string;
  createdAt: string;
  paidAt: string | null;
  userId: string;
  customerName: string;
  customerEmail: string;
  accountStatus: 'registration_pending' | 'registered' | string;
  profession: string | null;
  examFormat: string | null;
  product: string;
  items: string[];
  couponCode: string | null;
  amount: number;
  currency: string;
  payableAmount: number | null;
  payableCurrency: string | null;
  method: string;
  gatewayReference: string | null;
  startedOnNote: string | null;
  paymentStatus: string;
  fulfilmentStatus: string;
  note: string | null;
  refundedAmount: number;
  duplicatePayments: number;
  campaign: string | null;
  utmSource: string | null;
  utmMedium: string | null;
  hasClickId: boolean;
  attributionStatus: 'present' | 'landing_only' | 'missing' | string;
  proofId: string | null;
  proofStatus: string | null;
  hasProofFile: boolean;
  rejectionReason: string | null;
  invoiceId: string | null;
  invoiceNumber: number | null;
  registrationEmail: string;
  registrationEmailAt: string | null;
  adminNotified: boolean;
  analytics: LandingOrderAnalyticsDto;
  isTest: boolean;
}

export interface LandingOrderPageDto {
  items: LandingOrderRowDto[];
  total: number;
  page: number;
  pageSize: number;
}

export interface LandingOrderTotalsDto {
  currency: string;
  paidOrders: number;
  totalSales: number;
  attributedSales: number;
  unattributedSales: number;
  refunds: number;
  netReceipts: number;
}

export interface LandingOrderGroupDto {
  key: string;
  label: string;
  currency: string;
  paidOrders: number;
  totalSales: number;
  refunds: number;
  netReceipts: number;
}

export interface LandingOrderSummaryDto {
  orders: number;
  paidOrders: number;
  awaitingRegistration: number;
  pendingVerification: number;
  awaitingPayment: number;
  missingAttribution: number;
  duplicatePayments: number;
  totals: LandingOrderTotalsDto[];
  bySource: LandingOrderGroupDto[];
  byCampaign: LandingOrderGroupDto[];
  campaigns: string[];
}

export interface LandingOrderDetailDto {
  row: LandingOrderRowDto;
  transactions: {
    id: string; gateway: string; gatewayTransactionId: string; status: string; amount: number; currency: string;
    payableAmount: number | null; payableCurrency: string | null; createdAt: string; updatedAt: string;
  }[];
  proofs: {
    id: string; kind: string; status: string; method: string; reference: string; submittedAt: string;
    reviewedAt: string | null; hasFile: boolean; adminNotes: string | null;
  }[];
  emails: { code: string; status: string; createdAt: string; sentAt: string | null; failureReason: string | null }[];
  alerts: { kind: string; channel: string; status: string; createdAt: string }[];
  timeline: { at: string; action: string; actor: string | null }[];
  attribution: Record<string, string>;
}

export interface LandingReconcileItemDto {
  orderId: string;
  paymentStatus: string;
  fulfilmentStatus: string;
  findings: string[];
  actions: string[];
  errors: string[];
}

export interface LandingReconcileReportDto {
  applied: boolean;
  checked: number;
  withFindings: number;
  repaired: number;
  items: LandingReconcileItemDto[];
}

function ledgerQuery(params: LandingOrderQueryParams): string {
  const query = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value === undefined || value === null || value === '' || value === '__all') continue;
    query.set(key, String(value));
  }
  const text = query.toString();
  return text ? `?${text}` : '';
}

export function listLandingOrders(params: LandingOrderQueryParams): Promise<LandingOrderPageDto> {
  return apiClient.get<LandingOrderPageDto>(`/v1/admin/billing/orders-ledger/${ledgerQuery(params)}`);
}

export function getLandingOrdersSummary(params: LandingOrderQueryParams): Promise<LandingOrderSummaryDto> {
  return apiClient.get<LandingOrderSummaryDto>(`/v1/admin/billing/orders-ledger/summary${ledgerQuery(params)}`);
}

export function getLandingOrder(orderId: string): Promise<LandingOrderDetailDto> {
  return apiClient.get<LandingOrderDetailDto>(`/v1/admin/billing/orders-ledger/${encodeURIComponent(orderId)}`);
}

/** The raw stored attribution including ad-click and Google identifiers. System admins only. */
export function getLandingOrderAttribution(orderId: string): Promise<Record<string, string>> {
  return apiClient.get<Record<string, string>>(`/v1/admin/billing/orders-ledger/${encodeURIComponent(orderId)}/attribution`);
}

/** The filtered orders as a CSV file (never ad-click or Google identifiers). */
export function downloadLandingOrdersCsv(params: LandingOrderQueryParams): Promise<Blob> {
  return fetchAuthorizedBlob(`/v1/admin/billing/orders-ledger/export${ledgerQuery({ ...params, page: undefined, pageSize: undefined })}`);
}

export function reconcileLandingOrders(body: {
  orderIds?: string[];
  source?: string;
  sinceDays?: number;
  apply: boolean;
  resendRegistrationEmails?: boolean;
}): Promise<LandingReconcileReportDto> {
  return apiClient.post<LandingReconcileReportDto>('/v1/admin/billing/orders-ledger/reconcile', body);
}

export function resendLandingOrderRegistrationEmail(orderId: string): Promise<{ status: string; message: string }> {
  return apiClient.post<{ status: string; message: string }>(
    `/v1/admin/billing/orders-ledger/${encodeURIComponent(orderId)}/resend-registration-email`,
    {},
  );
}
