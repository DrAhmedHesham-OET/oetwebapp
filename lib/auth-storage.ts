import type { AuthSession, CurrentUser, PendingDeviceChallenge, PendingMfaChallenge } from './types/auth';
import {
  hydrateWebStorageKeys,
  isNativeMobilePlatform,
  persistWebStorageKey,
  removeWebStorageKey,
} from './mobile/native-storage';
import { clearAuthTokens, getStoredAuthTokens, storeAuthTokens } from './mobile/secure-storage';
import { clearServiceWorkerAuthCache } from './service-worker-cache';
import { sharedWebCookieDomain } from './device-id';

export type AuthPersistence = 'local' | 'session';

const LOCAL_SESSION_KEY = 'oet.auth.session.local';
const SESSION_SESSION_KEY = 'oet.auth.session.session';
const MFA_CHALLENGE_KEY = 'oet.auth.challenge.mfa';
const DEVICE_CHALLENGE_KEY = 'oet.auth.challenge.device';

export const AUTH_INDICATOR_COOKIE = 'oet_auth';

// Presentation-only "signed in" hint for the static marketing site, which lives on a
// different origin and cannot read the host-only oet_auth cookie. Scoped to the shared
// parent domain, constant value 1 (never a token, id or PII). It is NOT an auth signal:
// proxy.ts and every API ignore it, and the website only uses it to swap its header CTA.
export const AUTH_HINT_COOKIE = 'oet_signed_in';

function writeAuthHintCookie(signedIn: boolean): void {
  if (typeof document === 'undefined') return;
  try {
    // Empty off the apex/www/app hosts (localhost, previews, Capacitor shells): a
    // Domain cookie would be dropped there, so skip silently.
    const domain = sharedWebCookieDomain();
    if (!domain) return;
    const secure = typeof location !== 'undefined' && location.protocol === 'https:' ? '; Secure' : '';
    document.cookie = signedIn
      ? `${AUTH_HINT_COOKIE}=1; path=/; max-age=2592000; SameSite=Lax${secure}${domain}`
      : `${AUTH_HINT_COOKIE}=; path=/; max-age=0; SameSite=Lax${secure}${domain}`;
  } catch {
    // Cosmetic hint only; it must never break sign-in or sign-out.
  }
}

function hasAuthHintCookie(): boolean {
  return typeof document !== 'undefined' && new RegExp(`(?:^|;\\s*)${AUTH_HINT_COOKIE}=1(?:;|$)`).test(document.cookie);
}

export function setAuthIndicatorCookie(): void {
  if (typeof document === 'undefined') return;
  const secure = typeof location !== 'undefined' && location.protocol === 'https:' ? '; Secure' : '';
  document.cookie = `${AUTH_INDICATOR_COOKIE}=1; path=/; max-age=2592000; SameSite=Lax${secure}`;
  writeAuthHintCookie(true);
}

export function clearAuthIndicatorCookie(): void {
  if (typeof document === 'undefined') return;
  document.cookie = `${AUTH_INDICATOR_COOKIE}=; path=/; max-age=0; SameSite=Lax`;
  document.cookie = 'oet_rec=; path=/; max-age=0; SameSite=Lax';
  writeAuthHintCookie(false);
}

/**
 * Idempotent: makes the shared-domain hint mirror whether this browser holds a stored
 * session, writing only when it differs. Called from hydrateAuthStorage (the shared
 * start of every session restore) so users who were already signed in get the hint
 * without signing in again, and a stale hint left by a closed 'session' persistence
 * login is dropped. Never alters oet_auth.
 */
export function syncAuthHintCookie(): void {
  const signedIn = loadStoredSessionRecord() !== null;
  if (signedIn !== hasAuthHintCookie()) {
    writeAuthHintCookie(signedIn);
  }
}

interface StoredSessionRecord {
  persistence: AuthPersistence;
  session: AuthSession;
}

type PersistedSessionSnapshot = Omit<AuthSession, 'accessToken' | 'refreshToken'>;

let volatileSessionRecord: StoredSessionRecord | null = null;

function isBrowser() {
  return typeof window !== 'undefined';
}

function parseJson<T>(value: string | null): T | null {
  if (!value) {
    return null;
  }

  try {
    return JSON.parse(value) as T;
  } catch {
    return null;
  }
}

function getStorage(persistence: AuthPersistence): Storage | null {
  if (!isBrowser()) {
    return null;
  }

  return persistence === 'local' ? window.localStorage : window.sessionStorage;
}

const E2E_KEEP_TOKENS_KEY = 'oet.e2e.keep-tokens';

// IAM-05: captured once at module load so the gate is a build-time constant.
// The bundler inlines NODE_ENV, and evaluating it here (not per call) keeps
// unbundled runtimes identical: nothing that mutates process.env after load
// can re-open the E2E token-persistence path in a production module.
const IS_PRODUCTION_BUILD = process.env.NODE_ENV === 'production';

function shouldKeepTokensForE2E(): boolean {
  // IAM-05: this test-only path must be UNAVAILABLE in production builds.
  // NODE_ENV is inlined at build time, so in a production bundle this whole
  // branch folds to `false` and no runtime flag — however it got into
  // localStorage (attacker-seeded via XSS or devtools) — can make the app
  // persist access/refresh tokens to web storage. Only Playwright builds
  // (development/test) honor the seeded flag.
  if (IS_PRODUCTION_BUILD) return false;
  // Only true when the Playwright bootstrap explicitly seeds this flag into
  // localStorage. Production sign-in flows never set this key, so production
  // behavior (XSS hardening: tokens never persisted to web storage) is
  // unchanged. The flag exists so a single shared `storageState` file can
  // serve many test contexts: without it, the first cold load triggers a
  // single-use refresh-token rotation that invalidates every other test that
  // shares the same persisted `oet_rt`.
  if (!isBrowser()) return false;
  try {
    return window.localStorage.getItem(E2E_KEEP_TOKENS_KEY) === '1';
  } catch {
    return false;
  }
}

function toPersistedSnapshot(session: AuthSession): PersistedSessionSnapshot {
  const base: PersistedSessionSnapshot = {
    accessTokenExpiresAt: session.accessTokenExpiresAt,
    refreshTokenExpiresAt: session.refreshTokenExpiresAt,
    currentUser: session.currentUser,
  };
  if (shouldKeepTokensForE2E()) {
    return {
      ...base,
      accessToken: session.accessToken,
      refreshToken: session.refreshToken,
    } as PersistedSessionSnapshot & { accessToken?: string; refreshToken?: string | null };
  }
  return base;
}

function fromPersistedSnapshot(snapshot: PersistedSessionSnapshot): AuthSession {
  // Production paths persist via `toPersistedSnapshot`, which intentionally
  // strips access/refresh tokens (browser-side XSS hardening). Test bootstraps
  // (Playwright storageState) write the full session payload directly into
  // localStorage. When those extra fields are present at runtime we honor
  // them so the auth manager can avoid an immediate /v1/auth/refresh round
  // trip — important because the backend rotates refresh tokens single-use,
  // so a single shared storageState cannot survive multiple test contexts
  // that each refresh on cold load. IAM-05: in production builds the extras
  // are NEVER honored — a hand-seeded payload with tokens is treated as
  // token-less and the normal refresh flow takes over.
  const honorPersistedTokens = !IS_PRODUCTION_BUILD;
  const extras = snapshot as PersistedSessionSnapshot & {
    accessToken?: unknown;
    refreshToken?: unknown;
  };
  const persistedAccessToken = honorPersistedTokens && typeof extras.accessToken === 'string' ? extras.accessToken : '';
  const persistedRefreshToken = honorPersistedTokens && typeof extras.refreshToken === 'string' ? extras.refreshToken : null;

  return {
    accessToken: persistedAccessToken,
    refreshToken: persistedRefreshToken,
    accessTokenExpiresAt: snapshot.accessTokenExpiresAt,
    refreshTokenExpiresAt: snapshot.refreshTokenExpiresAt,
    currentUser: snapshot.currentUser,
  };
}

export function saveStoredSession(session: AuthSession, persistence: AuthPersistence): void {
  const key = persistence === 'local' ? LOCAL_SESSION_KEY : SESSION_SESSION_KEY;
  volatileSessionRecord = { persistence, session };
  persistWebStorageKey(key, JSON.stringify(toPersistedSnapshot(session)), persistence);
  setAuthIndicatorCookie();
  if (isNativeMobilePlatform() && session.accessToken) {
    void storeAuthTokens(session.accessToken, session.refreshToken, session.accessTokenExpiresAt).catch(() => undefined);
  }

  if (persistence === 'local') {
    removeWebStorageKey(SESSION_SESSION_KEY);
  } else {
    removeWebStorageKey(LOCAL_SESSION_KEY);
  }
}

export function loadStoredSessionRecord(): StoredSessionRecord | null {
  if (volatileSessionRecord) {
    return volatileSessionRecord;
  }

  const sessionSession = parseJson<PersistedSessionSnapshot>(getStorage('session')?.getItem(SESSION_SESSION_KEY) ?? null);
  if (sessionSession) {
    return { persistence: 'session', session: fromPersistedSnapshot(sessionSession) };
  }

  const sessionSessionFallback = parseJson<PersistedSessionSnapshot>(getStorage('local')?.getItem(SESSION_SESSION_KEY) ?? null);
  if (sessionSessionFallback) {
    return { persistence: 'session', session: fromPersistedSnapshot(sessionSessionFallback) };
  }

  const localSession = parseJson<PersistedSessionSnapshot>(getStorage('local')?.getItem(LOCAL_SESSION_KEY) ?? null);
  if (localSession) {
    return { persistence: 'local', session: fromPersistedSnapshot(localSession) };
  }

  return null;
}

export function loadStoredSession(): AuthSession | null {
  return loadStoredSessionRecord()?.session ?? null;
}

export function updateStoredUser(currentUser: CurrentUser): AuthSession | null {
  const record = loadStoredSessionRecord();
  if (!record) {
    return null;
  }

  const session = { ...record.session, currentUser };
  saveStoredSession(session, record.persistence);
  return session;
}

export function clearStoredSession(): void {
  volatileSessionRecord = null;
  removeWebStorageKey(LOCAL_SESSION_KEY);
  removeWebStorageKey(SESSION_SESSION_KEY);
  void clearAuthTokens().catch(() => undefined);
  clearAuthIndicatorCookie();
  // The service worker's offline API cache is keyed by URL only; drop it with the session.
  clearServiceWorkerAuthCache();
}

export function savePendingMfaChallenge(challenge: PendingMfaChallenge): void {
  persistWebStorageKey(MFA_CHALLENGE_KEY, JSON.stringify(challenge), 'session');
}

export function loadPendingMfaChallenge(): PendingMfaChallenge | null {
  return parseJson<PendingMfaChallenge>(getStorage('session')?.getItem(MFA_CHALLENGE_KEY) ?? getStorage('local')?.getItem(MFA_CHALLENGE_KEY) ?? null);
}

export function clearPendingMfaChallenge(): void {
  removeWebStorageKey(MFA_CHALLENGE_KEY);
}

export function savePendingDeviceChallenge(challenge: PendingDeviceChallenge): Promise<boolean> {
  return persistWebStorageKey(DEVICE_CHALLENGE_KEY, JSON.stringify(challenge), 'session');
}

export function loadPendingDeviceChallenge(): PendingDeviceChallenge | null {
  return parseJson<PendingDeviceChallenge>(getStorage('session')?.getItem(DEVICE_CHALLENGE_KEY) ?? getStorage('local')?.getItem(DEVICE_CHALLENGE_KEY) ?? null);
}

export function clearPendingDeviceChallenge(): void {
  removeWebStorageKey(DEVICE_CHALLENGE_KEY);
}

export async function hydrateAuthStorage(): Promise<void> {
  // Web storage is already the authoritative browser copy. Avoid four
  // needless async native-storage probes during web startup; they add work
  // before AuthProvider can release the authenticated workspace. Native
  // platforms still hydrate the web mirror from secure Preferences first.
  if (isNativeMobilePlatform()) {
    await hydrateWebStorageKeys([LOCAL_SESSION_KEY, SESSION_SESSION_KEY, MFA_CHALLENGE_KEY, DEVICE_CHALLENGE_KEY]);
  }

  syncAuthHintCookie();

  const record = loadStoredSessionRecord();
  if (!record || !isNativeMobilePlatform()) {
    return;
  }

  const tokens = await getStoredAuthTokens();
  if (!tokens.accessToken) {
    return;
  }

  volatileSessionRecord = {
    persistence: record.persistence,
    session: {
      ...record.session,
      accessToken: tokens.accessToken,
      refreshToken: tokens.refreshToken,
      accessTokenExpiresAt: tokens.expiresAt ?? record.session.accessTokenExpiresAt,
    },
  };
}
