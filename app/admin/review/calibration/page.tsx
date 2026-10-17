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
const Writing = dynamic(() => import('@/components/admin/review/panels/calibration-writing-panel'), { loading });

// Each tab keeps the permission its old page had; the route permission is the union (adminRoutePermissionMap).
const TABS: HubTab[] = [
  { id: 'speaking', label: 'Speaking', permissions: [AdminPermission.ReviewOps], render: () => <Speaking /> },
  { id: 'graders', label: 'Graders', permissions: [AdminPermission.ContentWrite], render: () => <Graders /> },
  { id: 'runs', label: 'Runs', permissions: [AdminPermission.ContentWrite], render: () => <Runs /> },
  { id: 'private', label: 'Private', permissions: [AdminPermission.ReviewOps], render: () => <Private /> },
  { id: 'writing', label: 'Writing', permissions: [AdminPermission.QualityAnalytics], render: () => <Writing /> },
];

/** Every calibration view in one page: tutor drift, grader calibration and runs, private speaking, Writing. */
export default function AdminReviewCalibrationHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Calibration"
        description="How tutors and AI graders compare with gold-standard marks: Speaking tutor drift, grader calibration and comparison runs, private speaking tutors, and Writing letters."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
