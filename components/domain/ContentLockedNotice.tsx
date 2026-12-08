import Link from 'next/link';
import { Lock } from 'lucide-react';
import {
  FREE_PRACTICE_LIMIT_CODE,
  FreePracticeLimitPanel,
  isFreePracticeLimitMessage,
  recordFreePracticeLimit,
} from '@/components/domain/FreePracticeLimitPanel';
import { FreeTrialPanel, isFreeTrialError, isFreeTrialMessage, readFreeTrialMessage } from '@/components/domain/FreeTrialNotice';

/**
 * Detects whether a thrown attempt-start error is the backend's
 * `content_locked` (HTTP 402) response from `ContentEntitlementService`.
 *
 * Both `lib/api.ts` (typed `ApiError`) and per-module clients like
 * `lib/listening-api.ts` / `lib/reading-attempt-api.ts` expose the parsed
 * payload; this helper looks at every shape we currently produce so callers
 * don't need to know which client threw.
 */
export function isContentLockedError(err: unknown): err is { message: string; status?: number; code?: string; detail?: { code?: string; message?: string } } {
  if (typeof err !== 'object' || err === null) return false;
  const e = err as { code?: unknown; status?: unknown; detail?: { code?: unknown } };
  if (e.code === 'content_locked') return true;
  if (e.status === 402) return true;
  if (typeof e.detail === 'object' && e.detail && (e.detail as { code?: unknown }).code === 'content_locked') return true;
  return false;
}

export function readContentLockedMessage(err: unknown, fallback = 'This paper requires an active subscription.'): string {
  if (typeof err !== 'object' || err === null) return fallback;
  const e = err as {
    message?: string;
    code?: unknown;
    detail?: { message?: string };
    fieldErrors?: Array<{ field?: string; message?: string }>;
  };
  // A one-time Free Practice Trial refusal: record its details (options, resume link, offer) for the trial card below.
  if (isFreeTrialError(err)) return readFreeTrialMessage(err);
  // A Free Practice Campaign refusal is also a 402: record its return time so the dedicated state below can count down.
  if (e.code === FREE_PRACTICE_LIMIT_CODE) recordFreePracticeLimit(e);
  return e.detail?.message ?? e.message ?? fallback;
}

/**
 * Shared inline upsell card shown when a learner hits HTTP 402 from the
 * subscription gate. Renders the backend message verbatim (it is the
 * authoritative explanation) and a CTA to the Subscriptions & Packages page
 * (/subscriptions) where learners actually purchase access.
 */
export function ContentLockedNotice({
  message,
  previewHint,
  className,
}: {
  message: string;
  /**
   * Optional small tease line shown beneath the CTA — e.g. for the
   * "first-extract-free" preview hook on premium-locked papers.
   * When omitted, the notice renders unchanged from its previous form.
   */
  previewHint?: string;
  className?: string;
}) {
  // The Free Practice Campaign's limit is not a subscription gate: every start point shows its own state (owner brief 11 Nov 2026),
  // never "Subscription required" and never a UTC-only timestamp.
  if (isFreeTrialMessage(message)) {
    return <FreeTrialPanel message={message} className={className} />;
  }
  if (isFreePracticeLimitMessage(message)) {
    return <FreePracticeLimitPanel message={message} className={className} />;
  }
  return (
    <div
      role="alert"
      className={
        'mx-auto flex max-w-md flex-col items-center gap-3 rounded-2xl border border-warning/30 bg-warning/10 p-5 text-center text-sm text-warning-strong ' +
        (className ?? '')
      }
    >
      <Lock className="h-8 w-8 text-warning-strong" aria-hidden />
      <h3 className="text-base font-semibold">Subscription required</h3>
      <p className="text-warning-strong/90">{message}</p>
      <Link
        href="/subscriptions"
        prefetch={false}
        className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg bg-primary px-5 py-2.5 text-sm font-medium text-white shadow-sm transition-[background-color,border-color,color,box-shadow,opacity] duration-200 hover:bg-primary/90 active:scale-[0.98] motion-reduce:active:scale-100 dark:bg-violet-700 dark:hover:bg-violet-600 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
      >
        View plans
      </Link>
      {previewHint ? (
        <p className="mt-3 text-xs text-warning-strong/80">{previewHint}</p>
      ) : null}
    </div>
  );
}
