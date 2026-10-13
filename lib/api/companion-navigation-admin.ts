/**
 * Typed client for the Sami navigation and intent registry admin surface
 * (`/v1/admin/companion/navigation`) and the learner wrong-link triage queue.
 *
 * Every shape here mirrors `SamiQueryBankAdminEndpoints` in the API (camelCase JSON). Nothing on this
 * surface calls an AI provider: it reads the canonical registry, the route manifest of the deployed web
 * build and the learner navigation events, and writes only admin corrections (a route or a wording).
 */
import { apiClient } from '@/lib/api';

const BASE = '/v1/admin/companion/navigation';

/** Whether a resource's effective route exists in the deployed web build. */
export type NavigationRouteStatus = 'verified' | 'missing' | 'unknown' | 'unmapped' | 'retired';

/** How strongly the matcher resolves a wording to an intent right now. */
export type NavigationMatchTier = 'none' | 'hint' | 'confident';

export type NavigationTriageStatus = 'open' | 'triaged' | 'resolved';

export type NavigationReportFilter = NavigationTriageStatus | 'all';

export interface NavigationBankStatus {
  expected: number;
  loaded: number;
  problems: string[];
}

export interface NavigationRouteManifestStatus {
  available: boolean;
  buildId: string | null;
  routes: number;
  fetchedAt: string | null;
}

export interface NavigationResource {
  id: string;
  title: string;
  kind: string;
  description: string;
  defaultPath: string;
  routeOverride: string | null;
  effectivePath: string;
  routeStatus: NavigationRouteStatus;
  unmapped: boolean;
  supersededBy: string | null;
  subtest: string | null;
  requiredModuleKey: string | null;
  requiredFeatureFlag: string | null;
  requiresTutorBook: boolean;
  requiresEligibleSubscription: boolean;
  requiresBasicEnglish: boolean;
  immersive: boolean;
  fallbackIds: string[];
  owner: string;
  sourceOfTruth: string;
  verifiedOn: string;
  verifiedAgainst: string;
  lastVerifiedAt: string | null;
  lastVerifiedBuild: string | null;
  intentCount: number;
  answered: number;
  locked: number;
  unverified: number;
}

export interface NavigationIntent {
  number: number;
  intentId: string;
  group: string;
  p0: boolean;
  kind: string;
  deterministic: boolean;
  resourceId: string | null;
  answerKey: string;
  question: string;
  requiredBehaviour: string;
  variantCount: number;
  adminVariantCount: number;
  variants: string[];
  toolHints: string[];
  fallback: string;
  sourceOfTruth: string;
  owner: string;
  events: number;
  lastSeenAt: string | null;
}

export interface NavigationRegistry {
  generatedAt: string;
  windowDays: number;
  sampleCapped: boolean;
  bank: NavigationBankStatus;
  routeManifest: NavigationRouteManifestStatus;
  resources: NavigationResource[];
  intents: NavigationIntent[];
}

/**
 * Which stage of hybrid matching settled a turn: fixed vocabulary (`exact`), a remembered or embedding
 * match (`embedding`), the Sami model fallback (`model`), or nothing (`unresolved`). `legacy` is an event
 * written before hybrid matching existed.
 */
export type NavigationResolveMethod = 'exact' | 'embedding' | 'model' | 'unresolved' | 'legacy';

export interface NavigationMethodStat {
  method: NavigationResolveMethod | string;
  count: number;
  /** Turns answered from a remembered wording instead of running the stage again. */
  cached: number;
  averageScore: number;
}

export interface NavigationStats {
  windowDays: number;
  events: number;
  sampleCapped: boolean;
  bySource: { source: string; count: number }[];
  byOutcome: { outcome: string; count: number }[];
  /** Absent only on an API that predates hybrid matching. */
  byMethod?: NavigationMethodStat[];
  topIntents: { intentId: string; count: number; lastSeenAt: string }[];
  daily: { date: string; count: number }[];
}

export interface NavigationUnresolvedItem {
  hash: string;
  text: string;
  count: number;
  lastSeenAt: string;
  language: string;
  nearestIntentId: string | null;
  nearestScore: number;
  currentIntentId: string | null;
  currentScore: number;
  currentTier: NavigationMatchTier;
}

export interface NavigationUnresolved {
  windowDays: number;
  items: NavigationUnresolvedItem[];
}

export interface NavigationMapWordingRequest {
  text: string;
  intentId: string;
  note?: string;
}

export interface NavigationMapWordingResult {
  intentId: string;
  number: number;
  added: boolean;
}

export interface NavigationRouteRequest {
  route: string;
  note?: string;
  /** Resend with `true` after a 409 `route_not_in_build` to map a path the manifest does not list. */
  acceptUnverified?: boolean;
}

export interface NavigationRouteResult {
  resourceId: string;
  route: string;
  /** True: confirmed in the build. False: mapped anyway. Null: no manifest to check against. */
  verifiedInBuild: boolean | null;
}

export interface NavigationRouteRevertResult {
  resourceId: string;
  reverted: number;
}

export interface NavigationReport {
  id: string;
  createdAt: string;
  userId: string;
  threadId: string;
  messageId: string;
  comment: string | null;
  triageStatus: string;
  intentId: string | null;
  resourceId: string | null;
  route: string | null;
  source: string | null;
  outcome: string | null;
  reason: string | null;
}

export interface NavigationReports {
  status: string;
  items: NavigationReport[];
}

export interface NavigationSelfCheckItem {
  id: string;
  label: string;
  ok: boolean;
  detail: string | null;
}

export interface NavigationSelfCheckSection {
  name: string;
  failed: number;
  checks: NavigationSelfCheckItem[];
}

export interface NavigationSelfCheckReport {
  ranAt: string;
  passed: boolean;
  checks: number;
  failed: number;
  verifiedResources: number;
  sections: NavigationSelfCheckSection[];
}

/** Read-only matcher thresholds (set in the API; shown so an operator can read the calibration). */
export interface SemanticThresholds {
  acceptScore: number;
  acceptMargin: number;
  modelBandFloor: number;
  modelAcceptConfidence: number;
  modelCandidates: number;
  promoteHits: number;
  promoteScore: number;
}

/** How many knowledge-index chunks carry a verified semantic vector, and how many still need one. */
export interface KnowledgeVectorStatus {
  chunks: number;
  semantic: number;
  unverified: number;
  withoutVector: number;
  label: string | null;
}

/** Embedding provider calls recorded over the last 30 days. */
export interface EmbeddingCalls30d {
  success: number;
  failed: number;
}

/**
 * One embedding store outside the knowledge index. `semantic` counts vectors produced by the current
 * semantic model; `pending` counts rows still awaiting re-embedding.
 */
export interface EmbeddingStoreCounts {
  total: number;
  semantic: number;
  pending: number;
}

/** The other embedding stores the background re-embedding pass maintains. */
export interface OtherEmbeddingStores {
  label: string | null;
  codebase: EmbeddingStoreCounts;
  writingScenarios: EmbeddingStoreCounts;
  recordings: EmbeddingStoreCounts;
}

/** State of the multilingual embedding index behind the "embedding similarity" stage. */
export interface SemanticStatus {
  providerConfigured: boolean;
  modelId: string | null;
  wordings: number;
  intents: number;
  missing: number;
  ready: boolean;
  loadedAt: string | null;
  lastError: string | null;
  thresholds: SemanticThresholds;
  /** Absent on an API that predates the knowledge-vector report. */
  knowledgeVectors?: KnowledgeVectorStatus | null;
  /** Absent on an API that predates the embedding-call report. */
  embeddingCalls30d?: EmbeddingCalls30d | null;
  /** Absent on an API that predates the other-embedding-stores report. */
  otherEmbeddingStores?: OtherEmbeddingStores | null;
}

/** 202. The rebuild keeps running on the server after this returns. */
export interface SemanticRebuildResult {
  started: boolean;
  full: boolean;
  missingBefore: number;
}

/** 202. The re-embedding pass keeps running on the server after this returns. */
export interface EmbeddingRepairResult {
  started: boolean;
}

export interface SemanticCalibrationRow {
  threshold: number;
  accepted: number;
  coverage: number;
  precision: number;
}

export interface SemanticCalibration {
  samples: number;
  margin: number;
  acceptScore: number;
  acceptMargin: number;
  recommendedThreshold: number | null;
  rows: SemanticCalibrationRow[];
}

export type LearnedWordingStatus = 'active' | 'promoted' | 'rejected';

export type LearnedWordingFilter = LearnedWordingStatus | 'all';

/** A learner wording the matcher resolved by embedding or model and remembered. */
export interface LearnedWording {
  id: string;
  text: string;
  intentId: string;
  intentNumber: number | null;
  question: string | null;
  method: 'embedding' | 'model' | string;
  score: number;
  hits: number;
  status: LearnedWordingStatus | string;
  createdAt: string;
  lastUsedAt: string;
}

export interface LearnedWordings {
  status: string;
  items: LearnedWording[];
}

/**
 * Which stage of the live resolver settles a probed wording: the fixed vocabulary (`exact`), a remembered
 * learner wording (`cached`), multilingual similarity (`embedding`), the Sami model choosing among the
 * candidates (`model_fallback`), a learner report that the link was wrong (`rejected`), or nothing (`unresolved`).
 */
export type NavigationProbeMethod =
  | 'exact'
  | 'cached'
  | 'embedding'
  | 'model_fallback'
  | 'rejected'
  | 'unresolved';

/** What Sami would do with the settled wording. */
export type NavigationProbeAction =
  | 'open'
  | 'start'
  | 'answer'
  | 'refuse'
  | 'model_answers'
  | 'model_classifies'
  | 'report_unverified';

export type NavigationProbeScript = 'latin' | 'arabic' | 'mixed' | 'neutral';

export type NavigationProbeStyle = 'none' | 'msa' | 'egyptian' | 'franco';

export interface NavigationProbeResource {
  id: string;
  title: string;
  defaultPath: string;
  routeOverride: string | null;
  effectivePath: string;
  routeStatus: NavigationRouteStatus;
  requiredModuleKey: string | null;
  requiresTutorBook: boolean;
  requiresEligibleSubscription: boolean;
  immersive: boolean;
  owner: string;
  verifiedOn: string;
  verifiedAgainst: string;
}

export interface NavigationProbeStages {
  fixedVocabulary: {
    tier: NavigationMatchTier;
    score: number;
    margin: number;
    intentId: string | null;
  };
  /** Null when no learner wording is remembered for this text. */
  remembered: {
    intentId: string;
    method: string;
    score: number;
    hits: number;
    status: string;
  } | null;
  embedding: {
    available: boolean;
    reason: string | null;
    score: number;
    margin: number;
  };
}

export interface NavigationProbeCandidate {
  intentId: string;
  intentNumber: number;
  question: string;
  score: number;
  wording: string;
  deterministic: boolean;
}

/**
 * One wording run through the live resolver. The snake_case keys (`intent_id`, `resource_id`, `answer_key`,
 * `verified_at`) are the spec's response object verbatim; the rest is camelCase.
 */
export interface NavigationProbeResult {
  text: string;
  script: NavigationProbeScript;
  style: NavigationProbeStyle;
  method: NavigationProbeMethod;
  score: number;
  margin: number;
  intent_id: string | null;
  intentNumber: number | null;
  question: string | null;
  kind: string | null;
  deterministic: boolean | null;
  answer_key: string | null;
  resource_id: string | null;
  route: string | null;
  action: NavigationProbeAction;
  /** Always null on this probe: entitlement depends on a learner, so it is not evaluated here. */
  entitled: boolean | null;
  entitledNote: string;
  verified_at: string;
  resource: NavigationProbeResource | null;
  stages: NavigationProbeStages;
  /** Nearest intents; present when the live resolver would ask the model to choose among them. */
  candidates: NavigationProbeCandidate[];
}

export function fetchNavigationRegistry(days: number): Promise<NavigationRegistry> {
  return apiClient.get<NavigationRegistry>(`${BASE}/registry?days=${days}`);
}

export function fetchNavigationStats(days: number): Promise<NavigationStats> {
  return apiClient.get<NavigationStats>(`${BASE}/stats?days=${days}`);
}

export function fetchNavigationUnresolved(days: number, limit = 100): Promise<NavigationUnresolved> {
  return apiClient.get<NavigationUnresolved>(`${BASE}/unresolved?days=${days}&limit=${limit}`);
}

/** Adds a learner wording to an intent as a variant. Takes effect immediately, no deploy. */
export function mapUnresolvedWording(request: NavigationMapWordingRequest): Promise<NavigationMapWordingResult> {
  return apiClient.post<NavigationMapWordingResult>(`${BASE}/unresolved/map`, request);
}

/** 400 `route_invalid`, 404 `unknown_resource`, 409 `route_not_in_build` (resend with `acceptUnverified`). */
export function setResourceRoute(resourceId: string, request: NavigationRouteRequest): Promise<NavigationRouteResult> {
  return apiClient.put<NavigationRouteResult>(
    `${BASE}/resources/${encodeURIComponent(resourceId)}/route`,
    request,
  );
}

/** Drops the admin route override so the resource goes back to its registry default. */
export function revertResourceRoute(resourceId: string): Promise<NavigationRouteRevertResult> {
  return apiClient.delete<NavigationRouteRevertResult>(
    `${BASE}/resources/${encodeURIComponent(resourceId)}/route`,
  );
}

export function fetchNavigationReports(status: NavigationReportFilter, limit = 100): Promise<NavigationReports> {
  return apiClient.get<NavigationReports>(`${BASE}/reports?status=${status}&limit=${limit}`);
}

/** Moves one learner feedback row through the shared companion triage queue. */
export function triageCompanionFeedback(
  feedbackId: string,
  triageStatus: NavigationTriageStatus,
): Promise<{ id: string; triageStatus: string }> {
  return apiClient.post<{ id: string; triageStatus: string }>(
    `/v1/admin/companion/knowledge/feedback/${encodeURIComponent(feedbackId)}/triage`,
    { triageStatus },
  );
}

/** On-demand regression pack. Runs on the server, calls no AI provider, never runs in CI. */
export function runNavigationSelfCheck(): Promise<NavigationSelfCheckReport> {
  return apiClient.post<NavigationSelfCheckReport>(`${BASE}/self-check`);
}

export function fetchSemanticStatus(): Promise<SemanticStatus> {
  return apiClient.get<SemanticStatus>(`${BASE}/semantic`);
}

/**
 * Starts embedding the wordings in the background (`full` re-embeds every one, otherwise only the missing).
 * 202 `{ started }`; 409 `no_semantic_provider` when no embedding provider is configured.
 */
export function rebuildSemanticIndex(full: boolean): Promise<SemanticRebuildResult> {
  return apiClient.post<SemanticRebuildResult>(`${BASE}/semantic/rebuild`, { full });
}

/**
 * Starts the same re-embedding pass the background cycle runs (knowledge chunks, codebase index, Writing
 * scenario exemplars, recording chunks), detached on the server. 202 `{ started }`; 409
 * `no_semantic_provider` when no embedding provider is configured. Progress shows in the status counts.
 */
export function startEmbeddingRepair(): Promise<EmbeddingRepairResult> {
  return apiClient.post<EmbeddingRepairResult>(`${BASE}/embeddings/repair`);
}

/** Scores the index against past events at a range of thresholds. 409 `index_not_ready` until it is built. */
export function calibrateSemanticIndex(): Promise<SemanticCalibration> {
  return apiClient.post<SemanticCalibration>(`${BASE}/semantic/calibrate`);
}

export function fetchLearnedWordings(status: LearnedWordingFilter, limit = 100): Promise<LearnedWordings> {
  return apiClient.get<LearnedWordings>(`${BASE}/learned?status=${status}&limit=${limit}`);
}

/** Moves a remembered wording into the registry for good. 404 `unknown_wording`. */
export function promoteLearnedWording(id: string): Promise<{ id: string; status: string }> {
  return apiClient.post<{ id: string; status: string }>(
    `${BASE}/learned/${encodeURIComponent(id)}/promote`,
  );
}

/** Stops the matcher resolving that wording. 404 `unknown_wording`. */
export function rejectLearnedWording(id: string): Promise<{ id: string; status: string }> {
  return apiClient.post<{ id: string; status: string }>(
    `${BASE}/learned/${encodeURIComponent(id)}/reject`,
  );
}

/** Runs one wording through the live resolver and reports where it lands. 400 `text_invalid` when empty or over 300 characters. */
export function probeQuestion(text: string): Promise<NavigationProbeResult> {
  return apiClient.post<NavigationProbeResult>(`${BASE}/probe`, { text });
}
