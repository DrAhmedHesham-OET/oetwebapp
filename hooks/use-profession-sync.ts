'use client';

import { useCallback } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@/contexts/auth-context';

/**
 * Call after any successful profession save (profession sync defect, 11 Dec 2026). It re-reads the signed-in user (the session
 * otherwise keeps the old profession until its token expires) and drops everything chosen by profession, so the next screen
 * loads it fresh instead of showing a cached "Choose your profession".
 */
export function useProfessionSync() {
  const { reissueSession } = useAuth();
  const queryClient = useQueryClient();
  return useCallback(async () => {
    await reissueSession();
    queryClient.removeQueries({ queryKey: ['free-trial'] });
    void queryClient.invalidateQueries();
  }, [queryClient, reissueSession]);
}
