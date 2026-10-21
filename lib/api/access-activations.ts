/**
 * Candidate access confirmation (brief of 20 Oct 2026): the learner's full ownership list and the one-time
 * "Your access is now active" dashboard confirmation. Both are server-authoritative; nothing here infers access on
 * the client, and every route reads only the authenticated learner's own data.
 */
import { apiRequest } from './client';

export type ActiveAccessCategory = 'course' | 'recalls' | 'assessment' | 'book' | 'package';

/** The honest state of a listed product. Only `active` is usable right now; a Primary may be listed in any state. */
export type ActiveAccessStatus = 'active' | 'upcoming' | 'pending' | 'paused' | 'past_due' | 'expired' | 'cancelled';

export interface ActiveAccessItem {
  id: string;
  kind: 'subscription' | 'item';
  name: string;
  category: ActiveAccessCategory;
  categoryLabel: string;
  status: ActiveAccessStatus;
  /** The learner-facing word for `status` ("Active", "Trial", "Paused", "Expired" ...). */
  statusLabel: string;
  isPrimary: boolean;
  startsAt: string | null;
  expiresAt: string | null;
  /** Server-computed whole days of access left (days preserved for a frozen package); null when there is no expiry. */
  remainingDays: number | null;
  actionLabel: string;
  actionPath: string;
  /** Assessment / credits products: the balance itself lives in the existing credits ledger. */
  creditsInLedger: boolean;
  /** The genuine inclusions of THIS package (featured Primary only), one per line. Never a fixed template. */
  features: string[] | null;
  /** True only when this package really includes Sami. */
  includesCompanion: boolean;
}

export interface ActiveAccessResponse {
  /** Products usable right now (the "N active" badge). */
  count: number;
  /** The Admin-designated Primary first, then every other product. */
  items: ActiveAccessItem[];
  primaryId: string | null;
}

export interface AccessConfirmationItem {
  id: string;
  productName: string;
  /** `change` is an admin access update (content or package added/removed, dates changed). */
  category: ActiveAccessCategory | 'change';
  /** `new` is newly activated access; every other value is a modification ("Your Access Has Been Updated"). */
  label: 'new' | 'restored' | 'extended' | 'updated';
  actionLabel: string;
  actionPath: string;
  activatedAt: string;
  /** The individual changes of an admin update, e.g. "Added: Recalls - Listening 2024". */
  changes: string[];
}

export interface AccessConfirmationResponse {
  items: AccessConfirmationItem[];
}

/** One real delivery attempt of the access e-mail (what the policy and the provider actually did), oldest first. */
export interface AccessEmailAttempt {
  status: string;
  attemptedAt: string;
  completedAt: string | null;
  errorCode: string | null;
  error: string | null;
  providerMessageId: string | null;
}

/**
 * Where the access e-mail honestly stands. `accepted` means the provider took the message; `delivered` needs the provider's own
 * delivery event. An e-mail event that was merely created is `queued`, never "sent".
 */
export type AccessEmailStage =
  | 'held'
  | 'queued'
  | 'suppressed'
  | 'failed'
  | 'accepted'
  | 'delivered'
  | 'bounced'
  | 'skipped'
  | 'none';

export interface AccessEmailDelivery {
  stage: AccessEmailStage;
  label: string;
  queuedAt: string | null;
  acceptedAt: string | null;
  deliveredAt: string | null;
  providerMessageId: string | null;
  error: string | null;
  attemptCount: number;
  history: AccessEmailAttempt[];
}

export interface AccessActivationLedgerRow {
  id: string;
  userId: string;
  /** The recipient with the local part masked (a***@domain). */
  recipientMasked: string;
  kind: string;
  item: string;
  category: string;
  label: string;
  trigger: string;
  status: 'pending' | 'processing' | 'delivered' | 'skipped' | string;
  statusReason: string | null;
  attempts: number;
  recordedAt: string;
  effectiveAt: string;
  deliveredAt: string | null;
  acknowledgedAt: string | null;
  emailEventId: string | null;
  /** sent | held_unverified (address not verified yet: sent once it is) | skipped. */
  emailState: string | null;
  emailStatus: string | null;
  emailError: string | null;
  emailAttemptedAt: string | null;
  templateId: string;
  /** The honest e-mail stage with timestamps and every attempt; older servers omit it. */
  emailDelivery?: AccessEmailDelivery | null;
}

export interface AccessActivationLedgerResponse {
  total: number;
  items: AccessActivationLedgerRow[];
}

export async function fetchAdminAccessActivations(params?: {
  status?: string;
  userId?: string;
  take?: number;
}): Promise<AccessActivationLedgerResponse> {
  const query = new URLSearchParams();
  if (params?.status) query.set('status', params.status);
  if (params?.userId) query.set('userId', params.userId);
  if (params?.take) query.set('take', String(params.take));
  const suffix = query.toString();
  return apiRequest<AccessActivationLedgerResponse>(`/v1/admin/access-activations${suffix ? `?${suffix}` : ''}`);
}

export async function resendAdminAccessActivationEmail(activationId: string): Promise<{ sent: boolean }> {
  return apiRequest<{ sent: boolean }>(`/v1/admin/access-activations/${encodeURIComponent(activationId)}/resend-email`, {
    method: 'POST',
  });
}

export async function fetchMyActiveAccess(): Promise<ActiveAccessResponse> {
  return apiRequest<ActiveAccessResponse>('/v1/me/active-access');
}

export async function fetchPendingAccessConfirmations(): Promise<AccessConfirmationResponse> {
  return apiRequest<AccessConfirmationResponse>('/v1/me/access-activations/pending');
}

/** Acknowledges the given confirmations (all of the learner's open ones when no ids are passed). */
export async function acknowledgeAccessConfirmations(ids?: string[]): Promise<{ acknowledged: number }> {
  return apiRequest<{ acknowledged: number }>('/v1/me/access-activations/acknowledge', {
    method: 'POST',
    body: JSON.stringify({ ids: ids ?? null }),
  });
}
