'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Alerts = dynamic(() => import('@/components/admin/system/panels/health-alerts-panel'), { loading });
const Launch = dynamic(() => import('@/components/admin/system/panels/health-launch-panel'), { loading });
const Ultimate = dynamic(() => import('@/components/admin/system/panels/health-ultimate-panel'), { loading });

// All three pages were system-admin only; the route permission in adminRoutePermissionMap is explicit.
const TABS: HubTab[] = [
  { id: 'alerts', label: 'Alerts', render: () => <Alerts /> },
  { id: 'launch', label: 'Launch', render: () => <Launch /> },
  { id: 'ultimate', label: 'Ultimate course', render: () => <Ultimate /> },
];

/** Is the platform OK? Live alerts, the launch checklist, and the Ultimate course readiness per profession. */
export default function AdminSystemHealthHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Health"
        description="Platform alerts, the launch readiness checklist, and the PASS/FAIL readiness of the Ultimate OET Course plans per profession. Review SLA and security events stay on their own pages."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
