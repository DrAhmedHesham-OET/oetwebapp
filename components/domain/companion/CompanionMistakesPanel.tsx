'use client';

import { useQuery } from '@tanstack/react-query';
import { useTranslations } from 'next-intl';
import { fetchCompanionMistakes, type CompanionMistake } from '@/lib/api/companion';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

const MISTAKES_KEY = ['companion', 'memory', 'errors'] as const;

/** F-080 named states over the stored mastery score. Tones follow the state: a
 * weakness that is being mastered reads calmer than a fresh one. */
const STATE_TONES: Record<CompanionMistake['state'], string> = {
  unfamiliar: 'bg-warning/10 text-warning-strong',
  emerging: 'bg-warning/10 text-warning-strong',
  developing: 'bg-primary/10 text-primary',
  strengthening: 'bg-primary/10 text-primary',
  mastered: 'bg-success/10 text-success-strong',
};

/** The four Error-DNA feeder kinds (completion plan P04). An unknown kind falls back
 * to its raw code rather than a fabricated label. */
const SOURCE_KIND_KEYS: Record<string, string> = {
  writing_grade: 'companion.mistakes.source.writingGrade',
  reading_attempt: 'companion.mistakes.source.readingAttempt',
  listening_attempt: 'companion.mistakes.source.listeningAttempt',
  speaking_assessment: 'companion.mistakes.source.speakingAssessment',
};

const SUBTEST_LABEL_KEYS: Record<string, string> = {
  listening: 'companion.scores.subtest.listening',
  reading: 'companion.scores.subtest.reading',
  writing: 'companion.scores.subtest.writing',
  speaking: 'companion.scores.subtest.speaking',
};

function formatDate(iso: string, timeZone: string): string {
  return formatLocaleInTimeZone(iso, timeZone, 'date', undefined, { year: 'numeric', month: 'short', day: 'numeric' }, iso);
}

/**
 * F-044 — the learner's evidenced recurring mistakes (Error DNA), read-only.
 *
 * Every row exists because a graded result produced it: the evidence count, the named
 * mastery state with read-time decay, and the individual occurrences — which writing
 * grade, which reading attempt, when — so a learner can see WHY a pattern is listed
 * and check it against work they remember. Nothing here is a guess about what the
 * learner probably struggles with.
 */
export function CompanionMistakesPanel() {
  const t = useTranslations();
  const { timeZone } = useLearnerTimeZone();
  const mistakes = useQuery({
    queryKey: MISTAKES_KEY,
    queryFn: fetchCompanionMistakes,
    staleTime: 60_000,
  });

  const rows = mistakes.data?.errors ?? [];

  return (
    <Card padding="md" data-testid="companion-mistakes-panel">
      <h2 className="text-sm font-semibold text-navy">{t('companion.mistakes.title')}</h2>
      <p className="mt-1 text-xs text-muted">{t('companion.mistakes.description')}</p>

      {mistakes.isLoading && (
        <div role="status" aria-busy="true" className="mt-3">
          <span className="sr-only">{t('companion.common.loading')}</span>
          <Skeleton aria-hidden="true" className="h-16 w-full rounded-xl" />
        </div>
      )}
      {mistakes.isError && (
        <p role="alert" className="mt-3 text-xs text-danger-strong">{t('companion.common.loadError')}</p>
      )}

      {!mistakes.isLoading && !mistakes.isError && rows.length === 0 && (
        <p className="mt-3 text-xs text-muted">{t('companion.mistakes.empty')}</p>
      )}

      {rows.length > 0 && (
        <ul className="mt-3 space-y-3" data-testid="companion-mistakes-list">
          {rows.map((mistake) => (
            <li key={mistake.id} className="rounded-xl border border-border px-3 py-2">
              <div className="flex items-start justify-between gap-2">
                <p className="min-w-0 text-xs font-semibold text-navy">{mistake.pattern}</p>
                <span
                  className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${STATE_TONES[mistake.state]}`}
                >
                  {t(`companion.mistakes.state.${mistake.state}`)}
                </span>
              </div>

              <p className="mt-1 text-[11px] text-muted">
                {[
                  mistake.category,
                  SUBTEST_LABEL_KEYS[mistake.subtest] ? t(SUBTEST_LABEL_KEYS[mistake.subtest]) : mistake.subtest,
                ].join(' · ')}
              </p>

              <p className="mt-0.5 text-[11px] text-muted">
                {t('companion.mistakes.seenCount', { count: mistake.evidenceCount })}
                {mistake.decayBands > 0
                  ? ` · ${t('companion.mistakes.decayed', { score: mistake.effectiveMastery })}`
                  : ''}
              </p>

              {mistake.occurrences.length > 0 && (
                <ul className="mt-1 space-y-0.5">
                  {mistake.occurrences.map((occurrence) => (
                    <li key={`${occurrence.sourceKind}-${occurrence.sourceId}-${occurrence.occurredAt}`} className="text-[11px] text-muted">
                      {t(SOURCE_KIND_KEYS[occurrence.sourceKind] ?? 'companion.mistakes.source.unknown', {})}
                      {' · '}
                      {formatDate(occurrence.occurredAt, timeZone)}
                    </li>
                  ))}
                </ul>
              )}
            </li>
          ))}
        </ul>
      )}

      <p className="mt-3 text-[11px] leading-relaxed text-muted">{t('companion.mistakes.footnote')}</p>
    </Card>
  );
}
