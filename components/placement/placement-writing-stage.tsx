import { useCallback, useEffect, useRef, useState } from 'react';
import { CheckCircle2, Loader2 } from 'lucide-react';
import {
  fetchPlacementWritingTasks,
  placementErrorCode,
  reportPlacementEvent,
  savePlacementWritingDraft,
  startPlacementWritingTask,
  submitPlacementWriting,
  type PlacementSubmitStatus,
  type PlacementWritingTask,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import { usePlacementLeaveGuard } from './placement-leave-guard';
import { PRIMARY_BUTTON, SECONDARY_BUTTON, WRITING_TASK_COUNT, submissionNotice } from './placement-shared';
import { TransitionCard } from './placement-preflight';
import { useSecondsLeft, UnitTimer } from './placement-objective-stage';
import { SLOW_PENDING_MESSAGE, SLOW_REQUEST_MS, useSlowPending } from './use-slow-pending';

// ── Writing ──────────────────────────────────────────────────────────

export function WritingStage({ sessionId, onComplete }: { sessionId: string; onComplete: () => void }) {
  const [tasks, setTasks] = useState<PlacementWritingTask[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [loadAttempt, setLoadAttempt] = useState(0);
  // Tasks submitted in this visit; progress is tracked by task id so a refetch
  // (which omits submitted tasks) can never skip or repeat one.
  const [submittedIds, setSubmittedIds] = useState<string[]>([]);
  const [notice, setNotice] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchPlacementWritingTasks(sessionId)
      .then((loaded) => {
        if (!cancelled) setTasks(loaded);
      })
      .catch((err) => {
        if (!cancelled) setLoadError(readErrorMessage(err, 'Could not load the writing tasks.'));
      });
    return () => {
      cancelled = true;
    };
  }, [loadAttempt, sessionId]);

  if (!tasks) {
    return (
      <div className="flex flex-wrap items-center gap-3 text-sm text-muted" role="status">
        {loadError ? (
          <>
            <span className="text-danger-strong">{loadError}</span>
            <button
              type="button"
              onClick={() => {
                setLoadError(null);
                setLoadAttempt((count) => count + 1);
              }}
              className={SECONDARY_BUTTON}
            >
              Try again
            </button>
          </>
        ) : (
          <>
            <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing writing tasks…
          </>
        )}
      </div>
    );
  }

  const remaining = tasks.filter((candidate) => !submittedIds.includes(candidate.taskId));
  const task = remaining[0];
  if (!task) {
    return (
      <TransitionCard
        heading="No writing tasks left"
        text="There are no writing tasks left in this attempt."
        ctaLabel="Continue"
        onContinue={onComplete}
      />
    );
  }

  // The part is exactly three tasks; on a resume the list holds only the ones left.
  const position = Math.min(WRITING_TASK_COUNT, Math.max(1, WRITING_TASK_COUNT - remaining.length + 1));

  return (
    <WritingTaskEditor
      key={task.taskId}
      sessionId={sessionId}
      task={task}
      position={position}
      total={WRITING_TASK_COUNT}
      notice={notice}
      onSubmitted={(status) => {
        setSubmittedIds((current) => [...current, task.taskId]);
        setNotice(submissionNotice(status));
        if (remaining.length <= 1) onComplete();
      }}
    />
  );
}

export function draftStorageKey(sessionId: string, taskId: string): string {
  return `oet_placement_draft:${sessionId}:${taskId}`;
}

export function writingDeadlineStorageKey(sessionId: string, taskId: string): string {
  return `oet_placement_writing_deadline:${sessionId}:${taskId}`;
}

/** Local-clock fallback for the countdown, used ONLY when the server cannot
 *  stamp the task's start (an older server, or the start call failed). It starts
 *  the first time this task is opened and survives a reload on this device;
 *  re-opening the same task later does not grant a fresh window. `seconds`
 *  already carries the extra-time multiplier applied server-side. */
export function readOrCreateWritingDeadline(sessionId: string, taskId: string, seconds: number): string | null {
  const key = writingDeadlineStorageKey(sessionId, taskId);
  try {
    const existing = window.localStorage.getItem(key);
    if (existing) return existing;
    const deadline = new Date(Date.now() + seconds * 1000).toISOString();
    window.localStorage.setItem(key, deadline);
    return deadline;
  } catch {
    // Storage blocked: no persisted deadline, but the in-memory countdown
    // below still runs for this page view.
    return new Date(Date.now() + seconds * 1000).toISOString();
  }
}

export function clearWritingDeadline(sessionId: string, taskId: string) {
  try {
    window.localStorage.removeItem(writingDeadlineStorageKey(sessionId, taskId));
  } catch {
    // Nothing to clean up if storage was never reachable.
  }
}

export function readLocalDraft(key: string): string {
  try {
    return window.localStorage.getItem(key) ?? '';
  } catch {
    return '';
  }
}

export function writeLocalDraft(key: string, text: string | null) {
  try {
    if (text) window.localStorage.setItem(key, text);
    else window.localStorage.removeItem(key);
  } catch {
    // Storage blocked: the server-side autosave still runs.
  }
}

/**
 * Which text the editor opens with when this device and the server each hold a
 * draft. Neither side is timestamped, so: an empty side loses; a draft that
 * extends the other is the newer one; and when the two have diverged the longer
 * wins, so words the candidate wrote are never discarded for a shorter copy.
 */
export function mergeWritingDrafts(local: string, server: string | null | undefined): string {
  if (!server) return local;
  if (!local) return server;
  if (local === server) return local;
  if (server.startsWith(local)) return server;
  if (local.startsWith(server)) return local;
  return local.length >= server.length ? local : server;
}

/** Wait after the last keystroke before saving to the server. */
const AUTOSAVE_DEBOUNCE_MS = 1_200;
/** Longest an unsaved change waits, even while the candidate keeps typing. */
const AUTOSAVE_MAX_WAIT_MS = 8_000;
/** How often a failed autosave is retried on its own. */
const AUTOSAVE_RETRY_MS = 10_000;

export function WritingTaskEditor({
  sessionId,
  task,
  position,
  total,
  notice,
  onSubmitted,
}: {
  sessionId: string;
  task: PlacementWritingTask;
  position: number;
  total: number;
  /** Banner after the previous task was accepted, for example "Response saved. It is being assessed." */
  notice: string | null;
  onSubmitted: (status: PlacementSubmitStatus) => void;
}) {
  // A Writing task is always an active, timed item: leaving asks first.
  usePlacementLeaveGuard(
    true,
    'A Writing task is in progress. Your draft is saved as you type, but the timer keeps running while you are away. Finish and submit this task first, or leave and come back to continue.',
    'writing',
  );
  const draftKey = draftStorageKey(sessionId, task.taskId);
  // A local copy survives a reload or a dropped connection; the server autosave
  // is the durable one and also restores the text on another device. The editor
  // opens with whichever of the two holds more of the candidate's writing.
  const [text, setText] = useState(() =>
    mergeWritingDrafts(typeof window === 'undefined' ? '' : readLocalDraft(draftKey), task.draft),
  );
  const [saveState, setSaveState] = useState<'idle' | 'saving' | 'saved' | 'offline'>('idle');
  const [savedAt, setSavedAt] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // The timer ran out, the automatic submit failed and the candidate has not yet
  // pressed Retry: the timeout effect stays quiet until then.
  const [timeoutSubmitFailed, setTimeoutSubmitFailed] = useState(false);
  // The time ran out with nothing written: the task is not submitted for the candidate; they choose to move on.
  const [timedOutEmpty, setTimedOutEmpty] = useState(false);
  // Real countdown + timeout enforcement, same pattern as the timed objective
  // modules — extra time is already baked into the server's deadline. The
  // deadline is stamped by the server (see the effect below) so clearing storage,
  // another device or a private window cannot reset the clock.
  const [deadlineAt, setDeadlineAt] = useState<string | null>(task.clientDeadlineAt ?? null);
  const secondsLeft = useSecondsLeft(deadlineAt);

  const textRef = useRef(text);
  // What the server is known to hold for this task.
  const syncedRef = useRef(task.draft ?? '');
  const savingRef = useRef(false);
  const maxWaitRef = useRef<number | null>(null);
  const autosaveErrorsRef = useRef(0);
  const failureStreakReportedRef = useRef(false);
  const unmountedRef = useRef(false);
  const syncDraftRef = useRef<() => Promise<void>>(async () => undefined);

  useEffect(() => {
    unmountedRef.current = false;
    return () => {
      unmountedRef.current = true;
      if (maxWaitRef.current !== null) window.clearTimeout(maxWaitRef.current);
      maxWaitRef.current = null;
    };
  }, []);

  // Start the server clock for this task. The first call stamps the start and
  // later calls return the same stamp. Skipped when the task list already carried
  // a deadline; falls back to the local clock only when the server cannot answer.
  useEffect(() => {
    if (task.clientDeadlineAt) return;
    let cancelled = false;
    (async () => {
      const started = await startPlacementWritingTask(sessionId, task.taskId);
      if (cancelled) return;
      if (started) {
        setDeadlineAt(started.clientDeadlineAt);
        return;
      }
      const seconds = task.timeLimitSeconds ?? (task.minutes ? task.minutes * 60 : null);
      if (seconds) setDeadlineAt(readOrCreateWritingDeadline(sessionId, task.taskId, seconds));
    })();
    return () => {
      cancelled = true;
    };
  }, [sessionId, task.clientDeadlineAt, task.minutes, task.taskId, task.timeLimitSeconds]);

  /** Save the current text to the server: one request at a time, retried by the
   *  effects below when it fails. An empty draft is sent only when the candidate
   *  has cleared text the server already holds. */
  const syncDraft = useCallback(async (): Promise<void> => {
    if (maxWaitRef.current !== null) {
      window.clearTimeout(maxWaitRef.current);
      maxWaitRef.current = null;
    }
    if (savingRef.current) return;
    const current = textRef.current;
    if (current === syncedRef.current) {
      // Nothing left to send: a stale "not saved" notice no longer applies.
      setSaveState((previous) => (previous === 'offline' ? 'saved' : previous));
      return;
    }
    savingRef.current = true;
    setSaveState('saving');
    let saved = false;
    try {
      await savePlacementWritingDraft(sessionId, task.taskId, current);
      syncedRef.current = current;
      failureStreakReportedRef.current = false;
      saved = true;
    } catch {
      autosaveErrorsRef.current += 1;
      // One event per failure streak, not one per attempt.
      if (!failureStreakReportedRef.current) {
        failureStreakReportedRef.current = true;
        reportPlacementEvent({
          type: 'autosave_error',
          sessionId,
          module: 'WRT',
          taskId: task.taskId,
          code: 'writing_autosave',
          value: autosaveErrorsRef.current,
        });
      }
    }
    savingRef.current = false;
    if (unmountedRef.current) return;
    if (!saved) {
      setSaveState('offline');
      return;
    }
    if (textRef.current === current) {
      setSaveState('saved');
      setSavedAt(new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }));
      return;
    }
    // More was typed while this save was in flight: save that too.
    void syncDraftRef.current();
  }, [sessionId, task.taskId]);

  useEffect(() => {
    syncDraftRef.current = syncDraft;
  });

  // Every change is kept on this device at once; the server copy follows after a
  // short pause, and no later than the max-wait even while typing continues.
  useEffect(() => {
    textRef.current = text;
    writeLocalDraft(draftKey, text);
    if (text === syncedRef.current) return;
    if (maxWaitRef.current === null) {
      maxWaitRef.current = window.setTimeout(() => {
        maxWaitRef.current = null;
        void syncDraftRef.current();
      }, AUTOSAVE_MAX_WAIT_MS);
    }
    const handle = window.setTimeout(() => {
      void syncDraftRef.current();
    }, AUTOSAVE_DEBOUNCE_MS);
    return () => window.clearTimeout(handle);
  }, [draftKey, text]);

  // While the server is unreachable keep trying on a timer (and the moment the
  // browser reports it is back online), not only on the next keystroke.
  useEffect(() => {
    if (saveState !== 'offline') return;
    const interval = window.setInterval(() => {
      void syncDraftRef.current();
    }, AUTOSAVE_RETRY_MS);
    const onOnline = () => {
      void syncDraftRef.current();
    };
    window.addEventListener('online', onOnline);
    return () => {
      window.clearInterval(interval);
      window.removeEventListener('online', onOnline);
    };
  }, [saveState]);

  const wordCount = text.trim().split(/\s+/).filter(Boolean).length;

  const slow = useSlowPending(isSubmitting, () =>
    reportPlacementEvent({ type: 'slow_request', sessionId, module: 'WRT', taskId: task.taskId, code: 'writing_submit', value: SLOW_REQUEST_MS }),
  );

  const submit = useCallback(
    async (auto: boolean) => {
      if (isSubmitting) return;
      setIsSubmitting(true);
      setError(null);
      if (auto) {
        reportPlacementEvent({ type: 'auto_submit', sessionId, module: 'WRT', taskId: task.taskId, code: 'writing_timeout', value: wordCount });
      }
      try {
        // 'assessing' is the normal answer: assessment runs in the background.
        const result = await submitPlacementWriting(sessionId, task.taskId, text, {
          autoSubmitted: auto,
          autosaveErrors: autosaveErrorsRef.current,
        });
        writeLocalDraft(draftKey, null);
        clearWritingDeadline(sessionId, task.taskId);
        onSubmitted(result.status);
      } catch (err) {
        // The server already holds this submission (the earlier response was lost on the way
        // back): carry on to assessment instead of asking the candidate to submit again.
        if (placementErrorCode(err) === 'placement_stale_submission') {
          writeLocalDraft(draftKey, null);
          clearWritingDeadline(sessionId, task.taskId);
          onSubmitted('assessing');
          return;
        }
        // A failed automatic submit waits for the candidate's Retry; it never loops.
        if (auto) setTimeoutSubmitFailed(true);
        setError(readErrorMessage(err, 'Could not submit your response — your text is still here. Please try again.'));
      } finally {
        setIsSubmitting(false);
      }
    },
    [draftKey, isSubmitting, onSubmitted, sessionId, task.taskId, text, wordCount],
  );

  // Auto-submit on timeout, same pattern as the timed objective modules —
  // whatever text exists is submitted rather than leaving the candidate
  // stuck on an expired task.
  useEffect(() => {
    if (secondsLeft === 0 && deadlineAt && !isSubmitting && !timeoutSubmitFailed && !timedOutEmpty) {
      // Never submit nothing on the candidate's behalf: an empty task waits for them to say so.
      if (wordCount === 0) {
        setTimedOutEmpty(true);
        return;
      }
      void submit(true);
    }
  }, [deadlineAt, isSubmitting, secondsLeft, submit, timedOutEmpty, timeoutSubmitFailed, wordCount]);

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-3">
        <p className="text-sm text-muted">
          Task {position} of {total}
        </p>
        <UnitTimer secondsLeft={secondsLeft} waitingForAudio={false} />
      </div>

      {notice ? (
        <p role="status" className="rounded-xl border border-success/30 bg-success/10 px-4 py-3 text-sm text-navy">
          {notice}
        </p>
      ) : null}

      <section className="space-y-2 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Writing task">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Task</p>
        <p className="whitespace-pre-line break-words text-base leading-relaxed text-navy">{task.prompt}</p>
        <p className="text-xs text-muted">
          {task.minutes ? `Time limit: about ${task.minutes} minutes` : ''}
          {task.minutes && task.minWords ? ' · ' : ''}
          {task.minWords ? `Aim for at least ${task.minWords} words` : ''}
        </p>
      </section>

      <section className="space-y-3 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Your response">
        <textarea
          value={text}
          onChange={(event) => setText(event.target.value)}
          rows={12}
          spellCheck={false}
          maxLength={20000}
          className="w-full rounded-xl border border-border bg-background-light p-4 text-base leading-relaxed text-navy focus:outline-none focus:ring-2 focus:ring-primary/40 sm:text-sm"
          placeholder="Write your response here…"
          aria-label={`Writing task ${position} response`}
        />
        <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-muted">
          <span>
            {wordCount} word{wordCount === 1 ? '' : 's'}
            {task.minWords && wordCount < task.minWords ? ` · ${task.minWords - wordCount} more suggested` : ''}
          </span>
          <span role="status">
            {saveState === 'saving' ? 'Saving draft…' : null}
            {saveState === 'saved' && savedAt ? `Draft saved ${savedAt}` : null}
            {saveState === 'offline' ? 'Not saved to the server yet — kept on this device, retrying as you type' : null}
          </span>
        </div>
        {error ? (
          <p role="alert" className="text-sm text-danger-strong">
            {error}
          </p>
        ) : null}
        {timedOutEmpty && wordCount === 0 ? (
          <div role="alert" className="space-y-2 rounded-xl border border-warning/40 bg-warning/10 p-4">
            <p className="text-sm text-navy">
              The time for this task is up and nothing was written. It will be recorded as not answered, and you can carry
              on with the rest of the test.
            </p>
            <button type="button" onClick={() => void submit(true)} disabled={isSubmitting} className={PRIMARY_BUTTON}>
              {isSubmitting ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
              Continue without writing
            </button>
          </div>
        ) : null}
        <button
          type="button"
          onClick={() => void submit(timeoutSubmitFailed)}
          disabled={isSubmitting || (wordCount === 0 && !timeoutSubmitFailed)}
          className={PRIMARY_BUTTON}
        >
          {isSubmitting ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <CheckCircle2 className="h-4 w-4" aria-hidden />}
          {timeoutSubmitFailed ? 'Retry submit' : 'Submit response'}
        </button>
        {slow ? (
          <p role="status" className="text-xs text-muted">
            {SLOW_PENDING_MESSAGE}
          </p>
        ) : null}
      </section>
    </div>
  );
}
