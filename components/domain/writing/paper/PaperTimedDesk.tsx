'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslations } from 'next-intl';
import { BookOpen, PenLine } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { WritingStimulus } from '@/components/domain/writing/WritingStimulus';
import type { Highlight } from '@/components/domain/writing/WritingStimulusViewer';
import { getWritingHighlights, getWritingScenario, putWritingHighlights } from '@/lib/writing/api';
import { parseHighlights, serializeHighlights } from '@/lib/writing/highlights';
import type { WritingPaperAttempt } from '@/lib/writing/paper-types';
import type { WritingScenarioDto } from '@/lib/writing/types';
import { useDeadlineCountdown } from '@/lib/writing/useCountdown';
import { cn } from '@/lib/utils';
import { formatPaperClock, usePaperDeadlines } from './paper-utils';

export interface PaperTimedDeskProps {
  /** The attempt as last read from the server (the page polls it). */
  attempt: WritingPaperAttempt;
  /** Asks the page to re-read the attempt now (the local clock reached zero). */
  onRefresh: () => void;
  /** Opens the "Finish Writing & Upload" confirmation. */
  onFinish: () => void;
}

/** Minutes-left cues, smallest first. */
const CUE_MINUTES = [1, 5, 10] as const;

/**
 * The timed paper-writing desk: the same case notes as the computer exam, a sticky server-driven
 * timer, and NO answer editor. Highlighting is off while reading and on while writing.
 */
export function PaperTimedDesk({ attempt, onRefresh, onFinish }: PaperTimedDeskProps) {
  const t = useTranslations();
  const reading = attempt.phase === 'reading';
  const deadlines = usePaperDeadlines(attempt);

  const [scenario, setScenario] = useState<WritingScenarioDto | null>(null);
  const [loadError, setLoadError] = useState(false);
  const [loadAttempt, setLoadAttempt] = useState(0);
  const [highlights, setHighlights] = useState<Record<number, Highlight[]>>({});
  const lastSavedRef = useRef<string>(serializeHighlights({}));

  // Case notes and the learner's saved highlights (per scenario, shared with the computer exam).
  useEffect(() => {
    let cancelled = false;
    setLoadError(false);
    void Promise.all([
      getWritingScenario(attempt.scenarioId),
      getWritingHighlights(attempt.scenarioId).catch(() => null),
    ])
      .then(([sc, hl]) => {
        if (cancelled) return;
        setScenario(sc);
        if (hl?.highlightsJson) {
          const parsed = parseHighlights(hl.highlightsJson);
          setHighlights(parsed);
          // What is already on the server must not be echoed straight back.
          lastSavedRef.current = serializeHighlights(parsed);
        }
      })
      .catch(() => {
        if (!cancelled) setLoadError(true);
      });
    return () => {
      cancelled = true;
    };
  }, [attempt.scenarioId, loadAttempt]);

  // Debounced highlight autosave, writing phase only (the tool is off while reading).
  useEffect(() => {
    if (reading) return;
    const json = serializeHighlights(highlights);
    if (json === lastSavedRef.current) return;
    const timer = window.setTimeout(() => {
      lastSavedRef.current = json;
      void putWritingHighlights(attempt.scenarioId, json).catch(() => {
        /* best effort: a missed save only loses a yellow mark */
      });
    }, 800);
    return () => window.clearTimeout(timer);
  }, [highlights, reading, attempt.scenarioId]);

  // ── Clock: server remaining seconds, ticked locally, re-read at zero ───────────
  const onRefreshRef = useRef(onRefresh);
  onRefreshRef.current = onRefresh;
  const activeDeadline = deadlines ? (reading ? deadlines.readingMs : deadlines.writingMs) : null;
  const countdown = useDeadlineCountdown(activeDeadline, {
    // A short pause keeps a skewed clock from hammering the server in a tight loop.
    onZero: () => {
      window.setTimeout(() => onRefreshRef.current(), 800);
    },
  });
  const serverSeconds = reading ? attempt.readingSecondsRemaining : attempt.writingSecondsRemaining;
  const seconds = deadlines ? countdown : serverSeconds;
  const totalSeconds = reading ? attempt.readingSeconds : attempt.writingSeconds;
  const progress = totalSeconds > 0 ? Math.min(100, Math.max(0, ((totalSeconds - seconds) / totalSeconds) * 100)) : 0;

  // ── Cues at 10 / 5 / 1 minutes (writing only) ──────────────────────────────────
  const shownCuesRef = useRef<Set<number>>(new Set());
  const [cue, setCue] = useState<number | null>(null);
  useEffect(() => {
    if (reading || !deadlines) return;
    const due = CUE_MINUTES.find((minutes) => seconds <= minutes * 60 && seconds > 0 && !shownCuesRef.current.has(minutes));
    if (due === undefined) return;
    // Cover every larger cue too, so a late page load shows one cue, not three.
    CUE_MINUTES.forEach((minutes) => {
      if (minutes >= due) shownCuesRef.current.add(minutes);
    });
    setCue(due);
  }, [seconds, reading, deadlines]);

  // The cue clears itself; it is its own effect so the per-second clock ticks never reset this timer.
  useEffect(() => {
    if (cue === null) return;
    const timer = window.setTimeout(() => setCue(null), 12_000);
    return () => window.clearTimeout(timer);
  }, [cue]);

  const dismissCue = useCallback(() => setCue(null), []);

  const phaseLabel = reading ? t('writing.paperMode.desk.readingPhase') : t('writing.paperMode.desk.writingPhase');
  const clock = formatPaperClock(seconds);
  const lowTime = !reading && seconds <= 300;

  const finishButton = (
    <Button onClick={onFinish} fullWidth>
      {t('writing.paperMode.desk.finish')}
    </Button>
  );

  return (
    <div className="space-y-4 pb-24" data-testid="paper-timed-desk">
      {/* Sticky timer bar: the clock stays in view while the notes scroll. */}
      <header
        className="sticky top-0 z-20 -mx-1 flex items-center justify-between gap-3 rounded-2xl border border-border bg-surface/95 px-4 py-3 shadow-sm backdrop-blur"
        aria-label={t('writing.paperMode.desk.timerBar')}
      >
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={reading ? 'warning' : 'success'} size="sm">{phaseLabel}</Badge>
            <Badge variant="muted" size="sm">{t('writing.paperMode.badge')}</Badge>
          </div>
          {scenario ? <p className="mt-1 truncate text-xs text-muted" dir="ltr">{scenario.title}</p> : null}
        </div>
        <div className="flex items-center gap-3">
          <div
            role="timer"
            aria-label={`${phaseLabel}: ${clock}`}
            className={cn(
              'rounded-xl border px-3 py-1.5 text-2xl font-black tabular-nums',
              lowTime ? 'border-danger/40 bg-danger/10 text-danger-strong' : 'border-primary/20 bg-lavender text-primary-dark',
            )}
            dir="ltr"
          >
            {clock}
          </div>
          {!reading ? (
            <Button size="sm" onClick={onFinish} className="lg:hidden">
              {t('writing.paperMode.desk.finish')}
            </Button>
          ) : null}
        </div>
      </header>

      {/* Cues are announced politely; the banner clears itself after a few seconds. */}
      <div aria-live="polite">
        {cue !== null ? (
          <InlineAlert variant="warning" live="polite" dismissible onDismiss={dismissCue}>
            {cue === 1 ? t('writing.paperMode.desk.cue.one') : t('writing.paperMode.desk.cue.many', { minutes: cue })}
          </InlineAlert>
        ) : null}
      </div>

      {reading ? (
        <InlineAlert variant="info" live="polite">{t('writing.paperMode.desk.readingBanner')}</InlineAlert>
      ) : null}

      {loadError ? (
        <InlineAlert
          variant="error"
          action={
            <Button size="sm" variant="outline" onClick={() => setLoadAttempt((n) => n + 1)}>
              {t('writing.paperMode.retry')}
            </Button>
          }
        >
          {t('writing.paperMode.desk.loadError')}
        </InlineAlert>
      ) : null}

      <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
        <section
          aria-label={t('writing.paperMode.desk.caseNotes')}
          className="min-h-[60vh] overflow-hidden rounded-2xl border border-border bg-surface"
          dir="ltr"
        >
          <div className="flex items-center justify-between gap-2 border-b border-border px-4 py-2">
            <h2 className="flex items-center gap-2 text-sm font-bold text-navy">
              <BookOpen className="h-4 w-4 text-primary" aria-hidden="true" />
              {t('writing.paperMode.desk.caseNotes')}
            </h2>
            <Badge variant={reading ? 'muted' : 'default'} size="sm">
              {reading ? t('writing.paperMode.desk.highlightOff') : t('writing.paperMode.desk.highlightOn')}
            </Badge>
          </div>
          {scenario ? (
            <WritingStimulus
              scenario={scenario}
              locked={reading}
              title={scenario.title ?? undefined}
              allowHighlight={!reading}
              highlights={highlights}
              onHighlightsChange={setHighlights}
            />
          ) : (
            <p className="p-4 text-sm text-muted">{t('writing.paperMode.desk.loading')}</p>
          )}
        </section>

        <Card padding="md" className="h-fit space-y-4 lg:sticky lg:top-24">
          <div>
            <h2 className="flex items-center gap-2 text-base font-bold text-navy">
              <PenLine className="h-4 w-4 text-primary" aria-hidden="true" />
              {reading ? t('writing.paperMode.desk.sideReadingTitle') : t('writing.paperMode.desk.sideWritingTitle')}
            </h2>
            <p className="mt-1 text-sm text-muted">
              {reading ? t('writing.paperMode.desk.sideReadingBody') : t('writing.paperMode.desk.sideWritingBody')}
            </p>
          </div>

          <div className="rounded-xl border border-border bg-background-light p-3">
            <p className="text-xs font-semibold text-muted">
              {reading ? t('writing.paperMode.desk.remainingReading') : t('writing.paperMode.desk.remainingWriting')}
            </p>
            <p className={cn('text-4xl font-black tabular-nums', lowTime ? 'text-danger-strong' : 'text-navy')} dir="ltr" aria-hidden="true">
              {clock}
            </p>
            <div className="mt-2 h-2 overflow-hidden rounded-full bg-border/40" aria-hidden="true">
              <div className="h-full rounded-full bg-primary transition-[width] duration-1000 ease-linear" style={{ width: `${progress}%` }} />
            </div>
          </div>

          {reading ? (
            <Button variant="outline" fullWidth disabled>
              {t('writing.paperMode.desk.highlightUnavailable')}
            </Button>
          ) : (
            <>
              <p className="text-xs text-muted">{t('writing.paperMode.desk.highlightHint')}</p>
              <div className="hidden lg:block">{finishButton}</div>
            </>
          )}
        </Card>
      </div>
    </div>
  );
}
