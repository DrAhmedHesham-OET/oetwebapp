'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertTriangle, Loader2, RotateCcw } from 'lucide-react';
import { ResultReportCard } from '@/components/placement/result-report-card';
import {
  PLACEMENT_ACTIVE_SESSION_KEY,
  PLACEMENT_DEFAULT_GOAL,
  createPlacementSession,
  fetchPlacementActiveSession,
  fetchPlacementFullResult,
  fetchPlacementHistory,
  fetchPlacementReceptiveResult,
  fetchPlacementSessionState,
  fetchPlacementStatus,
  isPlacementNotFoundError,
  type PlacementGoal,
  type PlacementHistoryItem,
  type PlacementModule,
  type PlacementResultReport,
  type PlacementSessionState,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import { PARTS, PLACEMENT_EXIT_HREF, PRIMARY_BUTTON, SECONDARY_BUTTON, partIndex } from './placement-shared';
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
  | { kind: 'attempt-unavailable'; reason: 'expired' | 'error' }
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

function readStoredSession(): string | null {
  try {
    return window.localStorage.getItem(PLACEMENT_ACTIVE_SESSION_KEY);
  } catch {
    return null;
  }
}

function writeStoredSession(sessionId: string | null) {
  try {
    if (sessionId) window.localStorage.setItem(PLACEMENT_ACTIVE_SESSION_KEY, sessionId);
    else window.localStorage.removeItem(PLACEMENT_ACTIVE_SESSION_KEY);
  } catch {
    // Storage blocked (private mode): the server still knows the open attempt.
  }
}

type ResumeOutcome =
  | { kind: 'none' }
  | { kind: 'resume'; state: PlacementSessionState }
  | { kind: 'unavailable'; reason: 'expired' | 'error' };

/** Ask the server for the open attempt (any device); the local key is only a
 *  fast path for when that answer cannot be had. A stored attempt the server no
 *  longer has is reported, never silently dropped. */
async function resolveResume(): Promise<ResumeOutcome> {
  const stored = readStoredSession();
  try {
    const active = await fetchPlacementActiveSession();
    if (active) {
      writeStoredSession(active.session_id);
      return { kind: 'resume', state: active };
    }
  } catch {
    // The active-session route could not be reached: fall back to the stored key.
  }
  if (!stored) return { kind: 'none' };
  try {
    return { kind: 'resume', state: await fetchPlacementSessionState(stored) };
  } catch (error) {
    if (isPlacementNotFoundError(error)) {
      writeStoredSession(null);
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
  const [sessionState, setSessionState] = useState<PlacementSessionState | null>(null);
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
        if (target.kind === 'results') setFullReport(await fetchPlacementFullResult(state.session_id));
      } catch {
        if (!cancelled) setScreen({ kind: 'attempt-unavailable', reason: 'error' });
        return;
      }
      if (cancelled) return;
      setSessionId(state.session_id);
      setSessionState(state);
      setScreen(withWelcomeBack(target));
    })();
    return () => {
      cancelled = true;
    };
  }, [loadRun, refreshHistory]);

  const startSession = useCallback(async () => {
    setErrorMessage(null);
    setBusy(true);
    try {
      const created = await createPlacementSession({ goal, detail: goalDetail });
      writeStoredSession(created.sessionId);
      setSessionId(created.sessionId);
      setReceptiveReport(null);
      setFullReport(null);
      replaceReadinessClip(null);
      setSessionState(await fetchPlacementSessionState(created.sessionId).catch(() => null));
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
      fetchPlacementSessionState(sessionId).then(setSessionState).catch(() => undefined);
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
      setFullReport(await fetchPlacementFullResult(sessionId));
      go({ kind: 'results' });
      await refreshHistory();
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'Your result is still being prepared — please try again in a moment.'));
    }
  }, [go, refreshHistory, sessionId]);

  const startNewAttempt = useCallback(() => {
    writeStoredSession(null);
    setSessionId(null);
    setSessionState(null);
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
      </div>
    );
  }

  if (screen.kind === 'attempt-unavailable') {
    const expired = screen.reason === 'expired';
    return (
      <div className="mx-auto max-w-xl space-y-4 rounded-2xl border border-border bg-surface p-6">
        <AlertTriangle className="h-8 w-8 text-warning-strong" aria-hidden />
        <div className="space-y-2">
          <h2 className="text-lg font-semibold text-navy">
            {expired ? 'Your previous attempt is no longer available' : 'We could not reopen your attempt'}
          </h2>
          <p className="text-sm text-muted">
            {expired
              ? 'That attempt has expired or been removed, so it cannot be continued. Any earlier results are still in your history. Start a new attempt to take the test again.'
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
          <button type="button" onClick={startNewAttempt} className={expired ? PRIMARY_BUTTON : SECONDARY_BUTTON}>
            Start a new attempt
          </button>
          <Link href="/placement-test/history" className={SECONDARY_BUTTON}>
            View result history
          </Link>
        </div>
      </div>
    );
  }

  const header = headerFor(screen);
  const partFraction = screen.kind === 'objective' ? Math.min(answeredInPart / 15, 0.9) : 0;

  return (
    <div ref={topRef} className="mx-auto w-full max-w-3xl scroll-mt-4 space-y-6">
      {sessionState ? (
        <p className="sr-only">
          Placement session {sessionState.session_id} under ruleset {sessionState.ruleset_version}
        </p>
      ) : null}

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
          heading="Part 1 of 5 — Language Systems"
          text="Grammar and vocabulary in context. Approx. 8–12 minutes."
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
          text="Next: Reading — approx. 10–15 minutes."
          ctaLabel="Continue to Reading"
          onContinue={() => go({ kind: 'objective', module: 'RD' })}
          onSaveAndExit={exitToDashboard}
        />
      ) : null}

      {screen.kind === 'module-complete' && screen.module === 'RD' ? (
        <TransitionCard
          completed
          heading="Reading complete"
          text="Next: Listening. Please use headphones if available."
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
          text="Language Systems, Reading and Listening are done. Next: Speaking. You will check your microphone first."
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
          text="Next: Writing — 3 tasks. Desktop/laptop recommended for longer upper-level responses."
          ctaLabel="Continue to Writing"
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
