'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { fetchAuthorizedObjectUrl } from '@/lib/api';
import { getWritingPaperAttempt, writingPaperPageContentPath } from '@/lib/writing/paper-api';
import type { WritingPaperAttempt } from '@/lib/writing/paper-types';

/** The two Writing submission formats the learner can pick. */
export type WritingFormat = 'computer' | 'paper';

const FORMAT_STORAGE_KEY = 'oet.writing.format';

function asFormat(value: string | null | undefined): WritingFormat | null {
  return value === 'paper' || value === 'computer' ? value : null;
}

/** The last format the learner picked on this device (a convenience, never required). */
export function readStoredWritingFormat(): WritingFormat | null {
  try {
    return asFormat(window.localStorage.getItem(FORMAT_STORAGE_KEY));
  } catch {
    return null;
  }
}

export function storeWritingFormat(format: WritingFormat) {
  try {
    window.localStorage.setItem(FORMAT_STORAGE_KEY, format);
  } catch {
    /* private window or blocked storage: the choice just is not remembered */
  }
}

/** `?format=paper|computer` from the address bar (read without useSearchParams, so no Suspense boundary is needed). */
export function readUrlWritingFormat(): WritingFormat | null {
  try {
    return asFormat(new URLSearchParams(window.location.search).get('format'));
  } catch {
    return null;
  }
}

/** Mirrors the choice into `?format=` without adding a history entry. */
export function writeUrlWritingFormat(format: WritingFormat) {
  try {
    const url = new URL(window.location.href);
    url.searchParams.set('format', format);
    window.history.replaceState(window.history.state, '', url.toString());
  } catch {
    /* the URL is a convenience only */
  }
}

/** The format to start with: the URL wins, then this device's last choice, then Computer-Based. */
export function resolveInitialWritingFormat(): WritingFormat {
  return readUrlWritingFormat() ?? readStoredWritingFormat() ?? 'computer';
}

/** mm:ss for a number of seconds (never negative). */
export function formatPaperClock(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds));
  return `${String(Math.floor(safe / 60)).padStart(2, '0')}:${String(safe % 60).padStart(2, '0')}`;
}

/** A failure that means "no connection / timeout" rather than a refusal from the server. */
export function isPaperNetworkError(err: unknown): boolean {
  const { status, code } = (err ?? {}) as { status?: number; code?: string };
  return status === 0 || status === 408 || code === 'network_error' || code === 'request_timeout';
}

/** Where the learner continues an attempt that is not finished: the upload/desk page or the status page. */
export function paperAttemptHref(attempt: Pick<WritingPaperAttempt, 'id' | 'state'>): string {
  const id = encodeURIComponent(attempt.id);
  switch (attempt.state) {
    case 'reading':
    case 'writing':
    case 'upload':
    case 'late_upload':
    case 'needs_reupload':
      return `/writing/paper/attempt/${id}`;
    default:
      return `/writing/paper/status/${id}`;
  }
}

/** A server or app build from before 13 Nov 2026 may still send these states; they mean the same as `handwriting_review`. */
const LEGACY_REVIEW_STATES: ReadonlySet<string> = new Set(['verification_needed', 'check_transcript']);

function normalisePaperAttempt(attempt: WritingPaperAttempt): WritingPaperAttempt {
  return LEGACY_REVIEW_STATES.has(attempt.state) ? { ...attempt, state: 'handwriting_review' } : attempt;
}

/**
 * The attempt as the server sees it, kept fresh by polling. A refresh, a second device or a
 * reconnect all read the same clock: this hook never derives time on its own.
 */
export function usePaperAttempt(attemptId: string, intervalMs: number | null) {
  const [attempt, setAttempt] = useState<WritingPaperAttempt | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [loading, setLoading] = useState(true);
  const inFlight = useRef(false);

  const refresh = useCallback(async () => {
    if (!attemptId || inFlight.current) return null;
    inFlight.current = true;
    try {
      const next = normalisePaperAttempt(await getWritingPaperAttempt(attemptId));
      setAttempt(next);
      setError(null);
      return next;
    } catch (err) {
      setError(err);
      return null;
    } finally {
      inFlight.current = false;
      setLoading(false);
    }
  }, [attemptId]);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  useEffect(() => {
    if (!intervalMs) return;
    const timer = window.setInterval(() => void refresh(), intervalMs);
    const onVisible = () => {
      if (document.visibilityState === 'visible') void refresh();
    };
    const onOnline = () => void refresh();
    document.addEventListener('visibilitychange', onVisible);
    window.addEventListener('online', onOnline);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', onVisible);
      window.removeEventListener('online', onOnline);
    };
  }, [intervalMs, refresh]);

  return { attempt, setAttempt, error, loading, refresh };
}

/**
 * Local deadlines (epoch ms) for the three windows, re-anchored every time a fresh attempt
 * arrives from the server: deadline = now + the server's remaining seconds.
 */
export function usePaperDeadlines(attempt: WritingPaperAttempt | null) {
  const [deadlines, setDeadlines] = useState<{ readingMs: number; writingMs: number; uploadMs: number } | null>(null);
  // Re-anchor only on a fresh server read (new serverNow), never on a local copy of the attempt (a page edit would
  // otherwise restore the old remaining seconds and move the clock).
  const serverNow = attempt?.serverNow ?? null;
  useEffect(() => {
    if (!attempt) return;
    const now = Date.now();
    setDeadlines({
      readingMs: now + attempt.readingSecondsRemaining * 1000,
      writingMs: now + attempt.writingSecondsRemaining * 1000,
      uploadMs: now + attempt.uploadSecondsRemaining * 1000,
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- intentional: depends on the server read time only
  }, [serverNow]);
  return deadlines;
}

/** The original image of one uploaded page as an authorised object URL, revoked when it changes or unmounts. */
export function usePaperPageUrl(attemptId: string, pageId: string | null) {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    if (!attemptId || !pageId) {
      setUrl(null);
      return;
    }
    let cancelled = false;
    let created: string | null = null;
    setUrl(null);
    setFailed(false);
    fetchAuthorizedObjectUrl(writingPaperPageContentPath(attemptId, pageId))
      .then((objectUrl) => {
        if (cancelled) {
          URL.revokeObjectURL(objectUrl);
          return;
        }
        created = objectUrl;
        setUrl(objectUrl);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [attemptId, pageId]);

  return { url, failed };
}
