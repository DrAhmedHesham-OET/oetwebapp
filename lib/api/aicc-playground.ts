/**
 * Typed client for the AI Command Centre Playground, operations extras, governance records and candidate issue intake
 * (`/v1/admin/ai-command-centre/{playground,ops,governance,intake}`), owner specification v2.1 (12 Nov 2026).
 * The server never returns provider key material: the provider board says only whether a key exists. The API enforces every
 * permission, the privacy gate and the spend limits; this client only mirrors them for the screens.
 */
import { apiClient, fetchAuthorizedBlob, isApiError } from '@/lib/api';

const base = '/v1/admin/ai-command-centre';

/** The server's message plus each field problem it listed, so a validation error says exactly what to fix. */
export function problemText(e: unknown): string {
  if (isApiError(e)) {
    const details = e.fieldErrors.map((f) => f.message).filter(Boolean);
    const lead = e.message || 'Something went wrong. Try again.';
    return details.length > 0 ? `${lead} ${details.join(' ')}` : lead;
  }

  if (e instanceof Error && e.message) return e.message;
  return 'Something went wrong. Try again.';
}

const q = (params: Record<string, string | number | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

// ── Playground ─────────────────────────────────────────────────────────────

export interface PgCatalogueModel {
  model: string;
  probed: boolean;
  probeStatus: string;
  probeDetail: string | null;
  probedAt: string | null;
  isDefaultModel: boolean;
  tools: boolean;
  vision: boolean;
  documents: boolean;
  jsonMode: boolean;
  embeddings: boolean;
  streaming: boolean;
  thinking: boolean;
  thinkingCanBeDisabled: boolean;
  efforts: string[];
  maxTokensCeiling: number;
  contextTokens: number;
}

export interface PgCatalogueProvider {
  code: string;
  name: string;
  dialect: string;
  category: string;
  keyPresent: boolean;
  allowedByCommandCentre: boolean;
  defaultModel: string;
  models: PgCatalogueModel[];
}

export interface PgAgentOption {
  id: string;
  displayName: string;
  skill: string;
  activation: string;
}

export interface PgSmartProfile {
  tier: 'simple' | 'standard' | 'complex';
  provider: string | null;
  model: string | null;
  effort: string | null;
  configured: boolean;
}

export interface PgCatalogue {
  providers: PgCatalogueProvider[];
  allowedProviderCodes: string[];
  unregisteredProviderCodes: string[];
  skills: string[];
  playableSkills: string[];
  effortValues: string[];
  agents: PgAgentOption[];
  generationEnabled: boolean;
  reviewEnabled: boolean;
  writingPaidCallsAllowed: boolean;
  spentTodayUsd: number;
  dailyCapUsd: number;
  compareMaxConfigs: number;
  compareReviewer: string | null;
  reviewerMustBeOtherProvider: boolean;
  smartProfiles: PgSmartProfile[];
  maxInputChars: number;
  notice: string;
}

export interface PgPrivacyHit {
  kind: string;
  group: 'personal' | 'candidate_identifier';
  count: number;
  maskedSamples: string[];
  positions: number[];
}

export interface PgPrivacyScan {
  hits: PgPrivacyHit[];
  incomplete: boolean;
  hasPersonal: boolean;
  hasCandidateIdentifiers: boolean;
  hasContactDetails: boolean;
  hasForbidden: boolean;
  needsApproval: boolean;
}

export interface PgPrivacyDecision {
  allowed: boolean;
  candidateData: boolean;
  needsAnonymisedConfirmation: boolean;
  needsSuperAdminApproval: boolean;
  code: string | null;
  message: string;
}

export interface PgApproval {
  id: string;
  status: 'requested' | 'approved' | 'rejected';
  inputSha256: string;
  kinds: string[];
  description: string;
  consentBasis: string;
  requestedByName: string;
  requestedAt: string;
  decidedByName: string | null;
  decidedAt: string | null;
  decisionReason: string | null;
  selfApproved: boolean;
  validUntil: string | null;
  expired: boolean;
}

export interface PgPrivacyPreview {
  scan: PgPrivacyScan;
  decision: PgPrivacyDecision;
  inputSha256: string;
  approval: PgApproval | null;
  totalChars: number;
  maxChars: number;
  instructionLanguage: string;
}

export interface PgInput {
  skill: string;
  profession?: string;
  letterType?: string;
  cardType?: string;
  agentId?: string;
  includeAgentPrompt: boolean;
  provider: string;
  model: string;
  effort?: string;
  prompt: string;
  knowledgeText?: string;
  constraints?: string;
  outputType: 'text' | 'json';
  outputLanguage?: 'en-GB' | 'ar';
  declaredAnonymised: boolean;
  declaredCandidateMaterial: boolean;
  compareId?: string;
  label?: string;
}

export interface PgRunResult {
  mode: string;
  label: string | null;
  provider: string;
  model: string;
  effort: string | null;
  effortSent: boolean;
  modelProbed: boolean;
  outputType: string;
  outputText: string;
  outputParsed: boolean;
  parseNote: string | null;
  ledgerEntryId: string;
  usageRecordId: string | null;
  costUsd: number;
  latencyMs: number;
  inputUnits: number;
  outputUnits: number;
  cachedUnits: number;
  inputSha256: string;
  instructionLanguage: string;
  candidateDataApproved: boolean;
  approvalId: string | null;
  agentNote: string | null;
  retentionNotice: string;
  /** False when the audit entry for this paid call could not be written; the call itself is still in the usage ledger. */
  auditRecorded: boolean;
  /** The skill this run was made for (so saving a draft always uses the run's own skill, not whatever the form shows now). */
  skill: string;
}

export interface PgReviewIssue {
  severity: string;
  quote: string;
  explanation: string;
  quoteVerified: boolean;
}

export interface PgReviewInput {
  skill: string;
  profession?: string;
  letterType?: string;
  cardType?: string;
  prompt: string;
  knowledgeText?: string;
  constraints?: string;
  outputText: string;
  generatorProvider: string;
  generatorModel: string;
  reviewerProvider?: string;
  reviewerModel?: string;
  reviewerEffort?: string;
  declaredAnonymised: boolean;
  declaredCandidateMaterial: boolean;
  compareId?: string;
  generatorLedgerEntryId?: string;
}

export interface PgReviewResult {
  reviewerProvider: string;
  reviewerModel: string;
  reviewerEffort: string | null;
  sameProviderAsGenerator: boolean;
  parsed: boolean;
  parseNote: string | null;
  scores: Record<string, number>;
  verdict: string;
  summary: string;
  issues: PgReviewIssue[];
  ledgerEntryId: string;
  repairLedgerEntryId: string | null;
  calls: number;
  costUsd: number;
  latencyMs: number;
  rawReply: string | null;
  note: string;
  /** False when the audit entry for this paid call could not be written; the call itself is still in the usage ledger. */
  auditRecorded: boolean;
}

export interface PgSmartRoute {
  complexity: 'simple' | 'standard' | 'complex';
  score: number;
  reasons: string[];
  provider: string | null;
  model: string | null;
  effort: string | null;
  profileUsed: string;
  routingBasis: string;
  notice: string;
  hasRoute: boolean;
}

export interface PgSaveDraftInput {
  skill: string;
  profession?: string;
  assetType?: string;
  title: string;
  outputText: string;
  outputType: 'text' | 'json';
  combined: boolean;
  sourceLedgerEntryIds?: string[];
  note?: string;
}

export interface PgEstimate {
  kind: string;
  calls: number;
  provider: string | null;
  model: string | null;
  sampleSize: number;
  windowCalls: number;
  averageCostUsd: number | null;
  estimateUsd: number | null;
  dailyCapUsd: number;
  spentTodayUsd: number;
  remainingTodayUsd: number | null;
  exceedsRemaining: boolean | null;
  label: string;
}

// ── Operations ─────────────────────────────────────────────────────────────

export interface PgCircuit {
  state: string;
  openUntil: string | null;
  failureCount: number;
  lastFailureCode: string | null;
  lastFailureAt: string | null;
  alwaysOn: boolean;
}

export interface PgProviderStatus {
  code: string;
  name: string;
  dialect: string;
  category: string;
  defaultModel: string;
  keyPresent: boolean;
  allowedByCommandCentre: boolean;
  usableByCommandCentre: boolean;
  usableNote: string;
  failoverPriority: number;
  participatesInAutoSelection: boolean;
  circuit: PgCircuit | null;
  lastTestedAt: string | null;
  lastTestStatus: string | null;
  lastProbeAt: string | null;
  lastProbeAgeHours: number | null;
  probedModels: number;
  calls24h: number;
  failures24h: number;
}

export interface PgSpendAlert {
  thresholdPct: number;
  level: 'notice' | 'warning' | 'critical' | 'limit_reached';
  day: string;
  spentUsd: number;
  capUsd: number;
  pct: number;
  message: string;
}

export interface PgSpendAlerts {
  spentTodayUsd: number;
  dailyCapUsd: number;
  capSet: boolean;
  pctOfCap: number;
  ladder: number[];
  highestThresholdReached: number;
  alerts: PgSpendAlert[];
  truncated: boolean;
  note: string;
  /** The UTC month against the monthly dollar limit, on the same ladder. Display only. */
  spentThisMonthUsd?: number;
  monthlyCapUsd?: number;
  monthlyCapSet?: boolean;
  pctOfMonthlyCap?: number;
  monthlyHighestThresholdReached?: number;
  monthlyMessage?: string | null;
}

export interface PgFailedStep {
  name: string;
  ordinal: number;
  attemptCount: number;
  maxAttempts: number;
  errorMessage: string | null;
}

export interface PgFailedJob {
  id: string;
  agentId: string;
  bundleId: string;
  kind: string;
  status: string;
  errorCode: string | null;
  errorMessage: string | null;
  updatedAt: string;
  failedSteps: PgFailedStep[];
}

export interface PgFailedCall {
  id: string;
  kind: string;
  provider: string;
  model: string | null;
  status: string;
  errorCode: string | null;
  latencyMs: number;
  jobId: string | null;
  agentId: string | null;
  assetVersionId: string | null;
  actorId: string | null;
  createdAt: string;
}

export interface PgErrorView {
  jobs: PgFailedJob[];
  calls: PgFailedCall[];
  errorCodes: Array<{ code: string; count: number }>;
}

export interface PgStatement {
  id: string;
  provider: string;
  periodFrom: string;
  periodTo: string;
  statementUsd: number;
  source: string | null;
  ledgerCalls: number;
  ledgerEstimatedUsd: number;
  ledgerActualUsd: number | null;
  ledgerUsd: number;
  diffUsd: number;
  diffPct: number | null;
  flagged: boolean;
  explained: boolean;
  status: 'within_tolerance' | 'flagged_explained' | 'flagged_unexplained';
  explanation: string | null;
  enteredByName: string;
  enteredAt: string;
  explainedByName: string | null;
  explainedAt: string | null;
}

export interface PgProviderDay {
  day: string;
  provider: string;
  calls: number;
  failures: number;
  ledgerEstimatedUsd: number;
  ledgerActualUsd: number | null;
  ledgerUsd: number;
  statementId: string | null;
  statementUsd: number | null;
  diffPct: number | null;
  flagged: boolean;
  explanation: string | null;
}

export interface PgReconciliation {
  tolerancePct: number;
  statements: PgStatement[];
  days: PgProviderDay[];
  truncated: boolean;
  method: string;
}

/** One money line of a period: `ledgerUsd` is the provider's charge where it reported one, otherwise the platform's estimate. */
export interface PgMoneyLine {
  key: string;
  calls: number;
  estimatedUsd: number;
  actualUsd: number | null;
  ledgerUsd: number;
}

/** Read-only efficiency figures of a period, computed from the ledger alone. */
export interface PgEfficiency {
  inputTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  cacheReadSharePct: number | null;
  generationJobs: number;
  averageCostPerGenerationJobUsd: number | null;
  reviewRuns: number;
  averageCostPerReviewRunUsd: number | null;
  assessments: number;
  averageCostPerAssessmentUsd: number | null;
  retries: number;
  failedCalls: number;
  failedCallSpendUsd: number;
  note: string;
  /** The monthly forecast (absent on an older server). A forecast only: it never limits or stops anything. */
  forecast?: PgForecast | null;
}

/** One operation of the monthly forecast: the expected monthly volume (a tunable) times the cost of one unit measured in the period. */
export interface PgForecastLine {
  operation: string;
  label: string;
  tunableKey: string;
  monthlyVolume: number;
  /** How many units were measured in the period. */
  measured: number;
  meanUsd: number | null;
  p95Usd: number | null;
  forecastMeanUsd: number | null;
  forecastP95Usd: number | null;
}

export interface PgForecast {
  lines: PgForecastLine[];
  totalMeanUsd: number;
  totalP95Usd: number;
  /** 0 = no monthly limit. */
  monthlyCapUsd: number;
  /** An operation has a volume but nothing measured in the period. */
  incomplete: boolean;
  note: string;
}

/** One provider's API-credit grant in force, as entered on AI Pipelines. */
export interface PgCreditGrantLine {
  provider: string;
  grantUsd: number;
  spentUsd: number;
  remainingUsd: number;
  startsAt: string;
  expiresAt: string | null;
  expired: boolean;
  note: string | null;
}

/** The included credit left on the API-credit grants entered on AI Pipelines. Never read from a provider. */
export interface PgCreditBalance {
  remainingUsd: number;
  grants: PgCreditGrantLine[];
  note: string;
}

// ── Cost benchmark ───────────────────────────────────────────────────────

export interface PgBenchOperation {
  code: string;
  label: string;
  supported: boolean;
  itemHint: string;
  note: string;
}

export interface PgBenchCatalogue {
  operations: PgBenchOperation[];
  maxItems: number;
  maxRepeats: number;
  allowedProviders: string[];
}

export interface PgBenchRequest {
  operation: string;
  itemIds: string[];
  repeats: number;
  candidate?: { provider?: string; model?: string; lightRouting?: boolean; disablePromptCache?: boolean } | null;
  label?: string;
  confirmSpend?: boolean;
}

export interface PgBenchEstimate {
  operation: string;
  items: number;
  repeats: number;
  profiles: number;
  runs: number;
  perRunUsd: number;
  totalUsd: number;
  basis: string;
  /** Set when the whole benchmark would pass a dollar limit; it would stop cleanly there. */
  blockMessage: string | null;
  notes: string[];
}

export interface PgBenchProfile {
  name: string;
  label: string;
  provider: string | null;
  model: string | null;
  lightRouting: boolean;
  disablePromptCache: boolean;
}

export interface PgBenchRun {
  key: string;
  profile: string;
  item: number;
  repeat: number;
  itemId: string;
  outcome: 'ok' | 'failed' | 'budget' | 'refused' | 'interrupted' | string;
  error: string | null;
  calls: number;
  costUsd: number;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  failedCalls: number;
  retries: number;
  fallbacks: number;
  jobId: string | null;
  versionId: string | null;
  criteria: Record<string, string> | null;
  findingKeys: string[] | null;
  validatorFindings: Record<string, number> | null;
  startedAt: string;
  finishedAt: string;
}

export interface PgBenchProfileSummary {
  profile: string;
  runs: number;
  okRuns: number;
  failedRuns: number;
  calls: number;
  totalCostUsd: number;
  runCostP50Usd: number | null;
  runCostP95Usd: number | null;
  latencyP50Ms: number | null;
  latencyP95Ms: number | null;
  inputTokens: number;
  outputTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  cacheReadSharePct: number | null;
  failedCalls: number;
  retries: number;
  fallbacks: number;
  repeatCriterionAgreementPct: number | null;
  repeatFindingOverlapPct: number | null;
  validatorFindingsBySeverity: Record<string, number> | null;
}

export interface PgBenchSummary {
  profiles: PgBenchProfileSummary[];
  crossCriterionAgreementPct: number | null;
  crossFindingOverlapPct: number | null;
  qualityNote: string;
}

export interface PgBenchRow {
  id: string;
  status: 'queued' | 'running' | 'completed' | 'failed' | 'stopped_budget' | string;
  operation: string;
  label: string | null;
  items: number;
  repeats: number;
  profiles: number;
  runsDone: number;
  runsPlanned: number;
  estimateTotalUsd: number;
  costUsd: number;
  createdByName: string;
  createdAt: string;
  updatedAt: string;
}

export interface PgBenchView {
  id: string;
  status: PgBenchRow['status'];
  operation: string;
  label: string | null;
  itemIds: string[];
  repeats: number;
  profiles: PgBenchProfile[];
  runsPlanned: number;
  estimatePerRunUsd: number;
  estimateTotalUsd: number;
  estimateBasis: string;
  runs: PgBenchRun[];
  summary: PgBenchSummary;
  error: string | null;
  createdByName: string;
  createdAt: string;
  updatedAt: string;
  startedAt: string | null;
  finishedAt: string | null;
}

/** The reconciliation of one chosen period (first and last UTC date, both included). */
export interface PgPeriodReport {
  provider: string | null;
  periodFrom: string;
  periodTo: string;
  tolerancePct: number;
  calls: number;
  ledgerEstimatedUsd: number;
  ledgerActualUsd: number | null;
  ledgerUsd: number;
  statementUsd: number | null;
  /** The ledger total of the provider(s) the statement figure covers. */
  statementLedgerUsd: number | null;
  statementProviders: string[];
  diffUsd: number | null;
  diffPct: number | null;
  flagged: boolean;
  statementNote: string;
  byFunding: PgMoneyLine[];
  /** Keyed by the provider row code and a key fingerprint, never a key. */
  byAccount: PgMoneyLine[];
  noJobCalls: number;
  noJobUsd: number;
  noJobNote: string;
  currentAccounts: string[];
  efficiency: PgEfficiency;
  truncated: boolean;
  billingNote: string;
}

export interface PgStatementInput {
  provider: string;
  periodFrom: string;
  periodTo: string;
  statementUsd: number;
  source?: string;
  explanation?: string;
}

// ── Governance ─────────────────────────────────────────────────────────────

export interface PgFieldDef {
  name: string;
  label: string;
  type: 'text' | 'longtext' | 'datetime' | 'choice';
  required: boolean;
  maxLength: number;
  choices: string[];
  hint: string;
}

export interface PgRegisterDef {
  key: string;
  docKind: string;
  title: string;
  description: string;
  editable: boolean;
  fields: PgFieldDef[];
  statuses: string[];
  defaultStatus: string;
}

export interface PgRecord {
  id: string;
  register: string;
  status: string;
  fields: Record<string, string>;
  createdByName: string | null;
  updatedByName: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface PgDeferredItem {
  id: string;
  title: string;
  status: string;
  why: string;
  unblockedBy: string;
}

// ── Candidate issue intake ─────────────────────────────────────────────────

export interface PgCaseNote {
  at: string;
  by: string;
  byName: string;
  text: string;
}

export interface PgCase {
  id: string;
  status: 'open' | 'investigating' | 'resolved' | 'wont_fix';
  source: string;
  skill: string | null;
  assetId: string | null;
  assetVersionId: string | null;
  assetTitle: string | null;
  versionNumber: number | null;
  itemRef: string | null;
  description: string;
  severity: string;
  reportedVia: string | null;
  notes: PgCaseNote[];
  resolution: string | null;
  convertToRegression: boolean;
  fixtureText: string | null;
  regressionHandoffAt: string | null;
  regressionHandoffByName: string | null;
  createdByName: string;
  createdAt: string;
  updatedAt: string;
}

export interface PgReportInput {
  source: 'exam_item' | 'speaking_card' | 'other';
  skill?: string;
  assetId?: string;
  assetVersionId?: string;
  itemRef?: string;
  description: string;
  severity?: string;
  reportedVia?: string;
}

export interface PgCaseUpdate {
  status?: string;
  note?: string;
  resolution?: string;
  convertToRegression?: boolean;
  fixtureText?: string;
  severity?: string;
}

export const aiccPlaygroundApi = {
  // playground
  catalogue: () => apiClient.get<PgCatalogue>(`${base}/playground/catalogue`),
  privacyScan: (input: { prompt?: string; knowledgeText?: string; constraints?: string; extraText?: string; declaredAnonymised: boolean; declaredCandidateMaterial: boolean }) =>
    apiClient.post<PgPrivacyPreview>(`${base}/playground/privacy-scan`, input),
  run: (input: PgInput) => apiClient.post<PgRunResult>(`${base}/playground/run`, input),
  compareGenerate: (input: PgInput) => apiClient.post<PgRunResult>(`${base}/playground/compare/generate`, input),
  compareReview: (input: PgReviewInput) => apiClient.post<PgReviewResult>(`${base}/playground/compare/review`, input),
  smartRoute: (input: Partial<PgInput> & { prompt: string; outputType: 'text' | 'json' }) =>
    apiClient.post<PgSmartRoute>(`${base}/playground/smart/route`, input),
  smartRun: (input: PgInput) => apiClient.post<{ route: PgSmartRoute; run: PgRunResult }>(`${base}/playground/smart/run`, input),
  saveDraft: (input: PgSaveDraftInput) => apiClient.post<{ asset: { id: string; title: string; currentVersionId: string | null } }>(`${base}/playground/save-draft`, input),
  approvals: (status?: string) => apiClient.get<{ items: PgApproval[] }>(`${base}/playground/data-approvals${q({ status })}`),
  requestApproval: (input: { prompt: string; knowledgeText?: string; constraints?: string; declaredCandidateMaterial: boolean; description: string; consentBasis: string }) =>
    apiClient.post<PgApproval>(`${base}/playground/data-approvals`, input),
  decideApproval: (id: string, decision: 'approved' | 'rejected', reason: string) =>
    apiClient.post<PgApproval>(`${base}/playground/data-approvals/${encodeURIComponent(id)}/decide`, { decision, reason }),

  // operations
  providerBoard: () => apiClient.get<{ items: PgProviderStatus[] }>(`${base}/ops/provider-board`),
  modelCatalogue: () => apiClient.get<{ items: PgCatalogueProvider[] }>(`${base}/ops/model-catalogue`),
  spendAlerts: () => apiClient.get<PgSpendAlerts>(`${base}/ops/spend-alerts`),
  estimate: (input: { kind: string; count: number; provider?: string; model?: string }) => apiClient.post<PgEstimate>(`${base}/ops/estimate`, input),
  errors: (take?: number) => apiClient.get<PgErrorView>(`${base}/ops/errors${q({ take })}`),
  reconciliation: (params: { provider?: string; days?: number; take?: number } = {}) => apiClient.get<PgReconciliation>(`${base}/ops/reconciliation${q(params)}`),
  /** Ledger totals, the typed statement figure, funding and account lines and the efficiency figures of one period. Dates are yyyy-MM-dd (UTC). Calls no model. */
  reconciliationPeriod: (params: { provider?: string; from: string; to: string }) =>
    apiClient.get<PgPeriodReport>(`${base}/ops/reconciliation/period${q(params)}`),
  addStatement: (input: PgStatementInput) => apiClient.post<PgStatement>(`${base}/ops/reconciliation/statements`, input),
  explainStatement: (id: string, explanation: string) =>
    apiClient.post<PgStatement>(`${base}/ops/reconciliation/statements/${encodeURIComponent(id)}/explain`, { explanation }),
  /** The included credit left on the API-credit grants entered on AI Pipelines (read-only, never read from a provider). */
  creditBalance: () => apiClient.get<PgCreditBalance>(`${base}/ops/credit-balance`),

  // cost benchmark (Super Admin; runs in the ai-worker)
  benchmarkCatalogue: () => apiClient.get<PgBenchCatalogue>(`${base}/ops/benchmarks/operations`),
  benchmarkEstimate: (input: PgBenchRequest) => apiClient.post<PgBenchEstimate>(`${base}/ops/benchmarks/estimate`, input),
  startBenchmark: (input: PgBenchRequest) => apiClient.post<PgBenchRow>(`${base}/ops/benchmarks`, input),
  benchmarks: (take?: number) => apiClient.get<{ items: PgBenchRow[] }>(`${base}/ops/benchmarks${q({ take })}`),
  benchmark: (id: string) => apiClient.get<PgBenchView>(`${base}/ops/benchmarks/${encodeURIComponent(id)}`),
  benchmarkCsv: (id: string) => fetchAuthorizedBlob(`${base}/ops/benchmarks/${encodeURIComponent(id)}/export.csv`),

  // governance
  governanceSchema: () => apiClient.get<{ registers: PgRegisterDef[] }>(`${base}/governance/schema`),
  deferred: () => apiClient.get<{ items: PgDeferredItem[] }>(`${base}/governance/deferred`),
  records: (register: string) => apiClient.get<{ items: PgRecord[] }>(`${base}/governance/${encodeURIComponent(register)}`),
  createRecord: (register: string, fields: Record<string, string>, status?: string) =>
    apiClient.post<PgRecord>(`${base}/governance/${encodeURIComponent(register)}`, { fields, status }),
  updateRecord: (register: string, id: string, fields: Record<string, string>, status?: string) =>
    apiClient.put<PgRecord>(`${base}/governance/${encodeURIComponent(register)}/${encodeURIComponent(id)}`, { fields, status }),

  // candidate issue intake
  reportIssue: (input: PgReportInput) => apiClient.post<PgCase>(`${base}/intake/reports`, input),
  cases: (status?: string) => apiClient.get<{ items: PgCase[] }>(`${base}/intake/cases${q({ status })}`),
  caseDetail: (id: string) => apiClient.get<PgCase>(`${base}/intake/cases/${encodeURIComponent(id)}`),
  updateCase: (id: string, input: PgCaseUpdate) => apiClient.patch<PgCase>(`${base}/intake/cases/${encodeURIComponent(id)}`, input),
};
