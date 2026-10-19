import Link from 'next/link';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { ArrowRight, CheckCircle2, Headphones, Loader2, Mic, Play, RotateCcw, Save, Volume2 } from 'lucide-react';
import type { PlacementHistoryItem } from '@/lib/api/placement';
import { MIC_HEARD_PEAK, PARTS, PRIMARY_BUTTON, SAVE_AND_EXIT_NOTE, SECONDARY_BUTTON, startLevelMeter } from './placement-shared';
import { useSoundCheckClip } from './placement-sound-check';

// ── Chrome ───────────────────────────────────────────────────────────

export function ProgressHeader({ part, completed, fraction }: { part: number; completed: number; fraction: number }) {
  const info = PARTS[part];
  const percent = Math.round(((Math.min(completed, PARTS.length) + fraction) / PARTS.length) * 100);
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
        <p className="text-sm font-semibold text-navy">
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
  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        {completed ? <CheckCircle2 className="h-8 w-8 text-success-strong" aria-hidden /> : null}
        {badge ? (
          <p className="inline-block rounded-full border border-border bg-background-light px-2.5 py-0.5 text-xs font-semibold uppercase tracking-wide text-navy">
            {badge}
          </p>
        ) : null}
        <h2 className="text-xl font-semibold text-navy">{heading}</h2>
        <p className="text-sm leading-relaxed text-muted">{text}</p>
      </div>
      {children}
      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}
      <div className="flex flex-col gap-3 sm:flex-row">
        <button type="button" onClick={onContinue} disabled={busy} className={PRIMARY_BUTTON}>
          {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
          {ctaLabel}
        </button>
        {onSaveAndExit ? (
          <button type="button" onClick={onSaveAndExit} disabled={busy} className={SECONDARY_BUTTON}>
            <Save className="h-4 w-4" aria-hidden /> Save &amp; exit
          </button>
        ) : null}
      </div>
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
          automatically. A response that is unusual or fails technically may be reviewed by a person.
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

export function AudioCheckCard({ onStart }: { onStart: () => void }) {
  const clip = useSoundCheckClip();
  const busy = clip.state === 'loading' || clip.state === 'playing';
  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">Part 3 of 5 — Listening</h2>
        <p className="text-sm leading-relaxed text-muted">
          The audio will start automatically after you begin. Questions are visible while you listen.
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

export function MicCheckCard({ onStart }: { onStart: () => void }) {
  const [state, setState] = useState<'idle' | 'checking' | 'ok' | 'silent' | 'denied'>('idle');
  const [level, setLevel] = useState(0);
  // Releases the microphone and the meter if the card unmounts mid-check.
  const cleanupRef = useRef<(() => void) | null>(null);
  useEffect(() => () => cleanupRef.current?.(), []);

  const check = async () => {
    setState('checking');
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      const meter = startLevelMeter(stream, setLevel);
      let timer = 0;
      const release = () => {
        window.clearTimeout(timer);
        meter.stop();
        stream.getTracks().forEach((track) => track.stop());
        cleanupRef.current = null;
      };
      timer = window.setTimeout(() => {
        const heard = meter.peak() > MIC_HEARD_PEAK;
        release();
        setState(heard ? 'ok' : 'silent');
      }, 4000);
      cleanupRef.current = release;
    } catch {
      setState('denied');
    }
  };

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">Part 4 of 5 — Speaking</h2>
        <p className="text-sm leading-relaxed text-muted">
          8 responses. You will see planning/response time for each task, and you can record each response up to two
          times.
        </p>
      </div>
      <div className="space-y-3 rounded-xl border border-border bg-background-light p-4">
        <p className="flex items-center gap-2 text-sm font-semibold text-navy">
          <Mic className="h-4 w-4 text-primary" aria-hidden /> Microphone check
        </p>
        <p className="text-sm text-muted">Tap the button, allow microphone access, then say a sentence out loud.</p>
        <button type="button" onClick={check} disabled={state === 'checking'} className={SECONDARY_BUTTON}>
          {state === 'checking' ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Mic className="h-4 w-4" aria-hidden />}
          {state === 'checking' ? 'Listening…' : 'Check microphone'}
        </button>
        {state === 'checking' ? (
          <div className="h-2 w-full overflow-hidden rounded-full bg-border" aria-hidden>
            <div className="h-full rounded-full bg-success transition-[width]" style={{ width: `${Math.min(100, level * 250)}%` }} />
          </div>
        ) : null}
        <p className="text-sm" role="status">
          {state === 'ok' ? <span className="text-success-strong">Your microphone is working.</span> : null}
          {state === 'silent' ? (
            <span className="text-warning-strong">
              We could not hear you. Check your microphone and try again — you can still continue.
            </span>
          ) : null}
          {state === 'denied' ? (
            <span className="text-danger-strong">
              Microphone access was blocked. Allow it in your browser settings to record your responses.
            </span>
          ) : null}
        </p>
      </div>
      <button type="button" onClick={onStart} disabled={state === 'checking'} className={PRIMARY_BUTTON}>
        <Play className="h-4 w-4" aria-hidden /> Start Speaking
      </button>
    </section>
  );
}
