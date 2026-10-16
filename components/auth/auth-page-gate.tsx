'use client';

import { type ReactNode, useEffect } from 'react';
import { useRouter } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { resolveAuthenticatedDestination } from '@/lib/auth-routes';
import { authNextQuery, normalizeAuthNextPath } from '@/lib/auth/next-path';

interface AuthPageGateProps {
  children: ReactNode;
  nextHref?: string | null;
  mfaNextHref?: string | null;
}

export function AuthPageGate({ children, nextHref, mfaNextHref }: AuthPageGateProps) {
  const router = useRouter();
  const { loading, isAuthenticated, user, pendingMfaChallenge, pendingDeviceChallenge } = useAuth();
  // Flatten + cap once: every branch below must never re-encode a nested
  // `next` into another level (the unbounded URL growth fixed in
  // lib/auth/routes.ts).
  const nextValue = normalizeAuthNextPath(mfaNextHref ?? nextHref);

  useEffect(() => {
    if (loading) {
      return;
    }

    if (pendingMfaChallenge) {
      router.replace(`/mfa/challenge${authNextQuery(nextValue)}`);
      return;
    }

    if (pendingDeviceChallenge) {
      router.replace(`/device/verify${authNextQuery(nextValue)}`);
      return;
    }

    if (isAuthenticated && user) {
      router.replace(resolveAuthenticatedDestination(user, nextValue));
    }
  }, [isAuthenticated, loading, nextValue, pendingMfaChallenge, pendingDeviceChallenge, router, user]);

  return <>{children}</>;
}
