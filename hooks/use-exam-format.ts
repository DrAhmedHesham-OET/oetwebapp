'use client';

import { useCallback, useMemo, useState } from 'react';
import { useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useAuth } from '@/contexts/auth-context';
import { updateUserProfile } from '@/lib/api';
import { examFormatFromGoalMode, isPaperEligibleProfession, type ExamFormat } from '@/lib/billing/exam-format';
import { queryKeys, useUserProfileQuery } from '@/lib/query/hooks';

/**
 * The candidate's exam format preference (owner handover 2 Nov 2026, section 05): ONE value, the saved goal `targetExamMode`,
 * read and written through the existing profile query and goals PATCH (no new storage). Settings > Study, the home allowance
 * panel, the catalogue and the /goals form all read and write it here, so every entry point shows the same value immediately and
 * on every device. The server value is authoritative; the catalogue's localStorage copy is only a fallback for signed-out visitors.
 *
 * Changing this never changes what was paid for, an entitlement expiry or an official OET booking: it only decides whether the
 * website Listening and Reading exams are listed (Paper hides them; nothing is removed).
 */
export type ExamMode = 'paper' | 'computer' | 'home' | 'unsure';

export const EXAM_MODE_OPTIONS: ReadonlyArray<{ value: ExamMode; label: string; description: string }> = [
  { value: 'paper', label: 'Paper-Based', description: 'You will sit the OET on paper at a test centre.' },
  { value: 'computer', label: 'Computer-Based', description: 'You will sit the OET on a computer at a test centre.' },
  { value: 'home', label: 'OET@Home', description: 'You will sit the OET on your own computer, at home.' },
  { value: 'unsure', label: 'Not sure yet', description: 'You can choose later. Computer-based practice stays available.' },
];

/**
 * The modes a profession is offered. Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): for every other profession it is
 * removed from the list, never shown disabled. The backend refuses a new Paper choice for them as well.
 */
export function examModeOptionsFor(professionId: string | null | undefined): ReadonlyArray<{ value: ExamMode; label: string; description: string }> {
  return isPaperEligibleProfession(professionId) ? EXAM_MODE_OPTIONS : EXAM_MODE_OPTIONS.filter((option) => option.value !== 'paper');
}

export type ExamFormatSaveState = 'idle' | 'saving' | 'saved' | 'error';

/** The mode a stored goal value stands for, or null when it is unset or not one of the four known modes. */
export function normalizeExamMode(value: string | null | undefined): ExamMode | null {
  const mode = (value ?? '').trim().toLowerCase();
  return mode === 'paper' || mode === 'computer' || mode === 'home' || mode === 'unsure' ? mode : null;
}

/**
 * Refreshes everything that depends on the exam format: the profile, the dashboard (home, entitlement, credits, active access)
 * and any other cached entitlement / credit / subscription view. Safe to call from any entry point after a write.
 */
export function invalidateExamModeDependants(queryClient: QueryClient): Promise<void> {
  const dependsOnFormat = (queryKey: readonly unknown[]) =>
    queryKey.some((part) => typeof part === 'string' && /entitlement|credit|subscription/i.test(part));
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: queryKeys.profile._def }),
    queryClient.invalidateQueries({ queryKey: queryKeys.dashboard._def }),
    queryClient.invalidateQueries({ predicate: (query) => dependsOnFormat(query.queryKey) }),
  ]).then(() => undefined);
}

/** Saves the mode on the learner's goals (only `targetExamMode` is sent), puts the server's answer in the profile cache, then refreshes dependants. */
export async function saveExamMode(queryClient: QueryClient, userId: string, mode: ExamMode): Promise<void> {
  const updated = await updateUserProfile({ targetExamMode: mode });
  if (userId) queryClient.setQueryData(queryKeys.profile.self(userId), updated);
  void invalidateExamModeDependants(queryClient);
}

export interface UseExamFormat {
  /** True for a signed-in candidate; everyone else has no saved preference. */
  isLearner: boolean;
  /** True once the saved value is known. */
  ready: boolean;
  /** True when the candidate's profession may choose Paper-Based (Medicine and Nursing only). Everyone else is Computer-Based only. */
  paperEligible: boolean;
  /** The modes this candidate is offered: Paper-Based is listed only when `paperEligible`. */
  modeOptions: ReadonlyArray<{ value: ExamMode; label: string; description: string }>;
  /** The saved mode, null when never chosen. */
  mode: ExamMode | null;
  /** What the mode means for entitlements: `home` is computer-based. Null when unset or not sure. */
  format: ExamFormat | null;
  saveState: ExamFormatSaveState;
  error: string | null;
  isSaving: boolean;
  /** Saves a mode. Resolves true on success. */
  setMode: (mode: ExamMode) => Promise<boolean>;
  /** Saves Paper or Computer. A candidate who chose OET@Home keeps it: asking for Computer-Based is already true for them. */
  setFormat: (format: ExamFormat) => Promise<boolean>;
}

export function useExamFormat(): UseExamFormat {
  const { user, isAuthenticated } = useAuth();
  const queryClient = useQueryClient();
  const userId = user?.userId ?? '';
  const isLearner = isAuthenticated && user?.role === 'learner' && Boolean(userId);
  const profileQuery = useUserProfileQuery(userId, { enabled: isLearner });
  const mode = isLearner ? normalizeExamMode(profileQuery.data?.targetExamMode) : null;
  const professionId = user?.activeProfessionId?.trim() || profileQuery.data?.profession?.trim() || '';
  const paperEligible = isPaperEligibleProfession(professionId);
  const modeOptions = useMemo(() => examModeOptionsFor(professionId), [professionId]);

  const [saveState, setSaveState] = useState<ExamFormatSaveState>('idle');
  const [error, setError] = useState<string | null>(null);

  const setMode = useCallback(
    async (next: ExamMode): Promise<boolean> => {
      if (!isLearner) return false;
      if (next === mode) {
        setSaveState('saved');
        return true;
      }
      // Paper-Based is not offered to this profession: never sent (the server refuses it too).
      if (next === 'paper' && !paperEligible) {
        setError('Paper-Based is only available for Medicine and Nursing. Your exam format is Computer-Based.');
        setSaveState('error');
        return false;
      }
      setSaveState('saving');
      setError(null);
      try {
        await saveExamMode(queryClient, userId, next);
        setSaveState('saved');
        return true;
      } catch (saveError) {
        setError(saveError instanceof Error ? saveError.message : 'Could not save your exam format. Please try again.');
        setSaveState('error');
        return false;
      }
    },
    [isLearner, mode, paperEligible, queryClient, userId],
  );

  const setFormat = useCallback(
    async (next: ExamFormat): Promise<boolean> => {
      // OET@Home already stands for Computer-Based; never overwrite it with plain "computer" by accident.
      if (next === 'computer' && mode === 'home') {
        setSaveState('saved');
        return true;
      }
      return setMode(next);
    },
    [mode, setMode],
  );

  return {
    isLearner,
    ready: !isLearner || profileQuery.isSuccess,
    paperEligible,
    modeOptions,
    mode,
    format: examFormatFromGoalMode(mode),
    saveState,
    error,
    isSaving: saveState === 'saving',
    setMode,
    setFormat,
  };
}
