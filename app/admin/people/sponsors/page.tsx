'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Institutions = dynamic(() => import('@/components/admin/people/panels/sponsors-institutions-panel'), { loading });
const Enterprise = dynamic(() => import('@/components/admin/people/panels/sponsors-enterprise-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'institutions', label: 'Institutions', permissions: [AdminPermission.UsersRead], render: () => <Institutions /> },
  { id: 'enterprise', label: 'Enterprise', permissions: [AdminPermission.SystemAdmin], render: () => <Enterprise /> },
];

/** Sponsor, employer and institution accounts: both former pages manage the same sponsors. */
export default function AdminSponsorsHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Sponsors"
        description="Sponsor, employer and institution accounts, and the enterprise cohort management (held until the sponsor portal is enabled)."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
