/** Typed client for the Reading and Listening factories (`/v1/admin/ai-command-centre/{reading,listening}`). The server enforces every permission and check. */
import { apiClient, fetchAuthorizedBlob } from '@/lib/api';

export interface RdReadiness {
  ready: boolean;
  items: Array<{ key: string; ok: boolean; message: string }>;
}

export interface RdSourceList {
  files: Array<{ name: string; sha256: string; sizeBytes: number; updatedAt: string; updatedBy: string }>;
  missing: string[];
}

export interface RdJob {
  id: string;
  kind: 'reading_part_a_plan' | 'reading_part_a_write' | 'listening_plan' | 'listening_write';
  part: RdPart;
  status: string;
  errorMessage: string | null;
  resultAssetVersionId: string | null;
  createdAt: string;
  steps: Array<{ name: string; status: string; errorMessage: string | null }>;
  topic: string | null;
  blueprintJson: string | null;
  blueprintStatus: string | null;
  verdict: string | null;
}

export interface RdVersion {
  versionId: string;
  assetId: string;
  versionNumber: number;
  status: string;
  verdict: string | null;
  checks: Array<{ key: string; result: string; detail: string }>;
  matrix: Array<{ id: string; version: string; part: string; stage: string; severity: string; method: string; result: string; note: string }>;
  contentJson: string;
  signoffs: RdSignoff[];
}

export interface RdSignoff {
  stage: string;
  decision: string;
  name: string;
  note: string | null;
  recordedBy: string;
  at: string;
}

export type RdPart = 'A' | 'B' | 'C';
export type RdAudience = 'candidate' | 'tutor';
export type RdFormat = 'pdf' | 'json';

const factoryApi = (base: string) => ({
  readiness: () => apiClient.get<RdReadiness>(`${base}/readiness`),
  source: () => apiClient.get<RdSourceList>(`${base}/source`),
  upload: (files: File[]) => {
    const form = new FormData();
    for (const file of files) form.append('files', file, file.name);
    return apiClient.postForm<RdSourceList>(`${base}/source`, form, undefined, { maxRetries: 0, timeoutMs: 120000 });
  },
  jobs: () => apiClient.get<{ items: RdJob[] }>(`${base}/jobs`),
  plan: (input: { part: RdPart; topic: string; paperId?: string; notes?: string }) => apiClient.post<{ jobId: string }>(`${base}/plan`, input),
  accept: (jobId: string, blueprintJson: string) =>
    apiClient.post<{ jobId: string }>(`${base}/plan/${encodeURIComponent(jobId)}/accept`, { blueprintJson }),
  version: (versionId: string) => apiClient.get<RdVersion>(`${base}/versions/${encodeURIComponent(versionId)}`),
  signOff: (versionId: string, input: { stage: string; decision: string; name: string; note?: string }) =>
    apiClient.post<RdVersion>(`${base}/versions/${encodeURIComponent(versionId)}/signoff`, input),
  exportFile: (versionId: string, audience: RdAudience, format: RdFormat) =>
    fetchAuthorizedBlob(`${base}/versions/${encodeURIComponent(versionId)}/export?audience=${audience}&format=${format}`),
});

export type RdSkill = 'reading' | 'listening';
export type RdApi = ReturnType<typeof factoryApi>;

export const aiccFactoryApi: Record<RdSkill, RdApi> = {
  reading: factoryApi('/v1/admin/ai-command-centre/reading'),
  listening: factoryApi('/v1/admin/ai-command-centre/listening'),
};
