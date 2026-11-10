'use client';

import { useEffect, useState } from 'react';
import { useTranslations } from 'next-intl';
import { Flag, Images, Minus, PenLine, Plus, ScrollText } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Modal } from '@/components/ui/modal';
import { getWritingPaperAttemptBySubmission, getWritingPaperTranscript } from '@/lib/writing/paper-api';
import type { WritingPaperAttempt, WritingPaperTranscript } from '@/lib/writing/paper-types';
import { cn } from '@/lib/utils';
import { usePaperPageUrl } from './paper-utils';
import { CorrectTranscriptDialog } from './CorrectTranscriptDialog';
import { ReportTranscriptionErrorDialog } from './ReportTranscriptionErrorDialog';

export interface PaperSubmissionCardProps {
  submissionId: string;
  /** `submission.inputSource`; the card only renders for `paper-ocr`. Undefined while the submission loads. */
  inputSource: string | null | undefined;
  className?: string;
}

const ZOOM_STEPS = [1, 1.5, 2, 3] as const;

function OriginalPagesViewer({ open, attempt, onClose }: { open: boolean; attempt: WritingPaperAttempt; onClose: () => void }) {
  const t = useTranslations();
  const [index, setIndex] = useState(0);
  const [zoomIndex, setZoomIndex] = useState(0);
  const page = attempt.pages[index] ?? null;
  const { url, failed } = usePaperPageUrl(attempt.id, open && page ? page.id : null);
  const zoom = ZOOM_STEPS[zoomIndex];

  return (
    <Modal open={open} onClose={onClose} title={t('writing.paperMode.card.viewerTitle')} size="lg">
      <div className="space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap gap-1" role="group" aria-label={t('writing.paperMode.card.pageSwitcher')}>
            {attempt.pages.map((p, i) => (
              <Button
                key={p.id}
                size="sm"
                variant={i === index ? 'primary' : 'outline'}
                aria-pressed={i === index}
                onClick={() => {
                  setIndex(i);
                  setZoomIndex(0);
                }}
              >
                {t('writing.paperMode.upload.pageLabel', { page: p.pageNo })}
              </Button>
            ))}
          </div>
          <div className="flex items-center gap-1" role="group" aria-label={t('writing.paperMode.card.zoom')}>
            <Button size="sm" variant="outline" disabled={zoomIndex === 0} onClick={() => setZoomIndex((z) => Math.max(0, z - 1))} aria-label={t('writing.paperMode.card.zoomOut')}>
              <Minus className="h-4 w-4" aria-hidden="true" />
            </Button>
            <span className="min-w-12 text-center text-xs font-semibold tabular-nums text-muted" dir="ltr">{Math.round(zoom * 100)}%</span>
            <Button size="sm" variant="outline" disabled={zoomIndex === ZOOM_STEPS.length - 1} onClick={() => setZoomIndex((z) => Math.min(ZOOM_STEPS.length - 1, z + 1))} aria-label={t('writing.paperMode.card.zoomIn')}>
              <Plus className="h-4 w-4" aria-hidden="true" />
            </Button>
          </div>
        </div>
        <div className="max-h-[65vh] overflow-auto rounded-lg border border-border bg-background-light">
          {url ? (
            // eslint-disable-next-line @next/next/no-img-element
            <img
              src={url}
              alt={t('writing.paperMode.upload.pageAlt', { page: page?.pageNo ?? index + 1 })}
              style={{ width: `${zoom * 100}%`, maxWidth: 'none' }}
              className="block"
            />
          ) : (
            <p className="p-6 text-center text-sm text-muted">{failed ? t('writing.paperMode.card.pageUnavailable') : t('writing.paperMode.desk.loading')}</p>
          )}
        </div>
      </div>
    </Modal>
  );
}

/**
 * Results / detail card for a handwritten letter: the Paper-Based label, the original pages, the
 * read-only text that was assessed, and a way to report a transcription error.
 */
export function PaperSubmissionCard({ submissionId, inputSource, className }: PaperSubmissionCardProps) {
  const t = useTranslations();
  const isPaper = inputSource === 'paper-ocr';
  const [attempt, setAttempt] = useState<WritingPaperAttempt | null>(null);
  const [viewerOpen, setViewerOpen] = useState(false);
  const [reportOpen, setReportOpen] = useState(false);
  const [transcriptOpen, setTranscriptOpen] = useState(false);
  const [transcript, setTranscript] = useState<WritingPaperTranscript | null>(null);
  const [transcriptError, setTranscriptError] = useState(false);
  const [correctOpen, setCorrectOpen] = useState(false);

  // 404 simply means "not a paper attempt"; any other failure leaves the card out too (it is a bonus block).
  useEffect(() => {
    if (!isPaper || !submissionId) return;
    let cancelled = false;
    getWritingPaperAttemptBySubmission(submissionId)
      .then((result) => {
        if (!cancelled) setAttempt(result);
      })
      .catch(() => {
        if (!cancelled) setAttempt(null);
      });
    return () => {
      cancelled = true;
    };
  }, [isPaper, submissionId]);

  // The transcript also carries the status of a correction, so it is read as soon as it exists.
  useEffect(() => {
    if (!attempt?.transcriptAvailable) return;
    let cancelled = false;
    getWritingPaperTranscript(attempt.id)
      .then((result) => {
        if (!cancelled) setTranscript(result);
      })
      .catch(() => {
        if (!cancelled) setTranscriptError(true);
      });
    return () => {
      cancelled = true;
    };
  }, [attempt?.id, attempt?.transcriptAvailable]);

  const correctionStatus = transcript?.correctionStatus ?? 'none';
  const correctionPending = correctionStatus === 'pending' || correctionStatus === 'submitted';
  const canCorrect = Boolean(transcript) && !correctionPending && (transcript?.correctionsLeft ?? 0) > 0;

  const toggleTranscript = () => {
    const next = !transcriptOpen;
    setTranscriptOpen(next);
    if (next && !transcript && attempt) {
      setTranscriptError(false);
      getWritingPaperTranscript(attempt.id)
        .then(setTranscript)
        .catch(() => setTranscriptError(true));
    }
  };

  if (!isPaper || !attempt) return null;

  return (
    <>
      <Card padding="lg" className={cn('space-y-4', className)} data-testid="paper-submission-card" aria-labelledby="paper-submission-heading" role="region">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="paper-submission-heading" className="text-base font-bold text-navy">{t('writing.paperMode.card.title')}</h2>
          <Badge variant="info" size="sm">{t('writing.paperMode.badge')}</Badge>
        </div>
        <p className="text-sm text-muted">{t('writing.paperMode.card.body')}</p>

        <div className="flex flex-wrap gap-2">
          {attempt.pages.length > 0 ? (
            <Button variant="outline" size="sm" onClick={() => setViewerOpen(true)}>
              <Images className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.card.viewPages')}
            </Button>
          ) : null}
          {attempt.transcriptAvailable ? (
            <Button variant="outline" size="sm" onClick={toggleTranscript} aria-expanded={transcriptOpen} aria-controls="paper-transcript-panel">
              <ScrollText className="h-4 w-4" aria-hidden="true" />
              {transcriptOpen ? t('writing.paperMode.card.hideTranscript') : t('writing.paperMode.card.showTranscript')}
            </Button>
          ) : null}
          {canCorrect ? (
            <Button variant="outline" size="sm" onClick={() => setCorrectOpen(true)}>
              <PenLine className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.correct.open')}
            </Button>
          ) : null}
          <Button variant="ghost" size="sm" onClick={() => setReportOpen(true)}>
            <Flag className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.card.report')}
          </Button>
        </div>

        {correctionPending ? (
          <InlineAlert variant="info" live="polite">{t('writing.paperMode.correct.pending')}</InlineAlert>
        ) : correctionStatus === 'applied' ? (
          <InlineAlert variant="success" live="polite">{transcript?.correctionMessage ?? t('writing.paperMode.correct.applied')}</InlineAlert>
        ) : correctionStatus === 'not_confirmed' ? (
          <InlineAlert variant="warning" live="polite">{transcript?.correctionMessage ?? t('writing.paperMode.correct.notConfirmed')}</InlineAlert>
        ) : null}
        {(transcript?.excludedPrintedLines ?? 0) > 0 ? (
          <p className="text-xs text-muted">{t('writing.paperMode.card.printedLeftOut')}</p>
        ) : null}

        {transcriptOpen ? (
          <div id="paper-transcript-panel" className="space-y-2">
            {transcriptError ? <InlineAlert variant="error">{t('writing.paperMode.card.transcriptError')}</InlineAlert> : null}
            {transcript ? (
              <>
                <p className="text-xs text-muted">{t('writing.paperMode.card.transcriptNote')}</p>
                {/* The assessed text is the learner's own English letter. */}
                <pre className="max-w-3xl whitespace-pre-wrap break-words rounded-control border border-border bg-background p-3 font-sans text-sm leading-relaxed sm:p-4" dir="ltr">
                  {transcript.text}
                </pre>
              </>
            ) : transcriptError ? null : (
              <p className="text-sm text-muted">{t('writing.paperMode.desk.loading')}</p>
            )}
          </div>
        ) : null}
      </Card>

      <OriginalPagesViewer open={viewerOpen} attempt={attempt} onClose={() => setViewerOpen(false)} />
      {transcript ? (
        <CorrectTranscriptDialog
          open={correctOpen}
          attemptId={attempt.id}
          transcript={transcript}
          onClose={() => setCorrectOpen(false)}
          onSent={(next) => setTranscript(next)}
        />
      ) : null}
      <ReportTranscriptionErrorDialog
        open={reportOpen}
        attemptId={attempt.id}
        pageCount={attempt.pages.length}
        onClose={() => setReportOpen(false)}
      />
    </>
  );
}
