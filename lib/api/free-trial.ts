import { acquireTurnstileToken, TURNSTILE_HEADER } from '../turnstile';
import { apiRequest } from './client';

/**
 * The one-time 600-credit Free Practice Trial (owner specification, 8 Dec 2026), learner side. One shared wallet granted once,
 * spent at fixed costs per skill and never refilled. The server decides every start; these calls only show the wallet, its
 * curated catalogue and its messages. Free credits are always shown apart from paid credits.
 */

export type FreeTrialState =
  | 'unavailable'
  | 'not_learner'
  | 'unclaimed'
  | 'granted'
  | 'exhausted'
  | 'pending_review'
  | 'redeemed'
  | 'denied'
  | 'not_offered'
  | 'email_unverified'
  | 'vpn_detected'
  | 'disposable_email'
  | 'no_content'
  | 'disabled'
  | 'shared_device'
  | 'expired'
  | 'grants_paused'
  | 'deferred';

export type FreeTrialSkill = 'listening' | 'reading' | 'writing' | 'speaking';

export interface FreeTrialSkillCost {
  skill: FreeTrialSkill;
  label: string;
  cost: number;
  affordable: boolean;
  /** An administrator has paused this skill's free practice for now (credits are unchanged). */
  paused?: boolean;
}

export interface FreeTrialPromo {
  title: string;
  text: string;
  endsAt: string;
}

export interface FreeTrialActiveAttempt {
  skill: FreeTrialSkill;
  contentId: string | null;
  resumeUrl: string | null;
  startedAt: string;
  activeUntil: string;
}

export interface FreeTrialStatus {
  mode: string;
  live: boolean;
  state: FreeTrialState;
  allocation: number;
  balance: number;
  reserved: number;
  spent: number;
  costs: FreeTrialSkillCost[];
  lowBalanceThreshold: number;
  lowBalance: boolean;
  upgradeUrl: string;
  supportUrl: string;
  promo: FreeTrialPromo | null;
  active: FreeTrialActiveAttempt | null;
  title: string | null;
  message: string | null;
  /** When the wallet's validity ends, if an administrator set one (the credits are kept; nothing new starts after it). */
  expiresAt?: string | null;
  /** Free practice is paused for every skill for now (an administrator's switch); credits are unchanged. */
  redemptionPaused?: boolean;
  /** Why a "not offered" learner is not eligible: a live paid course, past paid access, or any other policy rule. */
  reason?: 'paid_active' | 'paid_past' | 'other' | null;
}

export interface FreeTrialCatalogItem {
  id: string;
  contentId: string;
  title: string;
  url: string;
  cost: number;
  affordable: boolean;
  /** A started attempt is still held on this item: the link reopens it. */
  resume?: boolean;
}

export interface FreeTrialCatalogSkill {
  skill: FreeTrialSkill;
  label: string;
  cost: number;
  items: FreeTrialCatalogItem[];
}

export interface FreeTrialCatalog {
  status: FreeTrialStatus;
  professionId: string | null;
  skills: FreeTrialCatalogSkill[];
}

/** The verified Subscription & Packages route (the server sends the same address as `upgradeUrl`). */
export const FREE_TRIAL_UPGRADE_HREF = '/subscriptions';

/** States in which the learner has a Free Practice Centre to look at (everything except "not offered here"). */
export function freeTrialHasCentre(status: FreeTrialStatus | null | undefined): status is FreeTrialStatus {
  if (!status || !status.live) return false;
  return status.state !== 'unavailable' && status.state !== 'not_learner' && status.state !== 'not_offered';
}

/**
 * A short, stable browser fingerprint: a SHA-256 of a few coarse browser traits, never the traits themselves. The server keys it
 * again before storing it, and it is one signal among several (a shared device alone never denies a trial).
 */
export async function browserFingerprint(): Promise<string | null> {
  try {
    if (typeof window === 'undefined' || !globalThis.crypto?.subtle) return null;
    const nav = window.navigator;
    const traits = [
      nav.userAgent,
      nav.language,
      (nav.languages ?? []).join(','),
      Intl.DateTimeFormat().resolvedOptions().timeZone ?? '',
      `${window.screen?.width ?? 0}x${window.screen?.height ?? 0}x${window.screen?.colorDepth ?? 0}`,
      String(nav.hardwareConcurrency ?? ''),
      String((nav as Navigator & { deviceMemory?: number }).deviceMemory ?? ''),
      String(nav.maxTouchPoints ?? ''),
    ].join('|');
    const digest = await globalThis.crypto.subtle.digest('SHA-256', new TextEncoder().encode(traits));
    return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, '0')).join('');
  } catch {
    return null;
  }
}

export async function fetchFreeTrialStatus(): Promise<FreeTrialStatus> {
  return apiRequest<FreeTrialStatus>('/v1/free-trial');
}

/**
 * Claims the trial once (safe to repeat; only ever called from an explicit click) and re-checks a temporary refusal ("Check Connection Again", email now verified).
 * A returning learner whose wallet is already granted is never challenged; a NEW claim is first tried without a token and, when the
 * server asks for one (owner brief 10 Dec 2026: Turnstile on the claim), runs the Cloudflare check once and retries with the fresh token.
 */
export async function claimFreeTrial(): Promise<FreeTrialStatus> {
  const fingerprint = await browserFingerprint();
  const send = (token?: string | null) =>
    apiRequest<FreeTrialStatus>('/v1/free-trial/claim', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...(token ? { [TURNSTILE_HEADER]: token } : {}) },
      body: JSON.stringify({ fingerprint }),
    });
  try {
    return await send();
  } catch (error) {
    const code = (error as { code?: string } | null)?.code;
    if (code !== 'turnstile_required' && code !== 'turnstile_expired' && code !== 'turnstile_failed') throw error;
    // The server has just said a token is needed, so the check must run whatever the cached configuration says (incident repair 11 Dec 2026).
    const token = await acquireTurnstileToken('trial-claim', { required: true });
    if (!token) throw error;
    return send(token);
  }
}

export async function fetchFreeTrialCatalog(): Promise<FreeTrialCatalog> {
  return apiRequest<FreeTrialCatalog>('/v1/free-trial/catalog');
}

/** Records one upgrade click (aggregate analytics on the admin page); never blocks the navigation. */
export async function recordFreeTrialUpgradeClick(source: string): Promise<void> {
  try {
    await apiRequest('/v1/free-trial/upgrade-click', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ source }),
    });
  } catch {
    // Analytics only.
  }
}

/** The public offer for the website and the ads landing page: whether the trial is live and what it gives. No account data. */
export interface FreeTrialPublicOffer {
  live: boolean;
  credits: number;
  costs: Array<{ skill: FreeTrialSkill; label: string; cost: number }>;
  headline: string;
  text: string;
  signUpUrl: string;
}

export async function fetchFreeTrialPublicOffer(): Promise<FreeTrialPublicOffer> {
  return apiRequest<FreeTrialPublicOffer>('/v1/public/free-trial/offer', { cache: 'no-store' });
}
