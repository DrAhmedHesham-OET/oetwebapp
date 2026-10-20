'use client';

import dynamic from 'next/dynamic';
import { useContext, useEffect } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { MotionItem } from '@/components/ui/motion-primitives';
import {
  ArrowRight,
  BookOpen,
  Calendar,
  CheckCircle2,
  CreditCard,
  FilePenLine,
  Flag,
  Headphones,
  Mic,
  Sparkles,
  Shield,
  Star,
  Timer,
  Wallet,
} from 'lucide-react';
import { Button, Card, CardContent, CardHeader, CardTitle } from '@/components/ui';
import { InlineAlert } from '@/components/ui/alert';
import {
  LearnerDashboardLoadingCard,
  LearnerPageHero,
  LearnerSurfaceCard,
} from '@/components/domain';
import { LearnerEmptyState } from '@/components/domain/learner-empty-state';
import { LearnerSkillSwitcher } from '@/components/domain/learner-skill-switcher';
import { CreditBalanceCard, hasVisibleCreditActivity } from '@/components/domain/billing/credit-balance-card';
import { AsyncStateWrapper } from '@/components/state';
import { OnboardingChecklist } from '@/components/onboarding/onboarding-checklist';
import { AppDownloadPromo, PostLoginAppModal } from '@/components/marketing/app-download-promo';
import { PlacementDashboardCard } from '@/components/placement/placement-dashboard-card';
import { AccessGrantedModal } from '@/components/domain/dashboard/access-granted-modal';
import { ActiveAccessSection } from '@/components/domain/dashboard/active-access-section';
import { AuthContext } from '@/contexts/auth-context';
import { useDashboardHome } from '@/lib/hooks/use-dashboard-home';
import {
  learnerGetScoringPolicy,
  fetchMyAiPackageCredits,
  fetchMyEntitlementSnapshot,
  fetchSubscriptionMe,
  type MyEntitlementSnapshot,
  type SubscriptionMe,
} from '@/lib/api';
import { queryKeys } from '@/lib/query/hooks';
import { calculateDaysLeft } from '@/lib/format-allowance';
import { formatMoney } from '@/lib/money';
import type { SubTest } from '@/lib/mock-data';
import type { LearnerSurfaceCardModel } from '@/lib/learner-surface';

const LearnerDashboardDetails = dynamic(
  () => import('@/components/learner/learner-dashboard-details').then((module) => module.LearnerDashboardDetails),
  {
    // The lower dashboard contains readiness, pronunciation, scoring, and
    // activity widgets. Keep that tree out of the mobile hydration critical
    // path; it is still rendered as soon as the deferred chunk is ready.
    ssr: false,
    loading: () => null,
  },
);

function hasLiveReadinessEvidence(readiness: ReturnType<typeof useDashboardHome>['data']['readiness']) {
  if (!readiness) return false;
  const source = readiness.evidence?.source;
  if (source === 'bootstrap' || source === 'no_evidence') return false;
  return readiness.subTests.length > 0;
}
function routeForTask(task: { route?: string; subTest: SubTest }) {
  return task.route ?? `/${task.subTest.toLowerCase()}`;
}

function taskAllowedByEntitlement(task: { subTest: SubTest }, entitlement: MyEntitlementSnapshot | null) {
  if (!entitlement) return true;
  const modules = new Set(entitlement.enabledModules.map((module) => module.toLowerCase()));
  if (modules.size === 0) return false;
  const subTest = task.subTest.toLowerCase();
  if (modules.has(subTest)) return true;
  return subTest === 'speaking' && modules.has('speakingsession');
}

function daysLeftLabel(value: string | null | undefined): string {
  // Shared semantics: calculateDaysLeft clamps to 0 once the end has passed, so 0 is "expired".
  const days = calculateDaysLeft(value);
  if (days === null) return 'Not scheduled';
  if (days === 0) return 'Expired';
  return days === 1 ? '1 day left' : `${days} days left`;
}

function subscriptionStatusLabel(subscription: SubscriptionMe | null, entitlement: MyEntitlementSnapshot | null) {
  if (subscription?.pausedUntil || entitlement?.isFrozen) return 'Paused';
  if (!subscription) return 'No active subscription';
  if (subscription.status === 'trialing') return 'Trial';
  if (subscription.status === 'past_due') return 'Past due';
  if (subscription.status === 'cancelled' || subscription.status === 'canceled') return 'Cancelled';
  if (subscription.status === 'active') return 'Active';
  if (subscription.status === 'expired') return 'Expired';
  return subscription.status ? subscription.status.replace(/_/g, ' ') : 'Active';
}

function subscriptionStatusClass(subscription: SubscriptionMe | null, entitlement: MyEntitlementSnapshot | null) {
  const status = subscriptionStatusLabel(subscription, entitlement).toLowerCase();
  if (status === 'active' || status === 'trial') return 'bg-success/10 text-success-strong';
  if (status === 'past due') return 'bg-warning/10 text-warning-strong';
  if (status === 'paused') return 'bg-warning/10 text-warning-strong';
  if (status === 'cancelled' || status === 'expired') return 'bg-danger/10 text-danger-strong';
  return 'bg-background-light text-muted';
}

function DashboardSubscriptionStrip({
  subscription,
  entitlement,
  isLoading,
  hasError,
  onReloadPaymentStatus,
}: {
  subscription: SubscriptionMe | null;
  entitlement: MyEntitlementSnapshot | null;
  isLoading: boolean;
  hasError: boolean;
  onReloadPaymentStatus?: () => void;
}) {
  const expiryDate = entitlement?.expiresAt ?? subscription?.nextRenewalAt ?? null;
  const planName = subscription?.planName ?? 'No active subscription';
  const statusLabel = subscriptionStatusLabel(subscription, entitlement);
  // The billing interval is an enum ("one_time"); show it as words, never the raw identifier.
  const intervalLabel = subscription ? subscription.interval.replace(/_/g, '-') : '';
  const priceLabel = subscription
    ? `${formatMoney(subscription.price, { currency: subscription.currency })} / ${intervalLabel}`
    : null;
  // An "unlimited" balance is stored as a very large sentinel number; learners see the word, not 1999998.
  const remainingLabel = (count: number, noun: string) => (count >= 100_000 ? `Unlimited ${noun}` : `${count} ${noun}`);
  const facts = [
    !isLoading && !hasError ? { icon: Timer, label: daysLeftLabel(expiryDate) } : null,
    priceLabel ? { icon: Wallet, label: priceLabel } : null,
    entitlement?.writingAssessmentsRemaining && entitlement.writingAssessmentsRemaining > 0
      ? { icon: FilePenLine, label: remainingLabel(entitlement.writingAssessmentsRemaining, 'writing') }
      : null,
    entitlement?.speakingSessionsRemaining && entitlement.speakingSessionsRemaining > 0
      ? { icon: Mic, label: remainingLabel(entitlement.speakingSessionsRemaining, 'speaking') }
      : null,
    // No legacy "AI credits" chip: entitlement.aiCreditsRemaining is never decremented on
    // spend, so it overstates the balance. The ledger-backed card below is authoritative.
    entitlement?.tutorBookUnlocked ? { icon: BookOpen, label: 'Tutor Book' } : null,
  ].filter(Boolean) as { icon: typeof Timer; label: string }[];

  return (
    <div
      // The loaded facts row is taller than the initial subscription label.
      // Reserve the common mobile footprint so live entitlement data cannot
      // push the action surface down and accumulate CLS during hydration.
      className="flex min-h-[104px] flex-col gap-2.5"
    >
      <div className="flex flex-wrap items-center gap-2">
        <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
          <CreditCard className="h-4 w-4" aria-hidden="true" />
        </span>
        <span className="min-w-0 flex-1 truncate text-sm font-bold text-navy">
          {isLoading ? 'Loading subscription…' : hasError ? 'Payment & subscription status unavailable' : planName}
        </span>
        {hasError && onReloadPaymentStatus ? (
          <button
            type="button"
            onClick={onReloadPaymentStatus}
            className="touch-expand shrink-0 rounded-md bg-lavender/60 px-2 py-1 text-xs font-semibold text-primary transition-colors hover:bg-lavender"
          >
            Reload payment status
          </button>
        ) : null}
        {!isLoading && !hasError ? (
          <span className={`shrink-0 rounded-full px-2 py-0.5 text-3xs font-bold uppercase tracking-wide ${subscriptionStatusClass(subscription, entitlement)}`}>
            {statusLabel}
          </span>
        ) : null}
      </div>

      {facts.length > 0 ? (
        <div className="grid grid-cols-2 gap-1.5 sm:grid-cols-3">
          {facts.map(({ icon: Icon, label }) => (
            <span
              key={label}
              className="flex min-w-0 items-center gap-1.5 rounded-lg bg-background-light px-2.5 py-1.5 text-2xs font-semibold text-navy ring-1 ring-border/70 transition-colors hoverable:bg-lavender/50 hoverable:ring-primary/25"
            >
              <Icon className="h-3.5 w-3.5 shrink-0 text-primary" aria-hidden="true" />
              {/* Wraps instead of cutting the text ("GBP 135.00 / one-ti…") in the narrow 2-column chips. */}
              <span className="min-w-0 break-words">{label}</span>
            </span>
          ))}
        </div>
      ) : null}

      {entitlement?.includesCompanion && !isLoading && !hasError ? (
        // Owner decision 3: eligible learners see the inclusion plainly, with a way in.
        <Link
          href="/companion"
          className="flex min-h-11 items-center gap-2 rounded-lg bg-lavender/60 px-2.5 py-1.5 text-xs font-semibold text-primary ring-1 ring-primary/20 transition-colors hover:bg-lavender"
        >
          <Sparkles className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          <span className="min-w-0">Includes Sami &mdash; your Personal OET Learning Companion</span>
        </Link>
      ) : null}

      <Link
        href="/catalog"
        className="touch-expand -mx-2 inline-flex items-center gap-1 self-start rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
      >
        See all catalog <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
      </Link>
    </div>
  );
}

export default function Dashboard() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const authContext = useContext(AuthContext);
  const queryClient = useQueryClient();
  const { data, error, reload, retryLabel, supportRef, status } = useDashboardHome();
  const purchaseSuccess = searchParams?.get('purchase') === 'success';
  const queryUserId = authContext?.user?.userId ?? 'current';
  const supplementalQueriesEnabled = authContext
    ? !authContext.loading && authContext.isAuthenticated
    : true;
  // Longer staleTimes below (vs. the 30-60s these used to carry) are safe
  // specifically because every mutation that actually changes this data
  // already invalidates its query key explicitly — see the purchase-success
  // effect a few lines down (entitlement/subscription/aiPackageCredits) —
  // and scoring policy is admin-configured, not learner-mutable. That
  // invalidation, not a short staleTime, is what keeps them correct; the
  // longer staleTime only stops an *unnecessary* background refetch of
  // still-valid data on every passive "leave and return to Dashboard".
  // studyPlan/readiness/dashboardHome (use-dashboard-home.ts) intentionally
  // keep their short staleTimes — those reflect the learner's own just-
  // completed practice and have no equivalent invalidation hook yet.
  const scoringPolicyQuery = useQuery({
    queryKey: queryKeys.dashboard.scoringPolicy(queryUserId),
    queryFn: learnerGetScoringPolicy,
    staleTime: 5 * 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const entitlementQuery = useQuery({
    queryKey: queryKeys.dashboard.entitlement(queryUserId),
    queryFn: fetchMyEntitlementSnapshot,
    staleTime: 2 * 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const subscriptionQuery = useQuery({
    queryKey: queryKeys.dashboard.subscription(queryUserId),
    queryFn: fetchSubscriptionMe,
    staleTime: 2 * 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const aiPackageCreditsQuery = useQuery({
    queryKey: queryKeys.dashboard.aiPackageCredits(queryUserId),
    queryFn: fetchMyAiPackageCredits,
    staleTime: 2 * 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const scoringPolicy = scoringPolicyQuery.data ?? null;
  const entitlement = entitlementQuery.data ?? null;
  const subscription = subscriptionQuery.data ?? null;
  const aiPackageCredits = aiPackageCreditsQuery.data ?? null;
  const subscriptionLoading = subscriptionQuery.isPending;
  const subscriptionError = Boolean(subscriptionQuery.error);
  const { home, profile, readiness, tasks, engagement, loadedAt } = data;
  const freeze = home?.freeze?.currentFreeze ?? null;

  const entitledTasks = tasks.filter((task) => taskAllowedByEntitlement(task, entitlement));
  const todayTasks = entitledTasks.filter((task) => task.section === 'today');
  const upcomingTasks = entitledTasks.filter((task) => task.section === 'thisWeek');
  const completedToday = todayTasks.filter((task) => task.status === 'completed').length;
  const nextAction = todayTasks.find((task) => task.status !== 'completed');
  const asyncStatus = status === 'loading' ? 'loading' : status === 'error' ? 'error' : status === 'partial' ? 'partial' : !profile ? 'empty' : 'success' as const;
  const liveReadiness = hasLiveReadinessEvidence(readiness) ? readiness : null;
  const readinessSubTests = liveReadiness?.subTests ?? [];
  const readinessAverage = readinessSubTests.length > 0
    ? Math.round(readinessSubTests.reduce((sum, subTest) => sum + subTest.readiness, 0) / readinessSubTests.length)
    : 0;
  const readinessRecentTrend = liveReadiness?.evidence?.recentTrend ?? 'Trend data will appear after more practice.';
  const readinessUpdatedAt = liveReadiness?.evidence?.lastUpdated ?? loadedAt;

  useEffect(() => {
    if (!purchaseSuccess || !supplementalQueriesEnabled) return;
    void Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.entitlement(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.subscription(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.aiPackageCredits(queryUserId) }),
    ]);
  }, [purchaseSuccess, queryClient, queryUserId, supplementalQueriesEnabled]);

  // Real count only — never default a missing value to 0 (owner rule: no fabricated state).
  const pendingReviewCount = home?.cards?.pendingExpertReviews?.count;

  const dashboardHeroHighlights = [
    {
      icon: Calendar,
      label: 'Exam target',
      value: home?.cards?.examDate?.value ?? profile?.examDate ?? 'Set your exam date',
    },
    {
      icon: Star,
      label: 'Pending reviews',
      value: pendingReviewCount != null ? `${pendingReviewCount} in progress` : '—',
    },
    {
      icon: CheckCircle2,
      label: "Today's plan",
      value: todayTasks.length > 0 ? `${completedToday}/${todayTasks.length} done` : 'No tasks scheduled',
    },
  ];

  const subTestIconMap: Record<string, typeof Sparkles> = {
    speaking: Mic,
    writing: FilePenLine,
    reading: BookOpen,
    listening: Headphones,
  };
  const nextActionSubTestIcon = nextAction
    ? subTestIconMap[nextAction.subTest.toLowerCase()] ?? BookOpen
    : BookOpen;

  const nextActionCard = nextAction
    ? ({
        kind: 'task',
        sourceType: 'backend_task',
        accent: 'primary',
        eyebrow: 'Recommended Next',
        eyebrowIcon: Sparkles,
        title: nextAction.title,
        description: nextAction.rationale || 'This is the next scheduled item from your live study plan.',
        metaItems: [
          { icon: Timer, label: nextAction.duration },
          { icon: nextActionSubTestIcon, label: nextAction.subTest },
        ],
        primaryAction: {
          label: 'Start Now',
          href: routeForTask(nextAction),
        },
      } satisfies LearnerSurfaceCardModel)
    : null;

  const nextMockRecommendation = home?.cards?.nextMockRecommendation;
  const nextMockCard: LearnerSurfaceCardModel | null = nextMockRecommendation
    ? {
    kind: 'navigation',
    sourceType: 'backend_summary',
    accent: 'navy',
    eyebrow: 'Mock Progression',
    eyebrowIcon: Flag,
    title: nextMockRecommendation.title,
    description: nextMockRecommendation.rationale,
    metaItems: [
      { icon: Calendar, label: home?.cards?.examDate?.value ?? 'Exam date not set' },
      ...(pendingReviewCount != null ? [{ icon: Star, label: `${pendingReviewCount} pending reviews` }] : []),
    ],
    primaryAction: {
      label: 'Open Mock Center',
      href: nextMockRecommendation.route ?? '/mocks',
    },
    secondaryAction: {
      label: 'View Study Plan',
      href: '/study-plan',
      variant: 'secondary',
    },
  }
    : null;

  return (
    <>
      <PostLoginAppModal />
      {/* One-time "Your access is now active" confirmation; acknowledged on the server, never browser storage. */}
      <AccessGrantedModal userId={queryUserId} enabled={supplementalQueriesEnabled} />
      {/* Keep the stable, useful dashboard context outside the authenticated
          data boundary. Slow critical API responses can fill the action
          cards below without leaving a learner staring at a full-page
          skeleton on mobile WebKit or a slower connection. The hero is the
          LCP element, so it never animates in. */}
      <div data-testid="learner-dashboard-hero">
        <LearnerPageHero
          eyebrow="Current Focus"
          icon={Sparkles}
          accent="primary"
          title="Keep today's priorities and exam signals in view"
          description="Decide your next action, check your readiness, and move forward with confidence."
          highlights={dashboardHeroHighlights}
          footer={(
            <DashboardSubscriptionStrip
              subscription={subscription}
              entitlement={entitlement}
              isLoading={subscriptionLoading}
              hasError={subscriptionError}
              onReloadPaymentStatus={() => void subscriptionQuery.refetch()}
            />
          )}
        />
      </div>

      {/* Every active course / package / Recalls / assessment entitlement, directly under the Primary strip.
          Primary stays a highlight, never a filter. Outside the data boundary so a slow dashboard feed never hides it. */}
      <ActiveAccessSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

      <AsyncStateWrapper
        status={asyncStatus}
        onRetry={reload}
        retryLabel={retryLabel}
        errorMessage={error ?? undefined}
        initial={false}
        partialMessage={error ? `${error}${supportRef ? ` Support ref ${supportRef}.` : ''}` : 'Some dashboard data could not be loaded right now. Your course access is active.'}
        loadingContent={(
          <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
            <LearnerDashboardLoadingCard />
          </div>
        )}
        emptyContent={
          <LearnerEmptyState
            icon={Sparkles}
            title="Welcome to your OET workspace"
            description="Complete onboarding to personalize your dashboard, or set goals first if you already know your exam target."
            primaryAction={{ label: 'Start Onboarding', href: '/onboarding' }}
            secondaryAction={{ label: 'Set Goals', href: '/goals' }}
          />
        }
      >
        {/* Same rhythm as the page flow; most important first: state that blocks
            practice, getting started, then the next action. */}
        <div className="learner-page-flow">
          {asyncStatus === 'success' && error ? (
            <InlineAlert
              variant="warning"
              dismissible
              action={(
                <Button type="button" variant="outline" size="sm" onClick={() => void reload()}>
                  {retryLabel}
                </Button>
              )}
            >
              {error}
              {supportRef ? ` Support ref ${supportRef}.` : ''} Course access is unaffected.
            </InlineAlert>
          ) : null}
          {purchaseSuccess ? (
            <InlineAlert variant="success">
              Payment received. Your plan, credits and access appear below once the purchase is confirmed.
            </InlineAlert>
          ) : null}
          {freeze ? (
            <Card className="border-warning/30 bg-warning/10">
              <CardHeader className="pb-3">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <p className="tile-label text-muted">Read-only mode</p>
                    <CardTitle className="mt-2 flex items-center gap-2 text-xl text-navy">
                      <Shield className="h-5 w-5 text-warning-strong" aria-hidden="true" />
                      Your account is currently frozen
                    </CardTitle>
                  </div>
                  <Button variant="outline" onClick={() => router.push('/freeze')}>
                    Open Freeze Center
                  </Button>
                </div>
              </CardHeader>
              <CardContent className="grid gap-3 sm:grid-cols-3">
                <div>
                  <p className="tile-label text-muted">Status</p>
                  <p className="mt-1 text-sm font-normal text-navy">{String(freeze.status ?? 'active')}</p>
                </div>
                <div>
                  <p className="tile-label text-muted">Started</p>
                  <p className="mt-1 text-sm font-normal text-navy">
                    {freeze.startedAt ? new Date(freeze.startedAt).toLocaleString() : 'Pending'}
                  </p>
                </div>
                <div>
                  <p className="tile-label text-muted">Ends</p>
                  <p className="mt-1 text-sm font-normal text-navy">
                    {freeze.endedAt ? new Date(freeze.endedAt).toLocaleString() : 'Not set'}
                  </p>
                </div>
              </CardContent>
            </Card>
          ) : null}

          <OnboardingChecklist />

          <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
            {nextActionCard ? (
              <MotionItem>
                <div data-tour="learner-dashboard-next-action" className="h-full">
                  <LearnerSurfaceCard card={nextActionCard} className="min-h-[260px]" />
                </div>
              </MotionItem>
            ) : null}
            {nextMockCard ? (
              <MotionItem delayIndex={1}>
                <LearnerSurfaceCard card={nextMockCard} className="min-h-[260px]" />
              </MotionItem>
            ) : null}
            {/* Self-gating: renders nothing unless the learner can open the test. */}
            <PlacementDashboardCard className="min-h-[260px]" />
            {!nextActionCard && !nextMockCard ? (
              <LearnerEmptyState
                className="lg:col-span-2"
                icon={Sparkles}
                title="No live dashboard priorities yet"
                description="Complete onboarding or open your study plan to create the evidence that powers next actions."
                primaryAction={{ label: 'Open Study Plan', href: '/study-plan' }}
              />
            ) : null}
          </div>

          <div data-tour="learner-dashboard-skills">
            <LearnerSkillSwitcher compact />
          </div>

          <LearnerDashboardDetails
            liveReadiness={liveReadiness}
            readinessAverage={readinessAverage}
            readinessRecentTrend={readinessRecentTrend}
            readinessUpdatedAt={readinessUpdatedAt}
            todayTasks={todayTasks}
            upcomingTasks={upcomingTasks}
            completedToday={completedToday}
            loadedAt={loadedAt}
            engagement={engagement}
            entitlement={entitlement}
            scoringPolicy={scoringPolicy}
            aiPackageCredits={aiPackageCredits}
          />

          {aiPackageCredits && hasVisibleCreditActivity(aiPackageCredits) ? (
            <CreditBalanceCard snapshot={aiPackageCredits} />
          ) : null}

          {/* Keep this optional marketing promotion below the complete
              dashboard content so it cannot compete with the first viewport
              for LCP or introduce a visible mobile layout shift. */}
          <AppDownloadPromo variant="banner" />
        </div>
      </AsyncStateWrapper>
    </>
  );
}
