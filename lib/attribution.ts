/**
 * UTM and acquisition-source attribution tracking.
 *
 * Captures UTM parameters from the URL on first visit, persists them in
 * sessionStorage, and surfaces them for inclusion in registration and
 * analytics payloads.
 */

const ATTRIBUTION_STORAGE_KEY = 'oet_attribution';

export interface AttributionSnapshot {
  utmSource: string | null;
  utmMedium: string | null;
  utmCampaign: string | null;
  utmTerm: string | null;
  utmContent: string | null;
  referrer: string | null;
  landingPath: string | null;
  capturedAt: string;
}

/**
 * Read UTM parameters from the current URL and persist them in
 * sessionStorage.  Should be called once on app mount (e.g. in the root
 * layout or auth gate).
 */
export function captureAttribution(): AttributionSnapshot {
  if (typeof window === 'undefined') {
    return emptyAttribution();
  }

  const existing = readAttribution();
  if (existing.utmSource || existing.utmMedium || existing.utmCampaign) {
    // Already captured — don't overwrite so the first-touch source wins.
    return existing;
  }

  // The page's own query first. A visitor who landed on a gated page (for example
  // /placement-test?utm_source=...) is redirected to /register?...&next=<that page>,
  // which carries the campaign inside `next` instead: read it from there when the
  // register page itself carries none.
  let params = new URLSearchParams(window.location.search);
  let landingPath = window.location.pathname + window.location.search;
  if (!hasUtmParams(params)) {
    const destination = readNextDestination(params);
    if (destination && (hasUtmParams(destination.params) || destination.params.has('ref'))) {
      if (hasUtmParams(destination.params)) params = destination.params;
      // The landing path then names the page the campaign pointed at, with its
      // query (a `ref` referral code travels there), not the register page.
      landingPath = destination.path;
    }
  }

  const snapshot: AttributionSnapshot = {
    utmSource: params.get('utm_source'),
    utmMedium: params.get('utm_medium'),
    utmCampaign: params.get('utm_campaign'),
    utmTerm: params.get('utm_term'),
    utmContent: params.get('utm_content'),
    referrer: document.referrer || null,
    landingPath,
    capturedAt: new Date().toISOString(),
  };

  try {
    sessionStorage.setItem(ATTRIBUTION_STORAGE_KEY, JSON.stringify(snapshot));
  } catch {
    // Storage may be blocked in private mode — ignore silently.
  }

  return snapshot;
}

const UTM_KEYS = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_term', 'utm_content'] as const;

/** Longest landing path kept; anything longer is cut, never rejected. */
const LANDING_PATH_MAX = 512;

function hasUtmParams(params: URLSearchParams): boolean {
  return UTM_KEYS.some((key) => Boolean(params.get(key)));
}

/**
 * The page the visitor was really headed to, from the `next` parameter of an
 * auth screen. Only a same-origin relative path is accepted (it must start with a
 * single "/", and carry no backslash or control character); anything else,
 * including an absolute or protocol-relative URL, is ignored.
 */
function readNextDestination(params: URLSearchParams): { path: string; params: URLSearchParams } | null {
  const next = params.get('next')?.trim();
  if (!next || !next.startsWith('/') || next.startsWith('//')) return null;
  if (/[\\\u0000-\u001f\u007f]/.test(next)) return null;
  const hashIndex = next.indexOf('#');
  const withoutHash = hashIndex < 0 ? next : next.slice(0, hashIndex);
  const queryIndex = withoutHash.indexOf('?');
  if (queryIndex < 0) return null;
  return {
    path: withoutHash.slice(0, LANDING_PATH_MAX),
    params: new URLSearchParams(withoutHash.slice(queryIndex + 1)),
  };
}

/** Read the currently stored attribution snapshot, if any. */
export function readAttribution(): AttributionSnapshot {
  if (typeof window === 'undefined') {
    return emptyAttribution();
  }

  try {
    const raw = sessionStorage.getItem(ATTRIBUTION_STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as AttributionSnapshot;
      // Defensive: ensure all fields exist even on old serialised data.
      return { ...emptyAttribution(), ...parsed };
    }
  } catch {
    // Malformed storage — ignore.
  }

  return emptyAttribution();
}

/** Clear stored attribution (e.g. after successful registration). */
export function clearAttribution(): void {
  if (typeof window === 'undefined') return;
  try {
    sessionStorage.removeItem(ATTRIBUTION_STORAGE_KEY);
  } catch {
    // ignore
  }
}

function emptyAttribution(): AttributionSnapshot {
  return {
    utmSource: null,
    utmMedium: null,
    utmCampaign: null,
    utmTerm: null,
    utmContent: null,
    referrer: null,
    landingPath: null,
    capturedAt: new Date().toISOString(),
  };
}
