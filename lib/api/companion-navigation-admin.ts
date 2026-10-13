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

export interface NavigationStats {
  windowDays: number;
  events: number;
  sampleCapped: boolean;
  bySource: { source: string; count: number }[];
  byOutcome: { outcome: string; count: number }[];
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
