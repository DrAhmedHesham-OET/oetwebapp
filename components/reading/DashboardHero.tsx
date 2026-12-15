'use client';

import type { ReactNode } from 'react';
import { Card } from '@/components/ui/card';
import { CountUp } from '@/components/ui/count-up';

interface DashboardHeroProps {
  daysToExam: number | null;
  /** The one Daily Learning Streak (the same number as the dashboard and header). */
  streak: number;
}

interface StatTile {
  label: string;
  value: ReactNode;
  sub?: string;
  accent: string;
}

/** Counts up whole numbers; anything else (e.g. 72.5) is shown exactly as before. */
function metric(value: number, suffix = ''): ReactNode {
  return Number.isInteger(value) ? <CountUp value={value} suffix={suffix} /> : `${value}${suffix}`;
}

// No readiness percentage and no predicted score: readiness is an evidence status from the
// performance service, and there is no validated forecast to show.
export function DashboardHero({ daysToExam, streak }: DashboardHeroProps) {
  const cards: StatTile[] = [
    // Only with a real exam date: an always-"No exam set" tile would contradict a
    // learner who has set one.
    ...(daysToExam != null
      ? [{
        label: 'Days to Exam',
        value: metric(daysToExam),
        sub: daysToExam <= 14 ? 'Two weeks or less' : `${Math.ceil(daysToExam / 7)} weeks`,
        accent: daysToExam <= 14 ? 'text-danger-strong' : 'text-muted',
      }]
      : []),
    {
      label: 'Daily Learning Streak',
      value: streak > 0 ? metric(streak, ` day${streak === 1 ? '' : 's'}`) : '0 days',
      sub: streak > 0 ? 'Days in a row with recorded study' : 'Study today to start it',
      accent: streak >= 7 ? 'text-warning-strong' : 'text-muted',
    },
  ];

  return (
    <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,8.5rem),1fr))] gap-3">
      {cards.map((card) => (
        <Card key={card.label} className="min-w-0">
          <p className="eyebrow mb-1 break-words text-muted">{card.label}</p>
          <p className={`text-2xl font-bold tabular-nums ${card.accent}`}>{card.value}</p>
          {card.sub ? (
            <p className="mt-0.5 text-xs text-muted">{card.sub}</p>
          ) : null}
        </Card>
      ))}
    </div>
  );
}
