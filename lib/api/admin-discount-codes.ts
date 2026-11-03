import { apiBlobRequest, apiRequest } from './client';

/**
 * Admin Panel > Marketing > Discount Codes (owner handover 2 Nov 2026, Part C).
 * Create and edit use POST/PUT /v1/admin/billing/coupons; everything else is under /v1/admin/billing/discount-codes.
 * Every price, schedule and eligibility decision is made by the server; this file only carries the admin's choices.
 */

export type DiscountMode = 'percentage' | 'fixed' | 'final_price';
export type DiscountScope = 'all' | 'selected';
export type DiscountStatus = 'draft' | 'scheduled' | 'active' | 'paused' | 'expired' | 'exhausted' | 'archived';
export type DiscountAction = 'publish' | 'pause' | 'resume' | 'stop' | 'duplicate' | 'delete';

export interface DiscountCode {
  id: string;
  code: string;
  name: string;
  description: string;
  discountType: DiscountMode;
  discountValue: number;
  currency: string;
  startsAt: string | null;
  endsAt: string | null;
  startsAtLondon: string | null;
  endsAtLondon: string | null;
  usageLimitTotal: number | null;
  usageLimitPerUser: number | null;
  minimumSubtotal: number | null;
  /** The stored status (draft, scheduled, active, paused, inactive, expired, exhausted, archived). */
  status: string;
  /** What buyers see right now: the clock and the usage count decide Scheduled, Expired and Exhausted. */
  effectiveStatus: DiscountStatus;
  scopeMode: DiscountScope;
  offerSummary: string;
  applicablePlanCodes: string[];
  applicableAddOnCodes: string[];
  redemptionCount: number;
  purpose: string | null;
  ownerName: string | null;
  notes: string | null;
  versionCount: number;
  activeVersionNumber: number | null;
  latestVersionNumber: number | null;
  createdAt: string;
  updatedAt: string;
}

export interface DiscountCodeListItem {
  coupon: DiscountCode;
  appliedRedemptions: number;
  reservedRedemptions: number;
  discountGiven: number;
}

export interface DiscountCodeKpis {
  campaigns: number;
  active: number;
  scheduled: number;
  paused: number;
  ended: number;
  appliedRedemptions: number;
  reservedRedemptions: number;
  discountGiven: number;
}

export interface DiscountCodeList {
  items: DiscountCodeListItem[];
  kpis: DiscountCodeKpis;
}

export interface DiscountCodeDetail {
  coupon: DiscountCode;
  createdByName: string | null;
  lastEditedByName: string | null;
  lastEditedAt: string | null;
}

export interface DiscountCodeAuditEvent {
  id: string;
  timestamp: string;
  timestampLondon: string;
  actor: string;
  actorId: string;
  action: string;
  details: string | null;
}

export interface DiscountCatalogueItem {
  code: string;
  name: string;
  price: number;
  currency: string;
  status: string;
}

export interface DiscountCataloguePlan extends DiscountCatalogueItem {
  profession: string;
  productCategory: string;
  isVisible: boolean;
}

export interface DiscountCatalogueAddOn extends DiscountCatalogueItem {
  addonKind: string;
  aiPackageGroup: string;
}

export interface DiscountCatalogue {
  plans: DiscountCataloguePlan[];
  addOns: DiscountCatalogueAddOn[];
}

export interface DiscountCodePayload {
  code: string;
  name: string;
  description?: string;
  discountType: DiscountMode;
  discountValue: number;
  currency?: string;
  startsAt: string | null;
  endsAt: string | null;
  usageLimitTotal: number | null;
  usageLimitPerUser: number | null;
  minimumSubtotal: number | null;
  status: string;
  scopeMode: DiscountScope;
  applicablePlanCodes: string[];
  applicableAddOnCodes: string[];
  notes?: string | null;
  purpose?: string | null;
  ownerName?: string | null;
}

export interface DiscountReportFilter {
  couponId?: string;
  dateFrom?: string;
  dateTo?: string;
  status?: string;
  product?: string;
  profession?: string;
  paymentMethod?: string;
  search?: string;
}

export interface DiscountReportLine {
  code: string;
  name: string;
  original: number;
  discount: number;
  payable: number;
}

export interface DiscountReportRow {
  redemptionId: string;
  couponId: string;
  couponCode: string;
  campaignName: string;
  /** applied (paid) | reserved (priced, not paid yet) | refunded | released (given back, never paid). */
  status: 'applied' | 'reserved' | 'refunded' | 'released';
  confirmedSale: boolean;
  redeemedAt: string;
  redeemedAtLondon: string;
  userId: string;
  buyerName: string;
  buyerEmail: string;
  profession: string;
  quoteId: string;
  paymentReference: string;
  paymentMethod: string;
  paymentStatus: string;
  products: DiscountReportLine[];
  originalAmount: number;
  discountAmount: number;
  payableAmount: number;
  collectedAmount: number;
  refundedAmount: number;
  currency: string;
  couponVersionId: string | null;
}

export interface DiscountReportTotals {
  currency: string;
  redemptions: number;
  confirmedOrders: number;
  grossOriginalSales: number;
  totalDiscountGiven: number;
  netSales: number;
  incompleteOrders: number;
  releasedUses: number;
  refundedOrders: number;
  refundedAmount: number;
}

export interface DiscountReportBreakdown {
  label: string;
  currency: string;
  orders: number;
  gross: number;
  discount: number;
  net: number;
}

export interface DiscountReportProductBreakdown {
  code: string;
  name: string;
  currency: string;
  orders: number;
  gross: number;
  discount: number;
  net: number;
}

/** Refused attempts of one reason: `reason` is the refusal's error code (for example `coupon_paused`), `label` its plain wording. */
export interface DiscountFailedAttemptReason {
  reason: string;
  label: string;
  count: number;
}

/**
 * Refused code entries counted by reason. `byReason` and `total` cover the codes that match a campaign (this one, or every one in the
 * all-campaigns report); `unknownCodes` counts typed codes that match no campaign (a count only). Only the date filter applies.
 */
export interface DiscountFailedAttempts {
  /** The admin switch (Admin > Settings > All backend tunables). Off means no new refused attempts are being recorded. */
  recording: boolean;
  total: number;
  byReason: DiscountFailedAttemptReason[];
  unknownCodes: number;
  truncated: boolean;
  note: string;
}

export interface DiscountReport {
  campaign: { id: string; code: string; name: string } | null;
  total: number;
  page: number;
  pageSize: number;
  truncated: boolean;
  maxRows: number;
  items: DiscountReportRow[];
  summary: {
    definition: string;
    totals: DiscountReportTotals[];
    byProduct: DiscountReportProductBreakdown[];
    byProfession: DiscountReportBreakdown[];
    byPaymentMethod: DiscountReportBreakdown[];
  };
  /** Absent when the server predates the refused-attempts counts; read it defensively. */
  failedAttempts?: DiscountFailedAttempts;
}

const BASE = '/v1/admin/billing/discount-codes';

function reportQuery(filter: DiscountReportFilter, extra?: Record<string, string | number | undefined>): string {
  const qs = new URLSearchParams();
  for (const [key, value] of Object.entries({ ...filter, ...extra })) {
    if (value !== undefined && value !== null && String(value).trim() !== '') qs.set(key, String(value).trim());
  }
  const text = qs.toString();
  return text ? `?${text}` : '';
}

export function fetchDiscountCodes(params?: { status?: string; search?: string }) {
  return apiRequest<DiscountCodeList>(`${BASE}${reportQuery({}, params)}`);
}

export function fetchDiscountCode(id: string) {
  return apiRequest<DiscountCodeDetail>(`${BASE}/${encodeURIComponent(id)}`);
}

export function fetchDiscountCodeAudit(id: string) {
  return apiRequest<{ items: DiscountCodeAuditEvent[] }>(`${BASE}/${encodeURIComponent(id)}/audit`);
}

export function fetchDiscountCodeCatalogue() {
  return apiRequest<DiscountCatalogue>(`${BASE}/catalogue`);
}

/** Creates (id null) or updates a campaign. The code lists are sent as JSON text, as the catalogue endpoints expect. */
export function saveDiscountCode(id: string | null, payload: DiscountCodePayload) {
  const body = JSON.stringify({
    code: payload.code.trim(),
    name: payload.name.trim(),
    description: payload.description ?? '',
    discountType: payload.discountType,
    discountValue: payload.discountValue,
    currency: payload.currency ?? 'GBP',
    startsAt: payload.startsAt,
    endsAt: payload.endsAt,
    usageLimitTotal: payload.usageLimitTotal,
    usageLimitPerUser: payload.usageLimitPerUser,
    minimumSubtotal: payload.minimumSubtotal,
    isStackable: false,
    status: payload.status,
    scopeMode: payload.scopeMode,
    applicablePlanCodesJson: JSON.stringify(payload.scopeMode === 'selected' ? payload.applicablePlanCodes : []),
    applicableAddOnCodesJson: JSON.stringify(payload.scopeMode === 'selected' ? payload.applicableAddOnCodes : []),
    notes: payload.notes ?? null,
    purpose: payload.purpose ?? null,
    ownerName: payload.ownerName ?? null,
  });
  return id
    ? apiRequest<DiscountCode>(`/v1/admin/billing/coupons/${encodeURIComponent(id)}`, { method: 'PUT', body })
    : apiRequest<DiscountCode>('/v1/admin/billing/coupons', { method: 'POST', body });
}

export function runDiscountCodeAction(
  id: string,
  action: DiscountAction,
  body?: { reason?: string; newCode?: string; newName?: string },
) {
  return apiRequest<DiscountCode | { id: string; code: string; deleted: boolean; archived: boolean }>(
    `${BASE}/${encodeURIComponent(id)}/${action}`,
    { method: 'POST', body: JSON.stringify(body ?? {}) },
  );
}

export function fetchDiscountCodeReport(filter: DiscountReportFilter, page = 1, pageSize = 50) {
  return apiRequest<DiscountReport>(`${BASE}/report${reportQuery(filter, { page, pageSize })}`);
}

function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  try {
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
  } finally {
    // Revoke on the next tick so the click has started the download.
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}

/** Downloads the filtered report as a CSV or Excel file. */
export async function downloadDiscountCodeReport(filter: DiscountReportFilter, format: 'csv' | 'xlsx'): Promise<void> {
  const blob = await apiBlobRequest(`${BASE}/report/export${reportQuery(filter, { format })}`);
  saveBlob(blob, `discount-codes-${new Date().toISOString().slice(0, 10)}.${format}`);
}

/** Downloads one campaign's one-to-two page PDF summary (the filter must name the campaign: `couponId`). */
export async function downloadDiscountCodeSummaryPdf(filter: DiscountReportFilter): Promise<void> {
  const blob = await apiBlobRequest(`${BASE}/report/summary-pdf${reportQuery(filter)}`);
  saveBlob(blob, `discount-code-summary-${new Date().toISOString().slice(0, 10)}.pdf`);
}
