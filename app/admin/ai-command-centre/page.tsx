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
const WritingStudio = dynamic(() => import('@/components/domain/admin/ai-command-centre/writing-studio-panel'), { loading });
const SpeakingStudio = dynamic(() => import('@/components/domain/admin/ai-command-centre/speaking-studio-panel'), { loading });
const VoiceStudio = dynamic(() => import('@/components/domain/admin/ai-command-centre/voice-studio-panel'), { loading });
const LibraryTools = dynamic(() => import('@/components/domain/admin/ai-command-centre/library-panel'), { loading });
const TutorBook = dynamic(() => import('@/components/domain/admin/ai-command-centre/tutor-book-panel'), { loading });
const Knowledge = dynamic(() => import('@/components/domain/admin/ai-command-centre/knowledge-panel'), { loading });
const Foundations = dynamic(() => import('@/components/domain/admin/ai-command-centre/foundations-panel'), { loading });
const Playground = dynamic(() => import('@/components/domain/admin/ai-command-centre/playground-panel'), { loading });
const Operations = dynamic(() => import('@/components/domain/admin/ai-command-centre/operations-panel'), { loading });
const QaLab = dynamic(() => import('@/components/domain/admin/ai-command-centre/qa-lab-panel'), { loading });
const Bulk = dynamic(() => import('@/components/domain/admin/ai-command-centre/bulk-panel'), { loading });
const ReadingFactory = dynamic(() => import('@/components/domain/admin/ai-command-centre/reading-panel'), { loading });

const VIEW = [AdminPermission.AiccReview, AdminPermission.AiccEdit];

const TABS: HubTab[] = [
  { id: 'overview', label: 'Overview', permissions: VIEW, render: () => <Overview /> },
  { id: 'agents', label: 'Agents and bundles', permissions: VIEW, render: () => <Agents /> },
  { id: 'library', label: 'Library and publishing', permissions: VIEW, render: () => <Assets /> },
  { id: 'review', label: 'Review centre', permissions: VIEW, render: () => <Review /> },
  { id: 'jobs', label: 'Jobs', permissions: VIEW, render: () => <Jobs /> },
  { id: 'ledger', label: 'Usage ledger', permissions: VIEW, render: () => <Ledger /> },
  { id: 'writing', label: 'Writing Factory', permissions: VIEW, render: () => <WritingStudio /> },
  { id: 'speaking', label: 'Speaking Factory', permissions: VIEW, render: () => <SpeakingStudio /> },
  { id: 'reading', label: 'Reading Factory', permissions: VIEW, render: () => <ReadingFactory key="reading" /> },
  { id: 'listening', label: 'Listening Factory', permissions: VIEW, render: () => <ReadingFactory key="listening" skill="listening" /> },
  { id: 'bulk', label: 'Bulk upload and review', permissions: VIEW, render: () => <Bulk /> },
  { id: 'voice', label: 'Voice Studio', permissions: VIEW, render: () => <VoiceStudio /> },
  { id: 'foundations', label: 'Reading and Listening', permissions: VIEW, render: () => <Foundations /> },
  { id: 'knowledge', label: 'Knowledge centre', permissions: VIEW, render: () => <Knowledge /> },
  { id: 'library-tools', label: 'Exports and library', permissions: VIEW, render: () => <LibraryTools /> },
  { id: 'tutor-book', label: 'Tutor Book builder', permissions: VIEW, render: () => <TutorBook /> },
  { id: 'playground', label: 'Playground', permissions: VIEW, render: () => <Playground /> },
  { id: 'operations', label: 'Operations', permissions: VIEW, render: () => <Operations /> },
  { id: 'qa', label: 'QA Lab', permissions: VIEW, render: () => <QaLab /> },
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
        description="Agents, release bundles, jobs, content versions, human approval and the audit trail. The Reading and Listening factories make supervised drafts; nothing is published to learners, and no Listening audio is produced."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
