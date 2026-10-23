/**
 * Admin client for the Reading "Source Evidence & Reasoning" store (owner brief 21 Oct 2026).
 * Backend: backend/src/OetLearner.Api/Endpoints/ReadingReasoningAdminEndpoints.cs
 */
import { apiRequest } from './api/client';

export interface ReadingReasoningReasonCount {
  reason: string;
  count: number;
}

export interface ReadingReasoningPaperCoverage {
  paperId: string;
  title: string;
  questions: number;
  validated: number;
  needsReview: number;
  pending: number;
}

export interface ReadingReasoningPartCoverage {
  partCode: string;
  questions: number;
  validated: number;
  needsReview: number;
  notGenerated: number;
}

export interface ReadingReasoningFlaggedItem {
  questionId: string;
  paperId: string;
  paperTitle: string;
  partCode: string;
  questionNumber: number;
  reason: string;
  detail: string | null;
  attempts: number;
  stem: string;
  approvedAnswer: string;
  sourceReference: string;
  sourceEvidence: string;
  meaning: string;
  whyCorrect: string;
  whyNotOthers: string | null;
  updatedAt: string;
  /** source_missing | source_unreadable | key_conflict | validation_failed | retrying | other */
  category: string;
  ownerAction: string;
}

export interface ReadingReasoningCoverage {
  generatedAt: string;
  papers: number;
  questions: number;
  validated: number;
  needsReview: number;
  pending: number;
  /** Questions whose stored explanation is still a key-only placeholder: the "before" baseline. */
  keyOnlyLegacyExplanations: number;
  flagReasons: ReadingReasoningReasonCount[];
  byPaper: ReadingReasoningPaperCoverage[];
  flagged: ReadingReasoningFlaggedItem[];
  byPart: ReadingReasoningPartCoverage[];
  byCategory: ReadingReasoningReasonCount[];
}

export interface ReadingReasoningEditBody {
  sourceReference: string;
  sourceEvidence: string;
  meaning: string;
  whyCorrect: string;
  whyNotOthers: string | null;
  overrideChecks: boolean;
}

const base = '/v1/admin/reading/reasoning';

// The report loads every published Reading question once; allow it more than the default timeout.
const LONG_RUNNING = { timeoutMs: 120_000, maxRetries: 0 } as const;

export const getReadingReasoningCoverage = (
  params: { paperId?: string; flaggedOnly?: boolean } = {},
): Promise<ReadingReasoningCoverage> => {
  const query = new URLSearchParams();
  if (params.paperId) query.set('paperId', params.paperId);
  if (params.flaggedOnly) query.set('flaggedOnly', 'true');
  const suffix = query.toString();
  return apiRequest<ReadingReasoningCoverage>(`${base}/coverage${suffix ? `?${suffix}` : ''}`, undefined, LONG_RUNNING);
};

export const regenerateReadingReasoning = (
  target: { paperId?: string; questionId?: string },
): Promise<{ superseded: number; note: string }> =>
  apiRequest<{ superseded: number; note: string }>(`${base}/regenerate`, {
    method: 'POST',
    body: JSON.stringify(target),
  });

export const saveReadingReasoning = (
  questionId: string,
  body: ReadingReasoningEditBody,
): Promise<{ saved: boolean }> =>
  apiRequest<{ saved: boolean }>(`${base}/questions/${encodeURIComponent(questionId)}`, {
    method: 'PUT',
    body: JSON.stringify(body),
  });

export interface ReadingRemarkedAttempt {
  attemptId: string;
  at: string;
  rawBefore: number | null;
  rawAfter: number | null;
  scaledBefore: number | null;
  scaledAfter: number | null;
  answers: number;
}

export interface ReadingRemarkStatus {
  generatedAt: string;
  questionsWithAlternatives: number;
  outstandingAnswers: number;
  outstandingAttempts: number;
  overriddenAttempts: number;
  remarkedAttempts: number;
  remarkedMarks: number;
  remarked: ReadingRemarkedAttempt[];
  outstandingAttemptIds: string[];
}

export interface ReadingRemarkRunReport {
  candidates: number;
  remarked: number;
  unchanged: number;
  skipped: number;
  failed: number;
  exceptions: Array<{ attemptId: string; reason: string; detail: string | null }> | null;
}

const remarkBase = '/v1/admin/reading/remark';

export const getReadingRemarkStatus = (): Promise<ReadingRemarkStatus> =>
  apiRequest<ReadingRemarkStatus>(`${remarkBase}/status`, undefined, LONG_RUNNING);

export const runReadingRemark = (): Promise<{ report: ReadingRemarkRunReport; status: ReadingRemarkStatus }> =>
  apiRequest<{ report: ReadingRemarkRunReport; status: ReadingRemarkStatus }>(
    `${remarkBase}/run`,
    { method: 'POST' },
    LONG_RUNNING,
  );
