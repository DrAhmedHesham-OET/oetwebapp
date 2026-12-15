'use client';

import { useContext } from 'react';
import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, Minus, Target, TrendingDown, TrendingUp } from 'lucide-react';
import { Card } from '@/components/ui';
import { PerformanceStatusBadge } from '@/components/domain/performance/performance-status';
import { AuthContext } from '@/contexts/auth-context';
import { fetchStudyPlanSummary, type StudyPlanSubtestProgress } from '@/lib/api/study-plan';
import { queryKeys } from '@/lib/query/keys';

const TREND: Record<StudyPlanSubtestProgress['trend'], { label: string; className: string }> = {
  improving: { label: 'Improving', className: 'text-success-strong' },
  steady: { label: 'Steady', className: 'text-muted' },
  declining: { label: 'Declining', className: 'text-danger-strong' },
  not_enough_data: { label: 'Needs two results', className: 'text-muted' },
};

function TrendBadge({ trend }: { trend: StudyPlanSubtestProgress['trend'] }) {
  const Icon = trend === 'improving' ? TrendingUp : trend === 'declining' ? TrendingDown : Minus;
  return (
    <span className={`inline-flex items-center gap-1 text-xs font-semibold ${TREND[trend].className}`}>
      <Icon className="h-3.5 w-3.5" aria-hidden="true" />
      {TREND[trend].label}
    </span>
  );
}

function formatDate(value: string | null): string {
  if (!value) return 'Not set';
  const date = new Date(`${value}T00:00:00`);
  return Number.isNaN(date.getTime())
    ? 'Not set'
    : date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

/**
 * The saved goal plus the verified four-subtest progress, on the Study Plan page. The same one summary feeds the dashboard
 * section and Sami, so the three always agree. Every number is counted from recorded attempts and released results: an
 * unscored or pending result is shown as pending, never as a score. Hidden until a goal exists (the page's own empty state
 * already says how to set one up), so the learner never sees two "set up" prompts.
 */
export function StudyPlanProgressPanel() {
  const authContext = useContext(AuthContext);
  const userId = authContext?.user?.userId ?? 'current';
  const enabled = authContext ? !authContext.loading && authContext.isAuthenticated : true;
  const query = useQuery({
    queryKey: queryKeys.dashboard.studyPlanSummary(userId),
    queryFn: fetchStudyPlanSummary,
    staleTime: 30_000,
    enabled,
  });

  const summary = query.data;
  if (!summary || summary.state === 'not_set_up') return null;

  return (
    <Card className="mb-6" data-testid="study-plan-progress-panel">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <h2 className="text-base font-bold text-navy">Your goals and verified progress</h2>
          <p className="mt-0.5 text-xs text-muted">
            Counted from your recorded attempts and released results. Pending results are not scores.
          </p>
        </div>
        <Link
          href="/goals"
          className="inline-flex items-center gap-1 rounded-control text-xs font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          Edit goals <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
        </Link>
      </div>

      <dl className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <div>
          <dt className="tile-label text-muted">Exam date</dt>
          <dd className="mt-0.5 text-sm font-semibold text-navy">
            {formatDate(summary.examDate)}
            {summary.daysToExam != null ? <span className="ms-1 text-xs font-normal text-muted">({summary.daysToExam} days)</span> : null}
          </dd>
        </div>
        <div>
          <dt className="tile-label text-muted">Study time</dt>
          <dd className="mt-0.5 text-sm font-semibold text-navy">
            {summary.studyHoursPerWeek != null ? `${summary.studyHoursPerWeek} h / week` : 'Not set'}
          </dd>
        </div>
        <div>
          <dt className="tile-label text-muted">Plan tasks done</dt>
          <dd className="mt-0.5 text-sm font-semibold text-navy">
            {summary.planItemsTotal > 0 ? `${summary.planItemsCompleted} of ${summary.planItemsTotal}` : 'Plan being prepared'}
          </dd>
        </div>
      </dl>

      <ul className="mt-4 grid grid-cols-1 gap-3 md:grid-cols-2">
        {summary.progress.map((item) => (
          <li
            key={item.subtest}
            data-testid={`study-plan-progress-${item.subtest}`}
            className="min-w-0 rounded-xl border border-border bg-background-light p-3"
          >
            <div className="flex flex-wrap items-center justify-between gap-2">
              <p className="text-sm font-bold text-navy">{item.label}</p>
              <div className="flex flex-wrap items-center gap-2">
                <PerformanceStatusBadge status={item.status} />
                <TrendBadge trend={item.trend} />
              </div>
            </div>
            <dl className="mt-2 grid grid-cols-4 gap-2 text-center">
              <div>
                <dt className="text-2xs text-muted">Completed</dt>
                <dd className="text-sm font-bold tabular-nums text-navy">{item.completed}</dd>
              </div>
              <div>
                <dt className="text-2xs text-muted">Latest</dt>
                <dd className="text-sm font-bold tabular-nums text-navy">{item.latestDisplay ?? 'None'}</dd>
              </div>
              <div>
                <dt className="text-2xs text-muted">Previous</dt>
                <dd className="text-sm font-bold tabular-nums text-navy">{item.previousDisplay ?? 'None'}</dd>
              </div>
              <div>
                <dt className="text-2xs text-muted">Best</dt>
                <dd className="text-sm font-bold tabular-nums text-navy">{item.bestDisplay ?? 'None'}</dd>
              </div>
            </dl>
            <p className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-2xs text-muted">
              <span>
                {item.attempted} started · {item.graded} scored
                {item.pending > 0 ? ` · ${item.pending} awaiting result` : ''}
                {item.failed > 0 ? ` · ${item.failed} could not be graded` : ''}
              </span>
              {item.targetScore != null ? (
                <span className="inline-flex items-center gap-1">
                  <Target className="h-3 w-3" aria-hidden="true" /> Target {item.targetScore}
                </span>
              ) : null}
            </p>
            {item.weakAreas.length > 0 ? (
              <p className="mt-1.5 text-xs text-navy">
                <span className="font-semibold">Weak areas: </span>
                {item.weakAreas.join(' · ')}
              </p>
            ) : null}
          </li>
        ))}
      </ul>
    </Card>
  );
}
