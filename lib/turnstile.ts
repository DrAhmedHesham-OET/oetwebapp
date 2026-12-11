/**
 * Cloudflare Turnstile (owner brief 10 Dec 2026, incident repair 11 Dec 2026). The widget only produces a short-lived, single-use
 * token; the server verifies it (`TurnstileEndpointFilter`, `/v1/free-trial/claim`) and refuses a missing, invalid, expired or replayed
 * one, so skipping this file gains an attacker nothing. A token is fetched right before the request that needs it, never cached, so it
 * is never stale or reused.
 *
 * Incident repair (11 Dec 2026, section 01 of the engineering hand-off): the first version rejected on the FIRST widget error and removed
 * the widget at once, which discarded Cloudflare's own automatic retry (Cloudflare classes `300*` / `600*` as retryable generic challenge
 * failures). Now:
 *   - an error does not end the check: the widget retries by itself (`retry: auto`, 3 s apart); errors are counted and bounded;
 *   - after the second error the check is re-drawn VISIBLY (`appearance: always`) in a labelled panel with its own error and retry UI and a
 *     Cancel button, so a real person can always finish it; an interactive challenge also shows that panel;
 *   - errors Cloudflare marks as not retryable (bad site key, domain not allowed, wrong clock, unsupported browser) end the check at once
 *     with a specific message instead of looping;
 *   - the whole check has one deadline, the script load has its own, and a failed configuration read is never cached for the session;
 *   - the failure carries a SAFE provider code (digits / dashes only, never a token, key or personal data) for diagnostics.
 */
import { env } from './env';

export type TurnstileAction = 'register' | 'sign-in' | 'trial-claim' | 'ads-checkout';

/** Why a security check ended without a token. Safe to log and to send to analytics. */
export type TurnstileFailureReason = 'config' | 'script' | 'render' | 'widget_error' | 'timeout' | 'expired' | 'unsupported' | 'cancelled';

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
  reset?: (widgetId: string) => void;
}

declare global {
  interface Window {
    turnstile?: TurnstileApi;
  }
}

const SCRIPT_SRC = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
/** One deadline for the whole check, however many automatic retries it needs. */
const OVERALL_TIMEOUT_MS = 120_000;
const SCRIPT_LOAD_TIMEOUT_MS = 15_000;
/** How long Cloudflare waits between its own automatic retries (its default is 8 s). */
const RETRY_INTERVAL_MS = 3_000;
/** Errors tolerated while the check is still invisible, then errors tolerated once it is shown as a visible panel. */
const MAX_ERRORS_INVISIBLE = 2;
const MAX_ERRORS_VISIBLE = 3;

/** Cloudflare client error codes that a retry cannot fix (site key, hostname, clock or browser): fail at once with a clear message. */
const NON_RETRYABLE_CODES = new Set(['110100', '110110', '110200', '110500', '200100', '400020', '400021', '400070']);

const DEFAULT_MESSAGE = 'The security check could not be completed. Please check your connection and try again.';
const CLOCK_MESSAGE = 'The date or time on your device looks wrong, so the security check cannot finish. Please correct it and try again.';
const SITE_MESSAGE = 'The security check is not available for this website address right now. Please try again later or contact support.';
const UNSUPPORTED_MESSAGE = 'This browser is not supported by the security check. Please update it or try another browser.';
const EXHAUSTED_MESSAGE = 'The security check could not finish after a few tries. Please check your connection, turn off any VPN or content blocker for this site, and try again.';

let configPromise: Promise<TurnstileConfig | null> | null = null;
let scriptPromise: Promise<TurnstileApi> | null = null;

/** A code is only kept when it is a short, plain identifier (Cloudflare's own codes are digits). Anything else is dropped. */
function safeCode(value: unknown): string | null {
  if (typeof value !== 'string' && typeof value !== 'number') return null;
  const text = String(value).trim();
  return /^[A-Za-z0-9_-]{1,16}$/.test(text) ? text : null;
}

export class TurnstileUnavailableError extends Error {
  readonly reason: TurnstileFailureReason;
  /** Cloudflare's own widget error code (for example `600010`), or null. Never a token, key or personal data. */
  readonly providerCode: string | null;
  /** How many widget errors were seen before the check ended. */
  readonly attempts: number;

  constructor(
    message: string = DEFAULT_MESSAGE,
    details: { reason?: TurnstileFailureReason; providerCode?: unknown; attempts?: number } = {},
  ) {
    super(message);
    this.name = 'TurnstileUnavailableError';
    this.reason = details.reason ?? 'widget_error';
    this.providerCode = safeCode(details.providerCode);
    this.attempts = details.attempts ?? 0;
  }
}

const DISABLED_CONFIG: TurnstileConfig = { enabled: false, siteKey: null, signUp: false, signIn: false, trialClaim: false, adsGuest: false };

async function fetchConfig(): Promise<TurnstileConfig | null> {
  try {
    const response = await fetch(`${env.apiBaseUrl}/v1/auth/turnstile-config`, { credentials: 'include' });
    if (!response.ok) return null;
    return (await response.json()) as TurnstileConfig;
  } catch {
    return null;
  }
}

/** Reads the public configuration once; a FAILED read is never kept, so one dropped request cannot switch the check off for the session. */
function readConfig(force: boolean): Promise<TurnstileConfig | null> {
  if (force || !configPromise) {
    const pending: Promise<TurnstileConfig | null> = fetchConfig().then((config) => {
      if (!config && configPromise === pending) configPromise = null;
      return config;
    });
    configPromise = pending;
  }
  return configPromise;
}

export async function getTurnstileConfig(force = false): Promise<TurnstileConfig> {
  // The server enforces regardless; a page that cannot read the config simply sends no token and the server decides.
  return (await readConfig(force)) ?? DISABLED_CONFIG;
}

function loadScript(): Promise<TurnstileApi> {
  if (typeof window === 'undefined') return Promise.reject(new TurnstileUnavailableError(DEFAULT_MESSAGE, { reason: 'script' }));
  if (window.turnstile) return Promise.resolve(window.turnstile);
  if (scriptPromise) return scriptPromise;
  scriptPromise = new Promise<TurnstileApi>((resolve, reject) => {
    const script = document.createElement('script');
    let done = false;
    const fail = () => {
      if (done) return;
      done = true;
      window.clearTimeout(timer);
      scriptPromise = null;
      script.remove();
      reject(new TurnstileUnavailableError(DEFAULT_MESSAGE, { reason: 'script' }));
    };
    const timer = window.setTimeout(fail, SCRIPT_LOAD_TIMEOUT_MS);
    script.src = SCRIPT_SRC;
    script.async = true;
    script.defer = true;
    script.onload = () => {
      if (done) return;
      if (!window.turnstile) return fail();
      done = true;
      window.clearTimeout(timer);
      resolve(window.turnstile);
    };
    script.onerror = fail;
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

export interface AcquireTurnstileOptions {
  /**
   * The server has just refused the request for a missing / expired / failed token, so a token is certainly needed whatever the
   * configuration says: the check runs (and a configuration that cannot be read ends it with a clear error, not a silent skip).
   */
  required?: boolean;
}

/**
 * Runs the widget and resolves with a fresh single-use token, or `null` when Turnstile is not switched on for this action.
 * Rejects with `TurnstileUnavailableError` when the script cannot load or the check times out, is cancelled or fails for good.
 */
export async function acquireTurnstileToken(action: TurnstileAction, options: AcquireTurnstileOptions = {}): Promise<string | null> {
  const required = options.required === true;
  let config = await readConfig(false);
  if (!config && required) config = await readConfig(true);
  if (!config) {
    if (required) throw new TurnstileUnavailableError(DEFAULT_MESSAGE, { reason: 'config' });
    return null;
  }
  if (!required && !actionEnabled(config, action)) return null;
  const siteKey = config.siteKey;
  if (!siteKey) {
    if (required) throw new TurnstileUnavailableError(SITE_MESSAGE, { reason: 'config' });
    return null;
  }
  const api = await loadScript();

  const wrapper = document.createElement('div');
  wrapper.setAttribute('role', 'dialog');
  wrapper.setAttribute('aria-label', 'Security check');
  wrapper.setAttribute('aria-live', 'polite');
  wrapper.style.cssText = 'position:fixed;left:50%;bottom:24px;transform:translateX(-50%);z-index:2147483000;max-width:92vw;';
  const note = document.createElement('p');
  note.style.cssText = 'margin:0 0 10px;font:14px/1.4 system-ui,-apple-system,Segoe UI,Roboto,sans-serif;color:#0f172a;max-width:320px;';
  note.hidden = true;
  const widgetHost = document.createElement('div');
  wrapper.append(note, widgetHost);
  document.body.appendChild(wrapper);

  return new Promise<string>((resolve, reject) => {
    let widgetId: string | null = null;
    let settled = false;
    let errors = 0;
    let lastCode: string | null = null;
    let visible = false;
    let panelShown = false;
    let cancelButton: HTMLButtonElement | null = null;

    const removeWidget = () => {
      if (!widgetId) return;
      try {
        api.remove(widgetId);
      } catch {
        /* widget already gone */
      }
      widgetId = null;
    };
    const cleanup = () => {
      window.clearTimeout(deadline);
      removeWidget();
      wrapper.remove();
    };
    const finish = (fn: () => void) => {
      if (settled) return;
      settled = true;
      cleanup();
      fn();
    };
    const fail = (reason: TurnstileFailureReason, message: string = DEFAULT_MESSAGE) =>
      finish(() => reject(new TurnstileUnavailableError(message, { reason, providerCode: lastCode, attempts: errors })));

    const deadline = window.setTimeout(() => fail('timeout', 'The security check timed out. Please try again.'), OVERALL_TIMEOUT_MS);

    /** Gives the check a visible, labelled home (card, message and a Cancel button). Safe to call more than once. */
    const showPanel = (message: string) => {
      note.textContent = message;
      note.hidden = false;
      if (panelShown) return;
      panelShown = true;
      wrapper.style.background = '#ffffff';
      wrapper.style.border = '1px solid #e2e8f0';
      wrapper.style.borderRadius = '16px';
      wrapper.style.padding = '16px';
      wrapper.style.boxShadow = '0 10px 30px rgba(15,23,42,0.18)';
      cancelButton = document.createElement('button');
      cancelButton.type = 'button';
      cancelButton.textContent = 'Cancel';
      cancelButton.style.cssText = 'margin-top:10px;padding:6px 12px;border:1px solid #cbd5e1;border-radius:8px;background:#fff;color:#334155;font:13px system-ui,sans-serif;cursor:pointer;';
      cancelButton.addEventListener('click', () => fail('cancelled', 'The security check was cancelled. Nothing has been sent.'));
      wrapper.appendChild(cancelButton);
    };

    const mount = (appearance: 'interaction-only' | 'always') => {
      removeWidget();
      widgetHost.replaceChildren();
      try {
        widgetId = api.render(widgetHost, {
          sitekey: siteKey,
          action,
          appearance,
          execution: 'render',
          retry: 'auto',
          'retry-interval': RETRY_INTERVAL_MS,
          'refresh-expired': 'never',
          callback: (token: string) => finish(() => resolve(token)),
          'error-callback': (code?: unknown) => {
            if (settled) return true;
            errors += 1;
            lastCode = safeCode(code);
            if (lastCode && NON_RETRYABLE_CODES.has(lastCode)) {
              fail('widget_error', lastCode === '200100' ? CLOCK_MESSAGE : lastCode === '110500' ? UNSUPPORTED_MESSAGE : SITE_MESSAGE);
            } else if (!visible && errors >= MAX_ERRORS_INVISIBLE) {
              // The invisible check keeps failing: show it as a real panel with Cloudflare's own error and retry UI.
              visible = true;
              showPanel('Please complete the security check below. It is retrying automatically.');
              window.setTimeout(() => {
                if (!settled) mount('always');
              }, 0);
            } else if (visible && errors >= MAX_ERRORS_INVISIBLE + MAX_ERRORS_VISIBLE) {
              fail('widget_error', EXHAUSTED_MESSAGE);
            }
            // Cloudflare retries retryable errors by itself; returning true only tells it the error was handled (no console warning).
            return true;
          },
          'expired-callback': () => fail('expired', 'The security check expired. Please try again.'),
          'unsupported-callback': () => {
            fail('unsupported', UNSUPPORTED_MESSAGE);
            return true;
          },
          'before-interactive-callback': () => showPanel('Please complete the security check below.'),
          'timeout-callback': () => showPanel('The security check is waiting for you. Please complete it below.'),
        });
      } catch {
        fail('render');
      }
    };

    mount('interaction-only');
  });
}

/** Header the API reads. */
export const TURNSTILE_HEADER = 'X-Turnstile-Token';
