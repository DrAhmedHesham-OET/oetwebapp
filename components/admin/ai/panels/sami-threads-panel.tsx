'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { MessageSquare, Archive, Eye, ShieldCheck } from 'lucide-react';
import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Toast } from '@/components/ui/alert';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { apiClient } from '@/lib/api';
import { BulkActionBar } from '@/components/ui/bulk-action-bar';

type ToastState = { variant: 'success' | 'error'; message: string } | null;

interface ThreadRow {
  id: string;
  userId: string;
  userName: string;
  userRole: string;
  title: string;
  messageCount: number;
  createdAt: string;
  lastActiveAt: string;
  status: 'active' | 'archived' | 'terminated';
}

interface ThreadsResponse {
  items: ThreadRow[];
  totalCount: number;
  page: number;
  pageSize: number;
}

type PageStatus = 'loading' | 'success' | 'error';

function statusBadgeVariant(status: ThreadRow['status']): 'success' | 'danger' | 'warning' | 'default' {
  switch (status) {
    case 'active': return 'success';
    case 'archived': return 'default';
    case 'terminated': return 'danger';
    default: return 'default';
  }
}

export default function AiAssistantThreadsPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [threads, setThreads] = useState<ThreadRow[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize] = useState(20);

  const [filterRole, setFilterRole] = useState('');
  const [filterUser, setFilterUser] = useState('');
  const [filterDateFrom, setFilterDateFrom] = useState('');
  const [filterDateTo, setFilterDateTo] = useState('');

  const [archiveTarget, setArchiveTarget] = useState<ThreadRow | null>(null);
  const [archiving, setArchiving] = useState(false);
  const [selectedKeys, setSelectedKeys] = useState<Set<string>>(new Set());
  const [bulkArchiving, setBulkArchiving] = useState(false);
  const [toast, setToast] = useState<ToastState>(null);

  const loadThreads = useCallback(async () => {
    try {
      setStatus('loading');
      const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
      if (filterRole) params.set('role', filterRole);
      if (filterUser) params.set('user', filterUser);
      if (filterDateFrom) params.set('from', filterDateFrom);
      if (filterDateTo) params.set('to', filterDateTo);

      const data = await apiClient.get<ThreadsResponse>(`/v1/admin/ai-assistant/threads?${params.toString()}`);
      setThreads(data.items);
      setTotalCount(data.totalCount);
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, [page, pageSize, filterRole, filterUser, filterDateFrom, filterDateTo]);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') {
      loadThreads();
    }
  }, [isAuthenticated, role, loadThreads]);

  const handleArchive = useCallback(async () => {
    if (!archiveTarget) return;
    try {
      setArchiving(true);
      await apiClient.delete(`/v1/admin/ai-assistant/threads/${archiveTarget.id}`);
      setArchiveTarget(null);
      loadThreads();
    } catch (e) {
      setToast({ variant: 'error', message: `Failed to archive thread: ${(e as Error).message}` });
    } finally {
      setArchiving(false);
    }
  }, [archiveTarget, loadThreads]);

  const handleBulkArchive = useCallback(async () => {
    const ids = Array.from(selectedKeys);
    if (ids.length === 0) return;
    setBulkArchiving(true);
    const failures: string[] = [];
    for (const id of ids) {
      try {
        await apiClient.delete(`/v1/admin/ai-assistant/threads/${id}`);
      } catch {
        failures.push(id);
      }
    }
    setBulkArchiving(false);
    setSelectedKeys(new Set());
    loadThreads();
    setToast(
      failures.length === 0
        ? { variant: 'success', message: `Archived ${ids.length} thread${ids.length === 1 ? '' : 's'}.` }
        : { variant: 'error', message: `Archived ${ids.length - failures.length}/${ids.length}; ${failures.length} failed.` }
    );
  }, [selectedKeys, loadThreads]);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'AI Assistant', href: '/admin' },
    { label: 'Threads' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminTableLayout title="AI Assistant Threads" eyebrow="AI Assistant" breadcrumbs={breadcrumbs}>
        <EmptyState
          title="Admin access required"
          description="Sign in as an admin."
          illustration={<ShieldCheck className="h-8 w-8" />}
        />
      </AdminTableLayout>
    );
  }

  const columns: Column<ThreadRow>[] = [
    {
      key: 'userName',
      header: 'User',
      render: (row) => (
        <div className="min-w-0">
          <p className="flex items-center gap-1.5">
            <span className="truncate text-sm font-medium text-admin-fg-strong">{row.userName}</span>
            <Badge variant="primary" intensity="tinted" size="sm">{row.userRole}</Badge>
          </p>
          <p className="truncate text-xs text-admin-fg-muted">{row.userId}</p>
        </div>
      ),
    },
    { key: 'title', header: 'Title', render: (row) => <span className="text-sm text-admin-fg-default">{row.title || 'Untitled'}</span> },
    { key: 'messageCount', header: 'Messages', render: (row) => <span className="text-sm tabular-nums text-admin-fg-default">{row.messageCount}</span> },
    {
      key: 'lastActiveAt',
      header: 'Last active',
      render: (row) => (
        <div>
          <p className="text-xs text-admin-fg-muted">{new Date(row.lastActiveAt).toLocaleString()}</p>
          <p className="text-xs text-admin-fg-muted">Created {new Date(row.createdAt).toLocaleDateString()}</p>
        </div>
      ),
    },
    { key: 'status', header: 'Status', render: (row) => <Badge variant={statusBadgeVariant(row.status)} intensity="tinted" size="sm">{row.status}</Badge> },
    {
      key: 'actions' as keyof ThreadRow,
      header: 'Actions',
      render: (row) => (
        <div className="flex items-center gap-1">
          <Button asChild variant="ghost" size="sm" className="h-7 w-7 p-0">
            <Link href={`/admin/ai-assistant/threads/${row.id}`} aria-label="View thread">
              <Eye className="h-3.5 w-3.5" />
            </Link>
          </Button>
          {row.status === 'active' && (
            <Button variant="ghost" size="sm" className="h-7 w-7 p-0 text-[var(--admin-danger)]" onClick={() => setArchiveTarget(row)} aria-label="Archive thread">
              <Archive className="h-3.5 w-3.5" aria-hidden="true" />
            </Button>
          )}
        </div>
      ),
    },
  ];

  const totalPages = Math.ceil(totalCount / pageSize);
  const activeCount = threads.filter((t) => t.status === 'active').length;
  const archivedCount = threads.filter((t) => t.status === 'archived').length;
  const terminatedCount = threads.filter((t) => t.status === 'terminated').length;

  return (
    <AdminTableLayout
      title="AI Assistant Threads"
      description="Browse, filter and archive Sami threads."
      eyebrow="AI Assistant"
      breadcrumbs={breadcrumbs}
      banner={
        <div className="space-y-4">
        {status === 'error' ? null : (
          <KpiStrip>
            <KpiTile label="Threads" value={totalCount.toLocaleString()} tone="primary" hint="Matching filters" loading={status === 'loading'} />
            <KpiTile label="Active" value={activeCount} tone="success" hint="On this page" loading={status === 'loading'} />
            <KpiTile label="Archived" value={archivedCount} hint="On this page" loading={status === 'loading'} />
            <KpiTile
              label="Terminated"
              value={terminatedCount}
              tone={terminatedCount > 0 ? 'danger' : 'default'}
              hint="On this page"
              loading={status === 'loading'}
            />
          </KpiStrip>
        )}
        <div className="rounded-admin border border-admin-border bg-admin-bg-surface p-4">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
            <h2 className="text-sm font-bold text-admin-fg-strong">
              <MessageSquare className="mr-2 inline-block h-4 w-4 text-admin-fg-muted" />
              Threads
            </h2>
            <div className="flex flex-wrap items-center gap-2">
              <Select
                value={filterRole}
                onChange={(e) => { setFilterRole(e.target.value); setPage(1); }}
                className="h-8 w-32 text-xs"
                options={[
                  { value: '', label: 'All roles' },
                  { value: 'learner', label: 'Learner' },
                  { value: 'expert', label: 'Expert' },
                  { value: 'admin', label: 'Admin' },
                ]}
              />
              <Input
                placeholder="Filter by user…"
                value={filterUser}
                onChange={(e) => { setFilterUser(e.target.value); setPage(1); }}
                className="h-8 w-40 text-xs"
              />
              <Input
                type="date"
                value={filterDateFrom}
                onChange={(e) => { setFilterDateFrom(e.target.value); setPage(1); }}
                className="h-8 w-32 text-xs"
              />
              <Input
                type="date"
                value={filterDateTo}
                onChange={(e) => { setFilterDateTo(e.target.value); setPage(1); }}
                className="h-8 w-32 text-xs"
              />
            </div>
          </div>
        </div>
        </div>
      }
      footer={
        totalPages > 1 ? (
          <div className="flex items-center justify-between rounded-admin border border-admin-border bg-admin-bg-surface px-4 py-3">
            <p className="text-xs text-admin-fg-muted">
              Page {page} of {totalPages} ({totalCount} total)
            </p>
            <div className="flex gap-1">
              <Button variant="ghost" size="sm" disabled={page <= 1} onClick={() => setPage((p) => p - 1)} className="h-7 px-2 text-xs">
                Previous
              </Button>
              <Button variant="ghost" size="sm" disabled={page >= totalPages} onClick={() => setPage((p) => p + 1)} className="h-7 px-2 text-xs">
                Next
              </Button>
            </div>
          </div>
        ) : null
      }
    >
      <AsyncStateWrapper status={status} onRetry={loadThreads}>
        <DataTable
          columns={columns}
          data={threads}
          keyExtractor={(row) => row.id}
          emptyMessage="No threads found"
          selectable
          selectedKeys={selectedKeys}
          onSelectionChange={setSelectedKeys}
        />
        <BulkActionBar
          selectedCount={selectedKeys.size}
          onClearSelection={() => setSelectedKeys(new Set())}
          actions={[
            {
              key: 'archive',
              label: bulkArchiving ? 'Archiving…' : 'Archive selected',
              variant: 'danger',
              onClick: handleBulkArchive,
            },
          ]}
        />
      </AsyncStateWrapper>

      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}

      {archiveTarget && (
        <Modal open onClose={() => setArchiveTarget(null)} title="Archive thread">
          <div className="p-4">
            <p className="text-sm text-admin-fg-strong">
              Are you sure you want to archive the thread <span className="font-semibold">&ldquo;{archiveTarget.title || 'Untitled'}&rdquo;</span> by {archiveTarget.userName}?
            </p>
            <p className="mt-2 text-xs text-admin-fg-muted">
              This will terminate any active session and mark the thread as archived.
            </p>
            <div className="mt-4 flex justify-end gap-2">
              <Button variant="ghost" size="sm" onClick={() => setArchiveTarget(null)}>Cancel</Button>
              <Button variant="destructive" size="sm" onClick={handleArchive} disabled={archiving}>
                {archiving ? 'Archiving…' : 'Archive'}
              </Button>
            </div>
          </div>
        </Modal>
      )}
    </AdminTableLayout>
  );
}
