'use client';

import { useEffect, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { AlertTriangle, Camera, FileText, PenLine } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import {
  InsufficientCreditsModal,
  isInsufficientCreditsError,
  readInsufficientCreditsMessage,
} from '@/components/domain/InsufficientCreditsModal';
import { getWritingPaperAvailability, startWritingPaperAttempt } from '@/lib/writing/paper-api';
import type { WritingPaperAvailability } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';

export interface PaperStartDialogProps {
  open: boolean;
  scenarioId: string;
  caseTitle: string;
  onClose: () => void;
}

/**
 * Centered popup shown when a case is chosen in Paper-Based mode: timings, the credit rule, what to
 * prepare, and the start button. "Start Reading Time" creates the attempt (no credit is taken yet).
 */
export function PaperStartDialog({ open, scenarioId, caseTitle, onClose }: PaperStartDialogProps) {
  const t = useTranslations();
  const router = useRouter();
  const [availability, setAvailability] = useState<WritingPaperAvailability | null>(null);
  const [loading, setLoading] = useState(false);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [creditsMessage, setCreditsMessage] = useState<string | null>(null);
  // A ref, not state: a double-click lands before the re-render that disables the button.
  const startInFlight = useRef(false);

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
  }, [open, t]);

  const start = async () => {
    if (startInFlight.current || !scenarioId) return;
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
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.start.error.start')));
    }
  };

  const readingMinutes = availability ? Math.round(availability.readingSeconds / 60) : 5;
  const writingMinutes = availability ? Math.round(availability.writingSeconds / 60) : 40;
  const uploadMinutes = availability ? Math.round(availability.uploadSeconds / 60) : 15;
  const credits = availability?.creditsPerAssessment ?? 2;
  const disabledByServer = availability != null && !availability.enabled;
  const noneLeft = availability != null && !availability.unlimited && availability.remainingAssessments <= 0;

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

          <ul className="space-y-2 text-sm text-navy">
            <li className="flex items-start gap-2">
              <PenLine className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
              <span>{t('writing.paperMode.start.timings', { reading: readingMinutes, writing: writingMinutes })}</span>
            </li>
            <li className="flex items-start gap-2">
              <Camera className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
              <span>{t('writing.paperMode.start.uploadWindow', { minutes: uploadMinutes })}</span>
            </li>
            <li className="flex items-start gap-2">
              <FileText className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
              <span>
                <span className="font-semibold">{t('writing.paperMode.start.creditRule', { count: credits })}</span>
                {availability ? (
                  <span className="block text-xs text-muted">
                    {availability.unlimited
                      ? t('writing.paperMode.picker.unlimited')
                      : t('writing.paperMode.picker.remaining', { count: availability.remainingAssessments })}
                  </span>
                ) : null}
              </span>
            </li>
          </ul>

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

          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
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
            <Button onClick={() => void start()} loading={starting} disabled={loading || disabledByServer || starting}>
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
    </>
  );
}
