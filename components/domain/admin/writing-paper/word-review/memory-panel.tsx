'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { ChevronLeft, ChevronRight, RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/admin/ui/dialog';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Textarea } from '@/components/admin/ui/textarea';
import { disableWordReviewMemory, listWordReviewMemory } from '@/lib/writing/word-review-api';
import type { WordReviewMemoryListResponse, WordReviewMemoryRow } from '@/lib/writing/word-review-types';
import { DASH, errorText, fmtCount, fmtDateTime } from '../format';

const PAGE_SIZE = 25;

const STATUS_OPTIONS = [
  { value: 'active', label: 'Active' },
  { value: 'disabled', label: 'Disabled' },
  { value: 'all', label: 'All' },
];

type StatusFilter = 'active' | 'disabled' | 'all';

const humanise = (value: string) => value.replace(/_/g, ' ');

/**
 * The verified library: words the owner decided once, which later settle the same word on their own. An entry that turns out
 * to be wrong is disabled here, with a reason that goes to the audit trail.
 */
export function WordReviewMemoryPanel() {
  const [status, setStatus] = useState<StatusFilter>('active');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<WordReviewMemoryListResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [target, setTarget] = useState<WordReviewMemoryRow | null>(null);
  const [reason, setReason] = useState('');
  const [disabling, setDisabling] = useState(false);
  const [disableError, setDisableError] = useState<string | null>(null);
  const [notice, setNotice] = useState('');
  const requestRef = useRef(0);

  const load = useCallback(async () => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await listWordReviewMemory({ status, page, pageSize: PAGE_SIZE });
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

  useEffect(() => {
    if (data && page > totalPages) setPage(totalPages);
  }, [data, page, totalPages]);

  const closeDialog = () => {
    setTarget(null);
    setReason('');
    setDisableError(null);
  };

  const disable = async () => {
    if (!target || disabling || !reason.trim()) return;
    setDisabling(true);
    setDisableError(null);
    try {
      await disableWordReviewMemory(target.id, reason.trim());
      setNotice(`Disabled “${target.confirmedText}”. It no longer settles words.`);
      closeDialog();
      void load();
    } catch (err) {
      setDisableError(errorText(err));
    } finally {
      setDisabling(false);
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <NativeSelect
          label="Show"
          wrapperClassName="w-44"
          options={STATUS_OPTIONS}
          value={status}
          onChange={(event) => {
            setPage(1);
            setStatus(event.target.value as StatusFilter);
          }}
        />
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      </div>
      <p className="text-sm text-admin-fg-muted">
        Words you decided once. A later match settles the same word without asking you again. Disable an entry that is wrong.
      </p>

      <div role="status" aria-live="polite" className="text-sm text-success-strong empty:hidden">{notice}</div>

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
            <caption className="sr-only">Verified library</caption>
            <thead>
              <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th scope="col" className="px-3 py-2 text-start">Word</th>
                <th scope="col" className="px-3 py-2 text-start">Kind</th>
                <th scope="col" className="px-3 py-2 text-start">Context</th>
                <th scope="col" className="px-3 py-2 text-start">Reviewed</th>
                <th scope="col" className="px-3 py-2 text-start">Used to settle</th>
                <th scope="col" className="px-3 py-2 text-start">Shadow check</th>
                <th scope="col" className="px-3 py-2 text-start">Status</th>
                <th scope="col" className="px-3 py-2 text-end"><span className="sr-only">Action</span></th>
              </tr>
            </thead>
            <tbody>
              {items.length === 0 ? (
                <tr><td colSpan={8} className="px-3 py-3 text-admin-fg-muted">No entries match this filter.</td></tr>
              ) : items.map((row) => (
                <tr key={row.id} className="border-t border-admin-border align-top">
                  <td className="px-3 py-2 font-medium text-admin-fg-strong" dir="ltr">
                    {row.confirmedText || DASH}
                    <span className="mt-0.5 block text-xs font-normal text-admin-fg-muted">{humanise(row.decision)}</span>
                  </td>
                  <td className="px-3 py-2">
                    <div className="flex flex-wrap items-center gap-1">
                      <span>{humanise(row.kind)}</span>
                      {row.highRisk ? <Badge variant="danger" size="sm">High risk</Badge> : null}
                    </div>
                  </td>
                  <td className="px-3 py-2 text-xs text-admin-fg-muted" dir="ltr">{row.context || DASH}</td>
                  <td className="px-3 py-2 text-xs text-admin-fg-muted">
                    {fmtDateTime(row.reviewedAt)}
                    <span className="block">{humanise(row.retentionStatus)}</span>
                  </td>
                  <td className="px-3 py-2 text-xs tabular-nums">
                    exact {fmtCount(row.exactHits)}
                    <span className="block">same writer {fmtCount(row.writerHits)}</span>
                    <span className="block">anyone {fmtCount(row.globalAutoHits)}</span>
                  </td>
                  <td className="px-3 py-2 text-xs tabular-nums">
                    {fmtCount(row.shadowAgreements)} agree
                    <span className={row.shadowDisagreements > 0 ? 'block font-semibold text-danger-strong' : 'block'}>
                      {fmtCount(row.shadowDisagreements)} disagree
                    </span>
                  </td>
                  <td className="px-3 py-2">
                    <Badge variant={row.status === 'active' ? 'success' : 'muted'} size="sm">
                      {row.status === 'active' ? 'Active' : 'Disabled'}
                    </Badge>
                  </td>
                  <td className="px-3 py-2 text-end">
                    {row.status === 'active' ? (
                      <Button
                        variant="outline"
                        size="sm"
                        aria-label={`Disable the entry for ${row.confirmedText}`}
                        onClick={() => {
                          setNotice('');
                          setTarget(row);
                        }}
                      >
                        Disable
                      </Button>
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="flex flex-wrap items-center justify-between gap-2 text-sm text-admin-fg-muted">
        <span>{data ? `${fmtCount(data.total)} entr${data.total === 1 ? 'y' : 'ies'} - page ${page} of ${totalPages}` : DASH}</span>
        <div className="flex gap-2">
          <Button variant="outline" size="sm" startIcon={<ChevronLeft className="h-4 w-4" />} disabled={page <= 1 || loading} onClick={() => setPage((p) => Math.max(1, p - 1))}>
            Previous
          </Button>
          <Button variant="outline" size="sm" endIcon={<ChevronRight className="h-4 w-4" />} disabled={page >= totalPages || loading} onClick={() => setPage((p) => p + 1)}>
            Next
          </Button>
        </div>
      </div>

      <Dialog open={target !== null} onOpenChange={(open) => { if (!open && !disabling) closeDialog(); }}>
        <DialogContent size="md">
          <DialogHeader>
            <DialogTitle>Disable this verified entry?</DialogTitle>
            <DialogDescription>
              {target ? `“${target.confirmedText}” will no longer be used to settle words. ` : ''}
              Give the reason; it is written to the audit trail.
            </DialogDescription>
          </DialogHeader>
          <form
            className="space-y-4"
            onSubmit={(event) => {
              event.preventDefault();
              void disable();
            }}
          >
            <Textarea
              label="Reason"
              required
              rows={3}
              maxLength={300}
              value={reason}
              disabled={disabling}
              onChange={(event) => setReason(event.target.value)}
            />
            {disableError ? <p role="alert" className="text-sm text-danger-strong">{disableError}</p> : null}
            <DialogFooter>
              <Button type="button" variant="ghost" onClick={closeDialog} disabled={disabling}>Cancel</Button>
              <Button type="submit" variant="destructive" loading={disabling} disabled={disabling || !reason.trim()}>
                Disable entry
              </Button>
            </DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
    </div>
  );
}
