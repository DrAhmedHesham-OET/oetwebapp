'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Quality = dynamic(() => import('@/components/admin/review/panels/quality-analytics-panel'), { loading });
const ReadingReviews = dynamic(() => import('@/components/admin/review/panels/quality-reading-reviews-panel'), { loading });
const ReadingCohort = dynamic(() => import('@/components/admin/review/panels/quality-reading-cohort-panel'), { loading });
const Placement = dynamic(() => import('@/components/admin/review/panels/quality-placement-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'quality', label: 'Quality', permissions: [AdminPermission.QualityAnalytics], render: () => <Quality /> },
  { id: 'reading', label: 'Reading reviews', permissions: [AdminPermission.AssessmentResultsRead], render: () => <ReadingReviews /> },
  { id: 'cohort', label: 'Reading cohort', permissions: [AdminPermission.QualityAnalytics], render: () => <ReadingCohort /> },
  { id: 'placement', label: 'Placement', permissions: [AdminPermission.ReviewOps], render: () => <Placement /> },
];

/** Marking quality and the smaller review queues: quality analytics, Reading tutor reviews and cohorts, placement. */
export default function AdminReviewQualityHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Quality"
        description="AI and human marking quality, Reading tutor reviews and cohort analytics, and the placement review queue."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
