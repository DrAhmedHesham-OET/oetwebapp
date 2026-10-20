import { useEffect, useRef, useState } from 'react';

/** A request that has been pending longer than this is "degraded" (spec 18.1). */
export const SLOW_REQUEST_MS = 2_500;

/** The line shown beside a button whose request is slow. */
export const SLOW_PENDING_MESSAGE = 'Still working - this is taking longer than usual';

/**
 * True once `pending` has stayed true for `thresholdMs` (default 2.5 s) without
 * interruption, and false again the moment it ends. Use it to tell the candidate
 * that a slow submit is still in progress rather than frozen. `onSlow` fires once
 * each time the flag flips on (for telemetry); it may change identity freely.
 */
export function useSlowPending(pending: boolean, onSlow?: () => void, thresholdMs: number = SLOW_REQUEST_MS): boolean {
  const [slow, setSlow] = useState(false);
  const onSlowRef = useRef(onSlow);
  useEffect(() => {
    onSlowRef.current = onSlow;
  });

  useEffect(() => {
    if (!pending) return;
    const handle = window.setTimeout(() => {
      setSlow(true);
      onSlowRef.current?.();
    }, thresholdMs);
    return () => {
      window.clearTimeout(handle);
      setSlow(false);
    };
  }, [pending, thresholdMs]);

  return pending && slow;
}
