import type { OtpChallenge } from '@/lib/types/auth';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';

const STORAGE_KEY = 'oet_password_reset_otp';

export interface StoredPasswordResetOtp {
  email: string;
  deliveryChannel: string;
  destinationHint: string;
}

export function persistPasswordResetOtp(email: string, challenge: OtpChallenge): void {
  if (typeof window === 'undefined') {
    return;
  }

  const payload: StoredPasswordResetOtp = {
    email,
    deliveryChannel: challenge.deliveryChannel || 'email',
    destinationHint: challenge.destinationHint || email,
  };
  window.sessionStorage.setItem(STORAGE_KEY, JSON.stringify(payload));
}

export function loadPasswordResetOtp(email?: string | null): StoredPasswordResetOtp | null {
  if (typeof window === 'undefined') {
    return null;
  }

  try {
    const raw = window.sessionStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return null;
    }
    const parsed = JSON.parse(raw) as StoredPasswordResetOtp;
    if (email && parsed.email && parsed.email !== email) {
      return null;
    }
    return parsed;
  } catch {
    return null;
  }
}

const RETURN_STORAGE_KEY = 'oet_password_reset_return';

/**
 * Where a learner was heading when they chose "Forgot password". It lives in session storage, never in the
 * /forgot-password address: a `?next=` on that link made one crawlable duplicate of the page per destination
 * (65 of them in the 10 Dec 2026 crawl). The value is validated again on read, so a tampered entry cannot become
 * an open redirect.
 */
export function rememberPasswordResetReturn(nextPath?: string | null): void {
  if (typeof window === 'undefined') {
    return;
  }
  try {
    const safe = normalizeAuthNextPath(nextPath);
    if (safe) {
      window.sessionStorage.setItem(RETURN_STORAGE_KEY, safe);
    } else {
      window.sessionStorage.removeItem(RETURN_STORAGE_KEY);
    }
  } catch {
    // Storage can be unavailable (private mode); the learner then returns to the default page.
  }
}

/** The remembered destination, validated, or null. Read once the new password is saved. */
export function takePasswordResetReturn(): string | null {
  if (typeof window === 'undefined') {
    return null;
  }
  try {
    const stored = window.sessionStorage.getItem(RETURN_STORAGE_KEY);
    window.sessionStorage.removeItem(RETURN_STORAGE_KEY);
    return normalizeAuthNextPath(stored);
  } catch {
    return null;
  }
}
