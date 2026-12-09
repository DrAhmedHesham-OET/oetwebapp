'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const loading = () => <p className="text-sm text-muted">Loading…</p>;

const Trial = dynamic(() => import('./_components/free-trial-admin-panel'), { loading });
const Weekly = dynamic(() => import('./_components/weekly-campaigns-panel'), { loading });

// The one-time trial (owner specification of 8 Dec 2026) and the weekly campaigns are mutually exclusive; the master switch and mode live
// on the first tab. The weekly campaign manager is unchanged and keeps its history.
const TABS: HubTab[] = [
  { id: 'trial', label: 'One-time trial', render: () => <Trial /> },
  { id: 'campaigns', label: 'Weekly campaigns', render: () => <Weekly /> },
];

export default function AdminFreePracticePage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Free practice"
        description="Free practice for candidates: the one-time free trial wallet, or the weekly campaigns. Both start switched off; only one mode is on at a time. Paid credits and entitlements are never touched here."
      />
      {/* HubTabs reads the ?view= deep link with useSearchParams, which needs a Suspense boundary. */}
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
