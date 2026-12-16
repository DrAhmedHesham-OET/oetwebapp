import { useCallback, useEffect, useRef, useState } from 'react';

const STORAGE_KEY_PREFIX = 'reading_timer_elapsed_';

export function useTimer(
  initialSeconds: number,
  direction: 'up' | 'down' = 'up',
  onExpire?: () => void,
  storageKey?: string,
  nowMs: () => number = Date.now,
) {
  const key = storageKey ? `${STORAGE_KEY_PREFIX}${storageKey}` : null;

  // localStorage, not sessionStorage: closing and reopening the tab must not hand back a full section clock.
  // ponytail: per device; another browser restarts the count and only the whole-paper server deadline bounds it.
  const [elapsed, setElapsed] = useState<number>(() => {
    if (key && typeof localStorage !== 'undefined') {
      const stored = localStorage.getItem(key);
      if (stored) {
        const n = parseInt(stored, 10);
        if (!isNaN(n)) return n;
      }
    }
    return 0;
  });

  const [isPaused, setIsPaused] = useState(false);
  const intervalRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const elapsedRef = useRef(elapsed);
  const timerStartedAtRef = useRef<number | null>(null);

  // keep ref in sync
  useEffect(() => {
    elapsedRef.current = elapsed;
  }, [elapsed]);

  const isExpired = direction === 'down' && elapsed >= initialSeconds;
  const remaining = Math.max(0, initialSeconds - elapsed);

  // A countdown restored already-expired from sessionStorage (reload right at
  // or after 00:00) never starts the interval below, so its onExpire would
  // otherwise never fire and the sub-section would be stranded. Fire once;
  // the live-countdown path below still handles the in-session expiry.
  const expireFiredRef = useRef(false);
  useEffect(() => {
    if (isExpired && !expireFiredRef.current) {
      expireFiredRef.current = true;
      onExpire?.();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isExpired]);

  const clearTimer = useCallback(() => {
    if (intervalRef.current) {
      clearInterval(intervalRef.current);
      intervalRef.current = null;
    }
  }, []);

  const startTimer = useCallback(() => {
    clearTimer();
    timerStartedAtRef.current = nowMs() - elapsedRef.current * 1000;
    intervalRef.current = setInterval(() => {
      setElapsed((prev) => {
        const startedAt = timerStartedAtRef.current ?? (nowMs() - prev * 1000);
        const next = Math.max(prev, Math.floor((nowMs() - startedAt) / 1000));
        if (key && typeof localStorage !== 'undefined') {
          localStorage.setItem(key, String(next));
        }
        if (direction === 'down' && next >= initialSeconds) {
          clearTimer();
        }
        return next;
      });
    }, 1000);
  }, [clearTimer, direction, initialSeconds, key, nowMs, onExpire]);

  useEffect(() => {
    if (!isPaused && !isExpired) {
      startTimer();
    }
    return clearTimer;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isPaused, isExpired]);

  const pause = useCallback(() => {
    setIsPaused(true);
    clearTimer();
    timerStartedAtRef.current = null;
  }, [clearTimer]);

  const resume = useCallback(() => {
    setIsPaused(false);
  }, []);

  const reset = useCallback(() => {
    clearTimer();
    setElapsed(0);
    if (key && typeof localStorage !== 'undefined') {
      localStorage.removeItem(key);
    }
    setIsPaused(false);
  }, [clearTimer, key]);

  return { elapsed, remaining, isPaused, pause, resume, reset, isExpired };
}
