'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowRight, PenLine } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { getWordReviewSummary } from '@/lib/writing/word-review-api';
import type { WordReviewSummaryResponse, WordReviewSummaryStatus } from '@/lib/writing/word-review-types';
import { fmtCount, fmtMinutes } from '../format';
import { WORD_REVIEW_PAGE, wordReviewTaskHref } from './routes';

const REFRESH_MS = 60_000;

const TONE: Record<WordReviewSummaryStatus, { label: string; badge: 'success' | 'warning' | 'danger'; surface: 'default' | 'tinted-warning' | 'tinted-danger' }> = {
  clear: { label: 'Clear', badge: 'success', surface: 'default' },
  pending: { label: 'Pending', badge: 'warning', surface: 'tinted-warning' },
  overdue: { label: 'Overdue', badge: 'danger', surface: 'tinted-danger' },
};

/**
 * Admin Home (Super Admin only): handwritten letters whose unreadable words wait for the owner's decision. It reads its own
 * summary, so it never depends on the dashboard payload, and it renders nothing on any error (a 403 included).
 * `refreshKey` lets the Home Refresh button refetch it; it also refetches every minute.
 */
export function HandwritingWordReviewCard({ refreshKey = 0 }: { refreshKey?: number }) {
  const [summary, setSummary] = useState<WordReviewSummaryResponse | null>(null);

  useEffect(() => {
    let cancelled = false;
    const load = () => {
      getWordReviewSummary()
        .then((next) => {
          if (!cancelled) setSummary(next);
        })
        .catch(() => {
          if (!cancelled) setSummary(null);
        });
    };
    load();
    const timer = window.setInterval(load, REFRESH_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [refreshKey]);

  if (!summary) return null;

  const tone = TONE[summary.status] ?? TONE.pending;
  const clear = summary.status === 'clear';
  const href = summary.oldestAttemptId ? wordReviewTaskHref(summary.oldestAttemptId) : WORD_REVIEW_PAGE;

  return (
    <section aria-label="Handwriting word review">
      <Card surface={tone.surface}>
        <CardHeader>
          <CardTitle className="flex flex-wrap items-center gap-2">
            <PenLine className="h-5 w-5 shrink-0" aria-hidden="true" />
            <span>Handwriting word review required</span>
            <Badge variant={tone.badge} size="sm">{tone.label}</Badge>
          </CardTitle>
        </CardHeader>
        <CardContent>
          {clear ? (
            <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm text-admin-fg-muted">
              <span>Nothing waiting.</span>
              <Link href={WORD_REVIEW_PAGE} className="font-medium text-[var(--admin-primary)] underline underline-offset-2">
                Open word review
              </Link>
            </p>
          ) : (
            <div className="space-y-4">
              <dl className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                <div>
                  <dt className="text-xs text-admin-fg-muted">Letters waiting</dt>
                  <dd className="text-2xl font-bold tabular-nums text-admin-fg-strong">{fmtCount(summary.pendingLetters)}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Words to decide</dt>
                  <dd className="text-2xl font-bold tabular-nums text-admin-fg-strong">{fmtCount(summary.pendingWords)}</dd>
                </div>
                <div>
                  <dt className="text-xs text-admin-fg-muted">Oldest waiting</dt>
                  <dd className="text-2xl font-bold tabular-nums text-admin-fg-strong">{fmtMinutes(summary.oldestAgeMinutes)}</dd>
                </div>
              </dl>
              {summary.overdueLetters > 0 ? (
                <p className="text-sm text-admin-fg-default">
                  {summary.overdueLetters === 1
                    ? '1 letter has'
                    : `${fmtCount(summary.overdueLetters)} letters have`} been waiting longer than {fmtCount(summary.overdueAfterHours)} h.
                </p>
              ) : null}
              <Button asChild variant="primary" size="sm">
                <Link href={href}>
                  Review now
                  <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
                </Link>
              </Button>
            </div>
          )}
        </CardContent>
      </Card>
    </section>
  );
}
