import Link from 'next/link';
import { useEffect, useRef, useState } from 'react';
import { Loader2, RotateCcw, Save } from 'lucide-react';
import {
  fetchPlacementResultStatus,
  retryPlacementAssessment,
  type PlacementResultStatus,
  type PlacementSkillProgress,
} from '@/lib/api/placement';
import { PRIMARY_BUTTON, SAVE_AND_EXIT_NOTE, SECONDARY_BUTTON } from './placement-shared';
import { REPORT_POLL_INTERVAL_MS, REPORT_POLL_MAX_POLLS } from './placement-live-report';

/** This many failed polls in a row earn a small "still trying" note. */
const POLL_FAILURES_BEFORE_NOTE = 3;

/** After the quick polls the page keeps checking, gently, for as long as it is open. */
const SLOW_POLL_INTERVAL_MS = 15_000;

const SKILL_NAMES: Record<PlacementSkillProgress['skill'], string> = { SPK: 'Speaking', WRT: 'Writing' };

function progressLine(skill: PlacementSkillProgress): string {
  const label = SKILL_NAMES[skill.skill];
  if (skill.total <= 0) return `${label}: nothing to assess`;
  return `${label}: ${Math.min(skill.committed, skill.total)} of ${skill.total} assessed`;
}

function clock(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds));
  const minutes = Math.floor(safe / 60);
  const seconds = safe % 60;
  return `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
}

/**
 * Shown after the last submission. Speaking and Writing are assessed in the background, so this polls the result
 * status and hands over to the report as soon as everything is assessed. The countdown is drawn from the server's
 * persisted deadline (never the browser's clock and never restarted by a refresh, an exit or a new sign-in); past
 * the deadline it says plainly that the result is delayed while the automatic recovery goes on. It never looks
 * like an error: a poll that fails is retried quietly, and only after several in a row does a small note say so.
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
  const [refreshFailing, setRefreshFailing] = useState(false);
  const [retrying, setRetrying] = useState(false);
  const [retryError, setRetryError] = useState<string | null>(null);
  const [run, setRun] = useState(0);
  // The difference between the server's clock and this device's clock when the status was read.
  const [clockOffsetMs, setClockOffsetMs] = useState(0);
  const [nowMs, setNowMs] = useState(() => Date.now());
  const onAssessedRef = useRef(onAssessed);
  useEffect(() => {
    onAssessedRef.current = onAssessed;
  });

  useEffect(() => {
    let cancelled = false;
    let timer = 0;
    let polls = 0;
    let consecutiveFailures = 0;

    const poll = async () => {
      try {
        const next = await fetchPlacementResultStatus(sessionId);
        if (cancelled) return;
        consecutiveFailures = 0;
        setRefreshFailing(false);
        setStatus(next);
        const serverMs = next.serverNow ? Date.parse(next.serverNow) : Number.NaN;
        if (Number.isFinite(serverMs)) setClockOffsetMs(serverMs - Date.now());
        if (next.assessed) {
          onAssessedRef.current();
          return;
        }
      } catch {
        // A single failed poll is not worth interrupting the wait for; several in a row get a small, non-blocking note.
        if (cancelled) return;
        consecutiveFailures += 1;
        if (consecutiveFailures >= POLL_FAILURES_BEFORE_NOTE) setRefreshFailing(true);
      }
      polls += 1;
      const delay = polls >= REPORT_POLL_MAX_POLLS ? SLOW_POLL_INTERVAL_MS : REPORT_POLL_INTERVAL_MS;
      timer = window.setTimeout(() => void poll(), delay);
    };

    void poll();
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [run, sessionId]);

  // One tick a second drives only the visible clock.
  useEffect(() => {
    const tick = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(tick);
  }, []);

  const skills = status?.skills ?? [];
  const total = skills.reduce((sum, skill) => sum + skill.total, 0);
  const committed = skills.reduce((sum, skill) => sum + Math.min(skill.committed, skill.total), 0);
  // The bar is the real share of responses with a committed result, never a timer.
  const percent = total > 0 ? Math.round((committed / total) * 100) : 0;

  const dueMs = status?.resultsDueAt ? Date.parse(status.resultsDueAt) : Number.NaN;
  const hasDeadline = Number.isFinite(dueMs);
  const remainingSeconds = hasDeadline ? (dueMs - (nowMs + clockOffsetMs)) / 1000 : Number.NaN;
  const delayed = status?.delayed === true || (hasDeadline && remainingSeconds <= 0);
  const targetMinutes = status?.targetMinutes && status.targetMinutes > 0 ? status.targetMinutes : 20;
  const dueLabel = hasDeadline
    ? new Date(dueMs).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    : null;
  const waitingOnRetry = (status?.retrying ?? 0) > 0;
  const canRetry = status?.canRetry === true;

  const onRetry = async () => {
    setRetrying(true);
    setRetryError(null);
    try {
      await retryPlacementAssessment(sessionId);
      setRun((count) => count + 1);
    } catch {
      setRetryError('We could not restart the assessment just now. Please try again in a moment.');
    } finally {
      setRetrying(false);
    }
  };

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-live="polite">
      <div className="space-y-2">
        <Loader2 className="h-8 w-8 animate-spin text-primary" aria-hidden />
        <h2 className="text-xl font-semibold text-navy">
          {canRetry
            ? 'Your assessment needs one more try'
            : delayed
              ? 'Your result is taking longer than expected'
              : `Your results are expected within ${targetMinutes} minutes`}
        </h2>
        <p className="text-sm leading-relaxed text-muted">
          {canRetry
            ? 'A technical problem on our side stopped part of your assessment. Your answers are saved: select Retry assessment to try again at no cost. You do not need to take the test again.'
            : delayed
              ? 'Your responses are saved and we are still working on them automatically. We will notify you as soon as your result is ready. You do not need to stay on this page: your result will also appear in your placement history.'
              : waitingOnRetry
                ? 'Your responses are saved. Part of the assessment is taking a little longer, and we are trying again automatically. We will notify you as soon as your result is ready.'
                : 'Your responses are saved and this page updates by itself. You can leave: we will notify you when your result is ready.'}
        </p>
        {hasDeadline && !delayed && !canRetry ? (
          <p className="text-sm font-semibold text-navy" role="timer" aria-live="off" aria-label="Time until your results are expected">
            {clock(remainingSeconds)} remaining{dueLabel ? ` · expected by ${dueLabel}` : ''}
          </p>
        ) : null}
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
            {skills.map((skill) => (
              <li key={skill.skill}>{progressLine(skill)}</li>
            ))}
          </ul>
        ) : (
          <p className="text-xs text-muted">Checking progress…</p>
        )}
        {refreshFailing ? (
          <p role="status" className="text-xs text-muted">
            We could not refresh just now - still trying
          </p>
        ) : null}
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
      {retryError ? (
        <p role="alert" className="text-sm text-danger-strong">
          {retryError}
        </p>
      ) : null}

      <div className="flex flex-col gap-3 sm:flex-row">
        {canRetry ? (
          <button type="button" onClick={() => void onRetry()} disabled={retrying} className={PRIMARY_BUTTON}>
            <RotateCcw className="h-4 w-4" aria-hidden /> {retrying ? 'Restarting…' : 'Retry assessment'}
          </button>
        ) : null}
        {delayed || canRetry ? (
          <button type="button" onClick={onAssessed} className={SECONDARY_BUTTON}>
            Show results so far
          </button>
        ) : null}
        <button type="button" onClick={onSaveAndExit} className={SECONDARY_BUTTON}>
          <Save className="h-4 w-4" aria-hidden /> Save &amp; exit
        </button>
        {delayed || canRetry ? (
          <Link href="/placement-test/history" className={SECONDARY_BUTTON}>
            View result history
          </Link>
        ) : null}
      </div>
      <p className="text-xs text-muted">{SAVE_AND_EXIT_NOTE}</p>
    </section>
  );
}
