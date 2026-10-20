import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Headphones, Loader2, Mic, Play, Volume2 } from 'lucide-react';
import type { PlacementDeliveryUnit } from '@/lib/api/placement';
import {
  MicLevelBar,
  MicPermissionSteps,
  RECORDER_UNSUPPORTED_MESSAGE,
  RecorderUnsupportedNotice,
  classifyMicError,
  micFailureMessage,
  recordingSupported,
} from './placement-mic-ui';
import { QuestionCard, UnitTimer, useSecondsLeft } from './placement-objective-stage';
import { PRIMARY_BUTTON, SECONDARY_BUTTON, startLevelMeter } from './placement-shared';
import { useSoundCheckClip } from './placement-sound-check';
import { pickRecordingMimeType } from './placement-speaking-audio';

/**
 * Mini tutorial (about a minute). Practice only: nothing here is scored and
 * nothing is sent to the server. It shows an example question, how Listening
 * plays (a limited number of plays, and a timer that starts only when the sound
 * does) and the microphone example: the clip the learner recorded in the
 * readiness check, or a short clip recorded right here when there is none.
 */

const EXAMPLE_ITEM: PlacementDeliveryUnit['items'][number] = {
  item_id: 'tutorial-example',
  module: 'RD',
  stem: 'Notice: "The library closes at 6 pm on weekdays and at 4 pm on Saturdays." When does the library close on a Saturday?',
  options: [
    { option_id: 'a', text: 'At 4 pm' },
    { option_id: 'b', text: 'At 6 pm' },
    { option_id: 'c', text: 'It is closed all day' },
  ],
};

const DEMO_TIMER_SECONDS = 30;
/** The example clip can be played this many times, like a real Listening clip. */
const DEMO_MAX_PLAYS = 2;
const MIC_EXAMPLE_MS = 3_000;

function PracticeBadge() {
  return (
    <span className="inline-block rounded-full border border-warning/40 bg-warning/10 px-2.5 py-0.5 text-xs font-semibold text-navy">
      Practice - not scored
    </span>
  );
}

function TutorialSection({ title, icon, children }: { title: string; icon: ReactNode; children: ReactNode }) {
  return (
    <section className="space-y-3 rounded-xl border border-border bg-background-light p-4" aria-label={title}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="flex items-center gap-2 text-sm font-semibold text-navy">
          <span className="text-primary" aria-hidden>
            {icon}
          </span>
          {title}
        </h3>
        <PracticeBadge />
      </div>
      {children}
    </section>
  );
}

/**
 * A practice microphone clip, for a learner who skipped the readiness clip:
 * records up to three seconds, shows the live level, and plays the clip back.
 * It stays on this device and is never uploaded.
 */
function TutorialMicExample() {
  const [state, setState] = useState<'idle' | 'recording' | 'done' | 'denied' | 'error'>('idle');
  const [message, setMessage] = useState<string | null>(null);
  const [level, setLevel] = useState(0);
  const [playbackUrl, setPlaybackUrl] = useState<string | null>(null);
  const urlRef = useRef<string | null>(null);
  const cleanupRef = useRef<(() => void) | null>(null);
  const mountedRef = useRef(true);
  // Only rendered after the client has loaded, so reading the browser here is safe.
  const supported = recordingSupported();

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      cleanupRef.current?.();
      if (urlRef.current) URL.revokeObjectURL(urlRef.current);
      urlRef.current = null;
    };
  }, []);

  const record = async () => {
    if (state === 'recording') return;
    setMessage(null);
    if (!recordingSupported()) {
      setState('error');
      setMessage(RECORDER_UNSUPPORTED_MESSAGE);
      return;
    }
    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch (error) {
      if (!mountedRef.current) return;
      const failure = classifyMicError(error);
      if (failure === 'denied') {
        setState('denied');
      } else {
        setState('error');
        setMessage(micFailureMessage(failure));
      }
      return;
    }
    if (!mountedRef.current) {
      stream.getTracks().forEach((track) => track.stop());
      return;
    }
    let recorder: MediaRecorder;
    try {
      const mimeType = pickRecordingMimeType();
      recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
    } catch {
      stream.getTracks().forEach((track) => track.stop());
      setState('error');
      setMessage(RECORDER_UNSUPPORTED_MESSAGE);
      return;
    }

    const chunks: Blob[] = [];
    const meter = startLevelMeter(stream, setLevel);
    let timer = 0;
    const teardown = () => {
      window.clearTimeout(timer);
      meter.stop();
      stream.getTracks().forEach((track) => track.stop());
      cleanupRef.current = null;
    };
    recorder.ondataavailable = (event) => {
      if (event.data.size > 0) chunks.push(event.data);
    };
    recorder.onstop = () => {
      teardown();
      if (!mountedRef.current) return;
      const blob = new Blob(chunks, { type: recorder.mimeType || 'audio/webm' });
      if (blob.size === 0) {
        setState('error');
        setMessage('Nothing was recorded. Check that your microphone is not muted, then try again.');
        return;
      }
      if (urlRef.current) URL.revokeObjectURL(urlRef.current);
      const url = URL.createObjectURL(blob);
      urlRef.current = url;
      setPlaybackUrl(url);
      setState('done');
    };
    cleanupRef.current = () => {
      recorder.onstop = null;
      if (recorder.state !== 'inactive') recorder.stop();
      teardown();
    };
    try {
      recorder.start();
    } catch {
      recorder.onstop = null;
      teardown();
      setState('error');
      setMessage(RECORDER_UNSUPPORTED_MESSAGE);
      return;
    }
    setState('recording');
    timer = window.setTimeout(() => {
      if (recorder.state !== 'inactive') recorder.stop();
    }, MIC_EXAMPLE_MS);
  };

  return (
    <div className="space-y-2">
      {supported ? null : <RecorderUnsupportedNotice />}
      <button type="button" onClick={() => void record()} disabled={state === 'recording' || !supported} className={SECONDARY_BUTTON}>
        {state === 'recording' ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Mic className="h-4 w-4" aria-hidden />}
        {state === 'recording' ? 'Recording… say a sentence' : state === 'done' ? 'Record the example again' : 'Try it: record up to 3 seconds'}
      </button>
      {state === 'recording' ? <MicLevelBar level={level} /> : null}
      {state === 'denied' ? <MicPermissionSteps /> : null}
      {message ? (
        <p role="status" className="text-xs text-warning-strong">
          {message}
        </p>
      ) : null}
      {playbackUrl && state !== 'recording' ? (
        <div className="space-y-1">
          <p className="text-xs text-muted">Listen back to your example. It stays on your device and is not sent anywhere.</p>
          {/* eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording */}
          <audio src={playbackUrl} controls className="w-full" aria-label="Your practice microphone recording" />
        </div>
      ) : null}
    </div>
  );
}

export function TutorialCard({
  clipUrl,
  busy,
  error,
  onStart,
}: {
  /** The microphone clip from the readiness check, or null if it was skipped. */
  clipUrl: string | null;
  busy: boolean;
  error: string | null;
  onStart: () => void;
}) {
  const [choice, setChoice] = useState<string | null>(null);
  const clip = useSoundCheckClip();
  // The example timer starts when the sound actually begins, exactly as in
  // Listening, never when the button is pressed or while the clip is loading.
  const demoDeadline = clip.firstPlayingAt === null ? null : new Date(clip.firstPlayingAt + DEMO_TIMER_SECONDS * 1000).toISOString();
  const demoSecondsLeft = useSecondsLeft(demoDeadline);
  const demoPlaysLeft = Math.max(0, DEMO_MAX_PLAYS - clip.playCount);
  const demoBusy = clip.state === 'loading' || clip.state === 'playing';

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">How the test works</h2>
        <p className="text-sm leading-relaxed text-muted">
          A one-minute practice before you begin. Nothing on this screen is scored or sent to our server.
        </p>
      </div>

      <TutorialSection title="1. Answering a question" icon={<Play className="h-4 w-4" />}>
        <QuestionCard
          number={1}
          item={EXAMPLE_ITEM}
          value={choice}
          disabled={false}
          onChange={setChoice}
        />
        <p className="text-xs text-muted">
          {choice
            ? 'In the real test you choose one answer and press Next. You are not told whether an answer is right.'
            : 'Choose one answer. In the real test you then press Next.'}
        </p>
      </TutorialSection>

      <TutorialSection title="2. Listening: audio and timer" icon={<Headphones className="h-4 w-4" />}>
        <ul className="list-disc space-y-1 ps-5 text-sm text-muted">
          <li>The audio starts by itself when a listening question appears. The answers stay locked until it starts.</li>
          <li>The timer starts only when the audio starts, never before.</li>
          <li>Each recording can be replayed a limited number of times. The card shows how many plays you have left.</li>
        </ul>
        <div className="space-y-2 rounded-xl border border-border bg-surface p-3">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <UnitTimer secondsLeft={demoSecondsLeft} waitingForAudio={demoDeadline === null} />
            <button
              type="button"
              onClick={clip.play}
              disabled={demoBusy || clip.state === 'error' || demoPlaysLeft === 0}
              className={SECONDARY_BUTTON}
            >
              {demoBusy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Volume2 className="h-4 w-4" aria-hidden />}
              {clip.state === 'playing'
                ? 'Playing…'
                : demoPlaysLeft === 0
                  ? 'No plays left'
                  : clip.playCount > 0
                    ? 'Play example audio again'
                    : 'Play example audio'}
            </button>
          </div>
          <p className="text-xs text-muted">
            Plays left: <span className="font-mono tabular-nums">{demoPlaysLeft}</span> of {DEMO_MAX_PLAYS}
          </p>
        </div>
        {clip.state === 'error' ? (
          <p className="text-xs text-warning-strong">
            We could not play the example audio. You can still continue.{' '}
            <button type="button" onClick={clip.retry} className="font-semibold underline">
              Try again
            </button>
          </p>
        ) : null}
      </TutorialSection>

      <TutorialSection title="3. Speaking: your microphone" icon={<Mic className="h-4 w-4" />}>
        <ul className="list-disc space-y-1 ps-5 text-sm text-muted">
          <li>You hear or read the task, get planning time, then the recording starts.</li>
          <li>Listen back to your recording. You can record each response up to two times; the recording you submit is the one that is assessed.</li>
        </ul>
        {clipUrl ? (
          <div className="space-y-1">
            <p className="text-xs text-muted">This is the clip you recorded in the device check:</p>
            {/* eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording */}
            <audio src={clipUrl} controls className="w-full" aria-label="Your microphone check recording" />
          </div>
        ) : (
          <div className="space-y-2">
            <p className="text-xs text-muted">
              You skipped the microphone clip, so here is a quick example. You will also be asked to check your microphone
              again before Speaking.
            </p>
            <TutorialMicExample />
          </div>
        )}
      </TutorialSection>

      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}

      <button type="button" onClick={onStart} disabled={busy} className={PRIMARY_BUTTON}>
        {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Play className="h-4 w-4" aria-hidden />}
        Start the test
      </button>
    </section>
  );
}
