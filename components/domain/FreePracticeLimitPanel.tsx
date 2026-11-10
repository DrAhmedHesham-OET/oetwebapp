'use client';

import { useEffect, useRef, useState } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { Sparkles } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { analytics } from '@/lib/analytics';

/**
 * The Free Practice Campaign's one candidate-facing refusal (owner brief of 11 Nov 2026, section 03). Every Listening, Reading,
 * Writing and Speaking start point shows THIS state, never the generic "Subscription required" panel: a title, the true return
 * date and time in the candidate's own time zone, a live HH:MM:SS countdown, a prominent packages button and a way back.
 * It never shows a credit count, a cost, a balance or a progress meter.
 */

/** The refusal's error code (HTTP 402). */
export const FREE_PRACTICE_LIMIT_CODE = 'free_practice_limit';
// Identical to FreePracticeLimit.Title on the server: the refusal message starts with it, which is how a message is recognised.
export const FREE_PRACTICE_LIMIT_TITLE = 'Keep your momentum going';
/** The verified Subscription & Packages route. */
export const FREE_PRACTICE_PACKAGES_HREF = '/subscriptions';

const PRACTICE_MODULE_ROOTS = ['/listening', '/reading', '/writing', '/speaking'];

/**
 * The return time of the latest free-practice refusal. The error reader records it right before the caller stores the message and
 * shows the state, so the state can count down without every caller passing the error object. The countdown is the SERVER's
 * remaining time (returnAt - serverNow) ticked by the monotonic clock, so a wrong device clock cannot change it; only the
 * displayed local date and time use the device time zone.
 */
interface FreePracticeLimitInfo {
  remainingMs: number;
  receivedAt: number;
  returnAtMs: number;
  /** Free practice is not used up, but what is left does not cover this activity. */
  partial: boolean;
}

let latestFreePracticeLimit: FreePracticeLimitInfo | null = null;

function monotonicNow(): number {
  return typeof performance !== 'undefined' ? performance.now() : 0;
}

export function recordFreePracticeLimit(err: { fieldErrors?: Array<{ field?: string; message?: string }> }): void {
  const find = (field: string) => err.fieldErrors?.find((entry) => entry.field === field)?.message;
  const returnAtMs = Date.parse(find('returnAt') ?? '');
  const serverNowMs = Date.parse(find('serverNow') ?? '');
  latestFreePracticeLimit = Number.isFinite(returnAtMs) && Number.isFinite(serverNowMs)
    ? { remainingMs: Math.max(0, returnAtMs - serverNowMs), receivedAt: monotonicNow(), returnAtMs, partial: find('partial') === 'true' }
    : null;
}

/** "03:12:00": the time left as HH:MM:SS, rounded up to the second. */
export function formatCountdown(ms: number): string {
  const seconds = Math.max(0, Math.ceil(ms / 1000));
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${pad(Math.floor(seconds / 3600))}:${pad(Math.floor((seconds % 3600) / 60))}:${pad(seconds % 60)}`;
}

/** True for the message of a free-practice refusal. */
export function isFreePracticeLimitMessage(message: string | null | undefined): boolean {
  return typeof message === 'string' && message.startsWith(FREE_PRACTICE_LIMIT_TITLE);
}

const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/**
 * Fallback for a client that surfaced only the message text and dropped the error's fields: the server sentence ends with the
 * return time in UTC ("... on 15 November 2026 at 17:12 UTC."), which is read back into a real instant. The countdown then
 * runs from this device's clock, which is the best a client can do without the server's own timestamps.
 */
function returnFromMessage(message: string): FreePracticeLimitInfo | null {
  const match = /returns on (\d{1,2}) ([A-Za-z]+) (\d{4}) at (\d{2}):(\d{2}) UTC/.exec(message);
  if (!match) return null;
  const month = MONTHS.indexOf(match[2].toLowerCase());
  if (month < 0) return null;
  const returnAtMs = Date.UTC(Number(match[3]), month, Number(match[1]), Number(match[4]), Number(match[5]));
  return {
    remainingMs: Math.max(0, returnAtMs - Date.now()),
    receivedAt: monotonicNow(),
    returnAtMs,
    partial: message.includes('shorter activity'),
  };
}

interface CountdownState {
  remainingMs: number | null;
  returnAtMs: number | null;
  partial: boolean;
}

function useFreePracticeCountdown(active: boolean, message: string): CountdownState {
  const [state, setState] = useState<CountdownState>({ remainingMs: null, returnAtMs: null, partial: false });

  useEffect(() => {
    if (!active) return;
    // The recorded server timestamps win; if they do not belong to this message (a stale record), the message's own time is used.
    const recorded = latestFreePracticeLimit;
    const parsed = returnFromMessage(message);
    const info = recorded && (!parsed || Math.abs(recorded.returnAtMs - parsed.returnAtMs) <= 60_000) ? recorded : (parsed ?? recorded);
    if (!info) {
      setState({ remainingMs: null, returnAtMs: null, partial: false });
      return;
    }
    const tick = () =>
      setState({
        remainingMs: Math.max(0, info.remainingMs - (monotonicNow() - info.receivedAt)),
        returnAtMs: info.returnAtMs,
        partial: info.partial,
      });
    tick();
    const timer = window.setInterval(tick, 1000);
    return () => window.clearInterval(timer);
  }, [active, message]);

  return state;
}

function localDate(ms: number): string {
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'long' }).format(new Date(ms));
}

function localTime(ms: number): string {
  return new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' }).format(new Date(ms));
}

/** The body shared by the modal and the inline panel: sentence, live countdown and the two buttons. */
export function FreePracticeLimitBody({
  message,
  surface,
  onBack,
}: {
  message: string;
  surface: 'modal' | 'inline';
  onBack: () => void;
}) {
  const router = useRouter();
  const { remainingMs, returnAtMs, partial } = useFreePracticeCountdown(true, message);
  const shown = useRef<string | null>(null);

  // One impression per displayed refusal (the package button's reach, measured in aggregate on the admin page).
  useEffect(() => {
    if (shown.current === message) return;
    shown.current = message;
    analytics.track('free_practice_cta_impression', { surface, partial });
  }, [message, surface, partial]);

  // The date and time are the candidate's own (device time zone); the countdown is the server's remaining time.
  const when = returnAtMs !== null ? ` Your free practice returns on ${localDate(returnAtMs)} at ${localTime(returnAtMs)}.` : '';
  const sentence = returnAtMs !== null
    ? `${partial
        ? 'This activity needs more free practice than is left for today, but you can still start a shorter activity now.'
        : "You've reached today's free practice limit."}${when}`
    : message.slice(FREE_PRACTICE_LIMIT_TITLE.length).replace(/^\.\s*/, '');

  const explore = () => {
    analytics.track('free_practice_cta_click', { surface, partial });
    void analytics.flush();
    router.push(FREE_PRACTICE_PACKAGES_HREF);
  };

  return (
    <div className="space-y-4">
      <p className="text-sm leading-6 text-muted">{sentence}</p>
      {remainingMs !== null ? (
        <p className="text-sm font-semibold text-navy" role="timer" aria-live="off">
          {remainingMs > 0
            ? `Free practice resumes in: ${formatCountdown(remainingMs)}`
            : 'Free practice is available again. You can start a new practice now.'}
        </p>
      ) : null}
      <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
        <Button variant="outline" onClick={onBack} className="w-full sm:w-auto">
          Back to Practice
        </Button>
        <Button onClick={explore} className="w-full sm:w-auto">
          Continue Practising - Explore Packages
        </Button>
      </div>
    </div>
  );
}

/**
 * "Back to Practice": leave a module page that cannot continue for the module's own practice page. A modal (which has an
 * `onClose`) closes and stays when the learner is already on that page; an inline state with nowhere nearer goes to the learner home.
 */
export function useBackToPractice(onClose?: () => void): () => void {
  const router = useRouter();
  const pathname = usePathname();
  return () => {
    onClose?.();
    const moduleRoot = `/${(pathname ?? '').split('/').filter(Boolean)[0] ?? ''}`;
    if (!pathname || !PRACTICE_MODULE_ROOTS.includes(moduleRoot)) return;
    if (pathname !== moduleRoot) router.push(moduleRoot);
    else if (!onClose) router.push('/');
  };
}

/** The inline state for pages that render a refusal in place (Listening and Reading paper, exam and list pages). */
export function FreePracticeLimitPanel({ message, className }: { message: string; className?: string }) {
  const back = useBackToPractice();
  return (
    <section
      aria-labelledby="free-practice-limit-title"
      className={
        'mx-auto flex max-w-md flex-col gap-3 rounded-2xl border border-primary/20 bg-primary/5 p-5 text-left shadow-sm ' +
        (className ?? '')
      }
    >
      <div className="flex items-center gap-2">
        <Sparkles className="h-5 w-5 shrink-0 text-primary" aria-hidden />
        <h3 id="free-practice-limit-title" className="text-base font-semibold text-navy">
          {FREE_PRACTICE_LIMIT_TITLE}
        </h3>
      </div>
      <FreePracticeLimitBody message={message} surface="inline" onBack={back} />
    </section>
  );
}
