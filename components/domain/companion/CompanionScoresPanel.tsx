'use client';

import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslations } from 'next-intl';
import { CheckCircle2, Plus } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Checkbox, Input } from '@/components/ui/form-controls';
import { Skeleton } from '@/components/ui/skeleton';
import {
  confirmCompanionScores,
  fetchCompanionPendingScores,
  fetchCompanionScores,
  saveCompanionScores,
  type CompanionPendingScoreProposal,
} from '@/lib/api/companion';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

const SCORES_KEY = ['companion', 'scores'] as const;
const PENDING_KEY = ['companion', 'scores', 'pending'] as const;

const SUBTEST_LABEL_KEYS = {
  listening: 'companion.scores.subtest.listening',
  reading: 'companion.scores.subtest.reading',
  writing: 'companion.scores.subtest.writing',
  speaking: 'companion.scores.subtest.speaking',
} as const;

/** Where a confirmed value came from. An unknown code falls back to its raw value
 * rather than a fabricated label. */
const SOURCE_LABEL_KEYS: Record<string, string> = {
  learner_reported: 'companion.scores.source.learnerReported',
  screenshot: 'companion.scores.source.screenshot',
  result_pdf: 'companion.scores.source.resultPdf',
  voice_note: 'companion.scores.source.voiceNote',
  admin: 'companion.scores.source.admin',
};

/** "3?0" never reaches here as a value: the server drops unreadable fields at record
 * time and reports them in needsTyping. */
function formatScore(score: number | null): string {
  return score === null ? 'Not scored' : String(score);
}

function formatDate(iso: string, timeZone: string): string {
  return formatLocaleInTimeZone(iso, timeZone, 'date', undefined, { year: 'numeric', month: 'short', day: 'numeric' }, iso);
}

/** A bare `yyyy-MM-dd` (the server's "best score on" day) is a calendar date, not an instant, so no zone may shift it. */
function formatCalendarDate(day: string): string {
  return formatLocaleInTimeZone(day, 'UTC', 'date', undefined, { year: 'numeric', month: 'short', day: 'numeric' }, day);
}

/**
 * F-007 / F-008 / F-090 — the learner's own score evidence.
 *
 * Three surfaces on one panel, in the order the learner meets them:
 *
 * 1. A score preview the companion is holding after reading an uploaded report —
 *    shown verbatim from the server (the client never supplies the values) with a
 *    Save button whose click is the explicit confirmation the confirm-before-save
 *    contract asks for.
 * 2. The confirmed scores themselves: current standing per sub-test (an official
 *    result outranks a mock), bounded history, personal best, and the learner's own
 *    target. Nothing here is estimated — every number is a confirmed memory entry.
 * 3. A typed entry form for a result the learner has in hand, which saves directly
 *    because the learner authored the exact values.
 */
export function CompanionScoresPanel() {
  const t = useTranslations();
  const { timeZone } = useLearnerTimeZone();
  const queryClient = useQueryClient();

  const scores = useQuery({
    queryKey: SCORES_KEY,
    queryFn: fetchCompanionScores,
    staleTime: 30_000,
  });

  const pending = useQuery({
    queryKey: PENDING_KEY,
    queryFn: fetchCompanionPendingScores,
    staleTime: 15_000,
  });

  const invalidate = () => {
    void queryClient.invalidateQueries({ queryKey: SCORES_KEY });
    void queryClient.invalidateQueries({ queryKey: PENDING_KEY });
  };

  const confirmPending = useMutation({
    mutationFn: (threadId: string) => confirmCompanionScores(threadId),
    onSuccess: invalidate,
  });

  const [formOpen, setFormOpen] = useState(false);
  const [listening, setListening] = useState('');
  const [reading, setReading] = useState('');
  const [writing, setWriting] = useState('');
  const [speaking, setSpeaking] = useState('');
  const [testDate, setTestDate] = useState('');
  const [isOfficial, setIsOfficial] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);

  const saveTyped = useMutation({
    mutationFn: saveCompanionScores,
    onSuccess: () => {
      setFormOpen(false);
      setListening('');
      setReading('');
      setWriting('');
      setSpeaking('');
      setTestDate('');
      setIsOfficial(false);
      setFormError(null);
      invalidate();
    },
    onError: (error: unknown) => {
      const message = (error as { message?: string })?.message;
      setFormError(message ?? t('companion.scores.form.error'));
    },
  });

  const parseOptional = (value: string): number | null => {
    const trimmed = value.trim();
    if (!trimmed) return null;
    const parsed = Number.parseInt(trimmed, 10);
    return Number.isNaN(parsed) ? null : parsed;
  };

  const submitTyped = () => {
    const payload = {
      listening: parseOptional(listening),
      reading: parseOptional(reading),
      writing: parseOptional(writing),
      speaking: parseOptional(speaking),
      testDate: testDate.trim() || null,
      isOfficial,
    };
    if (
      payload.listening === null
      && payload.reading === null
      && payload.writing === null
      && payload.speaking === null
      && payload.testDate === null
    ) {
      setFormError(t('companion.scores.form.errorEmpty'));
      return;
    }
    saveTyped.mutate(payload);
  };

  const rows = scores.data?.scores ?? [];
  const proposal = pending.data?.pending ?? null;
  const hasRecorded = rows.some((row) => row.current !== null);

  return (
    <Card padding="md" data-testid="companion-scores-panel">
      <h2 className="text-sm font-semibold text-navy">{t('companion.scores.title')}</h2>
      <p className="mt-1 text-xs text-muted">{t('companion.scores.description')}</p>

      {proposal && (
        <PendingProposalCard
          proposal={proposal}
          saving={confirmPending.isPending}
          error={confirmPending.isError ? (confirmPending.error as { message?: string })?.message : undefined}
          onConfirm={() => confirmPending.mutate(proposal.threadId)}
        />
      )}

      {scores.isLoading && (
        <div role="status" aria-busy="true" className="mt-3">
          <span className="sr-only">{t('companion.common.loading')}</span>
          <Skeleton aria-hidden="true" className="h-24 w-full rounded-xl" />
        </div>
      )}
      {scores.isError && (
        <p role="alert" className="mt-3 text-xs text-danger-strong">{t('companion.common.loadError')}</p>
      )}

      {!scores.isLoading && !scores.isError && !hasRecorded && !proposal && (
        <p className="mt-3 text-xs text-muted">{t('companion.scores.empty')}</p>
      )}

      {hasRecorded && (
        <ul className="mt-3 space-y-3" data-testid="companion-scores-list">
          {rows.map((row) => (
            <li key={row.subtest} className="rounded-xl border border-border px-3 py-2">
              <div className="flex items-baseline justify-between gap-2">
                <span className="text-xs font-semibold text-navy">
                  {t(SUBTEST_LABEL_KEYS[row.subtest])}
                </span>
                {row.current?.official && (
                  <span className="rounded-full bg-primary/10 px-2 py-0.5 text-[11px] font-semibold text-primary">
                    {t('companion.scores.official')}
                  </span>
                )}
              </div>
              <div className="mt-1 flex items-baseline gap-3">
                <span className="text-lg font-bold text-navy" data-testid={`companion-score-${row.subtest}`}>
                  {formatScore(row.current?.score ?? null)}
                </span>
                {row.target !== null && (
                  <span className="text-[11px] text-muted">
                    {t('companion.scores.target', { target: row.target })}
                  </span>
                )}
              </div>
              <p className="mt-0.5 text-[11px] text-muted">
                {row.current
                  ? t('companion.scores.recordedOn', {
                      date: formatDate(row.current.recordedAt, timeZone),
                      source: row.current.source
                        ? t(SOURCE_LABEL_KEYS[row.current.source] ?? 'companion.scores.source.unknown')
                        : t('companion.scores.source.unknown'),
                    })
                  : t('companion.scores.notRecorded')}
              </p>
              {row.best && (
                <p className="mt-0.5 text-[11px] text-muted">
                  {row.best.basis === 'multiple_results'
                    ? t('companion.scores.best', { score: row.best.score, date: formatCalendarDate(row.best.on) })
                    : t('companion.scores.bestSingle', { score: row.best.score })}
                </p>
              )}
            </li>
          ))}
        </ul>
      )}

      {formOpen ? (
        <div className="mt-3 space-y-2 rounded-xl border border-border p-3" data-testid="companion-scores-form">
          <div className="grid grid-cols-2 gap-2">
            <Input
              label={t('companion.scores.subtest.listening')}
              type="number"
              inputMode="numeric"
              min={100}
              max={500}
              value={listening}
              onChange={(event) => setListening(event.target.value)}
              placeholder="350"
            />
            <Input
              label={t('companion.scores.subtest.reading')}
              type="number"
              inputMode="numeric"
              min={100}
              max={500}
              value={reading}
              onChange={(event) => setReading(event.target.value)}
              placeholder="350"
            />
            <Input
              label={t('companion.scores.subtest.writing')}
              type="number"
              inputMode="numeric"
              min={100}
              max={500}
              value={writing}
              onChange={(event) => setWriting(event.target.value)}
              placeholder="350"
            />
            <Input
              label={t('companion.scores.subtest.speaking')}
              type="number"
              inputMode="numeric"
              min={100}
              max={500}
              value={speaking}
              onChange={(event) => setSpeaking(event.target.value)}
              placeholder="350"
            />
          </div>
          <Input
            label={t('companion.scores.form.testDate')}
            type="date"
            value={testDate}
            onChange={(event) => setTestDate(event.target.value)}
          />
          <Checkbox
            label={t('companion.scores.form.official')}
            checked={isOfficial}
            onChange={(event) => setIsOfficial(event.target.checked)}
          />
          <p className="text-[11px] leading-relaxed text-muted">{t('companion.scores.form.officialHint')}</p>
          {formError && (
            <p role="alert" className="text-xs text-danger-strong">
              {formError}
            </p>
          )}
          <div className="flex gap-2">
            <Button size="sm" onClick={submitTyped} disabled={saveTyped.isPending}>
              {t('companion.scores.form.save')}
            </Button>
            <Button variant="ghost" size="sm" onClick={() => setFormOpen(false)}>
              {t('companion.scores.form.cancel')}
            </Button>
          </div>
        </div>
      ) : (
        <Button variant="outline" size="sm" className="mt-3" onClick={() => setFormOpen(true)}>
          <Plus className="h-3.5 w-3.5" aria-hidden="true" />
          {t('companion.scores.form.open')}
        </Button>
      )}

      <p className="mt-3 text-[11px] leading-relaxed text-muted">{t('companion.scores.disclaimer')}</p>
    </Card>
  );
}

/**
 * The preview the companion is holding. Values come from the server-held proposal —
 * rendered verbatim, so the panel can never show a number the server has not stored —
 * and fields the file did not yield confidently are named as unreadable rather than
 * filled in. The Save click applies the stored proposal and consumes it.
 */
function PendingProposalCard({
  proposal,
  saving,
  error,
  onConfirm,
}: {
  proposal: CompanionPendingScoreProposal;
  saving: boolean;
  error?: string;
  onConfirm: () => void;
}) {
  const t = useTranslations();
  const values = [
    { label: t('companion.scores.subtest.listening'), value: proposal.listening },
    { label: t('companion.scores.subtest.reading'), value: proposal.reading },
    { label: t('companion.scores.subtest.writing'), value: proposal.writing },
    { label: t('companion.scores.subtest.speaking'), value: proposal.speaking },
  ].filter((entry) => entry.value !== null);

  return (
    <div
      className="mt-3 rounded-xl border border-warning/40 bg-warning/10 p-3"
      data-testid="companion-scores-pending"
    >
      <div className="flex items-center gap-2">
        <CheckCircle2 className="h-4 w-4 text-warning-strong" aria-hidden="true" />
        <h3 className="text-xs font-semibold text-navy">{t('companion.scores.pending.title')}</h3>
      </div>
      <p className="mt-1 text-[11px] leading-relaxed text-muted">{t('companion.scores.pending.body')}</p>

      <ul className="mt-2 space-y-1">
        {values.map((entry) => (
          <li key={entry.label} className="flex justify-between text-xs text-navy">
            <span>{entry.label}</span>
            <span className="font-semibold">{entry.value}</span>
          </li>
        ))}
        {proposal.testDate && (
          <li className="flex justify-between text-xs text-navy">
            <span>{t('companion.scores.form.testDate')}</span>
            <span className="font-semibold">{proposal.testDate}</span>
          </li>
        )}
      </ul>

      {proposal.evidence && (
        <p className="mt-1 text-[11px] text-muted">{t('companion.scores.pending.evidence', { evidence: proposal.evidence })}</p>
      )}

      {proposal.needsTyping.length > 0 && (
        <p className="mt-1 text-[11px] text-warning-strong">
          {t('companion.scores.pending.needsTyping', { fields: proposal.needsTyping.join(', ') })}
        </p>
      )}

      {proposal.isOfficial && (
        <p className="mt-1 text-[11px] font-semibold text-primary">{t('companion.scores.pending.official')}</p>
      )}

      <div className="mt-2 flex items-center gap-2">
        <Button size="sm" onClick={onConfirm} disabled={saving}>
          {t('companion.scores.pending.save')}
        </Button>
        <span className="text-[11px] text-muted">{t('companion.scores.pending.orChat')}</span>
      </div>

      {error && (
        <p role="alert" className="mt-1 text-[11px] text-danger-strong">
          {error}
        </p>
      )}
    </div>
  );
}
