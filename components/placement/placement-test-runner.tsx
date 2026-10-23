'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertTriangle, Loader2, RotateCcw } from 'lucide-react';
import { ResultReportCard } from '@/components/placement/result-report-card';
import {
  PLACEMENT_DEFAULT_GOAL,
  createPlacementSession,
  fetchPlacementActiveSession,
  fetchPlacementFullResult,
  fetchPlacementHistory,
  fetchPlacementReceptiveResult,
  fetchPlacementSessionState,
  fetchPlacementStatus,
  isPlacementNotFoundError,
  isPlacementReportProcessing,
  readStoredPlacementSession,
  reportPlacementEvent,
  writeStoredPlacementSession,
  type PlacementGoal,
  type PlacementHistoryItem,
  type PlacementModule,
  type PlacementResultReport,
  type PlacementSessionState,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import {
  PARTS,
  PLACEMENT_EXIT_HREF,
  PRIMARY_BUTTON,
  SECONDARY_BUTTON,
  partEntryHeading,
  partIndex,
  partTimeEstimate,
} from './placement-shared';
import { ProgressHeader, TransitionCard, OverviewCard, primePlacementAudio, AudioCheckCard, MicCheckCard } from './placement-preflight';
import { GoalCard, formatGoalSummary } from './placement-goal';
import { ReadinessCheckCard } from './placement-readiness';
import { TutorialCard } from './placement-tutorial';
import { AssessingCard } from './placement-assessing';
import { PlacementLiveReport } from './placement-live-report';
import { ObjectiveStage } from './placement-objective-stage';
import { SpeakingStage } from './placement-speaking-stage';
import { WritingStage } from './placement-writing-stage';

/**
 * The free General-English placement journey, in five parts:
 * Language Systems → Reading → Listening → Speaking → Writing. A new attempt
 * starts with a goal step, an overview, a device readiness check and a short
 * practice tutorial (none of them scored); then each part has a transition
 * screen and a persistent "Part X of 5" header. Every screen reports engine
 * truth — unmeasured modules show as unmeasured; responses still being assessed
 * show as being assessed, never as scores. Unit clocks are started server-side
 * only once a unit is actually usable, so buffering is never charged to the
 * candidate.
 *
 * Resume: the server's active session (any device) decides where to continue;
 * the local key is only a fast path. Save & exit is offered on the transition
 * screens only, never during an active timed, audio or recording item.
 */

type Screen =
  | { kind: 'loading' }
  | { kind: 'disabled' }
  | { kind: 'attempt-unavailable'; reason: 'expired' | 'error' | 'unreachable' }
  | { kind: 'goal' }
  | { kind: 'overview' }
  | { kind: 'readiness' }
  | { kind: 'tutorial' }
  | { kind: 'part-intro' }
  | { kind: 'resume'; target: Screen }
  | { kind: 'objective'; module: PlacementModule }
  | { kind: 'module-complete'; module: 'LS' | 'RD' }
  | { kind: 'audio-check' }
  | { kind: 'foundation-complete' }
  | { kind: 'mic-check' }
  | { kind: 'speaking' }
  | { kind: 'speaking-complete' }
  | { kind: 'writing-intro' }
  | { kind: 'writing' }
  | { kind: 'assessing' }
  | { kind: 'results' };

/** Header position for a screen: the part on screen and how many are done. */
function headerFor(screen: Screen): { part: number; completed: number } | null {
  switch (screen.kind) {
    case 'resume':
      return headerFor(screen.target);
    case 'part-intro':
      return { part: 0, completed: 0 };
    case 'objective':
      return { part: partIndex(screen.module), completed: partIndex(screen.module) };
    case 'module-complete':
      return { part: partIndex(screen.module), completed: partIndex(screen.module) + 1 };
    case 'audio-check':
      return { part: 2, completed: 2 };
    case 'foundation-complete':
      return { part: 2, completed: 3 };
    case 'mic-check':
    case 'speaking':
      return { part: 3, completed: 3 };
    case 'speaking-complete':
      return { part: 3, completed: 4 };
    case 'writing-intro':
    case 'writing':
      return { part: 4, completed: 4 };
    case 'assessing':
      return { part: 4, completed: 5 };
    default:
      return null;
  }
}

/** The part a session is up to, 1..5 (6 when every part is complete), from its
 *  status fields. */
function partFromStatuses(state: PlacementSessionState): number {
  if (state.ls_status !== 'complete') return 1;
  if (state.rd_status !== 'complete') return 2;
  if (state.lsn_status !== 'complete') return 3;
  if (state.spk_status !== 'complete') return 4;
  if (state.wrt_status !== 'complete') return 5;
  return 6;
}

/** Where a reloaded, still-open session should pick up. `current_part` leads;
 *  the status fields back it up, and the earlier of the two wins so a part is
 *  never skipped. Listening and Speaking resume through their check screens:
 *  audio autoplay needs a fresh tap, and the microphone needs permission again. */
function resumeScreen(state: PlacementSessionState): Screen {
  if (state.has_result) return { kind: 'results' };
  const fromStatuses = partFromStatuses(state);
  const reported = typeof state.current_part === 'number' && state.current_part >= 1 ? Math.floor(state.current_part) : null;
  const part = reported === null ? fromStatuses : Math.min(reported, fromStatuses);
  switch (part) {
    case 1:
      return { kind: 'objective', module: 'LS' };
    case 2:
      return { kind: 'objective', module: 'RD' };
    case 3:
      return { kind: 'audio-check' };
    case 4:
      return { kind: 'mic-check' };
    case 5:
      return { kind: 'writing' };
    default:
      return { kind: 'assessing' };
  }
}

/** A "Welcome back" card sits in front of the parts that start straight into
 *  a question or a task. */
function withWelcomeBack(target: Screen): Screen {
  return target.kind === 'objective' || target.kind === 'writing' ? { kind: 'resume', target } : target;
}

type ResumeOutcome =
  | { kind: 'none' }
  | { kind: 'resume'; state: PlacementSessionState }
  | { kind: 'unavailable'; reason: 'expired' | 'error' | 'unreachable' };

/** Ask the server for the open attempt (any device). The server's answer is the
 *  truth: an open attempt resumes, and "no open attempt" wins over a stale local
 *  key, which is then cleared. The local key is only a fast path for when the
 *  server cannot be reached; if that fails too, the candidate is told so and can
 *  retry, never silently treated as having no attempt. */
async function resolveResume(): Promise<ResumeOutcome> {
  const stored = readStoredPlacementSession();
  let serverUnreachable = false;
  try {
    const active = await fetchPlacementActiveSession();
    if (active) {
      if (stored && stored !== active.session_id) {
        // This device was pointing at a different attempt: the server's wins.
        reportPlacementEvent({ type: 'resume_server_wins', sessionId: active.session_id, code: 'other_session' });
      }
      writeStoredPlacementSession(active.session_id);
      return { kind: 'resume', state: active };
    }
    // The server has no open attempt: it wins over a local key left behind. A key that pointed at an
    // attempt the server no longer offers is reported as such (never silently treated as a new candidate).
    if (stored) {
      reportPlacementEvent({ type: 'resume_server_wins', sessionId: stored, code: 'no_active_session' });
      writeStoredPlacementSession(null);
      return { kind: 'unavailable', reason: 'expired' };
    }
    return { kind: 'none' };
  } catch (error) {
    // A server that predates the route answers 404: not a failure, just no answer.
    serverUnreachable = !isPlacementNotFoundError(error);
  }

  // The active-session route gave no answer: use the stored key if there is one.
  if (!stored) return serverUnreachable ? { kind: 'unavailable', reason: 'unreachable' } : { kind: 'none' };
  try {
    return { kind: 'resume', state: await fetchPlacementSessionState(stored) };
  } catch (error) {
    if (isPlacementNotFoundError(error)) {
      writeStoredPlacementSession(null);
      return { kind: 'unavailable', reason: 'expired' };
    }
    return { kind: 'unavailable', reason: 'error' };
  }
}

// ── Runner ───────────────────────────────────────────────────────────

export function PlacementTestRunner() {
  const router = useRouter();
  const [screen, setScreen] = useState<Screen>({ kind: 'loading' });
  const [loadRun, setLoadRun] = useState(0);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [sessionId, setSessionId] = useState<string | null>(null);
  const [history, setHistory] = useState<PlacementHistoryItem[]>([]);
  const [receptiveReport, setReceptiveReport] = useState<PlacementResultReport | null>(null);
  const [fullReport, setFullReport] = useState<PlacementResultReport | null>(null);
  const [answeredInPart, setAnsweredInPart] = useState(0);
  const [busy, setBusy] = useState(false);
  const [goal, setGoal] = useState<PlacementGoal>(PLACEMENT_DEFAULT_GOAL);
  const [goalDetail, setGoalDetail] = useState('');
  // The microphone clip recorded in the readiness check, for the tutorial.
  const [readinessClipUrl, setReadinessClipUrl] = useState<string | null>(null);
  const readinessClipRef = useRef<string | null>(null);
  // Admin-approved extra time, as reported by the server. Display only — the
  // candidate has no control over it.
  const [extraTimePercent, setExtraTimePercent] = useState<number | null>(null);
  const topRef = useRef<HTMLDivElement | null>(null);

  const refreshHistory = useCallback(async () => {
    try {
      setHistory(await fetchPlacementHistory());
    } catch {
      // History is a nice-to-have on this screen — the journey continues.
    }
  }, []);

  const replaceReadinessClip = useCallback((url: string | null) => {
    if (readinessClipRef.current) URL.revokeObjectURL(readinessClipRef.current);
    readinessClipRef.current = url;
    setReadinessClipUrl(url);
  }, []);

  useEffect(
    () => () => {
      if (readinessClipRef.current) URL.revokeObjectURL(readinessClipRef.current);
    },
    [],
  );

  const go = useCallback((next: Screen) => {
    if (next.kind === 'objective') setAnsweredInPart(0);
    setErrorMessage(null);
    setScreen(next);
    // New part on screen: bring its top into view (mobile keeps scroll).
    topRef.current?.scrollIntoView?.({ block: 'start' });
  }, []);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const status = await fetchPlacementStatus();
        if (cancelled) return;
        if (!status.enabled) {
          setScreen({ kind: 'disabled' });
          return;
        }
        setExtraTimePercent(status.extraTimePercent ?? null);
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(readErrorMessage(error, 'The placement test is not available right now.'));
          setScreen({ kind: 'disabled' });
        }
        return;
      }

      const [, outcome] = await Promise.all([refreshHistory(), resolveResume()]);
      if (cancelled) return;
      if (outcome.kind === 'none') {
        setScreen({ kind: 'goal' });
        return;
      }
      if (outcome.kind === 'unavailable') {
        setScreen({ kind: 'attempt-unavailable', reason: outcome.reason });
        return;
      }

      const state = outcome.state;
      const target = resumeScreen(state);
      try {
        if (target.kind === 'results') {
          const report = await fetchPlacementFullResult(state.session_id);
          setFullReport(report);
          // A finished result is no longer an open attempt on this device either.
          if (!isPlacementReportProcessing(report)) writeStoredPlacementSession(null);
        }
      } catch {
        if (!cancelled) setScreen({ kind: 'attempt-unavailable', reason: 'error' });
        return;
      }
      if (cancelled) return;
      setSessionId(state.session_id);
      setScreen(withWelcomeBack(target));
    })();
    return () => {
      cancelled = true;
    };
  }, [loadRun, refreshHistory]);

  // When the step changes, keyboard and screen-reader users land on the new
  // screen's heading (or, for the question screens that have none, on the part
  // title above them). The scroll position is left to `go()`.
  const focusKey = screen.kind === 'objective' ? `objective:${screen.module}` : screen.kind;
  useEffect(() => {
    const root = topRef.current;
    if (!root || focusKey === 'loading') return;
    const target = root.querySelector<HTMLElement>('h1, h2') ?? root.querySelector<HTMLElement>('[data-placement-heading]');
    if (!target) return;
    if (!target.hasAttribute('tabindex')) target.setAttribute('tabindex', '-1');
    target.focus({ preventScroll: true });
  }, [focusKey]);

  const startSession = useCallback(async () => {
    setErrorMessage(null);
    setBusy(true);
    try {
      const created = await createPlacementSession({ goal, detail: goalDetail });
      writeStoredPlacementSession(created.sessionId);
      setSessionId(created.sessionId);
      setReceptiveReport(null);
      setFullReport(null);
      replaceReadinessClip(null);
      go({ kind: 'part-intro' });
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'Could not start the test — please try again.'));
    } finally {
      setBusy(false);
    }
  }, [go, goal, goalDetail, replaceReadinessClip]);

  const handleModuleComplete = useCallback(
    async (module: PlacementModule) => {
      if (!sessionId) return;
      if (module === 'LS' || module === 'RD') {
        go({ kind: 'module-complete', module });
        return;
      }
      try {
        setReceptiveReport(await fetchPlacementReceptiveResult(sessionId));
      } catch {
        setReceptiveReport(null);
      }
      go({ kind: 'foundation-complete' });
    },
    [go, sessionId],
  );

  /** Opens the report once the assessment is finished (or, on request, as it
   *  stands: a report that is still being assessed keeps refreshing itself). */
  const openResults = useCallback(async () => {
    if (!sessionId) return;
    setErrorMessage(null);
    try {
      const report = await fetchPlacementFullResult(sessionId);
      setFullReport(report);
      // A finished result is no longer an open attempt: forget the local fast-path key.
      if (!isPlacementReportProcessing(report)) writeStoredPlacementSession(null);
      go({ kind: 'results' });
      await refreshHistory();
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'Your result is still being prepared — please try again in a moment.'));
    }
  }, [go, refreshHistory, sessionId]);

  const startNewAttempt = useCallback(() => {
    writeStoredPlacementSession(null);
    setSessionId(null);
    setReceptiveReport(null);
    setFullReport(null);
    replaceReadinessClip(null);
    go({ kind: 'goal' });
  }, [go, replaceReadinessClip]);

  const exitToDashboard = useCallback(() => {
    router.push(PLACEMENT_EXIT_HREF);
  }, [router]);

  if (screen.kind === 'loading') {
    return (
      <div className="flex min-h-[50vh] items-center justify-center gap-3 text-sm text-muted" role="status">
        <Loader2 className="h-5 w-5 animate-spin" aria-hidden /> Loading the placement test…
      </div>
    );
  }

  if (screen.kind === 'disabled') {
    return (
      <div className="mx-auto max-w-xl space-y-3 rounded-2xl border border-border bg-surface p-6 text-center">
        <AlertTriangle className="mx-auto h-8 w-8 text-warning-strong" aria-hidden />
        <h2 className="text-lg font-semibold text-navy">Placement test unavailable</h2>
        <p className="text-sm text-muted">
          {errorMessage ?? 'The free placement test has not been switched on for your account yet. Please check back soon.'}
        </p>
        {errorMessage ? (
          // The status check itself failed (not "switched off"): offer another go.
          <button
            type="button"
            onClick={() => {
              setErrorMessage(null);
              setScreen({ kind: 'loading' });
              setLoadRun((count) => count + 1);
            }}
            className={PRIMARY_BUTTON}
          >
            <RotateCcw className="h-4 w-4" aria-hidden /> Try again
          </button>
        ) : null}
      </div>
    );
  }

  if (screen.kind === 'attempt-unavailable') {
    const expired = screen.reason === 'expired';
    // The server could not be asked at all and this device holds no attempt: a new
    // attempt is not offered, because one may already be open on the server.
    const unreachable = screen.reason === 'unreachable';
    return (
      <div className="mx-auto max-w-xl space-y-4 rounded-2xl border border-border bg-surface p-6">
        <AlertTriangle className="h-8 w-8 text-warning-strong" aria-hidden />
        <div className="space-y-2">
          <h2 className="text-lg font-semibold text-navy">
            {expired
              ? 'Your previous attempt is no longer available'
              : unreachable
                ? 'We could not check for an unfinished attempt'
                : 'We could not reopen your attempt'}
          </h2>
          <p className="text-sm text-muted">
            {expired
              ? 'That attempt has expired or been removed, so it cannot be continued. Any earlier results are still in your history. Start a new attempt to take the test again.'
              : unreachable
                ? 'Check your connection and try again. We need to confirm whether you already have a test in progress before starting a new one, so none of your earlier answers are lost.'
                : 'Check your connection and try again. If it keeps failing, you can start a new attempt instead.'}
          </p>
        </div>
        <div className="flex flex-col gap-3 sm:flex-row">
          {expired ? null : (
            <button
              type="button"
              onClick={() => {
                setScreen({ kind: 'loading' });
                setLoadRun((count) => count + 1);
              }}
              className={PRIMARY_BUTTON}
            >
              <RotateCcw className="h-4 w-4" aria-hidden /> Try again
            </button>
          )}
          {unreachable ? null : (
            <button type="button" onClick={startNewAttempt} className={expired ? PRIMARY_BUTTON : SECONDARY_BUTTON}>
              Start a new attempt
            </button>
          )}
          <Link href="/placement-test/history" className={SECONDARY_BUTTON}>
            View result history
          </Link>
        </div>
      </div>
    );
  }

  const header = headerFor(screen);
  const partFraction = screen.kind === 'objective' ? Math.min(answeredInPart / 15, 0.9) : 0;
  // Reading only: wide screens show the text beside the questions, so the page
  // gets room for two columns. Every other screen keeps the narrow column.
  const wide = screen.kind === 'objective' && screen.module === 'RD';

  return (
    <div ref={topRef} className={`mx-auto w-full scroll-mt-4 space-y-6 ${wide ? 'max-w-3xl lg:max-w-6xl' : 'max-w-3xl'}`}>
      {header ? <ProgressHeader part={header.part} completed={header.completed} fraction={partFraction} /> : null}

      {screen.kind === 'goal' ? (
        <GoalCard
          goal={goal}
          detail={goalDetail}
          onGoalChange={setGoal}
          onDetailChange={setGoalDetail}
          onContinue={() => go({ kind: 'overview' })}
        />
      ) : null}

      {screen.kind === 'overview' ? (
        <OverviewCard
          history={history}
          extraTimePercent={extraTimePercent}
          goalSummary={formatGoalSummary(goal, goalDetail)}
          onChangeGoal={() => go({ kind: 'goal' })}
          onStart={() => go({ kind: 'readiness' })}
        />
      ) : null}

      {screen.kind === 'readiness' ? (
        <ReadinessCheckCard
          clipUrl={readinessClipUrl}
          onClipChange={replaceReadinessClip}
          onContinue={() => go({ kind: 'tutorial' })}
        />
      ) : null}

      {screen.kind === 'tutorial' ? (
        <TutorialCard clipUrl={readinessClipUrl} busy={busy} error={errorMessage} onStart={startSession} />
      ) : null}

      {screen.kind === 'part-intro' ? (
        <TransitionCard
          heading={partEntryHeading('LS')}
          text={`Grammar and vocabulary in context. Approx. ${partTimeEstimate('LS')}.`}
          ctaLabel="Start Part 1"
          onContinue={() => go({ kind: 'objective', module: 'LS' })}
        />
      ) : null}

      {screen.kind === 'resume' ? (
        <TransitionCard
          heading="Welcome back"
          text={`Your progress is saved on our servers, so your earlier answers are kept. Next: ${resumePartName(screen.target)}.`}
          ctaLabel={`Continue to ${resumePartName(screen.target)}`}
          onContinue={() => go(screen.target)}
        />
      ) : null}

      {screen.kind === 'objective' && sessionId ? (
        <ObjectiveStage
          key={screen.module}
          sessionId={sessionId}
          module={screen.module}
          onProgress={setAnsweredInPart}
          onComplete={() => handleModuleComplete(screen.module)}
        />
      ) : null}

      {screen.kind === 'module-complete' && screen.module === 'LS' ? (
        <TransitionCard
          completed
          heading="Language Systems complete"
          text={`Next: ${partEntryHeading('RD')}. Approx. ${partTimeEstimate('RD')}.`}
          ctaLabel="Continue to Reading"
          onContinue={() => go({ kind: 'objective', module: 'RD' })}
          onSaveAndExit={exitToDashboard}
        />
      ) : null}

      {screen.kind === 'module-complete' && screen.module === 'RD' ? (
        <TransitionCard
          completed
          heading="Reading complete"
          text={`Next: ${partEntryHeading('LSN')}. Approx. ${partTimeEstimate('LSN')}. Please use headphones if available.`}
          ctaLabel="Check Audio"
          onContinue={() => go({ kind: 'audio-check' })}
          onSaveAndExit={exitToDashboard}
        />
      ) : null}

      {screen.kind === 'audio-check' ? (
        <AudioCheckCard
          onStart={() => {
            // This tap is the user gesture that unlocks audio playback for the
            // whole Listening part (see primePlacementAudio).
            primePlacementAudio();
            go({ kind: 'objective', module: 'LSN' });
          }}
        />
      ) : null}

      {screen.kind === 'foundation-complete' ? (
        <TransitionCard
          completed
          badge="Core checkpoint"
          heading="Foundation section complete"
          text={`Language Systems, Reading and Listening are done. This is useful interim value, not your final four-skill profile. Next: ${partEntryHeading('SPK')}. Approx. ${partTimeEstimate('SPK')}. You will check your microphone first.`}
          ctaLabel="Continue to Speaking"
          onContinue={() => go({ kind: 'mic-check' })}
          onSaveAndExit={exitToDashboard}
        >
          {receptiveReport ? (
            <ResultReportCard title="Your foundation profile" report={receptiveReport} embedded />
          ) : null}
        </TransitionCard>
      ) : null}

      {screen.kind === 'mic-check' ? <MicCheckCard onStart={() => go({ kind: 'speaking' })} /> : null}

      {screen.kind === 'speaking' && sessionId ? (
        <SpeakingStage sessionId={sessionId} onComplete={() => go({ kind: 'speaking-complete' })} />
      ) : null}

      {screen.kind === 'speaking-complete' ? (
        <TransitionCard
          completed
          heading="Speaking complete"
          text={`Next: ${partEntryHeading('WRT')}. Approx. ${partTimeEstimate('WRT')}.`}
          ctaLabel="Continue to Writing"
          onContinue={() => go({ kind: 'writing-intro' })}
          onSaveAndExit={exitToDashboard}
        />
      ) : null}

      {screen.kind === 'writing-intro' ? (
        <TransitionCard
          heading={partEntryHeading('WRT')}
          text={`3 tasks, approx. ${partTimeEstimate('WRT')}. Each task has its own countdown, which starts when the task opens, and your draft is saved as you type. Desktop or laptop is recommended for longer upper-level responses.`}
          ctaLabel="Start Part 5"
          onContinue={() => go({ kind: 'writing' })}
          onSaveAndExit={exitToDashboard}
        />
      ) : null}

      {screen.kind === 'writing' && sessionId ? (
        <WritingStage sessionId={sessionId} onComplete={() => go({ kind: 'assessing' })} />
      ) : null}

      {screen.kind === 'assessing' && sessionId ? (
        <AssessingCard sessionId={sessionId} error={errorMessage} onAssessed={openResults} onSaveAndExit={exitToDashboard} />
      ) : null}

      {screen.kind === 'results' && fullReport && sessionId ? (
        <div className="space-y-4">
          <PlacementLiveReport key={sessionId} sessionId={sessionId} initial={fullReport} title="Your placement profile" />
          <div className="flex flex-col gap-3 sm:flex-row sm:justify-center">
            <Link href="/placement-test/history" className={SECONDARY_BUTTON}>
              View result history
            </Link>
            <button type="button" onClick={startNewAttempt} className={SECONDARY_BUTTON}>
              <RotateCcw className="h-4 w-4" aria-hidden /> Start a new attempt
            </button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

/** Name of the part a "Welcome back" card leads into. */
function resumePartName(target: Screen): string {
  if (target.kind === 'objective') return PARTS[partIndex(target.module)].name;
  if (target.kind === 'writing') return PARTS[partIndex('WRT')].name;
  return 'your next part';
}
