/**
 * Candidate access confirmation (brief of 20 Oct 2026): the learner's full ownership list and the one-time
 * "Your access is now active" dashboard confirmation. Both are server-authoritative; nothing here infers access on
 * the client, and every route reads only the authenticated learner's own data.
 */
import { apiRequest } from './client';

export type ActiveAccessCategory = 'course' | 'recalls' | 'assessment' | 'book' | 'package';

export interface ActiveAccessItem {
  id: string;
  kind: 'subscription' | 'item';
  name: string;
  category: ActiveAccessCategory;
  categoryLabel: string;
  status: 'active';
  isPrimary: boolean;
  startsAt: string | null;
  expiresAt: string | null;
  actionLabel: string;
  actionPath: string;
  /** Assessment / credits products: the balance itself lives in the existing credits ledger. */
  creditsInLedger: boolean;
}

export interface ActiveAccessResponse {
  count: number;
  items: ActiveAccessItem[];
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
