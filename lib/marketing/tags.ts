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

const state = { ga4Id: '', pixelId: '', ga4Loaded: false, pixelLoaded: false };

export function configureTags(config: { ga4MeasurementId?: string; metaPixelId?: string }): void {
  state.ga4Id = (config.ga4MeasurementId ?? '').trim();
  state.pixelId = (config.metaPixelId ?? '').trim();
}

export const tagsLoaded = () => ({ ga4: state.ga4Loaded, pixel: state.pixelLoaded });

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
  addScript(`https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(state.ga4Id)}`);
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

/** The address without its query string, so a token, email or name in the URL never reaches Google. */
export function cleanLocation(): { location: string; path: string } {
  return { location: `${window.location.origin}${window.location.pathname}`, path: window.location.pathname };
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
  } catch {
    // A tag must never break the page or a payment.
  }
}

/**
 * An iOS download button was clicked (owner brief 3 Nov 2026). Google Analytics only, consent-gated, no personal data.
 * A click is intent, never a confirmed install, and is never sent to Meta.
 */
export function trackIosDownloadClick(placement: string, destination: 'testflight' | 'app-store'): void {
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
  if (!stream) return null;
  const match = (readCookie(`_ga_${stream}`) ?? '').match(/\.s(\d+)/);
  return match ? match[1] : null;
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
