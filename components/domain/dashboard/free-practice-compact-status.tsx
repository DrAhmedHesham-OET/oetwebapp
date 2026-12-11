'use client';

import Link from 'next/link';
import { ArrowRight, Gift } from 'lucide-react';
import { FREE_TRIAL_CENTRE_HREF } from '@/components/domain/FreeTrialNotice';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import type { FreeTrialStatus } from '@/lib/api/free-trial';

/** The one honest line for a learner who already has paid access. Never an acquisition banner and never a purchase button. */
function describe(status: FreeTrialStatus): { text: string; link: string | null } {
  switch (status.state) {
    case 'granted':
      return { text: `${status.balance} of ${status.allocation} free credits left`, link: 'Open Free Practice' };
    case 'unclaimed':
      return { text: 'Your free practice credits are ready to claim', link: 'Open Free Practice' };
    case 'exhausted':
      return { text: 'Free credits used', link: null };
    case 'expired':
      return { text: 'Free credits expired', link: null };
    // Genuinely redeemed earlier (the weekly campaign or a free sample): said only for that state, never for paid access.
    case 'redeemed':
      return { text: 'Already redeemed', link: null };
    case 'pending_review':
      return { text: 'Under review', link: null };
    case 'email_unverified':
    case 'vpn_detected':
    case 'disposable_email':
    case 'shared_device':
    case 'grants_paused':
    case 'deferred':
    case 'no_content':
      return { text: 'Not available right now', link: null };
    // not_offered (paid access among the reasons), denied, disabled: free credits are not for this account.
    default:
      return { text: 'Not available for your account', link: null };
  }
}

/**
 * Compact Free Practice status shown directly under "My Active Courses & Packages" for a learner with usable paid access (hand-off
 * 11 Dec 2026, section 04). It reports the real state of the account's free credits in one line; paid access is never described as a
 * redeemed trial, and there is no acquisition banner or extra purchase button here. Reads the shared status; it never claims anything.
 * Learners without paid access keep the full welcome card instead.
 */
export function FreePracticeCompactStatus() {
  const { status } = useFreeTrialStatus();
  if (!status || !status.live || status.state === 'unavailable' || status.state === 'not_learner') return null;

  const { text, link } = describe(status);
  return (
    <section
      aria-label="Free Practice"
      data-testid="free-practice-compact-status"
      className="mt-3 flex flex-wrap items-center justify-between gap-2 rounded-2xl border border-border bg-surface px-4 py-3 shadow-sm"
    >
      <p className="flex min-w-0 items-center gap-2 text-sm text-navy">
        <Gift className="h-4 w-4 shrink-0 text-primary" aria-hidden />
        <span className="font-semibold">Free Practice</span>
        <span className="text-muted">· {text}</span>
      </p>
      {link ? (
        <Link
          href={FREE_TRIAL_CENTRE_HREF}
          prefetch={false}
          className="inline-flex items-center gap-1 text-xs font-semibold text-primary hover:underline"
        >
          {link}
          <ArrowRight className="h-3.5 w-3.5" aria-hidden />
        </Link>
      ) : null}
    </section>
  );
}
