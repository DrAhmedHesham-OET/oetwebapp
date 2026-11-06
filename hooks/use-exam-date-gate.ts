'use client';

import { useEffect, useState } from 'react';
import { fetchOnboardingState } from '@/lib/api';
import { registerResettable } from '@/lib/stores/registry';

interface OnboardingGates {
  examDateRequired: boolean;
  welcomeRequired: boolean;
}

let cachedPromise: Promise<OnboardingGates> | null = null;

function loadOnboardingGates(): Promise<OnboardingGates> {
  if (!cachedPromise) {
    cachedPromise = fetchOnboardingState()
      .then((state) => ({ examDateRequired: state.examDateRequired, welcomeRequired: state.welcomeRequired }))
      .catch(() => ({ examDateRequired: false, welcomeRequired: false }));
  }
  return cachedPromise;
}

/** Call after a successful sign-out or a successful /goals exam-date save so
 * the next check re-fetches instead of replaying a stale cached value. */
export function resetExamDateGateCache() {
  cachedPromise = null;
}

// Sign-out clears every registered store (auth-context.signOut → resetAllStores).
// This cache is module-level and not keyed by user, so without registering it the
// next account on the same tab would inherit the previous account's answer.
registerResettable(resetExamDateGateCache);

/** True once we know the signed-in learner has no confirmed target exam
 * date. Fetched once per session (module-level cache) rather than once per
 * guarded page, since AuthGuard wraps ~250 pages. */
export function useExamDateGate(enabled: boolean): boolean | null {
  return useOnboardingGate(enabled, 'examDateRequired');
}

/** True for an account from the one-page signup that has neither answered nor dismissed the first-time Welcome. */
export function useWelcomeGate(enabled: boolean): boolean | null {
  return useOnboardingGate(enabled, 'welcomeRequired');
}

function useOnboardingGate(enabled: boolean, gate: keyof OnboardingGates): boolean | null {
  const [required, setRequired] = useState<boolean | null>(null);

  useEffect(() => {
    if (!enabled) {
      setRequired(null);
      return;
    }

    let cancelled = false;
    loadOnboardingGates().then((gates) => {
      if (!cancelled) setRequired(gates[gate]);
    });
    return () => {
      cancelled = true;
    };
  }, [enabled, gate]);

  return required;
}
