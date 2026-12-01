import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { AlertTriangle, ArrowRight, CheckCircle2, Circle, Headphones, Loader2, Mic, Play, RotateCcw, Wifi, XCircle } from 'lucide-react';
import { probePlacementConnection, reportPlacementEvent, uploadPlacementRecording } from '@/lib/api/placement';
import {
  MIC_CLIPPING_HINT,
  MIC_PERMISSION_WAIT_MS,
  MIC_QUIET_HINT,
  MicLevelBar,
  RECORDER_UNSUPPORTED_MESSAGE,
  RecorderUnsupportedNotice,
  classifyMicError,
  recordingSupported,
} from './placement-mic-ui';
import { getAudioContextConstructor, MIC_HEARD_PEAK, PRIMARY_BUTTON, SECONDARY_BUTTON, startLevelMeter } from './placement-shared';
import { useSoundCheckClip } from './placement-sound-check';
import { pickRecordingMimeType } from './placement-speaking-audio';

/**
 * Readiness check between the overview and Part 1 (about a minute, never
 * scored): browser features, connection, sound (the real sound-check clip) and
 * microphone (a 3 s recording that is uploaded and measured, then discarded by
 * the server). Each check ends as pass / warn / fail with a plain fix hint. Only
 * a missing server connection stops the test; sound and microphone problems
 * allow "Continue anyway" with a note that Listening and Speaking need them.
 */

type CheckStatus = 'idle' | 'running' | 'pass' | 'warn' | 'fail';

interface CheckResult {
  status: CheckStatus;
  message: string;
  hint?: string;
}

const SLOW_CONNECTION_MS = 2_500;
const READINESS_CLIP_MS = 3_000;
const CLIPPING_WARN_RATIO = 0.05;

function checkBrowserFeatures(): CheckResult {
  const missing: string[] = [];
  if (typeof MediaRecorder === 'undefined') missing.push('recording');
  if (typeof navigator === 'undefined' || !navigator.mediaDevices || typeof navigator.mediaDevices.getUserMedia !== 'function') {
    missing.push('microphone access');
  }
  if (!getAudioContextConstructor()) missing.push('audio playback tools');
  if (typeof fetch !== 'function') missing.push('network requests');
  if (missing.length === 0) {
    return { status: 'pass', message: 'Your browser supports everything the test needs.' };
  }
  return {
    status: 'fail',
    message: `This browser does not support: ${missing.join(', ')}.`,
    hint: 'Open the test in the latest Chrome, Edge, Safari or Firefox, over a secure (https) address. On an iPhone, use Safari.',
  };
}

function formatSeconds(value: number | null): string {
  return value === null ? 'about 3' : String(Math.round(value * 10) / 10);
}

function StatusIcon({ status }: { status: CheckStatus }) {
  switch (status) {
    case 'pass':
      return (
        <>
          <CheckCircle2 className="h-5 w-5 shrink-0 text-success-strong" aria-hidden />
          <span className="sr-only">Passed.</span>
        </>
      );
    case 'warn':
      return (
        <>
          <AlertTriangle className="h-5 w-5 shrink-0 text-warning-strong" aria-hidden />
          <span className="sr-only">Warning.</span>
        </>
      );
    case 'fail':
      return (
        <>
          <XCircle className="h-5 w-5 shrink-0 text-danger-strong" aria-hidden />
          <span className="sr-only">Problem.</span>
        </>
      );
    case 'running':
      return (
        <>
          <Loader2 className="h-5 w-5 shrink-0 animate-spin text-muted" aria-hidden />
          <span className="sr-only">Checking.</span>
        </>
      );
    default:
      return (
        <>
          <Circle className="h-5 w-5 shrink-0 text-muted" aria-hidden />
          <span className="sr-only">Not checked yet.</span>
        </>
      );
  }
}

function CheckRow({ icon, title, result, children }: { icon: ReactNode; title: string; result: CheckResult; children?: ReactNode }) {
  return (
    <section className="space-y-2 rounded-xl border border-border bg-background-light p-4" aria-label={title}>
      <div className="flex items-start gap-3">
        <StatusIcon status={result.status} />
        <div className="min-w-0 flex-1 space-y-1">
          <p className="flex items-center gap-2 text-sm font-semibold text-navy">
            <span className="text-primary" aria-hidden>
              {icon}
            </span>
            {title}
          </p>
          <p className="text-sm text-navy" role="status">
            {result.message}
          </p>
          {result.hint && (result.status === 'warn' || result.status === 'fail') ? (
            <p className="text-xs text-muted">{result.hint}</p>
          ) : null}
        </div>
      </div>
      {children}
    </section>
  );
}

export function ReadinessCheckCard({
  clipUrl,
  onClipChange,
  onContinue,
}: {
  /** The microphone clip recorded here; owned by the runner so the tutorial can play it. */
  clipUrl: string | null;
  onClipChange: (url: string) => void;
  onContinue: () => void;
}) {
  const [browser, setBrowser] = useState<CheckResult>({ status: 'running', message: 'Checking your browser…' });
  const [connection, setConnection] = useState<CheckResult>({ status: 'running', message: 'Checking your connection…' });
  const [heard, setHeard] = useState<boolean | null>(null);
  const [mic, setMic] = useState<CheckResult>({ status: 'idle', message: 'Not checked yet. Record a short clip to test your microphone.' });
  const [recording, setRecording] = useState(false);
  const [level, setLevel] = useState(0);
  // How long the connection probe took, for the readiness_result event.
  const [connectionMs, setConnectionMs] = useState<number | null>(null);
  const clip = useSoundCheckClip();
  const mountedRef = useRef(true);
  const micCleanupRef = useRef<(() => void) | null>(null);
  // Which microphone request is current: a permission prompt answered after "Record" was pressed again (or after
  // the card closed) is ignored and its microphone released.
  const micRunRef = useRef(0);

  useEffect(() => {
    mountedRef.current = true;
    return () => {
      mountedRef.current = false;
      micRunRef.current += 1;
      micCleanupRef.current?.();
    };
  }, []);

  useEffect(() => {
    setBrowser(checkBrowserFeatures());
  }, []);

  const runConnectionCheck = useCallback(async () => {
    setConnection({ status: 'running', message: 'Checking your connection…' });
    if (typeof navigator !== 'undefined' && navigator.onLine === false) {
      setConnection({
        status: 'fail',
        message: 'You appear to be offline.',
        hint: 'Reconnect to the internet (Wi-Fi or mobile data), then press Check again.',
      });
      return;
    }
    const result = await probePlacementConnection();
    if (!mountedRef.current) return;
    setConnectionMs(result.elapsedMs);
    if (!result.ok) {
      setConnection({
        status: 'fail',
        message: 'We could not reach the test server.',
        hint: 'Check your internet connection, then press Check again. If it keeps failing, try another network.',
      });
    } else if (result.elapsedMs > SLOW_CONNECTION_MS) {
      setConnection({
        status: 'warn',
        message: `Your connection is slow (${(result.elapsedMs / 1000).toFixed(1)} s to reach the server).`,
        hint: 'You can continue, but audio may take longer to load. A stronger Wi-Fi or mobile signal helps.',
      });
    } else {
      setConnection({ status: 'pass', message: `Your connection is good (${result.elapsedMs} ms to reach the server).` });
    }
  }, []);

  useEffect(() => {
    void runConnectionCheck();
  }, [runConnectionCheck]);

  // ── Sound ──
  const audio: CheckResult =
    heard === true
      ? { status: 'pass', message: 'You heard the sound-check clip.' }
      : heard === false
        ? {
            status: 'fail',
            message: 'You did not hear the sound-check clip.',
            hint: 'Turn the volume up, switch off silent mode (on an iPhone, check the side switch), connect your headphones or speakers, then play it again.',
          }
        : clip.state === 'error'
          ? {
              status: 'fail',
              message: 'We could not play the sound-check clip.',
              hint: 'Check your connection and press Try again. If it keeps failing, check your browser’s sound settings.',
            }
          : clip.state === 'playing'
            ? { status: 'running', message: 'Playing the sound-check clip…' }
            : clip.state === 'ended'
              ? { status: 'idle', message: 'Did you hear the clip?' }
              : { status: 'idle', message: 'Not checked yet. Play the clip and tell us whether you heard it.' };

  const playClip = () => {
    setHeard(null);
    clip.play();
  };

  // ── Microphone ──
  /** What this device itself heard while recording (before anything is uploaded). */
  type LocalLevels = { measured: boolean; peak: number; clipped: boolean };

  const measureClip = async (blob: Blob, levels: LocalLevels) => {
    if (!mountedRef.current) return;
    onClipChange(URL.createObjectURL(blob));

    // The quiet-microphone and clipping checks run on the level reading taken here,
    // so a failed upload cannot skip them. The server's own measure can add to them.
    const quiet = levels.measured && levels.peak <= MIC_HEARD_PEAK;
    const loud = levels.measured && !quiet && levels.clipped;
    const peakPercent = levels.peak * 100;
    if (quiet) reportPlacementEvent({ type: 'mic_quiet', code: 'readiness', value: peakPercent });
    if (loud) reportPlacementEvent({ type: 'mic_clipping', code: 'readiness', value: peakPercent });

    setMic({ status: 'running', message: 'Uploading and measuring your recording…' });
    let serverDistorted = false;
    let uploadedText: string | null = null;
    try {
      const extension = blob.type.includes('mp4') ? 'm4a' : 'webm';
      const probe = await uploadPlacementRecording(blob, `readiness.${extension}`, { purpose: 'readiness' });
      if (!mountedRef.current) return;
      uploadedText = `Your recording was uploaded and measured (${formatSeconds(probe.metrics.durationSec)} s).`;
      serverDistorted = (probe.metrics.clippingRatio ?? 0) > CLIPPING_WARN_RATIO;
    } catch {
      if (!mountedRef.current) return;
    }

    const distorted = loud || (!quiet && serverDistorted);
    if (distorted && !loud) reportPlacementEvent({ type: 'mic_clipping', code: 'readiness_server', value: peakPercent });
    const lead = uploadedText ?? 'Your microphone worked, but the recording could not be uploaded.';
    const uploadHint = 'Check your connection, then record again. Speaking responses are uploaded the same way.';
    if (quiet) {
      setMic({
        status: 'warn',
        message: `${lead} We could barely hear you.`,
        hint: uploadedText ? MIC_QUIET_HINT : `${MIC_QUIET_HINT} ${uploadHint}`,
      });
    } else if (distorted) {
      setMic({
        status: 'warn',
        message: `${lead} The recording is too loud or distorted.`,
        hint: uploadedText ? MIC_CLIPPING_HINT : `${MIC_CLIPPING_HINT} ${uploadHint}`,
      });
    } else if (uploadedText) {
      setMic({ status: 'pass', message: uploadedText });
    } else {
      setMic({ status: 'warn', message: lead, hint: uploadHint });
    }
  };

  const recordClip = async () => {
    if (recording) return;
    if (!recordingSupported()) {
      reportPlacementEvent({ type: 'recorder_unsupported', code: 'readiness' });
      setMic({ status: 'fail', message: 'This browser cannot record audio.', hint: RECORDER_UNSUPPORTED_MESSAGE });
      return;
    }
    setMic({ status: 'running', message: 'Waiting for microphone permission…' });
    const run = micRunRef.current + 1;
    micRunRef.current = run;
    // An unanswered permission prompt must not leave this check "running" for good: after the wait limit the
    // candidate is told what to do and can press Record again or continue.
    const waitTimer = window.setTimeout(() => {
      if (micRunRef.current !== run || !mountedRef.current) return;
      setMic({
        status: 'warn',
        message: 'We are still waiting for your browser to allow the microphone.',
        hint: 'Look for a permission request (usually beside the address bar) and choose Allow, then press Record again. You can also continue now and check your microphone before Speaking.',
      });
    }, MIC_PERMISSION_WAIT_MS);
    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch (error) {
      window.clearTimeout(waitTimer);
      if (micRunRef.current !== run || !mountedRef.current) return;
      const failure = classifyMicError(error);
      if (failure === 'denied') {
        reportPlacementEvent({ type: 'mic_denied', code: 'readiness' });
        setMic({
          status: 'fail',
          message: 'Microphone access was blocked.',
          hint: 'Allow the microphone for this site (the lock icon beside the address, or your browser’s site settings), then reload the page and press Record again. On an iPhone, check Settings > Safari > Microphone; on a computer, your system privacy settings for the microphone.',
        });
      } else if (failure === 'missing') {
        setMic({
          status: 'fail',
          message: 'No microphone was found.',
          hint: 'Connect a microphone (or use a device that has one), then press Record again.',
        });
      } else if (failure === 'busy') {
        setMic({
          status: 'fail',
          message: 'Your microphone could not be started.',
          hint: 'Close any other app or tab that is using it, then press Record again.',
        });
      } else {
        setMic({
          status: 'fail',
          message: 'We could not start your microphone.',
          hint: 'Reload the page and try again, or use a different browser.',
        });
      }
      return;
    }
    window.clearTimeout(waitTimer);
    if (micRunRef.current !== run || !mountedRef.current) {
      // The candidate pressed Record again or left while the prompt was open: release this microphone.
      stream.getTracks().forEach((track) => track.stop());
      return;
    }
    let recorder: MediaRecorder;
    try {
      const mimeType = pickRecordingMimeType();
      recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
    } catch {
      stream.getTracks().forEach((track) => track.stop());
      reportPlacementEvent({ type: 'recorder_unsupported', code: 'readiness_recorder' });
      setMic({
        status: 'fail',
        message: 'This browser cannot record audio.',
        hint: RECORDER_UNSUPPORTED_MESSAGE,
      });
      return;
    }

    const chunks: Blob[] = [];
    const meter = startLevelMeter(stream, setLevel);
    let timer = 0;
    const teardown = () => {
      window.clearTimeout(timer);
      meter.stop();
      stream.getTracks().forEach((track) => track.stop());
      micCleanupRef.current = null;
    };
    recorder.ondataavailable = (event) => {
      if (event.data.size > 0) chunks.push(event.data);
    };
    recorder.onstop = () => {
      const levels: LocalLevels = { measured: meter.measuring(), peak: meter.peak(), clipped: meter.clipped() };
      teardown();
      setRecording(false);
      const blob = new Blob(chunks, { type: recorder.mimeType || 'audio/webm' });
      if (blob.size === 0) {
        setMic({
          status: 'fail',
          message: 'Nothing was recorded.',
          hint: 'Check that the right microphone is selected and not muted, then record again.',
        });
        return;
      }
      void measureClip(blob, levels);
    };
    micCleanupRef.current = () => {
      recorder.onstop = null;
      if (recorder.state !== 'inactive') recorder.stop();
      teardown();
    };
    try {
      recorder.start();
    } catch {
      // Some browsers refuse to start a recorder (for example a stream that ended): release the microphone.
      recorder.onstop = null;
      teardown();
      setMic({
        status: 'fail',
        message: 'This browser could not start the recording.',
        hint: 'Reload the page and allow the microphone, or try a different browser.',
      });
      return;
    }
    setRecording(true);
    setMic({ status: 'running', message: 'Recording for 3 seconds. Say a sentence out loud.' });
    timer = window.setTimeout(() => {
      if (recorder.state !== 'inactive') recorder.stop();
    }, READINESS_CLIP_MS);
  };

  // ── Continue ──
  const checking = browser.status === 'running' || connection.status === 'running' || recording;
  const serverUnreachable = connection.status === 'fail';
  const settled = (result: CheckResult) => result.status === 'pass' || result.status === 'warn';
  const allClear = settled(browser) && settled(connection) && settled(audio) && settled(mic);
  // The first render is always the "checking" state, so this never differs between server and client.
  const recorderMissing = browser.status !== 'running' && !recordingSupported();

  const handleContinue = () => {
    // One summary event per readiness check: the worst of the four results, plus
    // how long the server took to answer.
    const results = [browser, connection, audio, mic];
    const outcome = results.some((result) => result.status === 'fail')
      ? 'fail'
      : results.every((result) => result.status === 'pass')
        ? 'pass'
        : 'warn';
    reportPlacementEvent({ type: 'readiness_result', code: outcome, value: connectionMs ?? undefined });
    onContinue();
  };

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">Check your device</h2>
        <p className="text-sm leading-relaxed text-muted">
          This takes about a minute and nothing here is scored. Warnings are fine: you can continue with them.
        </p>
      </div>

      {recorderMissing ? <RecorderUnsupportedNotice /> : null}

      <div className="space-y-3">
        <CheckRow icon={<Play className="h-4 w-4" />} title="Browser" result={browser} />

        <CheckRow icon={<Wifi className="h-4 w-4" />} title="Connection" result={connection}>
          {connection.status === 'fail' || connection.status === 'warn' ? (
            <button type="button" onClick={() => void runConnectionCheck()} className={SECONDARY_BUTTON}>
              <RotateCcw className="h-4 w-4" aria-hidden /> Check again
            </button>
          ) : null}
        </CheckRow>

        <CheckRow icon={<Headphones className="h-4 w-4" />} title="Sound" result={audio}>
          <div className="flex flex-col gap-2 sm:flex-row sm:flex-wrap">
            <button type="button" onClick={playClip} disabled={clip.state === 'loading' || clip.state === 'playing' || clip.state === 'error'} className={SECONDARY_BUTTON}>
              {clip.state === 'loading' || clip.state === 'playing' ? (
                <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
              ) : (
                <Play className="h-4 w-4" aria-hidden />
              )}
              {clip.state === 'loading' ? 'Preparing the clip…' : clip.state === 'playing' ? 'Playing…' : clip.state === 'ended' ? 'Play again' : 'Play sound-check clip'}
            </button>
            {clip.state === 'error' ? (
              <button type="button" onClick={clip.retry} className={SECONDARY_BUTTON}>
                <RotateCcw className="h-4 w-4" aria-hidden /> Try again
              </button>
            ) : null}
            {clip.state === 'ended' && heard === null ? (
              <>
                <button type="button" onClick={() => setHeard(true)} className={SECONDARY_BUTTON}>
                  Yes, I heard it
                </button>
                <button type="button" onClick={() => setHeard(false)} className={SECONDARY_BUTTON}>
                  No, I did not
                </button>
              </>
            ) : null}
          </div>
        </CheckRow>

        <CheckRow icon={<Mic className="h-4 w-4" />} title="Microphone" result={mic}>
          <div className="space-y-3">
            <button
              type="button"
              onClick={() => void recordClip()}
              disabled={recording || mic.status === 'running' || recorderMissing}
              className={SECONDARY_BUTTON}
            >
              {recording ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Mic className="h-4 w-4" aria-hidden />}
              {recording ? 'Recording…' : clipUrl ? 'Record again' : 'Record a 3 second clip'}
            </button>
            {recording ? <MicLevelBar level={level} /> : null}
            {clipUrl && !recording ? (
              // eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording
              <audio src={clipUrl} controls className="w-full" aria-label="Your microphone check recording" />
            ) : null}
          </div>
        </CheckRow>
      </div>

      {serverUnreachable ? (
        <p role="alert" className="text-sm text-danger-strong">
          The test needs a connection to our server. Fix the connection above, then continue.
        </p>
      ) : null}

      {!allClear && !serverUnreachable ? (
        <p className="rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy">
          Not everything is checked or working yet. Listening needs working sound and Speaking needs a working microphone.
          You can continue now and sort it out later: you will be asked to check again before each of those parts.
        </p>
      ) : null}

      <button
        type="button"
        onClick={handleContinue}
        disabled={checking || serverUnreachable}
        className={allClear ? PRIMARY_BUTTON : SECONDARY_BUTTON}
      >
        <ArrowRight className="h-4 w-4" aria-hidden />
        {allClear ? 'Continue' : 'Continue anyway'}
      </button>
    </section>
  );
}
