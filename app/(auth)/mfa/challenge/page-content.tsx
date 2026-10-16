'use client';

import { useEffect } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { MfaChallengeForm } from '@/components/auth/mfa-challenge-form';
import { useAuth } from '@/contexts/auth-context';
import { authNextQuery, normalizeAuthNextPath } from '@/lib/auth/next-path';

export function MfaChallengePageContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { loading, pendingMfaChallenge, isAuthenticated, user } = useAuth();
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

    if (!pendingMfaChallenge) {
      router.replace(`/sign-in${authNextQuery(nextHref)}`);
    }
  }, [isAuthenticated, loading, nextHref, pendingMfaChallenge, router, user]);

  return <MfaChallengeForm nextHref={nextHref} />;
}
