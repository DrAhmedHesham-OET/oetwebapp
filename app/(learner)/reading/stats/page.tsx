'use client';

import { useEffect, useState } from 'react';
import { CalendarDays, History, Radar, TrendingUp } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { Card } from '@/components/ui/card';
import { CountUp } from '@/components/ui/count-up';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { DashboardHero } from '@/components/reading/DashboardHero';
import { SkillRadarChart } from '@/components/reading/SkillRadarChart';
import { ActivityHeatmap } from '@/components/reading/ActivityHeatmap';
import {
  getSkillRadar,
  getScoreHistory,
  getActivityCalendar,
  getVocabStats,
  type SkillRadarDto,
  type ScoreHistoryDto,
  type ActivityCalendarDto,
  type VocabStatsDto,
} from '@/lib/reading-pathway-api';
import { useAuth } from '@/contexts/auth-context';
import { useStreak } from '@/lib/query/hooks';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

type StatsSection = 'radar' | 'history' | 'calendar' | 'vocab';

export default function ReadingStatsPage() {
  const { timeZone } = useLearnerTimeZone();
  const { user } = useAuth();
  const userId = user?.userId ?? '';
  // The one Daily Learning Streak, the same number the dashboard and header show.
  const { data: streakData } = useStreak(userId, { enabled: Boolean(userId) });
  const dailyStreak = (streakData as { currentStreak?: number } | undefined)?.currentStreak ?? null;
  const [skillRadar, setSkillRadar] = useState<SkillRadarDto | null>(null);
  const [scoreHistory, setScoreHistory] = useState<ScoreHistoryDto | null>(null);
  const [activityCalendar, setActivityCalendar] = useState<ActivityCalendarDto | null>(null);
  const [vocabStats, setVocabStats] = useState<VocabStatsDto | null>(null);
  const [failed, setFailed] = useState<StatsSection[]>([]);
  const [loading, setLoading] = useState(true);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [radar, history, calendar, vocab] = await Promise.allSettled([
          getSkillRadar(),
          getScoreHistory(),
          getActivityCalendar(),
          getVocabStats(),
        ]);
        if (cancelled) return;
        const nextFailed: StatsSection[] = [];
        if (radar.status === 'fulfilled') setSkillRadar(radar.value); else nextFailed.push('radar');
        if (history.status === 'fulfilled') setScoreHistory(history.value); else nextFailed.push('history');
        if (calendar.status === 'fulfilled') setActivityCalendar(calendar.value); else nextFailed.push('calendar');
        if (vocab.status === 'fulfilled') setVocabStats(vocab.value); else nextFailed.push('vocab');
        setFailed(nextFailed);
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => { cancelled = true; };
  }, [reloadKey]);

  const retry = () => {
    setLoading(true);
    setReloadKey((key) => key + 1);
  };
  const sectionError = (title: string) => (
    <ErrorState
      className="py-8"
      title={title}
      message="Check your connection and try again."
      onRetry={retry}
      retryLabel="Try again"
    />
  );

  const daysToExam: number | null = null; // derived from profile exam date if available

  return (
    <>
      <LearnerPageHero
        eyebrow="Reading"
        icon={TrendingUp}
        accent="reading"
        title="Reading Analytics"
        description="Track your progress, activity, and skill development."
      />

      {loading ? (
        <>
          {[...Array(3)].map((_, i) => (
            <Skeleton key={i} className="h-24 rounded-xl" />
          ))}
        </>
      ) : (
        <>
          {dailyStreak !== null ? (
            <MotionSection delayIndex={0}>
              <DashboardHero daysToExam={daysToExam} streak={dailyStreak} />
            </MotionSection>
          ) : null}

          <div className="grid grid-cols-1 gap-6 md:grid-cols-2">
            <MotionItem delayIndex={0} className="h-full">
              <Card className="h-full">
                <LearnerSurfaceSectionHeader title="Skill Radar" className="mb-4" />
                {failed.includes('radar') ? (
                  sectionError('Skill data could not be loaded')
                ) : skillRadar ? (
                  <SkillRadarChart data={skillRadar} />
                ) : (
                  <EmptyState
                    className="py-8"
                    icon={<Radar className="h-7 w-7" aria-hidden />}
                    title="No skill data yet."
                    description="Complete more practice to unlock this chart."
                  />
                )}
              </Card>
            </MotionItem>

            <MotionItem delayIndex={1} className="h-full">
              <Card className="h-full">
                <LearnerSurfaceSectionHeader icon={TrendingUp} title="Score History" className="mb-4" />
                {failed.includes('history') ? (
                  sectionError('Score history could not be loaded')
                ) : scoreHistory?.history.length ? (
                  <ul className="divide-y divide-border">
                    {scoreHistory.history.slice(-5).reverse().map((entry, i) => (
                      <li key={i} className="flex items-center justify-between gap-3 py-2.5 text-sm first:pt-0 last:pb-0">
                        <div className="min-w-0">
                          <span className="font-medium tabular-nums text-navy">{entry.score}</span>
                          <span className="ms-2 text-xs capitalize text-muted">{entry.sessionType}</span>
                        </div>
                        <span className="shrink-0 text-xs tabular-nums text-muted">
                          {new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: 'short', timeZone }).format(new Date(entry.date))}
                        </span>
                      </li>
                    ))}
                  </ul>
                ) : (
                  <EmptyState className="py-8" icon={<History className="h-7 w-7" aria-hidden />} title="No score history yet." />
                )}
              </Card>
            </MotionItem>

            <MotionItem delayIndex={2} className="md:col-span-2">
              <Card>
                <LearnerSurfaceSectionHeader title="Activity (last 90 days)" className="mb-4" />
                {failed.includes('calendar') ? (
                  sectionError('Activity could not be loaded')
                ) : activityCalendar?.days.length ? (
                  <ActivityHeatmap days={activityCalendar.days} />
                ) : (
                  <EmptyState className="py-8" icon={<CalendarDays className="h-7 w-7" aria-hidden />} title="No activity data yet." />
                )}
              </Card>
            </MotionItem>

            {vocabStats || failed.includes('vocab') ? (
              <MotionItem delayIndex={3} className="h-full">
                <Card className="h-full">
                  <LearnerSurfaceSectionHeader title="Vocabulary Summary" className="mb-4" />
                  {vocabStats ? (
                    <div className="grid grid-cols-3 gap-3">
                      {[
                        { label: 'Total', value: vocabStats.total },
                        { label: 'Mastered', value: vocabStats.mastered },
                        { label: 'Due Today', value: vocabStats.dueToday },
                      ].map(({ label, value }) => (
                        <div key={label} className="min-w-0 rounded-xl border border-border bg-background-light px-2 py-3 text-center">
                          <p className="text-lg font-bold tabular-nums text-navy"><CountUp value={value} /></p>
                          <p className="tile-label text-muted">{label}</p>
                        </div>
                      ))}
                    </div>
                  ) : (
                    sectionError('Vocabulary summary could not be loaded')
                  )}
                </Card>
              </MotionItem>
            ) : null}
          </div>
        </>
      )}
    </>
  );
}
