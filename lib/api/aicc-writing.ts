/**
 * Typed client for the AI Command Centre's Writing Factory (`/v1/admin/ai-command-centre/writing`), owner specification v2.1, section 06.
 * The server enforces every permission, switch and state transition; this client only mirrors them for the studio. The shared export routes
 * (`/export/{versionId}`) belong to the export layer and are only called from here.
 */
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';
import { fetchAuthorizedBlob } from '@/lib/api/binary';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import type { AccAssetDetail, AccJobDetail } from '@/lib/api/ai-command-centre';

const base = '/v1/admin/ai-command-centre';
const w = `${base}/writing`;

const enc = encodeURIComponent;

const q = (params: Record<string, string | number | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

export type WrRelevance = 'essential' | 'supporting' | 'background' | 'irrelevant' | 'unlabelled';
export type WrRuleClass = 'OFFICIAL_CRITERION' | 'HOUSE_STYLE' | 'AUTHORING_INTEGRITY' | '';
export type WrSeverity = 'critical' | 'high' | 'medium' | 'low';

export interface WrOption {
  code: string;
  label: string;
}

export interface WrReadiness {
  canGenerate: boolean;
  blockers: string[];
  generationEnabled: boolean;
  reviewEnabled: boolean;
  writingPaidCallsAllowed: boolean;
  allowedProviders: string[];
  dailyCapUsd: number;
  spentTodayUsd: number;
  agentActivation: string;
  missingDependencies: string[];
  bundleNumber: number | null;
  bundleEnvironment: string | null;
  provider: string | null;
  model: string | null;
  reasoningEffort: string | null;
  importerAvailable: boolean;
  blindRelevanceEnabled: boolean;
  maxBatchSize: number;
  estimatedCostPerItemUsd: number;
  itemSpendCapUsd: number;
  professions: string[];
  letterTypes: WrOption[];
  tunablesPage: string;
}

export interface WrGenerateRequest {
  profession: string;
  letterType: string;
  speciality?: string;
  setting?: string;
  patientProfile?: string;
  recipient?: string;
  complexity?: string;
  difficulty?: string;
  purpose?: string;
  topic?: string;
  /** The case in plain words (for example "an advanced Medicine referral for a 55-year-old with worsening breathlessness"). */
  brief?: string;
  count: number;
  batchKey?: string;
  itemSpendCapUsd?: number;
  mode?: 'writing_task' | 'writing_model_answer';
  sourceVersionId?: string;
}

export interface WrEstimate {
  count: number;
  perItemUsd: number;
  basis: string;
  sampleSize: number;
  totalUsd: number;
  itemCapUsd: number;
  dailyCapUsd: number;
  spentTodayUsd: number;
  wouldExceedDailyCap: boolean;
  minModelCallsPerItem: number;
  maxModelCallsPerItem: number;
  warnings: string[];
}

export interface WrGenerateResult {
  batchKey: string;
  estimate: WrEstimate;
  jobs: AccJobDetail[];
}

export interface WrAssetRow {
  id: string;
  title: string;
  profession: string | null;
  topic: string | null;
  difficulty: string | null;
  currentVersionId: string | null;
  currentVersionNumber: number | null;
  currentStatus: string | null;
  publishedVersionId: string | null;
  requiresSecondApproval: boolean;
  updatedAt: string;
}

export interface WrWordCount {
  bodyWords: number;
  min: number;
  max: number;
  withinBand: boolean;
  delta: number;
  convention: string;
}

export interface WrSentenceEvidence {
  id: string;
  paragraphRole: string;
  words: number;
  sourceRefs: number[];
  invalidRefs: number[];
  supported: boolean;
  flags: string[];
}

export interface WrNoteEvidence {
  n: number;
  relevance: WrRelevance | string;
  /** included | excluded | missing | not_evaluated */
  status: string;
  reason: string;
  usedBySentences: string[];
}

export interface WrEvidence {
  sentences: WrSentenceEvidence[];
  notes: WrNoteEvidence[];
  missingEssential: number[];
  includedIrrelevant: number[];
  unsupportedSentences: string[];
  included: number;
  excluded: number;
  missing: number;
  wordCount: WrWordCount;
}

export interface WrIssue {
  severity: WrSeverity;
  category: string;
  anchor: string;
  quote: string;
  explanation: string;
  ruleClass: WrRuleClass | string;
}

export interface WrRelevanceReport {
  status: 'completed' | 'skipped' | 'failed' | string;
  skippedReason: string | null;
  provider: string | null;
  model: string | null;
  labels: Array<{ n: number; relevance: string; reason: string | null }>;
  disagreements: Array<{ n: number; authored: string; blind: string; level: 'major' | 'minor' | 'suggestion' | string; reason: string | null }>;
  compared: number;
  agreed: number;
  ledgerEntryIds: string[];
}

export interface WrEditSpan {
  id: string;
  paragraphRole: string;
  currentText: string | null;
  proposedText: string | null;
  /** replaced | deleted | inserted */
  change: string;
}

export interface WrEditPreview {
  id: string;
  versionId: string;
  /** pending | applied | invalid */
  status: string;
  instruction: string;
  interpretationEnglish: string;
  operation: string;
  spans: WrEditSpan[];
  problems: string[];
  warnings: string[];
  wordsBefore: number;
  wordsAfter: number;
  baseContentHash: string;
  provider: string;
  model: string;
  appliedVersionId: string | null;
  createdBy: string;
  createdAt: string;
}

export interface WrEditApplyResult {
  version: { id: string; assetId: string; versionNumber: number; status: string };
  patchId: string;
  diff: Array<{ id: string; change: string; before: string | null; after: string | null }>;
  untouchedSentences: number;
  untouchedIdentical: boolean;
  wordsBefore: number;
  wordsAfter: number;
  nextStep: string;
}

export interface WrAnalysis {
  versionId: string;
  assetId: string;
  assetTitle: string;
  profession: string | null;
  versionNumber: number;
  status: string;
  contentHash: string;
  hashVerified: boolean;
  /** generated | imported */
  origin: string;
  contentJson: string;
  evidence: WrEvidence;
  issues: WrIssue[];
  issueCounts: Record<string, number>;
  relevance: WrRelevanceReport | null;
  previews: WrEditPreview[];
  ruleClassNote: string;
  /** The platform Model Answer rulebook gate (the same detectors the stored Model Answers use) run on this version's model answer. */
  engineCheck: { ran: boolean; validatorVersion: string | null; rulebookVersion: string | null; rulePack: string | null; findings: number; note: string };
}

/** The parts of an asset's content JSON the studio draws. Parsed on the client from `WrAnalysis.contentJson`; every field may be missing. */
export interface WrContent {
  letterType?: string;
  profession?: string;
  setting?: string;
  origin?: string;
  recipient?: { name?: string; role?: string; knowsPatient?: boolean; address?: string[] };
  task?: { instruction?: string; writerRole?: string; todayDate?: string; purpose?: string; expectedAction?: string };
  caseNotes?: Array<{ n: number; text: string; relevance?: string }>;
  modelAnswer?: {
    date?: string;
    recipientBlock?: string[];
    salutation?: string;
    reLine?: string;
    closing?: string;
    signOff?: string;
    sentences?: Array<{ id: string; paragraphRole: string; paragraph?: number; text: string; sourceRefs?: number[] }>;
  };
}

export interface WrImportExtraction {
  id: string;
  status: string;
  fileName: string;
  format: string;
  lines: Array<{ n: number; text: string; relevance: string; flags: string[] }>;
  warnings: string[];
  injectionSignals: string[];
  removedBookletLines: Array<{ line: string; family: string; reason: string }>;
  paperScan: boolean;
  textLength: number;
  textHash: string;
  assetId: string | null;
  createdAt: string;
}

export interface WrImportConfirm {
  profession: string;
  letterType: string;
  setting?: string;
  title?: string;
  recipientName?: string;
  recipientRole?: string;
  knowsPatient?: boolean;
  recipientAddress?: string[];
  taskInstruction: string;
  writerRole?: string;
  todayDate?: string;
  purpose?: string;
  lines: Array<{ text: string; relevance: string }>;
  confirmed: boolean;
}

/** Assess a candidate letter (admin letter test): the platform's own grader on a pasted letter. Saves nothing about any candidate. */
export interface WrAssessInput {
  profession: string;
  letterType: string;
  taskText: string;
  caseNotes: string;
  letterText: string;
  todayDate?: string | null;
  label?: string | null;
}

export interface WrAssessRow {
  id: string;
  /** queued | running | completed | failed */
  status: string;
  label: string | null;
  profession: string;
  letterType: string;
  score: number | null;
  grade: string | null;
  error: string | null;
  createdAt: string;
}

export interface WrAssessCriterion {
  code: string;
  label: string;
  score: number;
  maxScore: number;
  strength: string;
  limitation: string;
  improvement: string;
}

export interface WrAssessFinding {
  criterion: string;
  severity: string;
  category: string;
  quote: string | null;
  message: string;
  correction: string | null;
  ruleSource: string | null;
  origin: string;
  startOffset: number | null;
  endOffset: number | null;
  isGroupedDuplicate: boolean;
}

export interface WrAssessFact {
  classification: string;
  factText: string;
  sourceReference: string;
  candidateStatus: string;
  candidateExcerpt: string | null;
  explanation: string | null;
}

export interface WrAssessResult {
  assessedAt: string;
  profession: string;
  letterType: string;
  criteria: WrAssessCriterion[];
  rawTotal: number;
  rawMax: number;
  estimatedScaledScore: number;
  gradeLetter: string;
  meetsPassAnchor: boolean;
  /** reviewed | skipped | unavailable | not_run */
  reviewStatus: string;
  reviewNote: string;
  findings: WrAssessFinding[];
  facts: WrAssessFact[];
  priorities: string[];
  strengths: string[];
  words: { totalWords: number; bodyWords: number; guideMin: number; guideMax: number; bodyWithinGuide: boolean; convention: string };
  versions: {
    gradingModel: string;
    reviewProvider: string | null;
    reviewModel: string | null;
    reviewerVersion: string | null;
    rulebookVersion: string;
    rulebookRulesApplied: number;
    rulePackVersion: string;
    canonVersion: string | null;
    method: string;
  };
  notes: string[];
}

export interface WrAssessView {
  id: string;
  status: string;
  label: string | null;
  input: WrAssessInput;
  result: WrAssessResult | null;
  error: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export type WrAssessFormat = 'pdf' | 'docx' | 'json';

export interface WrExample {
  id: string;
  /** proposed | approved | retired */
  status: string;
  profession: string;
  letterType: string;
  ruleIds: string[];
  before: string;
  after: string;
  note: string | null;
  promotionNote: string | null;
  sourceVersionId: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
}

export interface WrRevalidationRow {
  modelAnswerId: string;
  scenarioId: string;
  title: string;
  profession: string;
  letterType: string;
  status: string;
  candidateVisible: boolean;
  storedBodyWordCount: number | null;
  legacyBodyWords: number;
  conventionBodyWords: number;
  differenceFromLegacy: number;
  /** ok | below_band | above_band | no_text */
  flag: string;
  validatedAt: string | null;
  validatorVersion: string | null;
}

export interface WrRevalidationReport {
  ranAt: string;
  convention: string;
  min: number;
  max: number;
  scope: string;
  total: number;
  withinBand: number;
  belowBand: number;
  aboveBand: number;
  noText: number;
  differentFromStored: number;
  truncated: boolean;
  skip: number;
  take: number;
  rows: WrRevalidationRow[];
  note: string;
}

export interface WrWebsiteExport {
  versionId: string;
  versionNumber: number;
  contentHash: string;
  /** The exact shape of the website's WritingTaskImportJson. */
  importJson: Record<string, unknown>;
  companion: { caseNoteLines: string[]; modelAnswerLetterText: string | null; bodyWords: number | null };
  notes: string[];
}

export interface WrFidelityReport {
  versionId: string;
  allMatch: boolean;
  checks: Array<{ format: string; match: boolean; detail: string }>;
}

export type WrExportFormat = 'pdf' | 'docx' | 'json' | 'markdown';

/** A paid generation or edit can take minutes and has no idempotency key of its own: never retry it, and wait long enough. */
const LONG = { maxRetries: 0, timeoutMs: 290_000 } as const;

const jsonPost = <T>(path: string, body: unknown, options: { maxRetries?: number; timeoutMs?: number } = { maxRetries: 0 }) =>
  apiRequest<T>(path, { method: 'POST', body: JSON.stringify(body ?? {}) }, options);

export const aiccWritingApi = {
  readiness: () => apiClient.get<WrReadiness>(`${w}/readiness`),
  assets: (params: { status?: string; search?: string; take?: number } = {}) => apiClient.get<{ items: WrAssetRow[] }>(`${w}/assets${q(params)}`),
  analysis: (versionId: string) => apiClient.get<WrAnalysis>(`${w}/versions/${enc(versionId)}/analysis`),
  websiteJson: (versionId: string) => apiClient.get<WrWebsiteExport>(`${w}/versions/${enc(versionId)}/website-json`),
  revalidate: (params: { scope?: string; profession?: string; flag?: string; skip?: number; take?: number } = {}) =>
    apiClient.get<WrRevalidationReport>(`${w}/revalidate-existing${q(params)}`),

  estimate: (body: WrGenerateRequest) => jsonPost<WrEstimate>(`${w}/generate/estimate`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  generate: (body: WrGenerateRequest) => jsonPost<WrGenerateResult>(`${w}/generate`, body, { maxRetries: 0, timeoutMs: 120_000 }),
  job: (jobId: string) => apiClient.get<AccJobDetail>(`${base}/jobs/${enc(jobId)}`),
  // A run is requested and performed by the ai-worker; these wait (polling) until the job stops running.
  runJob: async (jobId: string) => aiCommandCentreApi.waitForJob(jobId, await jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/run`, {})),
  resumeJob: async (jobId: string) => aiCommandCentreApi.waitForJob(jobId, await jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/resume`, {})),
  cancelJob: (jobId: string) => jsonPost<AccJobDetail>(`${base}/jobs/${enc(jobId)}/cancel`, {}),

  importText: (text: string, paperScan: boolean) => jsonPost<WrImportExtraction>(`${w}/import/text`, { text, paperScan }, { maxRetries: 0, timeoutMs: 60_000 }),
  importFile: (file: File, paperScan: boolean) => {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('paperScan', paperScan ? 'true' : 'false');
    // `json: false` is load-bearing: the default Content-Type: application/json would overwrite the multipart boundary.
    return apiRequest<WrImportExtraction>(`${w}/import/file`, { method: 'POST', body: form }, { json: false, timeoutMs: 120_000, maxRetries: 0 });
  },
  importExtraction: (id: string) => apiClient.get<WrImportExtraction>(`${w}/import/${enc(id)}`),
  confirmImport: (id: string, body: WrImportConfirm) => jsonPost<AccAssetDetail>(`${w}/import/${enc(id)}/confirm`, body, { maxRetries: 0, timeoutMs: 60_000 }),

  assessStart: (body: WrAssessInput) => jsonPost<WrAssessRow>(`${w}/assess`, body, { maxRetries: 0, timeoutMs: 60_000 }),
  assessList: () => apiClient.get<{ items: WrAssessRow[] }>(`${w}/assess${q({ take: 30 })}`),
  assessGet: (id: string) => apiClient.get<WrAssessView>(`${w}/assess/${enc(id)}`),
  assessReport: (id: string, format: WrAssessFormat) => fetchAuthorizedBlob(`${w}/assess/${enc(id)}/report${q({ format })}`),
  assessDelete: (id: string) => apiRequest<void>(`${w}/assess/${enc(id)}`, { method: 'DELETE' }, { maxRetries: 0 }),

  editPreview: (versionId: string, instruction: string) => jsonPost<WrEditPreview>(`${w}/edit-preview`, { versionId, instruction }, LONG),
  editApply: (versionId: string, previewId: string) => jsonPost<WrEditApplyResult>(`${w}/edit-apply`, { versionId, previewId, confirmed: true }, { maxRetries: 0, timeoutMs: 60_000 }),

  examples: (params: { profession?: string; letterType?: string; status?: string; take?: number } = {}) =>
    apiClient.get<{ items: WrExample[] }>(`${w}/examples${q(params)}`),
  saveExample: (body: {
    profession: string;
    letterType: string;
    ruleIds: string[];
    before: string;
    after: string;
    note?: string;
    sourceVersionId?: string;
  }) => jsonPost<WrExample>(`${w}/examples`, body),
  approveExample: (id: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/approve`, {}),
  retireExample: (id: string, reason: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/retire`, { reason }),
  promotionNote: (id: string, note: string) => jsonPost<WrExample>(`${w}/examples/${enc(id)}/promotion-note`, { note }),

  /** Renders an approved version in one format through the shared export layer (the response is a file). */
  exportFile: (versionId: string, format: WrExportFormat) => fetchAuthorizedBlob(`${base}/export/${enc(versionId)}${q({ format })}`),
  /** A POST under the editor tier (the shared route records its result and renders every format on the server): a GET returns 405. */
  exportFidelity: (versionId: string) => jsonPost<WrFidelityReport>(`${base}/export/${enc(versionId)}/fidelity`, {}, { maxRetries: 0, timeoutMs: 120_000 }),
};

/** Reads the content JSON of an analysed version for drawing. Never throws: a broken content shows as empty. */
export function parseWrContent(contentJson: string): WrContent {
  try {
    const parsed: unknown = JSON.parse(contentJson);
    return parsed && typeof parsed === 'object' ? (parsed as WrContent) : {};
  } catch {
    return {};
  }
}
