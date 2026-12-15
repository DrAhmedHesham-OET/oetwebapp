'use client';

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { RefreshCw } from 'lucide-react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { getWordReviewMetrics } from '@/lib/writing/word-review-api';
import type { WordReviewMetricsResponse, WordReviewMetricsWindow } from '@/lib/writing/word-review-types';
import { DASH, errorText, fmtCount, fmtMinutes, fmtPercent, fmtUsd } from '../format';

const WINDOW_OPTIONS = [
  { value: '7d', label: 'Last 7 days' },
  { value: '30d', label: 'Last 30 days' },
  { value: 'all', label: 'All time' },
];

function Stat({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-2xs font-semibold uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-0.5 text-lg font-semibold tabular-nums text-admin-fg-strong">{value}</dd>
      {hint ? <p className="text-xs text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section aria-label={title} className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4">
      <h3 className="text-sm font-semibold text-admin-fg-strong">{title}</h3>
      <dl className="mt-3 grid grid-cols-2 gap-4 sm:grid-cols-3">{children}</dl>
    </section>
  );
}

/** The programme's own measures: how often letters reach the owner, how well the verified library settles words, and what that saves. */
export function WordReviewMetricsPanel() {
  const [period, setPeriod] = useState<WordReviewMetricsWindow>('7d');
  const [data, setData] = useState<WordReviewMetricsResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async () => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await getWordReviewMetrics(period);
      if (request === requestRef.current) setData(result);
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, [period]);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <NativeSelect
          label="Period"
          wrapperClassName="w-48"
          options={WINDOW_OPTIONS}
          value={period}
          onChange={(event) => setPeriod(event.target.value as WordReviewMetricsWindow)}
        />
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      </div>

      {error ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4 text-sm text-danger-strong" role="alert">{error}</CardContent>
        </Card>
      ) : null}

      {!data ? (
        loading ? <Skeleton className="h-64 w-full" /> : null
      ) : (
        <div className="space-y-4" aria-busy={loading || undefined}>
          <Group title="Letters">
            <Stat label="Paper letters" value={fmtCount(data.paperLetters)} />
            <Stat label="Letters that reached you" value={fmtCount(data.lettersEscalated)} />
            <Stat label="Per 100 letters" value={data.escalationsPer100Letters === null ? DASH : data.escalationsPer100Letters.toFixed(1)} />
          </Group>
          <Group title="Words">
            <Stat label="Put to you" value={fmtCount(data.wordsPutToOwner)} />
            <Stat label="Settled without you" value={fmtCount(data.wordsSettledInternally)} />
            <Stat label="Settled by the verified library" value={fmtCount(data.wordsSettledByMemory)} />
          </Group>
          <Group title="Verified library">
            <Stat label="Entries" value={fmtCount(data.libraryEntries)} hint={`${fmtCount(data.libraryActive)} active`} />
            <Stat label="Exact matches" value={fmtCount(data.memoryExactHits)} />
            <Stat label="Same-writer matches" value={fmtCount(data.memoryWriterHits)} />
            <Stat label="Anyone-match settlements" value={fmtCount(data.memoryGlobalAutoHits)} />
            <Stat label="Shadow checks" value={fmtCount(data.shadowMatches)} hint={`${fmtCount(data.shadowAgreements)} agree, ${fmtCount(data.shadowDisagreements)} disagree`} />
            <Stat label="False auto-match rate" value={fmtPercent(data.falseAutoMatchPercent)} />
          </Group>
          <Group title="Time to decide">
            <Stat label="Median" value={fmtMinutes(data.medianResolutionMinutes)} />
            <Stat label="95th percentile" value={fmtMinutes(data.p95ResolutionMinutes)} />
          </Group>
          <Group title="Cost">
            <Stat label="Blind re-read calls" value={fmtCount(data.blindReadCalls)} />
            <Stat label="Blind re-read cost" value={fmtUsd(data.blindReadCostUsd)} />
            <Stat label="Calls saved (estimate)" value={fmtCount(data.estimatedCallsSaved)} />
            <Stat label="Cost saved (estimate)" value={fmtUsd(data.estimatedCostSavedUsd)} />
          </Group>
        </div>
      )}
    </div>
  );
}
