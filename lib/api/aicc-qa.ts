/**
 * Typed client for the QA Lab of the AI Command Centre (`/v1/admin/ai-command-centre/qa`), owner specification v2.1 sections 05 and 13
 * (reviewer performance measurement, regression cases, post-release escapes, disagreement mining, human sampling).
 * The server computes every metric from stored reviews and ledger entries; this client only displays them. No provider key material is ever returned.
 */
import { apiClient } from '@/lib/api';
import type { AccSelfCheckReport } from '@/lib/api/ai-command-centre';

const base = '/v1/admin/ai-command-centre/qa';

export type QaSeverity = 'critical' | 'high' | 'medium' | 'low';

export interface QaDefect {
  id: string;
  category: string;
  severity: QaSeverity;
  anchor: string | null;
  description: string;
  machineCheckable: boolean;
}

export interface QaDefectInput {
  id?: string;
  category: string;
  severity: string;
  anchor?: string;
  description: string;
  machineCheckable: boolean;
}

export interface QaReviewerRef {
  role: string;
  provider: string | null;
  model: string | null;
}

export interface QaCaseSummary {
  id: string;
  name: string;
  skill: string;
  profession: string | null;
  assetType: string;
  isClean: boolean;
  isCanary: boolean;
  defectCount: number;
  criticalHighCount: number;
  status: 'active' | 'archived';
  createdBy: string;
  createdAt: string;
}

export interface QaCaseDetail {
  summary: QaCaseSummary;
  contentJson: string;
  contentHash: string;
  notes: string | null;
  expectedDefects: QaDefect[];
}

export interface QaCaseInput {
  name: string;
  skill: string;
  profession?: string;
  assetType: string;
  contentJson: string;
  isClean: boolean;
  isCanary: boolean;
  notes?: string;
  expectedDefects: QaDefectInput[];
}

export interface QaRegressionSummary {
  id: string;
  name: string;
  skill: string;
  profession: string | null;
  sourceKind: string;
  sourceRef: string | null;
  defectCount: number;
  hasCorrectedVersion: boolean;
  missedBy: QaReviewerRef[];
  status: 'active' | 'archived';
  createdBy: string;
  createdAt: string;
}

export interface QaRegressionDetail {
  summary: QaRegressionSummary;
  assetType: string;
  contentJson: string;
  contentHash: string;
  correctedContentJson: string | null;
  notes: string | null;
  expectedDefects: QaDefect[];
  reviewProfile: string | null;
  bundleId: string | null;
  sourceVersionId: string | null;
}

export interface QaRegressionInput {
  name: string;
  skill: string;
  profession?: string;
  assetType: string;
  contentJson: string;
  correctedContentJson?: string;
  expectedDefects: QaDefectInput[];
  sourceKind?: string;
  sourceRef?: string;
  notes?: string;
}

export interface QaThresholds {
  sensitivityTargetPct: number;
  maxFalseAlarmPct: number;
  minPlantedSample: number;
  minCleanSample: number;
}

export interface QaGroupMetrics {
  key: string;
  label: string | null;
  casesParticipated: number;
  plantedCriticalHigh: number;
  detected: number;
  sensitivity: number | null;
  cleanCases: number;
  falseAlarms: number;
  falseAlarmRate: number | null;
  calls: number;
  costUsd: number;
  averageLatencyMs: number;
  failedCalls: number;
}

export type QaVerdict = 'pending' | 'sample_too_small' | 'meets_target' | 'below_target';

export interface QaTargetVerdict {
  verdict: QaVerdict;
  sensitivityOk: boolean | null;
  falseAlarmOk: boolean | null;
  machineCheckableOk: boolean | null;
  plantedSampleMet: boolean;
  cleanSampleMet: boolean;
  notes: string[];
}

export interface QaMissedDefect {
  caseId: string;
  caseName: string;
  caseKind: 'golden' | 'regression';
  variant: string;
  defectId: string;
  category: string;
  severity: QaSeverity;
  anchor: string | null;
  description: string;
  machineCheckable: boolean;
  reviewedByRoles: string[];
}

export interface QaMetrics {
  entries: number;
  finished: number;
  pending: number;
  notStarted: number;
  plantedCases: number;
  plantedCriticalHigh: number;
  plantedCriticalHighDetected: number;
  sensitivity: number | null;
  otherPlanted: number;
  otherPlantedDetected: number;
  machineCheckable: number;
  machineCheckableCaught: number;
  cleanCases: number;
  falseAlarms: number;
  falseAlarmsFromFindings: number;
  falseAlarmsFromIncompleteReview: number;
  falseAlarmRate: number | null;
  canaryCriticalHighDefects: number;
  canaryDetected: number;
  regressionDefects: number;
  regressionDetected: number;
  regressionCorrectedCases: number;
  regressionCorrectedFlagged: number;
  target: QaTargetVerdict;
  missed: QaMissedDefect[];
  byRole: QaGroupMetrics[];
  byModel: QaGroupMetrics[];
  totalCostUsd: number;
  totalCalls: number;
  averageLatencyMs: number;
  failedCalls: number;
}

export interface QaDefectOutcome {
  defect: QaDefect;
  detected: boolean;
  detectedByRole: string | null;
  caughtByValidator: boolean;
}

export interface QaEntryView {
  caseId: string;
  caseKind: 'golden' | 'regression';
  variant: 'case' | 'defective' | 'corrected';
  name: string;
  isClean: boolean;
  isCanary: boolean;
  state: 'not_started' | 'pending' | 'finished';
  startError: string | null;
  validatorStatus: string | null;
  assetId: string | null;
  versionId: string | null;
  reviewRunId: string | null;
  finalResult: string | null;
  degraded: boolean;
  findingCount: number;
  criticalHighFindings: number;
  defects: QaDefectOutcome[];
  falseAlarm: boolean | null;
}

export interface QaBundleRef {
  id: string;
  agentId: string;
  number: number;
  label: string | null;
}

export interface QaEvaluationSummary {
  id: string;
  name: string;
  profile: string;
  bundleId: string | null;
  status: 'starting' | 'started';
  entries: number;
  startErrors: number;
  startedBy: string;
  startedByName: string;
  createdAt: string;
  casesArchived: boolean;
}

export interface QaEvaluationDetail {
  summary: QaEvaluationSummary;
  bundles: QaBundleRef[];
  entries: QaEntryView[];
  metrics: QaMetrics;
  inProgress: boolean;
  looksInterrupted: boolean;
  notes: string | null;
  expectedModelCalls: number;
  matchingRule: string;
}

export interface QaEvaluationRequest {
  name?: string;
  caseIds: string[];
  regressionIds: string[];
  profile: 'light' | 'standard' | 'deep';
  bundleId?: string;
  notes?: string;
}

export interface QaPreviewRow {
  caseId: string;
  caseKind: string;
  name: string;
  skill: string;
  isClean: boolean;
  modelCalls: number;
  roles: string[];
  problem: string | null;
}

export interface QaEvaluationPreview {
  profile: string;
  cases: number;
  entries: number;
  estimatedModelCalls: number;
  rows: QaPreviewRow[];
  spentTodayUsd: number;
  dailyCapUsd: number;
  reviewEnabled: boolean;
  allowedProviders: string[];
  blockers: string[];
  notes: string[];
}

export interface QaArchiveOutcome {
  archived: number;
  alreadyArchived: number;
  stillRunning: number;
  failed: number;
  messages: string[];
}

export interface QaCaseHistoryItem {
  evaluationId: string;
  evaluationName: string;
  profile: string;
  createdAt: string;
  variant: string;
  state: string;
  finalResult: string | null;
  defectsTotal: number;
  defectsDetected: number;
  falseAlarm: boolean | null;
  missedDefects: string[];
}

export interface QaModelPoint {
  key: string;
  plantedCriticalHigh: number;
  detected: number;
  sensitivity: number | null;
  cleanCases: number;
  falseAlarms: number;
}

export interface QaTrendPoint {
  evaluationId: string;
  name: string;
  profile: string;
  createdAt: string;
  bundles: string[];
  finished: number;
  pending: number;
  plantedCriticalHigh: number;
  detected: number;
  sensitivity: number | null;
  cleanCases: number;
  falseAlarms: number;
  falseAlarmRate: number | null;
  verdict: QaVerdict;
  canaryDefects: number;
  canaryDetected: number;
  costUsd: number;
  models: QaModelPoint[];
}

export interface QaOverview {
  goldenCases: number;
  archivedCases: number;
  plantedCases: number;
  cleanCases: number;
  canaryCases: number;
  regressionCases: number;
  evaluationRuns: number;
  incidentsReported: number;
  incidentsConfirmed: number;
  samplingItemsPending: number;
  reviewEnabled: boolean;
  writingPaidCallsAllowed: boolean;
  allowedProviders: string[];
  spentTodayUsd: number;
  dailyCapUsd: number;
  trend: QaTrendPoint[];
  lastPerProfile: QaTrendPoint[];
  targets: QaThresholds;
  matchingRule: string;
}

export interface QaIncidentSummary {
  id: string;
  assetVersionId: string;
  assetTitle: string;
  skill: string;
  severity: QaSeverity;
  category: string;
  description: string;
  discoveredBy: string;
  discoveredAt: string;
  status: 'reported' | 'confirmed' | 'dismissed';
  linkedRegressionId: string | null;
  createdAt: string;
}

export interface QaReviewerAttribution {
  role: string;
  roleLabel: string;
  provider: string | null;
  model: string | null;
  runId: string;
  profile: string;
  round: number;
  flagged: boolean;
  matchingFindingIds: string[];
}

export interface QaIncidentDetail {
  summary: QaIncidentSummary;
  note: string | null;
  description: string;
  anchor: string | null;
  attribution: {
    runs: Array<{ runId: string; profile: string; round: number; status: string; result: string | null; degraded: boolean; startedAt: string }>;
    reviewers: QaReviewerAttribution[];
    findings: Array<{ id: string; role: string; severity: QaSeverity; category: string; anchor: string; status: string; explanation: string; quoteVerified: boolean }>;
    rolesMissed: string[];
    rolesFlagged: string[];
    note: string;
  };
}

export interface QaIncidentInput {
  assetVersionId: string;
  description: string;
  severity: string;
  category: string;
  anchor?: string;
  discoveredBy: string;
  discoveredAt?: string;
}

export interface QaEscapeReport {
  days: number;
  confirmedIncidents: number;
  reportedIncidents: number;
  releasedVersions: number;
  overallEscapeRate: number | null;
  byRole: Array<{ role: string; label: string; releasedVersionsReviewed: number; escapesMissed: number; escapesFlaggedButReleased: number; escapeRate: number | null }>;
  incidents: Array<{ incidentId: string; assetTitle: string; skill: string; severity: QaSeverity; category: string; rolesMissed: string[]; rolesFlagged: string[] }>;
  notes: string[];
}

export interface QaConflictRow {
  kind: 'severity' | 'category';
  label: string;
  ruleId: string | null;
  count: number;
  roles: string[];
  patterns: string[];
  examples: Array<{ versionId: string; anchor: string; quote: string; detail: string[] }>;
}

export interface QaDisagreementReport {
  from: string;
  to: string;
  skill: string | null;
  includesQaCases: boolean;
  runsAnalysed: number;
  findingsRead: number;
  truncated: boolean;
  severityDisagreementsReported: number;
  duplicatesMerged: number;
  severityConflicts: QaConflictRow[];
  categoryConflicts: QaConflictRow[];
  dismissedRules: Array<{ ruleId: string; raised: number; dismissed: number; resolved: number; open: number; overridden: number; dismissedShare: number; categories: string[] }>;
  categories: Array<{ category: string; raised: number; dismissed: number; dismissedShare: number; quoteUnverified: number; open: number }>;
  roleFailures: Array<{ role: string; label: string; failures: number; topReasons: string[] }>;
  notes: string[];
}

export interface QaSamplingPolicy {
  basePercent: number;
  stepPercentPerMiss: number;
  maxPercent: number;
  lookbackDays: number;
  minPasses: number;
  sampledPassMisses: number;
  confirmedIncidents: number;
  observedMisses: number;
  sharePercent: number;
  formula: string;
}

export interface QaSampleItem {
  versionId: string;
  assetId: string;
  title: string;
  skill: string;
  versionNumber: number;
  reason: 'flag' | 'sample';
  score: number | null;
  humanStatus: 'pending' | 'reviewed';
  outcome: 'no_issue' | 'issue_found' | null;
  reviewedBy: string | null;
  reviewedAt: string | null;
  note: string | null;
}

export interface QaSamplingSelection {
  periodKey: string;
  from: string;
  until: string;
  skill: string | null;
  seed: string;
  policy: QaSamplingPolicy;
  candidatePasses: number;
  candidateDigest: string;
  flagged: QaSampleItem[];
  sampledPasses: QaSampleItem[];
  notSampled: number;
}

export interface QaSamplingRecordSummary {
  id: string;
  periodKey: string;
  from: string;
  until: string;
  skill: string | null;
  sharePercent: number;
  flagged: number;
  sampled: number;
  pending: number;
  reviewed: number;
  issuesFound: number;
  status: 'pending' | 'complete';
  committedBy: string;
  createdAt: string;
}

export interface QaSamplingRecordDetail {
  summary: QaSamplingRecordSummary;
  record: {
    periodKey: string;
    seed: string;
    basePercent: number;
    stepPercentPerMiss: number;
    maxPercent: number;
    lookbackDays: number;
    observedMisses: number;
    sharePercent: number;
    candidatePasses: number;
    candidateDigest: string;
    items: QaSampleItem[];
  };
}

export interface QaSamplingVerification {
  recordId: string;
  reproduced: boolean;
  candidatesUnchanged: boolean;
  sampledMatches: boolean;
  scoresMatch: boolean;
  differences: string[];
  note: string;
}

const q = (params: Record<string, string | number | boolean | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

const enc = encodeURIComponent;

export const aiccQaApi = {
  overview: () => apiClient.get<QaOverview>(`${base}/overview`),

  cases: (params: { skill?: string; status?: string } = {}) => apiClient.get<{ items: QaCaseSummary[] }>(`${base}/cases${q(params)}`),
  caseDetail: (id: string) => apiClient.get<QaCaseDetail>(`${base}/cases/${enc(id)}`),
  createCase: (input: QaCaseInput) => apiClient.post<QaCaseDetail>(`${base}/cases`, input),
  archiveCase: (id: string, archived: boolean) => apiClient.post<QaCaseSummary>(`${base}/cases/${enc(id)}/archive`, { archived }),
  deleteCase: (id: string) => apiClient.delete<{ deleted: boolean }>(`${base}/cases/${enc(id)}`),
  caseHistory: (id: string) => apiClient.get<{ items: QaCaseHistoryItem[] }>(`${base}/cases/${enc(id)}/history`),

  regressions: (params: { status?: string } = {}) => apiClient.get<{ items: QaRegressionSummary[] }>(`${base}/regressions${q(params)}`),
  regression: (id: string) => apiClient.get<QaRegressionDetail>(`${base}/regressions/${enc(id)}`),
  regressionHistory: (id: string) => apiClient.get<{ items: QaCaseHistoryItem[] }>(`${base}/regressions/${enc(id)}/history`),
  createRegression: (input: QaRegressionInput) => apiClient.post<QaRegressionDetail>(`${base}/regressions`, input),
  regressionFromMissed: (input: { evaluationId: string; caseId: string; defectIds?: string[]; name?: string; correctedContentJson?: string }) =>
    apiClient.post<QaRegressionDetail>(`${base}/regressions/from-missed`, input),
  regressionFromIncident: (input: { incidentId: string; name?: string; correctedContentJson?: string }) =>
    apiClient.post<QaRegressionDetail>(`${base}/regressions/from-incident`, input),
  archiveRegression: (id: string, archived: boolean) => apiClient.post<QaRegressionSummary>(`${base}/regressions/${enc(id)}/archive`, { archived }),

  previewEvaluation: (input: QaEvaluationRequest) => apiClient.post<QaEvaluationPreview>(`${base}/evaluations/preview`, input),
  // Starting a run creates assets and queues paid reviews and has no idempotency key: the transport's 30 s timeout and replay would start it more than once, so it never retries.
  startEvaluation: (input: QaEvaluationRequest) =>
    apiClient.request<QaEvaluationDetail>(
      `${base}/evaluations`,
      { method: 'POST', body: JSON.stringify(input) },
      { json: true, maxRetries: 0, timeoutMs: 300_000 },
    ),
  evaluations: (take = 50) => apiClient.get<{ items: QaEvaluationSummary[] }>(`${base}/evaluations${q({ take })}`),
  evaluation: (id: string) => apiClient.get<QaEvaluationDetail>(`${base}/evaluations/${enc(id)}`),
  archiveEvaluationCases: (id: string) => apiClient.post<QaArchiveOutcome>(`${base}/evaluations/${enc(id)}/archive-cases`),

  incidents: (params: { status?: string } = {}) => apiClient.get<{ items: QaIncidentSummary[] }>(`${base}/incidents${q(params)}`),
  incident: (id: string) => apiClient.get<QaIncidentDetail>(`${base}/incidents/${enc(id)}`),
  createIncident: (input: QaIncidentInput) => apiClient.post<QaIncidentDetail>(`${base}/incidents`, input),
  setIncidentStatus: (id: string, status: 'reported' | 'confirmed' | 'dismissed', note?: string) =>
    apiClient.post<QaIncidentDetail>(`${base}/incidents/${enc(id)}/status`, { status, note }),
  escapes: (days = 365) => apiClient.get<QaEscapeReport>(`${base}/escapes${q({ days })}`),

  disagreements: (params: { since?: string; until?: string; skill?: string; includeQa?: boolean } = {}) =>
    apiClient.get<QaDisagreementReport>(`${base}/disagreements${q(params)}`),

  samplingPolicy: () => apiClient.get<QaSamplingPolicy>(`${base}/sampling/policy`),
  samplingPreview: (params: { start?: string; end?: string; skill?: string; seed?: string }) =>
    apiClient.get<QaSamplingSelection>(`${base}/sampling/preview${q(params)}`),
  commitSample: (input: { from: string; until: string; skill?: string; seed?: string; note?: string }) =>
    apiClient.post<QaSamplingRecordDetail>(`${base}/sampling/commit`, input),
  samplingRecords: () => apiClient.get<{ items: QaSamplingRecordSummary[] }>(`${base}/sampling/records`),
  samplingRecord: (id: string) => apiClient.get<QaSamplingRecordDetail>(`${base}/sampling/records/${enc(id)}`),
  verifySample: (id: string) => apiClient.get<QaSamplingVerification>(`${base}/sampling/records/${enc(id)}/verify`),
  samplingPending: () => apiClient.get<{ items: Array<{ recordId: string; periodKey: string; item: QaSampleItem }> }>(`${base}/sampling/pending`),
  reviewSampleItem: (recordId: string, versionId: string, outcome: 'no_issue' | 'issue_found', note?: string) =>
    apiClient.post<QaSamplingRecordDetail>(`${base}/sampling/records/${enc(recordId)}/items/${enc(versionId)}/review`, { outcome, note }),

  selfCheck: () => apiClient.post<AccSelfCheckReport>(`${base}/self-check`),
};
