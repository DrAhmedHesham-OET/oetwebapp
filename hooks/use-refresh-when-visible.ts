'use client';

import { useEffect, useRef } from 'react';

/**
 * Re-runs `refresh` whenever the tab or app becomes visible again and, while `idle` (nothing to show yet), every
 * `idleIntervalMs`. A learner whose package is fulfilled while a library page is open therefore sees the content
 * without signing in again, and the empty page never needs a manual reload.
 */
export function useRefreshWhenVisible(refresh: () => void, idle: boolean, idleIntervalMs = 30_000): void {
  const latest = useRef(refresh);
  useEffect(() => {
    latest.current = refresh;
  });

  useEffect(() => {
    const onVisible = () => {
      if (document.visibilityState === 'visible') latest.current();
    };
    document.addEventListener('visibilitychange', onVisible);
    window.addEventListener('focus', onVisible);
    const timer = idle ? window.setInterval(onVisible, idleIntervalMs) : undefined;
    return () => {
      document.removeEventListener('visibilitychange', onVisible);
      window.removeEventListener('focus', onVisible);
      if (timer !== undefined) window.clearInterval(timer);
    };
  }, [idle, idleIntervalMs]);
}
