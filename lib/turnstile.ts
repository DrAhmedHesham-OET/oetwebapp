/**
 * Cloudflare Turnstile (owner brief 10 Dec 2026). The widget only produces a short-lived, single-use token; the server verifies it
 * (`TurnstileEndpointFilter`, `/v1/free-trial/claim`) and refuses a missing, invalid, expired or replayed one, so skipping this file
 * gains an attacker nothing. A token is fetched right before the request that needs it, never cached, so it is never stale or reused.
 *
 * The widget uses `appearance: 'interaction-only'`: it stays invisible unless Cloudflare needs the person to do something, and then it
 * appears in a small fixed panel so a real learner can always finish.
 */
import { env } from './env';

export type TurnstileAction = 'register' | 'sign-in' | 'trial-claim' | 'ads-checkout';

interface TurnstileConfig {
  enabled: boolean;
  siteKey: string | null;
  signUp: boolean;
  signIn: boolean;
  trialClaim: boolean;
  adsGuest?: boolean;
}

interface TurnstileApi {
  render: (container: HTMLElement, options: Record<string, unknown>) => string;
  remove: (widgetId: string) => void;
}

declare global {
  interface Window {
    turnstile?: TurnstileApi;
  }
}

const SCRIPT_SRC = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
const TOKEN_TIMEOUT_MS = 60_000;

let configPromise: Promise<TurnstileConfig> | null = null;
let scriptPromise: Promise<TurnstileApi> | null = null;

export class TurnstileUnavailableError extends Error {
  constructor(message = 'The security check could not be loaded. Please check your connection and try again.') {
    super(message);
    this.name = 'TurnstileUnavailableError';
  }
}

async function loadConfig(): Promise<TurnstileConfig> {
  try {
    const response = await fetch(`${env.apiBaseUrl}/v1/auth/turnstile-config`, { credentials: 'include' });
    if (!response.ok) return { enabled: false, siteKey: null, signUp: false, signIn: false, trialClaim: false, adsGuest: false };
    return (await response.json()) as TurnstileConfig;
  } catch {
    // The server enforces regardless; a page that cannot read the config simply sends no token and the server decides.
    return { enabled: false, siteKey: null, signUp: false, signIn: false, trialClaim: false, adsGuest: false };
  }
}

export function getTurnstileConfig(force = false): Promise<TurnstileConfig> {
  if (force || !configPromise) configPromise = loadConfig();
  return configPromise;
}

function loadScript(): Promise<TurnstileApi> {
  if (typeof window === 'undefined') return Promise.reject(new TurnstileUnavailableError());
  if (window.turnstile) return Promise.resolve(window.turnstile);
  if (scriptPromise) return scriptPromise;
  scriptPromise = new Promise<TurnstileApi>((resolve, reject) => {
    const script = document.createElement('script');
    script.src = SCRIPT_SRC;
    script.async = true;
    script.defer = true;
    script.onload = () => (window.turnstile ? resolve(window.turnstile) : reject(new TurnstileUnavailableError()));
    script.onerror = () => {
      scriptPromise = null;
      reject(new TurnstileUnavailableError());
    };
    document.head.appendChild(script);
  });
  return scriptPromise;
}

function actionEnabled(config: TurnstileConfig, action: TurnstileAction): boolean {
  if (!config.enabled || !config.siteKey) return false;
  return action === 'register' ? config.signUp : action === 'sign-in' ? config.signIn : action === 'ads-checkout' ? config.adsGuest === true : config.trialClaim;
}

/** True when the server asks for a token for this action. */
export async function turnstileRequired(action: TurnstileAction): Promise<boolean> {
  return actionEnabled(await getTurnstileConfig(), action);
}

/**
 * Runs the widget and resolves with a fresh single-use token, or `null` when Turnstile is not switched on for this action.
 * Rejects with `TurnstileUnavailableError` when the script cannot load or the check times out or fails.
 */
export async function acquireTurnstileToken(action: TurnstileAction): Promise<string | null> {
  const config = await getTurnstileConfig();
  if (!actionEnabled(config, action) || !config.siteKey) return null;
  const api = await loadScript();

  const host = document.createElement('div');
  host.setAttribute('role', 'dialog');
  host.setAttribute('aria-label', 'Security check');
  host.style.cssText = 'position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:2147483000;';
  document.body.appendChild(host);

  return new Promise<string>((resolve, reject) => {
    let widgetId: string | null = null;
    let settled = false;
    const cleanup = () => {
      window.clearTimeout(timer);
      try {
        if (widgetId) api.remove(widgetId);
      } catch {
        /* widget already gone */
      }
      host.remove();
    };
    const finish = (fn: () => void) => {
      if (settled) return;
      settled = true;
      cleanup();
      fn();
    };
    const timer = window.setTimeout(() => finish(() => reject(new TurnstileUnavailableError('The security check timed out. Please try again.'))), TOKEN_TIMEOUT_MS);

    try {
      widgetId = api.render(host, {
        sitekey: config.siteKey,
        action,
        appearance: 'interaction-only',
        execution: 'render',
        retry: 'auto',
        'refresh-expired': 'never',
        callback: (token: string) => finish(() => resolve(token)),
        'error-callback': () => finish(() => reject(new TurnstileUnavailableError())),
        'expired-callback': () => finish(() => reject(new TurnstileUnavailableError('The security check expired. Please try again.'))),
      });
    } catch {
      finish(() => reject(new TurnstileUnavailableError()));
    }
  });
}

/** Header the API reads. */
export const TURNSTILE_HEADER = 'X-Turnstile-Token';
