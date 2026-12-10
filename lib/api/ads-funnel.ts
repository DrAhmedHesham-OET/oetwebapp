/**
 * Ads sales funnel (owner spec v1.2, 1 Dec 2026; docs/ADS-FUNNEL-2026-12-01.md section 7).
 * Typed helpers for the public ads landing page, the email-code fast checkout, the payable-amount
 * preview, account setup, the secure resume link and Admin > Marketing > Ads landing page.
 * Every call goes through the shared API client (same proxy, headers, retries and ApiError shape).
 */
import { acquireTurnstileToken, TURNSTILE_HEADER } from '../turnstile';
import { apiRequest } from './client';
import { isPaperEligibleProfession } from '../billing/exam-format';
import type { AuthSession } from '../types/auth';

// ── Landing (7.1) ─────────────────────────────────────────────────────────

export type AdsCurrencyMode = 'local' | 'usd';
export type AdsCountrySource = 'choice' | 'geo' | 'timezone' | 'language' | 'none';
export type AdsExamFormat = 'computer' | 'paper';
export type AdsSectionId = 'courses' | 'skills' | 'assessments' | 'mocks' | string;
export type AdsProductKind = 'plan' | 'addon';
export type AdsCardLabel = 'recommended' | 'ultimate' | 'best_value' | 'recall_based' | 'bundle';

export const ADS_CARD_LABELS: readonly AdsCardLabel[] = ['recommended', 'ultimate', 'best_value', 'recall_based', 'bundle'];

export interface AdsSupportedCountry {
  code: string;
  name: string;
  currency: string;
}

export interface AdsCurrencyInfo {
  mode: AdsCurrencyMode;
  country: string | null;
  countrySource: AdsCountrySource;
  code: string;
  fxRate: number | null;
  fallbackReason: null | 'no_country' | 'unsupported' | 'rate_unavailable' | 'usd_mode' | string;
  supportedCountries: AdsSupportedCountry[];
}

export interface AdsOption {
  id: string;
  label: string;
}

/**
 * A profession on the ads page with the exam formats it is offered. Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026), so
 * every other profession carries `["computer"]` and the page shows no format choice for it. The server sends this list; the client
 * never trusts a `paper` the allowlist does not grant (an older API build, a cached reply).
 */
export interface AdsProfession extends AdsOption {
  formats: AdsExamFormat[];
}

export interface AdsSection {
  id: AdsSectionId;
  label: string;
  visible: boolean;
  comingSoon: boolean;
  subTabs: AdsOption[];
}

export interface AdsListItem {
  code: string;
  kind: AdsProductKind;
  label: AdsCardLabel | null;
}

export interface AdsList {
  sectionId: AdsSectionId;
  subTabId: string | null;
  professionId: string;
  format: AdsExamFormat | 'all' | string;
  items: AdsListItem[];
}

export interface AdsProduct {
  code: string;
  kind: AdsProductKind;
  name: string;
  basePrice: number;
  baseCurrency: string;
  displayPrice: number;
  displayCurrency: string;
  accessDays: number | null;
  professions: string[];
  formats: string[];
}

export interface AdsLanding {
  currency: AdsCurrencyInfo;
  professions: AdsProfession[];
  formats: AdsOption[];
  sections: AdsSection[];
  lists: AdsList[];
  products: Record<string, AdsProduct>;
  /** The Mock Exam Centre: enabled only once the server release mode is public; url is its catalogue in the app. */
  mocks: { enabled: boolean; planned: string[]; url: string | null };
}

function str(value: unknown, fallback = ''): string {
  return typeof value === 'string' ? value : fallback;
}

function num(value: unknown): number | null {
  const n = typeof value === 'number' ? value : typeof value === 'string' && value.trim() !== '' ? Number(value) : NaN;
  return Number.isFinite(n) ? n : null;
}

function arr<T = unknown>(value: unknown): T[] {
  return Array.isArray(value) ? (value as T[]) : [];
}

function obj(value: unknown): Record<string, unknown> {
  return value && typeof value === 'object' && !Array.isArray(value) ? (value as Record<string, unknown>) : {};
}

function normalizeOption(raw: unknown): AdsOption | null {
  if (typeof raw === 'string') return { id: raw, label: raw.charAt(0).toUpperCase() + raw.slice(1) };
  const o = obj(raw);
  const id = str(o.id);
  return id ? { id, label: str(o.label, id) } : null;
}

/** The formats a profession is offered: the server's list narrowed by the shared allowlist; Computer-Based is always there. */
function normalizeProfession(raw: unknown): AdsProfession | null {
  const option = normalizeOption(raw);
  if (!option) return null;
  const sent = arr<string>(obj(raw).formats).filter((x) => x === 'computer' || x === 'paper');
  const formats: AdsExamFormat[] = ['computer'];
  if (isPaperEligibleProfession(option.id) && (sent.length === 0 || sent.includes('paper'))) formats.push('paper');
  return { ...option, formats };
}

function normalizeLabel(value: unknown): AdsCardLabel | null {
  return typeof value === 'string' && (ADS_CARD_LABELS as readonly string[]).includes(value) ? (value as AdsCardLabel) : null;
}

/** The server owns every value; this only makes a partial or older reply safe to render. */
export function normalizeAdsLanding(raw: unknown): AdsLanding {
  const root = obj(raw);
  const currency = obj(root.currency);
  const products: Record<string, AdsProduct> = {};
  for (const [key, value] of Object.entries(obj(root.products))) {
    const p = obj(value);
    const code = str(p.code, key);
    products[code] = {
      code,
      kind: p.kind === 'addon' ? 'addon' : 'plan',
      name: str(p.name, code),
      basePrice: num(p.basePrice) ?? 0,
      baseCurrency: str(p.baseCurrency, 'GBP'),
      displayPrice: num(p.displayPrice) ?? num(p.basePrice) ?? 0,
      displayCurrency: str(p.displayCurrency, str(p.baseCurrency, 'GBP')),
      accessDays: num(p.accessDays),
      professions: arr<string>(p.professions).filter((x) => typeof x === 'string'),
      formats: arr<string>(p.formats).filter((x) => typeof x === 'string'),
    };
  }
  const mocks = obj(root.mocks);
  return {
    currency: {
      mode: currency.mode === 'usd' ? 'usd' : 'local',
      country: typeof currency.country === 'string' && currency.country ? currency.country : null,
      countrySource: (str(currency.countrySource, 'none') as AdsCountrySource),
      code: str(currency.code, 'USD'),
      fxRate: num(currency.fxRate),
      fallbackReason: typeof currency.fallbackReason === 'string' ? currency.fallbackReason : null,
      supportedCountries: arr(currency.supportedCountries)
        .map((c) => obj(c))
        .filter((c) => typeof c.code === 'string' && c.code)
        .map((c) => ({ code: str(c.code), name: str(c.name, str(c.code)), currency: str(c.currency) })),
    },
    professions: arr(root.professions).map(normalizeProfession).filter((o): o is AdsProfession => o !== null),
    formats: arr(root.formats).map(normalizeOption).filter((o): o is AdsOption => o !== null),
    sections: arr(root.sections).map((s) => {
      const o = obj(s);
      return {
        id: str(o.id),
        label: str(o.label, str(o.id)),
        visible: o.visible !== false,
        comingSoon: o.comingSoon === true,
        subTabs: arr(o.subTabs).map(normalizeOption).filter((x): x is AdsOption => x !== null),
      };
    }).filter((s) => s.id),
    lists: arr(root.lists).map((l) => {
      const o = obj(l);
      return {
        sectionId: str(o.sectionId),
        subTabId: typeof o.subTabId === 'string' && o.subTabId ? o.subTabId : null,
        professionId: str(o.professionId),
        format: str(o.format, 'all'),
        items: arr(o.items).map((i) => {
          const it = obj(i);
          return { code: str(it.code), kind: (it.kind === 'addon' ? 'addon' : 'plan') as AdsProductKind, label: normalizeLabel(it.label) };
        }).filter((i) => i.code),
      };
    })
      // A Paper-Based list for a profession that is not offered it is never used (an older or cached reply could still carry one).
      .filter((list) => list.format !== 'paper' || isPaperEligibleProfession(list.professionId)),
    products,
    mocks: {
      enabled: mocks.enabled === true,
      planned: arr<string>(mocks.planned).filter((x) => typeof x === 'string'),
      url: typeof mocks.url === 'string' && /^(https:\/\/|\/)/.test(mocks.url) ? mocks.url : null,
    },
  };
}

export async function fetchAdsLanding(input: { country?: string | null; tz?: string | null; lang?: string | null }): Promise<AdsLanding> {
  const params = new URLSearchParams();
  if (input.country) params.set('country', input.country);
  if (input.tz) params.set('tz', input.tz);
  if (input.lang) params.set('lang', input.lang);
  const query = params.toString();
  const raw = await apiRequest<unknown>(`/v1/public/ads/landing${query ? `?${query}` : ''}`, { cache: 'no-store' });
  return normalizeAdsLanding(raw);
}

// ── Fast checkout (7.2 - 7.5) ─────────────────────────────────────────────

/** Attribution sent with the code request and stored on the order. Never a name, email or other personal value. */
export interface AdsAttribution {
  utm_source?: string | null;
  utm_medium?: string | null;
  utm_campaign?: string | null;
  utm_term?: string | null;
  utm_content?: string | null;
  fbclid?: string | null;
  gclid?: string | null;
  ttclid?: string | null;
  wbraid?: string | null;
  gbraid?: string | null;
  msclkid?: string | null;
  landingPath?: string | null;
  referrer?: string | null;
  /** Google Ads / Analytics campaign id (utm_id). */
  utm_id?: string | null;
  /** Stamped on the order at checkout (lib/marketing/order-attribution.ts): the Google Analytics identifiers and the consent held. */
  ga_client_id?: string | null;
  ga_session_id?: string | null;
  consent_analytics?: string | null;
  consent_marketing?: string | null;
  /** The ORIGINAL acquisition of this visitor, kept apart from the checkout attribution above (consent-gated first-touch cookie). */
  first_utm_source?: string | null;
  first_utm_medium?: string | null;
  first_utm_campaign?: string | null;
  first_utm_id?: string | null;
  first_landing?: string | null;
  first_referrer?: string | null;
  first_seen?: string | null;
  first_gclid?: string | null;
  first_gbraid?: string | null;
  first_wbraid?: string | null;
}

export interface AdsCheckoutContext {
  professionId: string | null;
  examFormat: string | null;
  productCode: string;
  productKind: AdsProductKind;
  country: string | null;
  displayCurrency: string | null;
  attribution: AdsAttribution;
}

export interface AdsCodeChallenge {
  challengeId: string;
  destinationHint: string;
  expiresAt: string;
  retryAfterSeconds: number;
}

export type AdsVerifyResult =
  | { status: 'signed_in'; accountState: 'new' | 'existing'; session: AuthSession }
  | { status: 'requires_sign_in'; email: string };

export async function fetchAdsFormToken(): Promise<string> {
  const response = await apiRequest<{ token?: string }>('/v1/public/ads/form-token', { cache: 'no-store' }, { maxRetries: 1 });
  return str(response?.token);
}

export async function sendAdsCheckoutCode(body: {
  fullName: string;
  email: string;
  formToken: string;
  website: string;
  context: AdsCheckoutContext;
}): Promise<AdsCodeChallenge> {
  // Owner brief 10 Dec 2026: guest registration is protected by a single-use Turnstile token, checked by the server on this request only
  // (never on the payment). `null` means the server has the check off for this surface.
  const token = await acquireTurnstileToken('ads-checkout');
  return apiRequest<AdsCodeChallenge>('/v1/public/ads/checkout/send-code', {
    method: 'POST',
    body: JSON.stringify(body),
    ...(token ? { headers: { [TURNSTILE_HEADER]: token } } : {}),
  }, { maxRetries: 0 });
}

export function resendAdsCheckoutCode(challengeId: string): Promise<AdsCodeChallenge> {
  return apiRequest<AdsCodeChallenge>('/v1/public/ads/checkout/resend', {
    method: 'POST',
    body: JSON.stringify({ challengeId }),
  }, { maxRetries: 0 });
}

export function verifyAdsCheckoutCode(challengeId: string, code: string): Promise<AdsVerifyResult> {
  return apiRequest<AdsVerifyResult>('/v1/public/ads/checkout/verify', {
    method: 'POST',
    body: JSON.stringify({ challengeId, code }),
  }, { maxRetries: 0 });
}

// ── Payable amounts (7.7) ─────────────────────────────────────────────────

export interface AdsMoney {
  amount: number;
  currency: string;
  fxRate: number | null;
}

export interface AdsPayableOptions {
  quoteId: string;
  currency: string;
  total: number;
  display: AdsMoney | null;
  /**
   * payable: what the route asks the customer to pay when it is not the order currency (null = the order currency itself), LOCKED on the
   * order. rateUnavailable: the route needs a conversion and no live rate exists right now, so no amount may be shown or charged.
   */
  gateways: { gateway: string; payable: AdsMoney | null; chargesAsIs: boolean | null; rateUnavailable: boolean }[];
  manualMethods: { method: string; payable: AdsMoney | null; rateUnavailable: boolean }[];
}

function money(raw: unknown): AdsMoney | null {
  const o = obj(raw);
  const amount = num(o.amount);
  const currency = str(o.currency);
  return amount === null || !currency ? null : { amount, currency, fxRate: num(o.fxRate) };
}

export async function fetchQuotePayableOptions(quoteId: string): Promise<AdsPayableOptions> {
  const raw = obj(await apiRequest<unknown>(`/v1/billing/quote/${encodeURIComponent(quoteId)}/payable-options`, { cache: 'no-store' }));
  return {
    quoteId: str(raw.quoteId, quoteId),
    currency: str(raw.currency, 'GBP'),
    total: num(raw.total) ?? 0,
    display: money(raw.display),
    gateways: arr(raw.gateways)
      .map((g) => obj(g))
      .map((g) => ({ gateway: str(g.gateway), payable: money(g.payable), chargesAsIs: typeof g.chargesAsIs === 'boolean' ? g.chargesAsIs : null, rateUnavailable: g.rateUnavailable === true }))
      .filter((g) => g.gateway),
    manualMethods: arr(raw.manualMethods).map((m) => obj(m)).map((m) => ({ method: str(m.method), payable: money(m.payable), rateUnavailable: m.rateUnavailable === true })).filter((m) => m.method),
  };
}

// ── Account setup (7.9) and the secure resume link (7.10) ─────────────────

export interface AccountSetupState {
  pending: boolean;
  firstName: string;
  lastName: string;
  email: string;
  professionId: string | null;
  examFormat: string | null;
  hasPassword: boolean;
  heldOrders: number;
}

export async function fetchAccountSetup(): Promise<AccountSetupState> {
  const raw = obj(await apiRequest<unknown>('/v1/me/account-setup', { cache: 'no-store' }));
  return {
    pending: raw.pending === true,
    firstName: str(raw.firstName),
    lastName: str(raw.lastName),
    email: str(raw.email),
    professionId: typeof raw.professionId === 'string' && raw.professionId ? raw.professionId : null,
    examFormat: typeof raw.examFormat === 'string' && raw.examFormat ? raw.examFormat : null,
    hasPassword: raw.hasPassword === true,
    heldOrders: num(raw.heldOrders) ?? 0,
  };
}

export interface AccountSetupRequest {
  firstName: string;
  lastName: string;
  mobileNumber: string;
  mobileCountryIso: string;
  password: string | null;
  examBookingStatus: string;
  examDate: string | null;
  examFormat: string | null;
  professionId: string;
  agreeToTerms: boolean;
  agreeToPrivacy: boolean;
  marketingEmailOptIn: boolean;
  marketingWhatsAppOptIn: boolean;
}

export function submitAccountSetup(body: AccountSetupRequest): Promise<{ completed: boolean; activatedOrders: number }> {
  return apiRequest<{ completed: boolean; activatedOrders: number }>('/v1/me/account-setup', {
    method: 'POST',
    body: JSON.stringify(body),
  }, { maxRetries: 0 });
}

export type AdsResumeResult = { status: 'signed_in'; session: AuthSession } | { status: 'sign_in_required' };

export function exchangeAdsResumeToken(token: string): Promise<AdsResumeResult> {
  return apiRequest<AdsResumeResult>('/v1/public/ads/resume-session', {
    method: 'POST',
    body: JSON.stringify({ token }),
  }, { maxRetries: 0 });
}

// ── Admin (7.12) ──────────────────────────────────────────────────────────

export interface AdsAdminListItem {
  code: string;
  kind: AdsProductKind;
  label: AdsCardLabel | null;
  visible: boolean;
}

export interface AdsAdminList {
  sectionId: string;
  subTabId: string | null;
  professionId: string;
  format: AdsExamFormat | 'all';
  items: AdsAdminListItem[];
}

export interface AdsAdminSection {
  id: string;
  visible: boolean;
  comingSoon: boolean;
  subTabs: { id: string; visible: boolean }[];
}

export interface AdsAdminConfig {
  sections: AdsAdminSection[];
  lists: AdsAdminList[];
  mocksEnabled: boolean;
}

export interface AdsAdminSettings {
  currencyMode: AdsCurrencyMode;
  config: AdsAdminConfig;
  defaults: AdsAdminConfig;
  updatedAt: string | null;
  updatedBy: string | null;
}

function normalizeAdminConfig(raw: unknown): AdsAdminConfig {
  const o = obj(raw);
  return {
    sections: arr(o.sections).map((s) => {
      const so = obj(s);
      return {
        id: str(so.id),
        visible: so.visible !== false,
        comingSoon: so.comingSoon === true,
        subTabs: arr(so.subTabs).map((t) => obj(t)).map((t) => ({ id: str(t.id), visible: t.visible !== false })).filter((t) => t.id),
      };
    }).filter((s) => s.id),
    lists: arr(o.lists).map((l) => {
      const lo = obj(l);
      const format: AdsAdminList['format'] = lo.format === 'computer' || lo.format === 'paper' ? lo.format : 'all';
      return {
        sectionId: str(lo.sectionId),
        subTabId: typeof lo.subTabId === 'string' && lo.subTabId ? lo.subTabId : null,
        professionId: str(lo.professionId),
        format,
        items: arr(lo.items).map((i) => obj(i)).map((i) => ({
          code: str(i.code),
          kind: (i.kind === 'addon' ? 'addon' : 'plan') as AdsProductKind,
          label: normalizeLabel(i.label),
          visible: i.visible !== false,
        })).filter((i) => i.code),
      };
    })
      // A stored Paper-Based list for a profession that is not offered it is left out, so it cannot block the next save (the server refuses it).
      .filter((list) => list.format !== 'paper' || list.professionId === 'all' || isPaperEligibleProfession(list.professionId)),
    mocksEnabled: o.mocksEnabled === true,
  };
}

function normalizeAdminSettings(raw: unknown): AdsAdminSettings {
  const o = obj(raw);
  return {
    currencyMode: o.currencyMode === 'usd' ? 'usd' : 'local',
    config: normalizeAdminConfig(o.config),
    defaults: normalizeAdminConfig(o.defaults),
    updatedAt: typeof o.updatedAt === 'string' ? o.updatedAt : null,
    updatedBy: typeof o.updatedBy === 'string' ? o.updatedBy : null,
  };
}

export async function fetchAdminAdsLandingSettings(): Promise<AdsAdminSettings> {
  return normalizeAdminSettings(await apiRequest<unknown>('/v1/admin/ads-landing/settings', { cache: 'no-store' }));
}

export async function saveAdminAdsLandingSettings(body: { currencyMode: AdsCurrencyMode; config: AdsAdminConfig }): Promise<AdsAdminSettings> {
  return normalizeAdminSettings(await apiRequest<unknown>('/v1/admin/ads-landing/settings', {
    method: 'PUT',
    body: JSON.stringify(body),
  }, { maxRetries: 0 }));
}
