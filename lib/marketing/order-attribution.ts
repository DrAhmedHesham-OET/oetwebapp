/**
 * Order attribution for the landing page checkout (owner brief 9 Dec 2026, "Landing Page Payment & Google Tracking", sections 9 to 13).
 *
 * Two things are kept apart and both are stored on the order BEFORE the visitor reaches a payment gateway, so the gateway can never
 * overwrite what is known and a campaign is never invented:
 *  - the CHECKOUT attribution: the campaign and ad-click identifiers of the session that bought (lib/ads-funnel/state.ts);
 *  - the ORIGINAL acquisition: the visitor's first campaign touch, kept in one first-party cookie shared across the OET sites for 90 days.
 *
 * Also stamped on the order: the Google Analytics client and session ids and the consent held at checkout, so the server can send the
 * verified purchase to Google Analytics for a customer who never became a signed-in learner (without them the sale would be dropped).
 * Everything here is consent-gated: with no analytics or marketing consent nothing is read from a Google cookie and no first-touch cookie is
 * written. Never a name, e-mail address, phone number or any learning content.
 */
import type { AdsAttribution } from '@/lib/api/ads-funnel';
import { readConsent, readCookie } from '@/lib/consent';
import { gaClientId, gaSessionId } from '@/lib/marketing/tags';

const FIRST_TOUCH_COOKIE = 'oet_first_touch';
const FIRST_TOUCH_DAYS = 90;
const ROOT_DOMAIN = 'oetwithdrhesham.co.uk';
const VALUE_MAX = 120;

const CAMPAIGN_PARAMS = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_id', 'gclid', 'gbraid', 'wbraid', 'fbclid', 'ttclid'] as const;
type CampaignParam = (typeof CAMPAIGN_PARAMS)[number];

type FirstTouch = Partial<Record<CampaignParam, string>> & { landing?: string; referrer?: string; seen?: string };

/** A shortened click id is useless to the ad platform, so it is kept whole (up to the server's 500) or dropped; other values are cut. */
export function cappedParam(key: string, value: string, max: number): string | undefined {
  if (!/(clid|clkid|braid)$/.test(key)) return value.slice(0, max);
  return value.length <= 500 ? value : undefined;
}

function sharedDomainAttribute(): string {
  const host = window.location.hostname;
  return host === ROOT_DOMAIN || host.endsWith(`.${ROOT_DOMAIN}`) ? `; Domain=.${ROOT_DOMAIN}` : '';
}

/** The stored original acquisition, or null when none (or an unreadable one). */
export function readFirstTouch(): FirstTouch | null {
  const raw = readCookie(FIRST_TOUCH_COOKIE);
  if (!raw) return null;
  try {
    const parsed = JSON.parse(decodeURIComponent(raw)) as Record<string, unknown>;
    const clean: FirstTouch = {};
    for (const key of [...CAMPAIGN_PARAMS, 'landing', 'referrer', 'seen'] as const) {
      const value = parsed[key];
      const kept = typeof value === 'string' && value.trim() ? cappedParam(key, value.trim(), VALUE_MAX) : undefined;
      if (kept) clean[key] = kept;
    }
    return Object.keys(clean).length > 0 ? clean : null;
  } catch {
    return null;
  }
}

/**
 * Remembers the visitor's FIRST campaign touch (the landing address's campaign and ad-click identifiers), once, for 90 days, in a cookie
 * shared by the OET sites. It never overwrites an earlier touch, and does nothing without analytics or marketing consent or when the
 * address carries no campaign information. Safe to call on every page.
 */
export function rememberFirstTouch(): void {
  if (typeof window === 'undefined') return;
  const consent = readConsent();
  if (!consent?.analytics && !consent?.marketing) return;
  if (readFirstTouch()) return;

  const params = new URLSearchParams(window.location.search);
  const touch: FirstTouch = {};
  for (const key of CAMPAIGN_PARAMS) {
    const value = params.get(key)?.trim();
    const kept = value ? cappedParam(key, value, VALUE_MAX) : undefined;
    if (kept) touch[key] = kept;
  }
  if (Object.keys(touch).length === 0) return;

  touch.landing = window.location.pathname.slice(0, VALUE_MAX);
  try {
    // Only the referring site, never its query (which can carry personal data).
    if (document.referrer) touch.referrer = new URL(document.referrer).origin.slice(0, VALUE_MAX);
  } catch {
    // An unreadable referrer is simply not recorded.
  }
  touch.seen = new Date().toISOString();

  try {
    const secure = window.location.protocol === 'https:' ? '; Secure' : '';
    document.cookie = `${FIRST_TOUCH_COOKIE}=${encodeURIComponent(JSON.stringify(touch))}; Path=/; Max-Age=${FIRST_TOUCH_DAYS * 86400}; SameSite=Lax${secure}${sharedDomainAttribute()}`;
  } catch {
    // Cookies blocked: the order simply carries no original-acquisition record.
  }
}

/**
 * The checkout attribution plus what the server needs to report the sale: the Google Analytics client and session ids (only while
 * analytics consent is held), the consent flags, and the original acquisition (only while analytics or marketing consent is held).
 */
export function withOrderAttribution(base: AdsAttribution): AdsAttribution {
  if (typeof window === 'undefined') return base;
  const consent = readConsent();
  const out: AdsAttribution = { ...base };
  out.consent_analytics = consent?.analytics ? '1' : '0';
  out.consent_marketing = consent?.marketing ? '1' : '0';

  if (consent?.analytics) {
    const clientId = gaClientId();
    const sessionId = gaSessionId();
    if (clientId) out.ga_client_id = clientId;
    if (sessionId) out.ga_session_id = sessionId;
  }

  if (consent?.marketing) {
    // Meta and TikTok browser ids, only with marketing consent, so the server can match the purchase to the ad click.
    const fbp = readCookie('_fbp');
    const fbc = readCookie('_fbc');
    const ttp = readCookie('_ttp');
    if (fbp) out.fbp = fbp.slice(0, 200);
    if (fbc) out.fbc = fbc.slice(0, 200);
    if (ttp) out.ttp = ttp.slice(0, 200);
  }

  if (consent?.analytics || consent?.marketing) {
    const first = readFirstTouch();
    if (first) {
      if (first.utm_source) out.first_utm_source = first.utm_source;
      if (first.utm_medium) out.first_utm_medium = first.utm_medium;
      if (first.utm_campaign) out.first_utm_campaign = first.utm_campaign;
      if (first.utm_id) out.first_utm_id = first.utm_id;
      if (first.gclid) out.first_gclid = first.gclid;
      if (first.gbraid) out.first_gbraid = first.gbraid;
      if (first.wbraid) out.first_wbraid = first.wbraid;
      if (first.fbclid) out.first_fbclid = first.fbclid;
      if (first.ttclid) out.first_ttclid = first.ttclid;
      if (first.landing) out.first_landing = first.landing;
      if (first.referrer) out.first_referrer = first.referrer;
      if (first.seen) out.first_seen = first.seen;
    }
  }

  return out;
}
