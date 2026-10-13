import { apiClient } from '@/lib/api';

/**
 * On-demand Package 32 / OET Mastery priority-lane self-check (owner directive 2026-10-13). The server feeds fixed cases
 * through the deployed ordering, release-window and reviewer-gate code and reports pass/fail per case.
 * Never runs in CI; no database write and no AI call.
 */
export interface WritingPriorityQueueSelfCheckCase {
  id: string;
  name: string;
  passed: boolean;
  detail: string;
}

export interface WritingPriorityQueueSelfCheckReport {
  ranAt: string;
  total: number;
  passed: number;
  failed: number;
  cases: WritingPriorityQueueSelfCheckCase[];
}

export function runWritingPriorityQueueSelfCheck(): Promise<WritingPriorityQueueSelfCheckReport> {
  return apiClient.post<WritingPriorityQueueSelfCheckReport>('/v1/admin/ai/writing-priority-queue/self-check');
}
