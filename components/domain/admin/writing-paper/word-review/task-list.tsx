'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { ChevronLeft, ChevronRight, RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { listWordReviewTasks } from '@/lib/writing/word-review-api';
import type { WordReviewTaskListResponse, WordReviewTaskRow } from '@/lib/writing/word-review-types';
import { DASH, errorText, fmtCount, fmtDateTime, fmtMinutes } from '../format';
import { wordReviewTaskHref } from './routes';

const PAGE_SIZE = 25;

function rowBadge(row: WordReviewTaskRow) {
  if (row.status === 'resolved') return <Badge variant="success" size="sm">Decided</Badge>;
  if (row.status === 'cancelled') return <Badge variant="muted" size="sm">Cancelled</Badge>;
  return row.overdue ? <Badge variant="danger" size="sm">Overdue</Badge> : <Badge variant="warning" size="sm">Waiting</Badge>;
}

/** The letters that wait for a word decision (`open`), or that were decided already (`resolved`). No letter text, no candidate identity. */
export function WordReviewTaskList({ status }: { status: 'open' | 'resolved' }) {
  const waiting = status === 'open';
  const [page, setPage] = useState(1);
  const [data, setData] = useState<WordReviewTaskListResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async () => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await listWordReviewTasks({ status, page, pageSize: PAGE_SIZE });
      if (request === requestRef.current) setData(result);
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, [status, page]);

  useEffect(() => {
    void load();
  }, [load]);

  const totalPages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  const items = data?.items ?? [];

  // A refresh can shrink the list below the current page; step back instead of showing an empty table.
  useEffect(() => {
    if (data && page > totalPages) setPage(totalPages);
  }, [data, page, totalPages]);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-admin-fg-muted">
          {waiting
            ? 'Handwritten letters with words the system could not read with confidence. Open one and decide each word.'
            : 'Letters whose words were all decided. Grading continued automatically.'}
        </p>
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      </div>

      {error ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4 text-sm text-danger-strong" role="alert">{error}</CardContent>
        </Card>
      ) : null}

      {!data && loading ? (
        <Skeleton className="h-48 w-full" />
      ) : (
        <div className="overflow-x-auto" aria-busy={loading || undefined}>
          <table className="w-full text-sm">
            <caption className="sr-only">{waiting ? 'Letters waiting for a word decision' : 'Letters with every word decided'}</caption>
            <thead>
              <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th scope="col" className="px-3 py-2 text-start">Letter</th>
                <th scope="col" className="px-3 py-2 text-start">Profession</th>
                <th scope="col" className="px-3 py-2 text-start">{waiting ? 'Waiting' : 'Decided'}</th>
                <th scope="col" className="px-3 py-2 text-end">Words</th>
                <th scope="col" className="px-3 py-2 text-start">Status</th>
                <th scope="col" className="px-3 py-2 text-end"><span className="sr-only">Open</span></th>
              </tr>
            </thead>
            <tbody>
              {items.length === 0 ? (
                <tr>
                  <td colSpan={6} className="px-3 py-3 text-admin-fg-muted">
                    {waiting ? 'Nothing waiting.' : 'No decided letters yet.'}
                  </td>
                </tr>
              ) : items.map((row) => (
                <tr key={row.attemptId} className="border-t border-admin-border align-top">
                  <td className="px-3 py-2 font-mono text-xs text-admin-fg-strong">{row.attemptId.slice(0, 8)}</td>
                  <td className="px-3 py-2">{row.profession}</td>
                  <td className="px-3 py-2 text-xs text-admin-fg-muted">
                    {waiting ? (
                      <>
                        <span className="block text-sm font-medium text-admin-fg-strong">{fmtMinutes(row.ageMinutes)}</span>
                        since {fmtDateTime(row.createdAt)}
                      </>
                    ) : fmtDateTime(row.resolvedAt)}
                  </td>
                  <td className="px-3 py-2 text-end tabular-nums">
                    {waiting ? `${fmtCount(row.openWords)} of ${fmtCount(row.totalWords)} to decide` : fmtCount(row.totalWords)}
                  </td>
                  <td className="px-3 py-2">{rowBadge(row)}</td>
                  <td className="px-3 py-2 text-end">
                    <Button asChild variant={waiting ? 'primary' : 'outline'} size="sm">
                      <Link href={wordReviewTaskHref(row.attemptId)} aria-label={`${waiting ? 'Review' : 'View'} letter ${row.attemptId.slice(0, 8)}`}>
                        {waiting ? 'Review' : 'View'}
                      </Link>
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="flex flex-wrap items-center justify-between gap-2 text-sm text-admin-fg-muted">
        <span>{data ? `${fmtCount(data.total)} letter${data.total === 1 ? '' : 's'} - page ${page} of ${totalPages}` : DASH}</span>
        <div className="flex gap-2">
          <Button variant="outline" size="sm" startIcon={<ChevronLeft className="h-4 w-4" />} disabled={page <= 1 || loading} onClick={() => setPage((p) => Math.max(1, p - 1))}>
            Previous
          </Button>
          <Button variant="outline" size="sm" endIcon={<ChevronRight className="h-4 w-4" />} disabled={page >= totalPages || loading} onClick={() => setPage((p) => p + 1)}>
            Next
          </Button>
        </div>
      </div>
    </div>
  );
}
