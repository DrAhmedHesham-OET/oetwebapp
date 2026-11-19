import { apiClient } from '@/lib/api';

/**
 * On-demand Speaking scoring-alignment self-check (owner handover 19 Nov 2026, golden regression T01-T16). The server feeds
 * written-out cards, transcripts and feedback through the real scenario derivation, the auditor on every profession's ACTIVE
 * rulebook, the feedback guard, the grounded grading prompt and the reviewer instructions, and reports pass/fail per case.
 * Never runs in CI; no database write and no AI call.
 */
export interface SpeakingAlignmentCase {
  id: string;
  group: string;
  name: string;
  ok: boolean;
  detail: string;
}

export interface SpeakingAlignmentRulebook {
  profession: string;
  version: string;
  publishedAt: string | null;
  rulesChecked: number;
  missingWording: string[];
}

export interface SpeakingAlignmentReport {
  ranAt: string;
  promptTemplate: string;
  reviewerTemplate: string;
  graderVersion: string;
  total: number;
  passed: number;
  failed: number;
  rulebooks: SpeakingAlignmentRulebook[];
  cases: SpeakingAlignmentCase[];
}

export function runSpeakingScoringAlignmentSelfCheck(): Promise<SpeakingAlignmentReport> {
  return apiClient.post<SpeakingAlignmentReport>('/v1/admin/speaking/scoring-alignment/self-check');
}
