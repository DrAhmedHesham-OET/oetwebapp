import { useCallback, useEffect, useRef, useState } from 'react';
import { CheckCircle2, Loader2, RotateCcw } from 'lucide-react';
import {
  acknowledgePlacementUnitStart,
  placementErrorCode,
  recordPlacementUnitPlay,
  reportPlacementEvent,
  reportPlacementUnitTechnical,
  startPlacementModule,
  submitPlacementResponses,
  type PlacementDeliveryUnit,
  type PlacementModule,
  type PlacementTechnicalReason,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import { usePlacementLeaveGuard } from './placement-leave-guard';
import { PARTS, partIndex, PRIMARY_BUTTON, SECONDARY_BUTTON } from './placement-shared';
import { StemText, StimulusText } from './placement-stimulus-text';
import { UnitAudio } from './placement-unit-audio';
import { SLOW_PENDING_MESSAGE, SLOW_REQUEST_MS, useSlowPending } from './use-slow-pending';

// ── Objective modules (LS / RD / LSN) ────────────────────────────────

/** Shown when repeated technical audio failures end Listening without enough evidence. */
export const LISTENING_TECHNICAL_END_MESSAGE =
  'We could not play enough audio on this device, so there is not enough Listening evidence for a level. Nothing was marked wrong.';

export function unitKeyOf(unit: PlacementDeliveryUnit): string {
  return unit.items.map((item) => item.item_id).join('|');
}

// Answers the candidate has chosen but not yet submitted survive a reload of the page: they are kept for this
// browser tab only (sessionStorage), keyed by attempt and unit, and dropped once the unit is submitted.
function selectionStorageKey(sessionId: string, unitKey: string): string {
  return `oet_placement_selection:${sessionId}:${unitKey}`;
}

function readStoredSelection(sessionId: string, unit: PlacementDeliveryUnit): Record<string, string> {
  try {
    const raw = window.sessionStorage.getItem(selectionStorageKey(sessionId, unitKeyOf(unit)));
    if (!raw) return {};
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') return {};
    const restored: Record<string, string> = {};
    for (const item of unit.items) {
      const value = (parsed as Record<string, unknown>)[item.item_id];
      // Only an option this unit really offers is restored.
      if (typeof value === 'string' && item.options.some((option) => option.option_id === value)) restored[item.item_id] = value;
    }
    return restored;
  } catch {
    return {};
  }
}

function writeStoredSelection(sessionId: string, unitKey: string, selected: Record<string, string>) {
  try {
    const key = selectionStorageKey(sessionId, unitKey);
    if (Object.keys(selected).length > 0) window.sessionStorage.setItem(key, JSON.stringify(selected));
    else window.sessionStorage.removeItem(key);
  } catch {
    // Storage blocked: the answers still stay on screen; only a reload would lose them.
  }
}

/** Seconds until a server-issued deadline; null when there is none or it
 *  does not parse (never treated as zero — that would auto-submit). */
export function useSecondsLeft(deadlineAt: string | null): number | null {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!deadlineAt) return;
    const tick = () => setNow(Date.now());
    const first = window.setTimeout(tick, 0);
    const interval = window.setInterval(tick, 1000);
    return () => {
      window.clearTimeout(first);
      window.clearInterval(interval);
    };
  }, [deadlineAt]);
  if (!deadlineAt) return null;
  // The engine emits nanosecond precision ("…00.123456789+00:00"); only
  // three fractional digits are guaranteed to parse (Safari rejects more).
  const parsed = Date.parse(deadlineAt.replace(/(\.\d{3})\d+/, '$1'));
  if (Number.isNaN(parsed)) return null;
  return Math.max(0, Math.round((parsed - now) / 1000));
}

/** The spoken low-time warning for a countdown: it changes only when the clock
 *  crosses 60, 30 or 10 seconds, so a screen reader announces three times, not
 *  once a second. Empty above one minute and at zero. */
function lowTimeAnnouncement(secondsLeft: number | null): string {
  if (secondsLeft === null || secondsLeft <= 0) return '';
  if (secondsLeft <= 10) return '10 seconds left';
  if (secondsLeft <= 30) return '30 seconds left';
  if (secondsLeft <= 60) return 'One minute left';
  return '';
}

export function UnitTimer({ secondsLeft, waitingForAudio }: { secondsLeft: number | null; waitingForAudio: boolean }) {
  // The live region is always rendered so its later text changes are announced.
  const status = (
    <span role="status" aria-live="polite" className="sr-only">
      {waitingForAudio ? '' : lowTimeAnnouncement(secondsLeft)}
    </span>
  );
  if (waitingForAudio) {
    return (
      <>
        <p className="text-xs text-muted">Timer starts when the audio begins</p>
        {status}
      </>
    );
  }
  if (secondsLeft === null) return status;
  const tone = secondsLeft <= 10 ? 'font-semibold text-danger-strong' : secondsLeft <= 60 ? 'text-warning-strong' : 'text-muted';
  return (
    <>
      <p className={`font-mono text-xs tabular-nums ${tone}`} aria-live="off">
        <span className="sr-only">Time left: </span>
        {Math.floor(secondsLeft / 60)}:{String(secondsLeft % 60).padStart(2, '0')}
      </p>
      {status}
    </>
  );
}

export function ObjectiveStage({
  sessionId,
  module,
  onProgress,
  onComplete,
}: {
  sessionId: string;
  module: PlacementModule;
  onProgress: (answered: number) => void;
  onComplete: () => void;
}) {
  const [unit, setUnit] = useState<PlacementDeliveryUnit | null>(null);
  const [deadlineAt, setDeadlineAt] = useState<string | null>(null);
  // Mandatory-first-play: an audio unit's answers/submit stay locked until
  // the real 'playing' event fires (never preload/loadedmetadata) — see
  // UnitAudio's onPlaybackStart below. Units with no audio have nothing to
  // wait for.
  const [playbackStarted, setPlaybackStarted] = useState(false);
  const [selected, setSelected] = useState<Record<string, string>>({});
  const [answered, setAnswered] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [audioAttempt, setAudioAttempt] = useState(0);
  const [loadAttempt, setLoadAttempt] = useState(0);
  // The timer ran out, the automatic submit failed, and the candidate has not yet
  // pressed Retry: while set, the timeout effect stays quiet instead of silently
  // re-firing the failed request every time the handler changes.
  const [timeoutSubmitFailed, setTimeoutSubmitFailed] = useState(false);
  // Repeated technical audio failures ended the module without enough evidence.
  const [technicalEnd, setTechnicalEnd] = useState(false);
  const playsRef = useRef(0);
  // Plays the server already counted for the unit on screen (also kept as state so the audio card re-mounts with it).
  const [unitPlays, setUnitPlays] = useState(0);
  // The server has the unit's audio start on record. While it does not, the submit sends the start again first.
  const startAckedRef = useRef(false);
  const startPromiseRef = useRef<Promise<boolean> | null>(null);
  const shownAtRef = useRef(Date.now());
  const currentKeyRef = useRef<string | null>(null);
  const settledKeyRef = useRef<string | null>(null);
  const completedRef = useRef(false);
  // The parent passes fresh closures every render (and re-renders on every
  // progress update). Holding them in a ref keeps `present` stable, so the
  // module-load effect below never re-fires mid-unit.
  const callbacksRef = useRef({ onProgress, onComplete });
  useEffect(() => {
    callbacksRef.current = { onProgress, onComplete };
  });

  // A question on screen is an active item: leaving (header Back / Dashboard,
  // closing the tab) asks first. Save & exit is only offered between parts.
  usePlacementLeaveGuard(
    unit !== null,
    'A question is in progress. Your earlier answers are saved, but this question’s timer keeps running and the answer you have not submitted is not saved. Finish the question first, or leave and continue later.',
    'objective',
  );

  const slow = useSlowPending(submitting, () =>
    reportPlacementEvent({ type: 'slow_request', sessionId, module, code: 'objective_submit', value: SLOW_REQUEST_MS }),
  );

  const finish = useCallback(() => {
    if (completedRef.current) return;
    completedRef.current = true;
    callbacksRef.current.onComplete();
  }, []);

  const present = useCallback(
    (next: PlacementDeliveryUnit | null) => {
      if (!next || next.module_complete) {
        finish();
        return;
      }
      // A reloaded unit keeps the plays the server already counted. When the allowance is spent,
      // the questions are usable straight away (the server clock was started before the reload)
      // and the audio component does not autoplay.
      const spentPlays = (next.plays_used ?? 0) >= (next.max_plays ?? 2);
      // The audio of a reloaded unit already began (the server stamped its start): the questions are usable at
      // once and the clock shown is the server's, instead of locking the answers until the audio plays again.
      const alreadyStarted = spentPlays || Boolean(next.started_at);
      playsRef.current = next.plays_used ?? 0;
      setUnitPlays(next.plays_used ?? 0);
      startAckedRef.current = Boolean(next.started_at);
      startPromiseRef.current = null;
      shownAtRef.current = Date.now();
      currentKeyRef.current = unitKeyOf(next);
      setSelected(readStoredSelection(sessionId, next));
      setDeadlineAt(alreadyStarted ? next.deadline_at : null);
      setPlaybackStarted(alreadyStarted);
      setAudioAttempt(0);
      setTimeoutSubmitFailed(false);
      setUnit(next);
    },
    [finish, sessionId],
  );

  // Keep the chosen, not yet submitted answers for a reload of this tab.
  useEffect(() => {
    if (unit) writeStoredSelection(sessionId, unitKeyOf(unit), selected);
  }, [selected, sessionId, unit]);

  useEffect(() => {
    let cancelled = false;
    startPlacementModule(sessionId, module)
      .then((next) => {
        if (!cancelled) present(next);
      })
      .catch((err) => {
        if (!cancelled) setError(readErrorMessage(err, 'Could not load the next questions.'));
      });
    return () => {
      cancelled = true;
    };
  }, [loadAttempt, module, present, sessionId]);

  /** Start the server clock for the unit on screen (idempotent engine-side).
   *  Called either immediately (no-audio units) or from the real 'playing'
   *  event (audio units) — both cases mean the unit is now genuinely usable,
   *  so this is also where the mandatory-first-play gate unlocks. */
  const startClock = useCallback(
    async (target: PlacementDeliveryUnit) => {
      const key = unitKeyOf(target);
      shownAtRef.current = Date.now();
      setPlaybackStarted(true);
      // The acknowledgement retries on its own. Its outcome is remembered: while the server has no start on
      // record, the submit sends it again before asking the server to accept the answers.
      const run = acknowledgePlacementUnitStart(sessionId, module).then(({ unit: started, ok }) => {
        if (currentKeyRef.current === key) {
          if (ok) startAckedRef.current = true;
          setDeadlineAt((started ?? target).deadline_at);
        }
        return ok;
      });
      startPromiseRef.current = run;
      await run;
    },
    [module, sessionId],
  );

  /** True once the server has the unit's start on record; sends it again (bounded) when it does not. */
  const ensureStartAcknowledged = useCallback(async (): Promise<boolean> => {
    if (startAckedRef.current) return true;
    const pending = startPromiseRef.current;
    if (pending && (await pending)) return true;
    const again = await acknowledgePlacementUnitStart(sessionId, module);
    if (again.ok) startAckedRef.current = true;
    return again.ok;
  }, [module, sessionId]);

  // A Listening unit always has audio: one that arrives without a clip is a
  // technical fault (handled as `audio_unavailable` by UnitAudio), never an
  // answerable silent question. Other modules have audio only when a clip is sent.
  const expectsAudio = module === 'LSN' || Boolean(unit?.audio_url);

  // Units without audio are usable the moment they render.
  useEffect(() => {
    if (!unit || expectsAudio) return;
    void startClock(unit);
  }, [expectsAudio, startClock, unit]);

  const secondsLeft = useSecondsLeft(deadlineAt);
  const audioGate = !expectsAudio || playbackStarted;

  const handleSubmit = useCallback(
    async (isTimeout: boolean) => {
      if (!unit || submitting) return;
      // A manual submit can't reach the button while it's disabled, but
      // guard the handler itself too — the timeout path can never hit this
      // since deadlineAt (and secondsLeft) never leave null until the same
      // startClock() call that sets playbackStarted=true.
      if (!isTimeout && !audioGate) return;
      const key = unitKeyOf(unit);
      if (settledKeyRef.current === key) return;
      const elapsed = Math.max(0, Date.now() - shownAtRef.current);
      const responses = unit.items.map((item) => ({
        itemId: item.item_id,
        selectedOptionId: selected[item.item_id] ?? null,
        responseMs: Math.min(elapsed, 20 * 60 * 1000),
        timedOut: isTimeout,
      }));
      if (!isTimeout && responses.some((response) => response.selectedOptionId === null)) {
        setError(unit.items.length === 1 ? 'Choose an answer to continue.' : 'Answer every question in this set before continuing.');
        return;
      }
      settledKeyRef.current = key;
      setSubmitting(true);
      setError(null);
      setNotice(null);
      if (isTimeout) reportPlacementEvent({ type: 'auto_submit', sessionId, module, code: 'objective_timeout' });
      try {
        // Best effort: the server accepts the answers of a unit whose play it recorded even when this fails.
        if (expectsAudio) await ensureStartAcknowledged();
        let result: Awaited<ReturnType<typeof submitPlacementResponses>>;
        try {
          result = await submitPlacementResponses(sessionId, responses, Math.max(0, playsRef.current - 1));
        } catch (firstError) {
          if (placementErrorCode(firstError) !== 'placement_audio_not_started') throw firstError;
          // The start of the audio never reached the server. Report it again, then send the same answers once more.
          startAckedRef.current = false;
          // The earlier acknowledgement already settled: without clearing it the re-send would be skipped.
          startPromiseRef.current = null;
          await ensureStartAcknowledged();
          result = await submitPlacementResponses(sessionId, responses, Math.max(0, playsRef.current - 1));
        }
        const total = answered + unit.items.length;
        // The answers are on the server now: the browser's copy is no longer needed.
        writeStoredSelection(sessionId, key, {});
        setAnswered(total);
        callbacksRef.current.onProgress(total);
        present(result.next);
      } catch (err) {
        settledKeyRef.current = null;
        // The server already holds this answer (the earlier response was lost on the way back):
        // move to the unit the engine has already delivered instead of asking the candidate to
        // submit an answer the server has moved past.
        if (placementErrorCode(err) === 'placement_stale_submission') {
          try {
            const next = await startPlacementModule(sessionId, module);
            const total = answered + unit.items.length;
            setAnswered(total);
            callbacksRef.current.onProgress(total);
            present(next);
            return;
          } catch {
            // Fall through to the plain error: the next unit can be fetched by reloading.
          }
        }
        // A failed automatic submit waits for the candidate's Retry; it never loops.
        if (isTimeout) setTimeoutSubmitFailed(true);
        setError(
          placementErrorCode(err) === 'placement_audio_not_started'
            ? 'Your answers are safe on this page. We could not confirm the start of the audio with our server yet. Check your connection, then press the button again - nothing is lost and no play is used.'
            : readErrorMessage(err, 'Could not save your answers — check your connection and try again.'),
        );
      } finally {
        setSubmitting(false);
      }
    },
    [answered, audioGate, ensureStartAcknowledged, expectsAudio, module, present, selected, sessionId, submitting, unit],
  );

  useEffect(() => {
    if (secondsLeft === 0 && unit && deadlineAt && !submitting && !timeoutSubmitFailed) {
      // The server records late submissions as omissions (grace window) —
      // auto-submit keeps the candidate moving.
      void handleSubmit(true);
    }
  }, [deadlineAt, handleSubmit, secondsLeft, submitting, timeoutSubmitFailed, unit]);

  // A unit whose media failed is excluded from scoring; the engine serves a
  // replacement. Never scored as wrong, never charged against the timer.
  const handleTechnical = useCallback(
    async (reason: PlacementTechnicalReason) => {
      if (!unit) return;
      const key = unitKeyOf(unit);
      if (settledKeyRef.current === key) return;
      settledKeyRef.current = key;
      setDeadlineAt(null);
      setError(null);
      setNotice('Technical audio problem — loading a replacement item. This item will not be scored.');
      try {
        const result = await reportPlacementUnitTechnical(sessionId, module, reason);
        if (!result.next || result.next.module_complete) {
          // Repeated technical failures ended this part. Say so plainly, then let
          // the candidate move on, instead of silently completing the module.
          setNotice(null);
          setUnit(null);
          setTechnicalEnd(true);
          return;
        }
        present(result.next);
      } catch {
        settledKeyRef.current = null;
        setNotice(null);
        setError('The audio could not be loaded. Check your connection, then reload the audio.');
      }
    },
    [module, present, sessionId, unit],
  );

  if (technicalEnd) {
    return (
      <section className="space-y-4 rounded-2xl border border-border bg-surface p-5 sm:p-6">
        <p role="status" className="text-sm leading-relaxed text-navy">
          {LISTENING_TECHNICAL_END_MESSAGE}
        </p>
        <button type="button" onClick={finish} className={PRIMARY_BUTTON}>
          Continue
        </button>
      </section>
    );
  }

  if (!unit) {
    return error ? (
      <div className="space-y-3 rounded-2xl border border-border bg-surface p-5 sm:p-6">
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
        <button
          type="button"
          onClick={() => {
            setError(null);
            setLoadAttempt((attempt) => attempt + 1);
          }}
          className={SECONDARY_BUTTON}
        >
          <RotateCcw className="h-4 w-4" aria-hidden /> Try again
        </button>
      </div>
    ) : (
      <div className="flex items-center gap-2 text-sm text-muted" role="status">
        <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing {PARTS[partIndex(module)].name}…
      </div>
    );
  }

  // The server numbers the unit (answered items + 1) so a reload shows the same numbers; the browser's own count
  // is only the fallback for a unit stored before that field existed.
  const firstNumber = unit.first_number ?? answered + 1;
  const isSingle = unit.items.length === 1;
  const unitKey = unitKeyOf(unit);
  // Reading only: on a wide screen the text sits in a sticky, scrollable column
  // beside the questions. Below `lg` everything stacks exactly as before.
  const twoColumn = module === 'RD' && Boolean(unit.stimulus_text);

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-3">
        <p className="text-sm text-muted">
          {isSingle ? `Question ${firstNumber}` : `Questions ${firstNumber}–${firstNumber + unit.items.length - 1}`}
        </p>
        <UnitTimer secondsLeft={secondsLeft} waitingForAudio={expectsAudio && !deadlineAt} />
      </div>

      {notice ? (
        <p role="status" className="rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
          {notice}
        </p>
      ) : null}

      {expectsAudio ? (
        <UnitAudio
          key={`${unitKey}#${audioAttempt}`}
          audioUrl={unit.audio_url ?? ''}
          maxPlays={unit.max_plays ?? 2}
          initialPlays={unitPlays}
          onPlaybackStart={() => void startClock(unit)}
          onPlay={(plays) => {
            playsRef.current = plays;
            setUnitPlays(plays);
            // Persist the play so a reload cannot hand out a fresh allowance. It goes after the start
            // acknowledgement (the two used to race each other on the server) and carries the play number, so a
            // retried report is never counted twice. Best effort: playback and the submit never wait for it.
            const afterStart: Promise<boolean> = startPromiseRef.current ?? Promise.resolve(true);
            void afterStart
              .catch(() => false)
              .then(() => recordPlacementUnitPlay(sessionId, module, unitKey, plays))
              .then((recorded) => {
                if (typeof recorded === 'number' && currentKeyRef.current === unitKey) startAckedRef.current = true;
              });
          }}
          onFailure={handleTechnical}
        />
      ) : null}

      <div className={twoColumn ? 'space-y-4 lg:grid lg:grid-cols-2 lg:items-start lg:gap-6 lg:space-y-0' : 'space-y-4'}>
        {unit.stimulus_text ? (
          <section
            className={`rounded-2xl border border-border bg-primary/5 p-5 sm:p-6${
              twoColumn
                ? ' min-w-0 lg:sticky lg:top-4 lg:max-h-[calc(100dvh-8rem)] lg:overflow-y-auto focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/40'
                : ''
            }`}
            aria-label="Reading text"
            tabIndex={twoColumn ? 0 : undefined}
          >
            <p className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted">Read the text</p>
            <StimulusText text={unit.stimulus_text} />
          </section>
        ) : null}

        <div className="min-w-0 space-y-4">
          {unit.items.map((item, index) => (
            <QuestionCard
              key={item.item_id}
              number={firstNumber + index}
              item={item}
              value={selected[item.item_id] ?? null}
              disabled={submitting || !audioGate}
              onChange={(optionId) => setSelected((current) => ({ ...current, [item.item_id]: optionId }))}
            />
          ))}

          {error ? (
            <div className="space-y-2">
              <p role="alert" className="text-sm text-danger-strong">
                {error}
              </p>
              {expectsAudio && !deadlineAt ? (
                <button
                  type="button"
                  onClick={() => {
                    setError(null);
                    setAudioAttempt((attempt) => attempt + 1);
                  }}
                  className={SECONDARY_BUTTON}
                >
                  <RotateCcw className="h-4 w-4" aria-hidden /> Reload audio
                </button>
              ) : null}
            </div>
          ) : null}

          <button
            type="button"
            onClick={() => void handleSubmit(timeoutSubmitFailed)}
            disabled={submitting || !audioGate}
            className={PRIMARY_BUTTON}
          >
            {submitting ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <CheckCircle2 className="h-4 w-4" aria-hidden />}
            {timeoutSubmitFailed ? 'Retry submit' : isSingle ? 'Next' : 'Submit answers'}
          </button>
          {slow ? (
            <p role="status" className="text-xs text-muted">
              {SLOW_PENDING_MESSAGE}
            </p>
          ) : null}
          {!audioGate ? (
            <p className="text-xs text-muted">The questions open for answers as soon as the audio starts.</p>
          ) : null}
        </div>
      </div>
    </div>
  );
}

export function QuestionCard({
  number,
  item,
  value,
  disabled,
  onChange,
}: {
  number: number;
  item: PlacementDeliveryUnit['items'][number];
  value: string | null;
  disabled: boolean;
  onChange: (optionId: string) => void;
}) {
  // A plain div + role="radiogroup" keeps the prompt inside the card — a
  // <legend> is laid across the fieldset border and escaped it visually.
  const promptId = `placement-q-${item.item_id}`;
  return (
    <div role="radiogroup" aria-labelledby={promptId} className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6">
      <p id={promptId} className="break-words text-base font-semibold leading-relaxed text-navy">
        <span className="mr-2 text-muted">{number}.</span>
        <StemText text={item.stem} />
      </p>
      <div className="mt-4 space-y-2.5">
        {item.options.map((option) => (
          <label
            key={option.option_id}
            className="flex min-h-11 w-full cursor-pointer items-center gap-3 rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy transition hover:border-primary/60 has-[:checked]:border-primary has-[:checked]:bg-primary/5 has-[:focus-visible]:ring-2 has-[:focus-visible]:ring-primary/40"
          >
            <input
              type="radio"
              className="h-4 w-4 shrink-0 accent-primary"
              name={item.item_id}
              value={option.option_id}
              checked={value === option.option_id}
              disabled={disabled}
              onChange={() => onChange(option.option_id)}
            />
            <span className="break-words">{option.text}</span>
          </label>
        ))}
      </div>
    </div>
  );
}
