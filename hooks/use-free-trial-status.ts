'use client';

import { useContext, useEffect, useRef } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AuthContext } from '@/contexts/auth-context';
import { claimFreeTrial, fetchFreeTrialStatus, type FreeTrialStatus } from '@/lib/api/free-trial';

export function freeTrialStatusKey(userId: string) {
  return ['free-trial', userId, 'status'] as const;
}

/**
 * The learner's one-time Free Practice Trial wallet, shared by the menu entry, the dashboard card and the Free Practice Centre.
 * Only a signed-in learner asks; anyone else gets no request. With `claim`, an account that has never touched the trial claims it
 * once (the server grants at most one allocation, so repeating this is harmless).
 */
export function useFreeTrialStatus({ claim = false }: { claim?: boolean } = {}) {
  const auth = useContext(AuthContext);
  const queryClient = useQueryClient();
  const userId = auth?.user?.userId ?? 'current';
  const enabled = Boolean(auth && !auth.loading && auth.isAuthenticated && auth.user?.role === 'learner');
  const query = useQuery({
    queryKey: freeTrialStatusKey(userId),
    queryFn: fetchFreeTrialStatus,
    staleTime: 60_000,
    retry: false,
    enabled,
  });

  const claimed = useRef(false);
  const status = query.data;
  useEffect(() => {
    if (!claim || !enabled || claimed.current || !status || !status.live || status.state !== 'unclaimed') return;
    claimed.current = true;
    void claimFreeTrial()
      .then((next) => queryClient.setQueryData(freeTrialStatusKey(userId), next))
      .catch(() => {
        // The Centre claims again when opened; a failed claim never blocks the dashboard.
      });
  }, [claim, enabled, status, queryClient, userId]);

  const setStatus = (next: FreeTrialStatus) => queryClient.setQueryData(freeTrialStatusKey(userId), next);
  return { status: status ?? null, loading: query.isLoading && enabled, enabled, setStatus, refetch: query.refetch };
}
