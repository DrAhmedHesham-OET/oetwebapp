'use client';

import { useEffect, useId, useRef, useState } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { ArrowRight, CalendarClock, Clock, Gift } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { analytics } from '@/lib/analytics';
import { cn } from '@/lib/utils';

/**
 * The Free Practice Campaign's one candidate-facing refusal. Every Listening, Reading, Writing and Speaking start point shows THIS
 * state, never the generic "Subscription required" panel. Owner-approved card (11 Nov 2026, "Final UI and Logic Updates"): a gold
 * "Free Practice Limit Reached" badge on a strong purple card, the title, the true return date and time in the candidate's own time
 * zone, a live countdown beneath it (HH:MM:SS under a day, "6 days 23:59:59" from a day up, never "167:59:59"), a prominent packages
 * button and a way back. The wording follows the allowance window the administrator chose (today, this week or this month; 5 Dec 2026).
 * It never shows a credit count, a cost, a balance, a deduction or a progress meter.
 */

/** The refusal's error code (HTTP 402). */
export const FREE_PRACTICE_LIMIT_CODE = 'free_practice_limit';
// Identical to FreePracticeLimit.Title on the server: the refusal message starts with it, which is how a message is recognised.
export const FREE_PRACTICE_LIMIT_TITLE = 'Keep your momentum going';
/** The verified Subscription & Packages route. */
export const FREE_PRACTICE_PACKAGES_HREF = '/subscriptions';

/** The badge on the card. The partial state (some free practice is left, just not enough for this activity) is not "reached". */
const BADGE_REACHED = 'Free Practice Limit Reached';
const BADGE_PARTIAL = 'Free Practice Limit';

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
  /** The allowance window the refusal belongs to: decides "today", "this week" or "this month". */
  period: FreePracticeLimitPeriod;
}

/** day, week or month, or "other" for an unusual fixed-length window that gets neutral wording. */
export type FreePracticeLimitPeriod = 'day' | 'week' | 'month' | 'other';

function normalisePeriod(value: string | null | undefined): FreePracticeLimitPeriod {
  return value === 'week' || value === 'month' || value === 'other' ? value : 'day';
}

/** The window of a free-practice refusal error (its `period` field); a day when the server sent none, which is the original wording. */
export function periodOfFreePracticeError(err: { fieldErrors?: Array<{ field?: string; message?: string }> }): FreePracticeLimitPeriod {
  return normalisePeriod(err.fieldErrors?.find((entry) => entry.field === 'period')?.message);
}

/** The sentence the card opens with, in the window's own words. Mirrors FreePracticeLimit.Used / Left on the server. */
export function freePracticeLead(period: FreePracticeLimitPeriod, partial: boolean): string {
  if (partial) {
    const left = period === 'week' ? 'this week' : period === 'month' ? 'this month' : period === 'other' ? 'now' : 'today';
    return `This activity needs more free practice than is left for ${left}, but you can still start a shorter activity now.`;
  }
  switch (period) {
    case 'week':
      return "You've used this week's free practice allowance.";
    case 'month':
      return "You've used this month's free practice allowance.";
    case 'other':
      return "You've used your free practice allowance for now.";
    default:
      return "You've used today's free practice allowance.";
  }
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
    ? {
        remainingMs: Math.max(0, returnAtMs - serverNowMs),
        receivedAt: monotonicNow(),
        returnAtMs,
        partial: find('partial') === 'true',
        period: normalisePeriod(find('period')),
      }
    : null;
}

/**
 * The time left, rounded up to the second: "03:12:00" under a day and "6 days 23:59:59" from a day up (a week's window must never
 * read "167:59:59").
 */
export function formatCountdown(ms: number): string {
  const seconds = Math.max(0, Math.ceil(ms / 1000));
  const days = Math.floor(seconds / 86_400);
  const rest = seconds % 86_400;
  const pad = (value: number) => String(value).padStart(2, '0');
  const clock = `${pad(Math.floor(rest / 3600))}:${pad(Math.floor((rest % 3600) / 60))}:${pad(rest % 60)}`;
  return days === 0 ? clock : `${days} ${days === 1 ? 'day' : 'days'} ${clock}`;
}

/** True for the message of a free-practice refusal. */
export function isFreePracticeLimitMessage(message: string | null | undefined): boolean {
  return typeof message === 'string' && message.startsWith(FREE_PRACTICE_LIMIT_TITLE);
}

const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/** The window the message words ("today", "this week", "this month"); a day when it says none, which is the original wording. */
function periodFromMessage(message: string): FreePracticeLimitPeriod {
  if (message.includes('this week')) return 'week';
  if (message.includes('this month')) return 'month';
  if (message.includes('for now')) return 'other';
  return 'day';
}

/**
 * Fallback for a client that surfaced only the message text and dropped the error's fields: the server sentence ends with the
 * return time on the learner's own clock and its offset ("... will be available again on 15 November 2026 at 19:12 (UTC+02:00)."),
 * or the earlier UTC form ("... at 17:12 UTC."), which is read back into a real instant. The countdown then runs from this device's
 * clock, which is the best a client can do without the server's own timestamps.
 */
function returnFromMessage(message: string): FreePracticeLimitInfo | null {
  const match = /(?:will be available again|returns) on (\d{1,2}) ([A-Za-z]+) (\d{4}) at (\d{2}):(\d{2}) (?:\(UTC(?:([+-])(\d{2}):(\d{2}))?\)|UTC)/.exec(message);
  if (!match) return null;
  const month = MONTHS.indexOf(match[2].toLowerCase());
  if (month < 0) return null;
  const offsetMinutes = match[6] ? (match[6] === '-' ? -1 : 1) * (Number(match[7]) * 60 + Number(match[8])) : 0;
  const returnAtMs = Date.UTC(Number(match[3]), month, Number(match[1]), Number(match[4]), Number(match[5])) - offsetMinutes * 60_000;
  return {
    remainingMs: Math.max(0, returnAtMs - Date.now()),
    receivedAt: monotonicNow(),
    returnAtMs,
    partial: message.includes('shorter activity'),
    period: periodFromMessage(message),
  };
}

interface CountdownState {
  remainingMs: number | null;
  returnAtMs: number | null;
  partial: boolean;
  period: FreePracticeLimitPeriod;
}

function useFreePracticeCountdown(active: boolean, message: string): CountdownState {
  const [state, setState] = useState<CountdownState>({ remainingMs: null, returnAtMs: null, partial: false, period: 'day' });

  useEffect(() => {
    if (!active) return;
    // The recorded server timestamps win; if they do not belong to this message (a stale record), the message's own time is used.
    const recorded = latestFreePracticeLimit;
    const parsed = returnFromMessage(message);
    const info = recorded && (!parsed || Math.abs(recorded.returnAtMs - parsed.returnAtMs) <= 60_000) ? recorded : (parsed ?? recorded);
    if (!info) {
      setState({ remainingMs: null, returnAtMs: null, partial: false, period: periodFromMessage(message) });
      return;
    }
    const tick = () =>
      setState({
        remainingMs: Math.max(0, info.remainingMs - (monotonicNow() - info.receivedAt)),
        returnAtMs: info.returnAtMs,
        partial: info.partial,
        period: info.period,
      });
    tick();
    const timer = window.setInterval(tick, 1000);
    return () => window.clearInterval(timer);
  }, [active, message]);

  return state;
}

// The candidate's own time zone, in the approved card's unambiguous form: "12 November 2026" and a 24-hour "00:04".
function localDate(ms: number): string {
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(ms));
}

function localTime(ms: number): string {
  return new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(ms));
}

/**
 * The approved "Keep your momentum going" card, shared by the modal and the inline panel: gold badge, title, the sentence with the
 * return date and time highlighted, the live countdown and the two buttons.
 */
export function FreePracticeLimitCard({
  message,
  surface,
  onBack,
  className,
}: {
  message: string;
  surface: 'modal' | 'inline';
  onBack: () => void;
  className?: string;
}) {
  const router = useRouter();
  const titleId = useId();
  const { remainingMs, returnAtMs, partial, period } = useFreePracticeCountdown(true, message);
  const shown = useRef<string | null>(null);

  // One impression per displayed refusal (the package button's reach, measured in aggregate on the admin page).
  useEffect(() => {
    if (shown.current === message) return;
    shown.current = message;
    analytics.track('free_practice_cta_impression', { surface, partial, period });
  }, [message, surface, partial, period]);

  // The date and time are the candidate's own (device time zone); the countdown is the server's remaining time.
  const lead = returnAtMs !== null
    ? freePracticeLead(period, partial)
    : message.slice(FREE_PRACTICE_LIMIT_TITLE.length).replace(/^\.\s*/, '');

  const explore = () => {
    analytics.track('free_practice_cta_click', { surface, partial, period });
    void analytics.flush();
    router.push(FREE_PRACTICE_PACKAGES_HREF);
  };

  return (
    <section
      aria-labelledby={titleId}
      data-testid="free-practice-limit-card"
      className={cn(
        'relative mx-auto w-full max-w-md rounded-3xl border-2 border-primary bg-gradient-to-br from-lavender via-surface to-lavender px-5 pb-5 pt-9 text-center shadow-lg shadow-primary/15',
        className,
      )}
    >
      <span
        data-testid="free-practice-limit-badge"
        className="absolute left-1/2 top-0 inline-flex -translate-x-1/2 -translate-y-1/2 items-center gap-1.5 whitespace-nowrap rounded-full border border-amber-500 bg-amber-300 px-4 py-1.5 text-sm font-bold text-slate-900 shadow-sm"
      >
        <Gift className="h-4 w-4 shrink-0" aria-hidden />
        {partial ? BADGE_PARTIAL : BADGE_REACHED}
      </span>

      <div className="flex items-center justify-center gap-3">
        <CalendarClock className="h-9 w-9 shrink-0 text-primary" aria-hidden />
        <h3 id={titleId} className="text-balance text-left text-xl font-extrabold leading-tight text-navy sm:text-2xl">
          {FREE_PRACTICE_LIMIT_TITLE}
        </h3>
      </div>

      <p className="mt-4 text-sm leading-6 text-muted">
        {lead}
        {returnAtMs !== null ? ' Your free practice will be available again on' : null}
      </p>
      {returnAtMs !== null ? (
        <p
          data-testid="free-practice-return-time"
          className="mt-2 inline-block rounded-full bg-primary/10 px-4 py-1.5 text-base font-bold text-navy dark:bg-primary/20"
        >
          {localDate(returnAtMs)} at {localTime(returnAtMs)}.
        </p>
      ) : null}

      {remainingMs !== null ? (
        <div
          role="timer"
          aria-live="off"
          data-testid="free-practice-countdown"
          className="mx-auto mt-4 flex w-fit max-w-full flex-wrap items-center justify-center gap-x-2 gap-y-1 rounded-full border border-primary/25 bg-surface/80 px-4 py-2.5 text-sm font-semibold text-navy"
        >
          {remainingMs > 0 ? (
            <>
              <Clock className="h-5 w-5 shrink-0 text-primary" aria-hidden />
              <span>Free practice resumes in:</span>
              <span className="text-lg font-extrabold tabular-nums text-primary">{formatCountdown(remainingMs)}</span>
            </>
          ) : (
            <span>Free practice is available again. You can start a new practice now.</span>
          )}
        </div>
      ) : null}

      <div className="mt-5 flex flex-col gap-2.5">
        <Button
          size="lg"
          onClick={explore}
          className="w-full bg-gradient-to-r from-violet-600 to-purple-700 text-white shadow-md shadow-primary/25 hover:from-violet-500 hover:to-purple-600"
        >
          Continue Practising - Explore Packages
          <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
        </Button>
        <Button variant="outline" size="lg" onClick={onBack} className="w-full bg-surface/70">
          Back to Practice
        </Button>
      </div>
    </section>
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
  return <FreePracticeLimitCard message={message} surface="inline" onBack={back} className={cn('mt-5', className)} />;
}
