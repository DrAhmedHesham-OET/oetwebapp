'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { ArrowRight, BookOpen, Coins, FilePenLine, Gift, Headphones, Lock, Mic, PlayCircle, Sparkles, Wallet } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { FreeTrialMessageCard, FreeTrialPromoBox, inAppUpgradeHref } from '@/components/domain/FreeTrialNotice';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import { isApiError } from '@/lib/api/client';
import {
  claimFreeTrial,
  fetchFreeTrialCatalog,
  recordFreeTrialUpgradeClick,
  type FreeTrialCatalog,
  type FreeTrialSkill,
  type FreeTrialStatus,
} from '@/lib/api/free-trial';
import { cn } from '@/lib/utils';

const SKILL_ICON: Record<FreeTrialSkill, typeof Headphones> = {
  listening: Headphones,
  reading: BookOpen,
  writing: FilePenLine,
  speaking: Mic,
};

const MESSAGE_STATES = new Set(['email_unverified', 'vpn_detected', 'disposable_email', 'pending_review', 'redeemed', 'denied', 'no_content', 'disabled', 'shared_device', 'grants_paused', 'deferred', 'expired']);

function formatLocal(value: string): string {
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
    .format(new Date(value));
}

/**
 * Free Practice Centre (owner specification of 8 Dec 2026): the one-time 600-credit trial wallet, what each skill costs, the curated
 * catalogue for the learner's profession and the way on to Subscriptions & Packages. The wallet never refills: once it is used up the
 * Centre stays open as a preview. Free credits are always shown apart from any paid credits. The server decides every start.
 */
export default function FreePracticeCentrePage() {
  const router = useRouter();
  const { enabled, setStatus } = useFreeTrialStatus();
  const [catalog, setCatalog] = useState<FreeTrialCatalog | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);
    try {
      // Claim first (it re-checks a temporary refusal and sends the browser fingerprint), then read the catalogue.
      const claimed = await claimFreeTrial();
      setStatus(claimed);
      const next = await fetchFreeTrialCatalog();
      setCatalog(next);
      setStatus(next.status);
    } catch (err) {
      setError(isApiError(err) ? err.userMessage || err.message : 'Could not load your free practice right now. Please try again.');
    }
  }, [setStatus]);

  useEffect(() => {
    if (!enabled) return;
    void load();
    // setStatus is stable enough for this one load; reloading on every render would claim repeatedly.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled]);

  const status = catalog?.status ?? null;
  const upgradeHref = inAppUpgradeHref(status?.upgradeUrl);
  const upgrade = (source: string) => {
    void recordFreeTrialUpgradeClick(`centre:${source}`);
    router.push(upgradeHref);
  };

  return (
    <>
      <LearnerPageHero
        eyebrow="Free Practice"
        icon={Gift}
        accent="primary"
        title="Free Practice Centre"
        description="Your free practice credits, what each activity costs and the practice tests chosen for your profession."
        highlights={status && (status.state === 'granted' || status.state === 'exhausted')
          ? [
              { icon: Wallet, label: 'Free credits left', value: `${status.balance} of ${status.allocation}` },
              { icon: Coins, label: 'Credits used', value: String(status.spent) },
            ]
          : undefined}
      />

      {error ? (
        <InlineAlert
          variant="error"
          className="mt-4"
          action={<Button type="button" variant="outline" size="sm" onClick={() => void load()}>Try again</Button>}
        >
          {error}
        </InlineAlert>
      ) : null}

      {!catalog && !error ? (
        <div className="mt-6 grid gap-4 sm:grid-cols-2">
          {[0, 1, 2, 3].map((key) => <Skeleton key={key} className="h-40 w-full" />)}
        </div>
      ) : null}

      {status ? <CentreBody status={status} catalog={catalog as FreeTrialCatalog} upgrade={upgrade} upgradeHref={upgradeHref} /> : null}
    </>
  );
}

function CentreBody({
  status,
  catalog,
  upgrade,
  upgradeHref,
}: {
  status: FreeTrialStatus;
  catalog: FreeTrialCatalog;
  upgrade: (source: string) => void;
  upgradeHref: string;
}) {
  if (!status.live || status.state === 'unavailable' || status.state === 'not_learner') {
    return (
      <InlineAlert variant="info" className="mt-6">
        Free practice credits are not available right now. You can see every package on{' '}
        <Link href={upgradeHref} prefetch={false} className="font-semibold underline">Subscriptions &amp; Packages</Link>.
      </InlineAlert>
    );
  }

  if (status.state === 'not_offered') {
    return (
      <InlineAlert variant="info" className="mt-6">
        Your account already has paid access, so the free practice credits for new candidates do not apply. Your paid packages and
        credits are unchanged: open them from the dashboard or{' '}
        <Link href={upgradeHref} prefetch={false} className="font-semibold underline">Subscriptions &amp; Packages</Link>.
      </InlineAlert>
    );
  }

  if (MESSAGE_STATES.has(status.state) && status.title) {
    return (
      <div className="mt-8">
        <FreeTrialMessageCard message={`${status.title}. ${status.message ?? ''}`.trim()} surface="centre" />
        {status.promo && (status.state === 'redeemed' || status.state === 'denied') ? (
          <FreeTrialPromoBox promo={status.promo} className="mx-auto mt-4 max-w-md" />
        ) : null}
      </div>
    );
  }

  const exhausted = status.state === 'exhausted';
  const pausedSkills = new Set(status.costs.filter((cost) => cost.paused).map((cost) => cost.skill));
  const expiresAt = status.expiresAt ? formatLocal(status.expiresAt) : null;
  const percentLeft = status.allocation > 0 ? Math.max(0, Math.min(100, Math.round((status.balance / status.allocation) * 100))) : 0;

  return (
    <div className="mt-6 space-y-6">
      <section
        aria-label="Your free practice wallet"
        className="rounded-3xl border-2 border-primary/30 bg-gradient-to-br from-lavender via-surface to-lavender p-5 shadow-sm sm:p-6"
      >
        <div className="flex flex-wrap items-end justify-between gap-4">
          <div>
            <p className="eyebrow text-muted">Free practice credits</p>
            <p className="mt-1 text-5xl font-extrabold tabular-nums text-primary" data-testid="free-trial-balance">{status.balance}</p>
            <p className="mt-1 text-sm text-muted">
              of {status.allocation} one-time free credits.
              {status.reserved > 0 ? ` ${status.reserved} are held for the activity you have started.` : ''}
            </p>
          </div>
          <Button
            size="lg"
            onClick={() => upgrade('wallet')}
            className="bg-gradient-to-r from-violet-600 to-purple-700 text-white shadow-md shadow-primary/25 hover:from-violet-500 hover:to-purple-600"
          >
            Subscriptions &amp; Packages
            <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
          </Button>
        </div>
        <div className="mt-4 h-2.5 w-full overflow-hidden rounded-full bg-primary/10" aria-hidden>
          <div className="h-full rounded-full bg-primary" style={{ width: `${percentLeft}%` }} />
        </div>
        <p className="mt-3 text-xs text-muted">
          Free credits are separate from any paid credits or packages, are given once per account and do not refill.
          {expiresAt ? ` They stay valid until ${expiresAt}.` : ''}
        </p>
      </section>

      {status.redemptionPaused ? (
        <InlineAlert variant="info">
          Free practice is paused for the moment. Your free credits are safe and unchanged: please check back soon.
        </InlineAlert>
      ) : null}

      {status.active ? (
        <InlineAlert
          variant="info"
          action={status.active.resumeUrl ? (
            <Link href={status.active.resumeUrl} prefetch={false} className="inline-flex items-center gap-1 text-sm font-semibold text-primary underline">
              <PlayCircle className="h-4 w-4" aria-hidden />Resume
            </Link>
          ) : undefined}
        >
          You have a free activity in progress. Finish or submit it before starting the next one (open until {formatLocal(status.active.activeUntil)}).
        </InlineAlert>
      ) : null}

      {status.lowBalance && !exhausted ? (
        <InlineAlert variant="warning">
          You have {status.balance} free credits left. Choose your next activity carefully, or explore our packages to keep practising
          without limits.
        </InlineAlert>
      ) : null}

      {exhausted ? (
        <FreeTrialMessageCard message={`${status.title ?? 'Ready to Take Your OET Preparation Further?'}. ${status.message ?? ''}`.trim()} surface="centre" />
      ) : null}

      {status.promo ? <FreeTrialPromoBox promo={status.promo} /> : null}

      <section aria-labelledby="free-trial-costs">
        <h2 id="free-trial-costs" className="text-lg font-bold text-navy">What each activity costs</h2>
        <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {status.costs.map((cost) => {
            const Icon = SKILL_ICON[cost.skill] ?? Sparkles;
            return (
              <div key={cost.skill} className="flex items-center gap-3 rounded-2xl border border-border bg-surface px-4 py-3">
                <Icon className="h-6 w-6 shrink-0 text-primary" aria-hidden />
                <div>
                  <p className="text-sm font-semibold text-navy">{cost.label}</p>
                  <p className="text-xs text-muted">{cost.cost} credits{cost.paused ? ' · paused for now' : ''}</p>
                </div>
              </div>
            );
          })}
        </div>
      </section>

      {catalog.skills.map((skill) => {
        const Icon = SKILL_ICON[skill.skill] ?? Sparkles;
        return (
          <section key={skill.skill} aria-labelledby={`free-trial-${skill.skill}`}>
            <h2 id={`free-trial-${skill.skill}`} className="flex items-center gap-2 text-lg font-bold text-navy">
              <Icon className="h-5 w-5 text-primary" aria-hidden />
              {skill.label}
              <span className="text-sm font-medium text-muted">· {skill.cost} credits each</span>
            </h2>
            {skill.items.length === 0 ? (
              <p className="mt-2 text-sm text-muted">New free practice is being prepared for your profession. Please check back soon.</p>
            ) : (
              <ul className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {skill.items.map((item) => {
                  const resume = status.active !== null && status.active.contentId === item.contentId;
                  const paused = !resume && (status.redemptionPaused === true || pausedSkills.has(skill.skill));
                  const locked = !resume && (paused || exhausted || !item.affordable || status.active !== null);
                  return (
                    <li
                      key={item.id}
                      className={cn('flex flex-col justify-between gap-3 rounded-2xl border border-border bg-surface p-4', locked && 'opacity-80')}
                    >
                      <div>
                        <p className="font-semibold text-navy">{item.title}</p>
                        <p className="mt-1 text-xs text-muted">{item.cost} free credits</p>
                      </div>
                      {locked ? (
                        <p className="inline-flex items-center gap-1.5 text-xs font-semibold text-muted">
                          <Lock className="h-4 w-4" aria-hidden />
                          {paused
                            ? 'Paused for now: your credits are unchanged'
                            : exhausted
                            ? 'Preview only: free credits used'
                            : status.active !== null
                              ? 'Finish your current activity first'
                              : 'Not enough free credits left'}
                        </p>
                      ) : (
                        <Link
                          href={item.url}
                          prefetch={false}
                          className="inline-flex min-h-10 items-center justify-center gap-2 rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-white shadow-sm hover:bg-primary/90"
                        >
                          {resume ? 'Resume' : 'Start'}
                          <ArrowRight className="h-4 w-4" aria-hidden />
                        </Link>
                      )}
                    </li>
                  );
                })}
              </ul>
            )}
          </section>
        );
      })}

      <section className="rounded-3xl border border-primary/20 bg-surface p-5 text-center">
        <h2 className="text-lg font-bold text-navy">Ready to keep practising?</h2>
        <p className="mt-1 text-sm text-muted">Full courses and skill packages are on Subscriptions &amp; Packages.</p>
        <Button size="lg" className="mt-4" onClick={() => upgrade('footer')}>
          Explore Subscriptions &amp; Packages
          <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />
        </Button>
      </section>
    </div>
  );
}
