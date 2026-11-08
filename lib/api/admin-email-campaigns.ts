import { apiBlobRequest, apiRequest } from './client';

/**
 * Admin Panel > Marketing > Email Campaigns (owner handover V4.0, 8 Nov 2026).
 * Every route is under /v1/admin/email-campaigns. These types mirror the C# records in
 * backend/src/OetLearner.Api/Services/EmailCampaigns/EmailCampaignContracts.cs (JSON is camelCase).
 * The server decides who is eligible, what a send costs and whether a round may start; this file only carries the admin's choices.
 */

export type EmailCampaignDestinationKind = 'none' | 'packages' | 'app_page' | 'custom_url';
export type EmailCampaignAudienceMode = 'all_registered' | 'opted_in';
export type EmailCampaignRoundMode = 'next' | 'resend';
export type EmailCampaignResendScope = 'round' | 'all' | 'failed';
export type EmailCampaignRoundState = 'scheduled' | 'sending' | 'paused' | 'completed' | 'cancelled';
export type EmailCampaignStatus = 'draft' | 'scheduled' | 'sending' | 'paused' | 'completed' | 'cancelled';
export type EmailCampaignRecipientStatus =
  | 'queued'
  | 'sending'
  | 'sent'
  | 'delivered'
  | 'failed'
  | 'bounced'
  | 'skipped'
  | 'cancelled';

/** Create or edit a campaign. A null/absent field leaves the stored value unchanged; an empty text clears an optional one. */
export interface EmailCampaignInput {
  name?: string | null;
  subject?: string | null;
  preheader?: string | null;
  headline?: string | null;
  /** The message in the small safe markup (blank line = paragraph, ## heading, - bullets, **bold**, *italic*, [label](https://...)). */
  body?: string | null;
  imageAltText?: string | null;
  ctaLabel?: string | null;
  destinationKind?: EmailCampaignDestinationKind | null;
  destinationValue?: string | null;
  couponId?: string | null;
  termsText?: string | null;
  audienceMode?: EmailCampaignAudienceMode | null;
  segmentJson?: string | null;
  isTemplate?: boolean | null;
}

/** One thing wrong (or worth knowing) about a campaign. A blocking issue stops a real send; it never stops saving a draft. */
export interface EmailCampaignIssue {
  field: string;
  code: string;
  message: string;
  blocking: boolean;
}

export interface EmailCampaignTotals {
  targeted: number;
  queued: number;
  /** Accepted by the mail provider. */
  sent: number;
  /** Only when the provider confirmed delivery. */
  delivered: number;
  failed: number;
  bounced: number;
  skipped: number;
  clicked: number;
  unsubscribed: number;
}

export interface EmailCampaignView {
  id: string;
  name: string;
  subject: string;
  preheader: string | null;
  headline: string | null;
  body: string;
  imageUrl: string | null;
  imageAltText: string | null;
  ctaLabel: string | null;
  destinationKind: EmailCampaignDestinationKind;
  destinationValue: string | null;
  destinationUrl: string | null;
  couponId: string | null;
  couponCode: string | null;
  termsText: string | null;
  audienceMode: EmailCampaignAudienceMode;
  segmentJson: string;
  contentVersion: number;
  isTemplate: boolean;
  duplicatedFromId: string | null;
  lastTestVersion: number;
  lastTestAt: string | null;
  lastTestTo: string | null;
  testCurrent: boolean;
  status: EmailCampaignStatus;
  createdByAdminName: string;
  createdAt: string;
  updatedAt: string;
}

export interface EmailCampaignRoundView {
  id: string;
  number: number;
  mode: EmailCampaignRoundMode;
  resendScope: EmailCampaignResendScope | null;
  resendOfRoundId: string | null;
  requestedBatchSize: number | null;
  intendedCount: number;
  state: EmailCampaignRoundState;
  contentVersion: number;
  approvedByAdminName: string;
  approvedAt: string;
  scheduledAt: string | null;
  startedAt: string | null;
  pausedAt: string | null;
  completedAt: string | null;
  totals: EmailCampaignTotals;
}

export interface EmailCampaignListItem {
  id: string;
  name: string;
  subject: string;
  isTemplate: boolean;
  status: EmailCampaignStatus;
  contentVersion: number;
  rounds: number;
  totals: EmailCampaignTotals;
  updatedAt: string;
  lastSendAt: string | null;
  createdByAdminName: string;
}

export interface EmailCampaignDetail {
  campaign: EmailCampaignView;
  rounds: EmailCampaignRoundView[];
  totals: EmailCampaignTotals;
  issues: EmailCampaignIssue[];
}

export interface EmailCampaignPreview {
  subject: string;
  preheader: string | null;
  html: string;
  text: string;
  /** Plain names of the optional parts present in this email (Poster, Headline, Coupon, Button ...). */
  sections: string[];
  issues: EmailCampaignIssue[];
}

/** Which people a round would reach. `size` or `all` for a next round; `resendScope` for a resend. */
export interface EmailCampaignPlanRequest {
  mode: EmailCampaignRoundMode;
  size?: number | null;
  all?: boolean | null;
  resendScope?: EmailCampaignResendScope | null;
  resendOfRoundId?: string | null;
  scheduledAt?: string | null;
}

export interface EmailCampaignAudienceCounts {
  eligible: number;
  optedInEligible: number;
  previouslyTargeted: number;
  remaining: number;
}

/** What the provider's plan still allows, worked out from the figure the owner read off the provider's dashboard. */
export interface EmailCampaignCapacity {
  provider: string;
  entered: number;
  asOf: string | null;
  renewsOn: string | null;
  sentSince: number;
  queued: number;
  reserve: number;
  available: number;
  ready: boolean;
  problem: string | null;
}

export interface EmailCampaignPlan {
  mode: EmailCampaignRoundMode;
  resendScope: EmailCampaignResendScope | null;
  /** The exact number of people this round would reach. */
  cohort: number;
  counts: EmailCampaignAudienceCounts;
  previouslySent: number;
  contentVersion: number;
  capacity: EmailCampaignCapacity;
  capacityOk: boolean;
  sendingEnabled: boolean;
  testCurrent: boolean;
  senderName: string;
  senderAddress: string;
  replyTo: string;
  /** Up to five masked addresses. */
  sample: string[];
  issues: EmailCampaignIssue[];
  canSend: boolean;
  costStatement: string;
  scheduledAt: string | null;
}

export interface EmailCampaignRoundRequest {
  /** One key per confirmation: a double click, reload or retry returns the same round and never creates a second. */
  requestKey: string;
  mode: EmailCampaignRoundMode;
  size?: number | null;
  all?: boolean | null;
  resendScope?: EmailCampaignResendScope | null;
  resendOfRoundId?: string | null;
  scheduledAt?: string | null;
  expectedCount: number;
  contentVersion: number;
  confirmTestSeen: boolean;
  confirmNoExtraCost: boolean;
  confirmRepeat: boolean;
}

export interface EmailCampaignRecipientRow {
  id: string;
  roundId: string;
  roundNumber: number;
  email: string;
  status: EmailCampaignRecipientStatus;
  errorCode: string | null;
  errorMessage: string | null;
  sentAt: string | null;
  deliveredAt: string | null;
  clickedAt: string | null;
  unsubscribedAt: string | null;
  attempts: number;
}

export interface EmailCampaignRecipientPage {
  total: number;
  page: number;
  pageSize: number;
  items: EmailCampaignRecipientRow[];
}

export interface EmailCampaignCouponOption {
  id: string;
  code: string;
  name: string;
  offer: string;
  effectiveStatus: string;
  applies: string;
  startsAt: string | null;
  endsAt: string | null;
}

export interface EmailCampaignDestinationOption {
  id: string;
  title: string;
  path: string;
  group: string;
}

export interface EmailCampaignDestinations {
  packagesPath: string;
  pages: EmailCampaignDestinationOption[];
}

/** Everything the page needs to know before a campaign is sent: switches, sender identity, allowance and addresses. */
export interface EmailCampaignReadiness {
  sendingEnabled: boolean;
  emailProviderConfigured: boolean;
  publicAddressesConfigured: boolean;
  senderName: string;
  senderAddress: string;
  replyTo: string;
  supportEmail: string;
  brandName: string;
  footerCredit: string | null;
  capacity: EmailCampaignCapacity;
  defaultAudience: EmailCampaignAudienceMode;
  sendsPerMinute: number;
  imageMaxKb: number;
  /** The server returns a placeholder here (`/admin/settings`); the page links to the real tunables route itself. */
  settingsPath: string;
}

export interface EmailCampaignDnsRecord {
  name: string;
  check: string;
  found: boolean;
  value: string | null;
  advice: string | null;
}

export interface EmailCampaignDnsReport {
  domain: string;
  checkedAt: string;
  records: EmailCampaignDnsRecord[];
}

const BASE = '/v1/admin/email-campaigns';

function campaignPath(id: string, suffix = ''): string {
  return `${BASE}/${encodeURIComponent(id)}${suffix}`;
}

function jsonPost<T>(path: string, body: unknown, options?: { maxRetries?: number; timeoutMs?: number }) {
  return apiRequest<T>(path, { method: 'POST', body: JSON.stringify(body ?? {}) }, options);
}

export function listEmailCampaigns(templatesOnly = false) {
  return apiRequest<EmailCampaignListItem[]>(`${BASE}${templatesOnly ? '?templates=true' : ''}`);
}

export function fetchEmailCampaign(id: string) {
  return apiRequest<EmailCampaignDetail>(campaignPath(id));
}

export function createEmailCampaign(input: EmailCampaignInput) {
  return jsonPost<EmailCampaignView>(BASE, input, { maxRetries: 0 });
}

export function updateEmailCampaign(id: string, input: EmailCampaignInput) {
  return apiRequest<EmailCampaignView>(campaignPath(id), { method: 'PUT', body: JSON.stringify(input) });
}

export function deleteEmailCampaign(id: string) {
  return apiRequest<void>(campaignPath(id), { method: 'DELETE' }, { maxRetries: 0 });
}

export function duplicateEmailCampaign(id: string) {
  return jsonPost<EmailCampaignView>(campaignPath(id, '/duplicate'), {}, { maxRetries: 0 });
}

/** Uploads the poster (JPG, PNG or WEBP; the size limit is `readiness.imageMaxKb`). The campaign must already be saved. */
export function uploadEmailCampaignImage(id: string, file: File) {
  const form = new FormData();
  form.append('file', file, file.name);
  // `json: false` is load-bearing: the default Content-Type: application/json would overwrite the multipart boundary.
  return apiRequest<EmailCampaignView>(
    campaignPath(id, '/image'),
    { method: 'POST', body: form },
    { json: false, timeoutMs: 60_000, maxRetries: 0 },
  );
}

export function removeEmailCampaignImage(id: string) {
  return apiRequest<EmailCampaignView>(campaignPath(id, '/image'), { method: 'DELETE' });
}

/**
 * Renders what a recipient would see. Works on unsaved edits: send the current form fields as `input`.
 * With no `campaignId` the preview is of a brand-new campaign.
 */
export function previewEmailCampaign(campaignId: string | null, input: EmailCampaignInput) {
  return jsonPost<EmailCampaignPreview>(`${BASE}/preview`, { campaignId, input }, { maxRetries: 0 });
}

/** Sends the saved campaign to ONE address. A blank `to` sends it to the signed-in admin's own email. */
export function sendEmailCampaignTest(id: string, to: string) {
  return jsonPost<EmailCampaignView>(campaignPath(id, '/test'), { to: to.trim() || null }, { maxRetries: 0, timeoutMs: 60_000 });
}

export function planEmailCampaignRound(id: string, request: EmailCampaignPlanRequest) {
  return jsonPost<EmailCampaignPlan>(campaignPath(id, '/plan'), request, { maxRetries: 0, timeoutMs: 60_000 });
}

/** Approves one send round. Needs the system-admin permission. */
export function createEmailCampaignRound(id: string, request: EmailCampaignRoundRequest) {
  return jsonPost<EmailCampaignRoundView>(campaignPath(id, '/rounds'), request, { maxRetries: 0, timeoutMs: 120_000 });
}

export type EmailCampaignRoundAction = 'pause' | 'resume' | 'cancel';

export function runEmailCampaignRoundAction(id: string, roundId: string, action: EmailCampaignRoundAction) {
  return jsonPost<EmailCampaignRoundView>(campaignPath(id, `/rounds/${encodeURIComponent(roundId)}/${action}`), {}, { maxRetries: 0 });
}

export function fetchEmailCampaignRecipients(
  id: string,
  filter: { roundId?: string; status?: string; page?: number; pageSize?: number },
) {
  const query = new URLSearchParams();
  if (filter.roundId) query.set('roundId', filter.roundId);
  if (filter.status) query.set('status', filter.status);
  query.set('page', String(filter.page ?? 1));
  query.set('pageSize', String(filter.pageSize ?? 50));
  return apiRequest<EmailCampaignRecipientPage>(`${campaignPath(id, '/recipients')}?${query.toString()}`);
}

export function fetchEmailCampaignCoupons() {
  return apiRequest<EmailCampaignCouponOption[]>(`${BASE}/coupons`);
}

export function fetchEmailCampaignDestinations() {
  return apiRequest<EmailCampaignDestinations>(`${BASE}/destinations`);
}

export function fetchEmailCampaignReadiness() {
  return apiRequest<EmailCampaignReadiness>(`${BASE}/readiness`);
}

/** Reads the public SPF / DKIM / DMARC records of the sender's domain. Writes nothing. */
export function runEmailCampaignDnsCheck() {
  return jsonPost<EmailCampaignDnsReport>(`${BASE}/dns-check`, {}, { maxRetries: 0, timeoutMs: 60_000 });
}

/**
 * The poster lives on the API address, which the Web App's content security policy does not allow as an image source, so the
 * preview reads it through the API client and shows it as a data address. The email itself is not affected.
 */
export async function fetchEmailCampaignPosterDataUrl(imageUrl: string): Promise<string> {
  // Read through the Web App's own API path (same origin) rather than the public API address, so no cross-origin permission is needed.
  let path = imageUrl;
  try {
    const url = new URL(imageUrl);
    path = `${url.pathname}${url.search}`;
  } catch {
    // Already a path.
  }

  const blob = await apiBlobRequest(path);
  return new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result ?? ''));
    reader.onerror = () => reject(reader.error ?? new Error('The poster could not be read.'));
    reader.readAsDataURL(blob);
  });
}
