'use client';

import { useEffect, useState, type MouseEvent, type ReactElement } from 'react';
import { buildExternalAuthStartHref } from '@/lib/auth-client';
import {
  NATIVE_AUTH_CANCELLED_EVENT,
  nativeAuthPlatform,
  startNativeSocialSignIn,
} from '@/lib/auth/native-social-auth';
import type { ExternalAuthProvider } from '@/lib/types/auth';
import styles from './auth-screen-shell.module.scss';

function GoogleMark() {
  return (
    <svg width="18" height="18" viewBox="0 0 48 48" aria-hidden="true">
      <path fill="#EA4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z" />
      <path fill="#4285F4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z" />
      <path fill="#FBBC05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z" />
      <path fill="#34A853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z" />
    </svg>
  );
}

function AppleMark() {
  return (
    <svg width="18" height="18" viewBox="0 0 814 1000" aria-hidden="true" fill="currentColor">
      <path d="M788 341c-6 4-108 62-108 190 0 149 131 201 135 203-1 3-21 72-69 142-43 62-88 124-156 124s-86-40-164-40c-76 0-103 41-165 41s-106-57-156-127C47 792 0 663 0 540c0-198 129-303 256-303 67 0 124 44 166 44 40 0 103-47 180-47 29 0 133 3 186 107zM554 158c31-37 53-88 53-139 0-7-1-14-2-19-50 2-110 34-146 76-28 32-55 83-55 135 0 8 1 16 2 18 3 1 8 1 13 1 45 0 102-30 135-72z" />
    </svg>
  );
}

const LABELS: Partial<Record<ExternalAuthProvider, { label: string; mark: () => ReactElement }>> = {
  google: { label: 'Continue with Google', mark: GoogleMark },
  apple: { label: 'Continue with Apple', mark: AppleMark },
};

/**
 * Google and Apple refuse to run inside an embedded browser. OUR apps (Android, iOS, Windows, macOS) therefore open the system browser
 * and come back by deep link (`lib/auth/native-social-auth.ts`), so they get the same buttons as the website. Only a third-party in-app
 * browser (Facebook, Instagram, another app's WebView) cannot do it, and there a note points to the real browser. Decided after mount:
 * the server cannot know the browser.
 */
function isThirdPartyInAppBrowser(): boolean {
  if (typeof window === 'undefined' || nativeAuthPlatform()) return false;
  return /FBAN|FBAV|FB_IAB|Instagram|Line\/|MicroMessenger|; wv\)/i.test(window.navigator.userAgent);
}

type NativeStatus = 'idle' | 'waiting' | 'cancelled' | 'error';

export function SocialSignInButtons({
  providers,
  nextHref,
  dividerLabel,
}: {
  providers: readonly ExternalAuthProvider[];
  nextHref?: string | null;
  dividerLabel: string;
}) {
  const [inAppBrowser, setInAppBrowser] = useState(false);
  const [status, setStatus] = useState<NativeStatus>('idle');
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- only the browser can answer this
    setInAppBrowser(isThirdPartyInAppBrowser());
    const onCancelled = () => setStatus('cancelled');
    window.addEventListener(NATIVE_AUTH_CANCELLED_EVENT, onCancelled);
    return () => window.removeEventListener(NATIVE_AUTH_CANCELLED_EVENT, onCancelled);
  }, []);

  const visible = providers.filter((provider) => LABELS[provider]);
  if (visible.length === 0) return null;

  if (inAppBrowser) {
    return (
      <p className={styles.fieldHint}>
        Google and Apple sign-in do not work inside this in-app browser. Open this page in Safari or Chrome, or continue with your email below.
      </p>
    );
  }

  const handleClick = (event: MouseEvent<HTMLAnchorElement>, provider: ExternalAuthProvider) => {
    // The website follows the link. A native app goes out to the system browser with PKCE instead.
    if (!nativeAuthPlatform()) return;
    event.preventDefault();
    setStatus('waiting');
    startNativeSocialSignIn(provider, nextHref).catch(() => setStatus('error'));
  };

  return (
    <>
      <div className={styles.continueButtons}>
        {visible.map((provider) => {
          const { label, mark: Mark } = LABELS[provider]!;
          return (
            <a
              key={provider}
              className={styles.continueButton}
              href={buildExternalAuthStartHref(provider, nextHref)}
              onClick={(event) => handleClick(event, provider)}
            >
              <Mark />
              <span>{label}</span>
            </a>
          );
        })}
      </div>
      {status === 'waiting' ? (
        <p className={styles.fieldHint} role="status">
          Finish signing in in your browser. You will come back here automatically.
        </p>
      ) : null}
      {status === 'cancelled' ? (
        <p className={styles.fieldHint} role="status">
          Sign-in was cancelled. Choose Google or Apple to try again, or continue with your email below.
        </p>
      ) : null}
      {status === 'error' ? (
        <p className={`${styles.notice} ${styles.noticeDanger}`.trim()} role="alert">
          We could not open Google or Apple sign-in. Please try again, or continue with your email below.
        </p>
      ) : null}
      <div className={styles.divider}>{dividerLabel}</div>
    </>
  );
}
