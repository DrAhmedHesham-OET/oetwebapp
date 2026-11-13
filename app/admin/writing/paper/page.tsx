'use client';

/**
 * Admin · Writing · Paper-Based Writing Assessment.
 *
 * Operations surface for the handwritten-letter format: overview and cost, controls, access rules,
 * the held/in-flight attempts queue and the on-demand confidence-gate self-check.
 * Contract: docs/WRITING-PAPER-BASED.md.
 */

import { PenSquare } from 'lucide-react';
import { AdminSettingsLayout } from '@/components/admin/layout/admin-settings-layout';
import { PaperAttemptsPanel } from '@/components/domain/admin/writing-paper/attempts-panel';
import { PaperBookletAuditPanel } from '@/components/domain/admin/writing-paper/booklet-audit-panel';
import { PaperOcrMonitorPanel } from '@/components/domain/admin/writing-paper/ocr-monitor-panel';
import { PaperOverviewPanel } from '@/components/domain/admin/writing-paper/overview-panel';
import { PaperRulesPanel } from '@/components/domain/admin/writing-paper/rules-panel';
import { PaperSelfCheckPanel } from '@/components/domain/admin/writing-paper/self-check-panel';
import { PaperSettingsPanel } from '@/components/domain/admin/writing-paper/settings-panel';

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'Writing', href: '/admin/writing' },
  { label: 'Paper-Based Writing' },
];

export default function AdminWritingPaperPage() {
  return (
    <AdminSettingsLayout
      title="Paper-Based Writing"
      description="Handwritten Writing letters: photographed pages are read twice, printed booklet text is removed, an independent photo check confirms the transcript, and any word it cannot confirm goes to the owner for a decision (Handwriting word review) before grading. Candidates are never asked to check anything. A result is never published while a release check is unfinished."
      breadcrumbs={BREADCRUMBS}
      eyebrow="Writing"
      icon={<PenSquare className="h-5 w-5" />}
    >
      <PaperOverviewPanel />
      <PaperOcrMonitorPanel />
      <PaperSettingsPanel />
      <PaperRulesPanel />
      <PaperAttemptsPanel />
      <PaperBookletAuditPanel />
      <PaperSelfCheckPanel />
    </AdminSettingsLayout>
  );
}
