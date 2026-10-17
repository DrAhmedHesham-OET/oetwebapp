'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AiFeatureRoutesPanel } from '@/components/domain/ai-feature-routes-panel';
import { AiFeatureToolGrantsPanel } from '@/components/domain/ai-feature-tool-grants-panel';
import { AiProviderAutoSelectionPanel } from '@/components/domain/ai-provider-capability-panel';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Ubag = dynamic(() => import('@/components/admin/ai/panels/routing-ubag-panel'), { loading });
const Eval = dynamic(() => import('@/components/admin/ai/panels/routing-eval-panel'), { loading });

/** Which provider and model serves which feature: default candidates, per-feature routes and tool grants. */
function RoutesTab() {
  return (
    <div className="space-y-6">
      <AiProviderAutoSelectionPanel />
      <AiFeatureRoutesPanel />
      <AiFeatureToolGrantsPanel />
    </div>
  );
}

const TABS: HubTab[] = [
  { id: 'routes', label: 'Routes', render: () => <RoutesTab /> },
  { id: 'ubag', label: 'UBAG', render: () => <Ubag /> },
  { id: 'eval', label: 'Evaluation', render: () => <Eval /> },
];

export default function AdminAiRoutingHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Routing"
        description="Which provider and model serves each AI feature: default candidates, per-feature routes, tool grants, the UBAG toggle board and evaluation settings. Grading order and fallbacks stay on Pipelines; provider keys stay on Providers."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
