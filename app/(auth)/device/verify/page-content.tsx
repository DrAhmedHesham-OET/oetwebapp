'use client';

import { useEffect } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { DeviceChallengeForm } from '@/components/auth/device-challenge-form';
import { useAuth } from '@/contexts/auth-context';
import { authNextQuery, normalizeAuthNextPath } from '@/lib/auth/next-path';

export function DeviceVerifyPageContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { loading, pendingDeviceChallenge, isAuthenticated, user } = useAuth();
  // Flatten + cap: a `next` chain must never grow another level on this hop.
  const nextHref = normalizeAuthNextPath(searchParams?.get('next'));

  useEffect(() => {
    if (loading) {
      return;
    }

    if (isAuthenticated && user) {
      router.replace(nextHref ?? '/');
      return;
    }

    if (!pendingDeviceChallenge) {
      router.replace(`/sign-in${authNextQuery(nextHref)}`);
    }
  }, [isAuthenticated, loading, nextHref, pendingDeviceChallenge, router, user]);

  return <DeviceChallengeForm nextHref={nextHref} />;
}
