/**
 * Typed client for the AI Command Centre (`/v1/admin/ai-command-centre`), owner specification v2.1 (12 Nov 2026).
 * The server returns identifiers, versions, statuses and findings only: no provider key material, ever. The API enforces every
 * permission and every state transition; this client only mirrors them for the screens.
 */
import { apiClient, fetchAuthorizedBlob, isApiError } from '@/lib/api';

const base = '/v1/admin/ai-command-centre';

/** Runs a paid start. When the server answers 409 `aicc_confirm_spend` ("This will cost about $X. Continue?") it asks the person in an in-page dialog
 * (never the browser's own confirm box, which some browsers dismiss on their own) and, on yes, sends the same request again with the confirmation.
 * Resolves with null when the person says no. Every other error is thrown as it is. */
export async function withSpendConfirmation<T>(run: (confirmSpend: boolean) => Promise<T>): Promise<T | null> {
  try {
    return await run(false);
  } catch (e) {
    if (!isApiError(e) || e.code !== 'aicc_confirm_spend') throw e;
    if (typeof window === 'undefined') return null;
    const { askToSpend } = await import('@/components/domain/admin/ai-command-centre/spend-confirm-dialog');
    const estimate = e.fieldErrors.find((f) => f.field === 'estimateUsd')?.message ?? null;
    if (!(await askToSpend(e.message, estimate))) return null;
    return run(true);
  }
}

export type AccActivation = 'active' | 'planned' | 'disabled';
export type AccEnvironment = 'draft' | 'staging' | 'production';

export interface AccPointer {
  environment: AccEnvironment;
  bundleId: string;
  bundleNumber: number;
  bundleLabel: string | null;
  previousBundleId: string | null;
  updatedBy: string;
  updatedAt: string;
}

export interface AccAgent {
  id: string;
  agentType: string;
  skill: 'writing' | 'speaking' | 'reading' | 'listening';
  displayName: string;
  activation: AccActivation;
  /** observe_only | pinned | not_applicable. observe_only = the live runtime still uses its own pipeline. */
  runtimeBinding: string;
  /** Dependencies still missing. "owner: ..." is for you to supply, "build: ..." is engineering work. */
  missingDependencies: string[];
  description: string | null;
  bundleCount: number;
  pointers: AccPointer[];
}

export interface AccBundle {
  id: string;
  agentId: string;
  number: number;
  label: string | null;
  promptVersion: string;
  rulebookVersion: string | null;
  releaseNotes: string | null;
  contentHash: string;
  isRetired: boolean;
  createdBy: string;
  createdAt: string;
  environmentStatus: 'draft' | 'staging' | 'production' | 'retired';
}

export interface AccBundleDetail {
  summary: AccBundle;
  modelConfigJson: string;
  promptText: string;
  reviewPolicyJson: string;
  outputSchemaJson: string;
  knowledgeSourcesJson: string;
  hashVerified: boolean;
}

export interface AccAgentDetail {
  agent: AccAgent;
  bundles: AccBundle[];
}

export interface AccBundleInput {
  label?: string;
  modelConfigJson?: string;
  promptText?: string;
  rulebookVersion?: string;
  reviewPolicyJson?: string;
  outputSchemaJson?: string;
  knowledgeSourcesJson?: string;
  releaseNotes?: string;
}

export interface AccBundleComparison {
  agentId: string;
  fromNumber: number;
  toNumber: number;
  fields: Array<{ field: string; changed: boolean; from: string | null; to: string | null }>;
  promptLinesAdded: number;
  promptLinesRemoved: number;
  fromReleaseNotes: string | null;
  toReleaseNotes: string | null;
}

export interface AccJob {
  id: string;
  agentId: string;
  bundleId: string;
  kind: string;
  status: 'queued' | 'run_requested' | 'running' | 'paused' | 'completed' | 'failed' | 'cancelled' | 'blocked';
  errorCode: string | null;
  errorMessage: string | null;
  estimatedCostUsd: number;
  spendCapUsd: number;
  resultAssetVersionId: string | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  startedAt: string | null;
  completedAt: string | null;
}

export interface AccJobStep {
  id: string;
  ordinal: number;
  name: string;
  status: string;
  attemptCount: number;
  maxAttempts: number;
  errorMessage: string | null;
  startedAt: string | null;
  completedAt: string | null;
  /** What the step's paid calls cost (the provider's charge where reported, else the estimate). Null when the step made no paid call. */
  costUsd?: number | null;
}

export interface AccJobDetail {
  job: AccJob;
  steps: AccJobStep[];
  spentUsd: number;
  /** While a running job waits for an Anthropic Message Batch: when its oldest waiting batch was submitted. */
  batchWaitingSince?: string | null;
}

/** Whether "Run as batch" is offered (Anthropic Message Batches: about half price, answered within maxWaitHours). */
export interface AccBatchStatus {
  enabled: boolean;
  discountPercent: number;
  maxWaitHours: number;
}

export interface AccLedgerRow {
  key: string;
  calls: number;
  inputUnits: number;
  outputUnits: number;
  cachedUnits: number;
  audioSeconds: number;
  estimatedCostUsd: number;
  actualChargeUsd: number | null;
  failures: number;
  retries: number;
  averageLatencyMs: number;
  /** Per call: the charge the provider reported, else the platform's estimate. The figure the dollar limits add up. */
  costUsd?: number;
}

export interface AccLedgerReport {
  groupBy: string;
  from: string;
  to: string;
  rows: AccLedgerRow[];
  total: AccLedgerRow;
  truncated: boolean;
  reconciliationNote: string;
}

/** One physical call with every recorded field. Never a key: `billingAccount` is the provider row code and a key fingerprint. */
export interface AccLedgerCall {
  id: string;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  jobId: string | null;
  stepId: string | null;
  stepName: string | null;
  reviewRunId: string | null;
  agentId: string | null;
  assetId: string | null;
  assetVersionId: string | null;
  kind: string;
  operation: string;
  reviewerRole: string | null;
  provider: string;
  model: string | null;
  requestedModel: string | null;
  reasoningEffort: string | null;
  inputTokens: number;
  outputTokens: number;
  cacheReadTokens: number;
  cacheWriteTokens: number;
  ocrPages: number;
  audioSeconds: number;
  retries: number;
  latencyMs: number;
  estimatedCostUsd: number;
  actualChargeUsd: number | null;
  billingAccount: string;
  /** api_credit | cash | subscription | unverified | (not recorded) */
  funding: string;
  outcome: string;
  errorCode: string | null;
  failureReason: string | null;
  fallbackServed: boolean;
  correlationId: string | null;
  usageRecordId: string | null;
  actorId: string | null;
  /** Sent as an Anthropic Message Batch (batch price). */
  batch?: boolean;
  /** Why the model stopped (for example end_turn, max_tokens), when the provider said. */
  stopReason?: string | null;
  /** Why a call asked to run as a batch was sent normally, or how its batch ended. */
  batchNote?: string | null;
}

export interface AccLedgerCallPage {
  from: string;
  to: string;
  total: number;
  skip: number;
  take: number;
  items: AccLedgerCall[];
}

/** The estimate shown before "Start review": one call per reviewer on its first-choice model. An estimate, never a quote. */
export interface AccReviewEstimate {
  profile: string;
  reviewers: number;
  totalUsd: number;
  /** What the fallback models would add if every first choice failed. */
  fallbackExtraUsd: number;
  dynamicRolesNotEstimated: number;
  basis: string;
  roles: Array<{ role: string; provider: string; model: string; perCallUsd: number; sampleSize: number; fallbackModel: string | null; fallbackUsd: number | null }>;
  /** Reviewers that already answered in the stopped run this review would resume: kept, not paid again. */
  resumedRoles?: number;
  /** The cost with the fallback model approved (resuming: the fallback only for the reviewers that were withheld). */
  withFallbackUsd?: number | null;
  /** The estimate is at the batch price. */
  batch?: boolean;
}

export type AccActionKey = 'start_review' | 'stop_review' | 'retry_review' | 'approve' | 'stage' | 'publish' | 'unpublish' | 'rollback';

/** Everything the one-screen workflow shows about a version. The server builds it from database reads only and decides every `allowed`. */
export interface AccApprovalStatus {
  versionId: string;
  assetId: string;
  versionNumber: number;
  status: string;
  label: string;
  meaning: string;
  contentHash: string;
  hashVerified: boolean;
  isNewestVersion: boolean;
  blockers: Array<{ message: string; neverOverridable: boolean }>;
  approveNeedsOverride: boolean;
  overrideReasonMin: number;
  checks: Array<{ key: string; state: 'ok' | 'missing' | 'stale' | 'failed' | 'pending'; message: string }>;
  latestReview: {
    runId: string;
    profile: string;
    round: number;
    status: string;
    result: string | null;
    degraded: boolean;
    degradedReason: string | null;
    startedAt: string;
    completedAt: string | null;
    fallbackWithheld: boolean;
  } | null;
  openCritical: number;
  openHigh: number;
  openMedium: number;
  openLow: number;
  actions: Array<{ key: AccActionKey; allowed: boolean; reason: string | null }>;
  isSuperAdmin: boolean;
  canEdit: boolean;
  approvalsRecorded: number;
  approvalsRequired: number;
  approvals: Array<{
    ordinal: number;
    approver: string;
    approverName: string;
    decision: string;
    at: string;
    versionId: string;
    contentHash: string;
    overrideReason: string | null;
  }>;
  reviewEstimate: AccReviewEstimate | null;
  reviewEstimateNote: string | null;
}

export interface AccAsset {
  id: string;
  skill: string;
  profession: string | null;
  assetType: string;
  topic: string | null;
  difficulty: string | null;
  title: string;
  currentVersionId: string | null;
  publishedVersionId: string | null;
  requiresSecondApproval: boolean;
  isArchived: boolean;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  currentStatus: string | null;
  currentVersionNumber: number | null;
}

export interface AccAssetVersion {
  id: string;
  assetId: string;
  versionNumber: number;
  status: string;
  contentHash: string;
  sourceBundleId: string | null;
  rulebookVersion: string | null;
  parentVersionId: string | null;
  author: string;
  createdAt: string;
  updatedAt: string;
  nextStates: string[];
}

export interface AccApproval {
  id: string;
  assetVersionId: string;
  ordinal: number;
  approver: string;
  approverName: string;
  decision: 'approved' | 'rejected' | 'override';
  overrideReason: string | null;
  signature: string;
  createdAt: string;
}

export interface AccPublication {
  id: string;
  assetVersionId: string;
  targetKind: string;
  targetRef: string;
  status: string;
  actor: string;
  createdAt: string;
  unpublishedAt: string | null;
}

export interface AccAssetDetail {
  asset: AccAsset;
  versions: AccAssetVersion[];
  approvals: AccApproval[];
  publications: AccPublication[];
}

export interface AccOverview {
  specVersion: string;
  agents: AccAgent[];
  jobs: { byStatus: Array<{ status: string; count: number }>; completedLast24h: number };
  assets: { byCurrentStatus: Array<{ status: string; count: number }>; awaitingApproval: number };
  review: { openCriticalOrHigh: number };
  /** `costUsd` and `estimatedCostUsd` carry the same figure: the provider's charge where it was reported, otherwise the estimate. */
  ledgerLast24h: { calls: number; costUsd?: number; estimatedCostUsd: number; failures: number };
}

export interface AccAuditRow {
  seq: number;
  id: string;
  actor: string;
  actorName: string;
  actorRole: string;
  action: string;
  entityKind: string;
  entityId: string;
  beforeJson: string | null;
  afterJson: string | null;
  reason: string | null;
  occurredAt: string;
  hash: string;
}

export interface AccChainVerification {
  intact: boolean;
  entriesChecked: number;
  firstBrokenSeq: number | null;
  problem: string | null;
}

export interface AccFinding {
  id: string;
  reviewRunId: string;
  assetVersionId: string;
  reviewerRole: string;
  provider: string | null;
  model: string | null;
  severity: 'critical' | 'high' | 'medium' | 'low';
  category: string;
  locationSpan: string;
  evidenceQuote: string;
  sourceRef: string | null;
  ruleId: string | null;
  explanation: string;
  suggestedFix: string | null;
  confidence: number;
  /** False = the software could not find the quotation at the stated anchor: a person must check it. */
  quoteVerified: boolean;
  status: 'open' | 'resolved' | 'dismissed' | 'overridden' | 'duplicate';
  duplicateOfId: string | null;
  createdAt: string;
}

export interface AccReviewRun {
  id: string;
  assetVersionId: string;
  profile: string;
  round: number;
  status: string;
  result: string | null;
  degraded: boolean;
  degradedReason: string | null;
  requiredRoles: string[];
  reportJson: string | null;
  startedBy: string;
  startedAt: string;
  completedAt: string | null;
  /** What the run's calls cost so far (charge where reported, else estimate). Null for a run that made no paid call. */
  costUsd?: number | null;
  /** True when the run ended because a reviewer's first-choice model failed and its fallback model was not approved. */
  fallbackWithheld?: boolean;
  /** While a queued or running review waits for an Anthropic Message Batch: when that batch was submitted. */
  batchSubmittedAt?: string | null;
}

export interface AccSnapshot {
  id: string;
  reviewRunId: string;
  role: string;
  provider: string;
  model: string;
  reasoningEffort: string | null;
  inputText: string;
  inputHash: string;
  outputText: string | null;
  status: string;
  errorMessage: string | null;
  latencyMs: number;
  createdAt: string;
}

export interface AccReviewDetail {
  runs: AccReviewRun[];
  findings: AccFinding[];
  snapshots: AccSnapshot[] | null;
}

export interface AccInboxItem {
  assetId: string;
  title: string;
  skill: string;
  versionId: string;
  versionNumber: number;
  status: string;
  critical: number;
  high: number;
  medium: number;
  low: number;
}

export interface AccReviewReadiness {
  reviewEnabled: boolean;
  allowedProviders: string[];
  writingPaidCallsAllowed: boolean;
  maxCorrectionLoops: number;
  minorFindingsLimit: number;
  tunablesPage: string;
}

export interface AccSelfCheckReport {
  ranAt: string;
  total: number;
  passed: number;
  failed: number;
  cases: Array<{ group: string; name: string; ok: boolean; detail: string }>;
}

const q = (params: Record<string, string | number | undefined | null>) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : '';
};

const requestJobRun = (jobId: string) => apiClient.post<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}/run`);
const requestJobResume = (jobId: string) => apiClient.post<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}/resume`);

const jobInFlight = (status: AccJob['status']) => status === 'run_requested' || status === 'running';

/** Polls a job every few seconds until it is no longer waiting for the worker or running. A job that is still going after `maxMs` is returned as it stands. */
async function waitForJob(jobId: string, first?: AccJobDetail, opts: { everyMs?: number; maxMs?: number } = {}): Promise<AccJobDetail> {
  const everyMs = opts.everyMs ?? 3000;
  const deadline = Date.now() + (opts.maxMs ?? 30 * 60 * 1000);
  let detail = first ?? (await apiClient.get<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}`));
  let failures = 0;
  while (jobInFlight(detail.job.status) && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, everyMs));
    try {
      detail = await apiClient.get<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}`);
      failures = 0;
    } catch (error) {
      // A dropped poll is not a failed job: keep waiting, but give up when the connection stays broken.
      failures += 1;
      if (failures >= 5) throw error;
    }
  }
  return detail;
}

export const aiCommandCentreApi = {
  overview: () => apiClient.get<AccOverview>(`${base}/overview`),
  agents: () => apiClient.get<{ items: AccAgent[] }>(`${base}/agents`),
  agent: (agentId: string) => apiClient.get<AccAgentDetail>(`${base}/agents/${encodeURIComponent(agentId)}`),
  bundle: (agentId: string, bundleId: string) =>
    apiClient.get<AccBundleDetail>(`${base}/agents/${encodeURIComponent(agentId)}/bundles/${encodeURIComponent(bundleId)}`),
  compare: (agentId: string, fromBundle: string, toBundle: string) =>
    apiClient.get<AccBundleComparison>(`${base}/agents/${encodeURIComponent(agentId)}/compare${q({ fromBundle, toBundle })}`),
  createBundle: (agentId: string, input: AccBundleInput) =>
    apiClient.post<AccBundle>(`${base}/agents/${encodeURIComponent(agentId)}/bundles`, input),
  promote: (agentId: string, bundleId: string, environment: 'staging' | 'production', reason: string) =>
    apiClient.post<AccPointer>(`${base}/agents/${encodeURIComponent(agentId)}/promote`, { bundleId, environment, reason }),
  setActivation: (agentId: string, activation: AccActivation, reason: string) =>
    apiClient.post<AccAgent>(`${base}/agents/${encodeURIComponent(agentId)}/activation`, { activation, reason }),
  rollbackPointer: (agentId: string, environment: 'staging' | 'production', reason: string) =>
    apiClient.post<AccPointer>(`${base}/agents/${encodeURIComponent(agentId)}/rollback`, { environment, reason }),

  jobs: (params: { status?: string; agentId?: string; take?: number } = {}) =>
    apiClient.get<{ items: AccJob[] }>(`${base}/jobs${q(params)}`),
  job: (jobId: string) => apiClient.get<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}`),
  createJob: (input: {
    agentId: string;
    kind: string;
    idempotencyKey: string;
    inputJson?: string;
    steps?: string[];
    bundleId?: string;
    estimatedCostUsd?: number;
    spendCapUsd?: number;
    /** Send the job's anthropic calls as Message Batches (only honoured while batchStatus().enabled). The estimate is the caller's. */
    batch?: boolean;
  }) => apiClient.post<AccJobDetail>(`${base}/jobs`, input),
  /** Asks the ai-worker to run the job and returns at once with the job in `run_requested`. Follow it with `waitForJob`, or let the screen poll. */
  requestJobRun,
  requestJobResume,
  /** Requests a run, then waits (polling) until the job stops running. Resolves with the finished job; a long job simply takes longer. */
  runJob: async (jobId: string): Promise<AccJobDetail> => waitForJob(jobId, await requestJobRun(jobId)),
  resumeJob: async (jobId: string): Promise<AccJobDetail> => waitForJob(jobId, await requestJobResume(jobId)),
  waitForJob,
  cancelJob: (jobId: string) => apiClient.post<AccJobDetail>(`${base}/jobs/${encodeURIComponent(jobId)}/cancel`),

  ledger: (params: { groupBy?: string; since?: string; until?: string } = {}) =>
    apiClient.get<{ groupKeys: string[]; report: AccLedgerReport }>(`${base}/ledger${q(params)}`),
  /** One page of the calls in a range (ISO instants), newest first, each with every recorded field. */
  ledgerCalls: (params: { from?: string; to?: string; skip?: number; take?: number } = {}) =>
    apiClient.get<AccLedgerCallPage>(`${base}/ledger/calls${q(params)}`),
  /** Every call of a range as a CSV file (Super Admin). */
  ledgerCsv: (params: { from?: string; to?: string } = {}) => fetchAuthorizedBlob(`${base}/ledger/export.csv${q(params)}`),

  assets: (params: { skill?: string; status?: string; search?: string; take?: number; assetType?: string } = {}) =>
    apiClient.get<{ items: AccAsset[] }>(`${base}/assets${q(params)}`),
  asset: (assetId: string) => apiClient.get<AccAssetDetail>(`${base}/assets/${encodeURIComponent(assetId)}`),
  version: (versionId: string) =>
    apiClient.get<{ version: AccAssetVersion; contentJson: string; hashVerified: boolean }>(`${base}/versions/${encodeURIComponent(versionId)}`),
  whereUsed: (assetId: string) =>
    apiClient.get<{ items: Array<{ publicationId: string; assetVersionId: string; versionNumber: number; targetKind: string; targetRef: string; status: string }> }>(
      `${base}/assets/${encodeURIComponent(assetId)}/where-used`,
    ),
  createAsset: (input: {
    skill: string;
    profession?: string;
    assetType: string;
    topic?: string;
    difficulty?: string;
    title: string;
    contentJson: string;
    requiresSecondApproval: boolean;
  }) => apiClient.post<AccAssetDetail>(`${base}/assets`, input),
  addVersion: (assetId: string, contentJson: string) =>
    apiClient.post<AccAssetVersion>(`${base}/assets/${encodeURIComponent(assetId)}/versions`, { contentJson }),
  transition: (versionId: string, to: string, reason?: string) =>
    apiClient.post<AccAssetVersion>(`${base}/versions/${encodeURIComponent(versionId)}/transition`, { to, reason }),
  approve: (versionId: string, overrideReason?: string) =>
    apiClient.post<{ version: AccAssetVersion; approvalsRecorded: number; approvalsRequired: number; isOverride: boolean }>(
      `${base}/versions/${encodeURIComponent(versionId)}/approve`,
      { overrideReason },
    ),
  stage: (versionId: string) => apiClient.post<AccAssetVersion>(`${base}/versions/${encodeURIComponent(versionId)}/stage`),
  publish: (versionId: string, targets: Array<{ kind: string; ref: string }>) =>
    apiClient.post<AccAssetVersion>(`${base}/versions/${encodeURIComponent(versionId)}/publish`, { targets }),
  unpublish: (versionId: string, confirmedWhereUsed: boolean, reason: string) =>
    apiClient.post<AccAssetVersion>(`${base}/versions/${encodeURIComponent(versionId)}/unpublish`, { confirmedWhereUsed, reason }),
  rollbackAsset: (assetId: string, targetVersionId: string, confirmedWhereUsed: boolean, reason: string) =>
    apiClient.post<AccAssetVersion>(`${base}/assets/${encodeURIComponent(assetId)}/rollback`, { targetVersionId, confirmedWhereUsed, reason }),

  validate: (versionId: string) =>
    apiClient.post<{ status: string; issues: number; findings: AccFinding[] }>(`${base}/versions/${encodeURIComponent(versionId)}/validate`),
  /** The owner-facing status of a version: state, blockers, checks, allowed actions with the reason for each refused one, the recorded approval and the
   * estimated cost of a review with `profile`. Reads only; it never starts a paid call. */
  approvalStatus: (versionId: string, profile?: 'light' | 'standard' | 'deep', batch?: boolean) =>
    apiClient.get<AccApprovalStatus>(`${base}/versions/${encodeURIComponent(versionId)}/approval-status${q({ profile, batch: batch ? 'true' : undefined })}`),
  /** `confirmSpend` answers the server's "this will cost about $X" question (see `withSpendConfirmation`); `allowFallback` approves the reviewers' fallback
   * models for this one review; `batch` sends the reviewers' anthropic calls as Message Batches (about half price, up to the maximum wait). */
  startReview: (
    versionId: string,
    profile: 'light' | 'standard' | 'deep',
    bundleId?: string,
    opts: { confirmSpend?: boolean; allowFallback?: boolean; batch?: boolean } = {},
  ) =>
    apiClient.post<AccReviewRun>(`${base}/versions/${encodeURIComponent(versionId)}/review`, { profile, bundleId, ...opts }),
  /** Stops a queued or running review (for example one lost when the worker restarted) and returns the version to code-validated so a review can start again. */
  stopReview: (versionId: string, reason?: string) =>
    apiClient.post<AccReviewRun>(`${base}/versions/${encodeURIComponent(versionId)}/review/stop`, { reason }),
  retryFailedReview: (versionId: string) =>
    apiClient.post<{ versionId: string; status: string }>(`${base}/versions/${encodeURIComponent(versionId)}/review/retry`, {}),
  reviews: (versionId: string) => apiClient.get<AccReviewDetail>(`${base}/versions/${encodeURIComponent(versionId)}/reviews`),
  reviewSnapshots: (versionId: string) => apiClient.get<AccReviewDetail>(`${base}/versions/${encodeURIComponent(versionId)}/reviews/snapshots`),
  adjudicate: (findingId: string, decision: 'upheld' | 'dismissed' | 'resolved', reason: string) =>
    apiClient.post<AccFinding>(`${base}/findings/${encodeURIComponent(findingId)}/adjudicate`, { decision, reason }),
  inbox: () => apiClient.get<{ items: AccInboxItem[] }>(`${base}/review-inbox`),
  readiness: () => apiClient.get<AccReviewReadiness>(`${base}/review-readiness`),
  /** Whether "Run as batch" is offered, its discount and maximum wait. Reads live settings only. */
  batchStatus: () => apiClient.get<AccBatchStatus>(`${base}/batch/status`),
  selfCheck: () => apiClient.post<AccSelfCheckReport>(`${base}/self-check`),

  audit: (params: { entityKind?: string; entityId?: string; beforeSeq?: number; take?: number } = {}) =>
    apiClient.get<{ items: AccAuditRow[] }>(`${base}/audit${q(params)}`),
  verifyAudit: () => apiClient.get<AccChainVerification>(`${base}/audit/verify`),
};
