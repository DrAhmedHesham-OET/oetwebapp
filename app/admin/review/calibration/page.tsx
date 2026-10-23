'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Speaking = dynamic(() => import('@/components/admin/review/panels/calibration-speaking-panel'), { loading });
const Graders = dynamic(() => import('@/components/admin/review/panels/calibration-graders-panel'), { loading });
const Runs = dynamic(() => import('@/components/admin/review/panels/calibration-runs-panel'), { loading });
const Private = dynamic(() => import('@/components/admin/review/panels/calibration-private-panel'), { loading });
const ReviewAudit = dynamic(() => import('@/components/admin/review/panels/calibration-review-audit-panel'), { loading });
const Writing = dynamic(() => import('@/components/admin/review/panels/calibration-writing-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'speaking', label: 'Speaking', permissions: [AdminPermission.ReviewOps], render: () => <Speaking /> },
  { id: 'graders', label: 'Graders', permissions: [AdminPermission.ContentWrite], render: () => <Graders /> },
  { id: 'runs', label: 'Runs', permissions: [AdminPermission.ContentWrite], render: () => <Runs /> },
  { id: 'review-audit', label: 'Reviewer audit', permissions: [AdminPermission.ContentWrite], render: () => <ReviewAudit /> },
  { id: 'private', label: 'Private', permissions: [AdminPermission.ReviewOps], render: () => <Private /> },
  { id: 'writing', label: 'Writing', permissions: [AdminPermission.QualityAnalytics], render: () => <Writing /> },
];

/** Every calibration view in one page: tutor drift, grader calibration and runs, private speaking, Writing. */
export default function AdminReviewCalibrationHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Calibration"
        description="How tutors and graders compare with gold-standard marks."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
