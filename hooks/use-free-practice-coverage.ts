'use client';

import { useEffect, useState } from 'react';
import { fetchFreePracticeCoverageState, type FreePracticeCoverageState } from '@/lib/api/free-practice';

/**
 * What the Free Practice Campaign says about the signed-in learner right now: whether it covers the account and whether the separate
 * Free Mock Sample cards stand down. `null` while it is loading, so a page can hold back anything the campaign replaces instead of
 * flashing it. A failed read answers "not covered": the campaign is an optional layer and the server decides at every start, so the
 * page simply keeps its ordinary behaviour.
 *
 * Flags only, never a count (promotional credits are invisible to candidates).
 */
export function useFreePracticeCoverage(enabled: boolean): FreePracticeCoverageState | null {
  const [state, setState] = useState<FreePracticeCoverageState | null>(null);

  useEffect(() => {
    if (!enabled) return;
    let cancelled = false;
    fetchFreePracticeCoverageState()
      .then((value) => {
        if (!cancelled) setState(value);
      })
      .catch(() => {
        if (!cancelled) setState({ covered: false, samplesStandDown: false });
      });
    return () => {
      cancelled = true;
    };
  }, [enabled]);

  return state;
}
