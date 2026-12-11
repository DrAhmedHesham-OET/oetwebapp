'use client';

import Link from 'next/link';
import { ArrowRight, BookOpen, FilePenLine, Gift, Headphones, Mic, Sparkles } from 'lucide-react';
import { FREE_TRIAL_CENTRE_HREF, inAppUpgradeHref } from '@/components/domain/FreeTrialNotice';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import { freeTrialHasCentre, recordFreeTrialUpgradeClick, type FreeTrialSkill } from '@/lib/api/free-trial';

const SKILL_ICON: Record<FreeTrialSkill, typeof Headphones> = {
  listening: Headphones,
  reading: BookOpen,
  writing: FilePenLine,
  speaking: Mic,
};

/**
 * Dashboard welcome card of the one-time Free Practice Trial (owner specification of 8 Dec 2026): the free balance in large type,
 * what each skill costs and "Start My Free Practice". An eligible new account claims it with one explicit click in the Centre. Shown only while one-time mode is
 * live and the account has a trial to look at; a paid learner never sees it. Free credits are never mixed with paid credits.
 */
export function FreeTrialWelcomeCard() {
  const { status } = useFreeTrialStatus();
  if (!freeTrialHasCentre(status)) return null;

  const unclaimed = status.state === 'unclaimed';

  const wallet = status.state === 'granted' || status.state === 'exhausted';
  const exhausted = status.state === 'exhausted';
  const upgradeHref = inAppUpgradeHref(status.upgradeUrl);

  return (
    <section
      aria-labelledby="free-trial-welcome-title"
      data-testid="free-trial-welcome-card"
      className="mt-4 rounded-3xl border-2 border-primary/30 bg-gradient-to-br from-lavender via-surface to-lavender p-5 shadow-sm sm:p-6"
    >
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0">
          <p className="eyebrow flex items-center gap-1.5 text-primary">
            <Gift className="h-4 w-4" aria-hidden />
            Free Practice
          </p>
          <h2 id="free-trial-welcome-title" className="mt-1 text-xl font-extrabold text-navy sm:text-2xl">
            {unclaimed
              ? `Your ${status.allocation} free practice credits are ready`
              : wallet
              ? exhausted
                ? (status.title ?? 'Ready to Take Your OET Preparation Further?')
                : 'Welcome! Your free practice credits are ready'
              : (status.title ?? 'Free practice')}
          </h2>
          {!wallet || exhausted ? <p className="mt-2 max-w-2xl text-sm leading-6 text-muted">{status.message}</p> : null}
        </div>
        {wallet ? (
          <div className="text-right">
            <p className="text-5xl font-extrabold tabular-nums text-primary" data-testid="free-trial-welcome-balance">{status.balance}</p>
            <p className="text-xs font-semibold text-muted">free credits{status.reserved > 0 ? ` (${status.reserved} held)` : ''}</p>
          </div>
        ) : null}
      </div>

      {(wallet && !exhausted) || unclaimed ? (
        <ul className="mt-4 grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
          {status.costs.map((cost) => {
            const Icon = SKILL_ICON[cost.skill] ?? Sparkles;
            return (
              <li key={cost.skill} className="flex items-center gap-2.5 rounded-2xl border border-border bg-surface/80 px-3 py-2">
                <Icon className="h-5 w-5 shrink-0 text-primary" aria-hidden />
                <span className="text-sm text-navy">
                  <span className="font-semibold">{cost.label}</span>
                  <span className="text-muted"> · {cost.cost} credits</span>
                </span>
              </li>
            );
          })}
        </ul>
      ) : null}

      {status.lowBalance ? (
        <p className="mt-3 text-sm font-semibold text-warning-strong">You have {status.balance} free credits left.</p>
      ) : null}

      <div className="mt-5 flex flex-wrap gap-2.5">
        <Link
          href={FREE_TRIAL_CENTRE_HREF}
          prefetch={false}
          className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg bg-primary px-5 py-2.5 text-sm font-semibold text-white shadow-sm hover:bg-primary/90"
        >
          {(wallet && !exhausted) || unclaimed ? 'Start My Free Practice' : 'Open Free Practice Centre'}
          <ArrowRight className="h-4 w-4" aria-hidden />
        </Link>
        <Link
          href={upgradeHref}
          prefetch={false}
          onClick={() => void recordFreeTrialUpgradeClick('dashboard')}
          className="inline-flex min-h-11 items-center justify-center gap-2 rounded-lg border border-primary/30 bg-surface px-5 py-2.5 text-sm font-semibold text-primary hover:bg-primary/5"
        >
          Subscriptions &amp; Packages
        </Link>
      </div>
      <p className="mt-3 text-xs text-muted">Free credits are given once, are separate from paid credits and do not refill.</p>
    </section>
  );
}
