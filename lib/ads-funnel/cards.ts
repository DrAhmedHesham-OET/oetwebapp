/**
 * Card and comparison data for the ads landing page. Every word on a card comes from the shared catalogue
 * copy the web app already uses (`lib/catalog-website-packages.ts` + the admin overlay from `/v1/catalog/pricing`),
 * and quantities of course bundles from `/v1/catalog/bundles`. Nothing here is a second catalogue: it only picks,
 * filters for the exam format and lays out what those sources say.
 */
import type { AdsCardLabel, AdsListItem, AdsProduct } from '@/lib/api/ads-funnel';
import type { CatalogPresentation } from '@/lib/catalog-presentation';
import {
  applyWebsitePackageOverlay,
  overlayForPackage,
  resolveWebsitePackageWithOverlay,
  type WebsitePackage,
} from '@/lib/catalog-website-packages';
import type { BundleIncludedItem, CatalogBundle } from '@/lib/types/catalog-bundles';

export interface AdsCard {
  code: string;
  kind: 'plan' | 'addon';
  name: string;
  price: string;
  access: string | null;
  /** Every inclusion line for the selected exam format, in authored order. */
  features: string[];
  description: string;
  formatLine: string;
  bestFor: string;
  label: AdsCardLabel | null;
  product: AdsProduct;
  bundle: CatalogBundle | null;
}

const SYMBOL: Record<string, string> = { GBP: '£', EUR: '€', USD: 'US$ ' };

/**
 * A price shown once, in the resolved currency. GBP and EUR keep their unambiguous symbol; the dollar shows
 * "US$" and every other currency its ISO code ("EGP 10,465", "SAR 790"), so a "$" or "£" is never misread.
 */
export function formatAdsPrice(amount: number, currency: string): string {
  const code = (currency || 'USD').toUpperCase();
  const whole = Math.abs(amount - Math.round(amount)) < 0.005;
  const number = new Intl.NumberFormat('en-GB', {
    minimumFractionDigits: whole ? 0 : 2,
    maximumFractionDigits: whole ? 0 : 2,
  }).format(amount);
  const symbol = SYMBOL[code];
  return symbol ? `${symbol}${number}` : `${code} ${number}`;
}

/** "6 months access" / "1 year access" from the server's access days; null when the server sent none. */
export function formatAccessDays(days: number | null): string | null {
  if (!days || days <= 0) return null;
  if (days >= 360 && days <= 366) return '1 year access';
  if (days % 365 === 0) return `${days / 365} years access`;
  const months = Math.round(days / 30);
  if (days >= 28 && Math.abs(days - months * 30) <= 3) return months === 1 ? '1 month access' : `${months} months access`;
  return `${days} days access`;
}

/** The shared catalogue copy for a code: its static package with the overlay, or (for a product added later) the overlay alone. */
export function resolveCardCopy(product: AdsProduct, presentation: CatalogPresentation | null): WebsitePackage {
  const known = resolveWebsitePackageWithOverlay(product.code, presentation);
  if (known) return known;
  const base: WebsitePackage = {
    code: product.code,
    slug: product.code,
    packageNo: 0,
    section: 'separate',
    productType: product.kind === 'addon' ? 'addon_purchase' : 'plan_purchase',
    name: product.name,
    metaChips: [],
    profession: product.professions[0] ?? 'all',
    category: '',
    access: '',
    formatLine: '',
    description: '',
    badges: [],
    features: [],
    bestFor: '',
    featured: false,
  };
  return applyWebsitePackageOverlay(base, overlayForPackage(presentation?.websitePackages?.byCode, base));
}

const LISTENING = /\blistening\b/i;
const READING = /\breading\b/i;
/** Course, recall and video lines mention a skill without being a website exam: they are never dropped. */
const NOT_A_WEBSITE_EXAM = /\b(recall|recalls|course|recorded|video|lecture|strateg|technique|tutor ?book|basic english)/i;

function computerOnlyItems(bundle: CatalogBundle | null): BundleIncludedItem[] {
  return (bundle?.included ?? []).filter((item) => !item.formats.includes('paper'));
}

/**
 * Lines the Paper-Based format does not include. Only a course bundle states format-specific lines
 * (`included[].formats`); for it, a website Listening / Reading exam line is removed when the bundle marks
 * that item Computer-Based only. Every other product is listed for Paper only when the server says it fits.
 */
export function featuresForFormat(features: readonly string[], format: string | null, bundle: CatalogBundle | null): string[] {
  if (format !== 'paper') return [...features];
  const withheld = computerOnlyItems(bundle);
  if (withheld.length === 0) return [...features];
  const dropListening = withheld.some((item) => item.key === 'website_listening' || LISTENING.test(item.label));
  const dropReading = withheld.some((item) => item.key === 'website_reading' || READING.test(item.label));
  const labels = withheld.map((item) => item.label.trim().toLowerCase()).filter(Boolean);
  return features.filter((line) => {
    const text = line.toLowerCase();
    if (labels.some((label) => text.includes(label))) return false;
    if (NOT_A_WEBSITE_EXAM.test(line)) return true;
    const listening = LISTENING.test(line);
    const reading = READING.test(line);
    if (!listening && !reading) return true;
    // A line naming both skills goes only when both are withheld; a single-skill line when that skill is.
    if (listening && reading) return !(dropListening && dropReading);
    return listening ? !dropListening : !dropReading;
  });
}

export function buildAdsCard(
  item: AdsListItem,
  product: AdsProduct,
  presentation: CatalogPresentation | null,
  bundle: CatalogBundle | null,
  format: string | null,
): AdsCard {
  const copy = resolveCardCopy(product, presentation);
  return {
    code: product.code,
    kind: product.kind,
    name: copy.name || product.name,
    price: formatAdsPrice(product.displayPrice, product.displayCurrency),
    access: formatAccessDays(product.accessDays),
    features: featuresForFormat(copy.features, format, bundle),
    description: copy.description,
    formatLine: copy.formatLine,
    bestFor: copy.bestFor,
    label: item.label,
    product,
    bundle,
  };
}

// ── Comparison ────────────────────────────────────────────────────────────

export interface CompareRow {
  label: string;
  values: [string, string];
}

const NONE = 'No';

function bundleItem(card: AdsCard, keys: string[], format: string | null): BundleIncludedItem | null {
  const items = card.bundle?.included ?? [];
  return items.find((item) => keys.includes(item.key) && (!format || item.formats.includes(format as 'computer' | 'paper'))) ?? null;
}

function itemValue(item: BundleIncludedItem | null): string | null {
  if (!item) return null;
  if (item.value === 'unlimited') return 'Unlimited';
  if (typeof item.value === 'number') return String(item.value);
  return 'Yes';
}

function featureCount(card: AdsCard, pattern: RegExp): string | null {
  for (const line of card.features) {
    const match = line.match(pattern);
    if (match) return /unlimited/i.test(match[1] ?? '') ? 'Unlimited' : match[1] ?? 'Yes';
  }
  return null;
}

function hasFeature(card: AdsCard, pattern: RegExp): boolean {
  return card.features.some((line) => pattern.test(line));
}

function pair(a: string | null, b: string | null): string {
  if (!a && !b) return NONE;
  return `${a ?? NONE} / ${b ?? NONE}`;
}

function rowFor(card: AdsCard, format: string | null): string[] {
  const course = bundleItem(card, ['course'], format)
    ? 'Yes'
    : hasFeature(card, /\b(full recorded|recorded (oet |writing |speaking )?(crash )?course|course a-z|full (oet |nursing )?course)/i) ? 'Yes' : NONE;

  const personal = pair(
    itemValue(bundleItem(card, ['personal_letters'], format)) ?? featureCount(card, /(\d+|unlimited)\s+personal\s+(writing|letter)/i),
    itemValue(bundleItem(card, ['private_session'], format)) ?? featureCount(card, /(\d+|one|unlimited)\s+private\s+speaking/i),
  );

  const websiteLR = pair(
    itemValue(bundleItem(card, ['website_listening'], format)) ?? featureCount(card, /(\d+|unlimited)\s+(?:website\s+)?listening/i),
    itemValue(bundleItem(card, ['website_reading'], format)) ?? featureCount(card, /(\d+|unlimited)\s+(?:website\s+)?reading/i),
  );

  const websiteWS = pair(
    itemValue(bundleItem(card, ['website_writing'], format)) ?? featureCount(card, /(\d+|unlimited)\s+(?:website\s+)?writing/i),
    itemValue(bundleItem(card, ['website_speaking'], format)) ?? featureCount(card, /(\d+|unlimited)\s+(?:website\s+|live\s+)?(?:virtual patient\s+)?speaking/i),
  );

  const tutorBook = bundleItem(card, ['tutorbook'], format) || hasFeature(card, /tutor ?book/i) ? 'Yes' : NONE;
  const sami = bundleItem(card, ['sami'], format) || hasFeature(card, /\bsami\b/i) ? 'Yes' : NONE;

  return [
    card.access ? `${card.price} · ${card.access}` : card.price,
    course,
    personal,
    websiteLR,
    websiteWS,
    tutorBook,
    sami,
  ];
}

const ROW_LABELS = [
  'Price + access',
  'Full recorded course',
  'Personal Writing / private Speaking',
  'Website Listening / Reading',
  'Website Writing / Speaking',
  'TutorBook + Listening Recalls',
  'SAMI 24/7',
];

export function compareCards(a: AdsCard, b: AdsCard, format: string | null): CompareRow[] {
  const left = rowFor(a, format);
  const right = rowFor(b, format);
  return ROW_LABELS.map((label, index) => ({ label, values: [left[index] ?? NONE, right[index] ?? NONE] }));
}
