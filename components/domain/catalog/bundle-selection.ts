'use client';

/**
 * Selection state for the Full Course / Crash Course section: the course category (profession) and the exam format
 * (Computer-Based / Paper-Based). docs/FULL-CRASH-BUNDLES-2026-10-29.md section 7.
 *
 * Profession: defaults to the signed-in learner's own course category (their profile profession resolved through
 * `resolveCourseCategory`), else Medicine.
 *
 * Exam format: the learner's saved goal `targetExamMode` wins when it is `paper` (Paper-Based) or `computer`/`home`
 * (Computer-Based). With no usable saved goal (unset, `unsure`, signed out) the visitor's last choice is used, which is
 * kept in localStorage; with neither it is Computer-Based. A signed-in learner who changes it saves it to their goals
 * (`targetExamMode`) so entitlements follow, and a stored visitor choice is also applied to an unset/unsure goal at
 * purchase time (`applyFormatAtPurchase`).
 */
import { useCallback, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { useAuth } from '@/contexts/auth-context';
import { updateUserProfile } from '@/lib/api';
import {
  resolveCourseCategory,
  type CourseCategoryId,
} from '@/lib/billing/course-category';
import { examFormatFromGoalMode } from '@/lib/billing/exam-format';
import { queryKeys, useQueryClient, useUserProfileQuery } from '@/lib/query/hooks';
import type { BundleExamFormat } from '@/lib/types/catalog-bundles';

export const EXAM_FORMAT_STORAGE_KEY = 'oet.catalog.examFormat';

// The course categories a website link may preselect (the `profession` query value).
const LINKABLE_PROFESSIONS: readonly string[] = ['medicine', 'nursing', 'pharmacy', 'physiotherapy', 'other-allied-health'];

/** The format a saved goal stands for; null when the goal is unset or `unsure` (no usable choice). */
export const formatFromGoalMode: (mode: string | null | undefined) => BundleExamFormat | null = examFormatFromGoalMode;

function isExamFormat(value: unknown): value is BundleExamFormat {
  return value === 'computer' || value === 'paper';
}

export function readStoredExamFormat(): BundleExamFormat | null {
  try {
    const value = window.localStorage.getItem(EXAM_FORMAT_STORAGE_KEY);
    return isExamFormat(value) ? value : null;
  } catch {
    // Private window, blocked site data or a missing window: the page works without a stored choice.
    return null;
  }
}

const storedFormatListeners = new Set<() => void>();

export function writeStoredExamFormat(format: BundleExamFormat): void {
  try {
    window.localStorage.setItem(EXAM_FORMAT_STORAGE_KEY, format);
  } catch {
    // Not persisted; the choice still applies for this visit through component state.
  }
  storedFormatListeners.forEach((listener) => listener());
}

function subscribeStoredFormat(onChange: () => void): () => void {
  storedFormatListeners.add(onChange);
  const onStorage = (event: StorageEvent) => {
    if (event.key === null || event.key === EXAM_FORMAT_STORAGE_KEY) onChange();
  };
  window.addEventListener('storage', onStorage);
  return () => {
    storedFormatListeners.delete(onChange);
    window.removeEventListener('storage', onStorage);
  };
}

const getStoredFormatSnapshot = (): string => readStoredExamFormat() ?? '';
// Server render and hydration see "no stored choice", so markup never differs between the two.
const getServerFormatSnapshot = (): string => '';

/** The three hero posters (final v4 brief): Ultimate GBP 220, Complete OET Bundle GBP 165, Full OET Course GBP 140. */
export type HeroTier = 'ultimate' | 'complete' | 'full';

const HERO_TIER_PREFIX: Record<HeroTier, string> = {
  ultimate: 'ultimate',
  complete: 'full-tutorbook',
  full: 'full-practice',
};

/** The plan code a hero poster opens for the selected profession (the allied umbrella is `allied-health` in a code). */
export function heroBundleCode(tier: HeroTier, profession: CourseCategoryId): string {
  return `${HERO_TIER_PREFIX[tier]}-${profession === 'other-allied-health' ? 'allied-health' : profession}`;
}

export type ExamFormatSaveState = 'idle' | 'saving' | 'saved' | 'error';

export interface BundleSelection {
  /** True once the auth state and the learner's saved goal are known, so the defaults cannot flip after paint. */
  ready: boolean;
  signedIn: boolean;
  /** The signed-in learner's own course category, or null for a visitor / a learner without a profession. */
  ownCategory: CourseCategoryId | null;
  profession: CourseCategoryId;
  setProfession: (profession: CourseCategoryId) => void;
  format: BundleExamFormat;
  /**
   * True once the exam format is actually known: chosen on this page, saved on the learner's goal, or remembered from an earlier
   * visit. The cards still preview Computer-Based before that, but a course is not added until it is (Final Master brief, 30 Oct
   * 2026: never silently default an undefined exam mode to Computer-Based; the server withholds the website Listening/Reading exams
   * until a computer mode is saved).
   */
  formatKnown: boolean;
  changeFormat: (format: BundleExamFormat) => void;
  formatSaveState: ExamFormatSaveState;
  /** Saves a stored visitor choice to an unset/unsure goal (no-op otherwise). Call right before adding to the cart. */
  applyFormatAtPurchase: () => void;
}

export function useBundleSelection(): BundleSelection {
  const { user, isAuthenticated, loading: authLoading } = useAuth();
  const queryClient = useQueryClient();
  const userId = user?.userId ?? '';
  const isLearner = isAuthenticated && user?.role === 'learner';
  // Shared, cached profile query (the dashboard and goals pages read the same key).
  const profileQuery = useUserProfileQuery(userId, { enabled: isLearner });
  const profile = profileQuery.data ?? null;

  const [professionChoice, setProfessionChoice] = useState<CourseCategoryId | null>(null);
  const [formatChoice, setFormatChoice] = useState<BundleExamFormat | null>(null);
  const [formatSaveState, setFormatSaveState] = useState<ExamFormatSaveState>('idle');

  const storedFormatRaw = useSyncExternalStore(subscribeStoredFormat, getStoredFormatSnapshot, getServerFormatSnapshot);
  const storedFormat = isExamFormat(storedFormatRaw) ? storedFormatRaw : null;

  const ownProfessionId = user?.activeProfessionId?.trim() || profile?.profession?.trim() || '';
  const ownCategory = useMemo<CourseCategoryId | null>(
    () => (isLearner && ownProfessionId ? resolveCourseCategory(ownProfessionId) : null),
    [isLearner, ownProfessionId],
  );
  const profession = professionChoice ?? ownCategory ?? 'medicine';

  const goalFormat = isLearner ? formatFromGoalMode(profile?.targetExamMode) : null;
  const format = formatChoice ?? goalFormat ?? storedFormat ?? 'computer';
  const formatKnown = formatChoice !== null || goalFormat !== null || storedFormat !== null;

  const saveFormatToGoals = useCallback(
    async (next: BundleExamFormat) => {
      if (!userId) return;
      setFormatSaveState('saving');
      try {
        // Only `targetExamMode` is sent; the goals PATCH leaves every other field as it is.
        const updated = await updateUserProfile({ targetExamMode: next });
        queryClient.setQueryData(queryKeys.profile.self(userId), updated);
        // The server tops up website Listening/Reading when a learner moves off Paper, so refresh what depends on it.
        void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.entitlement(userId) });
        void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.aiPackageCredits(userId) });
        void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.activeAccess(userId) });
        setFormatSaveState('saved');
      } catch {
        setFormatSaveState('error');
      }
    },
    [queryClient, userId],
  );

  const changeFormat = useCallback(
    (next: BundleExamFormat) => {
      setFormatChoice(next);
      writeStoredExamFormat(next);
      // A learner on `home` already stands for Computer-Based; do not overwrite that goal with `computer`.
      if (isLearner && profile && goalFormat !== next) {
        void saveFormatToGoals(next);
      } else {
        setFormatSaveState('idle');
      }
    },
    [goalFormat, isLearner, profile, saveFormatToGoals],
  );

  const applyFormatAtPurchase = useCallback(() => {
    if (!isLearner || !profile) return;
    // The format the cards showed is the one the purchase must be granted under: a choice made on this page (selector or
    // website link) always wins; an earlier visitor choice only fills a goal that was never set. Never the silent default.
    const chosen = formatChoice ?? (goalFormat === null ? storedFormat : null);
    if (chosen && chosen !== goalFormat) void saveFormatToGoals(chosen);
  }, [formatChoice, goalFormat, isLearner, profile, saveFormatToGoals, storedFormat]);

  // Website links carry the visitor's selection: /subscriptions?profession=nursing&format=paper (the deep link also
  // arrives through the sign-in/register `next`). Read once after mount so server and client markup match.
  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const requestedProfession = params.get('profession');
    const requestedFormat = params.get('format');
    if (requestedProfession && LINKABLE_PROFESSIONS.includes(requestedProfession)) {
      // Sync-to-URL on mount only; there is no earlier moment the browser location is readable.
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setProfessionChoice(requestedProfession as CourseCategoryId);
    }
    if (isExamFormat(requestedFormat)) {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setFormatChoice(requestedFormat);
      writeStoredExamFormat(requestedFormat);
    }
  }, []);

  return {
    ready: !authLoading && (!isLearner || !profileQuery.isPending),
    signedIn: isAuthenticated,
    ownCategory,
    profession,
    setProfession: setProfessionChoice,
    format,
    formatKnown,
    changeFormat,
    formatSaveState,
    applyFormatAtPurchase,
  };
}
