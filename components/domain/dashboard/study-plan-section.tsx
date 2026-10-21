'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, CalendarCheck, Minus, TrendingDown, TrendingUp } from 'lucide-react';
import {
  fetchStudyPlanSummary,
  type StudyPlanSubtestProgress,
  type StudyPlanSummary,
} from '@/lib/api/study-plan';
import { queryKeys } from '@/lib/query/keys';

const STATE_BADGE: Record<StudyPlanSummary['state'], { label: string; className: string }> = {
  not_set_up: { label: 'Not set up', className: 'bg-warning/10 text-warning-strong' },
  plan_pending: { label: 'Preparing', className: 'bg-lavender text-primary' },
  ready: { label: 'Plan ready', className: 'bg-success/10 text-success-strong' },
};

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

function describe(summary: StudyPlanSummary): string {
  if (summary.state === 'not_set_up') {
    return 'Add your exam date, target scores and weekly availability to create your personal plan.';
  }
  if (summary.state === 'plan_pending') {
    return 'Your goals are saved. Your plan is being prepared and will be ready to open shortly.';
  }
  const parts = [
    summary.daysToExam != null
      ? summary.daysToExam === 0
        ? 'Exam today'
        : `Exam in ${plural(summary.daysToExam, 'day')}`
      : null,
    summary.planItemsTotal > 0 ? `${summary.planItemsCompleted} of ${plural(summary.planItemsTotal, 'task')} done` : null,
  ].filter(Boolean);
  return parts.length > 0 ? parts.join(' · ') : 'Your personal plan is ready.';
}

function TrendIcon({ trend }: { trend: StudyPlanSubtestProgress['trend'] }) {
  if (trend === 'improving') return <TrendingUp className="h-3.5 w-3.5 text-success-strong" aria-label="Improving" />;
  if (trend === 'declining') return <TrendingDown className="h-3.5 w-3.5 text-danger-strong" aria-label="Declining" />;
  if (trend === 'steady') return <Minus className="h-3.5 w-3.5 text-muted" aria-label="Steady" />;
  return null;
}

/** One short, verified line per subtest. Only counted records appear; nothing is estimated. */
function ProgressChip({ item }: { item: StudyPlanSubtestProgress }) {
  const notes = [
    item.pending > 0 ? `${item.pending} awaiting result` : null,
    item.failed > 0 ? `${item.failed} could not be graded` : null,
  ].filter(Boolean);
  return (
    <li className="min-w-0 rounded-xl bg-background-light px-3 py-2 ring-1 ring-border/70" data-testid={`study-plan-progress-${item.subtest}`}>
      <p className="flex items-center justify-between gap-2 text-xs font-bold text-navy">
        <span>{item.label}</span>
        <TrendIcon trend={item.trend} />
      </p>
      <p className="mt-0.5 text-2xs text-muted">
        {item.completed > 0 ? plural(item.completed, 'test') + ' completed' : 'No completed tests yet'}
        {item.latestDisplay ? ` · latest ${item.latestDisplay}` : ''}
      </p>
      {notes.length > 0 ? <p className="mt-0.5 text-2xs text-muted">{notes.join(' · ')}</p> : null}
    </li>
  );
}

/**
 * "My Study Plan": ONE concise entry point on the dashboard with one dynamic call to action. Before the plan exists it
 * says how to set it up; afterwards it opens the same plan experience and shows a short verified progress summary. The
 * complete Study Plan, Goals and Progress pages stay as they are.
 */
export function StudyPlanSection({ userId, enabled }: { userId: string; enabled: boolean }) {
  const query = useQuery({
    queryKey: queryKeys.dashboard.studyPlanSummary(userId),
    queryFn: fetchStudyPlanSummary,
    staleTime: 30_000,
    enabled,
  });
  const summary = query.data;
  const badge = summary ? STATE_BADGE[summary.state] : null;
  const anyCompleted = summary?.progress.some((item) => item.completed > 0) ?? false;

  return (
    <section
      aria-labelledby="study-plan-heading"
      data-testid="study-plan-section"
      className="mt-4 rounded-2xl border border-border bg-surface px-4 py-4 shadow-sm sm:px-5"
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
            <CalendarCheck className="h-4 w-4" aria-hidden="true" />
          </span>
          <h2 id="study-plan-heading" className="text-sm font-bold text-navy">
            My Study Plan
          </h2>
        </div>
        {badge ? (
          <span className={`shrink-0 rounded-full px-2.5 py-1 text-3xs font-bold uppercase tracking-wide ${badge.className}`}>
            {badge.label}
          </span>
        ) : null}
      </div>

      {query.isPending ? (
        <div className="mt-3 min-h-[88px] animate-pulse rounded-xl bg-background-light" aria-hidden="true" />
      ) : query.isError || !summary ? (
        <div className="mt-3 flex flex-wrap items-center gap-3 rounded-xl bg-background-light px-3 py-3 text-sm text-muted">
          <span className="min-w-0 flex-1">Your study plan summary could not be loaded right now.</span>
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
          <p className="mt-2 text-sm text-muted">{describe(summary)}</p>

          {summary.state !== 'not_set_up' && anyCompleted ? (
            <ul className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2" aria-label="Verified progress in each OET subtest">
              {summary.progress.map((item) => (
                <ProgressChip key={item.subtest} item={item} />
              ))}
            </ul>
          ) : null}

          <Link
            href={summary.ctaHref}
            className="mt-4 inline-flex min-h-11 w-full items-center justify-center gap-1.5 rounded-xl bg-primary px-4 py-2 text-sm font-semibold text-white transition-colors hover:bg-primary-dark sm:w-auto"
          >
            {summary.ctaLabel} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
          </Link>
        </>
      )}
    </section>
  );
}
