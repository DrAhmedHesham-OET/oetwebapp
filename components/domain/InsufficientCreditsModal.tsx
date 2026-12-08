'use client';

import { useCallback, useState } from 'react';
import type { ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import { Modal } from '@/components/ui/modal';
import { Button } from '@/components/ui/button';
import {
  FREE_PRACTICE_LIMIT_CODE,
  FREE_PRACTICE_LIMIT_TITLE,
  FREE_PRACTICE_PACKAGES_HREF,
  FreePracticeLimitCard,
  formatCountdown,
  freePracticeLead,
  isFreePracticeLimitMessage,
  periodOfFreePracticeError,
  recordFreePracticeLimit,
  useBackToPractice,
} from '@/components/domain/FreePracticeLimitPanel';
import {
  FREE_TRIAL_CODE_PREFIX,
  FreeTrialModal,
  inAppUpgradeHref,
  isFreeTrialError,
  isFreeTrialMessage,
  readFreeTrialMessage,
} from '@/components/domain/FreeTrialNotice';

// The Free Practice Campaign's refusal now lives in FreePracticeLimitPanel (shared with the inline state of the Listening and
// Reading pages). These re-exports keep every existing import working.
export { FREE_PRACTICE_LIMIT_CODE, FREE_PRACTICE_LIMIT_TITLE, formatCountdown };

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
  // Free Practice Campaign: an account the campaign covers cannot start this on free practice and has no paid access (402).
  FREE_PRACTICE_LIMIT_CODE,
]);

export function isInsufficientCreditsError(
  err: unknown,
): err is { message: string; status?: number; code?: string } {
  if (typeof err !== 'object' || err === null) return false;
  const e = err as { code?: unknown };
  // The one-time Free Practice Trial's refusals (free_trial_*) are shown by the same modal, with their own card.
  return typeof e.code === 'string' && (INSUFFICIENT_CREDIT_CODES.has(e.code) || e.code.startsWith(FREE_TRIAL_CODE_PREFIX));
}

export function readInsufficientCreditsMessage(
  err: unknown,
  fallback = 'You do not have enough credits to start this activity. Please purchase another package or upgrade your plan.',
): string {
  if (typeof err !== 'object' || err === null) return fallback;
  const e = err as { message?: string; code?: unknown; fieldErrors?: Array<{ field?: string; message?: string }> };
  if (isFreeTrialError(err)) return readFreeTrialMessage(err);
  if (e.code === FREE_PRACTICE_LIMIT_CODE) {
    recordFreePracticeLimit(e);
    // Always starts with the title: that is how the modal knows to show the free-limit presentation.
    return isFreePracticeLimitMessage(e.message)
      ? (e.message as string)
      : `${FREE_PRACTICE_LIMIT_TITLE}. ${freePracticeLead(periodOfFreePracticeError(e), false)} Your free practice will be available again soon.`;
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
      return FREE_PRACTICE_PACKAGES_HREF;
    }
    if (isFreeTrialError(err)) {
      const url = (err as { fieldErrors?: Array<{ field?: string; message?: string }> }).fieldErrors
        ?.find((entry) => entry.field === 'upgradeUrl')?.message;
      return inAppUpgradeHref(url);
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
  if (isFreeTrialMessage(message)) {
    return <FreeTrialModal open={open} message={message} onClose={onClose} />;
  }
  if (isFreePracticeLimitMessage(message)) {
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

/** A free-practice refusal: the weekly campaign's limit or one of the one-time trial's messages. */
export function isFreePracticeLimitError(err: unknown): boolean {
  return (typeof err === 'object' && err !== null && (err as { code?: unknown }).code === FREE_PRACTICE_LIMIT_CODE) || isFreeTrialError(err);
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
  const backToPractice = useBackToPractice(onClose);
  // The approved card is the whole dialog: the panel is transparent and the body leaves room for the badge that sits on the card's top edge.
  return (
    <Modal
      open={open}
      onClose={backToPractice}
      ariaLabel={FREE_PRACTICE_LIMIT_TITLE}
      className="border-transparent bg-transparent shadow-none"
      bodyClassName="px-3 pb-3 pt-8 sm:px-4 sm:pb-4 sm:pt-9"
    >
      <FreePracticeLimitCard message={message} surface="modal" onBack={backToPractice} />
    </Modal>
  );
}
