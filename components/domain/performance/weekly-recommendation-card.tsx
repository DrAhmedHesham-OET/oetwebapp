import Link from 'next/link';
import { ArrowRight, Clock } from 'lucide-react';
import { Card } from '@/components/ui/card';
import type { WeeklyRecommendation } from '@/lib/api/performance';

function hoursLabel(hours: number): string {
  return Number.isInteger(hours) ? `${hours}` : hours.toFixed(1);
}

/**
 * The Weekly Study Recommendation: hours and weak-skill allocation derived by the server from the confirmed exam date, the
 * saved weekly availability, the real scored results and the learner's own Goals targets. With no valid evidence it is
 * labelled a provisional plan based on the learner's availability. Sami reads the same recommendation.
 */
export function WeeklyRecommendationCard({ recommendation }: { recommendation: WeeklyRecommendation }) {
  const provisional = recommendation.basis !== 'evidence';
  return (
    <Card padding="lg" data-testid="weekly-recommendation">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="tile-label text-muted">Weekly Study Recommendation</p>
          {recommendation.hoursPerWeek != null ? (
            <p className="mt-1 flex items-baseline gap-1.5">
              <Clock className="h-4 w-4 self-center text-primary" aria-hidden="true" />
              <span className="text-3xl font-bold tabular-nums text-navy">{hoursLabel(recommendation.hoursPerWeek)}</span>
              <span className="text-sm font-semibold text-muted">hours a week</span>
            </p>
          ) : (
            <p className="mt-1 text-base font-bold text-navy">Add your weekly availability</p>
          )}
        </div>
        <span
          className={`rounded-full px-2.5 py-1 text-2xs font-bold ${
            provisional ? 'bg-warning/10 text-warning-strong' : 'bg-success/10 text-success-strong'
          }`}
        >
          {recommendation.basisLabel}
        </span>
      </div>

      <p className="mt-2 text-sm text-muted">{recommendation.rationale}</p>

      {recommendation.allocation.length > 0 ? (
        <ul className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2" aria-label="Suggested weekly hours for each sub-test">
          {recommendation.allocation.map((row) => (
            <li
              key={row.subtest}
              className="min-w-0 rounded-xl border border-border bg-background-light px-3 py-2"
            >
              <p className="flex items-center justify-between gap-2 text-sm font-bold text-navy">
                <span>{row.label}</span>
                <span className="tabular-nums">{hoursLabel(row.hours)} h</span>
              </p>
              <p className="mt-0.5 text-2xs text-muted">{row.reason}</p>
            </li>
          ))}
        </ul>
      ) : null}

      <div className="mt-3 flex flex-wrap gap-x-4 gap-y-1">
        <Link
          href="/goals"
          className="inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          Edit exam date and availability <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
        </Link>
        <Link
          href="/study-plan"
          className="inline-flex min-h-11 items-center gap-1.5 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          Open My Study Plan <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
        </Link>
      </div>
    </Card>
  );
}
