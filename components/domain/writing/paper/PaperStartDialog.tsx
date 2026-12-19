'use client';

import { useEffect, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { AlertTriangle, Camera, FileText, PenLine } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import {
  InsufficientCreditsModal,
  isInsufficientCreditsError,
  readInsufficientCreditsMessage,
} from '@/components/domain/InsufficientCreditsModal';
import { getWritingPaperAvailability, startWritingPaperAttempt } from '@/lib/writing/paper-api';
import { useUnfinishedAttemptGate } from '@/components/domain/attempts/unfinished-attempt';
import type { WritingPaperAvailability } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';

export interface PaperStartDialogProps {
  open: boolean;
  scenarioId: string;
  caseTitle: string;
  /** The learner's free sample: no Writing credit is used, so the credit rule and balance are not shown. */
  freeSample?: boolean;
  onClose: () => void;
}

/**
 * Centered popup shown when a case is chosen in Paper-Based mode: timings, the credit rule, what to
 * prepare, and the start button. "Start Reading Time" creates the attempt (no credit is taken yet).
 */
export function PaperStartDialog({ open, scenarioId, caseTitle, freeSample = false, onClose }: PaperStartDialogProps) {
  const t = useTranslations();
  const router = useRouter();
  const [availability, setAvailability] = useState<WritingPaperAvailability | null>(null);
  const [loading, setLoading] = useState(false);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [creditsMessage, setCreditsMessage] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  // A ref, not state: a double-click lands before the re-render that disables the button.
  const startInFlight = useRef(false);
  // One modal for every subtest: what is open, how long is left, and what to do about it.
  const {
    check: checkUnfinishedAttempt,
    handleStartError: handleUnfinishedStartError,
    dialog: unfinishedAttemptDialog,
  } = useUnfinishedAttemptGate('writing');

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setLoading(true);
    setError(null);
    getWritingPaperAvailability()
      .then((result) => {
        if (!cancelled) setAvailability(result);
      })
      .catch((err) => {
        if (!cancelled) setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.start.error.availability')));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [open, t, reloadKey]);

  const start = async () => {
    if (startInFlight.current || !scenarioId) return;
    // An open letter on another case blocks this one: show it and let the learner act on it.
    if (!(await checkUnfinishedAttempt({ excludeKey: scenarioId }))) return;
    startInFlight.current = true;
    setStarting(true);
    setError(null);
    try {
      const attempt = await startWritingPaperAttempt(scenarioId);
      router.push(`/writing/paper/attempt/${encodeURIComponent(attempt.id)}`);
      // Stay in the "starting" state until the route changes: a second click must not start twice.
    } catch (err) {
      startInFlight.current = false;
      setStarting(false);
      if (isInsufficientCreditsError(err)) {
        setCreditsMessage(readInsufficientCreditsMessage(err));
        return;
      }
      if (await handleUnfinishedStartError(err, { excludeKey: scenarioId })) {
        onClose();
        return;
      }
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.start.error.start')));
    }
  };

  const disabledByServer = availability != null && !availability.enabled;
  // The Free Practice Campaign covers the learner: the server decides at start, so no "none left" warning and no credit rule here.
  const noneLeft = !freeSample && availability != null && !availability.freePractice && !availability.unlimited && availability.remainingAssessments <= 0;

  return (
    <>
      <Modal
        open={open && !creditsMessage}
        onClose={() => {
          if (!starting) onClose();
        }}
        title={t('writing.paperMode.start.title')}
        size="md"
      >
        <div className="space-y-4">
          <div>
            <p className="eyebrow text-muted">{t('writing.paperMode.start.caseLabel')}</p>
            {/* The case title is OET-authored English content. */}
            <p className="text-base font-bold text-navy" dir="ltr">{caseTitle}</p>
            <p className="mt-1 text-sm text-muted">{t('writing.paperMode.helper')}</p>
          </div>

          {/* The timings and credit rule come from the server settings: never show guessed numbers. */}
          {availability ? (
            <ul className="space-y-2 text-sm text-navy">
              <li className="flex items-start gap-2">
                <PenLine className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                <span>
                  {t('writing.paperMode.start.timings', {
                    reading: Math.round(availability.readingSeconds / 60),
                    writing: Math.round(availability.writingSeconds / 60),
                  })}
                </span>
              </li>
              <li className="flex items-start gap-2">
                <Camera className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                <span>{t('writing.paperMode.start.uploadWindow', { minutes: Math.round(availability.uploadSeconds / 60) })}</span>
              </li>
              {freeSample || !availability.freePractice || availability.unlimited || availability.remainingAssessments > 0 ? (
                <li className="flex items-start gap-2">
                  <FileText className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                  {freeSample ? (
                    <span className="font-semibold" data-testid="paper-free-sample-note">{t('freeSample.writing.paperNote')}</span>
                  ) : (
                    <span>
                      {/* A covered start is funded by the free-practice allowance first, so the credit rule is not described; the paid balance is. */}
                      {availability.freePractice ? null : (
                        <span className="font-semibold">{t('writing.paperMode.start.creditRule', { count: availability.creditsPerAssessment })}</span>
                      )}
                      <span className={availability.freePractice ? undefined : 'block text-xs text-muted'}>
                        {availability.unlimited
                          ? t('writing.paperMode.picker.unlimited')
                          : t('writing.paperMode.picker.remaining', { count: availability.remainingAssessments })}
                      </span>
                    </span>
                  )}
                </li>
              ) : null}
            </ul>
          ) : loading ? (
            <Skeleton lines={3} />
          ) : null}

          <section aria-labelledby="paper-start-checklist" className="rounded-xl border border-border bg-background-light p-3">
            <h3 id="paper-start-checklist" className="text-sm font-bold text-navy">{t('writing.paperMode.start.checklistTitle')}</h3>
            <ul className="mt-2 list-disc space-y-1 ps-5 text-sm text-navy">
              <li>{t('writing.paperMode.start.checklist.paper')}</li>
              <li>{t('writing.paperMode.start.checklist.pen')}</li>
              <li>{t('writing.paperMode.start.checklist.camera')}</li>
              <li>{t('writing.paperMode.start.checklist.light')}</li>
            </ul>
          </section>

          <div className="flex items-start gap-2 rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm text-warning-strong">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
            <p>{t('writing.paperMode.start.patientWarning')}</p>
          </div>

          {error ? (
            <InlineAlert
              variant="error"
              action={availability === null ? (
                <Button size="sm" variant="outline" onClick={() => setReloadKey((key) => key + 1)}>{t('writing.paperMode.retry')}</Button>
              ) : undefined}
            >
              {error}
            </InlineAlert>
          ) : null}
          {disabledByServer ? (
            <InlineAlert variant="warning">{availability?.disabledReason ?? t('writing.paperMode.picker.unavailable')}</InlineAlert>
          ) : null}
          {noneLeft && !disabledByServer ? (
            <InlineAlert variant="warning" live="polite">{t('writing.paperMode.start.noneLeft')}</InlineAlert>
          ) : null}

          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="outline" onClick={onClose} disabled={starting}>
              {t('writing.paperMode.start.cancel')}
            </Button>
            <Button onClick={() => void start()} loading={starting} disabled={loading || availability === null || disabledByServer || starting}>
              {t('writing.paperMode.start.startReading')}
            </Button>
          </div>
        </div>
      </Modal>

      <InsufficientCreditsModal
        open={open && creditsMessage !== null}
        message={creditsMessage ?? ''}
        onClose={() => {
          setCreditsMessage(null);
          onClose();
        }}
      />

      {unfinishedAttemptDialog}
    </>
  );
}
