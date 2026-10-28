'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Orders = dynamic(() => import('@/components/admin/billing/panels/orders-panel'), { loading });
const Refunds = dynamic(() => import('@/components/admin/billing/panels/refunds-panel'), { loading });
const AccessCheck = dynamic(() => import('@/components/admin/billing/panels/access-audit-panel'), { loading });

const TABS: HubTab[] = [
  { id: 'orders', label: 'Orders', render: () => <Orders /> },
  { id: 'refunds', label: 'Refunds', render: () => <Refunds /> },
  { id: 'access', label: 'Access check', render: () => <AccessCheck /> },
];

/** Paid orders waiting on a proof or on fulfilment, refunds, and the paid-access check, in one queue page. */
export default function AdminOrdersHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Orders"
        description="Manual payment proofs, orders awaiting fulfilment, refunds, and the check that paid packages open their content."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
