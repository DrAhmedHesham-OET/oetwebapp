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
  fetchPlacementOverview,
  fetchPlacementProgressResult,
  fetchPlacementReceptiveResult,
  fetchPlacementSessionState,
  fetchPlacementStatus,
  finishPlacementAttempt,
  isPlacementNotFoundError,
  isPlacementReportProcessing,
  readStoredPlacementSession,
  reportPlacementEvent,
  writeStoredPlacementSession,
  type PlacementEntryMode,
  type PlacementGoal,
  type PlacementHistoryItem,
  type PlacementModeOverview,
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
  type PartKey,
} from './placement-shared';
import { PLACEMENT_MODE_TITLES, PlacementLanding } from './placement-landing';
import { PartsHub } from './placement-parts-hub';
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
  | { kind: 'landing' }
  | { kind: 'scoped-intro' }
  | { kind: 'hub' }
  | { kind: 'progress' }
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

/** The parts (1 Language Systems, 2 Reading, 3 Listening, 4 Speaking, 5 Writing) each way of taking the test runs. */
const MODE_PARTS: Record<PlacementEntryMode, readonly number[]> = {
  complete: [1, 2, 3, 4, 5],
  listening: [3],
  reading: [2],
  speaking: [4],
  writing: [5],
};

function partStatusOf(state: PlacementSessionState, part: number): string {
  switch (part) {
    case 1:
      return state.ls_status;
    case 2:
      return state.rd_status;
    case 3:
      return state.lsn_status;
    case 4:
      return state.spk_status;
    default:
      return state.wrt_status;
  }
}

/** The part a session is up to, 1..5 (6 when every part of the attempt is complete), from its
 *  status fields. A stand-alone test only looks at its own part. */
function partFromStatuses(state: PlacementSessionState): number {
  const parts = MODE_PARTS[state.entry_mode ?? 'complete'] ?? MODE_PARTS.complete;
  for (const part of parts) {
    if (partStatusOf(state, part) !== 'complete') return part;
  }
  return 6;
}

/** True when a later part of the attempt is done while an earlier one is not (Speaking skipped, Writing done): the
 *  "Part X of 5" header counts parts in their usual order, so it is left out for such an attempt. */
function partsOutOfOrder(state: PlacementSessionState): boolean {
  let openFound = false;
  for (const part of MODE_PARTS[state.entry_mode ?? 'complete'] ?? MODE_PARTS.complete) {
    const complete = partStatusOf(state, part) === 'complete';
    if (!complete) openFound = true;
    else if (openFound) return true;
  }
  return false;
}

/** What each stand-alone test says before it starts, and the first screen of its own part. */
function scopedIntro(mode: PlacementEntryMode): { heading: string; text: string; cta: string; first: Screen } {
  switch (mode) {
    case 'listening':
      return {
        heading: 'Listening test',
        text: `Conversations, announcements and talks. Approx. ${partTimeEstimate('LSN')}. Please use headphones if you have them. Each recording can be played twice; the audio starts by itself and the questions open as soon as it does.`,
        cta: 'Check audio',
        first: { kind: 'audio-check' },
      };
    case 'reading':
      return {
        heading: 'Reading test',
        text: `Notices, messages and longer texts. Approx. ${partTimeEstimate('RD')}. Each set of questions has its own timer.`,
        cta: 'Start Reading',
        first: { kind: 'objective', module: 'RD' },
      };
    case 'speaking':
      return {
        heading: 'Speaking test',
        text: `Eight recorded spoken responses. Approx. ${partTimeEstimate('SPK')}. You will check your microphone first.`,
        cta: 'Check microphone',
        first: { kind: 'mic-check' },
      };
    case 'writing':
      return {
        heading: 'Writing test',
        text: `3 tasks, approx. ${partTimeEstimate('WRT')}. Each task has its own countdown, which starts when the task opens, and your draft is saved as you type. A desktop or laptop is recommended.`,
        cta: 'Start Writing',
        first: { kind: 'writing' },
      };
    default:
      return {
        heading: PLACEMENT_MODE_TITLES.complete,
        text: 'Your test is ready.',
        cta: 'Start',
        first: { kind: 'objective', module: 'LS' },
      };
  }
}

/** Where a reloaded, still-open session should pick up. `current_part` leads;
 *  the status fields back it up, and the earlier of the two wins so a part is
 *  never skipped. Listening and Speaking resume through their check screens:
 *  audio autoplay needs a fresh tap, and the microphone needs permission again. */
function resumeScreen(state: PlacementSessionState): Screen {
  if (state.has_result) return { kind: 'results' };
  // The candidate finished a complete attempt with the parts they had done: nothing is left to open, only the
  // assessment of what was submitted (the part statuses would otherwise send them back into an unfinished part).
  if (state.finished_early) return { kind: 'assessing' };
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
    default: {
      // Every part of the attempt is done. A stand-alone Reading or Listening result is ready at once; anything
      // with Speaking or Writing in it waits for its assessment.
      const mode = state.entry_mode ?? 'complete';
      return mode === 'reading' || mode === 'listening' ? { kind: 'results' } : { kind: 'assessing' };
    }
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
  // Which test the attempt on screen is: the complete test or one of the four stand-alone skill tests.
  const [entryMode, setEntryMode] = useState<PlacementEntryMode>('complete');
  const [overview, setOverview] = useState<PlacementModeOverview[]>([]);
  const [standaloneEnabled, setStandaloneEnabled] = useState(true);
  const [landingBusy, setLandingBusy] = useState<PlacementEntryMode | null>(null);
  const [landingError, setLandingError] = useState<string | null>(null);
  // The parts hub and the "results so far" screen of a complete attempt.
  const [hubState, setHubState] = useState<PlacementSessionState | null>(null);
  const [hubBusy, setHubBusy] = useState(false);
  const [hubError, setHubError] = useState<string | null>(null);
  const [progressReport, setProgressReport] = useState<PlacementResultReport | null>(null);
  // The parts were opened out of their usual order, so the "Part X of 5" header would be wrong and is left out.
  const [hubUsed, setHubUsed] = useState(false);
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

  const refreshOverview = useCallback(async () => {
    try {
      setOverview(await fetchPlacementOverview());
    } catch {
      // The landing page still works without it: every test then reads as not started.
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
    if (next.kind === 'hub') setHubUsed(true);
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
        setStandaloneEnabled(status.standaloneTestsEnabled !== false);
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(readErrorMessage(error, 'The placement test is not available right now.'));
          setScreen({ kind: 'disabled' });
        }
        return;
      }

      const [, outcome] = await Promise.all([refreshHistory(), resolveResume(), refreshOverview()]);
      if (cancelled) return;
      if (outcome.kind === 'none') {
        // No attempt is open: the landing page offers the complete test and the four stand-alone skill tests.
        setScreen({ kind: 'landing' });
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
      setEntryMode(state.entry_mode ?? 'complete');
      setHubState(null);
      setHubUsed(partsOutOfOrder(state));
      setSessionId(state.session_id);
      setScreen(withWelcomeBack(target));
    })();
    return () => {
      cancelled = true;
    };
  }, [loadRun, refreshHistory, refreshOverview]);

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

  // One click, one attempt: a second press while the first is still creating the attempt does nothing.
  const startingRef = useRef(false);

  const startSession = useCallback(async () => {
    if (startingRef.current) return;
    startingRef.current = true;
    setErrorMessage(null);
    setBusy(true);
    try {
      const created = await createPlacementSession({ goal, detail: goalDetail, entryMode });
      writeStoredPlacementSession(created.sessionId);
      setSessionId(created.sessionId);
      setReceptiveReport(null);
      setFullReport(null);
      setHubState(null);
      setHubUsed(false);
      setProgressReport(null);
      replaceReadinessClip(null);
      // A stand-alone test has its own short introduction; the complete test starts with Part 1.
      go(entryMode === 'complete' ? { kind: 'part-intro' } : { kind: 'scoped-intro' });
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'Could not start the test — please try again.'));
    } finally {
      startingRef.current = false;
      setBusy(false);
    }
  }, [entryMode, go, goal, goalDetail, replaceReadinessClip]);

  /** Opens the report once the assessment is finished (or, on request, as it
   *  stands: a report that is still being assessed keeps refreshing itself). */
  const openResults = useCallback(async (): Promise<boolean> => {
    if (!sessionId) return false;
    setErrorMessage(null);
    try {
      const report = await fetchPlacementFullResult(sessionId);
      setFullReport(report);
      // A finished result is no longer an open attempt: forget the local fast-path key.
      if (!isPlacementReportProcessing(report)) writeStoredPlacementSession(null);
      go({ kind: 'results' });
      await refreshHistory();
      await refreshOverview();
      return true;
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'Your result is still being prepared — please try again in a moment.'));
      return false;
    }
  }, [go, refreshHistory, refreshOverview, sessionId]);

  const handleModuleComplete = useCallback(
    async (module: PlacementModule) => {
      if (!sessionId) return;
      // A stand-alone Reading or Listening test ends with its own result: no foundation checkpoint, no overall level.
      // If the result cannot be opened right now, the assessing screen (which retries and offers "Try again") takes over.
      if ((module === 'RD' && entryMode === 'reading') || (module === 'LSN' && entryMode === 'listening')) {
        if (!(await openResults())) go({ kind: 'assessing' });
        return;
      }
      // The parts of a complete test can be done in any order (the parts list), so what comes next depends on what is
      // really done: the foundation checkpoint only when Language Systems, Reading and Listening are all complete, and
      // the parts list instead of a fixed "next" part whenever the next part is already done.
      let state: PlacementSessionState | null = null;
      try {
        state = await fetchPlacementSessionState(sessionId);
        setHubState(state);
      } catch {
        // The server could not be asked: keep the fixed order rather than strand the candidate.
      }
      const done = (status: string | undefined) => status === 'complete';
      if (state && (module === 'LS' || module === 'RD')) {
        const next = module === 'LS' ? state.rd_status : state.lsn_status;
        if (done(next)) {
          go({ kind: 'hub' });
          return;
        }
      }
      if (module === 'LS' || module === 'RD') {
        go({ kind: 'module-complete', module });
        return;
      }
      if (state && !(done(state.ls_status) && done(state.rd_status) && done(state.lsn_status))) {
        go({ kind: 'hub' });
        return;
      }
      try {
        setReceptiveReport(await fetchPlacementReceptiveResult(sessionId));
      } catch {
        setReceptiveReport(null);
      }
      go({ kind: 'foundation-complete' });
    },
    [entryMode, go, openResults, sessionId],
  );

  /** The landing page: where each way of taking the test stands, refreshed each time it is opened. */
  const goLanding = useCallback(() => {
    setLandingError(null);
    setEntryMode('complete');
    void refreshOverview();
    go({ kind: 'landing' });
  }, [go, refreshOverview]);

  const startNewAttempt = useCallback(() => {
    writeStoredPlacementSession(null);
    setSessionId(null);
    setReceptiveReport(null);
    setFullReport(null);
    setHubState(null);
    setProgressReport(null);
    replaceReadinessClip(null);
    goLanding();
  }, [goLanding, replaceReadinessClip]);

  /** The landing page start button: the complete test and each stand-alone test begin with the goal step. */
  const chooseMode = useCallback(
    (mode: PlacementEntryMode) => {
      setLandingError(null);
      setEntryMode(mode);
      go({ kind: 'goal' });
    },
    [go],
  );

  /** Continues an open attempt (any of the five kinds) from the landing page. */
  const continueAttempt = useCallback(
    async (mode: PlacementEntryMode, id: string) => {
      setLandingError(null);
      setLandingBusy(mode);
      try {
        const state = await fetchPlacementSessionState(id);
        const target = resumeScreen(state);
        if (target.kind === 'results') {
          setFullReport(await fetchPlacementFullResult(id));
        }
        writeStoredPlacementSession(id);
        setEntryMode(state.entry_mode ?? 'complete');
        setHubState(null);
        setHubUsed(partsOutOfOrder(state));
        setSessionId(id);
        go(withWelcomeBack(target));
      } catch (error) {
        setLandingError(readErrorMessage(error, 'We could not open that attempt. Check your connection and try again.'));
      } finally {
        setLandingBusy(null);
      }
    },
    [go],
  );

  /** Opens a finished result from the landing page. */
  const viewResult = useCallback(
    async (id: string) => {
      setLandingError(null);
      try {
        setFullReport(await fetchPlacementFullResult(id));
        setSessionId(id);
        go({ kind: 'results' });
      } catch (error) {
        setLandingError(readErrorMessage(error, 'We could not open that result. Check your connection and try again.'));
      }
    },
    [go],
  );

  /** The parts of a complete attempt, in one place (any unfinished part can be opened, in any order). */
  const openHub = useCallback(async () => {
    if (!sessionId) return;
    setErrorMessage(null);
    setHubError(null);
    try {
      setHubState(await fetchPlacementSessionState(sessionId));
      go({ kind: 'hub' });
    } catch (error) {
      setErrorMessage(readErrorMessage(error, 'We could not load your test parts. Check your connection and try again.'));
    }
  }, [go, sessionId]);

  const openPartFromHub = useCallback(
    (key: PartKey) => {
      switch (key) {
        case 'LS':
        case 'RD':
          go({ kind: 'objective', module: key });
          break;
        case 'LSN':
          go({ kind: 'audio-check' });
          break;
        case 'SPK':
          go({ kind: 'mic-check' });
          break;
        default:
          go({ kind: 'writing-intro' });
      }
    },
    [go],
  );

  /** "Skip Speaking and continue to Writing": Writing opens straight away unless it is already done, in which case the
   *  parts list shows what is left. Speaking is never lost: it stays open in the parts list. */
  const skipSpeaking = useCallback(async () => {
    if (!sessionId) return;
    setHubUsed(true);
    try {
      const state = await fetchPlacementSessionState(sessionId);
      setHubState(state);
      go(state.wrt_status !== 'complete' ? { kind: 'writing-intro' } : { kind: 'hub' });
    } catch {
      // The server could not be asked: Writing needs nothing from Speaking, so it opens anyway.
      go({ kind: 'writing-intro' });
    }
  }, [go, sessionId]);

  const showResultsSoFar = useCallback(async () => {
    if (!sessionId) return;
    setHubBusy(true);
    setHubError(null);
    try {
      setProgressReport(await fetchPlacementProgressResult(sessionId));
      go({ kind: 'progress' });
    } catch (error) {
      setHubError(readErrorMessage(error, 'We could not load your results so far. Check your connection and try again.'));
    } finally {
      setHubBusy(false);
    }
  }, [go, sessionId]);

  /** Finish the complete attempt with the parts done: the rest is reported as not assessed. */
  const finishAttempt = useCallback(async () => {
    if (!sessionId) return;
    setHubBusy(true);
    setHubError(null);
    try {
      await finishPlacementAttempt(sessionId);
      go({ kind: 'assessing' });
    } catch (error) {
      setHubError(readErrorMessage(error, 'We could not finish the test just now. Check your connection and try again.'));
    } finally {
      setHubBusy(false);
    }
  }, [go, sessionId]);

  /** After a Speaking or Writing part of a complete attempt: on to the assessment when every part is done, else
   *  to the next sensible screen. A part that is still open is never hidden or forgotten. */
  const settleAfterProductive = useCallback(
    async (part: 'SPK' | 'WRT') => {
      if (!sessionId) return;
      if (entryMode !== 'complete') {
        go({ kind: 'assessing' });
        return;
      }
      try {
        const state = await fetchPlacementSessionState(sessionId);
        setHubState(state);
        if (partFromStatuses(state) === 6) {
          go({ kind: 'assessing' });
        } else if (part === 'SPK' && state.wrt_status !== 'complete') {
          go({ kind: 'speaking-complete' });
        } else {
          go({ kind: 'hub' });
        }
      } catch {
        // The server could not be asked: keep the old straight-through behaviour rather than strand the candidate.
        go(part === 'SPK' ? { kind: 'speaking-complete' } : { kind: 'assessing' });
      }
    },
    [entryMode, go, sessionId],
  );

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

  // The "Part X of 5" header belongs to the complete test; a stand-alone test is one part.
  const header = entryMode === 'complete' && !hubUsed ? headerFor(screen) : null;
  const partFraction = screen.kind === 'objective' ? Math.min(answeredInPart / 15, 0.9) : 0;
  // Reading only: wide screens show the text beside the questions, so the page
  // gets room for two columns. Every other screen keeps the narrow column.
  const wide = screen.kind === 'objective' && screen.module === 'RD';
  // Screens between parts: the candidate can always see the list of tests, or (complete test) the list of its parts.
  // Active timed, audio and recording items are left out; they register a leave guard of their own.
  const betweenParts = [
    'module-complete', 'foundation-complete', 'speaking-complete', 'writing-intro', 'resume', 'audio-check', 'mic-check', 'part-intro', 'progress',
  ].includes(screen.kind);
  const showPartsLink = entryMode === 'complete' && Boolean(sessionId) && betweenParts;
  const showAllTestsLink = betweenParts || screen.kind === 'goal' || screen.kind === 'scoped-intro' || screen.kind === 'hub';
  const showTopError = Boolean(errorMessage) && !['tutorial', 'assessing', 'goal', 'landing'].includes(screen.kind);
  const resultTitle =
    (fullReport?.profileType ?? fullReport?.profile_type) === 'skill' ? 'Your placement results' : 'Your placement profile';

  return (
    <div ref={topRef} className={`mx-auto w-full scroll-mt-4 space-y-6 ${wide ? 'max-w-3xl lg:max-w-6xl' : 'max-w-3xl'}`}>
      {showPartsLink || showAllTestsLink ? (
        <div className="flex flex-wrap items-center justify-end gap-x-4 gap-y-1 text-sm">
          {showPartsLink ? (
            <button type="button" onClick={() => void openHub()} className="font-semibold text-primary underline">
              Test parts
            </button>
          ) : null}
          {showAllTestsLink ? (
            <button type="button" onClick={goLanding} className="font-semibold text-primary underline">
              All tests
            </button>
          ) : null}
        </div>
      ) : null}

      {showTopError ? (
        <p role="alert" className="text-sm text-danger-strong">
          {errorMessage}
        </p>
      ) : null}

      {header ? <ProgressHeader part={header.part} completed={header.completed} fraction={partFraction} /> : null}

      {screen.kind === 'landing' ? (
        <PlacementLanding
          overview={overview}
          standaloneEnabled={standaloneEnabled}
          busyMode={landingBusy}
          error={landingError}
          onStart={chooseMode}
          onContinue={(mode, id) => void continueAttempt(mode, id)}
          onViewResult={(id) => void viewResult(id)}
        />
      ) : null}

      {screen.kind === 'goal' ? (
        <>
          <GoalCard
            goal={goal}
            detail={goalDetail}
            onGoalChange={setGoal}
            onDetailChange={setGoalDetail}
            onContinue={() => (entryMode === 'complete' ? go({ kind: 'overview' }) : void startSession())}
          />
          {entryMode !== 'complete' ? (
            <>
              {busy ? (
                <p role="status" className="text-sm text-muted">
                  Starting your {PLACEMENT_MODE_TITLES[entryMode].toLowerCase()}…
                </p>
              ) : null}
              {errorMessage ? (
                <p role="alert" className="text-sm text-danger-strong">
                  {errorMessage}
                </p>
              ) : null}
            </>
          ) : null}
        </>
      ) : null}

      {screen.kind === 'scoped-intro'
        ? (() => {
            const intro = scopedIntro(entryMode);
            return (
              <TransitionCard
                heading={intro.heading}
                text={intro.text}
                ctaLabel={intro.cta}
                onContinue={() => go(intro.first)}
                onSaveAndExit={exitToDashboard}
              />
            );
          })()
        : null}

      {screen.kind === 'hub' && hubState ? (
        <PartsHub
          state={hubState}
          busy={hubBusy}
          error={hubError}
          onOpen={openPartFromHub}
          onResultsSoFar={() => void showResultsSoFar()}
          onFinish={() => void finishAttempt()}
        />
      ) : null}

      {screen.kind === 'progress' && progressReport ? (
        <ResultReportCard title="Your results so far" report={progressReport} />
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
          heading={entryMode === 'complete' ? undefined : PLACEMENT_MODE_TITLES[entryMode]}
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

      {screen.kind === 'mic-check' ? (
        <MicCheckCard
          heading={entryMode === 'complete' ? undefined : PLACEMENT_MODE_TITLES[entryMode]}
          onStart={() => go({ kind: 'speaking' })}
          // Speaking never blocks the rest of a complete test: the parts list opens any other part.
          onSkip={entryMode === 'complete' && sessionId ? () => void skipSpeaking() : undefined}
        />
      ) : null}

      {screen.kind === 'speaking' && sessionId ? (
        <SpeakingStage
          sessionId={sessionId}
          onComplete={() => void settleAfterProductive('SPK')}
          onSkip={entryMode === 'complete' ? () => void skipSpeaking() : undefined}
        />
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
        <WritingStage sessionId={sessionId} onComplete={() => void settleAfterProductive('WRT')} />
      ) : null}

      {screen.kind === 'assessing' && sessionId ? (
        <AssessingCard sessionId={sessionId} error={errorMessage} onAssessed={openResults} onSaveAndExit={exitToDashboard} />
      ) : null}

      {screen.kind === 'results' && fullReport && sessionId ? (
        <div className="space-y-4">
          <PlacementLiveReport key={sessionId} sessionId={sessionId} initial={fullReport} title={resultTitle} />
          <div className="flex flex-col gap-3 sm:flex-row sm:justify-center">
            <Link href="/placement-test/history" className={SECONDARY_BUTTON}>
              View result history
            </Link>
            <button type="button" onClick={startNewAttempt} className={SECONDARY_BUTTON}>
              <RotateCcw className="h-4 w-4" aria-hidden /> Back to all tests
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
