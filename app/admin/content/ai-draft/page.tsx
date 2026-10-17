'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';
import { AdminPermission } from '@/lib/admin-permissions';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Writing = dynamic(() => import('@/components/admin/content/panels/draft-writing-panel'), { loading });
const Vocabulary = dynamic(() => import('@/components/admin/content/panels/draft-vocabulary-panel'), { loading });
const Grammar = dynamic(() => import('@/components/admin/content/panels/draft-grammar-panel'), { loading });
const Pronunciation = dynamic(() => import('@/components/admin/content/panels/draft-pronunciation-panel'), { loading });
const Drills = dynamic(() => import('@/components/admin/content/panels/draft-drills-panel'), { loading });
const Cards = dynamic(() => import('@/components/admin/content/panels/draft-cards-panel'), { loading });

const WRITE = [AdminPermission.ContentWrite];

const TABS: HubTab[] = [
  { id: 'writing', label: 'Writing', permissions: WRITE, render: () => <Writing /> },
  { id: 'vocabulary', label: 'Vocabulary', permissions: WRITE, render: () => <Vocabulary /> },
  { id: 'grammar', label: 'Grammar', permissions: WRITE, render: () => <Grammar /> },
  { id: 'pronunciation', label: 'Pronunciation', permissions: WRITE, render: () => <Pronunciation /> },
  { id: 'drills', label: 'Speaking drills', permissions: WRITE, render: () => <Drills /> },
  { id: 'cards', label: 'Role-play cards', permissions: WRITE, render: () => <Cards /> },
];

/** Every AI-assisted content draft generator in one page. Drafts are always stored as Draft and reviewed before publishing. */
export default function AdminContentAiDraftHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="AI draft"
        description="Generate a grounded draft for Writing tasks, vocabulary, grammar, pronunciation drills, speaking drills or role-play cards. The AI gateway refuses ungrounded prompts, and drafts are stored as Draft until reviewed."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
