'use client';

/**
 * Learner Speaking result layout: the Speaking assessment column.
 *
 * Owner spec 4 Oct 2026: once the AI assessment exists it stands on its own. There is no Tutor Assessment
 * panel, no divergence banner and no tutor-review prompt here — human review is a separate Book a Tutor
 * flow, not a second panel beside the AI score. (The file keeps its historical name; the tutor console
 * renders `DualAssessmentColumn` directly.)
 */

import { type ReactNode } from 'react';

import type { DualAssessmentResponse } from '@/lib/api/speaking-assessments';

import { DualAssessmentColumn } from './DualAssessmentColumn';

export interface DualAssessmentLayoutProps {
  data: DualAssessmentResponse;
  /** Shown in the AI column while the assessment is still being produced. */
  aiPlaceholderCta?: ReactNode;
  showFullCriteria?: boolean;
  showReadinessBand?: boolean;
}

export function DualAssessmentLayout({
  data,
  aiPlaceholderCta,
  showFullCriteria = true,
  showReadinessBand = true,
}: DualAssessmentLayoutProps) {
  const { ai } = data;

  return (
    <div className="flex flex-col gap-4" data-testid="dual-assessment-layout">
      <DualAssessmentColumn
        kind="ai"
        title="Speaking Assessment"
        assessment={ai}
        showFullCriteria={showFullCriteria}
        showReadinessBand={showReadinessBand}
        attribution={ai ? { provider: ai.provider, modelId: ai.modelId, submittedAt: ai.generatedAt } : undefined}
        placeholderCta={aiPlaceholderCta}
      />
    </div>
  );
}

export default DualAssessmentLayout;
