'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import {
  fetchRecallProgress,
  fetchRecallResume,
  isApiError,
  resetRecallProgress,
  saveRecallStudyEvent,
  type RecallProgressOverview,
  type RecallSetProgress,
  type RecallStudyKind,
} from '@/lib/api';

/**
 * Listening Recalls "Resume Learning": the learner's saved places plus a
 * persistent save queue.
 *
 * The server is authoritative. This keeps the last confirmed copy per account
 * (shown offline and after a restart) and a queue of unsent saves per account:
 * every qualifying action is queued first, sent at once, and retried until the
 * server confirms it. Saves are idempotent server-side, so a repeat never counts
 * twice, and an old queued save cannot move a newer place back.
 */

export type RecallSyncState = 'idle' | 'saving' | 'saved' | 'offline';

interface PendingStudyEvent {
  id: string;
  termId: string;
  setCode: string | null;
  kind: RecallStudyKind;
  /** Device time of the action; sent as an age, so a wrong clock does not matter. */
  at: number;
  /** This device and its save counter: the server orders one device's saves by it. */
  deviceId: string;
  seq: number;
}

const RETRY_DELAYS_MS = [2_000, 5_000, 15_000, 30_000, 60_000];
// A malformed save can never succeed; everything else (offline, 401, 429, 5xx) is retried.
const PERMANENT_STATUSES = new Set([400, 422]);

const DEVICE_KEY = 'oet:recalls-progress:device';
const queueKey = (userId: string) => `oet:recalls-progress:queue:${userId}`;
const cacheKey = (userId: string) => `oet:recalls-progress:last:${userId}`;

function readJson<T>(key: string): T | null {
  try {
    const raw = window.localStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

function writeJson(key: string, value: unknown) {
  try {
    window.localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Storage full or blocked. Drop the stale copy so the in-memory one is read
    // (a stale queue would be sent again and again).
    try {
      window.localStorage.removeItem(key);
    } catch {
      // Storage is unavailable altogether; reads return nothing either.
    }
  }
}

function newId() {
  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
}

let memoryDevice: { id: string; seq: number } | null = null;

function nextDeviceStamp() {
  const current = readJson<{ id: string; seq: number }>(DEVICE_KEY) ?? memoryDevice ?? { id: newId(), seq: 0 };
  memoryDevice = { id: current.id, seq: current.seq + 1 };
  writeJson(DEVICE_KEY, memoryDevice);
  return { deviceId: memoryDevice.id, seq: memoryDevice.seq };
}

/** Apply one confirmed set summary; an answer older than what is shown never replaces it. */
function mergeSet(
  overview: RecallProgressOverview | null,
  incoming: RecallSetProgress,
  change?: { add?: string; remove?: string },
): RecallProgressOverview | null {
  if (!overview) return overview;
  return {
    ...overview,
    sets: overview.sets.map((set) => {
      if (set.setCode !== incoming.setCode) return set;
      const ids = new Set(incoming.studiedTermIds ?? set.studiedTermIds ?? []);
      if (change?.add) ids.add(change.add);
      if (change?.remove) ids.delete(change.remove);
      return { ...(incoming.version >= set.version ? incoming : set), studiedTermIds: [...ids] };
    }),
  };
}

function mergeOverview(
  current: RecallProgressOverview | null,
  fresh: RecallProgressOverview,
): RecallProgressOverview {
  return {
    ...fresh,
    sets: fresh.sets.map((set) => {
      const shown = current?.sets.find((candidate) => candidate.setCode === set.setCode);
      return shown && shown.version > set.version ? shown : set;
    }),
  };
}

export function useRecallProgress(userId: string | null) {
  const [overview, setOverview] = useState<RecallProgressOverview | null>(null);
  const [pending, setPending] = useState<PendingStudyEvent[]>([]);
  const [syncState, setSyncState] = useState<RecallSyncState>('idle');
  const overviewRef = useRef<RecallProgressOverview | null>(null);
  const memoryQueueRef = useRef<PendingStudyEvent[]>([]);
  // The signed-in learner while mounted. Work started for anyone else stops, so
  // one account's queued saves are never sent with another account's session.
  const activeUserRef = useRef<string | null>(null);
  const flushingRef = useRef<{ userId: string; promise: Promise<void> } | null>(null);
  const retryRef = useRef<{ timer: number | null; attempt: number }>({ timer: null, attempt: 0 });
  const flushLatestRef = useRef<() => Promise<void>>(() => Promise.resolve());

  const readQueue = useCallback((): PendingStudyEvent[] => {
    if (!userId) return [];
    return readJson<PendingStudyEvent[]>(queueKey(userId)) ?? memoryQueueRef.current;
  }, [userId]);

  const writeQueue = useCallback(
    (queue: PendingStudyEvent[]) => {
      if (!userId) return;
      memoryQueueRef.current = queue;
      writeJson(queueKey(userId), queue);
      setPending(queue);
    },
    [userId],
  );

  const commit = useCallback(
    (update: (current: RecallProgressOverview | null) => RecallProgressOverview | null) => {
      const next = update(overviewRef.current);
      overviewRef.current = next;
      setOverview(next);
      if (userId && next) writeJson(cacheKey(userId), next);
    },
    [userId],
  );

  const refresh = useCallback(async () => {
    if (!userId) return;
    const fresh = await fetchRecallProgress();
    if (activeUserRef.current !== userId) return;
    commit((current) => mergeOverview(current, fresh));
  }, [userId, commit]);

  const scheduleRetry = useCallback(() => {
    const retry = retryRef.current;
    if (retry.timer !== null || activeUserRef.current === null) return;
    const delay = RETRY_DELAYS_MS[Math.min(retry.attempt, RETRY_DELAYS_MS.length - 1)];
    retry.attempt += 1;
    retry.timer = window.setTimeout(() => {
      retry.timer = null;
      void flushLatestRef.current();
    }, delay);
  }, []);

  /** Send queued saves in order. One run at a time; resolves when the queue is empty or a save must wait. */
  const flush = useCallback((): Promise<void> => {
    if (!userId) return Promise.resolve();
    const owner = userId;
    if (flushingRef.current?.userId === owner) return flushingRef.current.promise;
    if (readQueue().length === 0) return Promise.resolve();

    const run = async () => {
      let needsRefresh = false;
      try {
        for (let head = readQueue()[0]; head; head = readQueue()[0]) {
          if (activeUserRef.current !== owner) return;
          const event = head;
          setSyncState('saving');
          try {
            const result = await saveRecallStudyEvent({
              termId: event.termId,
              setCode: event.setCode,
              kind: event.kind,
              ageMs: Math.max(0, Date.now() - event.at),
              deviceId: event.deviceId,
              seq: event.seq,
            });
            // Signed out or switched meanwhile: leave it queued (a resend is harmless).
            if (activeUserRef.current !== owner) return;
            writeQueue(readQueue().filter((queued) => queued.id !== event.id));
            retryRef.current.attempt = 0;
            const saved = result.set;
            if (result.recorded && saved) {
              commit((current) =>
                mergeSet(current, saved, {
                  add: event.kind === 'bookmark_undo' ? undefined : event.termId,
                  remove: result.removedTermId ?? undefined,
                }),
              );
            } else if (result.reason !== 'locked' && result.reason !== 'not_recall_word') {
              // Disabled, reset elsewhere, bookmark already moved: show the server's view.
              needsRefresh = true;
            }
            setSyncState(result.recorded ? 'saved' : 'idle');
          } catch (error) {
            if (activeUserRef.current !== owner) return;
            if (isApiError(error) && PERMANENT_STATUSES.has(error.status)) {
              writeQueue(readQueue().filter((queued) => queued.id !== event.id));
              needsRefresh = true;
              setSyncState('idle');
              continue;
            }
            setSyncState('offline');
            scheduleRetry();
            return;
          }
        }
      } finally {
        if (flushingRef.current?.userId === owner) flushingRef.current = null;
        if (needsRefresh) void refresh().catch(() => undefined);
      }
    };

    const running = run();
    flushingRef.current = { userId: owner, promise: running };
    return running;
  }, [userId, commit, readQueue, refresh, scheduleRetry, writeQueue]);

  useEffect(() => {
    flushLatestRef.current = flush;
  }, [flush]);

  // Restore the last confirmed state, send anything left from before, then read
  // the server. Repeats when the device comes back online or to the foreground,
  // so a position saved on another device shows up.
  useEffect(() => {
    if (!userId) return;
    let active = true;
    const retry = retryRef.current;
    activeUserRef.current = userId;

    const sync = async () => {
      await flushLatestRef.current();
      await refresh();
      // Back online with nothing left to send: drop the offline notice.
      if (readQueue().length === 0) setSyncState((state) => (state === 'offline' ? 'idle' : state));
    };
    const start = async () => {
      await Promise.resolve();
      if (!active) return;
      if (!overviewRef.current) {
        const cached = readJson<RecallProgressOverview>(cacheKey(userId));
        overviewRef.current = cached;
        setOverview(cached);
      }
      setPending(readQueue());
      await sync();
    };
    const wake = () => {
      if (document.visibilityState === 'hidden') return;
      retry.attempt = 0;
      void sync().catch(() => undefined);
    };

    void start().catch(() => {
      if (active) setSyncState('offline');
    });
    window.addEventListener('online', wake);
    document.addEventListener('visibilitychange', wake);
    return () => {
      active = false;
      window.removeEventListener('online', wake);
      document.removeEventListener('visibilitychange', wake);
      if (retry.timer !== null) window.clearTimeout(retry.timer);
      retry.timer = null;
      activeUserRef.current = null;
      flushingRef.current = null;
      overviewRef.current = null;
      memoryQueueRef.current = [];
    };
  }, [userId, readQueue, refresh]);

  /** Queue one study action or bookmark change and send it now. `setCode` is the set being browsed, if any. */
  const record = useCallback(
    (termId: string, kind: RecallStudyKind, setCode: string | null) => {
      if (!userId || overviewRef.current?.enabled === false) return;
      writeQueue([...readQueue(), { id: newId(), termId, setCode, kind, at: Date.now(), ...nextDeviceStamp() }]);
      void flush();
    },
    [userId, flush, readQueue, writeQueue],
  );

  const resume = useCallback(
    async (setCode: string, pageSize: number) => {
      await flush();
      const result = await fetchRecallResume(setCode, pageSize);
      commit((current) => mergeSet(current, result.set));
      return result;
    },
    [commit, flush],
  );

  const reset = useCallback(
    async (setCode: string) => {
      await flush();
      const cleared = await resetRecallProgress(setCode);
      // Anything still queued for this set happened before the reset.
      writeQueue(readQueue().filter((queued) => queued.setCode !== setCode));
      commit((current) => mergeSet(current, cleared));
    },
    [commit, flush, readQueue, writeQueue],
  );

  /** Words studied in one set (or in any set), including saves still waiting to be sent. */
  const studiedIds = useCallback(
    (setCode: string | null) => {
      const ids = new Set<string>();
      for (const set of overview?.sets ?? []) {
        if (setCode && set.setCode !== setCode) continue;
        for (const id of set.studiedTermIds ?? []) ids.add(id);
      }
      for (const event of pending) {
        if (event.kind === 'bookmark_undo') continue;
        if (!setCode || !event.setCode || event.setCode === setCode) ids.add(event.termId);
      }
      return ids;
    },
    [overview, pending],
  );

  /** "Stop here" bookmarks in one set (or any set): term id → set code (null while the server has not chosen). */
  const bookmarksIn = useCallback(
    (setCode: string | null) => {
      const marks = new Map<string, string | null>();
      for (const set of overview?.sets ?? []) {
        if (set.bookmarkTermId && (!setCode || set.setCode === setCode)) marks.set(set.bookmarkTermId, set.setCode);
      }
      for (const event of pending) {
        if (setCode && event.setCode && event.setCode !== setCode) continue;
        if (event.kind === 'bookmark') marks.set(event.termId, event.setCode);
        else if (event.kind === 'bookmark_undo') marks.delete(event.termId);
      }
      return marks;
    },
    [overview, pending],
  );

  return {
    overview,
    enabled: overview?.enabled === true,
    pendingCount: pending.length,
    syncState,
    record,
    resume,
    reset,
    studiedIds,
    bookmarksIn,
  };
}

/** In the "All" view: the most recently studied set that has words, else the first one with words. */
export function activeRecallSet(sets: RecallSetProgress[]): RecallSetProgress | null {
  const withWords = sets.filter((set) => set.total > 0);
  const recent = withWords
    .filter((set) => set.lastStudiedAt)
    .sort((a, b) => Date.parse(b.lastStudiedAt as string) - Date.parse(a.lastStudiedAt as string));
  return recent[0] ?? withWords[0] ?? null;
}
