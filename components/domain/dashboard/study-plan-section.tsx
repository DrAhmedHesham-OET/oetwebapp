'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, CalendarCheck } from 'lucide-react';
import { fetchStudyPlanSummary, type StudyPlanSummary } from '@/lib/api/study-plan';
import { queryKeys } from '@/lib/query/keys';

const STATE_BADGE: Record<StudyPlanSummary['state'], { label: string; className: string }> = {
  not_set_up: { label: 'Not set up', className: 'bg-warning/10 text-warning-strong' },
  plan_pending: { label: 'Preparing', className: 'bg-lavender text-primary' },
  ready: { label: 'Plan ready', className: 'bg-success/10 text-success-strong' },
};

function plural(count: number, noun: string): string {
  return `${count} ${noun}${count === 1 ? '' : 's'}`;
}

/** The plan's real status in one line, from the saved goal and the saved plan only. */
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
    summary.weeklyRecommendation.hoursPerWeek != null
      ? `${summary.weeklyRecommendation.hoursPerWeek} h/week${summary.weeklyRecommendation.basis === 'provisional' ? ' (provisional)' : ''}`
      : null,
  ].filter(Boolean);
  return parts.length > 0 ? parts.join(' · ') : 'Your personal plan is ready.';
}

/**
 * "My Study Plan": ONE compact entry with the plan's actual status and one dynamic call to action. It reads the same saved
 * goal and plan as the Study Plan page and Sami (no parallel plan store). Results and progress live in "My OET Performance"
 * and on the Progress page, so they are not repeated here.
 */
export function StudyPlanSection({ userId, enabled }: { userId: string; enabled: boolean }) {
  const query = useQuery({
    queryKey: queryKeys.dashboard.studyPlanSummary(userId),
    queryFn: fetchStudyPlanSummary,
    staleTime: 0,
    refetchOnMount: 'always',
    enabled,
  });
  const summary = query.data;
  const badge = summary ? STATE_BADGE[summary.state] : null;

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
        <div className="mt-3 min-h-[64px] animate-pulse rounded-xl bg-background-light" aria-hidden="true" />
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
          <Link
            href={summary.ctaHref}
            className="mt-3 inline-flex min-h-11 w-full items-center justify-center gap-1.5 rounded-xl bg-primary px-4 py-2 text-sm font-semibold text-white transition-colors hover:bg-primary-dark sm:w-auto"
          >
            {summary.ctaLabel} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
          </Link>
        </>
      )}
    </section>
  );
}
