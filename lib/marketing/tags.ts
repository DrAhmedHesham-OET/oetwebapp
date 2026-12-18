/**
 * Consent-gated Google Analytics (GA4) and Meta Pixel for the Web App (owner brief 2026-11-01).
 *
 * Event contract (the same names the website uses):
 *   page_view       GA4 page_view            Meta PageView            once per route, sent by <MarketingTags>
 *   view_item       GA4 view_item            Meta ViewContent         a course or package shown
 *   sign_up         GA4 sign_up              Meta CompleteRegistration a NEW account was created (never a login)
 *   login           GA4 login                (none)                    an existing account signed in
 *   begin_checkout  GA4 begin_checkout       Meta InitiateCheckout    a payment session was really started
 *   purchase        (none from the browser)  Meta Purchase            only after the server confirms the payment, with the server's event id
 * The browser never sends the Google purchase: the server sends it from the paid-order ledger, so it cannot be counted twice.
 * Nothing loads or sends until the matching consent is true, and no personal data (name, email, phone, learning content) is ever a parameter.
 */
// The light request core, not the '@/lib/api' barrel: this module sits in the root layout graph and must not pull the whole API layer into every route.
import { apiRequest } from '@/lib/api/client';
import { readConsent, readCookie } from '@/lib/consent';

export const marketingApi = {
  get: <T>(path: string) => apiRequest<T>(path, { method: 'GET' }),
  post: (path: string, body: unknown) => apiRequest(path, { method: 'POST', body: JSON.stringify(body) }, { json: true }),
};

type Gtag = (...args: unknown[]) => void;

declare global {
  interface Window {
    dataLayer?: unknown[];
    gtag?: Gtag;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    fbq?: any;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    _fbq?: any;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    ttq?: any;
    TiktokAnalyticsObject?: string;
  }
}

export type MarketingEventName = 'page_view' | 'view_item' | 'sign_up' | 'login' | 'begin_checkout' | 'purchase';

export type TrackParams = {
  itemId?: string;
  itemName?: string;
  value?: number;
  currency?: string;
  method?: string;
  orderId?: string;
};

const META_EVENT: Partial<Record<MarketingEventName, string>> = {
  page_view: 'PageView',
  view_item: 'ViewContent',
  sign_up: 'CompleteRegistration',
  begin_checkout: 'InitiateCheckout',
  purchase: 'Purchase',
};

const state = { ga4Id: '', adsId: '', pixelId: '', tiktokId: '', ga4Loaded: false, pixelLoaded: false, tiktokLoaded: false };

/**
 * `tiktokPixelId` is optional: the TikTok pixel stays off until an admin sets it (ads funnel, docs/ADS-FUNNEL-2026-12-01.md section 5).
 * `googleAdsId` (AW-...) is optional too: set by an admin (marketing.google_ads_id), it configures the Google Ads tag next to Google Analytics.
 */
export function configureTags(config: { ga4MeasurementId?: string; metaPixelId?: string; tiktokPixelId?: string | null; googleAdsId?: string | null }): void {
  state.ga4Id = (config.ga4MeasurementId ?? '').trim();
  state.pixelId = (config.metaPixelId ?? '').trim();
  state.tiktokId = typeof config.tiktokPixelId === 'string' ? config.tiktokPixelId.trim() : '';
  const adsId = typeof config.googleAdsId === 'string' ? config.googleAdsId.trim() : '';
  state.adsId = /^AW-\d{6,}$/.test(adsId) ? adsId : '';
}

export const tagsLoaded = () => ({ ga4: state.ga4Loaded, pixel: state.pixelLoaded, tiktok: state.tiktokLoaded });

function addScript(src: string): void {
  const script = document.createElement('script');
  script.async = true;
  script.src = src;
  document.head.appendChild(script);
}

export function loadGa4(): void {
  if (typeof window === 'undefined' || state.ga4Loaded || !state.ga4Id) return;
  state.ga4Loaded = true;
  window.dataLayer = window.dataLayer || [];
  // gtag.js reads `arguments` objects from the data layer, so this must be a plain function and not an arrow with rest args.
  const gtag: Gtag = function gtagStub() {
    // eslint-disable-next-line prefer-rest-params
    window.dataLayer!.push(arguments);
  };
  window.gtag = gtag;
  gtag('consent', 'default', { analytics_storage: 'denied', ad_storage: 'denied', ad_user_data: 'denied', ad_personalization: 'denied' });
  gtag('consent', 'update', { analytics_storage: 'granted' });
  gtag('js', new Date());
  gtag('config', state.ga4Id, { send_page_view: false });
  // The Google Ads tag shares this loader and Google Consent Mode, so it recognises ad clicks and runs remarketing only after marketing
  // consent. It sends no conversion of its own: the one sale conversion is the Google Analytics purchase imported into Google Ads.
  if (state.adsId) gtag('config', state.adsId);
  addScript(`https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(state.ga4Id)}`);
}

/**
 * Google Consent Mode for advertising: granted only while the visitor has agreed to marketing cookies (the same choice that controls the Meta
 * Pixel), denied otherwise. Analytics storage is handled separately. Idempotent and safe to call on every page.
 */
export function syncGoogleAdsConsent(marketingGranted: boolean): void {
  if (typeof window === 'undefined' || !state.ga4Loaded) return;
  const value = marketingGranted ? 'granted' : 'denied';
  window.gtag?.('consent', 'update', { ad_storage: value, ad_user_data: value, ad_personalization: value });
}

export function loadPixel(): void {
  if (typeof window === 'undefined' || state.pixelLoaded || !state.pixelId) return;
  state.pixelLoaded = true;
  if (!window.fbq) {
    // The standard Meta loader: calls queue until fbevents.js has loaded.
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    const fbq: any = function fbqStub() {
      // eslint-disable-next-line prefer-rest-params
      if (fbq.callMethod) fbq.callMethod.apply(fbq, arguments);
      // eslint-disable-next-line prefer-rest-params
      else fbq.queue.push(arguments);
    };
    window.fbq = fbq;
    if (!window._fbq) window._fbq = fbq;
    fbq.push = fbq;
    fbq.loaded = true;
    fbq.version = '2.0';
    fbq.queue = [];
    addScript('https://connect.facebook.net/en_US/fbevents.js');
  }
  // No automatic button, form or page-metadata collection: only the events listed above are ever sent.
  window.fbq('set', 'autoConfig', false, state.pixelId);
  window.fbq('init', state.pixelId);
}

/** The TikTok pixel (marketing consent only). The standard loader, typed: calls queue until events.js has loaded. */
export function loadTikTok(): void {
  if (typeof window === 'undefined' || state.tiktokLoaded || !state.tiktokId || !/^[A-Z0-9]{6,40}$/i.test(state.tiktokId)) return;
  state.tiktokLoaded = true;
  const name = 'ttq';
  window.TiktokAnalyticsObject = name;
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const ttq: any = window.ttq || [];
  window.ttq = ttq;
  ttq.methods = ['page', 'track', 'identify', 'instances', 'debug', 'on', 'off', 'once', 'ready', 'alias', 'group', 'enableCookie', 'disableCookie', 'holdConsent', 'revokeConsent', 'grantConsent'];
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  ttq.setAndDefer = (target: any, method: string) => {
    target[method] = (...args: unknown[]) => {
      target.push([method, ...args]);
    };
  };
  for (const method of ttq.methods as string[]) ttq.setAndDefer(ttq, method);
  ttq.instance = (id: string) => {
    const instance = ttq._i[id] || [];
    for (const method of ttq.methods as string[]) ttq.setAndDefer(instance, method);
    return instance;
  };
  ttq.load = (id: string, options?: Record<string, unknown>) => {
    const src = 'https://analytics.tiktok.com/i18n/pixel/events.js';
    ttq._i = ttq._i || {};
    ttq._i[id] = [];
    ttq._i[id]._u = src;
    ttq._t = ttq._t || {};
    ttq._t[id] = Date.now();
    ttq._o = ttq._o || {};
    ttq._o[id] = options || {};
    addScript(`${src}?sdkid=${encodeURIComponent(id)}&lib=${name}`);
  };
  ttq.load(state.tiktokId);
}

/**
 * The campaign parameters of the address that Google needs to credit a session to its campaign and ad click. Only this allow-list is ever kept;
 * every other query value (a token, e-mail, name, selection) is dropped.
 */
const GOOGLE_CAMPAIGN_PARAMS = ['utm_source', 'utm_medium', 'utm_campaign', 'utm_id', 'utm_term', 'utm_content', 'gclid', 'gbraid', 'wbraid'] as const;

/**
 * The address for Google, without its query string except the campaign allow-list above. Before 9 Dec 2026 the whole query was stripped, so a
 * visit that began on the landing page or the app (the ad's destination) reached Google Analytics with no campaign and was filed as direct
 * traffic. A token, email or name in the URL still never reaches Google.
 */
export function cleanLocation(): { location: string; path: string } {
  const kept = new URLSearchParams();
  const current = new URLSearchParams(window.location.search);
  for (const key of GOOGLE_CAMPAIGN_PARAMS) {
    const value = current.get(key)?.trim();
    if (value) kept.set(key, value.slice(0, 200));
  }
  const query = kept.toString();
  return { location: `${window.location.origin}${window.location.pathname}${query ? `?${query}` : ''}`, path: window.location.pathname };
}

function ga4Params(name: MarketingEventName, p: TrackParams): Record<string, unknown> {
  const { location, path } = cleanLocation();
  const base: Record<string, unknown> = { page_location: location, page_path: path };
  if (name === 'page_view') return { ...base, page_title: document.title };
  if (name === 'sign_up' || name === 'login') return { ...base, method: p.method ?? 'email' };
  return {
    ...base,
    currency: p.currency,
    value: p.value,
    items: p.itemId ? [{ item_id: p.itemId, item_name: p.itemName ?? p.itemId, price: p.value, quantity: 1 }] : undefined,
  };
}

function metaParams(name: MarketingEventName, p: TrackParams): Record<string, unknown> | undefined {
  if (name === 'page_view' || name === 'sign_up') return undefined;
  return {
    content_ids: p.itemId ? [p.itemId] : undefined,
    content_name: p.itemName,
    content_type: 'product',
    currency: p.currency,
    value: p.value,
    order_id: p.orderId,
  };
}

/** Purchase uses the same identifier as the server's confirmed payment. */
const TIKTOK_EVENT: Partial<Record<MarketingEventName, string>> = {
  purchase: 'Purchase',
  view_item: 'ViewContent',
  sign_up: 'CompleteRegistration',
  begin_checkout: 'InitiateCheckout',
};

function tiktokParams(p: TrackParams): Record<string, unknown> {
  return {
    contents: p.itemId ? [{ content_id: p.itemId, content_name: p.itemName, content_type: 'product' }] : undefined,
    value: p.value,
    currency: p.currency,
  };
}

/** Sends one event to the destinations the visitor has agreed to. Safe to call anywhere: with no consent it does nothing. */
export function trackMarketing(name: MarketingEventName, params: TrackParams = {}, eventId?: string): void {
  if (typeof window === 'undefined') return;
  const consent = readConsent();
  try {
    // GA4 never gets the browser purchase: the server sends it, once, from the ledger.
    if (consent?.analytics && state.ga4Loaded && name !== 'purchase') window.gtag?.('event', name, ga4Params(name, params));
    const metaName = META_EVENT[name];
    if (consent?.marketing && state.pixelLoaded && metaName && window.fbq) {
      window.fbq('track', metaName, metaParams(name, params), eventId ? { eventID: eventId } : undefined);
    }
    const tiktokName = TIKTOK_EVENT[name];
    if (consent?.marketing && state.tiktokLoaded && tiktokName && window.ttq && (name !== 'purchase' || eventId)) {
      // The same event id the server sends to TikTok, so the browser and server Purchase are counted once.
      window.ttq.track(tiktokName, tiktokParams(params), eventId ? { event_id: eventId } : undefined);
    }
  } catch {
    // A tag must never break the page or a payment.
  }
}

/**
 * An iOS download button was clicked (owner brief 3 Nov 2026). Google Analytics only, consent-gated, no personal data.
 * A click is intent, never a confirmed install, and is never sent to Meta.
 */
export function trackIosDownloadClick(placement: string, destination: 'app-store'): void {
  if (typeof window === 'undefined') return;
  try {
    if (readConsent()?.analytics && state.ga4Loaded) {
      window.gtag?.('event', 'ios_download_click', { placement, destination, page_path: cleanLocation().path });
    }
  } catch {
    // A tag must never break the page.
  }
}

/** Google Analytics client id from the `_ga` cookie ("GA1.2.123456789.1700000000" -> "123456789.1700000000"). */
export function gaClientId(): string | null {
  const parts = (readCookie('_ga') ?? '').split('.');
  return parts.length >= 4 ? parts.slice(-2).join('.') : null;
}

/** Google Analytics session id from the stream cookie (`_ga_XXXX`, "GS2.1.s1700000000$o1..."). */
export function gaSessionId(): string | null {
  const stream = state.ga4Id.replace(/^G-/, '');
  const named = stream ? (readCookie(`_ga_${stream}`) ?? '').match(/\.s(\d+)/) : null;
  if (named) return named[1];
  // The tag may not have been configured yet on a freshly loaded page (the id is then unknown): any GA4 stream cookie holds the session.
  if (typeof document === 'undefined') return null;
  const anyStream = document.cookie.match(/(?:^|;\s*)_ga_[A-Za-z0-9]+=[^;]*?\.s(\d+)/);
  return anyStream ? anyStream[1] : null;
}

export function setGaUserId(userId: string | null): void {
  if (state.ga4Loaded) window.gtag?.('set', { user_id: userId });
}

type QuoteLike = { planCode?: string | null; totalAmount?: number; currency?: string; items?: { code?: string; name?: string }[] };

function fromQuote(quote?: QuoteLike | null): TrackParams {
  const first = quote?.items?.[0];
  return { itemId: quote?.planCode ?? first?.code, itemName: first?.name, value: quote?.totalAmount, currency: quote?.currency };
}

const reported = { view: new Set<string>(), start: new Set<string>(), purchase: new Set<string>() };

/** A course or package is on screen (checkout review). Once per plan per page session, never per price refresh. */
export function trackViewItemOnce(key: string, quote?: QuoteLike | null): void {
  if (reported.view.has(key)) return;
  reported.view.add(key);
  trackMarketing('view_item', fromQuote(quote));
}

/** A payment session was really started for this order. Once per order, so repeated clicks are not summed. */
export function trackCheckoutStart(orderKey: string, quote?: QuoteLike | null): void {
  if (reported.start.has(orderKey)) return;
  reported.start.add(orderKey);
  trackMarketing('begin_checkout', fromQuote(quote));
}

/**
 * The server confirmed this order is paid. Asks the server for the verified amount and the ONE event id it also sends to Meta, so Meta counts
 * the browser and server copies once. Does nothing for internal test accounts or sandbox payments, and nothing without marketing consent.
 */
export async function reportVerifiedPurchase(quoteId: string): Promise<void> {
  if (!quoteId || reported.purchase.has(quoteId)) return;
  const key = `oet_purchase_reported_${quoteId}`;
  try {
    if (sessionStorage.getItem(key)) return;
  } catch {
    // Storage blocked: the in-memory guard above still holds for this page.
  }
  reported.purchase.add(quoteId);
  try {
    const event = await marketingApi.get<{ eligible: boolean; eventId: string; orderKey: string; value: number; currency: string; itemId: string }>(
      `/v1/marketing/purchase-event?quoteId=${encodeURIComponent(quoteId)}`,
    );
    if (!event.eligible) return;
    trackMarketing('purchase', { itemId: event.itemId, value: event.value, currency: event.currency, orderId: event.orderKey }, event.eventId);
    try {
      sessionStorage.setItem(key, '1');
    } catch {
      // Ignore: at worst the next confirmation shows the same event id, which Meta de-duplicates.
    }
  } catch {
    // Not paid yet or offline: the next confirmation tries again. The server still sends its own copy.
    reported.purchase.delete(quoteId);
  }
}

// Ads funnel events (owner spec v1.2 page 15; docs/ADS-FUNNEL-2026-12-01.md section 5)

/**
 * The ads funnel's data-layer events, GA4 names as the spec gives them. Never a browser Purchase: the only purchase
 * event stays the server-backed `reportVerifiedPurchase`, and `receipt_uploaded` is evidence submitted, not a sale.
 */
export type AdsFunnelEventName =
  | 'landing_page_view'
  | 'profession_selected'
  | 'exam_format_selected'
  | 'view_item'
  | 'select_item'
  | 'begin_checkout'
  | 'email_verified'
  | 'add_payment_info'
  | 'payment_initiated'
  | 'receipt_uploaded'
  | 'registration_completed'
  | 'access_activated';

/** Only a product code, category, value, currency and order id: never a name, email, code, phone or receipt. */
export type AdsTrackParams = {
  itemId?: string | null;
  /** A list or selection category ("courses/full", a profession id, an exam format), never personal data. */
  itemCategory?: string | null;
  value?: number | null;
  currency?: string | null;
  orderId?: string | null;
};

/**
 * Google Analytics names of the funnel events (brief of 9 Dec 2026): a receipt upload is `receipt_submitted` (evidence, never a purchase),
 * the end of registration is `sign_up` and activated access is `course_activated`. Meta and TikTok keep their own mapping below.
 */
const ADS_GA4_NAME: Partial<Record<AdsFunnelEventName, string>> = {
  receipt_uploaded: 'receipt_submitted',
  registration_completed: 'sign_up',
  access_activated: 'course_activated',
};

const ADS_META_STANDARD: Partial<Record<AdsFunnelEventName, string>> = {
  view_item: 'ViewContent',
  begin_checkout: 'InitiateCheckout',
  add_payment_info: 'AddPaymentInfo',
  registration_completed: 'CompleteRegistration',
};

const ADS_TIKTOK: Partial<Record<AdsFunnelEventName, string>> = {
  view_item: 'ViewContent',
  begin_checkout: 'InitiateCheckout',
  add_payment_info: 'AddPaymentInfo',
  registration_completed: 'CompleteRegistration',
};

function cleanAdsParams(p: AdsTrackParams): { itemId?: string; itemCategory?: string; value?: number; currency?: string; orderId?: string } {
  const text = (value: string | null | undefined) => (typeof value === 'string' && value.trim() ? value.trim().slice(0, 100) : undefined);
  return {
    itemId: text(p.itemId),
    itemCategory: text(p.itemCategory),
    value: typeof p.value === 'number' && Number.isFinite(p.value) ? p.value : undefined,
    currency: text(p.currency)?.toUpperCase(),
    orderId: text(p.orderId),
  };
}

/**
 * One ads funnel event to every destination the visitor agreed to (GA4 needs analytics consent; Meta and TikTok
 * need marketing consent). Safe anywhere: with no consent, no configuration or a blocked tag it does nothing.
 */
export function trackAdsEvent(name: AdsFunnelEventName, params: AdsTrackParams = {}): void {
  if (typeof window === 'undefined') return;
  const consent = readConsent();
  const p = cleanAdsParams(params);
  try {
    if (consent?.analytics && state.ga4Loaded) {
      const { location, path } = cleanLocation();
      window.gtag?.('event', ADS_GA4_NAME[name] ?? name, {
        page_location: location,
        page_path: path,
        ...(name === 'registration_completed' ? { method: 'ads_checkout' } : {}),
        currency: p.currency,
        value: p.value,
        transaction_id: p.orderId,
        item_category: p.itemCategory,
        items: p.itemId ? [{ item_id: p.itemId, item_category: p.itemCategory, price: p.value, quantity: 1 }] : undefined,
      });
    }
    if (!consent?.marketing) return;
    if (state.pixelLoaded && window.fbq) {
      const metaData = {
        content_ids: p.itemId ? [p.itemId] : undefined,
        content_category: p.itemCategory,
        content_type: 'product',
        currency: p.currency,
        value: p.value,
        order_id: p.orderId,
      };
      const standard = ADS_META_STANDARD[name];
      if (standard) window.fbq('track', standard, metaData);
      else window.fbq('trackCustom', name, metaData);
    }
    const tiktok = ADS_TIKTOK[name];
    if (tiktok && state.tiktokLoaded && window.ttq) {
      window.ttq.track(tiktok, {
        contents: p.itemId ? [{ content_id: p.itemId, content_category: p.itemCategory, content_type: 'product' }] : undefined,
        value: p.value,
        currency: p.currency,
      });
    }
  } catch {
    // A tag must never break the page or a payment.
  }
}

const adsOnce = new Set<string>();

/** The same event once per key per page session (card impressions, a landing view). */
export function trackAdsEventOnce(key: string, name: AdsFunnelEventName, params: AdsTrackParams = {}): void {
  const id = `${name}:${key}`;
  if (adsOnce.has(id)) return;
  adsOnce.add(id);
  // Also once per tab session, so a page refresh does not count the same event again.
  const storageKey = `oet_ads_once_${id}`;
  try {
    if (sessionStorage.getItem(storageKey)) return;
    sessionStorage.setItem(storageKey, '1');
  } catch {
    // Storage blocked: the in-memory guard above still holds for this page.
  }
  trackAdsEvent(name, params);
}
