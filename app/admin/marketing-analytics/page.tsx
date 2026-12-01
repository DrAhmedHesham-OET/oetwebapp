'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const MarketingConnectionsCard = dynamic(() => import('@/components/admin/marketing/marketing-connections-card'), { loading: () => null });
const MarketingAnalyticsView = dynamic(() => import('@/components/admin/marketing/marketing-analytics-view'), {
  loading: () => <p className="text-sm text-muted">Loading…</p>,
});
const AdsFunnelReportView = dynamic(() => import('@/components/admin/marketing/ads-funnel-report'), {
  loading: () => <p className="text-sm text-muted">Loading…</p>,
});

/** Website and Web App traffic, sign-ups, checkouts, confirmed sales and revenue, with downloadable reports for the advertising team. */
export default function AdminMarketingAnalyticsPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Marketing analytics"
        description="Sign-ups, checkouts, confirmed sales and revenue by campaign and course. Every report downloads as CSV, Excel and PDF."
      />
      <Suspense fallback={null}>
        <MarketingConnectionsCard />
        <HubTabs
          tabs={[
            { id: 'reports', label: 'Reports', render: () => <MarketingAnalyticsView /> },
            { id: 'ads-funnel', label: 'Ads funnel', render: () => <AdsFunnelReportView /> },
          ]}
        />
      </Suspense>
    </AdminPageShell>
  );
}
