'use client';

import { useEffect, useState } from 'react';
import { ClipboardCheck, Clock3, Headphones, Mic } from 'lucide-react';
import { LearnerSurfaceCard } from '@/components/domain';
import { loadPlacementAccess } from '@/hooks/use-placement-access';
import {
  fetchPlacementActiveSession,
  fetchPlacementHistory,
  fetchPlacementSessionState,
  isPlacementNotFoundError,
  readStoredPlacementSession,
  writeStoredPlacementSession,
  type PlacementHistoryItem,
} from '@/lib/api/placement';
import type { LearnerSurfaceCardModel } from '@/lib/learner-surface';

type CardState =
  | { kind: 'start' }
  | { kind: 'continue'; latest: PlacementHistoryItem | null }
  | { kind: 'results'; latest: PlacementHistoryItem };

/** The server knows the learner's unfinished attempt on any device; the local
 *  key is only the fallback for when that answer cannot be had. The test page
 *  follows the same rule, so the card and the page always agree: a server answer
 *  of "no open attempt" also clears a stale local key. */
async function hasOpenAttempt(): Promise<boolean> {
  try {
    const active = await fetchPlacementActiveSession();
    writeStoredPlacementSession(active ? active.session_id : null);
    return active !== null;
  } catch {
    // Fall back to this browser's stored attempt below.
  }
  const sessionId = readStoredPlacementSession();
  if (!sessionId) return false;
  try {
    return !(await fetchPlacementSessionState(sessionId)).has_result;
  } catch (error) {
    if (isPlacementNotFoundError(error)) writeStoredPlacementSession(null);
    return false;
  }
}

function formatDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? ''
    : date.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}

function toModel(state: CardState): LearnerSurfaceCardModel {
  const base = {
    kind: 'navigation',
    sourceType: 'frontend_status',
    accent: 'indigo',
    eyebrow: 'Placement test',
    eyebrowIcon: ClipboardCheck,
  } as const;

  if (state.kind === 'continue') {
    return {
      ...base,
      statusLabel: 'In progress',
      title: 'Continue your placement test',
      description: 'Your answers are saved. Pick up where you left off.',
      metaItems: [{ icon: Clock3, label: 'Saves as you go' }],
      primaryAction: { label: 'Continue', href: '/placement-test' },
      secondaryAction: state.latest
        ? { label: 'View Placement Test Results', href: `/placement-test/results/${encodeURIComponent(state.latest.id)}`, variant: 'secondary' }
        : undefined,
    };
  }

  if (state.kind === 'results') {
    const date = formatDate(state.latest.createdAt);
    const resultHref = `/placement-test/results/${encodeURIComponent(state.latest.id)}`;
    if (state.latest.processing) {
      return {
        ...base,
        statusLabel: 'Being assessed',
        title: 'Your placement test is being assessed',
        description: 'Your responses are being assessed. Your Indicative CEFR Placement Estimate appears in a moment.',
        metaItems: [{ icon: Clock3, label: date ? `Attempt ${date}` : 'Saved to your profile' }],
        primaryAction: { label: 'View Placement Test Results', href: resultHref },
      };
    }
    return {
      ...base,
      statusLabel: state.latest.status === 'completed' ? 'Completed' : 'Partial result',
      title: 'Your placement test results',
      description: `Your Indicative CEFR Placement Estimate${date ? ` from ${date}` : ''} is saved to your profile. Retake it any time to track progress.`,
      metaItems: [{ icon: Clock3, label: date ? `Last attempt ${date}` : 'Saved to your profile' }],
      primaryAction: { label: 'View Placement Test Results', href: resultHref },
      secondaryAction: { label: 'Retake', href: '/placement-test', variant: 'secondary' },
    };
  }

  return {
    ...base,
    statusLabel: 'Not started',
    title: 'Free English placement test',
    description:
      'Reading, Listening, Speaking and Writing, with a grammar and vocabulary diagnostic. An Indicative CEFR Placement Estimate from Pre-A1 to C2. Suitable for General English, IELTS, TOEFL, PTE and OET learners.',
    metaItems: [
      { icon: Clock3, label: 'About 60–85 minutes' },
      { icon: Headphones, label: 'Headphones' },
      { icon: Mic, label: 'Microphone' },
    ],
    primaryAction: { label: 'Start Placement Test', href: '/placement-test' },
  };
}

/**
 * Dashboard entry for the free placement test: Start / Continue / View
 * Results. Renders nothing unless the learner can open the test, and loads
 * independently so it can never delay or break the rest of the dashboard.
 */
export function PlacementDashboardCard({ className }: { className?: string }) {
  const [state, setState] = useState<CardState | null>(null);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      if (!(await loadPlacementAccess())) return;
      const [history, open] = await Promise.all([
        fetchPlacementHistory().catch(() => [] as PlacementHistoryItem[]),
        hasOpenAttempt(),
      ]);
      if (cancelled) return;
      const latest = history[0] ?? null;
      if (open) setState({ kind: 'continue', latest });
      else if (latest) setState({ kind: 'results', latest });
      else setState({ kind: 'start' });
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  if (!state) return null;
  return <LearnerSurfaceCard card={toModel(state)} className={className} />;
}
