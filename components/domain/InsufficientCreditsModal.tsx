'use client';

import { useCallback, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { Modal } from '@/components/ui/modal';
import { Button } from '@/components/ui/button';

/**
 * Backend error codes that mean "you don't have enough credits/allowance to
 * start this" (HTTP 402 from AiPackageCreditService / MockEntitlementService
 * debit calls). Distinct from `content_locked` (subscription/plan-tier gate,
 * handled by ContentLockedNotice) — these are numeric balance shortfalls.
 */
const INSUFFICIENT_CREDIT_CODES = new Set([
  'no_reading_tests',
  'no_listening_tests',
  'no_ai_package_credits',
  'ai_credits_insufficient',
  'ai_package_expired',
  'no_mock_exams',
  'no_credits',
  'insufficient_review_credits',
  'speaking_exam_insufficient_credits',
  // Writing entitlement refusals (WritingEntitlementService.AuthorizeStartAsync,
  // 402): no subscription/package, or the free-tier window is used up.
  'premium_required',
  'quota_exceeded',
  // Free Practice Campaign: an account the campaign covers has no free attempt left and no paid access (402).
  'free_practice_limit',
]);

/** The Free Practice Campaign's one refusal. Its title is the marker the modal recognises in the message it is given. */
export const FREE_PRACTICE_LIMIT_CODE = 'free_practice_limit';
// Identical to FreePracticeLimit.Title on the server: the refusal message starts with it.
export const FREE_PRACTICE_LIMIT_TITLE = "Today's free practice limit reached";

const PRACTICE_MODULE_ROOTS = ['/listening', '/reading', '/writing', '/speaking'];

/**
 * The return time of the latest free-practice refusal. `readInsufficientCreditsMessage` records it right before the caller
 * stores the message and opens this modal, so the modal can count down without every caller passing the error object.
 * The countdown is the SERVER's remaining time (returnAt - serverNow) ticked by the monotonic clock, so a wrong device
 * clock cannot change it; only the displayed local time uses the device time zone.
 */
interface FreePracticeLimitInfo {
  remainingMs: number;
  receivedAt: number;
  returnAtMs: number;
}

let latestFreePracticeLimit: FreePracticeLimitInfo | null = null;

function monotonicNow(): number {
  return typeof performance !== 'undefined' ? performance.now() : 0;
}

function recordFreePracticeLimit(err: { fieldErrors?: Array<{ field?: string; message?: string }> }): void {
  const find = (field: string) => err.fieldErrors?.find((entry) => entry.field === field)?.message;
  const returnAtMs = Date.parse(find('returnAt') ?? '');
  const serverNowMs = Date.parse(find('serverNow') ?? '');
  latestFreePracticeLimit = Number.isFinite(returnAtMs) && Number.isFinite(serverNowMs)
    ? { remainingMs: Math.max(0, returnAtMs - serverNowMs), receivedAt: monotonicNow(), returnAtMs }
    : null;
}

/** "03:12:00": the time left as HH:MM:SS, rounded up to the second. */
export function formatCountdown(ms: number): string {
  const seconds = Math.max(0, Math.ceil(ms / 1000));
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${pad(Math.floor(seconds / 3600))}:${pad(Math.floor((seconds % 3600) / 60))}:${pad(seconds % 60)}`;
}

export function isInsufficientCreditsError(
  err: unknown,
): err is { message: string; status?: number; code?: string } {
  if (typeof err !== 'object' || err === null) return false;
  const e = err as { code?: unknown };
  return typeof e.code === 'string' && INSUFFICIENT_CREDIT_CODES.has(e.code);
}

export function readInsufficientCreditsMessage(
  err: unknown,
  fallback = 'You do not have enough credits to start this activity. Please purchase another package or upgrade your plan.',
): string {
  if (typeof err !== 'object' || err === null) return fallback;
  const e = err as { message?: string; code?: unknown; fieldErrors?: Array<{ field?: string; message?: string }> };
  if (e.code === FREE_PRACTICE_LIMIT_CODE) {
    recordFreePracticeLimit(e);
    // Always starts with the title: that is how InsufficientCreditsModal knows to show the free-limit presentation.
    return e.message?.startsWith(FREE_PRACTICE_LIMIT_TITLE)
      ? e.message
      : `${FREE_PRACTICE_LIMIT_TITLE}. You have reached your free practice limit for today. You can resume free practice soon.`;
  }
  return e.message ?? fallback;
}

/** Where the "buy more" CTA should send the learner, based on the error code. */
export function creditPurchaseHrefForError(err: unknown): string {
  if (typeof err === 'object' && err !== null) {
    const code = (err as { code?: unknown }).code;
    if (code === 'no_mock_exams' || code === 'insufficient_review_credits') {
      return '/mocks';
    }
    // The verified Subscription & Packages route.
    if (code === FREE_PRACTICE_LIMIT_CODE) {
      return '/subscriptions';
    }
  }
  return '/ai-packages';
}

/**
 * Shared blocking modal shown when a learner tries to start an exam,
 * practice attempt, or mock without enough credits/allowance. Every module
 * (Reading/Writing/Listening/Speaking/Mocks) should render this on a 402
 * with an insufficient-credits code, BEFORE any attempt is created or exam
 * content is shown.
 *
 * A Free Practice Campaign refusal (message starting with the free-limit title) is shown with its own copy: it never
 * mentions credits, counts or quota.
 */
export function InsufficientCreditsModal({
  open,
  message,
  onClose,
  ctaHref = '/ai-packages',
  ctaLabel = 'Buy Credits',
}: {
  open: boolean;
  message: string;
  onClose: () => void;
  ctaHref?: string;
  ctaLabel?: string;
}) {
  const router = useRouter();
  if (message.startsWith(FREE_PRACTICE_LIMIT_TITLE)) {
    return <FreePracticeLimitModal open={open} message={message} onClose={onClose} />;
  }
  return (
    <Modal open={open} onClose={onClose} title="Not enough credits">
      <div className="space-y-4">
        <p className="text-sm leading-6 text-muted">{message}</p>
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="outline" onClick={onClose}>
            Not now
          </Button>
          <Button onClick={() => router.push(ctaHref)}>{ctaLabel}</Button>
        </div>
      </div>
    </Modal>
  );
}

export function isFreePracticeLimitError(err: unknown): boolean {
  return typeof err === 'object' && err !== null && (err as { code?: unknown }).code === FREE_PRACTICE_LIMIT_CODE;
}

/**
 * For pages that show their own error text for a refused start (the Speaking session and exam pages): `handle(err)` returns true
 * and opens the free-limit presentation when the refusal is the Free Practice Campaign's, so the page can stop there.
 */
export function useFreePracticeLimit(): { handle: (err: unknown) => boolean; modal: ReactNode } {
  const [message, setMessage] = useState<string | null>(null);
  const handle = useCallback((err: unknown): boolean => {
    if (!isFreePracticeLimitError(err)) return false;
    setMessage(readInsufficientCreditsMessage(err));
    return true;
  }, []);
  const modal = (
    <InsufficientCreditsModal open={message !== null} message={message ?? ''} onClose={() => setMessage(null)} />
  );
  return { handle, modal };
}

function FreePracticeLimitModal({ open, message, onClose }: { open: boolean; message: string; onClose: () => void }) {
  const router = useRouter();
  const pathname = usePathname();
  const [remainingMs, setRemainingMs] = useState<number | null>(null);
  const [returnAtMs, setReturnAtMs] = useState<number | null>(null);

  useEffect(() => {
    if (!open) return;
    const info = latestFreePracticeLimit;
    if (!info) {
      setRemainingMs(null);
      setReturnAtMs(null);
      return;
    }
    const tick = () => setRemainingMs(Math.max(0, info.remainingMs - (monotonicNow() - info.receivedAt)));
    setReturnAtMs(info.returnAtMs);
    tick();
    const timer = window.setInterval(tick, 1000);
    return () => window.clearInterval(timer);
  }, [open, message]);

  // The date and time are the candidate's own (device time zone); the countdown is the server's remaining time, so a wrong clock cannot move it.
  const body = returnAtMs !== null
    ? `You have reached your free practice limit for today. You can resume free practice on ${new Intl.DateTimeFormat(undefined, { dateStyle: 'long' }).format(new Date(returnAtMs))} at ${new Intl.DateTimeFormat(undefined, { hour: '2-digit', minute: '2-digit' }).format(new Date(returnAtMs))}.`
    : message.slice(FREE_PRACTICE_LIMIT_TITLE.length).replace(/^\.\s*/, '');

  // "Back to Practice": close, and leave a module page that cannot continue for the module's own practice page.
  const backToPractice = () => {
    onClose();
    const moduleRoot = `/${(pathname ?? '').split('/').filter(Boolean)[0] ?? ''}`;
    if (pathname && pathname !== moduleRoot && PRACTICE_MODULE_ROOTS.includes(moduleRoot)) {
      router.push(moduleRoot);
    }
  };

  return (
    <Modal open={open} onClose={backToPractice} title={FREE_PRACTICE_LIMIT_TITLE}>
      <div className="space-y-4">
        <p className="text-sm leading-6 text-muted">{body}</p>
        {remainingMs !== null ? (
          <p className="text-sm font-semibold text-navy" aria-live="off">
            {remainingMs > 0
              ? `Free practice resumes in: ${formatCountdown(remainingMs)}`
              : 'Free practice is available again. You can start a new practice now.'}
          </p>
        ) : null}
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="outline" onClick={backToPractice}>
            Back to Practice
          </Button>
          <Button onClick={() => router.push('/subscriptions')}>View Subscription &amp; Packages</Button>
        </div>
      </div>
    </Modal>
  );
}
