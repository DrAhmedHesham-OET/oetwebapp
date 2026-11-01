/**
 * Cookie consent shared with the public website (owner brief 2026-11-01).
 *
 * One cookie, `oet_cookie_consent`, holds the visitor's choice for both oetwithdrhesham.co.uk and app.oetwithdrhesham.co.uk. On those hosts it is
 * saved for the whole `.oetwithdrhesham.co.uk` domain, so a choice made on one site is respected on the other. Analytics (Google Analytics) and
 * marketing (Meta Pixel) stay off until the matching choice is true; essential cookies need no choice.
 */
export type ConsentChoice = { analytics: boolean; marketing: boolean };
export type StoredConsent = ConsentChoice & { ts: number };

const COOKIE = 'oet_cookie_consent';
const CHANGE_EVENT = 'oet:consent';
const OPEN_EVENT = 'oet:consent-open';
const ROOT_DOMAIN = 'oetwithdrhesham.co.uk';

function sharedDomain(): string | null {
  const host = window.location.hostname;
  return host === ROOT_DOMAIN || host.endsWith(`.${ROOT_DOMAIN}`) ? `.${ROOT_DOMAIN}` : null;
}

export function readCookie(name: string): string | null {
  if (typeof document === 'undefined') return null;
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const match = document.cookie.match(new RegExp(`(?:^|; )${escaped}=([^;]*)`));
  return match ? match[1] : null;
}

export function readConsent(): StoredConsent | null {
  const raw = readCookie(COOKIE);
  if (!raw) return null;
  try {
    const parsed = JSON.parse(decodeURIComponent(raw)) as Partial<StoredConsent>;
    return { analytics: parsed.analytics === true, marketing: parsed.marketing === true, ts: Number(parsed.ts) || 0 };
  } catch {
    return null;
  }
}

export function writeConsent(choice: ConsentChoice): void {
  const value = encodeURIComponent(JSON.stringify({ analytics: choice.analytics, marketing: choice.marketing, ts: Date.now() }));
  const secure = window.location.protocol === 'https:' ? '; Secure' : '';
  const domain = sharedDomain();
  // The website used to save this cookie for its own host only. Expire that copy so the shared one is the only one read.
  document.cookie = `${COOKIE}=; path=/; max-age=0; SameSite=Lax${secure}`;
  document.cookie = `${COOKIE}=${value}; path=/; max-age=31536000; SameSite=Lax${secure}${domain ? `; domain=${domain}` : ''}`;
  window.dispatchEvent(new CustomEvent(CHANGE_EVENT));
}

export function onConsentChange(listener: () => void): () => void {
  window.addEventListener(CHANGE_EVENT, listener);
  return () => window.removeEventListener(CHANGE_EVENT, listener);
}

/** Opens the cookie choices panel again (a "Cookie settings" link calls this). */
export function openCookieSettings(): void {
  window.dispatchEvent(new CustomEvent(OPEN_EVENT));
}

export function onCookieSettingsOpen(listener: () => void): () => void {
  window.addEventListener(OPEN_EVENT, listener);
  return () => window.removeEventListener(OPEN_EVENT, listener);
}
