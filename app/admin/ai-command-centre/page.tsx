'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-admin-fg-muted">Loading...</p>;
const Overview = dynamic(() => import('@/components/domain/admin/ai-command-centre/overview-panel'), { loading });
const Agents = dynamic(() => import('@/components/domain/admin/ai-command-centre/agents-panel'), { loading });
const Assets = dynamic(() => import('@/components/domain/admin/ai-command-centre/assets-panel'), { loading });
const Review = dynamic(() => import('@/components/domain/admin/ai-command-centre/review-panel'), { loading });
const Jobs = dynamic(() => import('@/components/domain/admin/ai-command-centre/jobs-panel'), { loading });
const Ledger = dynamic(() => import('@/components/domain/admin/ai-command-centre/ledger-panel'), { loading });
const Audit = dynamic(() => import('@/components/domain/admin/ai-command-centre/audit-panel'), { loading });

const VIEW = [AdminPermission.AiccReview, AdminPermission.AiccEdit];

const TABS: HubTab[] = [
  { id: 'overview', label: 'Overview', permissions: VIEW, render: () => <Overview /> },
  { id: 'agents', label: 'Agents and bundles', permissions: VIEW, render: () => <Agents /> },
  { id: 'library', label: 'Library and publishing', permissions: VIEW, render: () => <Assets /> },
  { id: 'review', label: 'Review centre', permissions: VIEW, render: () => <Review /> },
  { id: 'jobs', label: 'Jobs', permissions: VIEW, render: () => <Jobs /> },
  { id: 'ledger', label: 'Usage ledger', permissions: VIEW, render: () => <Ledger /> },
  { id: 'audit', label: 'Audit log', permissions: [AdminPermission.SystemAdmin], render: () => <Audit /> },
];

/**
 * AI Command Centre: one private control plane for content production, independent review, approval, publication and monitoring
 * (owner specification v2.1, 12 Nov 2026). It does not change candidate marking: the live Writing and Speaking runtimes keep their own
 * pipelines until you adopt a pinned bundle.
 */
export default function AdminAiCommandCentrePage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="AI Command Centre"
        description="Agents, release bundles, jobs, content versions, human approval and the audit trail. Reading and Listening factories are PLANNED until their rulebooks are approved."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
