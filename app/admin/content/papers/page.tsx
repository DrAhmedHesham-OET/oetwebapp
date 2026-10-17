'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { usePathname, useRouter, useSearchParams } from 'next/navigation';
import { FileText, Plus, Archive as ArchiveIcon } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Toast } from '@/components/ui/alert';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { useCurrentUser } from '@/lib/hooks/use-current-user';
import { DEFAULT_CONTENT_SOURCE_PROVENANCE } from '@/lib/content-upload-defaults';
import {
  archiveContentPaper,
  createContentPaper,
  listContentPapers,
  type ContentPaperDto,
} from '@/lib/content-upload-api';
import { BulkActionBar } from '@/components/ui/bulk-action-bar';

type PageStatus = 'loading' | 'success' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;

const SUBTESTS = [
  { value: '', label: 'All subtests' },
  { value: 'listening', label: 'Listening' },
  { value: 'reading', label: 'Reading' },
  { value: 'writing', label: 'Writing' },
  { value: 'speaking', label: 'Speaking' },
];

const STATUSES = [
  { value: '', label: 'Any status' },
  { value: 'Draft', label: 'Draft' },
  { value: 'InReview', label: 'In review' },
  { value: 'Published', label: 'Published' },
  { value: 'Archived', label: 'Archived' },
];

type SubtestCode = 'listening' | 'reading' | 'writing' | 'speaking';

function normalizeSubtest(value: string | null): SubtestCode | '' {
  if (value === 'listening' || value === 'reading' || value === 'writing' || value === 'speaking') {
    return value;
  }
  return '';
}

export default function ContentPapersListPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const { user } = useCurrentUser();
  const canWriteContent = hasPermission(user?.adminPermissions, AdminPermission.ContentWrite);
  const router = useRouter();
  const pathname = usePathname();
  const searchParams = useSearchParams();

  const initialSubtest = normalizeSubtest(searchParams?.get('subtest') ?? '');
  const initialStatus = searchParams?.get('status') ?? '';
  const initialSearch = searchParams?.get('search') ?? '';

  const [status, setStatus] = useState<PageStatus>('loading');
  const [rows, setRows] = useState<ContentPaperDto[]>([]);
  const [toast, setToast] = useState<ToastState>(null);

  const [filterSubtest, setFilterSubtest] = useState<string>(initialSubtest);
  const [filterStatus, setFilterStatus] = useState<string>(initialStatus);
  const [search, setSearch] = useState<string>(initialSearch);

  const [showCreate, setShowCreate] = useState(false);
  const [newSubtest, setNewSubtest] = useState<SubtestCode>(
    (initialSubtest || 'listening') as SubtestCode,
  );
  const [newTitle, setNewTitle] = useState('');
  const [newApplyAll, setNewApplyAll] = useState(true);
  const [newProfession, setNewProfession] = useState('medicine');
  const [newProvenance, setNewProvenance] = useState(DEFAULT_CONTENT_SOURCE_PROVENANCE);
  const [saving, setSaving] = useState(false);
  const [selectedKeys, setSelectedKeys] = useState<Set<string>>(new Set());

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const data = await listContentPapers({
        subtest: filterSubtest || undefined,
        status: filterStatus || undefined,
        search: search || undefined,
        pageSize: 100,
      });
      setRows(data);
      setStatus('success');
    } catch (e) {
      setStatus('error');
      setToast({ variant: 'error', message: `Failed to load papers: ${(e as Error).message}` });
    }
  }, [filterSubtest, filterStatus, search]);

  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  // Sync filters → URL (debounced for free-text search). Deep-linkable on reload.
  useEffect(() => {
    if (!pathname) return;
    const timer = setTimeout(() => {
      const qs = new URLSearchParams();
      if (filterSubtest) qs.set('subtest', filterSubtest);
      if (filterStatus) qs.set('status', filterStatus);
      if (search) qs.set('search', search);
      const next = qs.toString();
      const target = next ? `${pathname}?${next}` : pathname;
      const current = `${pathname}${searchParams?.toString() ? `?${searchParams.toString()}` : ''}`;
      if (target !== current) {
        router.replace(target);
      }
    }, 300);
    return () => clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [filterSubtest, filterStatus, search, pathname, router]);

  const createNow = async () => {
    if (!canWriteContent) return;
    setSaving(true);
    try {
      const paper = await createContentPaper({
        subtestCode: newSubtest,
        title: newTitle.trim(),
        appliesToAllProfessions: newApplyAll,
        professionId: newApplyAll ? null : newProfession,
        estimatedDurationMinutes: newSubtest === 'listening' ? 45 : newSubtest === 'reading' ? 60 : 45,
        priority: 0,
        sourceProvenance: newProvenance.trim() || DEFAULT_CONTENT_SOURCE_PROVENANCE,
      });
      setToast({ variant: 'success', message: `Created paper "${paper.title}"` });
      setShowCreate(false);
      setNewTitle('');
      setNewProvenance(DEFAULT_CONTENT_SOURCE_PROVENANCE);
      await load();
    } catch (e) {
      const detail = (e as Error & { detail?: { error?: string } }).detail;
      setToast({ variant: 'error', message: detail?.error ?? (e as Error).message });
    } finally { setSaving(false); }
  };

  const archive = useCallback(async (id: string) => {
    if (!canWriteContent) return;
    try {
      await archiveContentPaper(id);
      setToast({ variant: 'success', message: 'Paper archived.' });
      await load();
    } catch (e) {
      setToast({ variant: 'error', message: `Archive failed: ${(e as Error).message}` });
    }
  }, [canWriteContent, load]);

  const columns: Column<ContentPaperDto>[] = useMemo(() => [
    { key: 'st', header: 'Subtest', render: (p) => <Badge variant="info">{p.subtestCode}</Badge> },
    {
      key: 't', header: 'Title', render: (p) => canWriteContent ? (
        <Link href={`/admin/content/papers/${p.id}`} className="font-medium hover:text-primary">
          {p.title}
        </Link>
      ) : <span className="font-medium">{p.title}</span>,
    },
    { key: 'sl', header: 'Slug', render: (p) => <span className="font-mono text-xs">{p.slug}</span> },
    {
      key: 'sc', header: 'Scope', render: (p) => p.appliesToAllProfessions
        ? <Badge variant="muted">All professions</Badge>
        : <Badge variant="info">{p.professionId ?? '-'}</Badge>,
    },
    { key: 'cl', header: 'Card / Letter', render: (p) => p.cardType ?? p.letterType ?? '-' },
    {
      key: 'st2', header: 'Status', render: (p) => <Badge variant={
        p.status === 'Published' ? 'success'
          : p.status === 'Archived' ? 'muted'
          : p.status === 'InReview' ? 'warning' : 'default'
      }>{p.status}</Badge>,
    },
    { key: 'u', header: 'Updated', render: (p) => new Date(p.updatedAt).toLocaleString() },
    {
      key: 'a', header: 'Actions', render: (p) => canWriteContent ? (
        <div className="flex gap-2">
          <Link
            href={`/admin/content/papers/${p.id}`}
            className="inline-flex min-h-9 items-center rounded px-3 py-2 text-sm font-semibold text-admin-fg-strong hover:bg-admin-bg-subtle"
          >
            Edit
          </Link>
          {p.status !== 'Archived' && (
            <Button variant="ghost" size="sm" onClick={() => void archive(p.id)}>
              <ArchiveIcon className="w-4 h-4" /> Archive
            </Button>
          )}
        </div>
      ) : <span className="text-xs text-muted">Read only</span>,
    },
  ], [archive, canWriteContent]);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Content', href: '/admin/content' },
    { label: 'Papers' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminTableLayout title="Content Papers" breadcrumbs={breadcrumbs}>
        <p className="p-6 text-sm text-admin-fg-muted">Admin access required.</p>
      </AdminTableLayout>
    );
  }

  return (
    <AdminTableLayout
      eyebrow="CMS"
      icon={<FileText className="w-5 h-5" />}
      title="Content Papers"
      description="Author and publish Listening, Reading, Writing, and Speaking papers. Uploaded files are stored content-addressed and dedup automatically."
      breadcrumbs={breadcrumbs}
      actions={canWriteContent ? (
        <div className="flex flex-wrap items-center gap-2">
          <Button variant="primary" size="sm" onClick={() => {
            setNewProvenance(DEFAULT_CONTENT_SOURCE_PROVENANCE);
            setShowCreate(true);
          }}>
            <Plus className="w-4 h-4 mr-1.5" /> New paper
          </Button>
          <Button variant="outline" size="sm" asChild>
            <Link href="/admin/content/import?view=papers">Bulk import</Link>
          </Button>
        </div>
      ) : undefined}
      banner={
        <Card>
          <CardHeader><CardTitle>Filters</CardTitle></CardHeader>
          <CardContent>
            <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
              <Select label="Subtest" value={filterSubtest} onChange={(e) => setFilterSubtest(e.target.value)} options={SUBTESTS} />
              <Select label="Status" value={filterStatus} onChange={(e) => setFilterStatus(e.target.value)} options={STATUSES} />
              <Input label="Search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Title or slug" />
            </div>
          </CardContent>
        </Card>
      }
    >
      <AsyncStateWrapper status={status}>
        <DataTable data={rows} columns={columns} keyExtractor={(p) => p.id} selectable selectedKeys={selectedKeys} onSelectionChange={setSelectedKeys} />
        <div className="p-4">
          <BulkActionBar
            selectedCount={selectedKeys.size}
            onClearSelection={() => setSelectedKeys(new Set())}
            actions={[
              { key: 'archive', label: 'Archive selected', variant: 'danger', onClick: () => {} },
              { key: 'publish', label: 'Publish selected', onClick: () => {} },
            ]}
          />
        </div>
      </AsyncStateWrapper>

      <Modal open={showCreate && canWriteContent} onClose={() => setShowCreate(false)} title="Create paper">
        <div className="grid grid-cols-2 gap-4">
          <Select
            label="Subtest"
            value={newSubtest}
            onChange={(e) => setNewSubtest(e.target.value as typeof newSubtest)}
            options={[
              { value: 'listening', label: 'Listening' },
              { value: 'reading', label: 'Reading' },
              { value: 'writing', label: 'Writing' },
              { value: 'speaking', label: 'Speaking' },
            ]}
          />
          <Input label="Title" value={newTitle} onChange={(e) => setNewTitle(e.target.value)} placeholder="e.g. Listening Sample 1" />
          <label className="flex items-center gap-2 col-span-2">
            <input type="checkbox" checked={newApplyAll} onChange={(e) => setNewApplyAll(e.target.checked)} />
            Applies to all professions
          </label>
          {!newApplyAll && (
            <Input label="Profession ID" value={newProfession} onChange={(e) => setNewProfession(e.target.value)} />
          )}
          <div className="col-span-2">
            <Input
              label="Source provenance"
              value={newProvenance}
              onChange={(e) => setNewProvenance(e.target.value)}
              placeholder={DEFAULT_CONTENT_SOURCE_PROVENANCE}
            />
          </div>
        </div>
        <div className="flex gap-3 mt-4 justify-end">
          <Button variant="ghost" onClick={() => setShowCreate(false)}>Cancel</Button>
          <Button variant="primary" onClick={() => void createNow()} loading={saving} loadingText="Creating…" disabled={!newTitle.trim()}>Create</Button>
        </div>
      </Modal>

      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}
    </AdminTableLayout>
  );
}
