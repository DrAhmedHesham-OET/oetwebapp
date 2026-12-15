'use client';

import { useContext, useEffect } from 'react';
import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, Calendar, Flame, Hourglass, Target, TrendingUp } from 'lucide-react';
import { MotionSection } from '@/components/ui/motion-primitives';
import { AuthContext } from '@/contexts/auth-context';
import { fetchPerformance, type PartPracticeSummary, type SubtestPerformance } from '@/lib/api/performance';
import { analytics } from '@/lib/analytics';
import { queryKeys } from '@/lib/query/keys';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { LearnerPageHero } from '@/components/domain';
import { LearnerSkeleton } from '@/components/domain/learner-skeletons';
import { MiniTrend } from '@/components/domain/performance/mini-trend';
import { PerformanceStatusBadge, formatResultDate } from '@/components/domain/performance/performance-status';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { WeeklyRecommendationCard } from '@/components/domain/performance/weekly-recommendation-card';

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

function Stat({ label, value, hint }: { label: string; value: string; hint?: string | null }) {
  return (
    <div className="min-w-0 rounded-xl border border-border bg-background-light px-3 py-2">
      <p className="tile-label text-muted">{label}</p>
      <p className="mt-0.5 break-words text-lg font-bold tabular-nums text-navy">{value}</p>
      {hint ? <p className="text-2xs text-muted">{hint}</p> : null}
    </div>
  );
}

/** Part A / B / C practice with its OWN raw denominator. It is never converted into a 0-500 result. */
function PartPractice({ subtest }: { subtest: SubtestPerformance }) {
  const { timeZone } = useLearnerTimeZone();
  const parts: PartPracticeSummary[] = subtest.parts.filter((part) => part.completed > 0);
  if (parts.length === 0) return null;
  return (
    <div className="mt-4" data-testid={`progress-parts-${subtest.subtest}`}>
      <p className="tile-label text-muted">Part practice (marked out of its own questions)</p>
      <ul className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-3">
        {parts.map((part) => (
          <li key={part.part} className="min-w-0 rounded-xl border border-border bg-background-light px-3 py-2">
            <p className="text-sm font-bold text-navy">
              {part.label}
              <span className="ms-1 text-2xs font-normal text-muted">{plural(part.completed, 'practice')}</span>
            </p>
            {part.recent.length > 0 ? (
              <ul className="mt-1 space-y-0.5">
                {part.recent.map((result) => (
                  <li key={result.id} className="flex items-center justify-between gap-2 text-xs">
                    <Link
                      href={result.href}
                      className="min-w-0 truncate text-muted hover:text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                      title={result.title}
                    >
                      {formatResultDate(result.at, timeZone)}
                    </Link>
                    <span className="font-bold tabular-nums text-navy">{result.display}</span>
                  </li>
                ))}
              </ul>
            ) : (
              <p className="mt-1 text-2xs text-muted">No marked result yet.</p>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

/** One sub-test: how many tests were completed, the last five valid results (dated and clickable), latest, best and target. */
function SubtestSection({ subtest, delayIndex }: { subtest: SubtestPerformance; delayIndex: number }) {
  const { timeZone } = useLearnerTimeZone();
  const notes = [
    subtest.pending > 0 ? `${subtest.pending} awaiting a result` : null,
    subtest.failed > 0 ? `${subtest.failed} could not be graded` : null,
  ].filter(Boolean);

  return (
    <MotionSection delayIndex={delayIndex}>
      <Card padding="lg" id={subtest.subtest} data-testid={`progress-${subtest.subtest}`}>
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="min-w-0">
            <h2 className="text-lg font-bold text-navy">{subtest.label}</h2>
            <p className="mt-0.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted">
              <span>{plural(subtest.completed, subtest.subtest === 'listening' || subtest.subtest === 'reading' ? 'test' : 'attempt')} completed</span>
              {subtest.target != null ? (
                <span className="inline-flex items-center gap-1">
                  <Target className="h-3 w-3" aria-hidden="true" /> Your target {subtest.target}
                </span>
              ) : (
                <Link href="/goals" className="font-semibold text-primary hover:underline">
                  Set your target
                </Link>
              )}
            </p>
          </div>
          <div className="flex items-center gap-3">
            <MiniTrend
              recentNewestFirst={subtest.recent}
              target={subtest.target}
              label={`${subtest.label} trend`}
            />
            <PerformanceStatusBadge status={subtest.status} />
          </div>
        </div>

        <dl className="mt-3 grid grid-cols-3 gap-2">
          <Stat label="Completed" value={String(subtest.completed)} hint={notes.length > 0 ? notes.join(' · ') : null} />
          <Stat
            label="Latest"
            value={subtest.latest?.display ?? 'No score yet'}
            hint={subtest.latest ? [formatResultDate(subtest.latest.at, timeZone), subtest.latest.note].filter(Boolean).join(' · ') : null}
          />
          <Stat
            label="Best"
            value={subtest.best?.display ?? 'No score yet'}
            hint={subtest.best ? formatResultDate(subtest.best.at, timeZone) : null}
          />
        </dl>

        {subtest.recent.length > 0 ? (
          <div className="mt-4">
            <p className="tile-label text-muted">Last {subtest.recent.length === 1 ? 'valid result' : `${subtest.recent.length} valid results`}</p>
            <ol className="mt-2 divide-y divide-border/60 rounded-xl border border-border">
              {subtest.recent.map((result) => (
                <li key={result.id}>
                  <Link
                    href={result.href}
                    className="flex min-h-11 flex-wrap items-center justify-between gap-x-3 gap-y-0.5 px-3 py-2 text-sm hover:bg-background-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
                  >
                    <span className="min-w-0">
                      <span className="block truncate font-semibold text-navy">{result.title}</span>
                      <span className="block text-2xs text-muted">
                        {[formatResultDate(result.at, timeZone), result.detail ? `Marks ${result.detail}` : null, result.note].filter(Boolean).join(' · ')}
                      </span>
                    </span>
                    <span className="flex items-center gap-2">
                      <span className="font-bold tabular-nums text-navy">{result.display}</span>
                      {result.grade ? <span className="rounded-full bg-lavender px-2 py-0.5 text-2xs font-bold text-primary">Grade {result.grade}</span> : null}
                      <ArrowRight className="h-3.5 w-3.5 text-muted rtl:rotate-180" aria-hidden="true" />
                    </span>
                  </Link>
                </li>
              ))}
            </ol>
          </div>
        ) : (
          <div className="mt-4 flex flex-wrap items-center justify-between gap-3 rounded-xl bg-background-light px-3 py-3">
            <p className="min-w-0 flex-1 text-sm text-muted">
              No valid scored result yet. Complete a full {subtest.label} {subtest.subtest === 'writing' ? 'letter' : subtest.subtest === 'speaking' ? 'session' : 'test'} and your result will appear here straight away.
            </p>
            <Link
              href={subtest.practiceHref}
              className="inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              Open {subtest.label} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            </Link>
          </div>
        )}

        <PartPractice subtest={subtest} />

        {subtest.weakAreas.length > 0 ? (
          <p className="mt-3 text-xs text-navy">
            <span className="font-semibold">Weak areas: </span>
            {subtest.weakAreas.join(' · ')}
          </p>
        ) : null}
      </Card>
    </MotionSection>
  );
}

export default function ProgressDashboard() {
  const authContext = useContext(AuthContext);
  const queryUserId = authContext?.user?.userId ?? 'current';
  const queriesEnabled = authContext ? !authContext.loading && authContext.isAuthenticated : true;

  // The one performance picture (the same query as the dashboard summary). Results and the streak change the moment work is
  // graded, so this is never served from a stale cache.
  const query = useQuery({
    queryKey: queryKeys.dashboard.performance(queryUserId),
    queryFn: fetchPerformance,
    staleTime: 0,
    refetchOnMount: 'always',
    enabled: queriesEnabled,
  });
  const performance = query.data;
  const heroPendingValue = query.isError ? 'Not available' : 'Loading…';

  useEffect(() => {
    analytics.track('progress_viewed');
  }, []);

  return (
    <>
      <LearnerPageHero
        eyebrow="Your Progress"
        icon={TrendingUp}
        accent="primary"
        title="Your actual exams and results"
        description="Every result here is counted from your completed tests and released results, and compared with your own targets."
        highlights={[
          { icon: Calendar, label: 'Exam date', value: performance ? formatExamDate(performance.examDate) : heroPendingValue },
          {
            icon: Hourglass,
            label: 'Days remaining',
            value: performance
              ? performance.daysToExam == null ? 'Set your exam date' : plural(performance.daysToExam, 'day')
              : heroPendingValue,
          },
          {
            icon: Flame,
            label: 'Daily Learning Streak',
            value: performance ? plural(performance.streak.current, 'day') : heroPendingValue,
          },
        ]}
      />

      {query.isPending && queriesEnabled ? <LearnerSkeleton variant="chart-panel" /> : null}

      {query.isError ? (
        <InlineAlert
          variant="error"
          action={<Button size="sm" variant="outline" onClick={() => void query.refetch()}>Retry</Button>}
        >
          Your progress could not be loaded right now. Please try again.
        </InlineAlert>
      ) : null}

      {performance ? (
        <>
          {performance.readiness.status !== 'target_met' ? (
            <MotionSection delayIndex={0}>
              <Card padding="lg" data-testid="progress-readiness">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="min-w-0">
                    <p className="tile-label text-muted">Where you stand</p>
                    <p className="mt-1 text-sm font-semibold text-navy">{performance.readiness.headline}</p>
                  </div>
                  <Link
                    href="/readiness"
                    className="inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                  >
                    Readiness details <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
                  </Link>
                </div>
              </Card>
            </MotionSection>
          ) : null}

          {performance.subtests.map((subtest, index) => (
            <SubtestSection key={subtest.subtest} subtest={subtest} delayIndex={index + 1} />
          ))}

          <MotionSection delayIndex={5}>
            <WeeklyRecommendationCard recommendation={performance.weeklyRecommendation} />
          </MotionSection>
        </>
      ) : null}
    </>
  );
}
