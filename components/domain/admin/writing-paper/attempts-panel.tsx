'use client';

import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import Link from 'next/link';
import { ChevronLeft, ChevronRight, RefreshCw, Search } from 'lucide-react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission } from '@/lib/admin-permissions';
import { listWritingPaperAdminAttempts } from '@/lib/writing/paper-api';
import type { WritingPaperAdminAttemptList } from '@/lib/writing/paper-types';
import { AttemptDetailDialog, statusVariant } from './attempt-detail-dialog';
import { DASH, errorText, fmtCount, fmtDateTime } from './format';
import { wordReviewTaskHref } from './word-review/routes';

const PAGE_SIZE = 20;

const STATUS_OPTIONS = [
  { value: '', label: 'All' },
  { value: 'held', label: 'Held' },
  { value: 'needs_reupload', label: 'Needs re-upload' },
  { value: 'awaiting_word_review', label: 'Waiting for word review' },
  { value: 'needs_confirmation', label: 'Candidate checking (older letters)' },
  { value: 'checking', label: 'Checking' },
  { value: 'reading_handwriting', label: 'Reading handwriting' },
  { value: 'assessing', label: 'Assessing' },
  { value: 'completed', label: 'Completed' },
  { value: 'assessment_failed', label: 'Assessment failed' },
  { value: 'delayed', label: 'Delayed' },
  { value: 'unable', label: 'Unable' },
  { value: 'in_progress', label: 'In progress' },
  { value: 'abandoned', label: 'Abandoned' },
];

export function PaperAttemptsPanel() {
  const { user } = useAuth();
  // The word review is Super Admin only (the API answers 403 to anyone else), so only they get the link.
  const canWordReview = user?.adminPermissions?.includes(AdminPermission.SystemAdmin) ?? false;
  const [status, setStatus] = useState('');
  const [searchInput, setSearchInput] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<WritingPaperAdminAttemptList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [openId, setOpenId] = useState<string | null>(null);
  const requestRef = useRef(0);

  const load = useCallback(async () => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await listWritingPaperAdminAttempts({ status, search, page, pageSize: PAGE_SIZE });
      if (request === requestRef.current) setData(result);
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, [status, search, page]);

  useEffect(() => {
    void load();
  }, [load]);

  const totalPages = data ? Math.max(1, Math.ceil(data.total / PAGE_SIZE)) : 1;
  const items = data?.items ?? [];

  // A refresh can shrink the filtered list below the current page; step back instead of showing an empty table.
  useEffect(() => {
    if (data && page > totalPages) setPage(totalPages);
  }, [data, page, totalPages]);

  const onSearch = (e: FormEvent) => {
    e.preventDefault();
    setPage(1);
    setSearch(searchInput.trim());
  };

  return (
    <SettingsSection
      id="attempts"
      title="Attempts queue"
      description="Held and in-flight Paper-Based attempts. Open one to see the original pages beside both reads, then approve, correct, request a re-upload, hold, release or requeue."
      actions={
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      }
    >
      <div className="space-y-4">
        <form onSubmit={onSearch} className="flex flex-wrap items-end gap-3" aria-label="Filter attempts">
          <NativeSelect
            label="Status"
            wrapperClassName="w-56"
            options={STATUS_OPTIONS}
            value={status}
            onChange={(e) => {
              setPage(1);
              setStatus(e.target.value);
            }}
          />
          <Input
            label="Search by user, attempt or submission id"
            wrapperClassName="w-72"
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
          />
          <Button type="submit" variant="secondary" size="md" startIcon={<Search className="h-4 w-4" />}>
            Search
          </Button>
          {search ? (
            <Button
              type="button"
              variant="ghost"
              size="md"
              onClick={() => {
                setSearchInput('');
                setSearch('');
                setPage(1);
              }}
            >
              Clear search
            </Button>
          ) : null}
        </form>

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
              <caption className="sr-only">Paper-Based attempts</caption>
              <thead>
                <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                  <th scope="col" className="px-3 py-2 text-start">Created</th>
                  <th scope="col" className="px-3 py-2 text-start">User</th>
                  <th scope="col" className="px-3 py-2 text-start">Profession</th>
                  <th scope="col" className="px-3 py-2 text-start">Status</th>
                  <th scope="col" className="px-3 py-2 text-end">Pages</th>
                  <th scope="col" className="px-3 py-2 text-start">Reason / error</th>
                  <th scope="col" className="px-3 py-2 text-end">Review</th>
                </tr>
              </thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={7} className="px-3 py-3 text-admin-fg-muted">No attempts match this filter.</td></tr>
                ) : items.map((r) => (
                  <tr
                    key={r.id}
                    className="cursor-pointer border-t border-admin-border align-top hover:bg-[var(--admin-state-hover)]"
                    onClick={() => setOpenId(r.id)}
                  >
                    <td className="px-3 py-2 text-xs text-admin-fg-muted">{fmtDateTime(r.createdAt)}</td>
                    <td className="px-3 py-2 break-all font-medium text-admin-fg-strong">{r.userId}</td>
                    <td className="px-3 py-2">{r.profession}</td>
                    <td className="px-3 py-2">
                      <div className="flex flex-wrap items-center gap-1">
                        <Badge variant={statusVariant(r.status)} size="sm">{r.status}</Badge>
                        {r.adminHold ? <Badge variant="warning" size="sm">Admin hold</Badge> : null}
                        {r.submittedLate ? <Badge variant="muted" size="sm">Late</Badge> : null}
                      </div>
                      <span className="mt-0.5 block text-2xs text-admin-fg-muted">{r.verificationState}</span>
                    </td>
                    <td className="px-3 py-2 text-end tabular-nums">{fmtCount(r.pageCount)}</td>
                    <td className="px-3 py-2 text-xs text-admin-fg-muted">
                      {r.statusReason ?? DASH}
                      {r.lastErrorCode ? <span className="block text-danger-strong">{r.lastErrorCode}</span> : null}
                    </td>
                    <td className="px-3 py-2 text-end">
                      <div className="flex flex-wrap justify-end gap-2">
                        {canWordReview && r.status === 'awaiting_word_review' ? (
                          <Button asChild variant="primary" size="sm" onClick={(e) => e.stopPropagation()}>
                            <Link href={wordReviewTaskHref(r.id)} aria-label={`Open word review for attempt ${r.id}`}>
                              Open word review
                            </Link>
                          </Button>
                        ) : null}
                        <Button
                          variant="outline"
                          size="sm"
                          aria-label={`Review attempt ${r.id} for user ${r.userId}`}
                          onClick={(e) => {
                            e.stopPropagation();
                            setOpenId(r.id);
                          }}
                        >
                          Review
                        </Button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <div className="flex flex-wrap items-center justify-between gap-2 text-sm text-admin-fg-muted">
          <span>{data ? `${fmtCount(data.total)} attempt${data.total === 1 ? '' : 's'} - page ${page} of ${totalPages}` : DASH}</span>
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

      {openId ? (
        <AttemptDetailDialog
          key={openId}
          attemptId={openId}
          onClose={() => setOpenId(null)}
          onChanged={() => void load()}
        />
      ) : null}
    </SettingsSection>
  );
}
