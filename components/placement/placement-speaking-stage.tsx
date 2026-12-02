import { useCallback, useEffect, useRef, useState } from 'react';
import { ArrowRight, CheckCircle2, Loader2, Mic, Play, RotateCcw, Square } from 'lucide-react';
import { isApiError } from '@/lib/api/client';
import {
  fetchPlacementSpeakingTasks,
  isPlacementAttemptLimitError,
  placementErrorCode,
  reportPlacementEvent,
  reportPlacementSpeakingUnavailable,
  resolvePlacementAudioUrl,
  speakingPromptMaxPlays,
  speakingTaskExpectsAudio,
  submitPlacementSpeaking,
  uploadPlacementRecording,
  type PlacementSpeakingTask,
  type PlacementSubmitStatus,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import { usePlacementLeaveGuard } from './placement-leave-guard';
import {
  MIC_PERMISSION_WAIT_MS,
  MicPermissionSteps,
  RECORDER_UNSUPPORTED_MESSAGE,
  RecorderUnsupportedNotice,
  classifyMicError,
  micFailureMessage,
  recordingSupported,
  stopStream,
} from './placement-mic-ui';
import {
  analyseRecording,
  recordingProblem,
  recordingProblemMessage,
  type RecordingProblem,
} from './placement-recording-check';
import {
  DEFAULT_SPEAKING_MAX_ATTEMPTS,
  PRIMARY_BUTTON,
  SECONDARY_BUTTON,
  SPEAKING_TASK_COUNT,
  startLevelMeter,
  submissionNotice,
  type LevelMeter,
} from './placement-shared';
import { TransitionCard } from './placement-preflight';
import {
  type SpeakPhase,
  pickRecordingMimeType,
  AudioUnavailable,
  SpeakingPromptAudio,
  speakingTaskInstruction,
} from './placement-speaking-audio';
import { SLOW_PENDING_MESSAGE, SLOW_REQUEST_MS, useSlowPending } from './use-slow-pending';

// ── Saved attempt (survives a reload before the response is submitted) ──

interface SavedAttempt {
  storagePath: string;
  attempt: number;
}

function savedAttemptKey(sessionId: string, taskId: string): string {
  return `oet_placement_speaking_attempt:${sessionId}:${taskId}`;
}

function readSavedAttempt(sessionId: string, taskId: string): SavedAttempt | null {
  try {
    const raw = window.localStorage.getItem(savedAttemptKey(sessionId, taskId));
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<SavedAttempt>;
    if (typeof parsed.storagePath === 'string' && parsed.storagePath && typeof parsed.attempt === 'number') {
      return { storagePath: parsed.storagePath, attempt: parsed.attempt };
    }
    return null;
  } catch {
    return null;
  }
}

function writeSavedAttempt(sessionId: string, taskId: string, attempt: SavedAttempt | null) {
  try {
    if (attempt) window.localStorage.setItem(savedAttemptKey(sessionId, taskId), JSON.stringify(attempt));
    else window.localStorage.removeItem(savedAttemptKey(sessionId, taskId));
  } catch {
    // Storage blocked: after a reload the learner records again if attempts remain.
  }
}

/** True when the server looked at the recording and refused it (empty, too short, not readable): sending the
 *  same take again cannot help, and the refused take was never counted, so the candidate records again. */
function isRecordingRefused(error: unknown): boolean {
  return isApiError(error) && (error.status === 400 || error.status === 413 || error.status === 415 || error.status === 422);
}

// ── Stage ────────────────────────────────────────────────────────────

export function SpeakingStage({
  sessionId,
  onComplete,
  onSkip,
}: {
  sessionId: string;
  onComplete: () => void;
  /** Leaves Speaking for Writing without finishing it (the runner decides what that means). When given, a
   *  "Skip Speaking and continue to Writing" button appears whenever Speaking cannot go on (microphone denied,
   *  missing or silent, recorder fault, prompt audio or upload failing), so a Speaking problem never blocks Writing. */
  onSkip?: () => void;
}) {
  const [tasks, setTasks] = useState<PlacementSpeakingTask[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  // Tasks submitted in this visit. A refetch (audio retry, resume) omits
  // already-submitted tasks, so progress is tracked by task id, never by index.
  const [submittedIds, setSubmittedIds] = useState<string[]>([]);
  const [notice, setNotice] = useState<string | null>(null);
  // Bumped by "Retry" when a task expects audio but the engine sent none.
  const [loadAttempt, setLoadAttempt] = useState(0);
  const [refreshing, setRefreshing] = useState(false);

  useEffect(() => {
    let cancelled = false;
    fetchPlacementSpeakingTasks(sessionId)
      .then((loaded) => {
        if (cancelled) return;
        setTasks(loaded);
        setLoadError(null);
        setRefreshing(false);
      })
      .catch((err) => {
        if (cancelled) return;
        setLoadError(readErrorMessage(err, 'Could not load the speaking tasks.'));
        setRefreshing(false);
      });
    return () => {
      cancelled = true;
    };
  }, [loadAttempt, sessionId]);

  const retryLoad = useCallback(() => {
    setLoadError(null);
    setRefreshing(true);
    setLoadAttempt((count) => count + 1);
  }, []);

  if (!tasks) {
    return (
      <div className="space-y-3" role="status">
        <div className="flex flex-wrap items-center gap-3 text-sm text-muted">
          {loadError ? (
            <>
              <span className="text-danger-strong">{loadError}</span>
              <button type="button" onClick={retryLoad} className={SECONDARY_BUTTON}>
                <RotateCcw className="h-4 w-4" aria-hidden /> Try again
              </button>
              {onSkip ? (
                <button type="button" onClick={onSkip} className={SECONDARY_BUTTON}>
                  <ArrowRight className="h-4 w-4" aria-hidden /> Skip Speaking and continue to Writing
                </button>
              ) : null}
            </>
          ) : (
            <>
              <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing speaking tasks…
            </>
          )}
        </div>
      </div>
    );
  }

  const remaining = tasks.filter((candidate) => !submittedIds.includes(candidate.taskId));
  const task = remaining[0];
  if (!task) {
    return (
      <TransitionCard
        heading="No speaking tasks left"
        text="There are no speaking responses left in this attempt."
        ctaLabel="Continue"
        onContinue={onComplete}
      />
    );
  }

  // "Response X of 8" must survive a reload, when the tasks already submitted are
  // no longer in the list: the server numbers each task within the full route;
  // without that, count back from the end of the route.
  const routeTotal = task.responseTotal ?? Math.max(SPEAKING_TASK_COUNT, submittedIds.length + remaining.length);
  const routePosition = task.responseNumber ?? Math.min(routeTotal, Math.max(1, routeTotal - remaining.length + 1));

  return (
    <SpeakingTask
      key={task.taskId}
      sessionId={sessionId}
      task={task}
      position={routePosition}
      total={routeTotal}
      notice={notice}
      loadError={loadError}
      loadAttempt={loadAttempt}
      refreshing={refreshing}
      onRetryAudio={retryLoad}
      onSkip={onSkip}
      onSubmitted={(status) => {
        setSubmittedIds((current) => [...current, task.taskId]);
        setNotice(submissionNotice(status));
        if (remaining.length <= 1) onComplete();
      }}
    />
  );
}

// ── One task ─────────────────────────────────────────────────────────

/** The latest copies of the handlers that long-lived listeners (timers, recorder and track events) call, so a
 *  listener attached in an earlier render never runs a stale closure. */
interface LiveActions {
  tick: () => void;
  micLost: () => void;
  finishRecording: (recorder: MediaRecorder) => Promise<void>;
}

/** The planning countdown and the response window both run from ONE deadline (a clock time), never from a count
 *  of ticks, so a throttled background tab, a locked screen or an app resume can only make the display catch up. */
interface Countdown {
  kind: 'plan' | 'record';
  deadline: number;
}

/** Phases in which a take is being made or sent: the prompt audio cannot be replayed and Skip is hidden. */
const ACTIVE_PHASES: ReadonlySet<SpeakPhase> = new Set<SpeakPhase>(['prep', 'recording', 'finalising', 'uploading', 'submitting']);

function SpeakingTask({
  sessionId,
  task,
  position,
  total,
  notice,
  loadError,
  loadAttempt,
  refreshing,
  onRetryAudio,
  onSkip,
  onSubmitted,
}: {
  sessionId: string;
  task: PlacementSpeakingTask;
  position: number;
  total: number;
  notice: string | null;
  loadError: string | null;
  loadAttempt: number;
  refreshing: boolean;
  onRetryAudio: () => void;
  onSkip?: () => void;
  onSubmitted: (status: PlacementSubmitStatus) => void;
}) {
  // A recording uploaded before a reload and not yet submitted. The server's own
  // record of this task's latest stored recording (lastStoragePath) wins; this
  // browser's copy is the fallback for an engine that does not send it.
  const [initialSaved] = useState<SavedAttempt | null>(() => {
    const local = readSavedAttempt(sessionId, task.taskId);
    if (task.lastStoragePath) {
      return {
        storagePath: task.lastStoragePath,
        attempt: Math.max(task.attemptsUsed ?? 0, local?.attempt ?? 0, 1),
      };
    }
    return local;
  });
  const startPhase: SpeakPhase = initialSaved ? 'recorded' : 'ready';
  const [attemptsUsed, setAttemptsUsed] = useState(Math.max(task.attemptsUsed ?? 0, initialSaved?.attempt ?? 0));
  const [maxAttempts, setMaxAttempts] = useState(task.maxAttempts ?? DEFAULT_SPEAKING_MAX_ATTEMPTS);
  const [savedPath, setSavedPathState] = useState<string | null>(initialSaved?.storagePath ?? null);
  const [phase, setPhase] = useState<SpeakPhase>(startPhase);
  // The prompt audio has played to the end; keeps planning/recording locked until then.
  const [heard, setHeard] = useState(false);
  // The prompt audio could not be loaded or played (cleared when a Retry loads it).
  const [promptFailed, setPromptFailed] = useState(false);
  const [remaining, setRemaining] = useState<number | null>(null);
  const [timerOn, setTimerOn] = useState(false);
  const [level, setLevel] = useState(0);
  // The browser's permission prompt has been open longer than MIC_PERMISSION_WAIT_MS.
  const [micWaiting, setMicWaiting] = useState(false);
  const [playbackUrl, setPlaybackUrl] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  // Microphone permission was refused: show the numbered steps to allow it.
  const [micBlocked, setMicBlocked] = useState(false);
  // Something went wrong on this device (microphone, recorder, upload): Skip is offered.
  const [trouble, setTrouble] = useState(false);
  // Takes this device refused to upload (empty, too short, silent) or the server refused.
  const [localRejects, setLocalRejects] = useState(0);
  // "Continue" after the saved recording could not be found is in flight.
  const [skipping, setSkipping] = useState(false);

  // The phase is mirrored in a ref and changed ONLY through goPhase, so a second tap in the same tick sees the
  // new phase and a double click can never start two microphones, two recorders or two uploads.
  const phaseRef = useRef<SpeakPhase>(startPhase);
  // Uploads of this task's recording that failed; reported with the final submit.
  const uploadFailuresRef = useRef(0);
  const streamRef = useRef<MediaStream | null>(null);
  const meterRef = useRef<LevelMeter | null>(null);
  const recorderRef = useRef<MediaRecorder | null>(null);
  const chunksRef = useRef<Blob[]>([]);
  const countdownRef = useRef<Countdown | null>(null);
  const recordStartRef = useRef(0);
  const endedEarlyRef = useRef(false);
  const stoppingRef = useRef(false);
  const uploadingRef = useRef(false);
  const submittingRef = useRef(false);
  // Which microphone request is current; an older request's late answer is ignored and its stream released.
  const micRunRef = useRef(0);
  const lastLevelAtRef = useRef(0);
  // A take stays on this device until the server confirms receipt; a failed
  // upload never discards it. `savedBlobRef` is the take the server holds.
  const pendingBlobRef = useRef<Blob | null>(null);
  const savedBlobRef = useRef<Blob | null>(null);
  const savedPathRef = useRef<string | null>(initialSaved?.storagePath ?? null);
  const playbackUrlRef = useRef<string | null>(null);
  const unmountedRef = useRef(false);
  const headingRef = useRef<HTMLParagraphElement | null>(null);
  const liveRef = useRef<LiveActions>({
    tick: () => undefined,
    micLost: () => undefined,
    finishRecording: () => Promise.resolve(),
  });

  const goPhase = useCallback((next: SpeakPhase) => {
    phaseRef.current = next;
    setPhase(next);
  }, []);

  // Leaving while a take is recording, uploading or only on this device loses it.
  usePlacementLeaveGuard(
    phase === 'prep' ||
      phase === 'recording' ||
      phase === 'finalising' ||
      phase === 'uploading' ||
      phase === 'upload-failed' ||
      phase === 'submitting',
    'Your current recording is in progress. If you leave now it is lost and you will record this response again. Responses you have already submitted are saved.',
    'speaking',
  );

  const setSavedPath = useCallback((path: string | null) => {
    savedPathRef.current = path;
    setSavedPathState(path);
  }, []);

  useEffect(() => {
    // Reset on mount too: React Strict Mode runs mount, cleanup, mount in development.
    unmountedRef.current = false;
    return () => {
      unmountedRef.current = true;
      // A permission prompt still open now is abandoned: a late stream is stopped, not kept.
      micRunRef.current += 1;
      countdownRef.current = null;
      if (playbackUrlRef.current) URL.revokeObjectURL(playbackUrlRef.current);
      const recorder = recorderRef.current;
      recorderRef.current = null;
      if (recorder) {
        recorder.onstop = null;
        recorder.ondataavailable = null;
        recorder.onerror = null;
        try {
          if (recorder.state !== 'inactive') recorder.stop();
        } catch {
          // Already stopping; the tracks are stopped below either way.
        }
      }
      meterRef.current?.stop();
      meterRef.current = null;
      const stream = streamRef.current;
      streamRef.current = null;
      if (stream) {
        stream.getTracks().forEach((track) => {
          track.onended = null;
        });
        stopStream(stream);
      }
    };
  }, []);

  const replacePlayback = useCallback((url: string | null) => {
    if (playbackUrlRef.current) URL.revokeObjectURL(playbackUrlRef.current);
    playbackUrlRef.current = url;
    setPlaybackUrl(url);
  }, []);

  const onLevel = useCallback((value: number) => {
    if (unmountedRef.current) return;
    const now = Date.now();
    // About ten updates a second is plenty for a level bar and keeps the screen calm.
    if (value === 0 || now - lastLevelAtRef.current >= 100) {
      lastLevelAtRef.current = now;
      setLevel(value);
    }
  }, []);

  // ── Task facts ──
  const prepSeconds = task.prepSeconds ?? 0;
  const responseSeconds = task.speakingSeconds ?? 60;
  const promptPath = task.audio ? resolvePlacementAudioUrl(task.audio.storagePath) : null;
  // A task the candidate must hear but has no playable clip is a fault to
  // surface, never a silent screen (and never a reason to show the script).
  const audioMissing = !promptPath && speakingTaskExpectsAudio(task);
  // Planning/recording stay locked until the prompt audio has played to the end.
  const promptLocked = audioMissing || (promptPath !== null && !heard);
  const hearOnly = task.candidateSeesText === false;
  const atLimit = attemptsUsed >= maxAttempts;
  // This screen only renders in the browser, after the test has loaded.
  const recorderSupported = recordingSupported();

  // ── Microphone ──

  const releaseMic = () => {
    meterRef.current?.stop();
    meterRef.current = null;
    const stream = streamRef.current;
    streamRef.current = null;
    if (stream) {
      stream.getTracks().forEach((track) => {
        track.onended = null;
      });
      stopStream(stream);
    }
  };

  const fallbackPhase = () => {
    if (savedPathRef.current) {
      // A take that failed after the saved one must not stay on screen as if it were the saved one: what the
      // candidate hears and submits is the recording the server holds.
      pendingBlobRef.current = null;
      replacePlayback(savedBlobRef.current ? URL.createObjectURL(savedBlobRef.current) : null);
      goPhase('recorded');
    } else {
      goPhase('ready');
    }
  };

  const clearCountdown = () => {
    countdownRef.current = null;
    setTimerOn(false);
  };

  const startCountdown = (kind: Countdown['kind'], seconds: number) => {
    countdownRef.current = { kind, deadline: Date.now() + seconds * 1000 };
    setRemaining(seconds);
    setTimerOn(true);
  };

  /** Asks the browser for the microphone. Never waits silently: after MIC_PERMISSION_WAIT_MS the candidate sees what
   *  to do, and an answer that comes later is still used. Returns null (with the phase already restored and a
   *  plain message set) when there is no usable microphone. */
  const openMicrophone = async (): Promise<MediaStream | null> => {
    setError(null);
    setInfo(null);
    setMicBlocked(false);
    setMicWaiting(false);
    if (!recordingSupported()) {
      reportPlacementEvent({ type: 'recorder_unsupported', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking' });
      setTrouble(true);
      setError(RECORDER_UNSUPPORTED_MESSAGE);
      fallbackPhase();
      return null;
    }
    const run = micRunRef.current + 1;
    micRunRef.current = run;
    const waitTimer = window.setTimeout(() => {
      if (micRunRef.current !== run || unmountedRef.current) return;
      setMicWaiting(true);
      setTrouble(true);
      reportPlacementEvent({
        type: 'slow_request',
        sessionId,
        module: 'SPK',
        taskId: task.taskId,
        code: 'speaking_mic_wait',
        value: MIC_PERMISSION_WAIT_MS,
      });
    }, MIC_PERMISSION_WAIT_MS);
    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch (err) {
      window.clearTimeout(waitTimer);
      if (micRunRef.current !== run || unmountedRef.current) return null;
      setMicWaiting(false);
      setTrouble(true);
      const failure = classifyMicError(err);
      if (failure === 'denied') {
        reportPlacementEvent({ type: 'mic_denied', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking' });
        setMicBlocked(true);
      } else {
        setError(micFailureMessage(failure));
      }
      fallbackPhase();
      return null;
    }
    window.clearTimeout(waitTimer);
    if (micRunRef.current !== run || unmountedRef.current) {
      // The candidate cancelled or left while the permission prompt was open: release the microphone.
      stopStream(stream);
      return null;
    }
    setMicWaiting(false);
    return stream;
  };

  /** Keeps the open microphone: its track ending (device unplugged, permission removed) is handled as it happens. */
  const holdMicrophone = (stream: MediaStream) => {
    streamRef.current = stream;
    stream.getAudioTracks().forEach((track) => {
      track.onended = () => liveRef.current.micLost();
    });
  };

  const cancelMicWait = () => {
    micRunRef.current += 1;
    setMicWaiting(false);
    fallbackPhase();
  };

  /** The microphone went away (unplugged, permission removed, the app was suspended). Whatever was recorded is
   *  kept; before recording starts, planning is cancelled and the candidate is told how to carry on. */
  const micLost = () => {
    if (unmountedRef.current || stoppingRef.current) return;
    const current = phaseRef.current;
    if (current !== 'prep' && current !== 'recording' && current !== 'checking-mic') return;
    const recorder = recorderRef.current;
    if (recorder) {
      // Recording: keep what was captured and run it through the same checks as any take. A recorder whose
      // tracks have all ended has already stopped itself; its stop event and this call both end in the same
      // single finish (the second is ignored).
      endedEarlyRef.current = true;
      if (recorder.state !== 'inactive') stopRecording();
      else void finishRecording(recorder);
      return;
    }
    clearCountdown();
    releaseMic();
    setTrouble(true);
    setError(
      'Your microphone stopped working. It may have been unplugged, or its permission removed. Reconnect it, allow the microphone for this site, then press the button to try again. Nothing was lost.',
    );
    fallbackPhase();
  };

  const recorderFailed = (code: string) => {
    clearCountdown();
    releaseMic();
    reportPlacementEvent({ type: 'recorder_unsupported', sessionId, module: 'SPK', taskId: task.taskId, code });
    setTrouble(true);
    setError(RECORDER_UNSUPPORTED_MESSAGE);
    fallbackPhase();
  };

  // ── Recording ──

  /** Starts the recorder on the microphone already held. Synchronous, so "Start recording now" and the end of
   *  planning respond at once, and a second call while recording or finishing is ignored. */
  const startRecorder = () => {
    if (recorderRef.current || stoppingRef.current) return;
    const stream = streamRef.current;
    if (!stream || !stream.active) {
      micLost();
      return;
    }
    let recorder: MediaRecorder;
    try {
      const mimeType = pickRecordingMimeType();
      recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
    } catch {
      // The microphone opened but this browser cannot record from it.
      recorderFailed('speaking_recorder');
      return;
    }
    chunksRef.current = [];
    endedEarlyRef.current = false;
    setInfo(null);
    recorder.ondataavailable = (event) => {
      if (event.data.size > 0) chunksRef.current.push(event.data);
    };
    recorder.onerror = () => {
      // The recorder stops itself and still delivers its stop event: keep what it captured.
      endedEarlyRef.current = true;
      try {
        if (recorder.state !== 'inactive') recorder.stop();
      } catch {
        // The stop event settles it.
      }
    };
    recorder.onstop = () => {
      void liveRef.current.finishRecording(recorder);
    };
    try {
      recorder.start(1000);
    } catch {
      recorder.onstop = null;
      recorderFailed('speaking_start');
      return;
    }
    recorderRef.current = recorder;
    recordStartRef.current = Date.now();
    meterRef.current?.stop();
    meterRef.current = startLevelMeter(stream, onLevel);
    goPhase('recording');
    startCountdown('record', responseSeconds);
  };

  const stopRecording = () => {
    if (stoppingRef.current) return;
    const recorder = recorderRef.current;
    if (!recorder || recorder.state === 'inactive') return;
    stoppingRef.current = true;
    clearCountdown();
    goPhase('finalising');
    try {
      recorder.stop();
    } catch {
      void finishRecording(recorder);
      return;
    }
    // A browser that never delivers the recorder's stop event must not leave the candidate with no control: after a
    // few seconds the take is finished with what was captured (finishRecording ignores a recorder it already finished).
    window.setTimeout(() => {
      if (!unmountedRef.current && recorderRef.current === recorder) void liveRef.current.finishRecording(recorder);
    }, 4_000);
  };

  /** A take this device will not upload: it never counted, so the candidate simply records again. */
  const rejectLocally = (problem: RecordingProblem, peak: number) => {
    setLocalRejects((count) => count + 1);
    setTrouble(true);
    reportPlacementEvent(
      problem === 'silent'
        ? { type: 'mic_quiet', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_silent', value: peak * 100 }
        : { type: 'upload_failed', sessionId, module: 'SPK', taskId: task.taskId, code: `speaking_${problem}` },
    );
    setError(recordingProblemMessage(problem));
    fallbackPhase();
  };

  const finishRecording = async (recorder: MediaRecorder) => {
    if (recorderRef.current !== recorder) return;
    recorderRef.current = null;
    stoppingRef.current = false;
    clearCountdown();
    const elapsedSec = (Date.now() - recordStartRef.current) / 1000;
    const endedEarly = endedEarlyRef.current;
    endedEarlyRef.current = false;
    releaseMic();
    if (unmountedRef.current) return;
    goPhase('finalising');
    const blob = new Blob(chunksRef.current, { type: recorder.mimeType || 'audio/webm' });
    chunksRef.current = [];
    // Size, length and audibility are checked here, before anything is uploaded or counted.
    const analysis = await analyseRecording(blob);
    if (unmountedRef.current) return;
    const problem = recordingProblem(blob.size, analysis, elapsedSec);
    if (problem) {
      rejectLocally(problem, analysis.peak);
      return;
    }
    pendingBlobRef.current = blob;
    replacePlayback(URL.createObjectURL(blob));
    if (endedEarly) setInfo('Your microphone stopped, so the recording ended early. What was recorded has been kept.');
    // Each take is uploaded as soon as it is checked: the server counts it as an attempt.
    void uploadAttempt();
  };

  // ── Countdown: one deadline, recomputed on every tick and whenever the page comes back ──

  const tick = () => {
    // A revoked permission or an unplugged device ends the track without any click.
    const track = streamRef.current?.getAudioTracks()[0];
    if (track && track.readyState === 'ended') {
      micLost();
      return;
    }
    const countdown = countdownRef.current;
    if (!countdown) return;
    const left = Math.max(0, Math.ceil((countdown.deadline - Date.now()) / 1000));
    setRemaining(left);
    if (left > 0) return;
    // Fires once: the deadline is cleared before the action runs.
    countdownRef.current = null;
    setTimerOn(false);
    if (countdown.kind === 'plan') {
      if (phaseRef.current === 'prep') startRecorder();
    } else {
      stopRecording();
    }
  };

  useEffect(() => {
    liveRef.current = { tick, micLost, finishRecording };
  });

  useEffect(() => {
    if (!timerOn) return;
    const run = () => liveRef.current.tick();
    const interval = window.setInterval(run, 250);
    // Tab focus, screen lock and app resume: show the true time left straight away.
    document.addEventListener('visibilitychange', run);
    window.addEventListener('pageshow', run);
    window.addEventListener('focus', run);
    return () => {
      window.clearInterval(interval);
      document.removeEventListener('visibilitychange', run);
      window.removeEventListener('pageshow', run);
      window.removeEventListener('focus', run);
    };
  }, [timerOn]);

  // ── Upload and submit ──

  const uploadAttempt = async () => {
    if (uploadingRef.current) return;
    const blob = pendingBlobRef.current;
    if (!blob) {
      setError('That recording is no longer on this device. Please record this response again.');
      fallbackPhase();
      return;
    }
    uploadingRef.current = true;
    goPhase('uploading');
    setError(null);
    try {
      const extension = blob.type.includes('mp4') ? 'm4a' : 'webm';
      const uploaded = await uploadPlacementRecording(blob, `speaking-${task.taskId}.${extension}`, {
        sessionId,
        taskId: task.taskId,
      });
      if (unmountedRef.current) return;
      const attempt = uploaded.attempt ?? attemptsUsed + 1;
      savedBlobRef.current = blob;
      pendingBlobRef.current = null;
      setSavedPath(uploaded.storagePath);
      writeSavedAttempt(sessionId, task.taskId, { storagePath: uploaded.storagePath, attempt });
      setAttemptsUsed(attempt);
      if (uploaded.maxAttempts) setMaxAttempts(uploaded.maxAttempts);
      // The trouble is over: Skip is not needed beside a saved recording.
      setTrouble(false);
      goPhase('recorded');
    } catch (err) {
      if (unmountedRef.current) return;
      if (isPlacementAttemptLimitError(err)) {
        // Both attempts are used: this take was refused. Fall back to the last
        // recording the server holds, which is the one that gets submitted.
        pendingBlobRef.current = null;
        setAttemptsUsed(maxAttempts);
        replacePlayback(savedBlobRef.current ? URL.createObjectURL(savedBlobRef.current) : null);
        setError('You have already used both recordings for this response, so this new recording was not kept.');
        fallbackPhase();
        return;
      }
      if (placementErrorCode(err) === 'placement_stale_submission') {
        // The server already holds a submission for this response (another tab or device finished it): carry on.
        writeSavedAttempt(sessionId, task.taskId, null);
        pendingBlobRef.current = null;
        savedBlobRef.current = null;
        replacePlayback(null);
        onSubmitted('assessing');
        return;
      }
      if (isRecordingRefused(err)) {
        // The server looked at this take and refused it (empty, too short, unreadable). It was not counted and
        // sending it again cannot help, so it is dropped and the candidate records again.
        pendingBlobRef.current = null;
        replacePlayback(savedBlobRef.current ? URL.createObjectURL(savedBlobRef.current) : null);
        setLocalRejects((count) => count + 1);
        setTrouble(true);
        reportPlacementEvent({ type: 'upload_failed', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_refused' });
        setError(
          readErrorMessage(err, 'That recording could not be used. It was not counted as one of your recordings - please record it again.'),
        );
        fallbackPhase();
        return;
      }
      // The take stays on this device; nothing retries it behind the candidate's back, and sending the same
      // take again is recognised by the server as the same recording, so a retry never uses a second attempt.
      uploadFailuresRef.current += 1;
      setTrouble(true);
      reportPlacementEvent({
        type: 'upload_failed',
        sessionId,
        module: 'SPK',
        taskId: task.taskId,
        code: 'speaking_upload',
        value: uploadFailuresRef.current,
      });
      goPhase('upload-failed');
    } finally {
      uploadingRef.current = false;
    }
  };

  const submit = async () => {
    const path = savedPathRef.current;
    if (!path || submittingRef.current || phaseRef.current !== 'recorded') return;
    submittingRef.current = true;
    goPhase('submitting');
    setError(null);
    try {
      const result = await submitPlacementSpeaking(sessionId, task.taskId, path, {
        uploadFailures: uploadFailuresRef.current,
      });
      // Saved server-side — only now is the local copy released.
      writeSavedAttempt(sessionId, task.taskId, null);
      pendingBlobRef.current = null;
      savedBlobRef.current = null;
      replacePlayback(null);
      onSubmitted(result.status);
    } catch (err) {
      // The server already holds this submission (the earlier response was lost on the way back):
      // carry on to assessment instead of offering a submit that can never succeed.
      if (placementErrorCode(err) === 'placement_stale_submission') {
        writeSavedAttempt(sessionId, task.taskId, null);
        pendingBlobRef.current = null;
        savedBlobRef.current = null;
        replacePlayback(null);
        onSubmitted('assessing');
        return;
      }
      if (!unmountedRef.current) {
        goPhase('recorded');
        // A submit the server keeps refusing must never be a dead end: Skip is offered beside the retry.
        setTrouble(true);
        setError(readErrorMessage(err, 'Could not submit your response — your recording is saved. Please try again.'));
      }
    } finally {
      submittingRef.current = false;
    }
  };

  // The recording is gone from the server: the candidate carries on and this response shows as not assessed.
  const continueWithoutRecording = async () => {
    if (skipping) return;
    setSkipping(true);
    setError(null);
    try {
      const result = await reportPlacementSpeakingUnavailable(sessionId, task.taskId);
      writeSavedAttempt(sessionId, task.taskId, null);
      onSubmitted(result.status);
    } catch (err) {
      setError(readErrorMessage(err, 'Could not continue just now — please check your connection and try again.'));
    } finally {
      if (!unmountedRef.current) setSkipping(false);
    }
  };

  // ── Starting a take ──

  /** First start of a response: microphone first, then planning (when the task has any), then recording. */
  const startTask = async () => {
    const current = phaseRef.current;
    if (current !== 'ready' || promptLocked || atLimit) return;
    goPhase('checking-mic');
    const stream = await openMicrophone();
    if (!stream) return;
    holdMicrophone(stream);
    if (prepSeconds > 0) {
      goPhase('prep');
      startCountdown('plan', prepSeconds);
    } else {
      startRecorder();
    }
  };

  /** "Start recording now" during planning: recording begins on the microphone already open, immediately. */
  const recordNow = () => {
    if (phaseRef.current !== 'prep') return;
    clearCountdown();
    startRecorder();
  };

  /** A new take after one is saved (or failed to upload): it replaces the earlier one and needs no planning. */
  const recordAgain = async () => {
    const current = phaseRef.current;
    if ((current !== 'recorded' && current !== 'upload-failed') || atLimit) return;
    goPhase('checking-mic');
    const stream = await openMicrophone();
    if (!stream) return;
    holdMicrophone(stream);
    startRecorder();
  };

  const retryUpload = () => {
    if (phaseRef.current !== 'upload-failed') return;
    reportPlacementEvent({
      type: 'upload_retry',
      sessionId,
      module: 'SPK',
      taskId: task.taskId,
      code: 'speaking_upload',
      value: uploadFailuresRef.current,
    });
    void uploadAttempt();
  };

  // Keyboard focus: when the control that had it disappears (Start, Start recording now, Submit ...), move it
  // to the response heading instead of leaving it on the page body.
  useEffect(() => {
    const active = document.activeElement;
    if (!active || active === document.body) headingRef.current?.focus({ preventScroll: true });
  }, [phase]);

  useEffect(() => {
    if (audioMissing) {
      reportPlacementEvent({ type: 'prompt_audio_failed', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_prompt_missing' });
    }
  }, [audioMissing, sessionId, task.taskId]);

  const slow = useSlowPending(phase === 'uploading' || phase === 'submitting', () =>
    reportPlacementEvent({
      type: 'slow_request',
      sessionId,
      module: 'SPK',
      taskId: task.taskId,
      code: phase === 'uploading' ? 'speaking_upload' : 'speaking_submit',
      value: SLOW_REQUEST_MS,
    }),
  );

  // What a screen reader hears about the countdowns: when planning or recording
  // starts, with 10 seconds left, and when recording stops. The visible
  // counters tick every second but are not live regions.
  const lowTime = (left: number | null, full: number) => full > 10 && left !== null && left <= 10;
  const liveStatus =
    phase === 'checking-mic'
      ? 'Checking your microphone.'
      : phase === 'prep'
        ? lowTime(remaining, prepSeconds)
          ? 'Planning time: 10 seconds left.'
          : 'Planning time started. Recording starts automatically when it ends.'
        : phase === 'recording'
          ? lowTime(remaining, responseSeconds)
            ? 'Recording: 10 seconds left.'
            : 'Recording started.'
          : phase === 'finalising'
            ? 'Recording stopped. Checking your recording.'
            : phase === 'uploading'
              ? 'Saving your recording.'
              : '';

  // Both recordings are used and none is on the server to submit.
  const stuckWithoutRecording = phase === 'ready' && atLimit && savedPath === null;
  // This device refused the take more than once and nothing is saved: the candidate can carry on without this response.
  const repeatedRefusals = phase === 'ready' && !atLimit && savedPath === null && localRejects >= 2;
  const takeInProgress =
    phase === 'ready' ||
    phase === 'checking-mic' ||
    phase === 'prep' ||
    phase === 'recording' ||
    phase === 'finalising' ||
    phase === 'uploading' ||
    phase === 'upload-failed';
  const attemptNumber = Math.min(maxAttempts, takeInProgress ? attemptsUsed + 1 : Math.max(1, attemptsUsed));
  const attemptLabel = `Attempt ${attemptNumber} of ${maxAttempts}${attemptNumber >= maxAttempts ? ' (last)' : ''}`;
  const canRecordAgain = !atLimit && (phase === 'recorded' || phase === 'upload-failed');
  const instruction = speakingTaskInstruction(task);
  const elapsedSeconds = Math.max(0, responseSeconds - (remaining ?? responseSeconds));
  const showSkip =
    Boolean(onSkip) &&
    (trouble || promptFailed || audioMissing || !recorderSupported) &&
    !ACTIVE_PHASES.has(phase);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
        <p ref={headingRef} tabIndex={-1} className="text-sm text-muted">
          Response {position} of {total}
        </p>
        <p className="text-sm font-semibold text-navy">{attemptLabel}</p>
      </div>

      {notice ? (
        <p role="status" className="rounded-xl border border-success/30 bg-success/10 px-4 py-3 text-sm text-navy">
          {notice}
        </p>
      ) : null}

      <section className="space-y-2 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Speaking task">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Task</p>
        <p className="text-sm font-semibold text-navy">{instruction.label}</p>
        <p className="text-sm leading-relaxed text-muted">{instruction.text}</p>
        {audioMissing || hearOnly ? null : (
          <p className="whitespace-pre-line break-words text-base leading-relaxed text-navy">{task.prompt}</p>
        )}
        {phase === 'ready' ? (
          <p className="text-xs text-muted">
            {prepSeconds > 0 ? `Planning time: ${prepSeconds} s · ` : ''}Response time: up to {responseSeconds} s
          </p>
        ) : null}
      </section>

      {audioMissing ? (
        <AudioUnavailable
          onRetry={onRetryAudio}
          busy={refreshing}
          detail={loadError ?? (loadAttempt > 0 && !refreshing ? 'Still unavailable — please wait a moment, then try again.' : null)}
        />
      ) : null}

      {promptPath ? (
        <SpeakingPromptAudio
          key={task.taskId}
          apiPath={promptPath}
          maxPlays={speakingPromptMaxPlays(task.taskType)}
          replayLocked={ACTIVE_PHASES.has(phase) || phase === 'checking-mic'}
          onHeard={() => setHeard(true)}
          onLoaded={() => setPromptFailed(false)}
          onFailed={() => {
            setPromptFailed(true);
            reportPlacementEvent({ type: 'prompt_audio_failed', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_prompt' });
          }}
        />
      ) : null}

      <section className="space-y-3 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Recording">
        <p role="status" className="sr-only">
          {liveStatus}
        </p>

        {recorderSupported ? null : <RecorderUnsupportedNotice />}

        {phase === 'ready' && !stuckWithoutRecording ? (
          <>
            <button type="button" onClick={() => void startTask()} disabled={promptLocked || !recorderSupported} className={PRIMARY_BUTTON}>
              <Play className="h-4 w-4" aria-hidden /> {prepSeconds > 0 ? 'Start planning time' : 'Start recording'}
            </button>
            {promptLocked && !audioMissing ? (
              <p className="text-xs text-muted">
                {promptFailed
                  ? 'The audio could not be played yet. Press Retry above, or skip Speaking below.'
                  : 'Play the audio to the end first — this unlocks your response.'}
              </p>
            ) : null}
            <p className="text-xs text-muted">
              {attemptsUsed === 0
                ? `You can record this response up to ${maxAttempts} times. The recording you submit is the one that is assessed.`
                : `You have already used ${attemptsUsed} of ${maxAttempts} recordings for this response.`}
            </p>
          </>
        ) : null}

        {stuckWithoutRecording || repeatedRefusals ? (
          <div role="alert" className="space-y-3 rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
            <p>
              {stuckWithoutRecording
                ? 'Both recordings for this response were used, but the saved recording could not be found. This is not your fault. You can carry on with the test: this part will show as not assessed, and you can take the Speaking test again at any time.'
                : 'We could not get a usable recording for this response after several tries. This is not your fault. You can try once more, or carry on with the test: this part will then show as not assessed, and you can take the Speaking test again at any time.'}
            </p>
            <button type="button" onClick={() => void continueWithoutRecording()} disabled={skipping} className={PRIMARY_BUTTON}>
              {skipping ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <CheckCircle2 className="h-4 w-4" aria-hidden />}
              Continue with the test
            </button>
          </div>
        ) : null}

        {phase === 'checking-mic' ? (
          <div className="space-y-3">
            <p className="flex items-center gap-2 text-sm font-semibold text-navy">
              <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Checking your microphone…
            </p>
            {micWaiting ? (
              <div role="alert" className="space-y-3 rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
                <p>
                  We are still waiting for your browser to allow the microphone. Look for a permission request (usually beside
                  the address bar) and choose Allow. If nothing appears, check your browser and device settings for this site.
                </p>
                <button type="button" onClick={cancelMicWait} className={SECONDARY_BUTTON}>
                  <RotateCcw className="h-4 w-4" aria-hidden /> Cancel and try again
                </button>
              </div>
            ) : (
              <p className="text-xs text-muted">Choose Allow if your browser asks to use the microphone.</p>
            )}
          </div>
        ) : null}

        {phase === 'prep' ? (
          <div className="space-y-3">
            <p className="text-sm text-navy">
              Planning time: <span className="font-mono tabular-nums">{remaining ?? prepSeconds}</span> s left. Recording starts
              automatically when it reaches zero.
            </p>
            <button type="button" onClick={recordNow} className={SECONDARY_BUTTON}>
              <Mic className="h-4 w-4" aria-hidden /> Start recording now
            </button>
          </div>
        ) : null}

        {phase === 'recording' ? (
          <div className="space-y-3">
            <p className="flex items-center gap-2 text-sm font-semibold text-danger-strong">
              <span className="inline-block h-2.5 w-2.5 animate-pulse rounded-full bg-danger" aria-hidden />
              Recording — <span className="font-mono tabular-nums">{elapsedSeconds}</span> s recorded ·{' '}
              <span className="font-mono tabular-nums">{remaining ?? responseSeconds}</span> s left
            </p>
            <div className="h-2 w-full overflow-hidden rounded-full bg-border" aria-hidden>
              <div className="h-full rounded-full bg-success transition-[width]" style={{ width: `${Math.min(100, level * 250)}%` }} />
            </div>
            <button
              type="button"
              onClick={stopRecording}
              className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-xl bg-danger px-5 py-2.5 text-sm font-semibold text-white hover:opacity-90 sm:w-auto"
            >
              <Square className="h-4 w-4" aria-hidden /> Stop recording
            </button>
          </div>
        ) : null}

        {phase === 'finalising' ? (
          <p className="flex items-center gap-2 text-sm font-semibold text-navy">
            <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Finishing your recording…
          </p>
        ) : null}

        {phase === 'uploading' || phase === 'upload-failed' || phase === 'recorded' || phase === 'submitting' ? (
          <div className="space-y-3">
            {playbackUrl ? (
              // eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording
              <audio src={playbackUrl} controls aria-label="Your recording" className="w-full" />
            ) : phase === 'recorded' ? (
              <p className="text-sm text-muted">Your last recording is saved. You can submit it now.</p>
            ) : null}

            {phase === 'uploading' ? (
              <div className="space-y-2">
                <p className="text-sm font-semibold text-navy">Uploading your recording…</p>
                <div
                  className="h-1.5 w-full overflow-hidden rounded-full bg-border"
                  role="progressbar"
                  aria-label="Uploading your recording"
                  aria-busy="true"
                >
                  <div className="h-full w-1/3 animate-pulse rounded-full bg-primary" />
                </div>
              </div>
            ) : null}

            {phase === 'upload-failed' ? (
              <p role="alert" className="rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
                We could not upload your recording. It is still on this device and nothing has been lost. Press Try upload again:
                the same recording is sent, so it does not use another of your recordings.
              </p>
            ) : null}

            <div className="flex flex-col gap-3 sm:flex-row">
              {phase === 'upload-failed' ? (
                <button type="button" onClick={retryUpload} className={PRIMARY_BUTTON}>
                  <RotateCcw className="h-4 w-4" aria-hidden /> Try upload again
                </button>
              ) : (
                <button
                  type="button"
                  onClick={() => void submit()}
                  disabled={phase !== 'recorded' || savedPath === null}
                  className={PRIMARY_BUTTON}
                >
                  {phase === 'uploading' || phase === 'submitting' ? (
                    <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
                  ) : (
                    <CheckCircle2 className="h-4 w-4" aria-hidden />
                  )}
                  {phase === 'uploading' ? 'Saving your recording…' : phase === 'submitting' ? 'Saving your response…' : 'Submit response'}
                </button>
              )}
              {canRecordAgain ? (
                <button type="button" onClick={() => void recordAgain()} className={SECONDARY_BUTTON}>
                  <Mic className="h-4 w-4" aria-hidden /> Record again
                </button>
              ) : null}
            </div>

            {slow ? (
              <p role="status" className="text-xs text-muted">
                {SLOW_PENDING_MESSAGE}
              </p>
            ) : null}

            {phase === 'recorded' && atLimit ? (
              <p className="text-xs text-muted">
                You have used both recordings for this response, so Record again is no longer available. Your last recording
                is the one that is submitted.
              </p>
            ) : null}
            {phase === 'recorded' && !atLimit ? (
              <p className="text-xs text-muted">
                You can record {maxAttempts - attemptsUsed === 1 ? 'once more' : `${maxAttempts - attemptsUsed} more times`}. If you
                record again, the new recording replaces this one.
              </p>
            ) : null}
          </div>
        ) : null}

        {micBlocked ? <MicPermissionSteps /> : null}

        {info ? (
          <p role="status" className="text-sm text-navy">
            {info}
          </p>
        ) : null}

        {error ? (
          <p role="alert" className="text-sm text-danger-strong">
            {error}
          </p>
        ) : null}

        {showSkip ? (
          <div className="space-y-2 border-t border-border pt-3">
            <button type="button" onClick={onSkip} className={SECONDARY_BUTTON}>
              <ArrowRight className="h-4 w-4" aria-hidden /> Skip Speaking and continue to Writing
            </button>
            <p className="text-xs text-muted">
              Skipping leaves your remaining Speaking responses unfinished. You can still complete Writing.
            </p>
          </div>
        ) : null}
      </section>
    </div>
  );
}
