'use client';

import dynamic from 'next/dynamic';
import { useContext, useEffect } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { MotionItem } from '@/components/ui/motion-primitives';
import {
  BookOpen,
  Calendar,
  CheckCircle2,
  FilePenLine,
  Flag,
  Headphones,
  Mic,
  Sparkles,
  Shield,
  Star,
  Timer,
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
import { AccessGrantedModal } from '@/components/domain/dashboard/access-granted-modal';
import { ActiveAccessSection } from '@/components/domain/dashboard/active-access-section';
import { StudyPlanSection } from '@/components/domain/dashboard/study-plan-section';
import { AuthContext } from '@/contexts/auth-context';
import { useDashboardHome } from '@/lib/hooks/use-dashboard-home';
import {
  learnerGetScoringPolicy,
  fetchMyAiPackageCredits,
  fetchMyEntitlementSnapshot,
  type MyEntitlementSnapshot,
} from '@/lib/api';
import { queryKeys } from '@/lib/query/hooks';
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
  const aiPackageCreditsQuery = useQuery({
    queryKey: queryKeys.dashboard.aiPackageCredits(queryUserId),
    queryFn: fetchMyAiPackageCredits,
    staleTime: 2 * 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const scoringPolicy = scoringPolicyQuery.data ?? null;
  const entitlement = entitlementQuery.data ?? null;
  const aiPackageCredits = aiPackageCreditsQuery.data ?? null;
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
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.activeAccess(queryUserId) }),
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
        />
      </div>

      {/* ONE always-present package card: the Admin-designated Primary featured with its genuine details, every other
          active product as a compact row. Primary stays a role, never a filter. Outside the data boundary so a slow
          dashboard feed never hides it. */}
      <ActiveAccessSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

      {/* ONE concise Study Plan entry with one dynamic call to action and a verified progress summary. */}
      <StudyPlanSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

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

          {/* The free placement test lives in the side menu (and keeps its own routes); it no longer takes dashboard space. */}
          {nextActionCard || nextMockCard ? (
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
            </div>
          ) : null}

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
