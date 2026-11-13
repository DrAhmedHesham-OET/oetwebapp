/**
 * Paper-Based Writing word-level review — typed admin API client (Super Admin only; a non-super admin gets HTTP 403).
 * Routes and shapes: backend/src/OetLearner.Api/Contracts/WritingPaperWordReviewContracts.cs. All calls go through `apiClient`.
 * The page photograph of an item is the existing admin route, `writingPaperAdminPageContentPath` in `paper-api.ts`.
 */
import { apiClient } from '../api';
import type {
  WordReviewDecisionRequest,
  WordReviewMemoryListResponse,
  WordReviewMemoryRow,
  WordReviewMetricsResponse,
  WordReviewMetricsWindow,
  WordReviewSummaryResponse,
  WordReviewTaskDetail,
  WordReviewTaskListResponse,
} from './word-review-types';

const BASE = '/v1/admin/writing/paper/word-review';

const id = (value: string) => encodeURIComponent(value);

export const getWordReviewSummary = () => apiClient.get<WordReviewSummaryResponse>(`${BASE}/summary`);

export const listWordReviewTasks = (
  query: { status?: 'open' | 'resolved' | 'all'; page?: number; pageSize?: number } = {},
) => {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null) params.set(key, String(value));
  }
  const suffix = params.toString();
  return apiClient.get<WordReviewTaskListResponse>(`${BASE}/tasks${suffix ? `?${suffix}` : ''}`);
};

export const getWordReviewTask = (attemptId: string) =>
  apiClient.get<WordReviewTaskDetail>(`${BASE}/tasks/${id(attemptId)}`);

/** One click saves. When every word is decided the backend resumes grading by itself, with no extra credit. */
export const decideWordReviewItem = (attemptId: string, itemId: string, request: WordReviewDecisionRequest) =>
  apiClient.post<WordReviewTaskDetail>(`${BASE}/tasks/${id(attemptId)}/items/${id(itemId)}/decision`, request);

/** A decision is reversible. */
export const reopenWordReviewItem = (attemptId: string, itemId: string, reason?: string) =>
  apiClient.post<WordReviewTaskDetail>(`${BASE}/tasks/${id(attemptId)}/items/${id(itemId)}/reopen`, { reason });

export const listWordReviewMemory = (
  query: { status?: 'active' | 'disabled' | 'all'; page?: number; pageSize?: number } = {},
) => {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null) params.set(key, String(value));
  }
  const suffix = params.toString();
  return apiClient.get<WordReviewMemoryListResponse>(`${BASE}/memory${suffix ? `?${suffix}` : ''}`);
};

export const disableWordReviewMemory = (memoryId: string, reason?: string) =>
  apiClient.post<WordReviewMemoryRow>(`${BASE}/memory/${id(memoryId)}/disable`, { reason });

export const getWordReviewMetrics = (window: WordReviewMetricsWindow) =>
  apiClient.get<WordReviewMetricsResponse>(`${BASE}/metrics?window=${window}`);
