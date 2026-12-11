'use client';

import Link from 'next/link';
import { ArrowRight, Gift } from 'lucide-react';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import { type FreeTrialSkill } from '@/lib/api/free-trial';

const SKILL_NAME: Record<FreeTrialSkill, string> = {
  listening: 'Listening',
  reading: 'Reading',
  writing: 'Writing',
  speaking: 'Speaking',
};

/**
 * A compact link from a skill module to that skill's list in the Free Practice Centre (hand-off 11 Dec 2026, section 02). It appears only
 * for a learner who can still use the one-time free credits (eligible and not yet claimed, or holding a balance), so it never reaches a
 * paid-course learner, an excluded learner or someone who has used the credits up. It is labelled as free practice and kept apart from the
 * paid library and the public samples on the page it sits on. Reads the shared status; it never claims anything.
 */
export function FreePracticeModuleLink({ skill }: { skill: FreeTrialSkill }) {
  const { status } = useFreeTrialStatus();
  if (!status || !status.live) return null;
  if (status.state !== 'unclaimed' && status.state !== 'granted') return null;

  const name = SKILL_NAME[skill];
  const cost = status.costs.find((entry) => entry.skill === skill)?.cost;
  const claimed = status.state === 'granted';

  return (
    <Link
      href={`/free-practice#free-trial-skill-${skill}`}
      prefetch={false}
      data-testid={`free-practice-module-link-${skill}`}
      className="group flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-primary/25 bg-lavender/60 px-4 py-3 text-sm shadow-sm transition-colors hover:border-primary/50"
    >
      <span className="flex items-center gap-3">
        <Gift className="h-5 w-5 shrink-0 text-primary" aria-hidden />
        <span className="text-navy">
          <span className="font-semibold">Free {name} practice</span>
          <span className="text-muted">
            {claimed
              ? ` · ${status.balance} free credits left${cost ? ` · ${cost} credits per full activity` : ''}`
              : ` · try one with your ${status.allocation} free credits${cost ? ` (${cost} credits per full activity)` : ''}`}
          </span>
        </span>
      </span>
      <span className="inline-flex items-center gap-1 font-semibold text-primary">
        {claimed ? `See free ${name} tests` : 'See the free tests'}
        <ArrowRight className="h-4 w-4 transition-transform group-hover:translate-x-0.5" aria-hidden />
      </span>
    </Link>
  );
}
