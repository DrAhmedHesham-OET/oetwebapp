/**
 * Stores a session issued by the ads funnel (email code or secure resume link) exactly the way a normal
 * sign-in stores one (`signIn` in lib/auth-client.ts): remembered on this device, no pending MFA or device
 * challenge left behind. The caller then runs `useAuth().refreshSession()` so the app picks it up.
 */
import { clearPendingDeviceChallenge, clearPendingMfaChallenge, saveStoredSession } from '@/lib/auth-storage';
import type { AuthSession, CurrentUser } from '@/lib/types/auth';

export function adoptAdsSession(session: AuthSession): void {
  saveStoredSession(session, 'local');
  clearPendingMfaChallenge();
  clearPendingDeviceChallenge();
}

/** The server marks a quiet ads-checkout account until registration is completed. Read defensively: older servers omit it. */
export function isAccountSetupPending(user: CurrentUser | null | undefined): boolean {
  return user?.accountSetupPending === true;
}
