'use client';

import { useEffect, useState } from 'react';
import { apiRequest } from '@/lib/api/client';
import { registerResettable } from '@/lib/stores/registry';
import type { CurrentUser } from '@/lib/types/auth';
import { isAccountSetupPending } from './session';

/**
 * `accountSetupPending` is sent only on GET /v1/auth/me (and on the ads verify / resume responses), never on a
 * refresh or sign-in response, so the stored session cannot be trusted to carry it. Read it once per user per tab.
 */
const cache = new Map<string, Promise<boolean>>();

export function resetAccountSetupPendingCache(): void {
  cache.clear();
}

registerResettable(resetAccountSetupPendingCache);

function load(userId: string): Promise<boolean> {
  let pending = cache.get(userId);
  if (!pending) {
    pending = apiRequest<CurrentUser>('/v1/auth/me', { cache: 'no-store' }, { maxRetries: 1 })
      .then((me) => isAccountSetupPending(me))
      // A failed read never locks a learner out: the server still holds access until setup and payment are both done.
      .catch(() => false);
    cache.set(userId, pending);
  }
  return pending;
}

/** null while unknown; true when the current learner must finish /complete-registration first. */
export function useAccountSetupPending(enabled: boolean, user: CurrentUser | null): boolean | null {
  const userId = user?.userId ?? null;
  const fromSession = isAccountSetupPending(user);
  const [state, setState] = useState<{ userId: string; pending: boolean } | null>(null);

  useEffect(() => {
    if (!enabled || !userId) return undefined;
    let cancelled = false;
    void load(userId).then((pending) => {
      if (!cancelled) setState({ userId, pending });
    });
    return () => {
      cancelled = true;
    };
  }, [enabled, userId]);

  if (!enabled || !userId) return false;
  if (state && state.userId === userId) return state.pending;
  return fromSession ? true : null;
}
