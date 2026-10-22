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
