'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, BarChart3, Flame } from 'lucide-react';
import { fetchPerformance, type DailyLearningStreak, type SubtestPerformance } from '@/lib/api/performance';
import { queryKeys } from '@/lib/query/keys';
import { PerformanceStatusBadge, formatResultDate } from '@/components/domain/performance/performance-status';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

/** The real Daily Learning Streak: one number, derived from recorded study, identical on every surface. */
function StreakChip({ streak }: { streak: DailyLearningStreak }) {
  return (
    <p
      data-testid="daily-learning-streak"
      className="inline-flex flex-wrap items-center gap-x-2 gap-y-0.5 rounded-full bg-warning/10 px-3 py-1 text-xs font-bold text-warning-strong"
    >
      <Flame className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
      <span>
        {streak.current > 0
          ? `${plural(streak.current, 'day')} · Daily Learning Streak`
          : 'Start your Daily Learning Streak today'}
      </span>
      {streak.longest > streak.current ? (
        <span className="font-medium text-muted">Longest {plural(streak.longest, 'day')}</span>
      ) : null}
    </p>
  );
}

function ScoreCell({ item }: { item: SubtestPerformance }) {
  const { timeZone } = useLearnerTimeZone();
  if (!item.latest) {
    return <span className="text-muted" aria-label="No valid scored result yet">—</span>;
  }
  const date = formatResultDate(item.latest.at, timeZone);
  return (
    <span className="tabular-nums">
      <Link
        href={item.latest.href}
        title={date ? `${item.latest.title} · ${date}` : item.latest.title}
        className="font-bold text-navy hover:text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        {item.latest.display}
      </Link>
      {item.latest.note ? <span className="ms-1 text-3xs font-semibold uppercase text-muted">{item.latest.note}</span> : null}
    </span>
  );
}

/**
 * "My OET Performance": ONE small, live four-sub-test summary plus the real Daily Learning Streak, and a link to the full
 * Progress page. Every figure is the server's own count of recorded work; a sub-test without a valid scored result shows a
 * dash and "N/A", never a zero.
 */
export function OetPerformanceSection({ userId, enabled }: { userId: string; enabled: boolean }) {
  const query = useQuery({
    queryKey: queryKeys.dashboard.performance(userId),
    queryFn: fetchPerformance,
    // Results and the streak change the moment work is graded: never serve this from a stale cache.
    staleTime: 0,
    refetchOnMount: 'always',
    enabled,
  });
  const performance = query.data;

  return (
    <section
      aria-labelledby="oet-performance-heading"
      data-testid="oet-performance-section"
      className="mt-4 rounded-2xl border border-border bg-surface px-4 py-4 shadow-sm sm:px-5"
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
            <BarChart3 className="h-4 w-4" aria-hidden="true" />
          </span>
          <h2 id="oet-performance-heading" className="text-sm font-bold text-navy">
            My OET Performance
          </h2>
        </div>
        {performance ? <StreakChip streak={performance.streak} /> : null}
      </div>

      {query.isPending ? (
        <div className="mt-3 min-h-[200px] animate-pulse rounded-xl bg-background-light" aria-hidden="true" />
      ) : query.isError || !performance ? (
        <div className="mt-3 flex flex-wrap items-center gap-3 rounded-xl bg-background-light px-3 py-3 text-sm text-muted">
          <span className="min-w-0 flex-1">Your performance summary could not be loaded right now.</span>
          <button
            type="button"
            onClick={() => void query.refetch()}
            className="touch-expand shrink-0 rounded-lg px-3 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
          >
            Try again
          </button>
        </div>
      ) : (
        <>
          <div className="mt-3 overflow-x-auto">
            <table className="w-full min-w-[19rem] text-left text-sm">
              <caption className="sr-only">
                Completed tests, last valid score and goal status for each OET sub-test
              </caption>
              <thead>
                <tr className="border-b border-border text-2xs uppercase tracking-wide text-muted">
                  <th scope="col" className="py-2 pe-2 font-semibold">Sub-test</th>
                  <th scope="col" className="px-2 py-2 text-center font-semibold">Completed</th>
                  <th scope="col" className="px-2 py-2 font-semibold">Last valid score</th>
                  <th scope="col" className="py-2 ps-2 font-semibold">Goal / status</th>
                </tr>
              </thead>
              <tbody>
                {performance.subtests.map((item) => (
                  <tr
                    key={item.subtest}
                    data-testid={`performance-row-${item.subtest}`}
                    className="border-b border-border/60 last:border-0"
                  >
                    <th scope="row" className="py-2.5 pe-2 font-bold text-navy">{item.label}</th>
                    <td className="px-2 py-2.5 text-center tabular-nums text-navy">{item.completed}</td>
                    <td className="px-2 py-2.5"><ScoreCell item={item} /></td>
                    <td className="py-2.5 ps-2">
                      <div className="flex flex-col items-start gap-0.5">
                        <PerformanceStatusBadge status={item.status} compact />
                        {item.target != null ? (
                          <span className="text-3xs tabular-nums text-muted">Goal {item.target}</span>
                        ) : (
                          <Link href="/goals" className="text-3xs font-semibold text-primary hover:underline">
                            Set your goal
                          </Link>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <Link
            href="/progress"
            className="mt-3 inline-flex min-h-11 items-center gap-1.5 rounded-xl px-1 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            View Full Performance <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
          </Link>
        </>
      )}
    </section>
  );
}
