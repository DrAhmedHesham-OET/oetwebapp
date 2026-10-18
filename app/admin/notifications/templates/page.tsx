'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const General = dynamic(() => import('@/components/admin/system/panels/templates-general-panel'), { loading });
const Billing = dynamic(() => import('@/components/admin/system/panels/templates-billing-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'general', label: 'General', permissions: [AdminPermission.Notifications], render: () => <General /> },
  { id: 'billing', label: 'Billing', permissions: [AdminPermission.BillingRead], render: () => <Billing /> },
];

/** Both notification template systems in one page: platform notifications and billing messages. */
export default function AdminNotificationTemplatesHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Notification templates"
        description="Templates for platform notifications, and the separate set used by billing messages (invoices, dunning, receipts). They are stored separately but managed here."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
