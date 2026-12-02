/**
 * Typed client for the AI Command Centre content library (`/v1/admin/ai-command-centre`: `/export/...` and `/library/...`), owner specification v2.1
 * (sections 10 and 13). The server enforces every permission and rule; this client only mirrors them for the screens. Exported files carry no secrets
 * and no candidate data. Binary downloads (PDF, editable document, JSON, Markdown, Tutor Book) cannot go through the JSON `apiClient`, so they use the
 * same authenticated headers and base URL through a small helper below.
 */
import { apiClient } from '@/lib/api';
import { ApiError, getHeaders, resolveApiUrl } from '@/lib/api/client';
import { fetchWithTimeout } from '@/lib/network/fetch-with-timeout';

const base = '/v1/admin/ai-command-centre';

export type LibExportFormat = 'pdf' | 'docx' | 'json' | 'markdown';

/** A Speaking scenario's three separate outputs (omitted = the combined file). */
export type LibExportPart = 'candidate' | 'roleplayer' | 'persona';

/** Versions in these statuses can be exported and compiled into a Tutor Book (mirrors the server rule). */
export const EXPORTABLE_STATUSES = ['approved', 'staged', 'published'] as const;

export interface LibBulkItem {
  id: string;
  ok: boolean;
  message: string;
}

// ── Export and fidelity ─────────────────────────────────────────────────────

export interface LibFidelityCheck {
  format: string;
  match: boolean;
  detail: string;
}

export interface LibFidelityReport {
  versionId: string;
  allMatch: boolean;
  checks: LibFidelityCheck[];
}

export interface LibFidelityRecord {
  versionId: string;
  contentHash: string;
  fingerprint: string;
  allMatch: boolean;
  checkedAt: string;
  checkedBy: string;
  checks: LibFidelityCheck[];
}

export interface LibBulkExport {
  fileName: string;
  contentType: string;
  zipBase64: string;
  items: LibBulkItem[];
}

// ── Tutor Book ──────────────────────────────────────────────────────────────

export interface LibTutorBookItem {
  versionId: string;
  includeAnswerKey: boolean;
}

export interface LibTutorBookRefusal {
  versionId: string;
  assetTitle: string | null;
  reasons: string[];
}

export interface LibTutorBookPreflight {
  ok: boolean;
  items: number;
  refused: LibTutorBookRefusal[];
  warnings: string[];
}

export interface LibTutorBookBuild {
  id: string;
  title: string;
  subtitle: string | null;
  format: string;
  items: number;
  answerKeySections: number;
  bookFingerprint: string;
  builtBy: string;
  builtAt: string;
  warnings: string[];
}

// ── Search, compare, where-used ─────────────────────────────────────────────

export interface LibSearchParams {
  q?: string;
  skill?: string;
  profession?: string;
  topic?: string;
  assetType?: string;
  difficulty?: string;
  author?: string;
  status?: string;
  approval?: string;
  target?: string;
  bundleId?: string;
  model?: string;
  since?: string;
  until?: string;
  includeArchived?: boolean;
  sort?: string;
  skip?: number;
  take?: number;
}

export interface LibSearchItem {
  assetId: string;
  skill: string;
  profession: string | null;
  assetType: string;
  topic: string | null;
  difficulty: string | null;
  title: string;
  isArchived: boolean;
  requiresSecondApproval: boolean;
  currentVersionId: string;
  currentVersionNumber: number;
  currentStatus: string;
  publishedVersionId: string | null;
  author: string;
  sourceBundleId: string | null;
  model: string | null;
  approvalCount: number;
  targets: string[];
  createdAt: string;
  updatedAt: string;
}

export interface LibSearchResult {
  total: number;
  skip: number;
  take: number;
  items: LibSearchItem[];
}

export interface LibDiffSegment {
  op: 'equal' | 'insert' | 'delete';
  text: string;
}

export interface LibDiffLine {
  path: string;
  change: 'added' | 'removed' | 'changed';
  before: string | null;
  after: string | null;
  segments: LibDiffSegment[];
}

export interface LibVersionRef {
  versionId: string;
  versionNumber: number;
  status: string;
  contentHash: string;
  createdAt: string;
}

export interface LibComparison {
  assetId: string;
  assetTitle: string;
  from: LibVersionRef;
  to: LibVersionRef;
  identical: boolean;
  added: number;
  removed: number;
  changed: number;
  unchanged: number;
  truncated: boolean;
  lines: LibDiffLine[];
}

export interface LibWhereUsedEntry {
  kind: string;
  reference: string;
  status: string;
  detail: string;
  at: string | null;
}

export interface LibVersionWhereUsed {
  versionId: string;
  assetId: string;
  assetTitle: string;
  versionNumber: number;
  status: string;
  entries: LibWhereUsedEntry[];
}

// ── Duplicate guard ─────────────────────────────────────────────────────────

export interface LibDuplicateMatch {
  assetId: string;
  versionId: string;
  versionNumber: number;
  title: string;
  assetType: string;
  status: string | null;
  isPublished: boolean;
  similarity: number;
  sharedShingles: number;
}

export interface LibDuplicateReport {
  versionId: string | null;
  skill: string;
  threshold: number;
  comparedAssets: number;
  truncated: boolean;
  flagged: boolean;
  overrideRecorded: boolean;
  matches: LibDuplicateMatch[];
}

export interface LibDuplicatePair {
  versionIdA: string;
  titleA: string;
  versionIdB: string;
  titleB: string;
  similarity: number;
  sharedShingles: number;
}

export interface LibDuplicateBatch {
  threshold: number;
  reports: LibDuplicateReport[];
  internalPairs: LibDuplicatePair[];
}

// ── Coverage ────────────────────────────────────────────────────────────────

export interface LibCoverageCell {
  skill: string;
  profession: string;
  topic: string | null;
  difficulty: string;
  approved: number;
  published: number;
  total: number;
  missing: boolean;
  short: number;
}

export interface LibGapRequest {
  agentId: string;
  skill: string;
  profession: string | null;
  topic: string | null;
  difficulty: string | null;
  needed: number;
  canGenerate: boolean;
  blocker: string | null;
  note: string;
}

export interface LibCoverageReport {
  generatedAt: string;
  skills: string[];
  professions: string[];
  difficulties: string[];
  topics: string[];
  minPerCell: number;
  cellCount: number;
  missingCount: number;
  countedAssets: number;
  cells: LibCoverageCell[];
  gaps: LibGapRequest[];
  gapsTruncated: boolean;
  outsideGrid: Array<{ skill: string; profession: string | null; topic: string | null; difficulty: string | null; count: number }>;
}

// ── Clinical currency ───────────────────────────────────────────────────────

export interface LibCurrencyTag {
  id: string;
  versionId: string;
  assetId: string;
  assetTitle: string | null;
  versionNumber: number | null;
  tag: string;
  tagType: string;
  sourceLabel: string | null;
  reviewedUntil: string;
  status: string;
  note: string | null;
  createdAt: string;
}

export interface LibCurrencyAlert {
  id: string;
  tag: string;
  tagType: string | null;
  changedOn: string;
  note: string | null;
  status: string;
  createdAt: string;
}

export interface LibCurrencyFlag {
  id: string;
  versionId: string;
  assetId: string;
  assetTitle: string | null;
  tag: string;
  tagType: string;
  reasonKind: string;
  reason: string;
  status: string;
  outcome: string | null;
  resolutionNote: string | null;
  resolvedBy: string | null;
  raisedAt: string;
  resolvedAt: string | null;
}

export interface LibCurrencyDue {
  tagId: string;
  versionId: string;
  assetId: string;
  assetTitle: string | null;
  tag: string;
  reviewedUntil: string;
  daysLeft: number;
}

export interface LibCurrencyScan {
  scannedAt: string;
  tagsChecked: number;
  newFlags: number;
  persisted: boolean;
  flags: LibCurrencyFlag[];
  dueSoon: LibCurrencyDue[];
}

// ── Mock assembler ──────────────────────────────────────────────────────────

export interface LibAssembleInput {
  skill: string;
  profession?: string;
  items: number;
  difficulties?: string[];
  difficultyMix?: Record<string, number>;
  topics?: string[];
  tags?: string[];
  assetTypes?: string[];
  fillShortfall: boolean;
  save: boolean;
}

export interface LibAssembleItem {
  assetId: string;
  versionId: string;
  title: string;
  difficulty: string | null;
  topic: string | null;
  assetType: string;
  exposureCount: number;
  lastUsedAt: string | null;
  recentlyUsed: boolean;
}

export interface LibAssemblyPlan {
  planId: string | null;
  skill: string;
  profession: string | null;
  requested: number;
  selected: number;
  status: string;
  items: LibAssembleItem[];
  warnings: string[];
  proposedBy: string | null;
  proposedAt: string | null;
  decidedBy: string | null;
  decidedAt: string | null;
  decisionReason: string | null;
}

export interface LibExposureRow {
  assetId: string;
  title: string | null;
  skill: string | null;
  count: number;
  lastUsedAt: string | null;
  lastSource: string | null;
}

// ── Request plumbing ────────────────────────────────────────────────────────

const q = (params: Record<string, string | number | boolean | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

const enc = encodeURIComponent;

/** Hands a Blob to the browser as a file download. */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  // Not at once: Safari and Firefox can cancel a large download whose object URL is revoked straight after the click.
  setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

function fileNameFrom(disposition: string | null, fallback: string): string {
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition ?? '');
  if (!match?.[1]) return fallback;
  try {
    return decodeURIComponent(match[1]);
  } catch {
    return match[1];
  }
}

/** Authenticated binary download. The server audits every export; no copy is kept in the browser. */
async function download(
  path: string,
  init: { method: 'GET' | 'POST'; body?: unknown },
  fallbackName: string,
): Promise<{ fileName: string; fingerprint: string | null; buildId: string | null }> {
  const hasBody = init.body !== undefined;
  const response = await fetchWithTimeout(
    resolveApiUrl(path),
    {
      method: init.method,
      credentials: 'include',
      headers: await getHeaders(path, undefined, { json: hasBody }),
      body: hasBody ? JSON.stringify(init.body) : undefined,
    },
    180_000,
  );

  if (!response.ok) {
    let code = response.status === 403 ? 'forbidden' : 'export_failed';
    let message = 'The file could not be created. Please try again.';
    try {
      const error = await response.json();
      code = error.code ?? error.errorCode ?? code;
      message = error.message ?? error.title ?? message;
    } catch {
      // A non-JSON error body still has its status.
    }
    throw new ApiError(response.status, code, message, false);
  }

  const fileName = fileNameFrom(response.headers.get('content-disposition'), fallbackName);
  saveBlob(await response.blob(), fileName);
  return { fileName, fingerprint: response.headers.get('x-aicc-fingerprint'), buildId: response.headers.get('x-aicc-build-id') };
}

/** Decodes the bulk-export zip the server returned inside its JSON answer. */
export function zipBlob(result: LibBulkExport): Blob {
  const binary = atob(result.zipBase64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i);
  return new Blob([bytes], { type: result.contentType });
}

export const aiccLibraryApi = {
  // Export and fidelity (F04)
  // part (Speaking): candidate, roleplayer or persona as its own file; omitted = the combined file. reviewCopy: a Writing or Speaking draft is exported
  // too, marked DRAFT - NOT APPROVED in the content and the file name (an approved version always gives the clean file).
  downloadExport: (versionId: string, format: LibExportFormat, options: { part?: LibExportPart; reviewCopy?: boolean } = {}) =>
    download(
      `${base}/export/${enc(versionId)}${q({ format, part: options.part, reviewCopy: options.reviewCopy ? true : undefined })}`,
      { method: 'GET' },
      `export.${format === 'markdown' ? 'md' : format}`,
    ),
  // Exam-style teaching PDFs of a Writing task or Speaking scenario (one file per purpose, or a pack). An approved version gives the clean file. With
  // reviewCopy the server also accepts an unapproved draft and prints it watermarked DRAFT - NOT APPROVED (never the clean file).
  downloadTeachingPdf: (skill: 'writing' | 'speaking', versionId: string, kind: string, reviewCopy = false) =>
    download(`${base}/${skill}/versions/${enc(versionId)}/pdf${q({ kind, reviewCopy: reviewCopy ? true : undefined })}`, { method: 'GET' }, `${skill}-${kind}.pdf`),
  // A POST (editor tier): the check records its result and renders all four formats on the server.
  fidelity: (versionId: string) => apiClient.post<LibFidelityReport>(`${base}/export/${enc(versionId)}/fidelity`),
  lastFidelity: (versionId: string) => apiClient.get<{ record: LibFidelityRecord | null }>(`${base}/export/${enc(versionId)}/fidelity/last`),
  bulkExport: (versionIds: string[], format: LibExportFormat) => apiClient.post<LibBulkExport>(`${base}/export/bulk`, { versionIds, format }),

  // Tutor Book builder (F23)
  tutorBookPreflight: (items: LibTutorBookItem[]) => apiClient.post<LibTutorBookPreflight>(`${base}/export/tutor-book/preflight`, { items }),
  buildTutorBook: (input: { title: string; subtitle?: string; items: LibTutorBookItem[]; format: 'pdf' | 'docx' }) =>
    download(`${base}/export/tutor-book`, { method: 'POST', body: input }, `tutor-book.${input.format}`),
  tutorBookBuilds: (take = 25) => apiClient.get<{ items: LibTutorBookBuild[] }>(`${base}/export/tutor-book/builds${q({ take })}`),

  // Search, compare, where-used, bulk
  search: (params: LibSearchParams) => apiClient.get<LibSearchResult>(`${base}/library/search${q({ ...params })}`),
  compare: (fromVersion: string, toVersion: string) =>
    apiClient.get<LibComparison>(`${base}/library/compare${q({ fromVersion, toVersion })}`),
  whereUsed: (versionId: string) => apiClient.get<LibVersionWhereUsed>(`${base}/library/where-used/${enc(versionId)}`),
  bulkArchive: (assetIds: string[], reason: string) =>
    apiClient.post<{ items: LibBulkItem[] }>(`${base}/library/bulk/archive`, { assetIds, reason }),

  // Duplicate guard (F08)
  checkVersionDuplicates: (versionId: string, threshold?: number) =>
    apiClient.post<LibDuplicateReport>(`${base}/library/duplicates/check`, { versionId, threshold }),
  checkTextDuplicates: (skill: string, text: string, threshold?: number) =>
    apiClient.post<LibDuplicateReport>(`${base}/library/duplicates/check`, { skill, text, threshold }),
  duplicateBatch: (versionIds: string[], threshold?: number) =>
    apiClient.post<LibDuplicateBatch>(`${base}/library/duplicates/batch`, { versionIds, threshold }),
  overrideDuplicate: (versionId: string, reason: string) =>
    apiClient.post<LibDuplicateReport>(`${base}/library/duplicates/override`, { versionId, reason }),

  // Coverage map (F16)
  coverage: (skill?: string) => apiClient.get<LibCoverageReport>(`${base}/library/coverage${q({ skill })}`),
  gapRequest: (input: { skill: string; profession?: string; topic?: string; difficulty?: string }) =>
    apiClient.post<LibGapRequest>(`${base}/library/coverage/gap-request`, input),

  // Clinical currency (F17)
  currencyTags: (params: { versionId?: string; tag?: string; take?: number } = {}) =>
    apiClient.get<{ items: LibCurrencyTag[] }>(`${base}/library/currency/tags${q(params)}`),
  addCurrencyTag: (input: { versionId: string; tag: string; tagType?: string; sourceLabel?: string; reviewedUntil?: string; note?: string }) =>
    apiClient.post<LibCurrencyTag>(`${base}/library/currency/tags`, input),
  removeCurrencyTag: (tagId: string, reason: string) =>
    apiClient.post<{ removed: boolean }>(`${base}/library/currency/tags/${enc(tagId)}/remove`, { reason }),
  currencyAlerts: (activeOnly = true) => apiClient.get<{ items: LibCurrencyAlert[] }>(`${base}/library/currency/alerts${q({ activeOnly })}`),
  addCurrencyAlert: (input: { tag: string; tagType?: string; changedOn?: string; note?: string }) =>
    apiClient.post<LibCurrencyAlert>(`${base}/library/currency/alerts`, input),
  retireCurrencyAlert: (alertId: string, reason: string) =>
    apiClient.post<{ retired: boolean }>(`${base}/library/currency/alerts/${enc(alertId)}/retire`, { reason }),
  currencyScan: (persist: boolean) => apiClient.post<LibCurrencyScan>(`${base}/library/currency/scan`, { persist }),
  currencyQueue: (status?: string) => apiClient.get<{ items: LibCurrencyFlag[] }>(`${base}/library/currency/queue${q({ status })}`),
  resolveCurrencyFlag: (flagId: string, outcome: 'still_current' | 'update_required' | 'dismissed', note: string, newReviewedUntil?: string) =>
    apiClient.post<LibCurrencyFlag>(`${base}/library/currency/flags/${enc(flagId)}/resolve`, { outcome, note, newReviewedUntil }),

  // Mock assembler (F20)
  assemble: (input: LibAssembleInput) => apiClient.post<LibAssemblyPlan>(`${base}/library/assembler/plan`, input),
  assemblyPlans: (status?: string) => apiClient.get<{ items: LibAssemblyPlan[] }>(`${base}/library/assembler/plans${q({ status })}`),
  decidePlan: (planId: string, approve: boolean, reason: string) =>
    apiClient.post<LibAssemblyPlan>(`${base}/library/assembler/plans/${enc(planId)}/decision`, { approve, reason }),
  recordExposure: (assetIds: string[], source: string) =>
    apiClient.post<{ recorded: boolean }>(`${base}/library/assembler/exposure/record`, { assetIds, source }),
  exposure: (skill?: string) => apiClient.get<{ items: LibExposureRow[] }>(`${base}/library/assembler/exposure${q({ skill })}`),
};
