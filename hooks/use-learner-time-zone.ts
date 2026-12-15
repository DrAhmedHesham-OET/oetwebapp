'use client';

import { useCallback, useSyncExternalStore } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useAuth } from '@/contexts/auth-context';
import { fetchLearnerTimeZone, type LearnerTimeZoneMode } from '@/lib/api/time-zone';
import {
  formatInTimeZone,
  formatLocaleInTimeZone,
  resolveDeviceTimeZone,
  resolveDisplayTimeZone,
  type LocalTimeInput,
  type LocalTimeKind,
  type NativeFormatKind,
} from '@/lib/domain/local-time';

/** Query key of the candidate's stored time zone. Shared by the hook, the device sync and the Settings page. */
export const learnerTimeZoneQueryKey = (userId: string) => ['settings', userId, 'time-zone'] as const;

const subscribeNever = () => () => {};
// Server render and hydration see UTC, the browser then re-renders with the device zone, so markup never differs between the two.
const serverDeviceZone = () => 'UTC';

export interface LearnerTimeZone {
  /** The IANA zone to show times in: the device zone in automatic mode, the saved zone in manual mode. */
  timeZone: string;
  /** null until the server answers (or for a signed-out visitor and non-candidate roles, who see device time). */
  mode: LearnerTimeZoneMode | null;
  /** The zone the server has stored for this account, null until it answers. */
  storedTimeZone: string | null;
  /** The IANA zone the device reports right now (UTC while rendering on the server). */
  deviceTimeZone: string;
  /** True once the saved zone/mode is known. */
  ready: boolean;
  /** Formats an instant in the candidate's zone (en-GB). */
  format: (value: LocalTimeInput, kind?: LocalTimeKind, fallback?: string) => string;
  /**
   * Same as `toLocaleDateString` / `toLocaleString` / `toLocaleTimeString` (pick with `kind`) with the caller's own locale and
   * options kept, but in the candidate's zone. Use it to convert an existing per-screen `toLocale*` call without changing wording.
   */
  formatLocale: (
    value: LocalTimeInput,
    kind?: NativeFormatKind,
    locale?: string | string[],
    options?: Intl.DateTimeFormatOptions,
    fallback?: string,
  ) => string;
}

/**
 * The candidate's display time zone (owner handover 2 Nov 2026, section 04). Every candidate-facing session, reminder, booking,
 * exam date and quiet-hours window is shown in this zone; Europe/London stays for admin scheduling only. Until the saved zone has
 * loaded (or when there is none) the device zone is used, so a time is never shown in a surprising zone.
 */
export function useLearnerTimeZone(): LearnerTimeZone {
  const { user, isAuthenticated } = useAuth();
  const userId = user?.userId ?? '';
  const isLearner = isAuthenticated && user?.role === 'learner' && Boolean(userId);
  const deviceZone = useSyncExternalStore(subscribeNever, resolveDeviceTimeZone, serverDeviceZone);

  const query = useQuery({
    queryKey: learnerTimeZoneQueryKey(userId),
    queryFn: fetchLearnerTimeZone,
    enabled: isLearner,
    staleTime: 5 * 60_000,
    retry: 1,
  });

  const mode = query.data?.mode ?? null;
  const storedTimeZone = query.data?.timeZone ?? null;
  const timeZone = isLearner && mode ? resolveDisplayTimeZone(storedTimeZone, mode) : deviceZone;

  const format = useCallback(
    (value: LocalTimeInput, kind: LocalTimeKind = 'dateTime', fallback = 'No date') => formatInTimeZone(value, timeZone, kind, fallback),
    [timeZone],
  );

  const formatLocale = useCallback(
    (
      value: LocalTimeInput,
      kind: NativeFormatKind = 'dateTime',
      locale?: string | string[],
      options?: Intl.DateTimeFormatOptions,
      fallback = 'No date',
    ) => formatLocaleInTimeZone(value, timeZone, kind, locale, options, fallback),
    [timeZone],
  );

  return { timeZone, mode, storedTimeZone, deviceTimeZone: deviceZone, ready: Boolean(query.data), format, formatLocale };
}
