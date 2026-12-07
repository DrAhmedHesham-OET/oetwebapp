// Bulk upload and batch review of the Writing and Speaking factories (owner feature request, 8 Dec 2026).
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';

const b = '/v1/admin/ai-command-centre/bulk';
const enc = encodeURIComponent;

export type BulkSkill = 'writing' | 'speaking';
export type BulkStage =
  | 'importing'
  | 'to_convert'
  | 'converting'
  | 'failed'
  | 'duplicate'
  | 'imported'
  | 'validated'
  | 'queued'
  | 'reviewing'
  | 'passed'
  | 'requires_corrections'
  | 'ready_for_testing'
  | 'approved'
  | 'published'
  | 'archived';

export interface BulkItem {
  id: string;
  fileName: string;
  index: number;
  title: string;
  profession: string | null;
  category: string | null;
  assetType: string;
  assetId: string | null;
  versionId: string | null;
  versionNumber: number | null;
  versionStatus: string | null;
  stage: BulkStage;
  detail: string | null;
  retryable: boolean;
  estimateUsd: number | null;
  spentUsd: number;
  openFindings: number;
  duplicateOfAssetId: string | null;
  retries: number;
}

export interface BulkBatch {
  id: string;
  skill: BulkSkill;
  title: string;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  items: BulkItem[];
  stages: Record<string, number>;
  done: number;
  total: number;
  estimateUsd: number;
  spentUsd: number;
}

export interface BulkSummary {
  id: string;
  skill: BulkSkill;
  title: string;
  items: number;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export interface BulkItemResult {
  itemId: string;
  title: string;
  ok: boolean;
  message: string;
  estimateUsd: number | null;
}

export interface BulkActionResult {
  results: BulkItemResult[];
  succeeded: number;
  skipped: number;
  totalEstimateUsd: number;
  needsConfirmation: boolean;
  message: string | null;
  batch: BulkBatch;
}

export interface BulkLimits {
  maxItems: number;
  maxFileMb: number;
  convertEstimateUsd: number;
  parallelReviews: number;
}

const post = <T>(path: string, body: unknown) =>
  apiRequest<T>(path, { method: 'POST', body: JSON.stringify(body ?? {}) }, { maxRetries: 0, timeoutMs: 180_000 });

const upload = <T>(path: string, files: File[], extra: Record<string, string>) => {
  const form = new FormData();
  for (const f of files) form.append('files', f, f.name);
  for (const [k, v] of Object.entries(extra)) form.append(k, v);
  // `json: false` keeps the multipart boundary (the default JSON Content-Type would overwrite it). Long timeout: every item is checked on upload.
  return apiRequest<T>(path, { method: 'POST', body: form }, { json: false, timeoutMs: 300_000, maxRetries: 0 });
};

export const aiccBulkApi = {
  limits: () => apiClient.get<BulkLimits>(`${b}/limits`),
  list: (skill?: BulkSkill) => apiClient.get<{ items: BulkSummary[] }>(`${b}/${skill ? `?skill=${skill}` : ''}`),
  get: (id: string) => apiClient.get<BulkBatch>(`${b}/${enc(id)}`),
  create: (skill: BulkSkill, title: string, files: File[], profession = '') => upload<BulkBatch>(`${b}/`, files, { skill, title, profession }),
  addFiles: (id: string, files: File[], profession = '') => upload<BulkBatch>(`${b}/${enc(id)}/files`, files, { profession }),
  // Word, PDF and text files: one paid model call each turns them into factory items (run by the ai-worker).
  convert: (id: string, body: { itemIds?: string[]; confirmSpend?: boolean; estimateOnly?: boolean }) => post<BulkActionResult>(`${b}/${enc(id)}/convert`, body),
  review: (id: string, body: { itemIds?: string[]; profile: string; confirmSpend?: boolean; estimateOnly?: boolean }) =>
    post<BulkActionResult>(`${b}/${enc(id)}/review`, body),
  retry: (id: string, body: { itemIds?: string[]; profile: string; confirmSpend?: boolean }) => post<BulkActionResult>(`${b}/${enc(id)}/retry`, body),
  approve: (id: string, itemIds: string[]) => post<BulkActionResult>(`${b}/${enc(id)}/approve`, { itemIds }),
  publish: (id: string, itemIds: string[], speakingPractice: boolean) => post<BulkActionResult>(`${b}/${enc(id)}/publish`, { itemIds, speakingPractice }),
};
