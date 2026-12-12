'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { ArrowRight, BookOpen, Coins, FilePenLine, Gift, Headphones, Lock, Mic, PlayCircle, Sparkles, Wallet } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { FreeTrialMessageCard, FreeTrialPromoBox, inAppUpgradeHref } from '@/components/domain/FreeTrialNotice';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { useAuth } from '@/contexts/auth-context';
import { useFreeTrialStatus } from '@/hooks/use-free-trial-status';
import { analytics } from '@/lib/analytics';
import { isApiError } from '@/lib/api/client';
import {
  claimFreeTrial,
  fetchFreeTrialCatalog,
  recordFreeTrialUpgradeClick,
  type FreeTrialCatalog,
  type FreeTrialSkill,
  type FreeTrialStatus,
} from '@/lib/api/free-trial';
import { TurnstileUnavailableError } from '@/lib/turnstile';
import { cn } from '@/lib/utils';

const SKILL_ICON: Record<FreeTrialSkill, typeof Headphones> = {
  listening: Headphones,
  reading: BookOpen,
  writing: FilePenLine,
  speaking: Mic,
};

const MESSAGE_STATES = new Set(['email_unverified', 'vpn_detected', 'disposable_email', 'pending_review', 'redeemed', 'denied', 'not_offered', 'no_content', 'disabled', 'shared_device', 'grants_paused', 'deferred']);
/**
 * States in which the curated catalogue is worth reading: the learner owns a wallet, or is eligible and has not claimed yet (the titles are
 * shown beforehand so the offer is concrete, marked as available after a verified claim; handoff 11 Dec 2026, section 02).
 */
const CATALOG_STATES = new Set(['unclaimed', 'granted', 'exhausted', 'expired']);

function formatLocal(value: string): string {
  return new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
    .format(new Date(value));
}

/** Plain-language reason for a failed claim: a failed security check is never confused with a server fault or with ineligibility. */
function claimErrorMessage(err: unknown): string {
  if (err instanceof TurnstileUnavailableError) {
    // The check itself says why (clock, browser, connection, cancelled); a failed check never claims anything.
    return `${err.message} Nothing has been claimed yet.`;
  }
  if (isApiError(err)) {
    // A real answer from the server (not the browser): the check was sent but not accepted, or Cloudflare could not be reached from our side.
    if (err.code === 'turnstile_unavailable') return 'We could not reach the security service just now. Please try again in a moment. Nothing has been claimed yet.';
    if (err.code === 'turnstile_expired') return 'The security check expired before it was sent. Please try again. Nothing has been claimed yet.';
    if (err.code.startsWith('turnstile_')) return 'The security check did not pass. Please try again. Nothing has been claimed yet.';
    if (err.status >= 500 || err.status === 0) return 'Something went wrong on our side. Please try again in a moment. Nothing has been claimed yet.';
    return err.userMessage || err.message;
  }
  return 'We could not reach the server. Please check your connection and try again.';
}

/**
 * Free Practice Centre (owner specification of 8 Dec 2026): the one-time 600-credit trial wallet, what each skill costs, the curated
 * catalogue for the learner's profession and the way on to Subscriptions & Packages. The wallet never refills: once it is used up the
 * Centre stays open as a preview. Free credits are always shown apart from any paid credits. The server decides every start.
 *
 * Incident hotfix 11 Dec 2026: the page READS the status first and shows the authoritative state (paid, excluded, redeemed, exhausted,
 * denied, granted) with no claim and no security check. Only an eligible, unclaimed learner sees "Start My Free Practice"; the
 * Cloudflare check runs only when that button is pressed, and a failed catalogue never hides a status that loaded.
 *
 * Hand-off 11 Dec 2026 (section 02): an eligible learner also sees the curated test titles BEFORE the claim (locked until the verified
 * claim), a learner with no saved profession is sent to choose one instead of being shown another profession's tests, and every skill
 * section can be reached by a link from its module (`#free-trial-skill-<skill>`).
 */
export default function FreePracticeCentrePage() {
  const router = useRouter();
  const { status, error: statusError, enabled, setStatus, refetch } = useFreeTrialStatus();
  const { user } = useAuth();
  const [claiming, setClaiming] = useState(false);
  const [claimError, setClaimError] = useState<string | null>(null);
  const claimInFlight = useRef(false);

  // Only learner accounts ask for a wallet; an admin or expert gets a message, not loading boxes that never finish.
  const notLearner = Boolean(user && user.role !== 'learner');

  const state = status?.state ?? null;
  const live = status?.live ?? false;

  // The catalogue is read for a learner who owns a wallet or who is eligible to claim one; the status that already loaded stays on
  // screen if it fails. Keyed by the profession and the state, so a slower answer for an older profession can never overwrite a newer one.
  const catalogQuery = useQuery({
    queryKey: ['free-trial', user?.userId ?? 'current', 'catalog', user?.activeProfessionId ?? '', state],
    queryFn: async () => {
      try {
        const next = await fetchFreeTrialCatalog();
        setStatus(next.status);
        return next;
      } catch (err) {
        analytics.track('free_trial_catalog_failed', { route: '/v1/free-trial/catalog', code: isApiError(err) ? err.code : 'network', status: isApiError(err) ? err.status : 0 });
        throw err;
      }
    },
    enabled: enabled && live && state !== null && CATALOG_STATES.has(state),
    staleTime: 0,
    refetchOnMount: 'always',
    retry: false,
  });
  const catalog = catalogQuery.data ?? null;
  const catalogError = !catalogQuery.isError
    ? null
    : isApiError(catalogQuery.error)
      ? catalogQuery.error.userMessage || catalogQuery.error.message
      : 'Could not load the practice activities right now. Please try again.';
  const loadCatalog = () => void catalogQuery.refetch();

  // A link from a skill module (`/free-practice#free-trial-skill-writing`) lands on that skill's list once the lists have loaded.
  useEffect(() => {
    if (!catalog || typeof window === 'undefined' || !window.location.hash) return;
    document.getElementById(window.location.hash.slice(1))?.scrollIntoView({ block: 'start' });
  }, [catalog]);

  // One explicit claim per press: a second click while one is running is ignored, and the server grants at most once anyway.
  const claim = useCallback(async () => {
    if (claimInFlight.current) return;
    claimInFlight.current = true;
    setClaiming(true);
    setClaimError(null);
    try {
      const claimed = await claimFreeTrial();
      setStatus(claimed);
    } catch (err) {
      // Redacted diagnostics only. `source` tells a browser-side widget failure (no server response at all, status 0) from a real server
      // answer, so a 503 that came from the browser's own error mapping can never be mistaken for a server fault again.
      analytics.track('free_trial_claim_failed', {
        route: '/v1/free-trial/claim',
        source: err instanceof TurnstileUnavailableError ? 'widget' : isApiError(err) ? 'server' : 'network',
        code: err instanceof TurnstileUnavailableError ? `widget_${err.reason}` : isApiError(err) ? err.code : 'network',
        providerCode: err instanceof TurnstileUnavailableError ? err.providerCode : null,
        attempts: err instanceof TurnstileUnavailableError ? err.attempts : null,
        status: isApiError(err) ? err.status : 0,
      });
      setClaimError(claimErrorMessage(err));
    } finally {
      claimInFlight.current = false;
      setClaiming(false);
    }
  }, [setStatus]);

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

      {statusError && !status ? (
        <InlineAlert
          variant="error"
          className="mt-4"
          action={<Button type="button" variant="outline" size="sm" onClick={() => void refetch()}>Try again</Button>}
        >
          Could not load your free practice right now. Please try again.
        </InlineAlert>
      ) : null}

      {notLearner ? (
        <InlineAlert variant="info" className="mt-4">
          Free practice is for learner accounts. Sign in as a learner to see it.
        </InlineAlert>
      ) : !status && !statusError ? (
        <div className="mt-6 grid gap-4 sm:grid-cols-2">
          {[0, 1, 2, 3].map((key) => <Skeleton key={key} className="h-40 w-full" />)}
        </div>
      ) : null}

      {status && status.state === 'unclaimed' && status.live ? (
        <>
          <ClaimPanel status={status} claiming={claiming} error={claimError} onClaim={() => void claim()} />
          <div className="mt-6 space-y-6">
            {catalogError ? (
              <InlineAlert
                variant="warning"
                action={<Button type="button" variant="outline" size="sm" onClick={loadCatalog}>Try again</Button>}
              >
                The practice tests could not be loaded right now, but you can still claim your free credits above. {catalogError}
              </InlineAlert>
            ) : null}
            {!catalog && !catalogError ? (
              <div className="grid gap-4 sm:grid-cols-2">
                {[0, 1].map((key) => <Skeleton key={key} className="h-32 w-full" />)}
              </div>
            ) : null}
            {catalog ? <CatalogSections status={status} catalog={catalog} preview /> : null}
          </div>
        </>
      ) : null}

      {status && status.state !== 'unclaimed' ? (
        <CentreBody
          status={status}
          catalog={catalog}
          catalogError={catalogError}
          onRetryCatalog={loadCatalog}
          upgrade={upgrade}
          upgradeHref={upgradeHref}
        />
      ) : null}
    </>
  );
}

/** An eligible learner who has not claimed yet: the one place a claim (and so the security check) is ever started. */
function ClaimPanel({ status, claiming, error, onClaim }: { status: FreeTrialStatus; claiming: boolean; error: string | null; onClaim: () => void }) {
  return (
    <section
      aria-labelledby="free-trial-claim-title"
      data-testid="free-trial-claim-panel"
      className="mt-6 rounded-3xl border-2 border-primary/30 bg-gradient-to-br from-lavender via-surface to-lavender p-5 shadow-sm sm:p-6"
    >
      <p className="eyebrow flex items-center gap-1.5 text-primary"><Gift className="h-4 w-4" aria-hidden />Free Practice</p>
      <h2 id="free-trial-claim-title" className="mt-1 text-xl font-extrabold text-navy sm:text-2xl">
        Your {status.allocation} free credits are ready
      </h2>
      <p className="mt-2 max-w-2xl text-sm leading-6 text-muted">
        Free credits are given once per account, are separate from any paid credits and do not refill. Press the button to add them to your account.
      </p>
      <ul className="mt-4 grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
        {status.costs.map((cost) => {
          const Icon = SKILL_ICON[cost.skill] ?? Sparkles;
          return (
            <li key={cost.skill} className="flex items-center gap-2.5 rounded-2xl border border-border bg-surface/80 px-3 py-2">
              <Icon className="h-5 w-5 shrink-0 text-primary" aria-hidden />
              <span className="text-sm text-navy"><span className="font-semibold">{cost.label}</span><span className="text-muted"> · {cost.cost} credits</span></span>
            </li>
          );
        })}
      </ul>
      {error ? <InlineAlert variant="error" className="mt-4">{error}</InlineAlert> : null}
      <div className="mt-5">
        <Button size="lg" onClick={onClaim} disabled={claiming} data-testid="free-trial-claim-button">
          {claiming ? 'Adding your credits...' : error ? 'Try again' : 'Start My Free Practice'}
          {claiming ? null : <ArrowRight className="h-5 w-5 shrink-0" aria-hidden />}
        </Button>
        <p className="mt-2 text-xs text-muted">A short security check runs when you press the button. Nothing is claimed unless it passes.</p>
      </div>
    </section>
  );
}

/**
 * The curated practice lists, one section per skill. After the claim each item has a Start / Resume action; before it (`preview`) the
 * titles are shown locked and marked as available after the verified claim. Items are the owner-selected free-practice tests only: they are
 * never paid-library items or public samples, and the label says so. A learner without a saved profession is sent to choose one for the
 * profession-specific skills (Writing, Speaking); no profession is ever assumed.
 */
function CatalogSections({ status, catalog, preview }: { status: FreeTrialStatus; catalog: FreeTrialCatalog; preview: boolean }) {
  const exhausted = status.state === 'exhausted';
  const pausedSkills = new Set(status.costs.filter((cost) => cost.paused).map((cost) => cost.skill));
  const professionMissing = !catalog.professionId;

  return (
    <>
      {preview ? (
        <p className="text-sm text-muted">
          These are the free practice tests chosen for you. You choose how to spend your {status.allocation} free credits: three choices per skill do not mean
          every one of them is included, and the credits are shared across the four skills.
        </p>
      ) : null}
      {catalog.skills.map((skill) => {
        const Icon = SKILL_ICON[skill.skill] ?? Sparkles;
        const needsProfession = professionMissing && (skill.skill === 'writing' || skill.skill === 'speaking');
        return (
          <section key={skill.skill} id={`free-trial-skill-${skill.skill}`} aria-labelledby={`free-trial-${skill.skill}`} className="scroll-mt-24">
            <h2 id={`free-trial-${skill.skill}`} className="flex flex-wrap items-center gap-2 text-lg font-bold text-navy">
              <Icon className="h-5 w-5 text-primary" aria-hidden />
              {skill.label}
              <span className="text-sm font-medium text-muted">· {skill.cost} credits each</span>
              <span className="rounded-full bg-primary/10 px-2 py-0.5 text-xs font-semibold text-primary">Free practice</span>
            </h2>
            {needsProfession ? (
              <InlineAlert
                variant="info"
                className="mt-2"
                action={<Link href="/goals?next=/free-practice" prefetch={false} className="text-sm font-semibold text-primary underline">Choose your profession</Link>}
              >
                Free {skill.label} practice is chosen for your own profession. Choose your profession to see it.
              </InlineAlert>
            ) : skill.items.length === 0 ? (
              <p className="mt-2 text-sm text-muted">New free practice is being prepared for your profession. Please check back soon.</p>
            ) : (
              <ul className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {skill.items.map((item) => {
                  const resume = !preview && status.active !== null && status.active.contentId === item.contentId;
                  const paused = !preview && !resume && (status.redemptionPaused === true || pausedSkills.has(skill.skill));
                  const locked = preview || (!resume && (paused || exhausted || !item.affordable || status.active !== null));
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
                          {preview
                            ? 'Available after you claim your free credits'
                            : paused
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
    </>
  );
}

function CentreBody({
  status,
  catalog,
  catalogError,
  onRetryCatalog,
  upgrade,
  upgradeHref,
}: {
  status: FreeTrialStatus;
  catalog: FreeTrialCatalog | null;
  catalogError: string | null;
  onRetryCatalog: () => void;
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
          You have a free activity in progress. Submit or abandon it before starting the next one (open until {formatLocal(status.active.activeUntil)}).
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

      {catalogError ? (
        <InlineAlert
          variant="warning"
          action={<Button type="button" variant="outline" size="sm" onClick={onRetryCatalog}>Try again</Button>}
        >
          Your free credits are shown above, but the practice activities could not be loaded right now. {catalogError}
        </InlineAlert>
      ) : null}

      {!catalog && !catalogError ? (
        <div className="grid gap-4 sm:grid-cols-2">
          {[0, 1].map((key) => <Skeleton key={key} className="h-32 w-full" />)}
        </div>
      ) : null}

      {catalog ? <CatalogSections status={status} catalog={catalog} preview={false} /> : null}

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
