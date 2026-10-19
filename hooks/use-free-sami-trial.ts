'use client';

import { useEffect, useRef } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { fetchCompanionSession, type CompanionFreeTrial } from '@/lib/api/companion';

export interface FreeSamiTrialState {
  /** The trial counter, or null for a learner who is not on the Free Sami Trial. */
  trial: CompanionFreeTrial | null;
  /** The verified Subscription & Packages route, server-resolved. */
  upgradeUrl: string | null;
  /** True once the 10 free messages are used. */
  exhausted: boolean;
}

/** Drops the machine code from a Free Sami Trial refusal ("[FREE_TRIAL_EXHAUSTED] ...") so the learner reads only the message. */
export function friendlyAssistantError(error: string): string {
  return error.replace(/^\[FREE_TRIAL_(?:EXHAUSTED|TEXT_ONLY)\]\s*/, '');
}

/**
 * The Free Sami Trial (10 lifetime, text-only messages) for the signed-in learner, from the one
 * `GET /v1/companion/session` call both Sami surfaces already share. The counter is refreshed after every
 * finished turn and whenever a turn is refused for the trial, so it never drifts from the server's count.
 */
export function useFreeSamiTrial(options: { enabled: boolean; isStreaming: boolean; error?: string | null }): FreeSamiTrialState {
  const { enabled, isStreaming, error } = options;
  const queryClient = useQueryClient();

  const session = useQuery({
    queryKey: ['companion', 'session'],
    queryFn: fetchCompanionSession,
    staleTime: 60_000,
    enabled,
  });

  const wasStreaming = useRef(isStreaming);
  useEffect(() => {
    if (wasStreaming.current && !isStreaming) {
      void queryClient.invalidateQueries({ queryKey: ['companion', 'session'] });
    }
    wasStreaming.current = isStreaming;
  }, [isStreaming, queryClient]);

  useEffect(() => {
    if (error && (error.includes('FREE_TRIAL_EXHAUSTED') || error.includes('FREE_TRIAL_TEXT_ONLY'))) {
      void queryClient.invalidateQueries({ queryKey: ['companion', 'session'] });
    }
  }, [error, queryClient]);

  const trial = session.data?.access.freeTrial?.textOnly ? session.data.access.freeTrial : null;
  return {
    trial,
    upgradeUrl: session.data?.access.upgradeUrl ?? null,
    exhausted: trial !== null && trial.remaining <= 0,
  };
}
