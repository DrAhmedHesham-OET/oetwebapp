'use client';

import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { useFocusExitGuard } from '@/components/layout/focus-exit';
import { LearnerSkeleton } from '@/components/domain/learner-skeletons';
import { PaperTimedDesk } from '@/components/domain/writing/paper/PaperTimedDesk';
import { PaperTimeUpDialog } from '@/components/domain/writing/paper/PaperTimeUpDialog';
import { PaperUploadStage } from '@/components/domain/writing/paper/PaperUploadStage';
import { usePaperAttempt } from '@/components/domain/writing/paper/paper-utils';
import { finishWritingPaperWriting } from '@/lib/writing/paper-api';
import type { WritingPaperState } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';

/** Everything after "Submit for Assessment" lives on the status page. */
const POST_SUBMIT: ReadonlySet<WritingPaperState> = new Set([
  'checking_image',
  'reading_handwriting',
  'verification_needed',
  'check_transcript',
  'assessing',
  'temporary_delay',
  'unable_to_assess',
  'abandoned',
  'expired',
]);

/** Reading and writing re-sync every 30 s; the upload stage watches more closely (pages from a phone). */
const DESK_POLL_MS = 30_000;
const UPLOAD_POLL_MS = 10_000;

export default function WritingPaperAttemptPage() {
  const t = useTranslations();
  const router = useRouter();
  const params = useParams<{ id: string }>();
  const attemptId = String(params?.id ?? '');

  const [pollMs, setPollMs] = useState(DESK_POLL_MS);
  const { attempt, setAttempt, error, loading, refresh } = usePaperAttempt(attemptId, pollMs);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [finishing, setFinishing] = useState(false);
  const [finishError, setFinishError] = useState<string | null>(null);
  const [timeUpOpen, setTimeUpOpen] = useState(false);
  const previousPhase = useRef<string | null>(null);
  const finishedEarly = useRef(false);
  const finishInFlight = useRef(false);

  const phase = attempt?.phase ?? null;
  const state = attempt?.state ?? null;
  const inTimedPhase = phase === 'reading' || phase === 'writing';
  const postSubmit = state !== null && POST_SUBMIT.has(state);

  // The leave-confirmation applies for as long as the attempt is still ours to finish.
  useFocusExitGuard({
    live: attempt !== null && !postSubmit,
    title: t('writing.paperMode.attempt.leaveTitle'),
    description: t('writing.paperMode.attempt.leaveBody'),
    confirmLabel: t('writing.paperMode.attempt.leaveConfirm'),
    cancelLabel: t('writing.paperMode.attempt.leaveStay'),
  });

  useEffect(() => {
    if (phase) setPollMs(phase === 'reading' || phase === 'writing' ? DESK_POLL_MS : UPLOAD_POLL_MS);
  }, [phase]);

  // Writing time ran out (not an early finish): block with the notice before the upload stage.
  useEffect(() => {
    if (!phase) return;
    const was = previousPhase.current;
    previousPhase.current = phase;
    if (was === 'writing' && (phase === 'upload' || phase === 'late_upload') && !finishedEarly.current) {
      setTimeUpOpen(true);
    }
  }, [phase]);

  // The finish confirmation never outlives the timed phase (time can run out while it is open).
  useEffect(() => {
    if (!inTimedPhase) setConfirmOpen(false);
  }, [inTimedPhase]);

  // Submitted already (or over): the status page owns it.
  useEffect(() => {
    if (postSubmit && attemptId) router.replace(`/writing/paper/status/${encodeURIComponent(attemptId)}`);
  }, [postSubmit, attemptId, router]);

  const finishWriting = async () => {
    if (finishInFlight.current) return;
    finishInFlight.current = true;
    setFinishing(true);
    setFinishError(null);
    try {
      const next = await finishWritingPaperWriting(attemptId);
      finishedEarly.current = true;
      setAttempt(next);
      setConfirmOpen(false);
    } catch (err) {
      setFinishError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.attempt.finishError')));
    } finally {
      finishInFlight.current = false;
      setFinishing(false);
    }
  };

  if (!attempt) {
    if (loading) return <LearnerSkeleton variant="list" />;
    const missing = (error as { status?: number } | null)?.status === 404;
    return (
      <div className="mx-auto max-w-xl py-8">
        <InlineAlert
          variant="error"
          title={t('writing.paperMode.attempt.loadErrorTitle')}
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

  if (postSubmit) return <LearnerSkeleton variant="list" />;

  return (
    <>
      {inTimedPhase ? (
        <PaperTimedDesk attempt={attempt} onRefresh={() => void refresh()} onFinish={() => setConfirmOpen(true)} />
      ) : (
        <PaperUploadStage
          attempt={attempt}
          onAttemptChange={setAttempt}
          onRefresh={() => void refresh()}
          onSubmitted={() => router.replace(`/writing/paper/status/${encodeURIComponent(attemptId)}`)}
        />
      )}

      <Modal
        open={confirmOpen}
        onClose={() => {
          if (!finishing) setConfirmOpen(false);
        }}
        title={t('writing.paperMode.attempt.finishTitle')}
        size="sm"
      >
        <div className="space-y-4">
          <p className="text-sm leading-6 text-navy">{t('writing.paperMode.attempt.finishBody')}</p>
          {finishError ? <InlineAlert variant="error">{finishError}</InlineAlert> : null}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="outline" onClick={() => setConfirmOpen(false)} disabled={finishing}>
              {t('writing.paperMode.attempt.keepWriting')}
            </Button>
            <Button onClick={() => void finishWriting()} loading={finishing}>
              {t('writing.paperMode.desk.finish')}
            </Button>
          </div>
        </div>
      </Modal>

      <PaperTimeUpDialog open={timeUpOpen} onContinue={() => setTimeUpOpen(false)} />
    </>
  );
}
