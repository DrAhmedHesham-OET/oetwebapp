/**
 * Order attribution for the landing page checkout (owner brief 9 Dec 2026, "Landing Page Payment & Google Tracking", sections 9 to 13).
 *
 * Two things are kept apart and both are stored on the order BEFORE the visitor reaches a payment gateway, so the gateway can never
 * overwrite what is known and a campaign is never invented:
 *  - the CHECKOUT attribution: the campaign and ad-click identifiers of the session that bought (lib/ads-funnel/state.ts);
 *  - the ORIGINAL acquisition: the visitor's first campaign touch, kept in one first-party cookie shared across the OET sites for 90 days.
 * An order started inside the app (no ads page) carries no campaign of its own, so the visitor's CURRENT touch (a second, 30 day cookie
 * written only when an address carries campaign information) fills it in; a direct visit never invents one.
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
const SESSION_TOUCH_COOKIE = 'oet_session_touch';
const SESSION_TOUCH_DAYS = 30;
const ROOT_DOMAIN = 'oetwithdrhesham.co.uk';
const VALUE_MAX = 120;
/** A cookie over the browser's size limit is refused, so a touch that would not fit is never written. */
const COOKIE_VALUE_MAX = 3500;

const CAMPAIGN_PARAMS = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_id', 'gclid', 'gbraid', 'wbraid', 'fbclid', 'ttclid'] as const;
/** The current touch also keeps the term, the content and the Microsoft click id (all stored on the order, none kept by the first touch). */
const SESSION_PARAMS = [...CAMPAIGN_PARAMS, 'utm_term', 'utm_content', 'msclkid'] as const;

type Touch = Partial<Record<(typeof SESSION_PARAMS)[number], string>> & { landing?: string; referrer?: string; seen?: string };

/** The order stamp: the attribution plus when and how the visitor's consent was recorded (contract K1; an absent key means "never asked"). */
export type OrderAttribution = AdsAttribution & { consent_ts?: string; consent_src?: string };

/** A shortened click id is useless to the ad platform, so it is kept whole (up to the server's 500) or dropped; other values are cut. */
export function cappedParam(key: string, value: string, max: number): string | undefined {
  if (!/(clid|clkid|braid)$/.test(key)) return value.slice(0, max);
  return value.length <= 500 ? value : undefined;
}

function sharedDomainAttribute(): string {
  const host = window.location.hostname;
  return host === ROOT_DOMAIN || host.endsWith(`.${ROOT_DOMAIN}`) ? `; Domain=.${ROOT_DOMAIN}` : '';
}

function readTouch(cookie: string): Touch | null {
  const raw = readCookie(cookie);
  if (!raw) return null;
  try {
    const parsed = JSON.parse(decodeURIComponent(raw)) as Record<string, unknown>;
    const clean: Touch = {};
    for (const key of [...SESSION_PARAMS, 'landing', 'referrer', 'seen'] as const) {
      const value = parsed[key];
      const kept = typeof value === 'string' && value.trim() ? cappedParam(key, value.trim(), VALUE_MAX) : undefined;
      if (kept) clean[key] = kept;
    }
    return Object.keys(clean).length > 0 ? clean : null;
  } catch {
    return null;
  }
}

/** The stored original acquisition, or null when none (or an unreadable one). */
export function readFirstTouch(): Touch | null {
  return readTouch(FIRST_TOUCH_COOKIE);
}

/** The campaign and click identifiers of the address being viewed, where it landed and who referred it; null when the address carries none. */
function touchFromAddress(keys: readonly (typeof SESSION_PARAMS)[number][]): Touch | null {
  const params = new URLSearchParams(window.location.search);
  const touch: Touch = {};
  for (const key of keys) {
    const value = params.get(key)?.trim();
    const kept = value ? cappedParam(key, value, VALUE_MAX) : undefined;
    if (kept) touch[key] = kept;
  }
  if (Object.keys(touch).length === 0) return null;

  touch.landing = window.location.pathname.slice(0, VALUE_MAX);
  try {
    // Only the referring site, never its query (which can carry personal data).
    if (document.referrer) touch.referrer = new URL(document.referrer).origin.slice(0, VALUE_MAX);
  } catch {
    // An unreadable referrer is simply not recorded.
  }
  touch.seen = new Date().toISOString();
  return touch;
}

function writeTouch(cookie: string, touch: Touch, days: number): void {
  try {
    const value = encodeURIComponent(JSON.stringify(touch));
    const secure = window.location.protocol === 'https:' ? '; Secure' : '';
    // A touch too big for a cookie expires the stored one instead of leaving an older campaign standing as the current one.
    const maxAge = value.length > COOKIE_VALUE_MAX ? 0 : days * 86400;
    document.cookie = `${cookie}=${value}; Path=/; Max-Age=${maxAge}; SameSite=Lax${secure}${sharedDomainAttribute()}`;
  } catch {
    // Cookies blocked: the order simply carries no record of this touch.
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

  const touch = touchFromAddress(CAMPAIGN_PARAMS);
  if (touch) writeTouch(FIRST_TOUCH_COOKIE, touch, FIRST_TOUCH_DAYS);
}

/**
 * Remembers the visitor's CURRENT campaign touch for 30 days, in a cookie shared by the OET sites, so an order started inside the app carries the
 * campaign that brought the buyer and not only the first one. A new campaign touch replaces the previous one; an address with no campaign
 * information never does (a direct visit keeps the last touch and invents nothing). Same consent gate as the first touch, and a visitor who
 * has refused both choices has the cookie cleared. Safe to call on every page.
 */
export function rememberSessionTouch(): void {
  if (typeof window === 'undefined') return;
  const consent = readConsent();
  if (!consent?.analytics && !consent?.marketing) {
    // Only a recorded refusal clears it; a visitor who was never asked has nothing of ours to clear.
    if (consent && readCookie(SESSION_TOUCH_COOKIE)) writeTouch(SESSION_TOUCH_COOKIE, {}, 0);
    return;
  }

  const touch = touchFromAddress(SESSION_PARAMS);
  if (touch) writeTouch(SESSION_TOUCH_COOKIE, touch, SESSION_TOUCH_DAYS);
}

/**
 * The checkout attribution plus what the server needs to report the sale: the Google Analytics client and session ids (only while
 * analytics consent is held), the consent flags, and the original acquisition and current campaign touch (only while analytics or marketing
 * consent is held). The consent keys are written only when the visitor has made a choice: with none recorded (never asked, or a runtime with
 * no banner) they stay absent, so "not asked" is never stamped as a refusal or a grant.
 */
export function withOrderAttribution(base: AdsAttribution): OrderAttribution {
  const out: OrderAttribution = { ...base };
  if (typeof window === 'undefined') return out;
  const consent = readConsent();
  if (consent) {
    out.consent_analytics = consent.analytics ? '1' : '0';
    out.consent_marketing = consent.marketing ? '1' : '0';
    // The time the choice was saved in this browser; a stored choice that carries no time is stamped without one, never with a guessed one.
    const decidedAt = consent.ts > 0 ? new Date(consent.ts) : null;
    if (decidedAt && !Number.isNaN(decidedAt.getTime())) out.consent_ts = decidedAt.toISOString();
    out.consent_src = out.consent_ts ? 'banner' : 'stored';
  }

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

    // The CURRENT touch fills the campaign only when the checkout itself carries none (the ads page does), so two campaigns never mix on one order.
    const current = SESSION_PARAMS.some((key) => base[key]) ? null : readTouch(SESSION_TOUCH_COOKIE);
    if (current) {
      for (const key of SESSION_PARAMS) {
        const value = current[key];
        if (value) out[key] = value;
      }
      if (current.landing && !out.landingPath) out.landingPath = current.landing;
      if (current.referrer && !out.referrer) out.referrer = current.referrer;
    }
  }

  return out;
}
