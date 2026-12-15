'use client';

import { useContext, useEffect } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { MotionItem } from '@/components/ui/motion-primitives';
import {
  BookOpen,
  Calendar,
  CheckCircle2,
  FilePenLine,
  Headphones,
  Hourglass,
  Mic,
  Shield,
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
import { AllowanceSummary } from '@/components/domain/billing/allowance-summary';
import { CreditBalanceCard, hasVisibleCreditActivity } from '@/components/domain/billing/credit-balance-card';
import { BundleUpgradeActions } from '@/components/domain/catalog/bundle-upgrade-actions';
import { AsyncStateWrapper } from '@/components/state';
import { OnboardingChecklist } from '@/components/onboarding/onboarding-checklist';
import { AppDownloadPromo, PostLoginAppModal } from '@/components/marketing/app-download-promo';
import { AccessGrantedModal } from '@/components/domain/dashboard/access-granted-modal';
import { ActiveAccessSection } from '@/components/domain/dashboard/active-access-section';
import { FreePracticeCompactStatus } from '@/components/domain/dashboard/free-practice-compact-status';
import { FreeTrialWelcomeCard } from '@/components/domain/dashboard/free-trial-welcome-card';
import { OetPerformanceSection } from '@/components/domain/dashboard/oet-performance-section';
import { PracticeOffersSection } from '@/components/domain/dashboard/practice-offers-section';
import { StudyPlanSection } from '@/components/domain/dashboard/study-plan-section';
import { ExtendAccessCta } from '@/components/learner/extend-access-cta';
import { AuthContext } from '@/contexts/auth-context';
import { useDashboardHome } from '@/lib/hooks/use-dashboard-home';
import {
  fetchMyAiPackageCredits,
  fetchMyEntitlementSnapshot,
  type MyEntitlementSnapshot,
} from '@/lib/api';
import { fetchMyActiveAccess } from '@/lib/api/access-activations';
import { fetchStudyPlanSummary } from '@/lib/api/study-plan';
import { queryKeys } from '@/lib/query/hooks';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { ResumeWritingBanner } from '@/components/domain/writing/ResumeWritingBanner';
import type { SubTest } from '@/lib/mock-data';
import type { LearnerSurfaceCardModel } from '@/lib/learner-surface';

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

function formatExamDate(value: string | null | undefined): string | null {
  if (!value) return null;
  const date = new Date(`${value}T00:00:00`);
  return Number.isNaN(date.getTime())
    ? null
    : date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

export default function Dashboard() {
  const router = useRouter();
  const { formatLocale } = useLearnerTimeZone();
  const searchParams = useSearchParams();
  const authContext = useContext(AuthContext);
  const queryClient = useQueryClient();
  const { data, error, reload, retryLabel, supportRef, status } = useDashboardHome();
  const purchaseSuccess = searchParams?.get('purchase') === 'success';
  const queryUserId = authContext?.user?.userId ?? 'current';
  const supplementalQueriesEnabled = authContext
    ? !authContext.loading && authContext.isAuthenticated
    : true;
  // Entitlement and credits keep their longer staleTimes because every mutation that changes them (a purchase) invalidates
  // the key explicitly (see the purchase-success effect below). The learner's own RESULTS, streak and plan summary are the
  // opposite: they change the moment work is graded, so those queries (My OET Performance, My Study Plan) never use a stale
  // cache; they refetch on every mount.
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
  // The same query (same key) as the "My Study Plan" section: the exam date and days remaining are the server's confirmed
  // values, never a placeholder date stamped at onboarding.
  const planSummaryQuery = useQuery({
    queryKey: queryKeys.dashboard.studyPlanSummary(queryUserId),
    queryFn: fetchStudyPlanSummary,
    staleTime: 0,
    refetchOnMount: 'always',
    enabled: supplementalQueriesEnabled,
  });
  const entitlement = entitlementQuery.data ?? null;
  const aiPackageCredits = aiPackageCreditsQuery.data ?? null;
  const planSummary = planSummaryQuery.data ?? null;
  const { home, profile, tasks } = data;
  const freeze = home?.freeze?.currentFreeze ?? null;

  const entitledTasks = tasks.filter((task) => taskAllowedByEntitlement(task, entitlement));
  const todayTasks = entitledTasks.filter((task) => task.section === 'today');
  const completedToday = todayTasks.filter((task) => task.status === 'completed').length;
  const nextAction = todayTasks.find((task) => task.status !== 'completed');
  const asyncStatus = status === 'loading' ? 'loading' : status === 'error' ? 'error' : status === 'partial' ? 'partial' : !profile ? 'empty' : 'success' as const;

  useEffect(() => {
    if (!purchaseSuccess || !supplementalQueriesEnabled) return;
    void Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.entitlement(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.subscription(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.activeAccess(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.aiPackageCredits(queryUserId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboard.practiceOffers(queryUserId) }),
    ]);
  }, [purchaseSuccess, queryClient, queryUserId, supplementalQueriesEnabled]);

  const examDateLabel = formatExamDate(planSummary?.examDate) ?? 'Set your exam date';
  const daysRemaining = planSummary?.daysToExam;
  const daysRemainingLabel = planSummary == null
    ? 'Not available'
    : daysRemaining == null
      ? 'Set your exam date'
      : daysRemaining === 0
        ? 'Exam today'
        : `${daysRemaining} ${daysRemaining === 1 ? 'day' : 'days'}`;

  // Current Focus: exam date, days remaining and today's plan. No reviewer analytics here: grading status for Writing and
  // Speaking lives in My Assessments / Submission History.
  const dashboardHeroHighlights = [
    {
      icon: Calendar,
      label: 'Exam date',
      value: examDateLabel,
    },
    {
      icon: Hourglass,
      label: 'Days remaining',
      value: daysRemainingLabel,
    },
    {
      icon: CheckCircle2,
      label: "Today's plan",
      value: todayTasks.length > 0 ? `${completedToday}/${todayTasks.length} done` : 'No tasks scheduled',
    },
  ];

  const subTestIconMap: Record<string, typeof BookOpen> = {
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
        eyebrowIcon: Calendar,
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

  // Hand-off 11 Dec 2026 (section 04): a learner with usable paid access sees "My Active Courses & Packages" first, then a compact
  // Free Practice status, then Current Focus and Recommended Next. Everyone else (an eligible free learner, a learner whose access
  // is still loading) keeps the original order with the prominent free-credits offer. The same server list feeds both.
  const activeAccessQuery = useQuery({
    queryKey: queryKeys.dashboard.activeAccess(queryUserId),
    queryFn: fetchMyActiveAccess,
    staleTime: 60_000,
    enabled: supplementalQueriesEnabled,
  });
  const paidAccessFirst = (activeAccessQuery.data?.count ?? 0) > 0;

  const heroBlock = (
    <>
        {/* Keep the stable, useful dashboard context outside the authenticated
            data boundary. Slow critical API responses can fill the action
            cards below without leaving a learner staring at a full-page
            skeleton on mobile WebKit or a slower connection. The hero is the
            LCP element, so it never animates in. */}
        <div data-testid="learner-dashboard-hero">
          <LearnerPageHero
            eyebrow="Current Focus"
            icon={Hourglass}
            accent="primary"
            title="Your exam countdown and today's plan"
            description="See how long you have and what to do next."
            highlights={dashboardHeroHighlights}
          />
        </div>
    </>
  );

  const mainFlowBlock = (
    <>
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
              icon={BookOpen}
              title="Welcome to your OET workspace"
              description="Complete onboarding to personalize your dashboard, or set goals first if you already know your exam target."
              primaryAction={{ label: 'Start Onboarding', href: '/onboarding' }}
              secondaryAction={{ label: 'Set Goals', href: '/goals' }}
            />
          }
        >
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
                      {freeze.startedAt ? formatLocale(freeze.startedAt, 'dateTime') : 'Pending'}
                    </p>
                  </div>
                  <div>
                    <p className="tile-label text-muted">Ends</p>
                    <p className="mt-1 text-sm font-normal text-navy">
                      {freeze.endedAt ? formatLocale(freeze.endedAt, 'dateTime') : 'Not set'}
                    </p>
                  </div>
                </CardContent>
              </Card>
            ) : null}

            <OnboardingChecklist />

            {/* The free placement test lives in the side menu (and keeps its own routes); it no longer takes dashboard space. */}
            {nextActionCard ? (
              <MotionItem>
                <div data-tour="learner-dashboard-next-action" className="h-full">
                  <LearnerSurfaceCard card={nextActionCard} className="min-h-[200px]" />
                </div>
              </MotionItem>
            ) : null}
          </div>
        </AsyncStateWrapper>
    </>
  );

  const activeAccessBlock = (
    <>
        {/* ONE always-present package card: the Admin-designated Primary featured with its genuine details, every other
            active product as a compact row. Primary stays a role, never a filter. Outside the data boundary so a slow
            dashboard feed never hides it. */}
        <ActiveAccessSection userId={queryUserId} enabled={supplementalQueriesEnabled} />
    </>
  );

  return (
    <>
      <PostLoginAppModal />
      {/* One-time "Your access is now active" confirmation; acknowledged on the server, never browser storage. */}
      <AccessGrantedModal userId={queryUserId} enabled={supplementalQueriesEnabled} />
      {paidAccessFirst ? (
        <>
          {activeAccessBlock}
          <FreePracticeCompactStatus />
          <div className="mt-4">{heroBlock}</div>
          {mainFlowBlock}
        </>
      ) : (
        <>
          {heroBlock}
          {/* One-time Free Practice Trial welcome card (owner specification 8 Dec 2026): only while one-time mode is live and the
              account has a trial; outside the data boundary so a slow dashboard feed never hides it. */}
          <FreeTrialWelcomeCard />
          {mainFlowBlock}
          {activeAccessBlock}
        </>
      )}

      {/* "Continue where you left off": the Writing hub's own resume pointer (unsaved draft or retryable letter). It renders
          nothing when there is nothing to resume (owner mobile plan 14 Dec 2026, Phase 4). */}
      {supplementalQueriesEnabled ? <ResumeWritingBanner /> : null}

      {/* A held Full / Crash bundle that can be upgraded: one button per next tier, the server prices the difference. */}
      <BundleUpgradeActions userId={queryUserId} enabled={supplementalQueriesEnabled} />

      {/* ONE concise Study Plan entry with the plan's actual status and one dynamic call to action. */}
      <StudyPlanSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

      {/* ONE small, live four-sub-test summary plus the real Daily Learning Streak. */}
      <OetPerformanceSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

      {/* Three live-catalogue products and one link to the Individual Skill Packages; ownership and eligibility decided server-side. */}
      <PracticeOffersSection userId={queryUserId} enabled={supplementalQueriesEnabled} />

      <div className="learner-page-flow mt-4">
        <ExtendAccessCta
          hasEligibleSubscription={entitlement?.hasEligibleSubscription ?? false}
          expiresAt={entitlement?.expiresAt}
        />

        {/* Two allowances, never mixed: Personal expert feedback (fixed letters and private session) and Website
            practice (Writing assessments, Speaking cards, Listening and Reading exams). */}
        <AllowanceSummary entitlement={entitlement} credits={aiPackageCredits} examMode={profile?.targetExamMode} />

        {aiPackageCredits && hasVisibleCreditActivity(aiPackageCredits) ? (
          <CreditBalanceCard
            snapshot={aiPackageCredits}
            title="Website practice credit details"
            examMode={profile?.targetExamMode}
          />
        ) : null}

        {/* Keep this optional marketing promotion below the complete
            dashboard content so it cannot compete with the first viewport
            for LCP or introduce a visible mobile layout shift. */}
        <AppDownloadPromo variant="banner" />
      </div>
    </>
  );
}
