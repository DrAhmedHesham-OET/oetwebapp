'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { SamiLiveRun } from '@/components/domain/admin/ai-assistant/sami-live-run';
import { SamiKnowledgeReindex } from '@/components/domain/admin/ai-assistant/sami-knowledge-reindex';

const loading = () => <p className="text-sm text-muted">Loading…</p>;

const Overview = dynamic(() => import('@/components/admin/ai/panels/sami-overview-panel'), { loading });
const Model = dynamic(() => import('@/components/admin/ai/panels/sami-model-panel'), { loading });
const Usage = dynamic(() => import('@/components/admin/ai/panels/sami-usage-panel'), { loading });
const Threads = dynamic(() => import('@/components/admin/ai/panels/sami-threads-panel'), { loading });
const Access = dynamic(() => import('@/components/admin/ai/panels/sami-access-panel'), { loading });
const Quality = dynamic(() => import('@/components/admin/ai/panels/sami-quality-panel'), { loading });
const ContentGaps = dynamic(() => import('@/components/admin/ai/panels/sami-content-gaps-panel'), { loading });
const TeachingGaps = dynamic(() => import('@/components/admin/ai/panels/sami-teaching-gaps-panel'), { loading });
const Navigation = dynamic(() => import('@/components/admin/ai/panels/sami-navigation-panel'), { loading });
const Sources = dynamic(() => import('@/components/admin/ai/panels/sami-sources-panel'), { loading });
const Brand = dynamic(() => import('@/components/admin/ai/panels/sami-brand-profile-panel'), { loading });

function Gaps() {
  return (
    <div className="space-y-10">
      <section aria-label="Content gaps">
        <h2 className="mb-3 text-lg font-semibold text-admin-fg-strong">Content gaps</h2>
        <ContentGaps />
      </section>
      <section aria-label="Teaching gaps">
        <h2 className="mb-3 text-lg font-semibold text-admin-fg-strong">Teaching gaps</h2>
        <TeachingGaps />
      </section>
    </div>
  );
}

const TABS: HubTab[] = [
  { id: 'overview', label: 'Overview', render: () => <Overview /> },
  { id: 'model', label: 'Model', render: () => <Model /> },
  { id: 'usage', label: 'Usage', render: () => <Usage /> },
  { id: 'threads', label: 'Threads', render: () => <Threads /> },
  { id: 'access', label: 'Access', render: () => <Access /> },
  { id: 'quality', label: 'Quality', render: () => <Quality /> },
  { id: 'gaps', label: 'Gaps', render: () => <Gaps /> },
  { id: 'navigation', label: 'Navigation', render: () => <Navigation /> },
  { id: 'sources', label: 'Sources', render: () => <Sources /> },
  { id: 'brand', label: 'Brand profile', render: () => <Brand /> },
  {
    id: 'live',
    label: 'Live run',
    render: () => (
      <>
        <SamiLiveRun />
        <SamiKnowledgeReindex />
      </>
    ),
  },
];

/** Everything about Sami (the learner assistant and learning companion) in one page. */
export default function AdminSamiHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Sami"
        description="Sami's model, usage, conversations, access, quality, gaps, navigation, sources, brand profile and live run."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
