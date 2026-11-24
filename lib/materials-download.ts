/**
 * Course Materials download manager (owner brief 23 Nov 2026).
 *
 * Why this exists: production logs showed the server delivering every byte of the files that "failed", so the failure was the
 * old client save step (whole file into memory, then base64 across the app bridge; folders zipped in browser memory). This
 * module replaces it with real, measurable transfers:
 *
 *  - Every download starts from a short-lived signed link minted by the API after the entitlement check.
 *  - Folders are prepared as a ZIP on the server first ("preparing" is its own observable state with a file counter).
 *  - Phone / tablet app: the operating system downloads the file straight to disk with byte progress (no JS memory).
 *  - Web browser: files up to the admin-set limit download inside the page with real bytes / speed / time left and resume with
 *    HTTP Range + ETag after an interruption; anything bigger (and any big ZIP) is handed to the browser's own download manager,
 *    which streams to disk and resumes by itself.
 *
 * The raw `fetch` of the byte stream is the documented exception to "HTTP goes through apiClient" (raw streaming transfer);
 * every API call (ticket, archive) still goes through apiClient.
 */
import { apiClient, isApiError } from '@/lib/api';
import { resolveApiUrl } from '@/lib/api/client';
import { isNativeDownloadPlatform } from '@/lib/mobile/file-download';
import { getAppRuntimeKind } from '@/lib/runtime-signals';

// ── Public types ─────────────────────────────────────────────────────────────

export type DownloadPhase =
  | 'idle'
  | 'queued'
  | 'preparing'
  | 'downloading'
  | 'interrupted'
  | 'handed_off'
  | 'completed'
  | 'failed';

export interface DownloadFailure {
  code: string;
  message: string;
  retryable: boolean;
  /** The raw device or network error behind an unrecognised failure, shown small so a screenshot names the real cause. */
  detail?: string;
}

export interface PrepareProgress {
  doneFiles: number;
  totalFiles: number;
  doneBytes: number;
  totalBytes: number;
  waiting: boolean;
}

export interface DownloadState {
  phase: DownloadPhase;
  fileName: string;
  receivedBytes: number;
  totalBytes: number | null;
  percent: number | null;
  bytesPerSecond: number | null;
  etaSeconds: number | null;
  prepare: PrepareProgress | null;
  /** A calm line that explains where the file is going or what just happened. */
  notice: string | null;
  failure: DownloadFailure | null;
  /** Address the learner can tap to hand the transfer to the browser when the in-app route cannot finish. */
  fallbackUrl: string | null;
  /** In-page resume attempt currently running (1-based), or 0. */
  attempt: number;
  /** Phone / tablet app only: where the finished file sits, so the Save / Share sheet can be opened again without downloading twice. */
  savedUri: string | null;
}

export type DownloadRequest =
  | { kind: 'file'; fileId: string; fileName: string; sizeBytes: number | null }
  | { kind: 'folder'; folderId: string; fileName: string; sizeBytes: number | null };

export const IDLE_DOWNLOAD: DownloadState = {
  phase: 'idle',
  fileName: '',
  receivedBytes: 0,
  totalBytes: null,
  percent: null,
  bytesPerSecond: null,
  etaSeconds: null,
  prepare: null,
  notice: null,
  failure: null,
  fallbackUrl: null,
  attempt: 0,
  savedUri: null,
};

// ── Server contracts ─────────────────────────────────────────────────────────

interface DownloadTicket {
  ticket: string;
  expiresAt: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  etag: string;
  url: string;
  directUrl: string;
  resumable: boolean;
  inPageMaxBytes: number;
}

interface ArchiveStatus {
  archiveId: string;
  state: 'queued' | 'preparing' | 'ready' | 'failed';
  folderName: string;
  totalFiles: number;
  doneFiles: number;
  totalBytes: number;
  doneBytes: number;
  archiveBytes: number;
  skippedFiles: number;
  errorCode: string | null;
  error: string | null;
  expiresAt: string | null;
  download: DownloadTicket | null;
}

// ── Formatting (pure) ────────────────────────────────────────────────────────

export function formatTransferBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B';
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(0)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}

export function formatTransferSpeed(bytesPerSecond: number | null): string | null {
  if (bytesPerSecond === null || !Number.isFinite(bytesPerSecond) || bytesPerSecond <= 0) return null;
  return `${formatTransferBytes(bytesPerSecond)}/s`;
}

export function formatEta(seconds: number | null): string | null {
  if (seconds === null || !Number.isFinite(seconds) || seconds < 0) return null;
  const s = Math.round(seconds);
  if (s < 5) return 'a few seconds left';
  if (s < 60) return `about ${s} sec left`;
  const m = Math.floor(s / 60);
  const rest = s % 60;
  if (m < 60) return `about ${m} min${rest >= 10 ? ` ${rest} sec` : ''} left`;
  const h = Math.floor(m / 60);
  return `about ${h} h ${m % 60} min left`;
}

/** Rolling-average speed over the last few seconds, so the figure is steady but follows real changes. */
export class SpeedMeter {
  private samples: Array<{ t: number; bytes: number }> = [];

  add(bytes: number, now: number = Date.now()): void {
    this.samples.push({ t: now, bytes });
    while (this.samples.length > 2 && now - this.samples[0].t > 8000) this.samples.shift();
  }

  reset(): void {
    this.samples = [];
  }

  bytesPerSecond(): number | null {
    if (this.samples.length < 2) return null;
    const first = this.samples[0];
    const last = this.samples[this.samples.length - 1];
    const seconds = (last.t - first.t) / 1000;
    if (seconds < 0.5) return null;
    return Math.max(0, (last.bytes - first.bytes) / seconds);
  }
}

export function etaSeconds(total: number | null, received: number, bytesPerSecond: number | null): number | null {
  if (total === null || total <= 0 || bytesPerSecond === null || bytesPerSecond <= 0) return null;
  return Math.max(0, (total - received) / bytesPerSecond);
}

/** Plain wording for the reason a browser was sent back to Course Materials by the download link. */
export function describeDownloadErrorCode(code: string | null): string | null {
  switch (code) {
    case 'ticket_expired':
      return 'That download link had expired. Tap Download again to start a fresh one.';
    case 'ticket_invalid':
      return 'That download link was not valid. Tap Download again to start a fresh one.';
    case 'archive_not_found':
      return 'That folder download had expired. Tap the folder download button again to prepare it.';
    case 'file_unavailable':
      return 'That file is temporarily unavailable on our server. Please try again later or contact support.';
    default:
      return code ? 'That download could not start. Please try again.' : null;
  }
}

// ── Errors ───────────────────────────────────────────────────────────────────

class DownloadError extends Error {
  code: string;
  retryable: boolean;

  constructor(code: string, message: string, retryable = true) {
    super(message);
    this.name = 'DownloadError';
    this.code = code;
    this.retryable = retryable;
  }
}

const SERVER_MESSAGE_CODES = new Set(['material_not_available', 'file_unavailable', 'archive_not_found']);

function abortError(): DOMException {
  return new DOMException('The download was cancelled.', 'AbortError');
}

function isAbort(error: unknown): boolean {
  return error instanceof DOMException && error.name === 'AbortError';
}

/** The message of an Error, a plain `{ message }` object (how the native plugins reject) or a string. */
function errorText(error: unknown): string {
  if (error instanceof Error) return error.message || error.name;
  if (typeof error === 'string') return error;
  if (error && typeof error === 'object' && 'message' in error) return String((error as { message: unknown }).message);
  return '';
}

function looksOffline(error: unknown): boolean {
  if (typeof navigator !== 'undefined' && navigator.onLine === false) return true;
  return error instanceof TypeError && /fetch|network|load failed|failed to load/i.test(error.message);
}

function looksOutOfSpace(error: unknown): boolean {
  if (error instanceof DOMException && error.name === 'QuotaExceededError') return true;
  const text = errorText(error);
  return /ENOSPC|no space|not enough (storage|space)|disk full|insufficient storage|quota/i.test(text);
}

function looksOutOfMemory(error: unknown): boolean {
  if (error instanceof RangeError) return true;
  const text = errorText(error);
  return /allocation failed|out of memory|array buffer/i.test(text);
}

export function toDownloadFailure(error: unknown): DownloadFailure {
  if (error instanceof DownloadError) return { code: error.code, message: error.message, retryable: error.retryable };

  if (isApiError(error)) {
    if (error.status === 401 || error.status === 403) {
      return { code: 'session_expired', message: 'Your session has expired. Sign in again, then tap Retry.', retryable: true };
    }
    return {
      code: error.code || 'request_failed',
      message: SERVER_MESSAGE_CODES.has(error.code) ? error.message : error.userMessage || error.message,
      retryable: error.retryable,
    };
  }

  if (looksOutOfSpace(error)) {
    return {
      code: 'no_space',
      message: 'There is not enough free space on this device. Free up some space, then tap Retry.',
      retryable: true,
    };
  }

  if (looksOffline(error)) {
    return { code: 'offline', message: 'You are offline. Reconnect to the internet, then tap Retry.', retryable: true };
  }

  return {
    code: 'unknown',
    message: 'The download could not be completed on this device. Tap Retry, or download it in your browser instead.',
    retryable: true,
    detail: describeRawError(error),
  };
}

/** The raw error text for the small "Details" line and the failure report: a signed download link is never part of it. */
export function describeRawError(error: unknown): string {
  return errorText(error).replace(/https?:\/\/\S+/gi, '[link]').replace(/\s+/g, ' ').trim().slice(0, 200);
}

/**
 * A file name every phone file system and the share sheet accept. The server only trims a title, and two real titles carry `#` or
 * `+`; a `%`, `#` or `?` in a path is read as part of a URL by the native file plugins, so it is replaced like a path separator.
 */
export function toSafeFileName(name: string): string {
  const cleaned = name
    .replace(/[\u0000-\u001f\u007f/\\:*?"<>|#%]+/g, '-')
    .replace(/\s+/g, ' ')
    .replace(/^[.\s-]+/, '')
    .trim();
  if (cleaned.length === 0) return 'download';
  if (cleaned.length <= 120) return cleaned;
  const dot = cleaned.lastIndexOf('.');
  const extension = dot > 0 && cleaned.length - dot <= 8 ? cleaned.slice(dot) : '';
  return `${cleaned.slice(0, 120 - extension.length).trimEnd()}${extension}`;
}

// ── Helpers ──────────────────────────────────────────────────────────────────

function delay(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal.aborted) {
      reject(abortError());
      return;
    }
    const onAbort = () => {
      clearTimeout(timer);
      reject(abortError());
    };
    const timer = setTimeout(() => {
      signal.removeEventListener('abort', onAbort);
      resolve();
    }, ms);
    signal.addEventListener('abort', onAbort, { once: true });
  });
}

/** Resolves when the browser reports it is online again, or after `maxMs`, whichever comes first. */
function waitForOnline(signal: AbortSignal, maxMs: number): Promise<void> {
  if (typeof window === 'undefined' || navigator.onLine !== false) return Promise.resolve();
  return new Promise((resolve, reject) => {
    if (signal.aborted) {
      reject(abortError());
      return;
    }
    const finish = () => {
      clearTimeout(timer);
      window.removeEventListener('online', finish);
      signal.removeEventListener('abort', onAbort);
      resolve();
    };
    const onAbort = () => {
      clearTimeout(timer);
      window.removeEventListener('online', finish);
      reject(abortError());
    };
    const timer = setTimeout(finish, maxMs);
    window.addEventListener('online', finish, { once: true });
    signal.addEventListener('abort', onAbort, { once: true });
  });
}

function absoluteDirectUrl(ticket: DownloadTicket): string {
  if (/^https?:\/\//i.test(ticket.directUrl)) return ticket.directUrl;
  return new URL(resolveApiUrl(ticket.url), window.location.origin).toString();
}

function saveBlobInBrowser(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  // Revoked late: Safari can still be reading the blob right after the click.
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

async function readServerError(response: Response): Promise<{ code: string; message: string }> {
  try {
    const body = (await response.json()) as { code?: string; message?: string };
    return { code: body.code ?? `http_${response.status}`, message: body.message ?? '' };
  } catch {
    return { code: `http_${response.status}`, message: '' };
  }
}

// ── Tickets and archives (through apiClient) ─────────────────────────────────

async function mintFileTicket(fileId: string): Promise<DownloadTicket> {
  return apiClient.post<DownloadTicket>(`/v1/materials/files/${encodeURIComponent(fileId)}/download-ticket`);
}

type Emit = (patch: Partial<DownloadState>) => void;

interface Context {
  emit: Emit;
  signal: AbortSignal;
  refreshTicket: () => Promise<DownloadTicket>;
}

async function prepareArchive(
  request: Extract<DownloadRequest, { kind: 'folder' }>,
  ctx: { emit: Emit; signal: AbortSignal },
): Promise<{ ticket: DownloadTicket; archiveId: string }> {
  let status = await apiClient.post<ArchiveStatus>(`/v1/materials/folders/${encodeURIComponent(request.folderId)}/archive`);
  let restarts = 0;
  const giveUpAt = Date.now() + 30 * 60_000;

  for (;;) {
    if (ctx.signal.aborted) throw abortError();
    if (Date.now() > giveUpAt) {
      throw new DownloadError('archive_timeout', 'Preparing this folder is taking far too long. Tap Retry, or download the files one by one.');
    }

    if (status.state === 'ready' && status.download) {
      ctx.emit({
        prepare: null,
        notice:
          status.skippedFiles > 0
            ? `${status.skippedFiles} file${status.skippedFiles === 1 ? '' : 's'} could not be read and ${status.skippedFiles === 1 ? 'is' : 'are'} listed in a note inside the ZIP.`
            : null,
      });
      return { ticket: status.download, archiveId: status.archiveId };
    }

    if (status.state === 'failed') {
      throw new DownloadError(
        status.errorCode ?? 'archive_failed',
        status.error ?? 'We could not prepare this folder. Please try again, or download the files one by one.',
        !['archive_too_large', 'archive_disabled', 'folder_empty'].includes(status.errorCode ?? ''),
      );
    }

    ctx.emit({
      phase: 'preparing',
      prepare: {
        doneFiles: status.doneFiles,
        totalFiles: status.totalFiles,
        doneBytes: status.doneBytes,
        totalBytes: status.totalBytes,
        waiting: status.state === 'queued',
      },
    });

    await delay(1500, ctx.signal);
    try {
      status = await apiClient.get<ArchiveStatus>(`/v1/materials/archives/${encodeURIComponent(status.archiveId)}`);
    } catch (error) {
      // The server lost it (expired or a restart): start it once more instead of leaving the learner on a spinner.
      if (isApiError(error) && error.status === 404 && restarts < 2) {
        restarts += 1;
        status = await apiClient.post<ArchiveStatus>(`/v1/materials/folders/${encodeURIComponent(request.folderId)}/archive`);
        continue;
      }
      throw error;
    }
  }
}

// ── Transfers ────────────────────────────────────────────────────────────────

export const MAX_IN_PAGE_ATTEMPTS = 6;

/** Download inside the page: real bytes, speed and time left; resumes with Range + ETag after an interruption. */
async function transferInPage(initial: DownloadTicket, ctx: Context): Promise<void> {
  const chunks: BlobPart[] = [];
  const meter = new SpeedMeter();
  let ticket = initial;
  let received = 0;
  let total: number | null = initial.sizeBytes > 0 ? initial.sizeBytes : null;
  let attempt = 0;
  let lastEmit = 0;

  const report = (force = false) => {
    const now = Date.now();
    if (!force && now - lastEmit < 250) return;
    lastEmit = now;
    meter.add(received, now);
    const speed = meter.bytesPerSecond();
    ctx.emit({
      phase: 'downloading',
      receivedBytes: received,
      totalBytes: total,
      percent: total ? Math.min(100, (received / total) * 100) : null,
      bytesPerSecond: speed,
      etaSeconds: etaSeconds(total, received, speed),
      attempt,
    });
  };

  report(true);

  for (;;) {
    if (ctx.signal.aborted) throw abortError();
    try {
      const headers: Record<string, string> = {};
      if (received > 0) {
        headers.Range = `bytes=${received}-`;
        headers['If-Range'] = ticket.etag;
      }

      const response = await fetch(resolveApiUrl(ticket.url), { headers, signal: ctx.signal, cache: 'no-store' });

      if (response.status === 401 || response.status === 403 || response.status === 410) {
        // The link expired mid-way: ask for a fresh one and carry on from the same byte.
        ticket = await ctx.refreshTicket();
        total = ticket.sizeBytes > 0 ? ticket.sizeBytes : total;
        attempt += 1;
        if (attempt > MAX_IN_PAGE_ATTEMPTS) throw new DownloadError('link_expired', 'The download link kept expiring. Tap Retry to start again.');
        continue;
      }

      if (response.status === 416) {
        // The file changed on the server since the first bytes were read: the old bytes are useless, start again from zero.
        chunks.length = 0;
        received = 0;
        meter.reset();
        attempt += 1;
        if (attempt > MAX_IN_PAGE_ATTEMPTS) throw new DownloadError('resume_mismatch', 'The file changed while it was downloading. Tap Retry to start again.');
        ctx.emit({ notice: 'The file changed on the server, so the download restarted from the beginning.' });
        continue;
      }

      if (!response.ok) {
        const server = await readServerError(response);
        throw new DownloadError(
          server.code,
          server.message || 'The server could not send this file. Tap Retry in a moment.',
          response.status >= 500 || response.status === 429,
        );
      }

      if (received > 0 && response.status !== 206) {
        // The server could not resume (or the file changed): restart from byte 0 and say so, never stitch mismatched bytes.
        chunks.length = 0;
        received = 0;
        meter.reset();
        ctx.emit({ notice: 'The connection could not resume, so the download restarted from the beginning.' });
      } else if (response.status === 206) {
        const range = /^bytes (\d+)-\d+\/(\d+|\*)$/.exec(response.headers.get('Content-Range') ?? '');
        if (!range || Number(range[1]) !== received) {
          chunks.length = 0;
          received = 0;
          meter.reset();
          throw new DownloadError('resume_mismatch', 'The download could not resume cleanly. Restarting.', true);
        }
        if (range[2] !== '*') total = Number(range[2]);
      }

      if (!response.body) {
        // Very old browser without streams: no live progress, still a complete save.
        const blob = await response.blob();
        chunks.push(blob);
        received += blob.size;
      } else {
        const reader = response.body.getReader();
        for (;;) {
          const { done, value } = await reader.read();
          if (done) break;
          chunks.push(value as BlobPart);
          received += value.byteLength;
          report();
        }
      }

      // The proxy drops Content-Length, so a stream that ends early looks like a clean finish: compare with the known size
      // and resume from the last byte instead of saving a truncated file.
      if (total !== null && received < total) {
        throw new DownloadError('short_read', 'The connection ended early.', true);
      }

      break;
    } catch (error) {
      if (isAbort(error) || ctx.signal.aborted) throw abortError();
      if (looksOutOfMemory(error)) throw error;
      if (error instanceof DownloadError && !error.retryable) throw error;
      if (isApiError(error) && !error.retryable) throw error;

      attempt += 1;
      if (attempt > MAX_IN_PAGE_ATTEMPTS) throw error;

      ctx.emit({
        phase: 'interrupted',
        attempt,
        notice: navigator.onLine === false
          ? 'You are offline. The download will continue where it stopped as soon as you reconnect.'
          : 'The connection dropped. Continuing from where it stopped.',
      });
      await waitForOnline(ctx.signal, 30_000);
      await delay(Math.min(1000 * 2 ** (attempt - 1), 15_000), ctx.signal);
      ctx.emit({ phase: 'downloading', notice: null });
    }
  }

  if (total !== null && received !== total) {
    throw new DownloadError('incomplete', 'The file arrived incomplete. Tap Retry to download it again.');
  }

  report(true);
  saveBlobInBrowser(new Blob(chunks, { type: ticket.contentType }), ticket.fileName);
  ctx.emit({
    phase: 'completed',
    receivedBytes: received,
    totalBytes: total ?? received,
    percent: 100,
    bytesPerSecond: null,
    etaSeconds: null,
    attempt: 0,
    notice: 'Saved to your browser’s download location (usually your Downloads folder).',
  });
}

/**
 * Hand the transfer to a real browser's download manager: it streams to disk, shows its own progress and resumes by itself.
 * `desktop_app`: the Windows / macOS app window cannot be relied on to save a file (the shell registers no download handler, and
 * wry then cancels in-window downloads on macOS), but its navigation guard opens any link outside the OET site in the computer's
 * default browser, so the signed link on the API address goes there.
 */
function handOffToBrowser(ticket: DownloadTicket, ctx: Context, reason: 'too_big' | 'desktop_app' = 'too_big'): void {
  const href = absoluteDirectUrl(ticket);
  const a = document.createElement('a');
  a.href = href;
  a.rel = 'noopener';
  a.style.display = 'none';
  document.body.appendChild(a);
  a.click();
  a.remove();

  const where =
    reason === 'desktop_app'
      ? `Your computer's web browser is saving ${ticket.fileName} straight to disk. `
      : `${formatTransferBytes(ticket.sizeBytes)} is too big to hold in the page, so your browser is saving ${ticket.fileName} straight to disk. `;
  ctx.emit({
    phase: 'handed_off',
    totalBytes: ticket.sizeBytes > 0 ? ticket.sizeBytes : null,
    fallbackUrl: href,
    notice:
      where +
      'Follow its progress in the browser’s downloads list (the download icon in Chrome, Edge and Firefox; the arrow in Safari). ' +
      'It resumes by itself if your connection drops.',
  });
}

/** True when this link would open in the app window itself (same site), which the desktop shell cannot turn into a saved file. */
function isSameSite(href: string): boolean {
  try {
    return new URL(href, window.location.origin).origin === window.location.origin;
  } catch {
    return true;
  }
}

const LAST_NATIVE_FILE_KEY = 'oet.materials.lastNativeFile';

/** Best effort: the previous download sits in the app's cache folder, so it is removed before the next one lands beside it. */
async function removePreviousNativeFile(deleteFile: (path: string) => Promise<unknown>, keep: string): Promise<void> {
  try {
    const previous = window.localStorage.getItem(LAST_NATIVE_FILE_KEY);
    window.localStorage.setItem(LAST_NATIVE_FILE_KEY, keep);
    if (previous && previous !== keep) await deleteFile(previous);
  } catch {
    // Nothing to clean up, or storage is unavailable: neither may stop a download.
  }
}

/** Opens the Save / Share sheet. A dismissed sheet is not an error; anything else is reported with its reason. */
async function openSaveSheet(uri: string, fileName: string): Promise<{ ok: boolean; notice: string }> {
  try {
    const { Share } = await import('@capacitor/share');
    await Share.share({ files: [uri], dialogTitle: `Save ${fileName}` });
    return { ok: true, notice: 'Downloaded. Choose where to keep it (Files, Drive, WhatsApp...) in the sheet that opened.' };
  } catch (error) {
    const reason = describeRawError(error);
    if (/cancel|dismiss/i.test(reason)) {
      return { ok: false, notice: 'Downloaded. Tap “Save or open again” whenever you want to choose where to keep it.' };
    }
    return {
      ok: false,
      notice: `Downloaded, but the Save sheet could not open${reason ? ` (${reason})` : ''}. Tap “Save or open again”, or use the browser download instead.`,
    };
  }
}

/** Phone / tablet app: opens the Save / Share sheet again for a file that is already on the device (no second download). */
export async function reshareSavedFile(uri: string, fileName: string): Promise<string> {
  try {
    const { Filesystem } = await import('@capacitor/filesystem');
    await Filesystem.stat({ path: uri });
  } catch {
    // Removed when a newer download took its place, or cleared by the system to free space.
    return 'This file is no longer on the device. Tap Download to get it again.';
  }
  return (await openSaveSheet(uri, fileName)).notice;
}

/** Phone / tablet app: the operating system streams the file to disk with byte progress, then offers Save / Share. */
async function transferNative(initial: DownloadTicket, ctx: Context): Promise<void> {
  const { Filesystem, Directory } = await import('@capacitor/filesystem');

  const ticket = initial;
  const url = absoluteDirectUrl(ticket);
  const safeName = toSafeFileName(ticket.fileName);
  // Straight into the cache root: the Android plugin ignores `recursive`, so a sub-folder that does not exist yet made every
  // download fail with "No such file or directory" a second after the connection opened.
  const path = safeName;
  const total = ticket.sizeBytes > 0 ? ticket.sizeBytes : null;
  const meter = new SpeedMeter();

  ctx.emit({ phase: 'downloading', totalBytes: total, receivedBytes: 0, percent: total ? 0 : null });
  await removePreviousNativeFile((previous) => Filesystem.deleteFile({ path: previous, directory: Directory.Cache }), path);

  const listener = await Filesystem.addListener('progress', (progress) => {
    if (progress.url !== url) return;
    const now = Date.now();
    meter.add(progress.bytes, now);
    const speed = meter.bytesPerSecond();
    const known = progress.contentLength > 0 ? progress.contentLength : total;
    ctx.emit({
      phase: 'downloading',
      receivedBytes: progress.bytes,
      totalBytes: known,
      percent: known ? Math.min(100, (progress.bytes / known) * 100) : null,
      bytesPerSecond: speed,
      etaSeconds: etaSeconds(known, progress.bytes, speed),
    });
  });

  try {
    if (ctx.signal.aborted) throw abortError();
    await Filesystem.downloadFile({ url, path, directory: Directory.Cache, progress: true });

    // The OS cannot be told to stop mid-transfer, but a learner who tapped Cancel must not get a Save sheet afterwards.
    if (ctx.signal.aborted) throw abortError();

    if (total !== null) {
      const stat = await Filesystem.stat({ path, directory: Directory.Cache });
      if (stat.size !== total) {
        throw new DownloadError('incomplete', 'The file arrived incomplete. Tap Retry to download it again.');
      }
    }

    const { uri } = await Filesystem.getUri({ path, directory: Directory.Cache });
    ctx.emit({
      phase: 'completed',
      fileName: safeName,
      percent: 100,
      receivedBytes: total ?? 0,
      totalBytes: total,
      bytesPerSecond: null,
      etaSeconds: null,
      savedUri: uri,
      notice: 'Downloaded. Opening the Save sheet so you can choose where to keep it…',
    });

    const sheet = await openSaveSheet(uri, safeName);
    ctx.emit({ notice: sheet.notice });
  } finally {
    await listener.remove();
  }
}

// ── Entry point ──────────────────────────────────────────────────────────────

/**
 * Runs one download to a terminal state, reporting every change through `emit`. It never rejects: failures become the
 * `failed` phase with a specific, actionable reason, and a cancel leaves the state to the caller.
 */
export async function runMaterialDownload(
  request: DownloadRequest,
  emit: Emit,
  signal: AbortSignal,
): Promise<'completed' | 'handed_off' | 'failed' | 'cancelled'> {
  emit({ ...IDLE_DOWNLOAD, phase: 'queued', fileName: request.fileName, totalBytes: request.sizeBytes });

  let archiveId: string | null = null;
  const refreshTicket = async (): Promise<DownloadTicket> => {
    if (request.kind === 'file') return mintFileTicket(request.fileId);
    const status = await apiClient.get<ArchiveStatus>(`/v1/materials/archives/${encodeURIComponent(archiveId ?? '')}`);
    if (status.state === 'ready' && status.download) return status.download;
    throw new DownloadError('archive_not_found', 'This folder download has expired. Tap Retry to prepare it again.');
  };

  const ctx: Context = { emit, signal, refreshTicket };

  try {
    let ticket: DownloadTicket;
    if (request.kind === 'file') {
      ticket = await mintFileTicket(request.fileId);
    } else {
      const prepared = await prepareArchive(request, { emit, signal });
      ticket = prepared.ticket;
      archiveId = prepared.archiveId;
    }

    emit({ fileName: ticket.fileName, totalBytes: ticket.sizeBytes > 0 ? ticket.sizeBytes : null, prepare: null });

    if (isNativeDownloadPlatform()) {
      await transferNative(ticket, ctx);
      return 'completed';
    }

    // Windows / macOS app: no in-window download (see handOffToBrowser), so the default browser takes the signed link, exactly as
    // it already does for every other link that leaves the OET site.
    if (getAppRuntimeKind() === 'desktop' && !isSameSite(absoluteDirectUrl(ticket))) {
      handOffToBrowser(ticket, ctx, 'desktop_app');
      return 'handed_off';
    }

    const fitsInPage = ticket.sizeBytes > 0 && ticket.sizeBytes <= ticket.inPageMaxBytes && typeof ReadableStream !== 'undefined';
    if (!fitsInPage) {
      handOffToBrowser(ticket, ctx);
      return 'handed_off';
    }

    try {
      await transferInPage(ticket, ctx);
      return 'completed';
    } catch (error) {
      if (!looksOutOfMemory(error)) throw error;
      // This device cannot hold the file in the page: let the browser's own download manager take it.
      const fresh = await refreshTicket();
      handOffToBrowser(fresh, ctx);
      return 'handed_off';
    }
  } catch (error) {
    if (isAbort(error) || signal.aborted) return 'cancelled';
    const failure = toDownloadFailure(error);
    let fallbackUrl: string | null = null;
    // A native or in-page failure still has one safe way out: the browser's own download manager.
    const canRefresh = request.kind === 'file' || archiveId !== null;
    if (canRefresh && failure.retryable && failure.code !== 'session_expired' && failure.code !== 'offline') {
      const fresh = await refreshTicket().catch(() => null);
      fallbackUrl = fresh ? absoluteDirectUrl(fresh) : null;
    }
    emit({
      phase: 'failed',
      failure,
      fallbackUrl,
      bytesPerSecond: null,
      etaSeconds: null,
      attempt: 0,
    });
    return 'failed';
  }
}
