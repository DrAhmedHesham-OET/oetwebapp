'use client';

import { useEffect } from 'react';
import { learnerTimeZoneQueryKey } from '@/hooks/use-learner-time-zone';
import { useAuth } from '@/contexts/auth-context';
import { getQueryClient } from '@/components/providers/query-provider';
import { updateLearnerTimeZone } from '@/lib/api/time-zone';
import { resolveDeviceTimeZone } from '@/lib/domain/local-time';

/**
 * Reports the device's IANA time zone to the server every time the app opens (and again when the app comes back to the
 * foreground in a different zone), so a candidate who is travelling is followed automatically. The server only adopts it while
 * the account is in automatic mode; a zone chosen by hand in Settings is permanent and no device can move it. Renders nothing.
 */
export function LearnerTimeZoneSync() {
  const { user, isAuthenticated } = useAuth();
  const userId = user?.userId ?? '';
  const isLearner = isAuthenticated && user?.role === 'learner' && Boolean(userId);

  useEffect(() => {
    if (!isLearner) return undefined;
    let cancelled = false;
    let lastReported: string | null = null;

    const report = () => {
      const deviceTimeZone = resolveDeviceTimeZone();
      if (deviceTimeZone === lastReported) return;
      lastReported = deviceTimeZone;
      updateLearnerTimeZone({ deviceTimeZone })
        .then((state) => {
          if (!cancelled) getQueryClient().setQueryData(learnerTimeZoneQueryKey(userId), state);
        })
        .catch(() => {
          // Not fatal: the next foreground or app open reports again.
          lastReported = null;
        });
    };

    report();
    const onVisible = () => {
      if (document.visibilityState === 'visible') report();
    };
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      cancelled = true;
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [isLearner, userId]);

  return null;
}
