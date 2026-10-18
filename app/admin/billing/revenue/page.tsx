'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Analytics = dynamic(() => import('@/components/admin/billing/panels/revenue-analytics-panel'), { loading });
const Metrics = dynamic(() => import('@/components/admin/billing/panels/revenue-metrics-panel'), { loading });
const Subscriptions = dynamic(() => import('@/components/admin/billing/panels/revenue-subscriptions-panel'), { loading });
const Contribution = dynamic(() => import('@/components/admin/billing/panels/revenue-contribution-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'analytics', label: 'Analytics', permissions: [AdminPermission.BillingRead], render: () => <Analytics /> },
  { id: 'metrics', label: 'Metrics', permissions: [AdminPermission.BillingRead], render: () => <Metrics /> },
  { id: 'subscriptions', label: 'Subscriptions', permissions: [AdminPermission.QualityAnalytics], render: () => <Subscriptions /> },
  { id: 'contribution', label: 'Contribution', permissions: [AdminPermission.BillingRead], render: () => <Contribution /> },
];

/** Revenue, churn and subscription health, and revenue against AI cost. */
export default function AdminBillingRevenueHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Revenue"
        description="Billing analytics and metrics, subscription health and churn, and revenue against AI cost on one cash-basis window."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
