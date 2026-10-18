'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Overview = dynamic(() => import('@/components/admin/review/panels/analytics-overview-panel'), { loading });
const Cohort = dynamic(() => import('@/components/admin/review/panels/analytics-cohort-panel'), { loading });
const Content = dynamic(() => import('@/components/admin/review/panels/analytics-content-panel'), { loading });
const Tutors = dynamic(() => import('@/components/admin/review/panels/analytics-tutors-panel'), { loading });
const Listening = dynamic(() => import('@/components/admin/review/panels/analytics-listening-panel'), { loading });
const Reading = dynamic(() => import('@/components/admin/review/panels/analytics-reading-panel'), { loading });
const Speaking = dynamic(() => import('@/components/admin/review/panels/analytics-speaking-panel'), { loading });
const Mocks = dynamic(() => import('@/components/admin/review/panels/analytics-mocks-panel'), { loading });

// Every analytics page needed quality analytics; the route permission in adminRoutePermissionMap is explicit.
const TABS: HubTab[] = [
  { id: 'overview', label: 'Overview', render: () => <Overview /> },
  { id: 'cohort', label: 'Cohorts', render: () => <Cohort /> },
  { id: 'content', label: 'Content', render: () => <Content /> },
  { id: 'tutors', label: 'Tutors', render: () => <Tutors /> },
  { id: 'listening', label: 'Listening', render: () => <Listening /> },
  { id: 'reading', label: 'Reading', render: () => <Reading /> },
  { id: 'speaking', label: 'Speaking', render: () => <Speaking /> },
  { id: 'mocks', label: 'Mocks', render: () => <Mocks /> },
];

/** Learner, content and tutor analytics in one page. Revenue and churn live under People & Billing > Revenue. */
export default function AdminReviewAnalyticsHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Analytics"
        description="Business intelligence overview, learner cohorts, content effectiveness, tutor efficiency, and Listening, Reading, Speaking and mock analytics. Revenue and churn are on the Revenue page."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
