'use client';

import { useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import Link from 'next/link';
import {
  ArrowRight,
  BookOpen,
  CheckCircle2,
  FilePenLine,
  Flag,
  Flame,
  Headphones,
  Mic,
  Timer,
  TrendingUp,
  Trophy,
} from 'lucide-react';
import { Button, Card, CardContent, CardHeader, CardLink, CardTitle, ProgressBar } from '@/components/ui';
import { LearnerSurfaceSectionHeader, ReadinessMeter, WeakestLinkCard } from '@/components/domain';
import { LearnerFreshnessIndicator } from '@/components/domain/learner-freshness-indicator';
import { PronunciationDashboardTile } from '@/components/domain/pronunciation';
import { SafeRichText } from '@/components/domain/grammar/grammar-content-renderer';
import { DashboardAddonsWidget } from '@/components/learner/dashboard-addons-widget';
import { ExtendAccessCta } from '@/components/learner/extend-access-cta';
import { MotionItem, MotionList } from '@/components/ui/motion-primitives';
import { CelebrationBurst } from '@/components/ui/celebration-burst';
import { CountUp } from '@/components/ui/count-up';
import { useIncreaseSinceLastVisit } from '@/hooks/use-increase-since-last-visit';
import { fetchPublicCatalog, type learnerGetScoringPolicy, type MyEntitlementSnapshot } from '@/lib/api';
import type { AiPackageCreditSnapshot } from '@/lib/billing-types';
import type { EngagementData } from '@/lib/hooks/use-dashboard-home';
import type { ReadinessData, StudyPlanTask, SubTest } from '@/lib/mock-data';
import type { PublicCatalogAddOnRow } from '@/lib/types/admin';

const SUBTEST_ICONS: Record<SubTest, React.ElementType> = {
  Writing: FilePenLine,
  Speaking: Mic,
  Reading: BookOpen,
  Listening: Headphones,
};

const SUBTEST_COLORS: Record<SubTest, string> = {
  Writing: 'text-skill-writing bg-skill-writing/10',
  Speaking: 'text-skill-speaking bg-skill-speaking/10',
  Reading: 'text-skill-reading bg-skill-reading/10',
  Listening: 'text-skill-listening bg-skill-listening/10',
};

const SUBTEST_SPINE: Record<SubTest, string> = {
  Writing: 'bg-skill-writing',
  Speaking: 'bg-skill-speaking',
  Reading: 'bg-skill-reading',
  Listening: 'bg-skill-listening',
};

function routeForTask(task: { route?: string; subTest: SubTest }) {
  return task.route ?? `/${task.subTest.toLowerCase()}`;
}

type LearnerDashboardDetailsProps = {
  liveReadiness: ReadinessData | null;
  readinessAverage: number;
  readinessRecentTrend: string;
  readinessUpdatedAt: string | null | undefined;
  todayTasks: StudyPlanTask[];
  upcomingTasks: StudyPlanTask[];
  completedToday: number;
  loadedAt: string | null;
  engagement: EngagementData | null;
  entitlement: MyEntitlementSnapshot | null;
  aiPackageCredits?: AiPackageCreditSnapshot | null;
  scoringPolicy: Awaited<ReturnType<typeof learnerGetScoringPolicy>> | null;
};

/**
 * Below-the-fold learner content is intentionally code-split from the initial
 * dashboard route. The hero, onboarding state, and action cards can hydrate
 * without parsing the full readiness, pronunciation, scoring, and activity
 * widget tree on mobile CPUs. This component still renders the complete
 * dashboard immediately after its small deferred chunk is available.
 */
export function LearnerDashboardDetails({
  liveReadiness,
  readinessAverage,
  readinessRecentTrend,
  readinessUpdatedAt,
  todayTasks,
  upcomingTasks,
  completedToday,
  loadedAt,
  engagement,
  entitlement,
  aiPackageCredits = null,
  scoringPolicy,
}: LearnerDashboardDetailsProps) {
  const router = useRouter();
  const streakUp = useIncreaseSinceLastVisit('oet_last_seen_streak', engagement?.currentStreak);
  const [scoringExpanded, setScoringExpanded] = useState(false);
  const [catalogAddOns, setCatalogAddOns] = useState<PublicCatalogAddOnRow[]>([]);
  const [catalogLoading, setCatalogLoading] = useState(false);
  const writingAddonsEnabled = entitlement?.writingAddonsEnabled ?? false;
  const speakingAddonsEnabled = entitlement?.speakingAddonsEnabled ?? false;
  const tutorBookDiscountEnabled = entitlement?.tutorBookDiscountEnabled ?? false;
  const anyAddonFlagOn = writingAddonsEnabled || speakingAddonsEnabled || tutorBookDiscountEnabled;

  useEffect(() => {
    if (!anyAddonFlagOn) return;

    let cancelled = false;
    setCatalogLoading(true);
    fetchPublicCatalog()
      .then((catalog) => {
        if (!cancelled) setCatalogAddOns(catalog.addOns ?? []);
      })
      .catch(() => {
        if (!cancelled) setCatalogAddOns([]);
      })
      .finally(() => {
        if (!cancelled) setCatalogLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [anyAddonFlagOn]);

  return (
    <div className="grid grid-cols-1 gap-6 lg:grid-cols-12">
      <div className="space-y-6 lg:col-span-8">
        <section data-tour="learner-dashboard-today">
          {/* The one "My Study Plan" entry (with its single call to action) sits above; this is only today's real task list. */}
          <LearnerSurfaceSectionHeader
            title="Today&apos;s Tasks"
            description={todayTasks.length > 0
              ? `${completedToday} of ${todayTasks.length} scheduled tasks completed.`
              : 'No tasks are scheduled for today.'}
            action={(
              <div className="flex flex-wrap items-center justify-between gap-2">
                <LearnerFreshnessIndicator updatedAt={loadedAt} source="loaded" staleAfterMinutes={30} />
              </div>
            )}
            className="mb-4"
          />

          <div className="flex flex-col gap-3">
            {todayTasks.length > 0 ? todayTasks.map((task, index) => {
              const Icon = SUBTEST_ICONS[task.subTest];
              const colorClass = SUBTEST_COLORS[task.subTest];
              const spineClass = SUBTEST_SPINE[task.subTest];
              const isComplete = task.status === 'completed';

              return (
                <MotionItem
                  key={task.id}
                  delayIndex={Math.min(index, 5)}
                  className={`group relative flex flex-col items-start justify-between gap-3 overflow-hidden rounded-2xl border bg-surface p-4 ps-5 shadow-sm transition-[border-color,box-shadow] duration-200 sm:flex-row sm:items-center ${
                    isComplete
                      ? 'border-border opacity-60'
                      : 'border-border/60 hover:border-border-hover hover:shadow-clinical'
                  }`}
                >
                  <span
                    aria-hidden="true"
                    className={`absolute inset-y-0 start-0 w-1.5 transition-colors ${isComplete ? 'bg-success/50' : spineClass}`}
                  />
                  <div className="flex min-w-0 items-center gap-4">
                    <div className={`flex h-11 w-11 items-center justify-center rounded-lg ${isComplete ? 'bg-success/10 text-success-strong' : colorClass}`}>
                      {isComplete ? <CheckCircle2 className="h-5 w-5" aria-hidden="true" /> : <Icon className="h-5 w-5" aria-hidden="true" />}
                    </div>
                    <div className="min-w-0">
                      <h3 className={`text-sm font-bold text-navy ${isComplete ? 'line-through' : ''}`}>{task.title}</h3>
                      <p className="text-xs text-muted">{task.duration} · {task.subTest}</p>
                    </div>
                  </div>
                  {!isComplete ? (
                    <Button
                      variant="primary"
                      size="sm"
                      onClick={() => router.push(routeForTask(task))}
                    >
                      Start <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
                    </Button>
                  ) : null}
                </MotionItem>
              );
            }) : null}
          </div>
        </section>

        {upcomingTasks.length > 0 ? (
          <section>
            <LearnerSurfaceSectionHeader
              eyebrow="This Week"
              title="What&apos;s coming up"
              description="See the work scheduled after today so you can plan ahead."
              className="mb-3"
            />
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              {upcomingTasks.map((task) => {
                const Icon = SUBTEST_ICONS[task.subTest];
                const colorClass = SUBTEST_COLORS[task.subTest];
                return (
                  <CardLink key={task.id} href={routeForTask(task)}>
                    <CardContent className="flex items-start gap-3 p-0">
                      <span className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-lg ${colorClass}`}>
                        <Icon className="h-4.5 w-4.5" aria-hidden="true" />
                      </span>
                      <div className="min-w-0">
                        <h4 className="truncate text-sm font-bold text-navy">{task.title}</h4>
                        <p className="mt-0.5 text-xs text-muted">{task.dueDate} · {task.duration}</p>
                      </div>
                    </CardContent>
                  </CardLink>
                );
              })}
            </div>
          </section>
        ) : null}

        <DashboardAddonsWidget
          writingAddonsEnabled={writingAddonsEnabled}
          speakingAddonsEnabled={speakingAddonsEnabled}
          tutorBookDiscountEnabled={tutorBookDiscountEnabled}
          addOns={catalogAddOns}
          loading={catalogLoading}
        />
      </div>

      <MotionList initial={false} layout={false} className="space-y-5 lg:col-span-4">
        {liveReadiness ? (
          <Card data-tour="learner-dashboard-readiness">
            <CardHeader>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <CardTitle>Test Readiness</CardTitle>
                <LearnerFreshnessIndicator updatedAt={readinessUpdatedAt} staleAfterMinutes={1440} />
              </div>
            </CardHeader>
            <CardContent className="flex flex-col items-center space-y-3 text-center">
              <ReadinessMeter value={readinessAverage} size={120} />
              <p className="flex items-center gap-1.5 text-sm font-semibold text-success-strong">
                <TrendingUp className="h-4 w-4 shrink-0" aria-hidden="true" />
                {readinessRecentTrend}
              </p>
              <div className="flex flex-wrap items-center justify-center gap-1.5">
                <span className="inline-flex items-center gap-1 rounded-full bg-background-light px-2.5 py-1 text-2xs font-semibold text-navy ring-1 ring-border/70">
                  <Timer className="h-3 w-3 text-primary" aria-hidden="true" />
                  {liveReadiness.weeksRemaining} weeks to exam
                </span>
                <span className="inline-flex items-center gap-1 rounded-full bg-background-light px-2.5 py-1 text-2xs font-semibold capitalize text-navy ring-1 ring-border/70">
                  <Flag className="h-3 w-3 text-primary" aria-hidden="true" />
                  {liveReadiness.overallRisk} risk
                </span>
              </div>
              <Link
                href="/readiness"
                prefetch={false}
                className="inline-flex items-center gap-1.5 text-xs font-bold text-primary hover:underline"
              >
                View full readiness centre <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
              </Link>
            </CardContent>
          </Card>
        ) : null}

        {liveReadiness ? (
          <Card>
            <CardHeader>
              <CardTitle>Skill Breakdown</CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              {liveReadiness.subTests.map((subTest) => (
                <div key={subTest.id}>
                  <div className="mb-1 flex items-center justify-between text-sm">
                    <span className="flex items-center gap-2 font-semibold text-navy">
                      <span
                        aria-hidden="true"
                        className={`h-2 w-2 shrink-0 rounded-full ${SUBTEST_SPINE[subTest.name as SubTest] ?? 'bg-muted'}`}
                      />
                      {subTest.name}
                    </span>
                    <span className="tabular-nums text-muted">
                      <CountUp value={subTest.readiness} suffix="%" />
                      <span className="text-muted/60"> · target {subTest.target}%</span>
                    </span>
                  </div>
                  <ProgressBar
                    value={subTest.readiness}
                    ariaLabel={`${subTest.name} readiness ${subTest.readiness}%`}
                    color={subTest.readiness >= subTest.target ? 'success' : subTest.readiness >= subTest.target - 15 ? 'primary' : 'danger'}
                  />
                </div>
              ))}
            </CardContent>
          </Card>
        ) : null}

        {liveReadiness && liveReadiness.blockers.length > 0 ? (
          <WeakestLinkCard
            criterion={liveReadiness.weakestLink}
            subtest={liveReadiness.subTests.find((subTest) => subTest.isWeakest)?.name ?? 'General'}
            description={liveReadiness.blockers[0].description}
          />
        ) : null}

        <PronunciationDashboardTile />
        <ExtendAccessCta
          hasEligibleSubscription={entitlement?.hasEligibleSubscription ?? false}
          expiresAt={entitlement?.expiresAt}
        />

        {scoringPolicy ? (
          <Card>
            <CardHeader>
              <div className="flex items-center justify-between gap-3">
                <CardTitle>
                  <BookOpen className="mr-1.5 inline-block h-4.5 w-4.5 text-primary" aria-hidden="true" />
                  How am I graded?
                </CardTitle>
                <Button variant="ghost" size="sm" aria-expanded={scoringExpanded} onClick={() => setScoringExpanded((value) => !value)}>
                  {scoringExpanded ? 'Hide' : 'Show'}
                </Button>
              </div>
            </CardHeader>
            {scoringExpanded ? (
              <CardContent className="space-y-3 text-sm text-muted">
                <SafeRichText markdown={scoringPolicy.bodyMarkdown} className="text-muted" />
                <p className="text-xs text-muted">Updated {new Date(scoringPolicy.updatedAt).toLocaleDateString()}</p>
              </CardContent>
            ) : null}
          </Card>
        ) : null}

        {engagement ? (
          <Card>
            <CardHeader>
              <CardTitle>
                <Flame className="mr-1.5 inline-block h-4.5 w-4.5 text-warning-strong" aria-hidden="true" />
                Practice Streak
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              <div className="flex items-center justify-between">
                <div className="relative text-center">
                  <div className="text-3xl font-bold text-warning-strong">
                    <CountUp value={engagement.currentStreak} />
                  </div>
                  <div className="text-xs text-muted">Day Streak</div>
                  {/* Real wins only: the streak grew since this device last saw it. */}
                  <CelebrationBurst active={streakUp} onceKey={`streak:${engagement.currentStreak}`} />
                </div>
                <div className="text-center">
                  <div className="flex items-center gap-1 text-lg font-bold tabular-nums text-warning-strong">
                    <Trophy className="h-4 w-4" aria-hidden="true" />
                    {engagement.longestStreak}
                  </div>
                  <div className="text-xs text-muted">Longest</div>
                </div>
              </div>

              <div>
                <p className="mb-2 eyebrow text-muted">This Week</p>
                <div className="grid grid-cols-7 gap-1.5">
                  {engagement.weeklyActivity.map((day, index, all) => {
                    const isToday = index === all.length - 1;
                    return (
                      <div
                        key={day.day}
                        title={day.day}
                        className={`flex h-9 items-center justify-center rounded-lg text-2xs font-bold uppercase transition-colors duration-200 ${
                          day.active
                            ? 'bg-warning-strong text-white shadow-sm'
                            : `bg-background-light text-muted/70 ${isToday ? 'ring-2 ring-inset ring-warning/60' : 'border border-border'}`
                        }`}
                      >
                        {day.day.slice(0, 1)}
                      </div>
                    );
                  })}
                </div>
              </div>

              <div className="grid grid-cols-2 gap-3">
                <div className="rounded-xl border border-border bg-background-light p-2.5 text-center">
                  <div className="flex items-center justify-center gap-1 text-sm font-bold tabular-nums text-navy">
                    <Timer className="h-3.5 w-3.5 text-warning-strong" aria-hidden="true" />
                    {Math.round(engagement.totalPracticeMinutes / 60)}h
                  </div>
                  <div className="text-2xs text-muted">Total Practice</div>
                </div>
                <div className="rounded-xl border border-border bg-background-light p-2.5 text-center">
                  <div className="text-sm font-bold tabular-nums text-navy"><CountUp value={engagement.totalPracticeSessions} /></div>
                  <div className="text-2xs text-muted">Sessions</div>
                </div>
              </div>
            </CardContent>
          </Card>
        ) : null}
      </MotionList>
    </div>
  );
}
