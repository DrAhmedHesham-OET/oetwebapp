'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Items = dynamic(() => import('@/components/admin/content/panels/import-items-panel'), { loading });
const Papers = dynamic(() => import('@/components/admin/content/panels/import-papers-panel'), { loading });
const Vocabulary = dynamic(() => import('@/components/admin/content/panels/import-vocabulary-panel'), { loading });
const Cards = dynamic(() => import('@/components/admin/content/panels/import-cards-panel'), { loading });
const Folder = dynamic(() => import('@/components/admin/content/panels/import-folder-panel'), { loading });

const WRITE = [AdminPermission.ContentWrite];

// Each tab keeps the gate its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'items', label: 'Items', permissions: WRITE, render: () => <Items /> },
  { id: 'papers', label: 'Papers', permissions: WRITE, render: () => <Papers /> },
  { id: 'vocabulary', label: 'Vocabulary', permissions: WRITE, render: () => <Vocabulary /> },
  { id: 'cards', label: 'Role-play cards', permissions: WRITE, render: () => <Cards /> },
  {
    id: 'folder',
    label: 'Content folder',
    permissions: [AdminPermission.ContentWrite, AdminPermission.ContentPublish],
    render: () => <Folder />,
  },
];

/** Every content import in one page: CSV/ZIP items, paper ZIPs, vocabulary, role-play cards, the real content folder. */
export default function AdminContentImportHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Import"
        description="Bulk imports with required source provenance and audit trail: generic CSV and ZIP items, chunked paper ZIPs, vocabulary CSV, role-play cards, and the real content folder."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
