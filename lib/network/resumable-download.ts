/**
 * Resumable, stall-aware authenticated download.
 *
 * The ordinary fetch + response.blob() path has no timeout after the response
 * headers arrive and cannot resume a connection that dies mid-body. On a slow
 * or unstable Wi-Fi link that leaves Listening audio at 00:00 and Reading
 * papers on "Loading document..." forever. This helper reads the body in a
 * loop with an idle timeout, remembers the confirmed bytes and re-requests the
 * remainder with Range + If-Range until the complete object is assembled.
 */

export interface ResumableDownloadProgress {
  receivedBytes: number;
  totalBytes: number | null;
  attempt: number;
  maxAttempts: number;
}

export interface ResumableDownloadOptions {
  /** Supplies fresh auth/device headers for every attempt (token refresh safe). */
  getHeaders?: () => Promise<HeadersInit> | HeadersInit;
  signal?: AbortSignal;
  /** Maximum silence between body chunks before that attempt is aborted. */
  idleTimeoutMs?: number;
  /** Maximum wait for response headers. */
  headerTimeoutMs?: number;
  maxAttempts?: number;
  onProgress?: (progress: ResumableDownloadProgress) => void;
}

export class ResumableDownloadError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly retryable: boolean,
  ) {
    super(message);
    this.name = 'ResumableDownloadError';
  }
}

const DEFAULT_IDLE_TIMEOUT_MS = 20_000;
const DEFAULT_HEADER_TIMEOUT_MS = 20_000;
const DEFAULT_MAX_ATTEMPTS = 6;
const RETRY_DELAYS_MS = [500, 1_000, 2_000, 4_000, 8_000, 8_000];
const RANGE_ACCEPTED_STATUSES = new Set([206]);

function abortError(reason?: unknown): DOMException {
  if (reason instanceof DOMException && reason.name === 'AbortError') return reason;
  return new DOMException('The download was aborted.', 'AbortError');
}

function isRetryableStatus(status: number): boolean {
  return status >= 500 || status === 408 || status === 429 || status === 425;
}

function delayWithJitter(baseMs: number): number {
  return Math.round(baseMs * (0.5 + Math.random() * 0.5));
}

function retryAfterMs(response: Response): number | null {
  const raw = response.headers.get('retry-after')?.trim();
  if (!raw) return null;
  if (/^\d+$/.test(raw)) return Math.min(Number(raw) * 1000, 10_000);
  const at = Date.parse(raw);
  return Number.isNaN(at) ? null : Math.min(Math.max(0, at - Date.now()), 10_000);
}

function abortableDelay(ms: number, signal?: AbortSignal): Promise<void> {
  if (!signal) return new Promise((resolve) => setTimeout(resolve, ms));
  if (signal.aborted) return Promise.reject(abortError(signal.reason));
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      signal.removeEventListener('abort', onAbort);
      resolve();
    }, ms);
    const onAbort = () => {
      clearTimeout(timer);
      reject(abortError(signal.reason));
    };
    signal.addEventListener('abort', onAbort, { once: true });
  });
}

interface ContentRange {
  start: number;
  end: number;
  total: number | null;
}

function parseContentRange(value: string | null): ContentRange | null {
  if (!value) return null;
  const match = /^bytes\s+(\d+)-(\d+)\/(\d+|\*)$/i.exec(value.trim());
  if (!match) return null;
  const start = Number(match[1]);
  const end = Number(match[2]);
  const total = match[3] === '*' ? null : Number(match[3]);
  if (!Number.isFinite(start) || !Number.isFinite(end) || end < start) return null;
  if (total !== null && (!Number.isFinite(total) || total <= end)) return null;
  return { start, end, total };
}

async function readError(response: Response): Promise<ResumableDownloadError> {
  let message = response.status === 403
    ? 'You do not have access to this file.'
    : response.status === 404
      ? 'This file is not available right now.'
      : 'We could not load that file. Please try again.';
  try {
    const body = await response.json() as { message?: unknown; title?: unknown };
    if (typeof body.message === 'string' && body.message.trim()) message = body.message;
    else if (typeof body.title === 'string' && body.title.trim()) message = body.title;
  } catch {
    // Non-JSON error responses keep the safe status-based message.
  }
  return new ResumableDownloadError(message, response.status, isRetryableStatus(response.status));
}

export async function fetchResumableBlob(
  url: string,
  options: ResumableDownloadOptions = {},
): Promise<Blob> {
  const idleTimeoutMs = Math.max(1_000, options.idleTimeoutMs ?? DEFAULT_IDLE_TIMEOUT_MS);
  const headerTimeoutMs = Math.max(1_000, options.headerTimeoutMs ?? DEFAULT_HEADER_TIMEOUT_MS);
  const maxAttempts = Math.max(1, Math.min(12, Math.floor(options.maxAttempts ?? DEFAULT_MAX_ATTEMPTS)));
  const externalSignal = options.signal;

  let chunks: Uint8Array[] = [];
  let received = 0;
  let total: number | null = null;
  let etag: string | null = null;
  let contentType = 'application/octet-stream';
  let rangeCapable = true;
  let lastError: Error | null = null;

  for (let attempt = 1; attempt <= maxAttempts; attempt += 1) {
    if (externalSignal?.aborted) throw abortError(externalSignal.reason);

    const controller = new AbortController();
    const onExternalAbort = () => controller.abort(externalSignal?.reason);
    externalSignal?.addEventListener('abort', onExternalAbort, { once: true });

    let timedOut = false;
    let headerTimer: ReturnType<typeof setTimeout> | null = setTimeout(() => {
      timedOut = true;
      controller.abort();
    }, headerTimeoutMs);

    try {
      const baseHeaders = options.getHeaders ? await options.getHeaders() : undefined;
      const headers = new Headers(baseHeaders);
      headers.set('Accept', 'application/octet-stream, */*');
      const wantsRange = rangeCapable && received > 0;
      if (wantsRange) {
        headers.set('Range', `bytes=${received}-`);
        if (etag && !etag.startsWith('W/')) headers.set('If-Range', etag);
      } else {
        headers.delete('Range');
        headers.delete('If-Range');
      }

      let response: Response;
      try {
        response = await fetch(url, {
          method: 'GET',
          headers,
          cache: 'no-store',
          signal: controller.signal,
        });
      } finally {
        if (headerTimer) {
          clearTimeout(headerTimer);
          headerTimer = null;
        }
      }

      if (response.status === 416 && total !== null && received === total) {
        return new Blob(chunks as unknown as BlobPart[], { type: contentType });
      }

      if (!response.ok) {
        const error = await readError(response);
        // A server without Range support may answer 416 when we asked for a
        // continuation past the real end; restart cleanly if bytes remain unknown.
        if (response.status === 416 && rangeCapable) {
          chunks = [];
          received = 0;
          total = null;
          etag = null;
          rangeCapable = false;
          lastError = error;
          continue;
        }
        if (!error.retryable) throw error;
        lastError = error;
        const waitMs = retryAfterMs(response) ?? delayWithJitter(RETRY_DELAYS_MS[Math.min(attempt - 1, RETRY_DELAYS_MS.length - 1)]);
        await abortableDelay(waitMs, externalSignal);
        continue;
      }

      const responseType = response.headers.get('content-type');
      const responseEtag = response.headers.get('etag');
      const contentLength = response.headers.get('content-length');
      const contentEncoding = response.headers.get('content-encoding');
      const isPartial = RANGE_ACCEPTED_STATUSES.has(response.status);

      if (isPartial) {
        const range = parseContentRange(response.headers.get('content-range'));
        if (!range || range.start !== received || (total !== null && range.total !== null && range.total !== total)) {
          // The server resumed at a different offset or a different object;
          // discard the partial assembly and start over on the next attempt.
          chunks = [];
          received = 0;
          total = range?.total ?? null;
          etag = responseEtag;
          lastError = new Error('The file changed while it was downloading.');
          await abortableDelay(delayWithJitter(500), externalSignal);
          continue;
        }
        if (range.total !== null) total = range.total;
        if (responseEtag) etag = responseEtag;
      } else {
        // Full response: any earlier partial bytes belong to a different transfer.
        chunks = [];
        received = 0;
        total = contentEncoding && contentEncoding !== 'identity'
          ? null
          : contentLength && /^\d+$/.test(contentLength) ? Number(contentLength) : null;
        etag = responseEtag;
        contentType = responseType || contentType;
        // A response without Content-Length cannot verify completeness; stream
        // it once and do not attempt Range continuation against it.
        rangeCapable = Boolean(contentLength || responseEtag);
      }

      if (!response.body) {
        const blob = await response.blob();
        return blob;
      }

      const reader = response.body.getReader();
      let streamEnded = false;
      while (true) {
        let idleTimer: ReturnType<typeof setTimeout> | null = null;
        const read = await Promise.race([
          reader.read(),
          new Promise<never>((_, reject) => {
            idleTimer = setTimeout(() => {
              timedOut = true;
              controller.abort();
              reject(new Error('The download stalled.'));
            }, idleTimeoutMs);
          }),
        ]).finally(() => {
          if (idleTimer) clearTimeout(idleTimer);
        });

        if (read.done) {
          streamEnded = true;
          break;
        }
        const value = read.value;
        if (value?.byteLength) {
          chunks.push(value);
          received += value.byteLength;
          options.onProgress?.({
            receivedBytes: received,
            totalBytes: total,
            attempt,
            maxAttempts,
          });
        }
      }

      if (streamEnded) {
        if (total !== null && received < total) {
          lastError = new Error('The download ended before the whole file arrived.');
          // Keep chunks and continue from the confirmed byte offset.
          const waitMs = delayWithJitter(RETRY_DELAYS_MS[Math.min(attempt - 1, RETRY_DELAYS_MS.length - 1)]);
          await abortableDelay(waitMs, externalSignal);
          continue;
        }
        return new Blob(chunks as unknown as BlobPart[], { type: contentType });
      }
    } catch (error) {
      if (externalSignal?.aborted || (!timedOut && error instanceof DOMException && error.name === 'AbortError')) {
        throw abortError(externalSignal?.reason ?? error);
      }
      if (error instanceof ResumableDownloadError && !error.retryable) throw error;

      const normalized = error instanceof Error ? error : new Error(String(error));
      lastError = timedOut
        ? new Error('The download stalled before the file finished loading.')
        : normalized;

      // If the server told us it cannot do ranges, fall back to a clean full
      // transfer rather than asking for a continuation it will keep refusing.
      if (!rangeCapable) {
        chunks = [];
        received = 0;
        total = null;
        etag = null;
      }

      if (attempt < maxAttempts) {
        const waitMs = delayWithJitter(RETRY_DELAYS_MS[Math.min(attempt - 1, RETRY_DELAYS_MS.length - 1)]);
        await abortableDelay(waitMs, externalSignal);
        continue;
      }
      throw lastError;
    } finally {
      if (headerTimer) clearTimeout(headerTimer);
      externalSignal?.removeEventListener('abort', onExternalAbort);
    }
  }

  throw lastError ?? new ResumableDownloadError('We could not load that file. Please try again.', 0, true);
}
