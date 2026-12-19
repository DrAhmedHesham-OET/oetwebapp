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

export interface RdEditorialDraft {
  versionId: string;
  part: RdPart;
  title: string;
  createdAt: string;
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
  solverSummaries?: string[];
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

export interface RdDraftPaper {
  paperId: string;
  title: string;
  created: boolean;
  issues: string[];
  patternAlerts: string[];
}

export interface RdAudioEstimate {
  segments: number;
  characters: number;
  estimatedUsd: number;
  issues: string[];
}

export interface RdAudioRun {
  jobId: string;
  status: string;
  error: string | null;
  createdAt: string;
  verdict: string | null;
  files: string[];
}

export interface RdAudioInput {
  versionA: string;
  versionB: string;
  versionC: string;
  planJson: string;
  confirmPaid?: boolean;
  sampleApproval?: string;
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
  jobs: () => apiClient.get<{ items: RdJob[]; drafts?: RdEditorialDraft[] }>(`${base}/jobs`),
  passages: (jobId: string) => apiClient.get<{ passages: { title: string; body: string }[] }>(`${base}/jobs/${encodeURIComponent(jobId)}/passages`),
  saveEdit: (body: { versionId?: string; failedJobId?: string; edits: unknown[] }) =>
    apiClient.post<{ versionId: string }>(`${base}/editorial-drafts`, body),
  plan: (input: { part: RdPart; topic: string; paperId?: string; notes?: string }) => apiClient.post<{ jobId: string }>(`${base}/plan`, input),
  accept: (jobId: string, blueprintJson: string) =>
    apiClient.post<{ jobId: string }>(`${base}/plan/${encodeURIComponent(jobId)}/accept`, { blueprintJson }),
  // Renders three PDFs and imports them, so it gets a longer wait and is never sent twice by itself.
  draftPaper: (input: { versionA: string; versionB: string; versionC: string }) =>
    apiClient.request<RdDraftPaper>(`${base}/draft-paper`, { method: 'POST', body: JSON.stringify(input) }, { json: true, maxRetries: 0, timeoutMs: 180000 }),
  correct: (versionId: string, edits: unknown[]) =>
    apiClient.post<{ jobId: string }>(`${base}/versions/${encodeURIComponent(versionId)}/correct`, edits),
  version: (versionId: string) => apiClient.get<RdVersion>(`${base}/versions/${encodeURIComponent(versionId)}`),
  recordDifficulty: (paperId: string, review: { partA: boolean; partB: boolean; partC: boolean; whole: boolean; evidence: string; patternAlerts: string[]; patternEvidence: string }) =>
    apiClient.post<{ recorded: boolean }>(`${base}/draft-paper/${encodeURIComponent(paperId)}/difficulty`, review),
  signOff: (versionId: string, input: { stage: string; decision: string; name: string; note?: string }) =>
    apiClient.post<RdVersion>(`${base}/versions/${encodeURIComponent(versionId)}/signoff`, input),
  exportFile: (versionId: string, audience: RdAudience, format: RdFormat) =>
    fetchAuthorizedBlob(`${base}/versions/${encodeURIComponent(versionId)}/export?audience=${audience}&format=${format}`),
});

const listeningAudio = '/v1/admin/ai-command-centre/listening/audio';

export const aiccListeningAudioApi = {
  estimate: (input: RdAudioInput) => apiClient.post<RdAudioEstimate>(`${listeningAudio}/estimate`, input),
  // Paid: never sent twice by itself.
  produce: (input: RdAudioInput) =>
    apiClient.request<{ jobId: string }>(listeningAudio, { method: 'POST', body: JSON.stringify(input) }, { json: true, maxRetries: 0 }),
  runs: () => apiClient.get<{ items: RdAudioRun[] }>(listeningAudio),
  file: (jobId: string, name: string) => fetchAuthorizedBlob(`${listeningAudio}/${encodeURIComponent(jobId)}/${encodeURIComponent(name)}`),
};

export type RdSkill = 'reading' | 'listening';
export type RdApi = ReturnType<typeof factoryApi>;

export const aiccFactoryApi: Record<RdSkill, RdApi> = {
  reading: factoryApi('/v1/admin/ai-command-centre/reading'),
  listening: factoryApi('/v1/admin/ai-command-centre/listening'),
};
