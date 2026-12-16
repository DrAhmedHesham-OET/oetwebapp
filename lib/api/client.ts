/**
 * Shared HTTP pipeline for all backend calls (extracted from `lib/api.ts`).
 *
 * Single home for URL resolution, auth/CSRF/device headers, retries, and
 * `ApiError` mapping so domain modules under `lib/api/` import it instead of
 * duplicating resolvers. `lib/api.ts` re-exports the public surface, so the
 * `@/lib/api` import surface is unchanged.
 */
import { ensureFreshAccessToken } from '../auth-client';
import { isWebinarsPath } from '../auth/public-paths';
import { navigateAuthOnce } from '../navigation/auth-redirect';
import { loadStoredSession } from '../auth-storage';
import { env } from '../env';
import { fetchWithTimeout } from '../network/fetch-with-timeout';
import { getClientIdentitySnapshot } from '../client-version';
import { getDeviceIdForRequest } from '../device-id';

export const API_BASE_URL = env.apiBaseUrl;

export type ApiRecord = Record<string, any>;

export function asRecord(value: unknown): ApiRecord {
  return value && typeof value === 'object' ? (value as ApiRecord) : {};
}

export function asArray(value: unknown): ApiRecord[] {
  return Array.isArray(value) ? value.map(asRecord) : [];
}

export function toStringArray(value: unknown): string[] {
  if (!Array.isArray(value)) return [];
  return value
    .map((item) => {
      if (typeof item === 'string') return item;
      if (typeof item === 'number' || typeof item === 'boolean') return String(item);
      const record = item && typeof item === 'object' ? (item as ApiRecord) : {};
      return record.code ?? record.value ?? record.id ?? record.name ?? null;
    })
    .filter((item): item is string => typeof item === 'string' && item.length > 0);
}

export function toNullableString(value: unknown): string | null {
  return typeof value === 'string' && value.length > 0 ? value : null;
}

export function normalizeBillingCode(value: string): string {
  return value
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 64) || 'custom-plan';
}

export function resolveApiUrl(pathOrUrl: string): string {
  if (/^https?:\/\//i.test(pathOrUrl)) {
    return pathOrUrl;
  }

  return `${API_BASE_URL}${pathOrUrl.startsWith('/') ? pathOrUrl : `/${pathOrUrl}`}`;
}

export function resolveBrowserApiResourceUrl(pathOrUrl: string): string | null {
  if (typeof window !== 'undefined' && /^https?:\/\//i.test(pathOrUrl)) {
    try {
      const url = new URL(pathOrUrl);
      if (url.pathname.startsWith('/v1/')) {
        return resolveApiUrl(`${url.pathname}${url.search}`);
      }
    } catch {
      // Fall back to the normal resolver for malformed input.
    }
  }

  return null;
}

export function resolveApiUploadUrl(pathOrUrl: string): string {
  return resolveBrowserApiResourceUrl(pathOrUrl) ?? resolveApiUrl(pathOrUrl);
}

export async function getHeaders(path: string, extra?: HeadersInit, options?: { json?: boolean }): Promise<HeadersInit> {
  const headers = new Headers(extra);
  if (options?.json ?? true) {
    headers.set('Content-Type', 'application/json');
  }

  // Identify the app shell (desktop/mobile) so the backend can enforce the
  // forced-update gate. Only shells send these headers — a plain web browser
  // never does, so the website is structurally exempt from the 426 gate.
  const identity = getClientIdentitySnapshot();
  if (identity && identity.platform !== 'web') {
    headers.set('X-Client-Platform', identity.platform);
    if (identity.version) {
      headers.set('X-App-Version', identity.version);
    }
  }

  // Bind protected resource calls (especially playback sessions) to the same
  // opaque device identity used at sign-in/refresh.
  const deviceId = await getDeviceIdForRequest();
  if (deviceId) {
    headers.set('X-OET-Device-Id', deviceId);
  }

  try {
    const token = await ensureFreshAccessToken();
    if (token) {
      headers.set('Authorization', `Bearer ${token}`);
    } else if (process.env.NODE_ENV === 'development') {
      console.debug('[API] No auth token available for request to', path);
    }
  } catch (err) {
    if (process.env.NODE_ENV === 'development') {
      console.debug('[API] Failed to retrieve auth token:', err);
    }
  }

  // Attach CSRF token (double-submit cookie pattern) for mutation requests.
  // This must run AFTER the token refresh: a refresh rotates the oet_csrf cookie,
  // and reading it first sent the stale token, which the server rejected with
  // "Forbidden: missing or invalid CSRF token" on the next POST/PUT.
  if (typeof document !== 'undefined') {
    const csrfMatch = document.cookie.match(/(?:^|;\s*)oet_csrf=([^;]+)/);
    if (csrfMatch) {
      headers.set('x-csrf-token', csrfMatch[1]);
    }
  }

  return headers;
}

/** Typed API error with status, error code, retryable flag, and user-friendly message. */
export class ApiError extends Error {
  status: number;
  code: string;
  retryable: boolean;
  userMessage: string;
  fieldErrors: Array<{ field: string; code: string; message: string }>;

  constructor(status: number, code: string, message: string, retryable: boolean, fieldErrors: Array<{ field: string; code: string; message: string }> = []) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.retryable = retryable;
    this.fieldErrors = fieldErrors;
    this.userMessage = mapErrorCodeToUserMessage(code, message, status);
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError;
}

/**
 * The text the client writes itself when an error response has no readable body (typically an HTML 502 page
 * from the proxy). It is a log string for developers, never copy for a learner.
 */
const SYNTHESISED_STATUS_MESSAGE = /^Request failed: \d{3}$/;

function safeMessageForStatus(status: number): string {
  return status >= 500
    ? 'Something went wrong on our side. Please try again in a moment.'
    : "We couldn't complete that request. Please try again.";
}

function mapErrorCodeToUserMessage(code: string, rawMessage: string, status = 0): string {
  // A synthesised "Request failed: 502" never reaches a candidate; a server-written message still does.
  const fallback = SYNTHESISED_STATUS_MESSAGE.test(rawMessage) ? safeMessageForStatus(status) : rawMessage;
  switch (code) {
    case 'not_authenticated': return 'Your session expired. Please sign in again.';
    case 'unauthorized': return 'Please sign in again to continue.';
    case 'draft_version_conflict': return 'Your draft was updated in another tab. Please refresh and try again.';
    case 'calibration_already_submitted': return 'This calibration case is already finalized and is now locked.';
    case 'idempotency_duplicate': return 'This action was already completed.';
    case 'not_found': return 'The requested resource was not found.';
    case 'forbidden': return 'You do not have permission to perform this action.';
    case 'validation_error': return 'Please check your input and try again.';
    case 'rate_limited': return 'Too many requests. Please wait a moment and try again.';
    case 'internal_server_error': return 'Server encountered an issue processing this request. Tap retry or reload.';
    case 'no_reading_tests':
    case 'no_listening_tests':
    case 'no_ai_package_credits':
    case 'ai_credits_insufficient':
    case 'ai_package_expired':
    case 'no_mock_exams':
    case 'no_credits':
    case 'insufficient_review_credits':
    case 'speaking_exam_insufficient_credits':
      return fallback || 'You do not have enough credits to start this. Purchase a package to continue.';
    default: return fallback;
  }
}

const MAX_RETRIES = 2;
const RETRY_DELAYS = [1000, 3000];
/**
 * A server-sent Retry-After longer than this is not waited out: the call fails
 * now instead of holding a request open (and a spinner up) for that long.
 */
export const MAX_RETRY_AFTER_MS = 10_000;

export function isRetryable(status: number): boolean {
  return status >= 500 || status === 408 || status === 429;
}

/**
 * A retry delay of 50-100% of the schedule slot. Fixed 1 s / 3 s delays made every
 * client that failed together retry together, in synchronised waves (the
 * 30 Sep 2026 connection-pool incident); the spread breaks that up. The upper
 * bound is still the schedule slot, so the worst case is unchanged.
 */
export function retryDelayWithJitter(baseMs: number): number {
  return Math.round(baseMs * (0.5 + Math.random() * 0.5));
}

/**
 * The Retry-After header as milliseconds: delta-seconds or an HTTP date.
 * Null when it is absent or unreadable.
 */
export function parseRetryAfter(value: string | null | undefined, nowMs = Date.now()): number | null {
  const text = value?.trim();
  if (!text) return null;
  if (/^\d+$/.test(text)) return Number(text) * 1000;
  const dateMs = Date.parse(text);
  return Number.isNaN(dateMs) ? null : Math.max(0, dateMs - nowMs);
}

function readRetryAfterMs(response: Response): number | null {
  try {
    return parseRetryAfter(response.headers.get('retry-after'));
  } catch {
    return null;
  }
}

/** True for any method that can change server state. */
function isWriteMethod(method: string | undefined): boolean {
  const normalized = (method ?? 'GET').toUpperCase();
  return normalized !== 'GET' && normalized !== 'HEAD' && normalized !== 'OPTIONS';
}

function sleep(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

export async function maybe<T>(promise: Promise<T>, fallback: T | null = null): Promise<T | null> {
  try {
    return await promise;
  } catch (err) {
    if (err instanceof ApiError && (err.status === 404 || err.status === 501)) {
      return fallback;
    }
    throw err;
  }
}

export async function apiRequest<T = any>(path: string, init?: RequestInit, options?: { json?: boolean; acceptedStatuses?: number[]; timeoutMs?: number; maxRetries?: number }): Promise<T> {
  const maxRetries = options?.maxRetries ?? MAX_RETRIES;
  let lastError: Error | null = null;
  // One idempotency key covers every automatic retry of this logical write, so
  // a slow request that succeeded server-side is not applied or charged twice
  // when the client retries after a timeout/5xx.
  const writeRetryKey = isWriteMethod(init?.method)
    ? (typeof globalThis.crypto?.randomUUID === 'function'
      ? globalThis.crypto.randomUUID()
      : `${Date.now()}-${Math.random().toString(36).slice(2)}`)
    : null;

  for (let attempt = 0; attempt <= maxRetries; attempt++) {
    try {
      let requestHeaders = await getHeaders(path, init?.headers, options);
      if (writeRetryKey) {
        const headers = new Headers(requestHeaders);
        if (!headers.has('Idempotency-Key')) headers.set('Idempotency-Key', writeRetryKey);
        requestHeaders = headers;
      }
      const response = await fetchWithTimeout(resolveApiUrl(path), {
        ...init,
        headers: requestHeaders,
      }, options?.timeoutMs);

      const acceptedStatuses = options?.acceptedStatuses ?? [];
      if (!response.ok && acceptedStatuses.includes(response.status)) {
        if (response.status === 204) {
          return undefined as T;
        }

        return (await response.json()) as T;
      }

      if (!response.ok) {
        let code = 'unknown_error';
        let message = `Request failed: ${response.status}`;
        let retryable = false;
        let fieldErrors: Array<{ field: string; code: string; message: string }> = [];
        try {
          const error = await response.json();
          code = error.code ?? (response.status === 401 ? 'not_authenticated' : response.status === 403 ? 'forbidden' : code);
          message = error.message ?? error.title ?? message;
          retryable = error.retryable ?? isRetryable(response.status);
          fieldErrors = Array.isArray(error.fieldErrors) ? error.fieldErrors : [];

          // Forced-update gate: the backend rejects out-of-date shells with 426.
          // Broadcast so the AppVersionGateProvider can raise the blocking
          // overlay mid-session, then fall through to throw as a normal ApiError.
          if (response.status === 426 && typeof window !== 'undefined') {
            window.dispatchEvent(new CustomEvent('oet:upgrade-required', { detail: error }));
          }

          // Security spec §4.2 learner hard gate: once the owner flips
          // Security.RequireVerifiedEmailForLearners, unverified learners get
          // this 403 on every learner endpoint — route them to the verify
          // screen (skip if we're already on it to avoid a redirect loop).
          // Single-flight: every concurrent query fails at once, but only
          // the first performs the full document navigation.
          if (
            response.status === 403 &&
            code === 'email_verification_required' &&
            typeof window !== 'undefined' &&
            !window.location.pathname.startsWith('/verify-email') &&
            // Webinar registration is open to anyone: background learner calls must not pull an unverified account off it.
            !isWebinarsPath(window.location.pathname)
          ) {
            const params = new URLSearchParams();
            const storedEmail = loadStoredSession()?.currentUser?.email;
            if (storedEmail) {
              params.set('email', storedEmail);
            }
            const nextPath = `${window.location.pathname}${window.location.search}`;
            if (nextPath && nextPath !== '/verify-email') {
              params.set('next', nextPath);
            }
            const query = params.toString();
            navigateAuthOnce(query ? `/verify-email?${query}` : '/verify-email', false);
          }
        } catch (err) {
          if (response.status === 401) {
            code = 'not_authenticated';
          } else if (response.status === 403) {
            code = 'forbidden';
          }
          // Body wasn't JSON (e.g. backend returned an HTML error page). This
          // isn't actionable for the user and we still surface the status code
          // via the thrown ApiError; demote to debug so it doesn't spam the
          // console in production.
          if (process.env.NODE_ENV === 'development') {
            console.debug('[API] Non-JSON error response body:', err);
          }
          retryable = isRetryable(response.status);
        }

        const apiError = new ApiError(response.status, code, message, retryable, fieldErrors);

        // Retry on 5xx/408/429, but not on 4xx client errors. Exception: a 429 on a
        // write is the server shedding load; replaying the write only adds to it, so
        // it fails now (a user-initiated retry is still fine: apiError.retryable is unchanged).
        const retryOnThisAttempt = retryable
          && attempt < maxRetries
          && !(response.status === 429 && isWriteMethod(init?.method));
        if (retryOnThisAttempt) {
          const retryAfterMs = readRetryAfterMs(response);
          // The server asked for a longer pause than we are willing to sit through.
          if (retryAfterMs !== null && retryAfterMs > MAX_RETRY_AFTER_MS) {
            throw apiError;
          }
          lastError = apiError;
          await sleep(Math.max(retryDelayWithJitter(RETRY_DELAYS[attempt]), retryAfterMs ?? 0));
          continue;
        }

        throw apiError;
      }

      if (response.status === 204) {
        return undefined as T;
      }

      // Some endpoints legitimately return 200 with an empty body (e.g. the
      // expert private-speaking profile returns Results.Ok(null), which
      // ASP.NET writes as no content). Treat that as undefined instead of
      // failing JSON parsing and burning the retry budget on a phantom
      // "network error".
      const text = await response.text();
      if (!text) {
        return undefined as T;
      }
      return JSON.parse(text) as T;
    } catch (err) {
      if (err instanceof ApiError) {
        throw err;
      }

      if (err instanceof DOMException && err.name === 'AbortError') {
        const timeoutError = new ApiError(408, 'request_timeout', 'The request timed out. Please try again.', true);
        lastError = timeoutError;
        if (attempt < maxRetries) {
          await sleep(retryDelayWithJitter(RETRY_DELAYS[attempt]));
          continue;
        }
        throw timeoutError;
      }

      // Network errors (TypeError from fetch) are retryable
      lastError = err instanceof Error ? err : new Error(String(err));
      if (attempt < maxRetries) {
        await sleep(retryDelayWithJitter(RETRY_DELAYS[attempt]));
        continue;
      }
      throw new ApiError(0, 'network_error', 'Unable to connect to the server. Please check your internet connection.', true);
    }
  }

  throw lastError ?? new Error('Request failed');
}

export async function apiBlobRequest(path: string, init?: RequestInit, options?: { timeoutMs?: number }): Promise<Blob> {
  const response = await fetchWithTimeout(resolveApiUrl(path), {
    ...init,
    credentials: init?.credentials ?? 'include',
    headers: await getHeaders(path, init?.headers),
  });

  if (!response.ok) {
    let code = response.status === 401 ? 'not_authenticated' : response.status === 403 ? 'forbidden' : 'unknown_error';
    let message = `Request failed: ${response.status}`;
    try {
      const error = await response.json();
      code = error.code ?? code;
      message = error.message ?? error.title ?? message;
    } catch {
      // Binary endpoints often return non-JSON error bodies; status/code still carry the failure.
    }
    throw new ApiError(response.status, code, message, isRetryable(response.status));
  }

  return response.blob();
}
