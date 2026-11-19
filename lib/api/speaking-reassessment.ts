import { apiRequest } from './client';

/**
 * Admin-controlled re-grade of old Speaking attempts (owner handover 19 Nov 2026). Opt-in per session: the server grades the same
 * transcript and stored audio verdict with the current prompt and ADDS a new assessment labelled "reassessed". The old assessment is kept,
 * the candidate is not charged, and every re-grade is audited.
 */
export interface SpeakingReassessmentCandidate {
  sessionId: string;
  assessmentId: string;
  graderVersion: string;
  generatedAt: string;
  reportedScore: number;
  /** Stored weaknesses and drills that claim one of the reported false findings. */
  unsupportedClaims: number;
  reassessed: boolean;
  /** Already graded with the current version: nothing to re-grade. */
  current: boolean;
}

export interface SpeakingReassessmentResult {
  sessionId: string;
  ok: boolean;
  newAssessmentId: string | null;
  previousScore: number | null;
  newScore: number | null;
  message: string | null;
}

export function listSpeakingReassessmentCandidates(take = 50): Promise<SpeakingReassessmentCandidate[]> {
  return apiRequest<SpeakingReassessmentCandidate[]>(`/v1/admin/speaking/reassessment/candidates?take=${encodeURIComponent(String(take))}`);
}

/** One session per call; a grade can take several minutes, so the call is never retried and waits up to 30 minutes. */
export function reassessSpeakingSession(sessionId: string, reason: string): Promise<SpeakingReassessmentResult> {
  return apiRequest<SpeakingReassessmentResult>(
    `/v1/admin/speaking/reassessment/${encodeURIComponent(sessionId)}`,
    { method: 'POST', body: JSON.stringify({ reason }) },
    { maxRetries: 0, timeoutMs: 1_800_000 },
  );
}
