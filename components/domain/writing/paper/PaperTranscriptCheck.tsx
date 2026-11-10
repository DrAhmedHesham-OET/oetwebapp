'use client';

import { useCallback, useEffect, useState } from 'react';
import { useTranslations } from 'next-intl';
import { CheckCircle2, Minus, Plus, RotateCcw } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Textarea } from '@/components/ui/form-controls';
import {
  confirmWritingPaperTranscript,
  getWritingPaperConfirmation,
  retakeWritingPaperPages,
} from '@/lib/writing/paper-api';
import type { WritingPaperConfirmation } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';
import { usePaperPageUrl } from './paper-utils';

const ZOOM_STEPS = [1, 1.5, 2, 3] as const;

export interface PaperTranscriptCheckProps {
  attemptId: string;
  /** Called after a confirmation or a retake request was accepted, so the status view refreshes at once. */
  onDone: () => void;
}

/**
 * "Check your transcript" (owner decision 10 Nov 2026): the reads and the photo check could not confirm part of a handwritten
 * letter, so the candidate compares the transcript with their own photos and corrects only misread words. Nothing is assessed
 * and no credit is used until they confirm; any change they make is checked against the photos before the letter is assessed.
 */
export function PaperTranscriptCheck({ attemptId, onDone }: PaperTranscriptCheckProps) {
  const t = useTranslations();
  const [data, setData] = useState<WritingPaperConfirmation | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [text, setText] = useState('');
  const [pageIndex, setPageIndex] = useState(0);
  const [zoomIndex, setZoomIndex] = useState(0);
  const [sending, setSending] = useState<'confirm' | 'retake' | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoadFailed(false);
    try {
      const next = await getWritingPaperConfirmation(attemptId);
      setData(next);
      setText(next.draft || next.transcript);
    } catch {
      setLoadFailed(true);
    }
  }, [attemptId]);

  useEffect(() => {
    void load();
  }, [load]);

  const page = data?.pages[pageIndex] ?? null;
  const { url, failed } = usePaperPageUrl(attemptId, page ? page.id : null);
  const zoom = ZOOM_STEPS[zoomIndex];

  const confirm = async () => {
    if (!text.trim() || sending) return;
    setSending('confirm');
    setError(null);
    try {
      await confirmWritingPaperTranscript(attemptId, text);
      onDone();
    } catch (err) {
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.check.sendError')));
    } finally {
      setSending(null);
    }
  };

  const retake = async () => {
    if (sending) return;
    setSending('retake');
    setError(null);
    try {
      await retakeWritingPaperPages(attemptId);
      onDone();
    } catch (err) {
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.check.sendError')));
    } finally {
      setSending(null);
    }
  };

  if (!data) {
    return loadFailed ? (
      <InlineAlert variant="error" action={<Button size="sm" onClick={() => void load()}>{t('writing.paperMode.retry')}</Button>}>
        {t('writing.paperMode.check.loadError')}
      </InlineAlert>
    ) : (
      <p className="text-sm text-muted" role="status">{t('writing.paperMode.desk.loading')}</p>
    );
  }

  return (
    <Card padding="lg" className="space-y-4" data-testid="paper-transcript-check">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-lg font-bold text-navy">{t('writing.paperMode.check.title')}</h2>
        {data.round > 0 ? (
          <Badge variant="warning" size="sm">{t('writing.paperMode.check.round', { round: data.round + 1, max: data.maxRounds })}</Badge>
        ) : null}
      </div>
      <p className="text-sm text-muted">{t('writing.paperMode.check.intro')}</p>
      <p className="text-sm font-semibold text-navy">{t('writing.paperMode.check.limit', { percent: data.maxChangePercent })}</p>

      {data.items.length > 0 ? (
        <div className="rounded-control border border-warning/30 bg-warning/5 p-3">
          <h3 className="text-sm font-bold text-navy">{t('writing.paperMode.check.itemsTitle')}</h3>
          <ul className="mt-2 space-y-2">
            {data.items.map((item, index) => (
              <li key={`${item.page}-${index}`} className="text-sm">
                <span className="font-semibold text-navy">
                  {item.page > 0 ? t('writing.paperMode.upload.pageLabel', { page: item.page }) : t('writing.paperMode.check.anywhere')}
                </span>
                {item.text ? (
                  <>
                    {': '}
                    <span className="rounded bg-warning/15 px-1 text-navy" dir="ltr">{item.text}</span>
                  </>
                ) : null}
                <span className="block text-muted">{item.note}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      <div className="grid gap-4 lg:grid-cols-2">
        <section className="space-y-2" aria-label={t('writing.paperMode.check.photosTitle')}>
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex flex-wrap gap-1" role="group" aria-label={t('writing.paperMode.card.pageSwitcher')}>
              {data.pages.map((p, i) => (
                <Button
                  key={p.id}
                  size="sm"
                  variant={i === pageIndex ? 'primary' : 'outline'}
                  aria-pressed={i === pageIndex}
                  onClick={() => {
                    setPageIndex(i);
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
          <div className="max-h-[60vh] overflow-auto rounded-lg border border-border bg-background-light">
            {url ? (
              // eslint-disable-next-line @next/next/no-img-element
              <img
                src={url}
                alt={t('writing.paperMode.upload.pageAlt', { page: page?.pageNo ?? pageIndex + 1 })}
                style={{ width: `${zoom * 100}%`, maxWidth: 'none' }}
                className="block"
              />
            ) : (
              <p className="p-6 text-center text-sm text-muted">{failed ? t('writing.paperMode.card.pageUnavailable') : t('writing.paperMode.desk.loading')}</p>
            )}
          </div>
        </section>

        <section className="space-y-2">
          {/* The transcript is the candidate's own English letter. */}
          <Textarea
            id="paper-transcript-check-text"
            label={t('writing.paperMode.check.transcriptLabel')}
            value={text}
            rows={18}
            dir="ltr"
            spellCheck={false}
            onChange={(event) => setText(event.target.value)}
            className="font-sans text-sm leading-relaxed"
          />
          <Button
            variant="ghost"
            size="sm"
            onClick={() => setText(data.transcript)}
            disabled={text === data.transcript || sending !== null}
          >
            <RotateCcw className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.check.reset')}
          </Button>
        </section>
      </div>

      {error ? <InlineAlert variant="error" live="polite">{error}</InlineAlert> : null}

      <div className="flex flex-col gap-2 sm:flex-row sm:justify-end">
        <Button variant="outline" onClick={() => void retake()} loading={sending === 'retake'} disabled={sending !== null}>
          {t('writing.paperMode.check.retake')}
        </Button>
        <Button onClick={() => void confirm()} loading={sending === 'confirm'} disabled={sending !== null || !text.trim()}>
          <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> {t('writing.paperMode.check.confirm')}
        </Button>
      </div>
    </Card>
  );
}
