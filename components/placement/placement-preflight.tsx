import Link from 'next/link';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { ArrowRight, CheckCircle2, Headphones, Loader2, Mic, Play, RotateCcw, Save, Volume2 } from 'lucide-react';
import { reportPlacementEvent, type PlacementHistoryItem } from '@/lib/api/placement';
import {
  MIC_CLIPPING_HINT,
  MIC_LISTEN_MS,
  MIC_PERMISSION_WAIT_MS,
  MIC_QUIET_HINT,
  MicLevelBar,
  MicPermissionSteps,
  RecorderUnsupportedNotice,
  classifyMicError,
  micFailureMessage,
  recordingSupported,
} from './placement-mic-ui';
import {
  MIC_HEARD_PEAK,
  PARTS,
  PRIMARY_BUTTON,
  SAVE_AND_EXIT_NOTE,
  SECONDARY_BUTTON,
  partEntryHeading,
  partTimeEstimate,
  startLevelMeter,
} from './placement-shared';
import { useSoundCheckClip } from './placement-sound-check';

// ── Chrome ───────────────────────────────────────────────────────────

export function ProgressHeader({ part, completed, fraction }: { part: number; completed: number; fraction: number }) {
  const info = PARTS[part];
  const percent = Math.round(((Math.min(completed, PARTS.length) + fraction) / PARTS.length) * 100);
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
        {/* data-placement-heading: where the runner moves keyboard focus when a screen has no heading of its own. */}
        <p data-placement-heading className="text-sm font-semibold text-navy">
          Part {part + 1} of {PARTS.length} — {info.name}
        </p>
        <p className="text-xs text-muted">
          {completed} of {PARTS.length} parts complete
        </p>
      </div>
      <div
        className="h-1.5 w-full overflow-hidden rounded-full bg-border"
        role="progressbar"
        aria-label="Placement test progress"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={percent}
      >
        <div className="h-full rounded-full bg-primary transition-[width] duration-500" style={{ width: `${percent}%` }} />
      </div>
      <ol className="hidden flex-wrap gap-x-4 gap-y-1 text-xs text-muted sm:flex">
        {PARTS.map((item, index) => (
          <li key={item.key} className={`flex items-center gap-1 ${index === part ? 'font-semibold text-navy' : ''}`}>
            {index < completed ? (
              <CheckCircle2 className="h-3.5 w-3.5 text-success-strong" aria-hidden />
            ) : (
              <span className="inline-block h-3.5 w-3.5 rounded-full border border-border" aria-hidden />
            )}
            {item.name}
            {index < completed ? <span className="sr-only"> (complete)</span> : null}
          </li>
        ))}
      </ol>
    </div>
  );
}

/**
 * A screen between parts. `onSaveAndExit` adds the secondary "Save & exit"
 * button; pass it only on transitions, never while an item is in progress.
 */
export function TransitionCard({
  heading,
  text,
  ctaLabel,
  onContinue,
  completed = false,
  busy = false,
  error = null,
  badge,
  onSaveAndExit,
  children,
}: {
  heading: string;
  text: string;
  ctaLabel: string;
  onContinue: () => void;
  completed?: boolean;
  busy?: boolean;
  error?: string | null;
  /** Small label above the heading, for example "Core checkpoint". */
  badge?: string;
  onSaveAndExit?: () => void;
  children?: ReactNode;
}) {
  // Accessibility (spec R-01, "Continue to Speaking"): the card is a named region, the Continue control keeps its
  // name and its place in the tab order while a request is in flight (a `disabled` button drops out of the tab
  // order and throws keyboard focus to the page, with no explanation), and the wait is announced.
  const headingId = useId();
  const descriptionId = useId();
  const busyId = useId();
  return (
    <section aria-labelledby={headingId} aria-busy={busy || undefined} className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        {completed ? <CheckCircle2 className="h-8 w-8 text-success-strong" aria-hidden /> : null}
        {badge ? (
          <p className="inline-block rounded-full border border-border bg-background-light px-2.5 py-0.5 text-xs font-semibold uppercase tracking-wide text-navy">
            {badge}
          </p>
        ) : null}
        <h2 id={headingId} className="text-xl font-semibold text-navy">
          {heading}
        </h2>
        <p id={descriptionId} className="text-sm leading-relaxed text-muted">
          {text}
        </p>
      </div>
      {children}
      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}
      <div className="flex flex-col gap-3 sm:flex-row">
        <button
          type="button"
          onClick={busy ? undefined : onContinue}
          aria-disabled={busy || undefined}
          aria-describedby={busy ? `${descriptionId} ${busyId}` : descriptionId}
          className={busy ? `${PRIMARY_BUTTON} opacity-60` : PRIMARY_BUTTON}
        >
          {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
          {ctaLabel}
        </button>
        {onSaveAndExit ? (
          <button
            type="button"
            onClick={busy ? undefined : onSaveAndExit}
            aria-disabled={busy || undefined}
            className={busy ? `${SECONDARY_BUTTON} opacity-60` : SECONDARY_BUTTON}
          >
            <Save className="h-4 w-4" aria-hidden /> Save &amp; exit
          </button>
        ) : null}
      </div>
      {busy ? (
        <p id={busyId} role="status" className="sr-only">
          Please wait, this is taking a moment.
        </p>
      ) : null}
      {onSaveAndExit ? <p className="text-xs text-muted">{SAVE_AND_EXIT_NOTE}</p> : null}
    </section>
  );
}

// ── Overview ─────────────────────────────────────────────────────────

function latestAttemptLabel(status: string | undefined): string {
  if (status === 'completed') return 'latest complete';
  if (status === 'processing') return 'latest being assessed';
  return 'latest partial';
}

export function OverviewCard({
  history,
  extraTimePercent,
  goalSummary,
  onChangeGoal,
  onStart,
}: {
  history: PlacementHistoryItem[];
  extraTimePercent: number | null;
  /** For example "IELTS · 7.0 overall". */
  goalSummary: string;
  onChangeGoal: () => void;
  onStart: () => void;
}) {
  const latest = history[0];
  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">Free General English Placement Test</h2>
        <p className="text-sm leading-relaxed text-muted">
          An Indicative CEFR Placement Estimate from Pre-A1 to C2 across Reading, Listening, Speaking and Writing,
          with a grammar and vocabulary diagnostic. Suitable for General English, IELTS, TOEFL, PTE and OET learners.
        </p>
      </div>

      <div className="flex flex-col gap-2 rounded-xl border border-border bg-background-light px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
        <p className="text-sm text-navy">
          Your target: <span className="font-semibold">{goalSummary}</span>
          <span className="block text-xs text-muted">Your target only changes the guidance in your result, never the questions or your level.</span>
        </p>
        <button type="button" onClick={onChangeGoal} className={SECONDARY_BUTTON}>
          Change target
        </button>
      </div>

      <ol className="divide-y divide-border overflow-hidden rounded-xl border border-border">
        {PARTS.map((part, index) => (
          <li key={part.key} className="flex flex-col gap-1 px-4 py-3 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <p className="text-sm font-semibold text-navy">
                Part {index + 1} of {PARTS.length} — {part.name}
              </p>
              <p className="text-xs text-muted">{part.measures}</p>
            </div>
            <p className="text-xs text-muted sm:text-right">
              {part.count} · {part.time}
            </p>
          </li>
        ))}
      </ol>

      <div className="space-y-2 text-sm leading-relaxed text-navy">
        <p>
          Total time: about 60–85 minutes. The test is adaptive, so the exact number of questions varies. You can take a
          short break between parts.
        </p>
        <p>
          Your progress is saved on our servers after every answer. You can leave between parts and continue later from any
          device with the same account. A question or recording that is in progress must be finished first.
        </p>
      </div>

      {extraTimePercent != null && extraTimePercent > 0 ? (
        <p className="rounded-xl border border-border bg-background-light px-4 py-3 text-sm text-navy">
          Extra time has been approved for your account (+{extraTimePercent}% on timed sections).
        </p>
      ) : null}

      <ul className="grid gap-2 text-sm text-muted sm:grid-cols-2">
        <li className="flex items-start gap-2">
          <Headphones className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden /> Headphones or speakers for Listening
        </li>
        <li className="flex items-start gap-2">
          <Mic className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden /> A working microphone for Speaking
        </li>
        <li className="flex items-start gap-2">
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden /> Reading and Listening answers are
          scored automatically
        </li>
        <li className="flex items-start gap-2">
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden /> Speaking and Writing are assessed
          automatically. If a response is blank or cannot be heard, that part shows as not assessed and you can take it again.
        </li>
      </ul>

      <p className="text-xs text-muted">
        Next you will check your device (about a minute) and try a short practice example. Nothing in them is scored.
      </p>

      <button type="button" onClick={onStart} className={PRIMARY_BUTTON}>
        <ArrowRight className="h-4 w-4" aria-hidden />
        Check my device and start
      </button>

      {latest ? (
        <p className="text-xs text-muted">
          You have{' '}
          <Link href="/placement-test/history" className="text-primary underline">
            {history.length} previous result{history.length === 1 ? '' : 's'}
          </Link>{' '}
          saved on your profile ({latestAttemptLabel(latest.status)}). Starting a new test creates a fresh attempt and your
          history keeps every attempt.
        </p>
      ) : null}
    </section>
  );
}

// ── Audio / microphone checks ────────────────────────────────────────

// One element reused for every Listening unit. iOS Safari unlocks autoplay
// per media element, so priming this element inside the Start Listening tap
// lets every later unit auto-play without another gesture.
export let sharedListeningAudio: HTMLAudioElement | null = null;
export const SILENT_WAV = 'data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQAAAAA=';

export function getListeningAudio(): HTMLAudioElement {
  sharedListeningAudio ??= new Audio();
  return sharedListeningAudio;
}

export function primePlacementAudio() {
  if (typeof Audio === 'undefined') return;
  const element = getListeningAudio();
  element.src = SILENT_WAV;
  element.play().catch(() => undefined);
}

export function AudioCheckCard({ onStart, heading }: { onStart: () => void; heading?: string }) {
  const clip = useSoundCheckClip();
  const busy = clip.state === 'loading' || clip.state === 'playing';
  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">{heading ?? partEntryHeading('LSN')}</h2>
        <p className="text-sm leading-relaxed text-muted">
          Approx. {partTimeEstimate('LSN')}. The audio starts by itself after you begin (if your browser stops it, one Start
          button appears). Questions are visible while you listen and open for answers as soon as the audio starts.
        </p>
      </div>
      <div className="space-y-3 rounded-xl border border-border bg-background-light p-4">
        <p className="flex items-center gap-2 text-sm font-semibold text-navy">
          <Headphones className="h-4 w-4 text-primary" aria-hidden /> Audio check
        </p>
        <p className="text-sm text-muted">
          Put on headphones if you have them, then play the sample and adjust your volume until it is comfortable.
        </p>
        <button type="button" onClick={clip.play} disabled={busy || clip.state === 'error'} className={SECONDARY_BUTTON}>
          {clip.state === 'loading' || clip.state === 'playing' ? (
            <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
          ) : (
            <Volume2 className="h-4 w-4" aria-hidden />
          )}
          {clip.state === 'loading' ? 'Preparing the sample…' : clip.state === 'playing' ? 'Playing…' : clip.state === 'ended' ? 'Play sample again' : 'Play sample'}
        </button>
        <p className="text-sm" role="status">
          {clip.state === 'ended' ? (
            <span className="text-navy">Could you hear it? If not, raise your volume or check your headphones, then play it again.</span>
          ) : null}
          {clip.state === 'error' ? (
            <span className="text-warning-strong">
              We could not play the sample on this device. You can still continue, but please check your sound.{' '}
              <button type="button" onClick={clip.retry} className="inline-flex items-center gap-1 font-semibold underline">
                <RotateCcw className="h-3.5 w-3.5" aria-hidden /> Try again
              </button>
            </span>
          ) : null}
        </p>
        <p className="text-xs text-muted">
          Each recording can be played a limited number of times; the audio card shows how many plays you have left. A
          replay never lowers your result.
        </p>
      </div>
      <button type="button" onClick={onStart} className={PRIMARY_BUTTON}>
        <Play className="h-4 w-4" aria-hidden /> Start Listening
      </button>
    </section>
  );
}

/**
 * `requesting`: the browser's permission prompt is open (or the microphone is opening); `waiting`: it has been open
 * longer than MIC_PERMISSION_WAIT_MS with no answer; `listening`: the microphone is open and the level is measured
 * for MIC_LISTEN_MS; `lost`: the microphone went away during the check. Every state has a way forward.
 */
type MicCheckState =
  | 'idle'
  | 'requesting'
  | 'waiting'
  | 'listening'
  | 'ok'
  | 'silent'
  | 'loud'
  | 'denied'
  | 'missing'
  | 'busy'
  | 'failed'
  | 'lost';

/** The states in which the candidate cannot rely on the microphone yet: Skip is offered here. */
const MIC_PROBLEM_STATES: ReadonlySet<MicCheckState> = new Set<MicCheckState>([
  'waiting',
  'silent',
  'denied',
  'missing',
  'busy',
  'failed',
  'lost',
]);

/**
 * The Speaking microphone check. It can never trap the candidate (Free Placement Test brief, S-01 step 2 / S-02): an
 * unanswered permission prompt becomes an explained "waiting" state after MIC_PERMISSION_WAIT_MS with Try again, the
 * check itself ends after MIC_LISTEN_MS, "Start Speaking" is never disabled, and `onSkip` (when the test runner
 * passes it) offers "Skip Speaking and continue to Writing" whenever the microphone is denied, missing, silent or
 * lost.
 */
export function MicCheckCard({ onStart, onSkip, heading }: { onStart: () => void; onSkip?: () => void; heading?: string }) {
  const [state, setState] = useState<MicCheckState>('idle');
  const [level, setLevel] = useState(0);
  const [deviceLabel, setDeviceLabel] = useState<string | null>(null);
  // Releases the microphone and the meter if the card unmounts mid-check or a new check supersedes this one.
  const cleanupRef = useRef<(() => void) | null>(null);
  // Which check is current: an older check's late answer (a prompt answered after Try again) is ignored and its
  // microphone released, so two checks can never leave a stream open.
  const runRef = useRef(0);
  const unmountedRef = useRef(false);
  useEffect(() => {
    unmountedRef.current = false;
    return () => {
      unmountedRef.current = true;
      runRef.current += 1;
      cleanupRef.current?.();
    };
  }, []);
  // Only rendered after the client has loaded, so reading the browser here is safe.
  const supported = recordingSupported();

  const check = async () => {
    if (!recordingSupported()) {
      reportPlacementEvent({ type: 'recorder_unsupported', code: 'speaking_check' });
      return;
    }
    const run = runRef.current + 1;
    runRef.current = run;
    cleanupRef.current?.();
    setLevel(0);
    setDeviceLabel(null);
    setState('requesting');
    const waitTimer = window.setTimeout(() => {
      if (runRef.current !== run || unmountedRef.current) return;
      reportPlacementEvent({ type: 'slow_request', code: 'speaking_mic_wait', value: MIC_PERMISSION_WAIT_MS });
      setState('waiting');
    }, MIC_PERMISSION_WAIT_MS);

    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch (error) {
      window.clearTimeout(waitTimer);
      if (runRef.current !== run || unmountedRef.current) return;
      const failure = classifyMicError(error);
      if (failure === 'denied') {
        reportPlacementEvent({ type: 'mic_denied', code: 'speaking_check' });
        setState('denied');
      } else {
        setState(failure === 'missing' ? 'missing' : failure === 'busy' ? 'busy' : 'failed');
      }
      return;
    }
    window.clearTimeout(waitTimer);
    if (runRef.current !== run || unmountedRef.current) {
      // The candidate retried or left while the prompt was open: this stream is nobody's, so release it.
      stream.getTracks().forEach((track) => track.stop());
      return;
    }

    setState('listening');
    const track = stream.getAudioTracks()[0];
    setDeviceLabel(track && track.label ? track.label : null);
    const meter = startLevelMeter(stream, setLevel);
    let timer = 0;
    const release = () => {
      window.clearTimeout(timer);
      if (track) track.onended = null;
      meter.stop();
      stream.getTracks().forEach((item) => item.stop());
      cleanupRef.current = null;
    };
    // A device unplugged or a permission removed during the check ends the track: say so, never keep "Listening".
    if (track) {
      track.onended = () => {
        if (runRef.current !== run || unmountedRef.current) return;
        release();
        setState('lost');
      };
    }
    timer = window.setTimeout(() => {
      // Judged on this device's own level reading, before anything is sent anywhere.
      const measuring = meter.measuring();
      const peak = meter.peak();
      const clipped = meter.clipped();
      release();
      if (runRef.current !== run || unmountedRef.current) return;
      if (!measuring) {
        setState('ok');
      } else if (clipped) {
        reportPlacementEvent({ type: 'mic_clipping', code: 'speaking_check', value: peak * 100 });
        setState('loud');
      } else if (peak <= MIC_HEARD_PEAK) {
        reportPlacementEvent({ type: 'mic_quiet', code: 'speaking_check', value: peak * 100 });
        setState('silent');
      } else {
        setState('ok');
      }
    }, MIC_LISTEN_MS);
    cleanupRef.current = release;
  };

  // Disabled only while a check is actually in progress, and every such state ends on its own (the permission
  // wait turns into `waiting` after MIC_PERMISSION_WAIT_MS, the listening window after MIC_LISTEN_MS).
  const checkInProgress = state === 'requesting' || state === 'listening';
  const showSkip = Boolean(onSkip) && (!supported || MIC_PROBLEM_STATES.has(state));
  const checkLabel =
    state === 'requesting'
      ? 'Waiting for permission…'
      : state === 'listening'
        ? 'Listening…'
        : state === 'idle'
          ? 'Check microphone'
          : state === 'waiting' || state === 'denied' || state === 'missing' || state === 'busy' || state === 'failed' || state === 'lost'
            ? 'Try again'
            : 'Check again';

  return (
    <section aria-label="Microphone check" className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">{heading ?? partEntryHeading('SPK')}</h2>
        <p className="text-sm leading-relaxed text-muted">
          Approx. {partTimeEstimate('SPK')}. 8 responses. You will see planning/response time for each task, and you can
          record each response up to two times.
        </p>
      </div>
      {supported ? null : <RecorderUnsupportedNotice />}
      <div className="space-y-3 rounded-xl border border-border bg-background-light p-4">
        <p className="flex items-center gap-2 text-sm font-semibold text-navy">
          <Mic className="h-4 w-4 text-primary" aria-hidden /> Microphone check
        </p>
        <p className="text-sm text-muted">Tap the button, allow microphone access, then say a sentence out loud.</p>
        <button type="button" onClick={check} disabled={checkInProgress || !supported} className={SECONDARY_BUTTON}>
          {checkInProgress ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Mic className="h-4 w-4" aria-hidden />}
          {checkLabel}
        </button>
        {state === 'listening' ? <MicLevelBar level={level} /> : null}
        <p className="text-sm" role="status">
          {state === 'requesting' ? (
            <span className="text-navy">Choose Allow if your browser asks to use the microphone.</span>
          ) : null}
          {state === 'listening' ? (
            <span className="text-navy">
              Say a sentence out loud.{deviceLabel ? ` Using: ${deviceLabel}.` : ''}
            </span>
          ) : null}
          {state === 'waiting' ? (
            <span className="text-warning-strong">
              We are still waiting for your browser to allow the microphone. Look for a permission request (usually beside the
              address bar) and choose Allow, or press Try again. If nothing appears, check your browser and device settings
              for this site. You can also continue anyway and set the microphone up in the Speaking tasks, or skip Speaking.
            </span>
          ) : null}
          {state === 'ok' ? (
            <span className="text-success-strong">
              Your microphone is working.{deviceLabel ? ` Using: ${deviceLabel}.` : ''}
            </span>
          ) : null}
          {state === 'silent' ? (
            <span className="text-warning-strong">
              We could not hear you. Check that your microphone is not muted. {MIC_QUIET_HINT} You can still continue.
            </span>
          ) : null}
          {state === 'loud' ? (
            <span className="text-warning-strong">
              Your microphone works, but the sound was too loud or distorted. {MIC_CLIPPING_HINT} You can still continue.
            </span>
          ) : null}
          {state === 'lost' ? (
            <span className="text-danger-strong">
              Your microphone stopped working during the check. It may have been unplugged, or its permission removed.
              Reconnect it and press Try again.
            </span>
          ) : null}
          {state === 'missing' || state === 'busy' || state === 'failed' ? (
            <span className="text-danger-strong">
              {micFailureMessage(state === 'missing' ? 'missing' : state === 'busy' ? 'busy' : 'unknown')}
            </span>
          ) : null}
        </p>
        {state === 'denied' ? <MicPermissionSteps /> : null}
      </div>
      <div className="flex flex-col gap-3 sm:flex-row">
        <button type="button" onClick={onStart} className={PRIMARY_BUTTON}>
          <Play className="h-4 w-4" aria-hidden /> Start Speaking
        </button>
        {showSkip ? (
          <button type="button" onClick={onSkip} className={SECONDARY_BUTTON}>
            <ArrowRight className="h-4 w-4" aria-hidden /> Skip Speaking and continue to Writing
          </button>
        ) : null}
      </div>
      {MIC_PROBLEM_STATES.has(state) || !supported ? (
        <p className="text-xs text-muted">
          You can still start Speaking: each task asks for the microphone again.
          {showSkip ? ' Skipping leaves your Speaking responses unfinished; you can still complete Writing.' : ''}
        </p>
      ) : null}
    </section>
  );
}
