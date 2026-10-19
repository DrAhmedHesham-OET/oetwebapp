import { useEffect, useRef, useState } from 'react';
import { Loader2, RotateCcw, Save } from 'lucide-react';
import { fetchPlacementResultStatus, type PlacementResultStatus } from '@/lib/api/placement';
import { PRIMARY_BUTTON, SAVE_AND_EXIT_NOTE, SECONDARY_BUTTON } from './placement-shared';
import { REPORT_POLL_INTERVAL_MS, REPORT_POLL_MAX_POLLS } from './placement-live-report';

function progressLine(label: string, done: number, submitted: number): string {
  if (submitted <= 0) return `${label}: nothing to assess`;
  return `${label}: ${Math.min(done, submitted)} of ${submitted} assessed`;
}

/**
 * Shown after the last Writing task. Speaking and Writing are assessed in the
 * background, so this polls the result status every few seconds (up to about
 * three minutes) and hands over to the report as soon as everything is
 * assessed. It never looks like an error.
 */
export function AssessingCard({
  sessionId,
  onAssessed,
  onSaveAndExit,
  error = null,
}: {
  sessionId: string;
  /** Called once the assessment is complete, and by "Show results so far". */
  onAssessed: () => void;
  onSaveAndExit: () => void;
  /** Set when opening the finished report failed; offers a retry. */
  error?: string | null;
}) {
  const [status, setStatus] = useState<PlacementResultStatus | null>(null);
  const [timedOut, setTimedOut] = useState(false);
  const [run, setRun] = useState(0);
  const onAssessedRef = useRef(onAssessed);
  useEffect(() => {
    onAssessedRef.current = onAssessed;
  });

  useEffect(() => {
    let cancelled = false;
    let timer = 0;
    let polls = 0;

    const poll = async () => {
      try {
        const next = await fetchPlacementResultStatus(sessionId);
        if (cancelled) return;
        setStatus(next);
        if (next.assessed) {
          onAssessedRef.current();
          return;
        }
      } catch {
        // A single failed poll is not worth interrupting the wait for.
        if (cancelled) return;
      }
      polls += 1;
      if (polls >= REPORT_POLL_MAX_POLLS) {
        setTimedOut(true);
        return;
      }
      timer = window.setTimeout(() => void poll(), REPORT_POLL_INTERVAL_MS);
    };

    void poll();
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [run, sessionId]);

  const submitted = (status?.speakingSubmitted ?? 0) + (status?.writingSubmitted ?? 0);
  const done = Math.min(submitted, (status?.speakingRatings ?? 0) + (status?.writingRatings ?? 0));
  const percent = submitted > 0 ? Math.round((done / submitted) * 100) : 0;

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-live="polite">
      <div className="space-y-2">
        {timedOut ? null : <Loader2 className="h-8 w-8 animate-spin text-primary" aria-hidden />}
        <h2 className="text-xl font-semibold text-navy">
          {timedOut ? 'Still assessing your responses' : 'Assessing your responses...'}
        </h2>
        <p className="text-sm leading-relaxed text-muted">
          {timedOut
            ? 'This is taking longer than usual. Your responses are saved, and your result will also appear in your placement history when it is ready.'
            : 'Your Speaking and Writing responses are being assessed. This usually takes a minute or two. Your result appears here automatically.'}
        </p>
      </div>

      <div className="space-y-2 rounded-xl border border-border bg-background-light p-4">
        <div
          className="h-2 w-full overflow-hidden rounded-full bg-border"
          role="progressbar"
          aria-label="Assessment progress"
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={percent}
        >
          <div className="h-full rounded-full bg-primary transition-[width] duration-500" style={{ width: `${percent}%` }} />
        </div>
        {status ? (
          <ul className="space-y-0.5 text-xs text-muted">
            <li>{progressLine('Speaking', status.speakingRatings, status.speakingSubmitted)}</li>
            <li>{progressLine('Writing', status.writingRatings, status.writingSubmitted)}</li>
          </ul>
        ) : (
          <p className="text-xs text-muted">Checking progress…</p>
        )}
      </div>

      {error ? (
        <div className="space-y-2">
          <p role="alert" className="text-sm text-danger-strong">
            {error}
          </p>
          <button type="button" onClick={onAssessed} className={PRIMARY_BUTTON}>
            <RotateCcw className="h-4 w-4" aria-hidden /> Try again
          </button>
        </div>
      ) : null}

      <div className="flex flex-col gap-3 sm:flex-row">
        {timedOut ? (
          <>
            <button
              type="button"
              onClick={() => {
                setTimedOut(false);
                setRun((count) => count + 1);
              }}
              className={PRIMARY_BUTTON}
            >
              <RotateCcw className="h-4 w-4" aria-hidden /> Keep waiting
            </button>
            <button type="button" onClick={onAssessed} className={SECONDARY_BUTTON}>
              Show results so far
            </button>
          </>
        ) : null}
        <button type="button" onClick={onSaveAndExit} className={SECONDARY_BUTTON}>
          <Save className="h-4 w-4" aria-hidden /> Save &amp; exit
        </button>
      </div>
      <p className="text-xs text-muted">{SAVE_AND_EXIT_NOTE}</p>
    </section>
  );
}
