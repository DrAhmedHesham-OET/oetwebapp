'use client';

/**
 * Google and Apple sign-in inside the native apps (Android, iOS, Windows, macOS).
 *
 * Google forbids sign-in in an embedded WebView, so the app opens the SYSTEM browser (Chrome Custom Tab / SFSafariViewController
 * on mobile, the default browser on desktop) and the backend returns the user to the app by deep link (`oet-prep://`) with a
 * one-time ticket. The flow is OAuth for native apps (RFC 8252): `state` and `nonce` are issued by the backend, and PKCE (RFC 7636)
 * ties the ticket to this app: the verifier made here never leaves the device, so another app that catches the deep link cannot
 * redeem the ticket. No client secret is ever on the device; the code exchange happens on the backend.
 */

import { Capacitor } from '@capacitor/core';
import { buildNativeExternalAuthStartUrl } from '@/lib/auth-client';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import type { ExternalAuthProvider } from '@/lib/types/auth';

export type NativeAuthPlatform = 'mobile' | 'desktop';

/** Fired when the system browser was closed (or the sign-in expired) without the app being returned to. */
export const NATIVE_AUTH_CANCELLED_EVENT = 'oet:native-auth-cancelled';

const PENDING_KEY = 'oet.native-auth.pending';
const PENDING_TTL_MS = 15 * 60 * 1000;
// Closing the browser and the deep link arrive close together; give the link a moment before calling it a cancel.
const CANCEL_GRACE_MS = 1500;

interface PendingNativeAuth {
  provider: ExternalAuthProvider;
  verifier: string;
  startedAt: number;
  /** The deep link came back; the callback page still needs the verifier to redeem the ticket. */
  returned: boolean;
}

export interface NativeAuthReturn {
  kind: 'callback' | 'sign-in';
  provider: ExternalAuthProvider | null;
  /** In-app route, with the one-time ticket in the fragment (never in the query string). */
  route: string;
}

/** Which native shell this page runs in, or null on the website. */
export function nativeAuthPlatform(): NativeAuthPlatform | null {
  if (typeof window === 'undefined') return null;
  if ((window as unknown as { desktopBridge?: unknown }).desktopBridge) return 'desktop';
  try {
    if (Capacitor.isNativePlatform()) return 'mobile';
  } catch {
    // Not a Capacitor shell.
  }
  return null;
}

function readPending(): PendingNativeAuth | null {
  try {
    const raw = window.localStorage.getItem(PENDING_KEY);
    if (!raw) return null;
    const value = JSON.parse(raw) as PendingNativeAuth;
    if (!value.verifier || Date.now() - value.startedAt > PENDING_TTL_MS) {
      window.localStorage.removeItem(PENDING_KEY);
      return null;
    }
    return value;
  } catch {
    return null;
  }
}

function writePending(value: PendingNativeAuth): void {
  try {
    window.localStorage.setItem(PENDING_KEY, JSON.stringify(value));
  } catch {
    // Storage blocked: the sign-in cannot complete, and the caller reports it.
    throw new Error('Secure storage is unavailable.');
  }
}

export function clearPendingNativeAuth(): void {
  try {
    window.localStorage.removeItem(PENDING_KEY);
  } catch {
    // Nothing to clear.
  }
}

/** The PKCE verifier of the sign-in this app started with `provider`, or null (a web sign-in has none). */
export function peekPendingNativeAuthVerifier(provider: ExternalAuthProvider): string | null {
  const pending = readPending();
  return pending && pending.provider === provider ? pending.verifier : null;
}

function base64Url(bytes: Uint8Array): string {
  let binary = '';
  bytes.forEach((byte) => {
    binary += String.fromCharCode(byte);
  });
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function createPkcePair(): Promise<{ verifier: string; challenge: string }> {
  // 32 random bytes -> a 43-character verifier; its SHA-256 is the 43-character challenge the backend binds the ticket to.
  const verifier = base64Url(crypto.getRandomValues(new Uint8Array(32)));
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
  return { verifier, challenge: base64Url(new Uint8Array(digest)) };
}

async function resolveStartUrl(
  platform: NativeAuthPlatform,
  provider: ExternalAuthProvider,
  nextPath: string | null | undefined,
  challenge: string,
): Promise<string> {
  if (platform === 'mobile') {
    const relative = buildNativeExternalAuthStartUrl(provider, nextPath, platform, challenge);
    return new URL(relative, window.location.origin).toString();
  }

  // Desktop shell: only a URL outside the app's own origin is handed to the system browser, so use the API origin directly.
  const bridge = (window as unknown as {
    desktopBridge?: { runtime?: { info?: () => Promise<{ activeBackendUrl?: string | null }> } };
  }).desktopBridge;
  const info = await bridge?.runtime?.info?.();
  if (!info?.activeBackendUrl) {
    throw new Error('The sign-in service address is unavailable.');
  }
  return buildNativeExternalAuthStartUrl(provider, nextPath, platform, challenge, info.activeBackendUrl);
}

/** Opens Google or Apple in the system browser. Rejects if it could not start; the caller shows a recoverable message. */
export async function startNativeSocialSignIn(
  provider: ExternalAuthProvider,
  nextPath?: string | null,
): Promise<NativeAuthPlatform> {
  const platform = nativeAuthPlatform();
  if (!platform) {
    throw new Error('Not running in a native app.');
  }

  const { verifier, challenge } = await createPkcePair();
  const url = await resolveStartUrl(platform, provider, nextPath, challenge);
  writePending({ provider, verifier, startedAt: Date.now(), returned: false });

  try {
    if (platform === 'mobile') {
      const { Browser } = await import('@capacitor/browser');
      await Browser.removeAllListeners();
      await Browser.addListener('browserFinished', () => {
        window.setTimeout(() => {
          const pending = readPending();
          if (pending && !pending.returned) {
            clearPendingNativeAuth();
            window.dispatchEvent(new CustomEvent(NATIVE_AUTH_CANCELLED_EVENT));
          }
        }, CANCEL_GRACE_MS);
      });
      await Browser.open({ url });
    } else {
      // The shell's navigation guard sends any non-app origin to the default browser and keeps this window where it is.
      window.location.assign(url);
    }
  } catch (error) {
    clearPendingNativeAuth();
    throw error;
  }

  return platform;
}

/**
 * Reads `oet-prep://open/...` deep links the backend returns to the Android/iOS app. Only the two sign-in routes are accepted and only
 * the known query/fragment keys are carried over, so a crafted link cannot steer the app anywhere else.
 */
export function parseNativeAuthReturn(rawUrl: string): NativeAuthReturn | null {
  let parsed: URL;
  try {
    parsed = new URL(rawUrl);
  } catch {
    return null;
  }
  if (parsed.protocol !== 'oet-prep:') return null;

  const callback = /^\/auth\/callback\/(google|apple)$/.exec(parsed.pathname);
  if (!callback && parsed.pathname !== '/sign-in') return null;

  const query = new URLSearchParams();
  const next = normalizeAuthNextPath(parsed.searchParams.get('next'));
  if (next) query.set('next', next);
  const externalError = parsed.searchParams.get('externalError');
  if (externalError) query.set('externalError', externalError.slice(0, 64));

  const fragmentIn = new URLSearchParams(parsed.hash.replace(/^#/, ''));
  const fragment = new URLSearchParams();
  for (const key of ['token', 'link']) {
    const value = fragmentIn.get(key);
    if (value) fragment.set(key, value);
  }

  const search = query.toString();
  const hash = fragment.toString();
  return {
    kind: callback ? 'callback' : 'sign-in',
    provider: callback ? (callback[1] as ExternalAuthProvider) : null,
    route: `${parsed.pathname}${search ? `?${search}` : ''}${hash ? `#${hash}` : ''}`,
  };
}

/**
 * The deep link came back: close the system browser and continue inside the app. A return is honoured only for a sign-in this app
 * started a moment ago, so a stray or stale link does nothing.
 */
export async function completeNativeAuthReturn(authReturn: NativeAuthReturn): Promise<void> {
  const pending = readPending();
  if (!pending || pending.returned) return;
  if (authReturn.kind === 'callback' && authReturn.provider !== pending.provider) return;

  if (authReturn.kind === 'callback') {
    // The callback page still needs the verifier to redeem the ticket and clears it afterwards.
    writePending({ ...pending, returned: true });
  } else {
    // A cancel, a provider error or "this email already has an account": nothing to redeem.
    clearPendingNativeAuth();
  }

  try {
    const { Browser } = await import('@capacitor/browser');
    await Browser.close();
  } catch {
    // Android cannot close a Custom Tab from the app; it falls behind the app on its own.
  }

  window.location.assign(authReturn.route);
}
