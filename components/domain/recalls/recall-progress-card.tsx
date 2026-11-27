'use client';

import { useState } from 'react';
import { CheckCircle2, ChevronRight, CloudOff, Loader2, RotateCcw } from 'lucide-react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Modal } from '@/components/ui/modal';
import { ProgressBar } from '@/components/ui/progress';
import type { RecallSyncState } from '@/hooks/use-recall-progress';
import type { RecallProgressWord, RecallSetProgress } from '@/lib/api';

const CTA_LABEL: Record<RecallSetProgress['state'], string> = {
  start: 'Start Learning',
  resume: 'Resume Learning',
  review: 'Review Again',
  empty: 'Start Learning',
};

function recallSetTitle(label: string) {
  return /recall/i.test(label) ? label : `${label} Recalls`;
}

/** Whole percent that never reads 0% after a studied word or 100% before the last one. */
function studiedPercent(studied: number, total: number) {
  if (total <= 0 || studied <= 0) return 0;
  if (studied >= total) return 100;
  return Math.min(99, Math.max(1, Math.round((studied / total) * 100)));
}

export function RecallSyncStatus({ state, pendingCount }: { state: RecallSyncState; pendingCount: number }) {
  return (
    <p role="status" className="inline-flex items-center gap-1.5 text-xs text-muted">
      {state === 'saving' && (
        <>
          <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
          Saving…
        </>
      )}
      {state === 'saved' && (
        <>
          <CheckCircle2 className="h-3.5 w-3.5 text-success-strong" aria-hidden="true" />
          Saved
        </>
      )}
      {state === 'offline' && (
        <>
          <CloudOff className="h-3.5 w-3.5 text-warning-strong" aria-hidden="true" />
          {pendingCount > 0
            ? `Offline: ${pendingCount} ${pendingCount === 1 ? 'save' : 'saves'} waiting, sent when you reconnect`
            : 'Offline: showing your last saved place'}
        </>
      )}
    </p>
  );
}

export interface RecallProgressCardProps {
  set: RecallSetProgress;
  /** Reset is offered only while this set is the selected one, never from "All". */
  allowReset: boolean;
  /** A word whose spelling is being practised: its name must not appear here. */
  maskedTermId: string | null;
  resuming: boolean;
  syncState: RecallSyncState;
  pendingCount: number;
  onResume: () => void;
  onReset: () => Promise<void>;
}

/**
 * "Your progress" card for one recall set: studied count, last studied and next
 * word, and the single primary Start / Resume / Review action.
 */
export function RecallProgressCard({
  set,
  allowReset,
  maskedTermId,
  resuming,
  syncState,
  pendingCount,
  onResume,
  onReset,
}: RecallProgressCardProps) {
  const [confirmingReset, setConfirmingReset] = useState(false);
  const [resetting, setResetting] = useState(false);
  const title = recallSetTitle(set.label);
  const percent = studiedPercent(set.studied, set.total);
  const hasHistory = set.studied > 0 || Boolean(set.lastStudiedAt);

  const name = (word: RecallProgressWord) =>
    word.termId === maskedTermId ? 'hidden while you practise its spelling' : word.term;

  async function confirmReset() {
    setResetting(true);
    try {
      await onReset();
      setConfirmingReset(false);
      toast.success(`Progress reset for ${title}`);
    } catch {
      toast.error('Could not reset progress. Check your connection and try again.');
    } finally {
      setResetting(false);
    }
  }

  return (
    <Card className="space-y-3">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
        <h3 className="text-sm font-bold text-navy">
          Your progress <span aria-hidden="true">|</span> {title}
        </h3>
        <p className="text-sm font-semibold tabular-nums text-primary">
          {set.studied} / {set.total} studied ({percent}%)
        </p>
      </div>
      <ProgressBar
        value={set.studied}
        max={Math.max(1, set.total)}
        ariaLabel={`${title}: ${set.studied} of ${set.total} words studied`}
      />

      {set.total === 0 ? (
        <p className="text-sm text-muted">No words from this set are included in your access yet.</p>
      ) : (
        <>
          <div className="space-y-0.5">
            {set.lastStudied && <p className="text-xs text-muted">Last studied: {name(set.lastStudied)}</p>}
            {set.state === 'review' && <p className="text-xs text-muted">You have studied every word.</p>}
            {set.next && <p className="text-sm font-bold text-navy">Next: {name(set.next)}</p>}
          </div>
          <Button variant="primary" fullWidth loading={resuming} onClick={onResume}>
            {CTA_LABEL[set.state]}
            <ChevronRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
          </Button>
        </>
      )}

      <div className="flex flex-wrap items-center justify-between gap-2">
        <RecallSyncStatus state={syncState} pendingCount={pendingCount} />
        {allowReset && hasHistory && (
          <Button variant="ghost" size="xs" className="ms-auto" onClick={() => setConfirmingReset(true)}>
            <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />
            Reset progress
          </Button>
        )}
      </div>

      <Modal open={confirmingReset} onClose={() => setConfirmingReset(false)} title="Reset progress?" size="sm">
        <div className="space-y-4">
          <p className="text-sm text-muted">
            This clears the studied words and saved place for <strong className="text-navy">{title}</strong> only.
            Your other recall sets, favourites and spelling history are kept. This cannot be undone.
          </p>
          <div className="flex flex-col gap-2 sm:flex-row sm:justify-end">
            <Button variant="outline" onClick={() => setConfirmingReset(false)} disabled={resetting}>
              Cancel
            </Button>
            <Button variant="destructive" loading={resetting} onClick={() => void confirmReset()}>
              Reset progress
            </Button>
          </div>
        </div>
      </Modal>
    </Card>
  );
}
