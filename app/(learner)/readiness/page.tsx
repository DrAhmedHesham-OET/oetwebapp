'use client';

import { useContext, useEffect } from 'react';
import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, Calendar, ClipboardCheck, Hourglass, Info, ShieldCheck, Target } from 'lucide-react';
import { Card } from '@/components/ui/card';
import { ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { LearnerPageHero } from '@/components/domain';
import { PerformanceStatusBadge, formatResultDate } from '@/components/domain/performance/performance-status';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { WeeklyRecommendationCard } from '@/components/domain/performance/weekly-recommendation-card';
import { AuthContext } from '@/contexts/auth-context';
import { fetchReadiness, type ReadinessSubtestView } from '@/lib/api/readiness';
import { analytics } from '@/lib/analytics';
import { queryKeys } from '@/lib/query/keys';

function plural(count: number, noun: string) {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

function formatExamDate(value: string | null): string {
  if (!value) return 'Set your exam date';
  const date = new Date(`${value}T00:00:00`);
  return Number.isNaN(date.getTime())
    ? 'Set your exam date'
    : date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

function SubtestCard({ subtest }: { subtest: ReadinessSubtestView }) {
  const { timeZone } = useLearnerTimeZone();
  const date = formatResultDate(subtest.latestAt, timeZone);
  return (
    <Card padding="lg" data-testid={`readiness-${subtest.code}`} className="h-full">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h3 className="text-base font-bold text-navy">{subtest.name}</h3>
        <PerformanceStatusBadge status={subtest.status} />
      </div>

      <dl className="mt-3 grid grid-cols-2 gap-2 text-sm">
        <div className="min-w-0">
          <dt className="tile-label text-muted">Latest valid result</dt>
          <dd className="mt-0.5 font-bold tabular-nums text-navy">
            {subtest.latestDisplay ?? 'None yet'}
            {subtest.provisional && subtest.latestDisplay ? <span className="ms-1 text-3xs font-semibold uppercase text-muted">Provisional</span> : null}
          </dd>
          {date ? <dd className="text-2xs text-muted">{date}</dd> : null}
        </div>
        <div className="min-w-0">
          <dt className="tile-label text-muted">Your target</dt>
          <dd className="mt-0.5 font-bold tabular-nums text-navy">
            {subtest.target != null ? (
              <span className="inline-flex items-center gap-1"><Target className="h-3.5 w-3.5 text-primary" aria-hidden="true" />{subtest.target}</span>
            ) : (
              <Link href="/goals" className="text-primary hover:underline">Set your target</Link>
            )}
          </dd>
        </div>
      </dl>

      <p className="mt-3 text-xs text-muted">
        {subtest.scored > 0
          ? `${plural(subtest.scored, 'valid result')} from ${plural(subtest.completed, 'completed attempt')}.`
          : subtest.completed > 0
            ? `${plural(subtest.completed, 'completed attempt')}, none with a valid score yet.`
            : 'No completed attempt yet.'}
        {subtest.pending > 0 ? ` ${subtest.pending} awaiting a result.` : ''}
      </p>

      <Link
        href={subtest.practiceHref}
        className="mt-2 inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        Open {subtest.name} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
      </Link>
    </Card>
  );
}

/**
 * Readiness is evidence, not a forecast. Each sub-test reads Target met, Below target or Insufficient evidence from the
 * learner's own Goals target and only valid scored results. The 0-100 gauge, the fixed 70% bars and the target-date probability
 * are retired: none of them was validated, and an unscored sub-test must never read as an alarming number.
 */
export default function ReadinessCenter() {
  const authContext = useContext(AuthContext);
  const userId = authContext?.user?.userId ?? 'current';
  const enabled = authContext ? !authContext.loading && authContext.isAuthenticated : true;
  const query = useQuery({
    queryKey: queryKeys.readiness.self(userId),
    queryFn: fetchReadiness,
    // Computed live on the server: a grade that has just landed must show on the next read.
    staleTime: 0,
    refetchOnMount: 'always',
    enabled,
  });
  const data = query.data;
  const heroPendingValue = query.isError ? 'Not available' : 'Loading…';

  useEffect(() => {
    analytics.track('readiness_viewed');
  }, []);

  return (
    <>
      <LearnerPageHero
        eyebrow="Readiness Centre"
        icon={ShieldCheck}
        accent="primary"
        title="Where you stand against your targets"
        description="Compared with your own target scores, using only results that have a valid score."
        highlights={[
          { icon: Calendar, label: 'Exam date', value: data ? formatExamDate(data.targetDate) : heroPendingValue },
          {
            icon: Hourglass,
            label: 'Days remaining',
            value: data ? (data.daysToExam == null ? 'Set your exam date' : plural(data.daysToExam, 'day')) : heroPendingValue,
          },
          { icon: ClipboardCheck, label: 'Overall', value: data ? data.overallStatusLabel : heroPendingValue },
        ]}
      />

      {query.isPending && enabled ? (
        <div className="grid grid-cols-1 gap-4 md:grid-cols-2" aria-hidden="true">
          {[0, 1, 2, 3].map((index) => <Skeleton key={index} className="h-44 rounded-2xl" />)}
        </div>
      ) : null}

      {query.isError ? (
        <ErrorState
          title="Could not load readiness"
          message="Your readiness could not be loaded right now. Please try again."
          retryLabel="Try again"
          onRetry={() => void query.refetch()}
        />
      ) : null}

      {data ? (
        <>
          <MotionSection delayIndex={0}>
            <Card padding="lg" data-testid="readiness-overall">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div className="min-w-0">
                  <p className="tile-label text-muted">Overall</p>
                  <p className="mt-1 text-base font-bold text-navy">{data.headline}</p>
                </div>
                <PerformanceStatusBadge status={data.overallStatus} />
              </div>
              <p className="mt-3 flex items-start gap-2 text-xs text-muted">
                <Info className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden="true" />
                <span>
                  This is a status from your own results, not a prediction. A numerical readiness score will only appear once it
                  has been independently validated.
                </span>
              </p>
            </Card>
          </MotionSection>

          <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
            {data.subTests.map((subtest, index) => (
              <MotionItem key={subtest.code} delayIndex={index}>
                <SubtestCard subtest={subtest} />
              </MotionItem>
            ))}
          </div>

          {data.actions.length > 0 ? (
            <MotionSection delayIndex={2}>
              <Card padding="lg" data-testid="readiness-actions">
                <p className="tile-label text-muted">What to do next</p>
                <ul className="mt-2 divide-y divide-border/60">
                  {data.actions.map((action) => (
                    <li key={action.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 py-2.5">
                      <div className="min-w-0 flex-1">
                        <p className="text-sm font-bold text-navy">{action.title}</p>
                        <p className="text-xs text-muted">{action.description}</p>
                      </div>
                      <Link
                        href={action.actionHref}
                        className="inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                      >
                        {action.actionLabel} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
                      </Link>
                    </li>
                  ))}
                </ul>
              </Card>
            </MotionSection>
          ) : null}

          <MotionSection delayIndex={3}>
            <WeeklyRecommendationCard recommendation={data.weeklyRecommendation} />
          </MotionSection>
        </>
      ) : null}
    </>
  );
}
