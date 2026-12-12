/**
 * Ads funnel page state that must survive the step from /go to /checkout/review and back
 * (docs/ADS-FUNNEL-2026-12-01.md sections 3 and 5). Kept in this tab's sessionStorage only:
 * campaign and click identifiers, the visitor's selections and display currency, and which
 * quotes were opened from the ads page. Never a name, email, code or receipt.
 */
import type { AdsAttribution, AdsProductKind } from '@/lib/api/ads-funnel';
import { cappedParam } from '@/lib/marketing/order-attribution';

const CONTEXT_KEY = 'oet_ads_funnel';
const QUOTES_KEY = 'oet_ads_quotes';

/** The URL parameters /go keeps across selections and deep links. */
export const ADS_SELECTION_PARAMS = ['profession', 'format', 'category', 'sub', 'product'] as const;
const ATTRIBUTION_PARAMS = [
  'utm_source', 'utm_medium', 'utm_campaign', 'utm_id', 'utm_term', 'utm_content',
  'fbclid', 'gclid', 'ttclid', 'wbraid', 'gbraid', 'msclkid',
] as const;

export interface AdsFunnelContext {
  attribution: AdsAttribution;
  professionId: string | null;
  examFormat: string | null;
  productCode: string | null;
  productKind: AdsProductKind | null;
  country: string | null;
  displayCurrency: string | null;
  /** The /go address (with its query) to return to from checkout. */
  backHref: string;
}

function read<T>(key: string): T | null {
  if (typeof window === 'undefined') return null;
  try {
    const raw = window.sessionStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

function write(key: string, value: unknown): void {
  if (typeof window === 'undefined') return;
  try {
    window.sessionStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Storage blocked: the page still works, only the hand-off back to /go loses its selections.
  }
}

const LANDING_PATH_MAX = 512;

/**
 * Campaign and click identifiers from the landing URL. First touch wins within the tab: a later visit without
 * any identifiers keeps the earlier ones, a visit with new ones replaces them.
 */
export function captureAdsAttribution(search: URLSearchParams): AdsAttribution {
  const previous = read<AdsFunnelContext>(CONTEXT_KEY)?.attribution ?? null;
  const found: AdsAttribution = {};
  let any = false;
  for (const key of ATTRIBUTION_PARAMS) {
    const value = search.get(key)?.trim();
    const kept = value ? cappedParam(key, value, 256) : undefined;
    if (kept) {
      found[key] = kept;
      any = true;
    }
  }
  if (!any && previous) return previous;
  if (typeof window === 'undefined') return found;
  const landingPath = `${window.location.pathname}${window.location.search}`.slice(0, LANDING_PATH_MAX);
  let referrer: string | null = null;
  try {
    // Only the referring site, never its query (which can carry personal data).
    referrer = document.referrer ? new URL(document.referrer).origin : null;
  } catch {
    referrer = null;
  }
  return { ...found, landingPath, referrer };
}

export function readAdsContext(): AdsFunnelContext | null {
  return read<AdsFunnelContext>(CONTEXT_KEY);
}

export function saveAdsContext(context: AdsFunnelContext): void {
  write(CONTEXT_KEY, context);
}

/** Where "back" goes from the ads checkout: the /go page with the visitor's selections, never the learner catalogue. */
export function adsBackHref(): string {
  const href = readAdsContext()?.backHref;
  return href && href.startsWith('/go') ? href : '/go';
}

export function markAdsQuote(quoteId: string): void {
  if (!quoteId) return;
  const current = read<string[]>(QUOTES_KEY) ?? [];
  if (!current.includes(quoteId)) write(QUOTES_KEY, [...current.slice(-19), quoteId]);
}

/** True when this quote was opened from the ads page in this tab (decides where the payment return lands). */
export function isAdsQuote(quoteId: string | null | undefined): boolean {
  if (!quoteId) return false;
  return (read<string[]>(QUOTES_KEY) ?? []).includes(quoteId);
}

export function adsThankYouHref(quoteId: string | null | undefined): string {
  return quoteId ? `/go/thank-you?quoteId=${encodeURIComponent(quoteId)}` : '/go/thank-you';
}

/** The review page entry for one ads product: the existing express checkout, flagged as the ads funnel. */
export function adsCheckoutHref(code: string, kind: AdsProductKind): string {
  const params = new URLSearchParams();
  params.set('productType', kind === 'addon' ? 'addon_purchase' : 'plan_purchase');
  params.set('priceId', code);
  params.set('quantity', '1');
  params.set('funnel', 'ads');
  return `/checkout/review?${params.toString()}`;
}

/** Browser hints the landing endpoint uses to pick a display currency (no IP lookup happens in the browser). */
export function browserLocaleHints(): { tz: string | null; lang: string | null } {
  if (typeof window === 'undefined') return { tz: null, lang: null };
  let tz: string | null = null;
  try {
    tz = Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    tz = null;
  }
  return { tz, lang: typeof navigator !== 'undefined' ? navigator.language || null : null };
}
