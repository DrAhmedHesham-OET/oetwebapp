import { apiClient } from '@/lib/api';

/**
 * Admin re-review of finished Writing letters (owner brief 5 Nov 2026): letters released without a review after a
 * reviewer outage, and letters whose stored result still scores valid wording.
 */
export interface WritingReReviewCandidate {
  submissionId: string;
  profession: string;
  reason: 'unreviewed' | 'valid_wording' | 'source_grounding';
  detail: string | null;
  score: number | null;
  rawTotal: number;
  submittedAt: string;
  inputSource: string;
  blocked: string | null;
  jobState: 'idle' | 'queued' | 'processing' | 'completed' | 'failed';
  jobMessage: string | null;
}

export interface WritingReReviewRecent {
  submissionId: string;
  action: string;
  at: string;
  rawBefore: number | null;
  rawAfter: number | null;
  scaledBefore: number | null;
  scaledAfter: number | null;
  refusal: string | null;
}

export interface WritingReReviewListing {
  candidates: WritingReReviewCandidate[];
  recent: WritingReReviewRecent[];
}

export function getWritingReReview(): Promise<WritingReReviewListing> {
  return apiClient.get<WritingReReviewListing>('/v1/admin/writing/re-review');
}

export function queueWritingReReview(submissionIds: string[], reason: string): Promise<{ queued: number }> {
  return apiClient.post<{ queued: number }>('/v1/admin/writing/re-review', { submissionIds, reason });
}
