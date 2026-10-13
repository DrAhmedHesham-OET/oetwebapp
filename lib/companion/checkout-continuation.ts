/**
 * P08 client wiring — the companion upgrade tool stores a checkout-return
 * continuation server-side and its result carries the opaque ref. The ref is
 * stashed here when it arrives so the payment-return page can resolve it after
 * checkout. Storage, not the URL, carries the ref: a shared machine never leaks
 * one learner's continuation into another's return.
 */
const STORAGE_KEY = 'sami-checkout-continuation';

export interface StashedCheckoutContinuation {
  ref: string;
  threadId: string;
  stashedAt: string;
}

export function stashCheckoutContinuation(ref: string, threadId: string): void {
  if (!ref || typeof window === 'undefined') return;
  try {
    const payload: StashedCheckoutContinuation = {
      ref,
      threadId,
      stashedAt: new Date().toISOString(),
    };
    window.sessionStorage.setItem(STORAGE_KEY, JSON.stringify(payload));
  } catch {
    /* storage unavailable (private mode) — the return page simply finds nothing */
  }
}

export function readStashedCheckoutContinuation(): StashedCheckoutContinuation | null {
  if (typeof window === 'undefined') return null;
  try {
    const raw = window.sessionStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as StashedCheckoutContinuation;
    return parsed?.ref ? parsed : null;
  } catch {
    return null;
  }
}

export function clearStashedCheckoutContinuation(): void {
  if (typeof window === 'undefined') return;
  try {
    window.sessionStorage.removeItem(STORAGE_KEY);
  } catch {
    /* ignore */
  }
}

export interface CheckoutContinuationResolution {
  restored: boolean;
  threadId: string;
  blockedNeed: string;
  pendingApproval: boolean;
  access: {
    canChat: boolean;
    reason: string | null;
    source: string | null;
    planName: string | null;
  };
}

/** Asks the server what the authoritative access decision now is. */
export async function resolveCheckoutContinuation(ref: string): Promise<CheckoutContinuationResolution> {
  const { apiClient } = await import('@/lib/api');
  return apiClient.get<CheckoutContinuationResolution>(
    `/v1/companion/checkout-return/${encodeURIComponent(ref)}`,
  );
}
