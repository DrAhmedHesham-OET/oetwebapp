import { useCallback, useEffect, useRef, useState } from 'react';
import { CheckCircle2, Loader2, Mic, Play, RotateCcw, Square } from 'lucide-react';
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
  MicPermissionSteps,
  RECORDER_UNSUPPORTED_MESSAGE,
  RecorderUnsupportedNotice,
  classifyMicError,
  micFailureMessage,
  recordingSupported,
} from './placement-mic-ui';
import {
  DEFAULT_SPEAKING_MAX_ATTEMPTS,
  PRIMARY_BUTTON,
  SECONDARY_BUTTON,
  SPEAKING_TASK_COUNT,
  submissionNotice,
} from './placement-shared';
import { TransitionCard } from './placement-preflight';
import { type SpeakPhase, pickRecordingMimeType, HEAR_ONLY_INSTRUCTION, AudioUnavailable, SpeakingPromptAudio } from './placement-speaking-audio';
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

// ── Stage ────────────────────────────────────────────────────────────

export function SpeakingStage({ sessionId, onComplete }: { sessionId: string; onComplete: () => void }) {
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
      <div className="flex flex-wrap items-center gap-3 text-sm text-muted" role="status">
        {loadError ? (
          <>
            <span className="text-danger-strong">{loadError}</span>
            <button type="button" onClick={retryLoad} className={SECONDARY_BUTTON}>
              <RotateCcw className="h-4 w-4" aria-hidden /> Try again
            </button>
          </>
        ) : (
          <>
            <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing speaking tasks…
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
      onSubmitted={(status) => {
        setSubmittedIds((current) => [...current, task.taskId]);
        setNotice(submissionNotice(status));
        if (remaining.length <= 1) onComplete();
      }}
    />
  );
}

// ── One task ─────────────────────────────────────────────────────────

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
  const [attemptsUsed, setAttemptsUsed] = useState(Math.max(task.attemptsUsed ?? 0, initialSaved?.attempt ?? 0));
  const [maxAttempts, setMaxAttempts] = useState(task.maxAttempts ?? DEFAULT_SPEAKING_MAX_ATTEMPTS);
  const [savedPath, setSavedPathState] = useState<string | null>(initialSaved?.storagePath ?? null);
  const [phase, setPhase] = useState<SpeakPhase>(initialSaved ? 'recorded' : 'ready');
  // The prompt audio has played to the end; keeps planning/recording locked until then.
  const [heard, setHeard] = useState(false);
  const [endsAt, setEndsAt] = useState<number | null>(null);
  const [remaining, setRemaining] = useState<number | null>(null);
  const [playbackUrl, setPlaybackUrl] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  // Microphone permission was refused: show the numbered steps to allow it.
  const [micBlocked, setMicBlocked] = useState(false);
  // "Continue" after the saved recording could not be found is in flight.
  const [skipping, setSkipping] = useState(false);
  // Uploads of this task's recording that failed; reported with the final submit.
  const uploadFailuresRef = useRef(0);
  const recorderRef = useRef<MediaRecorder | null>(null);
  const chunksRef = useRef<Blob[]>([]);
  // A take stays on this device until the server confirms receipt; a failed
  // upload never discards it. `savedBlobRef` is the take the server holds.
  const pendingBlobRef = useRef<Blob | null>(null);
  const savedBlobRef = useRef<Blob | null>(null);
  const savedPathRef = useRef<string | null>(initialSaved?.storagePath ?? null);
  const playbackUrlRef = useRef<string | null>(null);
  const elapsedActionRef = useRef<'record' | 'stop' | null>(null);
  const responseSecondsRef = useRef(60);
  const unmountedRef = useRef(false);
  const uploadRef = useRef<() => void>(() => undefined);

  // Leaving while a take is recording, uploading or only on this device loses it.
  usePlacementLeaveGuard(
    phase === 'prep' || phase === 'recording' || phase === 'uploading' || phase === 'upload-failed' || phase === 'submitting',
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
      if (playbackUrlRef.current) URL.revokeObjectURL(playbackUrlRef.current);
      const recorder = recorderRef.current;
      if (recorder) {
        recorder.onstop = null;
        if (recorder.state !== 'inactive') recorder.stop();
        recorder.stream.getTracks().forEach((track) => track.stop());
      }
    };
  }, []);

  const replacePlayback = useCallback((url: string | null) => {
    if (playbackUrlRef.current) URL.revokeObjectURL(playbackUrlRef.current);
    playbackUrlRef.current = url;
    setPlaybackUrl(url);
  }, []);

  const stopRecording = useCallback(() => {
    elapsedActionRef.current = null;
    setEndsAt(null);
    const recorder = recorderRef.current;
    if (recorder && recorder.state !== 'inactive') recorder.stop();
  }, []);

  const beginRecording = useCallback(
    async (seconds: number) => {
      elapsedActionRef.current = null;
      setError(null);
      setMicBlocked(false);
      const fallbackPhase = () => setPhase(savedPathRef.current ? 'recorded' : 'ready');

      // A browser that cannot record at all gets the plain explanation, never the
      // "allow your microphone" advice that cannot help it.
      if (!recordingSupported()) {
        reportPlacementEvent({ type: 'recorder_unsupported', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking' });
        fallbackPhase();
        setError(RECORDER_UNSUPPORTED_MESSAGE);
        return;
      }

      let stream: MediaStream;
      try {
        stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      } catch (err) {
        fallbackPhase();
        const failure = classifyMicError(err);
        if (failure === 'denied') {
          reportPlacementEvent({ type: 'mic_denied', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking' });
          setMicBlocked(true);
        } else {
          setError(micFailureMessage(failure));
        }
        return;
      }
      if (unmountedRef.current) {
        // The task was left while the permission prompt was open: release the microphone.
        stream.getTracks().forEach((track) => track.stop());
        return;
      }

      let recorder: MediaRecorder;
      try {
        const mimeType = pickRecordingMimeType();
        recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
      } catch {
        // The microphone opened but this browser cannot record from it: release it.
        stream.getTracks().forEach((track) => track.stop());
        reportPlacementEvent({ type: 'recorder_unsupported', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_recorder' });
        fallbackPhase();
        setError(RECORDER_UNSUPPORTED_MESSAGE);
        return;
      }

      chunksRef.current = [];
      recorder.ondataavailable = (event) => {
        if (event.data.size > 0) chunksRef.current.push(event.data);
      };
      recorder.onstop = () => {
        stream.getTracks().forEach((track) => track.stop());
        recorderRef.current = null;
        if (unmountedRef.current) return;
        const blob = new Blob(chunksRef.current, { type: recorder.mimeType || 'audio/webm' });
        if (blob.size === 0) {
          setPhase(savedPathRef.current ? 'recorded' : 'ready');
          setError('Nothing was recorded — check your microphone and record again.');
          return;
        }
        pendingBlobRef.current = blob;
        replacePlayback(URL.createObjectURL(blob));
        // Each take is uploaded as soon as it stops: the server counts it as an attempt.
        setPhase('uploading');
        uploadRef.current();
      };
      try {
        recorder.start(1000);
      } catch {
        recorder.onstop = null;
        stream.getTracks().forEach((track) => track.stop());
        reportPlacementEvent({ type: 'recorder_unsupported', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_start' });
        fallbackPhase();
        setError(RECORDER_UNSUPPORTED_MESSAGE);
        return;
      }
      recorderRef.current = recorder;
      setPhase('recording');
      setRemaining(seconds);
      elapsedActionRef.current = 'stop';
      setEndsAt(Date.now() + seconds * 1000);
    },
    [replacePlayback, sessionId, task.taskId],
  );

  // Planning and response windows: planning hands over to recording, and the
  // response window stops the recorder when it runs out.
  useEffect(() => {
    if (endsAt === null) return;
    const tick = () => {
      const left = Math.max(0, Math.ceil((endsAt - Date.now()) / 1000));
      setRemaining(left);
      if (left > 0) return;
      const action = elapsedActionRef.current;
      elapsedActionRef.current = null;
      if (action === 'record') void beginRecording(responseSecondsRef.current);
      else if (action === 'stop') stopRecording();
    };
    const interval = window.setInterval(tick, 250);
    return () => window.clearInterval(interval);
  }, [beginRecording, endsAt, stopRecording]);

  const uploadAttempt = useCallback(async () => {
    const blob = pendingBlobRef.current;
    if (!blob) return;
    setPhase('uploading');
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
      setPhase('recorded');
    } catch (err) {
      if (unmountedRef.current) return;
      if (isPlacementAttemptLimitError(err)) {
        // Both attempts are used: this take was refused. Fall back to the last
        // recording the server holds, which is the one that gets submitted.
        pendingBlobRef.current = null;
        setAttemptsUsed(maxAttempts);
        replacePlayback(savedBlobRef.current ? URL.createObjectURL(savedBlobRef.current) : null);
        setError('You have already used both recordings for this response, so this new recording was not kept.');
        setPhase(savedPathRef.current ? 'recorded' : 'ready');
        return;
      }
      // The take stays on this device; nothing retries it behind the candidate's
      // back (the upload is never auto-replayed), so the second attempt is never spent silently.
      uploadFailuresRef.current += 1;
      reportPlacementEvent({
        type: 'upload_failed',
        sessionId,
        module: 'SPK',
        taskId: task.taskId,
        code: 'speaking_upload',
        value: uploadFailuresRef.current,
      });
      setPhase('upload-failed');
    }
  }, [attemptsUsed, maxAttempts, replacePlayback, sessionId, setSavedPath, task.taskId]);

  useEffect(() => {
    uploadRef.current = () => {
      void uploadAttempt();
    };
  });

  const submit = async () => {
    const path = savedPathRef.current;
    if (!path) return;
    setPhase('submitting');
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
      setPhase('recorded');
      setError(readErrorMessage(err, 'Could not submit your response — your recording is saved. Please try again.'));
    }
  };

  // The recording is gone from the server: the candidate carries on and a person checks this response.
  const continueWithoutRecording = async () => {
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

  const prepSeconds = task.prepSeconds ?? 0;
  const responseSeconds = task.speakingSeconds ?? 60;
  const promptPath = task.audio ? resolvePlacementAudioUrl(task.audio.storagePath) : null;
  // A task the candidate must hear but has no playable clip is a fault to
  // surface, never a silent screen (and never a reason to show the script).
  const audioMissing = !promptPath && speakingTaskExpectsAudio(task);
  // Planning/recording stay locked until the prompt audio has played to the end.
  const promptLocked = audioMissing || (promptPath !== null && !heard);

  useEffect(() => {
    if (audioMissing) {
      reportPlacementEvent({ type: 'prompt_audio_failed', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_prompt_missing' });
    }
  }, [audioMissing, sessionId, task.taskId]);

  // This screen only renders in the browser, after the test has loaded.
  const recorderSupported = recordingSupported();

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
    phase === 'prep'
      ? lowTime(remaining, prepSeconds)
        ? 'Planning time: 10 seconds left.'
        : 'Planning time started. Recording starts automatically when it ends.'
      : phase === 'recording'
        ? lowTime(remaining, responseSeconds)
          ? 'Recording: 10 seconds left.'
          : 'Recording started.'
        : phase === 'uploading'
          ? 'Recording stopped. Saving your recording.'
          : '';

  const atLimit = attemptsUsed >= maxAttempts;
  // Both recordings are used and none is on the server to submit.
  const stuckWithoutRecording = phase === 'ready' && atLimit && savedPath === null;
  const takeInProgress = phase === 'ready' || phase === 'prep' || phase === 'recording' || phase === 'uploading' || phase === 'upload-failed';
  const attemptNumber = Math.min(maxAttempts, takeInProgress ? attemptsUsed + 1 : Math.max(1, attemptsUsed));
  const attemptLabel = `Attempt ${attemptNumber} of ${maxAttempts}${attemptNumber >= maxAttempts ? ' (last)' : ''}`;
  const canRecordAgain = !atLimit && (phase === 'recorded' || phase === 'upload-failed');

  const startTask = () => {
    if (promptLocked || atLimit) return;
    setError(null);
    responseSecondsRef.current = responseSeconds;
    if (prepSeconds > 0) {
      setPhase('prep');
      setRemaining(prepSeconds);
      elapsedActionRef.current = 'record';
      setEndsAt(Date.now() + prepSeconds * 1000);
    } else {
      void beginRecording(responseSeconds);
    }
  };

  const recordNow = () => {
    if (atLimit) return;
    setEndsAt(null);
    void beginRecording(responseSeconds);
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
        <p className="text-sm text-muted">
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
        {audioMissing ? null : (
          <p className="whitespace-pre-line break-words text-base leading-relaxed text-navy">
            {task.candidateSeesText === false ? HEAR_ONLY_INSTRUCTION : task.prompt}
          </p>
        )}
        <p className="text-xs text-muted">
          {prepSeconds > 0 ? `Planning time: ${prepSeconds} s · ` : ''}Response time: up to {responseSeconds} s
        </p>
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
          replayLocked={phase === 'prep' || phase === 'recording' || phase === 'uploading' || phase === 'submitting'}
          onHeard={() => setHeard(true)}
          onFailed={() =>
            reportPlacementEvent({ type: 'prompt_audio_failed', sessionId, module: 'SPK', taskId: task.taskId, code: 'speaking_prompt' })
          }
        />
      ) : null}

      <section className="space-y-3 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Recording">
        <p role="status" className="sr-only">
          {liveStatus}
        </p>

        {recorderSupported ? null : <RecorderUnsupportedNotice />}

        {phase === 'ready' && !stuckWithoutRecording ? (
          <>
            <button type="button" onClick={startTask} disabled={promptLocked || !recorderSupported} className={PRIMARY_BUTTON}>
              <Play className="h-4 w-4" aria-hidden /> {prepSeconds > 0 ? 'Start planning time' : 'Start recording'}
            </button>
            {promptLocked && !audioMissing ? (
              <p className="text-xs text-muted">Play the audio to the end first — this unlocks your response.</p>
            ) : null}
            <p className="text-xs text-muted">
              {attemptsUsed === 0
                ? `You can record this response up to ${maxAttempts} times. The recording you submit is the one that is assessed.`
                : `You have already used ${attemptsUsed} of ${maxAttempts} recordings for this response.`}
            </p>
          </>
        ) : null}

        {stuckWithoutRecording ? (
          <div role="alert" className="space-y-3 rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
            <p>
              Both recordings for this response were used, but the saved recording could not be found. This is not your
              fault. You can carry on with the test: this response will be checked by a person instead.
            </p>
            <button type="button" onClick={() => void continueWithoutRecording()} disabled={skipping} className={PRIMARY_BUTTON}>
              {skipping ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <CheckCircle2 className="h-4 w-4" aria-hidden />}
              Continue with the test
            </button>
          </div>
        ) : null}

        {phase === 'prep' ? (
          <div className="space-y-3">
            <p className="text-sm text-navy">
              Planning time — recording starts automatically in{' '}
              <span className="font-mono tabular-nums">{remaining ?? prepSeconds}</span> s.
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
              Recording — <span className="font-mono tabular-nums">{remaining ?? responseSeconds}</span> s left
            </p>
            <button
              type="button"
              onClick={stopRecording}
              className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-xl bg-danger px-5 py-2.5 text-sm font-semibold text-white hover:opacity-90 sm:w-auto"
            >
              <Square className="h-4 w-4" aria-hidden /> Stop recording
            </button>
          </div>
        ) : null}

        {phase === 'uploading' || phase === 'upload-failed' || phase === 'recorded' || phase === 'submitting' ? (
          <div className="space-y-3">
            {playbackUrl ? (
              // eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording
              <audio src={playbackUrl} controls className="w-full" />
            ) : phase === 'recorded' ? (
              <p className="text-sm text-muted">Your last recording is saved. You can submit it now.</p>
            ) : null}

            {phase === 'upload-failed' ? (
              <p role="alert" className="rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
                We could not upload your recording. Your recording is still saved on this device. Retry upload.
              </p>
            ) : null}

            <div className="flex flex-col gap-3 sm:flex-row">
              {phase === 'upload-failed' ? (
                <button
                  type="button"
                  onClick={() => {
                    reportPlacementEvent({
                      type: 'upload_retry',
                      sessionId,
                      module: 'SPK',
                      taskId: task.taskId,
                      code: 'speaking_upload',
                      value: uploadFailuresRef.current,
                    });
                    void uploadAttempt();
                  }}
                  className={PRIMARY_BUTTON}
                >
                  <RotateCcw className="h-4 w-4" aria-hidden /> Retry upload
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
                <button type="button" onClick={recordNow} className={SECONDARY_BUTTON}>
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

        {error ? (
          <p role="alert" className="text-sm text-danger-strong">
            {error}
          </p>
        ) : null}
      </section>
    </div>
  );
}
