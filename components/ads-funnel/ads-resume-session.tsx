'use client';

import { useEffect, useRef } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { exchangeAdsResumeToken } from '@/lib/api/ads-funnel';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { adoptAdsSession } from '@/lib/ads-funnel/session';

/** Returns the address without its `resume` parameter. */
function withoutResume(path: string): string {
  try {
    const url = new URL(path, 'https://local.invalid');
    url.searchParams.delete('resume');
    return `${url.pathname}${url.search}${url.hash}`;
  } catch {
    return path;
  }
}

/**
 * Secure email links (docs/ADS-FUNNEL-2026-12-01.md section 0, contract 7.10) carry `?resume=<token>` on a web-app
 * address such as /billing/manual-payment. Without a session the server redirect sends the visitor to sign-in with
 * that address inside `next`, so the token is read from the page itself or from its `next`. It is exchanged once for
 * a session (only for an account still finishing setup), removed from the address at once, and the visitor continues
 * to the page the link named. /complete-registration exchanges its own link. Renders nothing; reads `window.location`
 * so the root providers need no Suspense boundary.
 */
export function AdsResumeSession() {
  const pathname = usePathname();
  const router = useRouter();
  const { refreshSession } = useAuth();
  const handledRef = useRef<string | null>(null);

  useEffect(() => {
    if (typeof window === 'undefined' || pathname === '/complete-registration') return;
    const params = new URLSearchParams(window.location.search);
    let token = params.get('resume');
    let destination: string | null = null;

    if (!token) {
      const next = normalizeAuthNextPath(params.get('next'));
      if (!next) return;
      try {
        token = new URL(next, 'https://local.invalid').searchParams.get('resume');
      } catch {
        token = null;
      }
      if (!token) return;
      destination = withoutResume(next);
    }
    if (handledRef.current === token) return;
    handledRef.current = token;

    // Strip the token from this address straight away (history, referrers and analytics never keep it).
    const current = `${window.location.pathname}${window.location.search}`;
    let cleaned = withoutResume(current);
    if (destination) {
      const cleanParams = new URLSearchParams(window.location.search);
      cleanParams.set('next', destination);
      cleaned = `${window.location.pathname}?${cleanParams.toString()}`;
    }
    try {
      window.history.replaceState(window.history.state, '', cleaned);
    } catch {
      // Keep going: the exchange is what matters.
    }

    exchangeAdsResumeToken(token)
      .then(async (result) => {
        if (result.status !== 'signed_in') return;
        adoptAdsSession(result.session);
        await refreshSession().catch(() => null);
        if (destination) router.replace(destination);
      })
      .catch(() => {
        // An expired or already-used link: the normal sign-in on screen still works.
      });
  }, [pathname, refreshSession, router]);

  return null;
}
