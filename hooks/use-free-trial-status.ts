'use client';

import { useContext } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AuthContext } from '@/contexts/auth-context';
import { fetchFreeTrialStatus, type FreeTrialStatus } from '@/lib/api/free-trial';

export function freeTrialStatusKey(userId: string) {
  return ['free-trial', userId, 'status'] as const;
}

/**
 * The learner's one-time Free Practice Trial wallet, shared by the menu entry, the dashboard card and the Free Practice Centre.
 * Only a signed-in learner asks; anyone else gets no request. This is a READ: it never claims, never creates a wallet and never
 * starts a security check (incident hotfix 11 Dec 2026). A learner claims only by pressing "Start My Free Practice" in the Centre.
 */
export function useFreeTrialStatus() {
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

  const status = query.data;

  const setStatus = (next: FreeTrialStatus) => queryClient.setQueryData(freeTrialStatusKey(userId), next);
  return { status: status ?? null, loading: query.isLoading && enabled, error: query.error, enabled, setStatus, refetch: query.refetch };
}
