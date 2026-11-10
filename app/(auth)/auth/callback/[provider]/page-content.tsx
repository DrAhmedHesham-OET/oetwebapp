'use client';

import { useEffect, useMemo, useState } from 'react';
import { useParams, useRouter, useSearchParams } from 'next/navigation';
import { useAuth } from '@/contexts/auth-context';
import { exchangeExternalAuth } from '@/lib/auth-client';
import { saveExternalRegistration } from '@/lib/auth/external-registration';
import { clearPendingNativeAuth, peekPendingNativeAuthVerifier } from '@/lib/auth/native-social-auth';
import { resolveAuthenticatedDestination } from '@/lib/auth-routes';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { AuthScreenShell } from '@/components/auth/auth-screen-shell';
import styles from '@/components/auth/auth-screen-shell.module.scss';
import type { ExternalAuthProvider } from '@/lib/types/auth';

function readProvider(value: string | string[] | undefined): ExternalAuthProvider | null {
  if (Array.isArray(value)) {
    return readProvider(value[0]);
  }

  if (value === 'google' || value === 'apple' || value === 'facebook' || value === 'linkedin') {
    return value;
  }

  return null;
}

export function ExternalAuthCallbackPageContent() {
  const params = useParams<{ provider: string }>();
  const router = useRouter();
  const searchParams = useSearchParams();
  const { refreshSession } = useAuth();
  const provider = readProvider(params?.provider);
  const [token, setToken] = useState<string | null>(null);
  const [tokenReady, setTokenReady] = useState(false);
  // Flatten + cap: a `next` chain must never grow another level from here.
  const nextHref = normalizeAuthNextPath(searchParams?.get('next'));
  const [error, setError] = useState<string | null>(null);

  // Security (H11): read the exchange token from the URL fragment (#token=...) rather than
  // the query string. Fragments are never sent to servers (no Referer leak, no access-log leak,
  // no server-side proxy leak). Immediately strip the fragment via history.replaceState before
  // any async work so the token disappears from the address bar, browser history entry, and
  // window.location.hash for any downstream listeners. Backward-compatibility: if a token is
  // still present in the query string (stale bookmark, older backend), we accept it and strip
  // it from the URL the same way. This can be removed after one deploy cycle.
  useEffect(() => {
    if (typeof window === 'undefined') {
      // eslint-disable-next-line react-hooks/set-state-in-effect -- SSR guard only; runs once before hydration
      setTokenReady(true);
      return;
    }

    const hash = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : window.location.hash;
    const hashParams = new URLSearchParams(hash);
    const hashToken = hashParams.get('token');

    const queryToken = searchParams?.get('token');

    const resolved = hashToken ?? queryToken ?? null;
    setToken(resolved);

    if (hashToken || queryToken) {
      // Strip both hash and ?token= from the visible URL; preserve ?next= if present.
      const url = new URL(window.location.href);
      url.hash = '';
      if (url.searchParams.has('token')) {
        url.searchParams.delete('token');
      }
      window.history.replaceState(null, '', url.toString());
    }

    setTokenReady(true);
  }, [searchParams]);

  const subtitle = useMemo(() => {
    if (provider) {
      return `Finishing ${provider} sign-in and returning you to the OET auth flow.`;
    }

    return 'Finishing external sign-in and returning you to the OET auth flow.';
  }, [provider]);

  useEffect(() => {
    let cancelled = false;

    // Wait for the fragment-stripping effect to run before deciding whether the token is missing.
    if (!tokenReady) {
      return;
    }

    const completeExchange = async () => {
      if (!provider || !token) {
        setError('The external authentication callback is missing required data.');
        return;
      }

      try {
        // A native app (Android, iOS, Windows, macOS) started this sign-in with PKCE, so the ticket is redeemed only with the
        // verifier that stayed on this device. The website has none.
        const codeVerifier = peekPendingNativeAuthVerifier(provider);
        const result = await exchangeExternalAuth(provider, token, { codeVerifier });
        clearPendingNativeAuth();
        if (cancelled) {
          return;
        }

        if (result.status === 'authenticated' && result.session) {
          // The session is in storage; the provider's state has to learn about it before the guard sees the next page.
          await refreshSession();
          if (cancelled) return;
          router.replace(resolveAuthenticatedDestination(result.session.currentUser, nextHref));
          return;
        }

        if (result.status === 'registration_required' && result.registration) {
          // One Last Step reads these from this tab's storage, so the token and email never sit in a URL.
          saveExternalRegistration({ ...result.registration, provider, nextPath: result.registration.nextPath ?? nextHref });
          router.replace('/register/complete');
          return;
        }

        setError('The external sign-in response was incomplete.');
      } catch (exchangeError) {
        clearPendingNativeAuth();
        if (!cancelled) {
          if (exchangeError && typeof exchangeError === 'object' && 'message' in exchangeError && typeof exchangeError.message === 'string') {
            setError(exchangeError.message);
          } else {
            setError('The external sign-in request could not be completed.');
          }
        }
      }
    };

    void completeExchange();

    return () => {
      cancelled = true;
    };
  }, [nextHref, provider, refreshSession, router, token, tokenReady]);

  return (
    <AuthScreenShell
      brandHref="/sign-in"
      brandLabel="OET"
      eyebrow="Social Sign-In"
      title="Completing Sign-In"
      subtitle={subtitle}
    >
      <div className={styles.passwordFlowForm}>
        {error ? (
          <div className={`${styles.notice} ${styles.noticeDanger}`.trim()}>
            {error}{' '}
            <a className={styles.link} href="/sign-in">
              Back to sign in
            </a>
          </div>
        ) : (
          <div className={`${styles.notice} ${styles.noticeSuccess}`.trim()}>
            Please wait while we complete your external sign-in.
          </div>
        )}
      </div>
    </AuthScreenShell>
  );
}
