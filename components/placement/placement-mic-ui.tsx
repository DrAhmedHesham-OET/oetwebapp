import { useEffect, useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { MIC_HEARD_PEAK } from './placement-shared';

/**
 * Shared microphone pieces: the capability test, the plain-language messages for
 * each way the microphone can fail, and the level bar (with a text alternative
 * for screen readers). Used by the readiness check, the Speaking microphone
 * check, the Speaking stage and the tutorial.
 */

/** Shown wherever the browser cannot record: readiness, the Speaking check and Speaking itself. */
export const RECORDER_UNSUPPORTED_MESSAGE =
  'This browser cannot record audio, so the Speaking part - and therefore the full profile - cannot be completed here. You can still do Language Systems, Reading and Listening for a foundation profile, or switch to a current Chrome, Edge, Firefox or Safari.';

/** Recovery text for a microphone that records but is too quiet. */
export const MIC_QUIET_HINT = 'Speak a little louder or move closer to the microphone, then record again.';

/** Recovery text for a recording that is too loud or distorted. */
export const MIC_CLIPPING_HINT = 'Move back from the microphone or lower the input volume, then record again.';

/** How long the browser's microphone permission prompt may stay unanswered before the candidate is told what to
 *  do (retry, continue or skip) instead of waiting. A prompt answered later is still honoured. */
export const MIC_PERMISSION_WAIT_MS = 8_000;

/** How long the Speaking microphone check listens once the microphone is open. */
export const MIC_LISTEN_MS = 4_000;

/** Stops every track of a stream. Safe on null and on a stream that already ended. */
export function stopStream(stream: MediaStream | null | undefined): void {
  stream?.getTracks().forEach((track) => track.stop());
}

/** True when this browser can capture and record audio at all. Optimistic on the
 *  server, where nothing can be known and nothing is rendered that depends on it. */
export function recordingSupported(): boolean {
  if (typeof window === 'undefined') return true;
  return (
    typeof MediaRecorder !== 'undefined' &&
    typeof navigator !== 'undefined' &&
    Boolean(navigator.mediaDevices) &&
    typeof navigator.mediaDevices.getUserMedia === 'function'
  );
}

export type MicFailure = 'denied' | 'missing' | 'busy' | 'unknown';

/** Sorts a getUserMedia rejection into the case the candidate can act on. */
export function classifyMicError(error: unknown): MicFailure {
  const name = error instanceof DOMException ? error.name : error instanceof Error ? error.name : '';
  if (name === 'NotAllowedError' || name === 'SecurityError' || name === 'PermissionDeniedError') return 'denied';
  if (name === 'NotFoundError' || name === 'DevicesNotFoundError' || name === 'OverconstrainedError') return 'missing';
  if (name === 'NotReadableError' || name === 'TrackStartError' || name === 'AbortError') return 'busy';
  return 'unknown';
}

/** The numbered recovery steps for a blocked microphone. */
export function MicPermissionSteps({ className = '' }: { className?: string }) {
  return (
    <div role="alert" className={`space-y-1.5 rounded-xl border border-warning/40 bg-warning/10 px-4 py-3 text-sm text-navy ${className}`}>
      <p className="font-semibold">Microphone access was blocked. To allow it:</p>
      <ol className="list-decimal space-y-0.5 ps-5 text-xs text-muted">
        <li>Click the lock or site-settings icon beside the page address.</li>
        <li>Set Microphone to Allow for this site.</li>
        <li>
          Reload the page, then try again. If it is still blocked, check your device&apos;s privacy settings for the
          microphone (on an iPhone: Settings &gt; Safari &gt; Microphone).
        </li>
      </ol>
    </div>
  );
}

/** One plain sentence for each non-permission microphone failure. */
export function micFailureMessage(failure: MicFailure): string {
  switch (failure) {
    case 'missing':
      return 'No microphone was found. Connect one (or switch to a device that has one), then try again.';
    case 'busy':
      return 'Your microphone could not be started. Close any other app or tab that is using it, then try again.';
    default:
      return 'We could not start your microphone. Reload the page and try again, or use a different browser.';
  }
}

/** The "this browser cannot record" warning, unmissable where it is shown. */
export function RecorderUnsupportedNotice({ className = '' }: { className?: string }) {
  return (
    <div role="alert" className={`flex items-start gap-3 rounded-xl border border-warning/50 bg-warning/10 px-4 py-3 text-sm font-medium text-navy ${className}`}>
      <AlertTriangle className="mt-0.5 h-5 w-5 shrink-0 text-warning-strong" aria-hidden />
      <p>{RECORDER_UNSUPPORTED_MESSAGE}</p>
    </div>
  );
}

// ── Level bar ────────────────────────────────────────────────────────

/** From here up the input is close to full scale. */
const LOUD_LEVEL = 0.9;
/** A new level category is announced only once it has held this long. */
const ANNOUNCE_AFTER_MS = 1_200;

type LevelCategory = 'quiet' | 'good' | 'loud';

function levelCategory(level: number): LevelCategory {
  if (level >= LOUD_LEVEL) return 'loud';
  return level > MIC_HEARD_PEAK ? 'good' : 'quiet';
}

/**
 * The live input level as a bar. The bar itself is decorative; a visually hidden
 * polite status carries the same information as words ("quiet", "good", "loud")
 * and changes only after a category has held for a moment, so a screen reader
 * hears a few short updates, not one per frame.
 */
export function MicLevelBar({ level }: { level: number }) {
  const category = levelCategory(level);
  const [announced, setAnnounced] = useState<LevelCategory | null>(null);

  useEffect(() => {
    const handle = window.setTimeout(() => setAnnounced(category), ANNOUNCE_AFTER_MS);
    return () => window.clearTimeout(handle);
  }, [category]);

  return (
    <div>
      <div className="h-2 w-full overflow-hidden rounded-full bg-border" aria-hidden>
        <div
          className={`h-full rounded-full transition-[width] ${category === 'loud' ? 'bg-warning' : 'bg-success'}`}
          style={{ width: `${Math.min(100, level * 250)}%` }}
        />
      </div>
      <p role="status" className="sr-only">
        {announced ? `Microphone level: ${announced}` : ''}
      </p>
    </div>
  );
}
