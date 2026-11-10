'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { Check, CheckCircle2 } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { LearnerSkeleton } from '@/components/domain/learner-skeletons';
import type { WritingPaperState } from '@/lib/writing/paper-types';
import { cn } from '@/lib/utils';
import { usePaperAttempt } from './paper-utils';
import { PaperTranscriptCheck } from './PaperTranscriptCheck';

const STEPS = ['uploaded', 'checking', 'reading', 'assessing', 'ready'] as const;

/** Which of the five steps a state sits on (the exceptions keep the step they interrupted). */
const STEP_INDEX: Partial<Record<WritingPaperState, number>> = {
  checking_image: 1,
  needs_reupload: 1,
  reading_handwriting: 2,
  verification_needed: 2,
  check_transcript: 2,
  temporary_delay: 2,
  unable_to_assess: 2,
  assessing: 3,
};

const FIRST_POLL_MS = 4000;
const SLOW_POLL_MS = 15000;
const SLOW_AFTER_MS = 90_000;

/** States where the candidate is still in the timed/upload flow: the attempt page owns them. */
const IN_FLOW: ReadonlySet<WritingPaperState> = new Set(['reading', 'writing', 'upload', 'late_upload']);
const FINAL: ReadonlySet<WritingPaperState> = new Set(['unable_to_assess', 'abandoned', 'expired']);

/** After submit: where the letter is in the pipeline, always with a reason and a next step. */
export function PaperStatusView({ attemptId }: { attemptId: string }) {
  const t = useTranslations();
  const router = useRouter();
  const [intervalMs, setIntervalMs] = useState<number | null>(FIRST_POLL_MS);
  const { attempt, error, loading, refresh } = usePaperAttempt(attemptId, intervalMs);

  // Poll quickly at first, then relax.
  useEffect(() => {
    const timer = window.setTimeout(() => setIntervalMs((current) => (current ? SLOW_POLL_MS : current)), SLOW_AFTER_MS);
    return () => window.clearTimeout(timer);
  }, []);

  const state = attempt?.state ?? null;
  const submissionId = attempt?.submissionId ?? null;

  // Stop polling once nothing more will change.
  useEffect(() => {
    if (submissionId || (state && FINAL.has(state))) setIntervalMs(null);
  }, [state, submissionId]);

  // A submission exists: the existing grading page takes over.
  useEffect(() => {
    if (submissionId) router.replace(`/writing/submissions/${encodeURIComponent(submissionId)}/grading`);
  }, [submissionId, router]);

  // Still writing or uploading: go back to the attempt itself.
  useEffect(() => {
    if (state && IN_FLOW.has(state)) router.replace(`/writing/paper/attempt/${encodeURIComponent(attemptId)}`);
  }, [state, attemptId, router]);

  if (!attempt) {
    if (loading) return <LearnerSkeleton variant="list" />;
    const missing = (error as { status?: number } | null)?.status === 404;
    return (
      <div className="mx-auto max-w-xl py-8">
        <InlineAlert
          variant="error"
          action={
            <div className="flex flex-wrap gap-2">
              {missing ? null : <Button size="sm" onClick={() => void refresh()}>{t('writing.paperMode.retry')}</Button>}
              <Button asChild size="sm" variant="outline"><Link href="/writing">{t('writing.paperMode.status.backToWriting')}</Link></Button>
            </div>
          }
        >
          {missing ? t('writing.paperMode.status.notFound') : t('writing.paperMode.status.loadError')}
        </InlineAlert>
      </div>
    );
  }

  const current = attempt.state;
  const stepIndex = submissionId ? 3 : STEP_INDEX[current] ?? 1;
  const isFinal = FINAL.has(current);
  const needsReupload = current === 'needs_reupload';
  const needsCheck = current === 'check_transcript';
  const alertVariant =
    current === 'unable_to_assess' ? 'error'
    : current === 'needs_reupload' || current === 'temporary_delay' || current === 'check_transcript' ? 'warning'
    : 'info';
  const stateLabel = submissionId ? t('writing.paperMode.status.state.assessing') : t(`writing.paperMode.status.state.${current}`);
  const message = attempt.message ?? t(`writing.paperMode.status.message.${submissionId ? 'assessing' : current}`);
  const showSteps = !isFinal || current === 'unable_to_assess';

  return (
    <div className="mx-auto max-w-2xl space-y-4" data-testid="paper-status">
      {current !== 'abandoned' && current !== 'expired' ? (
      <Card padding="lg" className="space-y-4 text-center">
        <span className="mx-auto flex h-14 w-14 items-center justify-center rounded-full bg-lavender text-primary" aria-hidden="true">
          <CheckCircle2 className="h-7 w-7" />
        </span>
        <div>
          <Badge variant="muted" size="sm">{t('writing.paperMode.badge')}</Badge>
          <h1 className="mt-2 text-xl font-bold text-navy">{t('writing.paperMode.status.title')}</h1>
          <p className="mt-1 text-sm text-muted">{t('writing.paperMode.status.accepted')}</p>
        </div>
      </Card>
      ) : null}

      {/* Every state shows a reason and a next action: the status never just spins. */}
      <div aria-live="polite" className="space-y-3">
        <InlineAlert variant={alertVariant} live="polite" title={stateLabel}>
          <p>{message}</p>
          {attempt.nextAction ? <p className="mt-1 font-semibold">{attempt.nextAction}</p> : null}
        </InlineAlert>
        {error && !loading ? (
          <p className="text-xs text-muted" role="status">{t('writing.paperMode.status.refreshFailed')}</p>
        ) : null}
      </div>

      {needsCheck ? (
        <PaperTranscriptCheck
          attemptId={attempt.id}
          onDone={() => {
            setIntervalMs(FIRST_POLL_MS);
            void refresh();
          }}
        />
      ) : null}

      {showSteps ? (
        <Card padding="md">
          <ol className="space-y-3" aria-label={t('writing.paperMode.status.stepsLabel')}>
            {STEPS.map((step, index) => {
              const done = index < stepIndex;
              const active = index === stepIndex;
              return (
                <li key={step} className="flex items-center gap-3" aria-current={active ? 'step' : undefined}>
                  <span
                    className={cn(
                      'flex h-8 w-8 shrink-0 items-center justify-center rounded-full border text-xs font-bold',
                      done && 'border-primary bg-primary text-white dark:bg-violet-700',
                      active && 'border-primary bg-primary/10 text-primary',
                      !done && !active && 'border-border bg-background-light text-muted',
                    )}
                    aria-hidden="true"
                  >
                    {done ? <Check className="h-4 w-4" /> : index + 1}
                  </span>
                  <span className={cn('text-sm', active ? 'font-bold text-navy' : done ? 'text-navy' : 'text-muted')}>
                    {t(`writing.paperMode.status.step.${step}`)}
                    <span className="sr-only">
                      {done ? ` - ${t('writing.paperMode.status.stepDone')}` : active ? ` - ${t('writing.paperMode.status.stepCurrent')}` : ''}
                    </span>
                  </span>
                </li>
              );
            })}
          </ol>
          {!isFinal && !needsReupload && !needsCheck ? (
            <p className="mt-4 text-xs text-muted">{t(current === 'verification_needed' ? 'writing.paperMode.status.leaveNoteHeld' : 'writing.paperMode.status.leaveNote')}</p>
          ) : null}
        </Card>
      ) : null}

      <div className="flex flex-col gap-2 sm:flex-row sm:justify-center">
        {needsReupload ? (
          <Button asChild>
            <Link href={`/writing/paper/attempt/${encodeURIComponent(attempt.id)}`}>{t('writing.paperMode.status.replacePages')}</Link>
          </Button>
        ) : null}
        <Button asChild variant={needsReupload ? 'outline' : 'primary'}>
          <Link href="/submissions?subtest=writing">{t('writing.paperMode.status.mySubmissions')}</Link>
        </Button>
        {isFinal ? (
          <Button asChild variant="outline"><Link href="/writing">{t('writing.paperMode.status.backToWriting')}</Link></Button>
        ) : null}
      </div>
    </div>
  );
}
