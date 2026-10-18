'use client';

import { useDeferredValue, useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import { FileText, History, Plus, Search } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { FilterBar, type FilterGroup } from '@/components/ui/filter-bar';
import { Toast } from '@/components/ui/alert';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Pagination } from '@/components/ui/pagination';
import { Input } from '@/components/admin/ui/input';
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/admin/ui/card';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { getAdminContentLibraryData } from '@/lib/admin';
import type { AdminContentRow } from '@/lib/types/admin';

type PageStatus = 'loading' | 'success' | 'empty' | 'error';

export default function AdminContentLibraryPage() {
  const router = useRouter();
  const { isAuthenticated, role } = useAdminAuth();
  const [pageStatus, setPageStatus] = useState<PageStatus>('loading');
  const [rows, setRows] = useState<AdminContentRow[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [searchQuery, setSearchQuery] = useState('');
  const [filters, setFilters] = useState<Record<string, string[]>>({});
  const [reloadNonce, setReloadNonce] = useState(0);
  const [toast, setToast] = useState<{ variant: 'success' | 'error'; message: string } | null>(null);

  const deferredSearchQuery = useDeferredValue(searchQuery.trim());
  const selectedType = filters.type?.[0];
  const selectedProfession = filters.profession?.[0];
  const selectedStatus = filters.status?.[0];

  useEffect(() => {
    let cancelled = false;

    async function load() {
      setPageStatus('loading');
      try {
        const result = await getAdminContentLibraryData({
          page,
          pageSize,
          search: deferredSearchQuery || undefined,
          type: selectedType,
          profession: selectedProfession,
          status: selectedStatus,
        });
        if (cancelled) return;
        if (result.items.length === 0 && result.total > 0 && page > 1) {
          setPage((current) => Math.max(1, current - 1));
          return;
        }
        setRows(result.items);
        setTotal(result.total);
        setPageStatus(result.items.length > 0 ? 'success' : 'empty');
      } catch (error) {
        console.error(error);
        if (!cancelled) {
          setPageStatus('error');
          setToast({ variant: 'error', message: 'Failed to load content library.' });
        }
      }
    }

    load();
    return () => {
      cancelled = true;
    };
  }, [deferredSearchQuery, page, pageSize, reloadNonce, selectedProfession, selectedStatus, selectedType]);

  const filterGroups: FilterGroup[] = [
    {
      id: 'type',
      label: 'Type',
      options: [
        { id: 'writing_task', label: 'Writing' },
        { id: 'speaking_task', label: 'Speaking' },
        { id: 'reading_task', label: 'Reading' },
        { id: 'listening_task', label: 'Listening' },
      ],
    },
    {
      id: 'profession',
      label: 'Profession',
      options: [
        { id: 'medicine', label: 'Medicine' },
        { id: 'nursing', label: 'Nursing' },
        { id: 'dentistry', label: 'Dentistry' },
        { id: 'pharmacy', label: 'Pharmacy' },
        { id: 'physiotherapy', label: 'Physiotherapy' },
      ],
    },
    {
      id: 'status',
      label: 'Status',
      options: [
        { id: 'draft', label: 'Draft' },
        { id: 'published', label: 'Published' },
        { id: 'archived', label: 'Archived' },
      ],
    },
  ];

  const columns: Column<AdminContentRow>[] = [
    { key: 'id', header: 'ID', render: (row) => <span className="font-mono text-xs">{row.id}</span> },
    {
      key: 'title',
      header: 'Title',
      render: (row) => (
        <button className="text-left font-medium text-[var(--admin-primary)] hover:underline" onClick={() => router.push(`/admin/content/${row.id}`)}>
          {row.title}
        </button>
      ),
    },
    { key: 'type', header: 'Type', render: (row) => <span className="capitalize">{row.type.replace('_', ' ')}</span> },
    { key: 'profession', header: 'Profession', render: (row) => <span className="capitalize">{row.profession || 'All'}</span> },
    { key: 'author', header: 'Author', render: (row) => <span className="text-admin-fg-muted">{row.author}</span> },
    {
      key: 'status',
      header: 'Status',
      render: (row) => (
        <Badge variant={row.status === 'published' ? 'success' : row.status === 'archived' ? 'default' : 'warning'}>
          {row.status}
        </Badge>
      ),
    },
    {
      key: 'revisions',
      header: 'Revisions',
      render: (row) => (
        <button
          className="flex items-center gap-1 text-xs text-admin-fg-muted hover:text-admin-fg-strong"
          onClick={() => router.push(`/admin/content/${row.id}/revisions`)}
        >
          <History className="h-3.5 w-3.5" />
          {row.revisionCount}
        </button>
      ),
    },
    { key: 'updatedAt', header: 'Updated', render: (row) => <span className="text-xs text-admin-fg-muted">{new Date(row.updatedAt).toLocaleString()}</span> },
  ];

  const mobileCardRender = (row: AdminContentRow) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate text-xs uppercase tracking-[0.12em] text-admin-fg-muted">{row.id}</p>
          <button className="truncate text-left font-semibold text-[var(--admin-primary)] hover:underline" onClick={() => router.push(`/admin/content/${row.id}`)}>
            {row.title}
          </button>
        </div>
        <Badge variant={row.status === 'published' ? 'success' : row.status === 'archived' ? 'default' : 'warning'}>
          {row.status}
        </Badge>
      </div>

      <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-sm">
        <div className="rounded-admin bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-admin-fg-muted">Type</p>
          <p className="mt-1 font-medium capitalize text-admin-fg-strong">{row.type.replace('_', ' ')}</p>
        </div>
        <div className="rounded-admin bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-admin-fg-muted">Profession</p>
          <p className="mt-1 font-medium capitalize text-admin-fg-strong">{row.profession || 'All'}</p>
        </div>
        <div className="rounded-admin bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-admin-fg-muted">Author</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{row.author}</p>
        </div>
        <div className="rounded-admin bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-admin-fg-muted">Updated</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{new Date(row.updatedAt).toLocaleString()}</p>
        </div>
      </div>

      <div className="flex flex-col gap-2 sm:flex-row">
        <Button variant="outline" size="sm" className="w-full sm:flex-1" onClick={() => router.push(`/admin/content/${row.id}`)}>
          Open
        </Button>
        <Button variant="outline" size="sm" className="w-full sm:flex-1" onClick={() => router.push(`/admin/content/${row.id}/revisions`)} startIcon={<History className="h-4 w-4" />}>
          Revisions ({row.revisionCount})
        </Button>
      </div>
    </div>
  );

  function handleFilterChange(groupId: string, optionId: string) {
    setPage(1);
    setFilters((current) => {
      return {
        ...current,
        [groupId]: current[groupId]?.[0] === optionId ? [] : [optionId],
      };
    });
  }


  if (!isAuthenticated || role !== 'admin') return null;

  return (
    <>
      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}

      <AdminTableLayout
        title="Content Library"
        description="Manage the live OET content catalog, editorial revisions, and publish-ready practice material."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Content', href: '/admin/content' },
          { label: 'Library' },
        ]}
        actions={
          <Button onClick={() => router.push('/admin/content/new')} startIcon={<Plus className="h-4 w-4" />}>
            New Content
          </Button>
        }
        banner={
          <Card>
            <CardHeader>
              <CardTitle>Filters</CardTitle>
              <CardDescription>Filter by subtest, profession, or publication state.</CardDescription>
            </CardHeader>
            <CardContent>
              <div className="space-y-3">
                <div className="max-w-sm">
                  <div className="relative">
                    <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
                    <Input
                      placeholder="Search title, ID, or author"
                      value={searchQuery}
                      onChange={(event) => {
                        setSearchQuery(event.target.value);
                        setPage(1);
                      }}
                      className="pl-9"
                    />
                  </div>
                </div>
                <FilterBar
                  groups={filterGroups}
                  selected={filters}
                  onChange={handleFilterChange}
                  onClear={() => {
                    setFilters({});
                    setSearchQuery('');
                    setPage(1);
                  }}
                />
              </div>
            </CardContent>
          </Card>
        }
      >
        <AsyncStateWrapper
          status={pageStatus}
          onRetry={() => setReloadNonce((current) => current + 1)}
          emptyContent={
            <EmptyState
              icon={<FileText className="h-10 w-10 text-admin-fg-muted" />}
              title="No content items yet"
              description="Create the first publishable content item to start the library."
              primaryAction={{ label: 'Create Content', onClick: () => router.push('/admin/content/new') }}
            />
          }
        >
          <div className="p-4 sm:p-5">
            {rows.length === 0 ? (
              <EmptyState
                icon={<Search className="h-10 w-10 text-admin-fg-muted" />}
                title="No matching content"
                description="Adjust your search or filters to find a content item."
                primaryAction={{
                  label: 'Clear Filters',
                  onClick: () => {
                    setFilters({});
                    setSearchQuery('');
                    setPage(1);
                  },
                }}
              />
            ) : (
              <div className="space-y-4">
                <DataTable columns={columns} data={rows} keyExtractor={(row) => row.id} mobileCardRender={mobileCardRender} />
                <Pagination
                  page={page}
                  pageSize={pageSize}
                  total={total}
                  onPageChange={setPage}
                  onPageSizeChange={setPageSize}
                  itemLabel="item"
                  itemLabelPlural="items"
                />
              </div>
            )}
          </div>
        </AsyncStateWrapper>
      </AdminTableLayout>
    </>
  );
}
