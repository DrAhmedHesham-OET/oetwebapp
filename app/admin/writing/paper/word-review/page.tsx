'use client';

/**
 * Admin · Writing · Paper-Based · Handwriting word review (Super Admin only; owner directive 13 Nov 2026).
 *
 * Words the system could not read with confidence in a handwritten letter are decided here by the owner, one word at a time,
 * from an enlarged crop of the candidate's own page. The candidate is never asked to check anything; when the last word is
 * decided, grading continues automatically with no extra credit. `?attempt=<id>` opens one letter (the Admin Home card links here).
 */

import { Suspense } from 'react';
import { useSearchParams } from 'next/navigation';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { WordReviewMemoryPanel } from '@/components/domain/admin/writing-paper/word-review/memory-panel';
import { WordReviewMetricsPanel } from '@/components/domain/admin/writing-paper/word-review/metrics-panel';
import { WordReviewTaskList } from '@/components/domain/admin/writing-paper/word-review/task-list';
import { WordReviewTaskView } from '@/components/domain/admin/writing-paper/word-review/task-view';

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'Writing', href: '/admin/writing' },
  { label: 'Paper-Based Writing', href: '/admin/writing/paper' },
  { label: 'Handwriting word review' },
];

const TABS: HubTab[] = [
  { id: 'waiting', label: 'Waiting', render: () => <WordReviewTaskList status="open" /> },
  { id: 'decided', label: 'Decided', render: () => <WordReviewTaskList status="resolved" /> },
  { id: 'library', label: 'Verified library', render: () => <WordReviewMemoryPanel /> },
  { id: 'measures', label: 'Measures', render: () => <WordReviewMetricsPanel /> },
];

export default function AdminWritingPaperWordReviewPage() {
  // HubTabs and the ?attempt= deep link read the address with useSearchParams, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <WordReviewPageInner />
    </Suspense>
  );
}

function WordReviewPageInner() {
  const attemptId = useSearchParams()?.get('attempt') ?? null;

  return (
    <AdminOperationsLayout
      title="Handwriting word review"
      description="Decide the words the system could not read with confidence in handwritten letters. Candidates are never asked to check anything; when the last word is decided, grading continues by itself and no extra credit is charged."
      breadcrumbs={BREADCRUMBS}
      eyebrow="Writing"
    >
      {attemptId ? <WordReviewTaskView key={attemptId} attemptId={attemptId} /> : <HubTabs tabs={TABS} />}
    </AdminOperationsLayout>
  );
}
